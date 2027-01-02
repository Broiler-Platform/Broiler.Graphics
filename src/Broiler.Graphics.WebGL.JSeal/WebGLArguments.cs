using Broiler.Graphics.Imaging;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// The arguments of an operation, converted by the rules of Web IDL. Converting can run code of the page, so
/// it has to go from the first argument to the last. At the end are the conversions for answers.
/// </summary>
/// <param name="operation">What the page calls, for messages.</param>
/// <param name="owner">The interface that has the operation, for messages.</param>
internal readonly ref struct WebGLArguments(WebGLBinding binding, JsCall call, string operation, string owner)
{
    private const double TwoTo63 = 9223372036854775808.0;
    private const double TwoTo64 = 18446744073709551616.0;

    private readonly JsCall _call = call;

    /// <summary>How many there are.</summary>
    public int Count => _call.Length;

    /// <summary><c>unsigned long</c>, for <c>GLenum</c>, <c>GLuint</c> and <c>GLbitfield</c></summary>
    public uint UInt32(int index) => unchecked((uint)Int32(index));

    /// <summary><c>long</c>, for <c>GLint</c> and <c>GLsizei</c></summary>
    public int Int32(int index) => JsNumberLists.ToInt32(Number(index));

    /// <summary><c>long long</c>, for <c>GLintptr</c> and <c>GLsizeiptr</c></summary>
    public long Int64(int index)
    {
        double number = Number(index);
        if (!double.IsFinite(number))
            return 0;

        number = Math.Truncate(number) % TwoTo64;
        if (number >= TwoTo63)
            number -= TwoTo64;
        else if (number < -TwoTo63)
            number += TwoTo64;
        return (long)number;
    }

    /// <summary><c>unsigned long long</c>, for <c>GLuint64</c> and for offsets into arrays</summary>
    public ulong UInt64(int index) => unchecked((ulong)Int64(index));

    /// <summary><c>unrestricted float</c>, for <c>GLfloat</c> and <c>GLclampf</c></summary>
    public float Single(int index) => (float)Number(index);

    /// <summary><c>boolean</c></summary>
    public bool Boolean(int index) => _call.Realm.ToBoolean(_call[index]);

    /// <summary><c>DOMString</c></summary>
    public string String(int index) => _call[index].AsString ?? _call.Realm.ToJsString(_call[index]);

    /// <summary><c>USVString</c>: one half of a pair of surrogates alone becomes U+FFFD.</summary>
    public string UsvString(int index)
    {
        string text = String(index);
        if (!text.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF'))
            return text;

        var whole = new StringBuilder(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
            whole.Append(rune);
        return whole.ToString();
    }

    /// <summary>An object of an interface. Anything else is a <c>TypeError</c>.</summary>
    public T Object<T>(int index) where T : class =>
        binding.TryGet(_call[index], out T? native) ? native : throw WrongType(index, WebGLBinding.NameOf(typeof(T), owner));

    /// <summary>An object of an interface, or null for <c>null</c> and <c>undefined</c>.</summary>
    public T? ObjectOrNull<T>(int index) where T : class => _call[index].IsNullish ? null : Object<T>(index);

    /// <summary>Whether an argument is <c>null</c> or <c>undefined</c>.</summary>
    public bool IsNull(int index) => _call[index].IsNullish;

    /// <summary>Whether an argument is an <c>ArrayBuffer</c> or a view.</summary>
    public bool IsMemory(int index) => binding.Views.TryDescribe(_call[index], out _);

    /// <summary>Whether an argument is a view.</summary>
    public bool IsView(int index) => binding.Views.TryDescribe(_call[index], out JsBufferRange range) && range.Element != JsBufferElement.ArrayBuffer;

    /// <summary>
    /// An <c>ArrayBuffer</c> or a view. To be called after all arguments are converted; see
    /// <see cref="JsClientMemory"/>.
    /// </summary>
    public JsClientMemory Memory(int index) => TryDescribe(index, out JsBufferRange range)
        ? new JsClientMemory(binding.Views, _call[index], range)
        : throw WrongType(index, "ArrayBuffer");

    /// <summary>The same, or null for <c>null</c> and <c>undefined</c>.</summary>
    public JsClientMemory? MemoryOrNull(int index) => _call[index].IsNullish ? null : Memory(index);

    /// <summary>Refuses an argument that cannot be memory, before the arguments behind it are converted.</summary>
    public void ExpectMemoryOrNull(int index) => MemoryOrNull(index);

    /// <summary>The same for a view.</summary>
    public void ExpectView(int index) => View(index);

    /// <summary>The same for a view or nothing.</summary>
    public void ExpectViewOrNull(int index) => ViewOrNull(index);

    /// <summary>A view, or null for <c>null</c> and <c>undefined</c>. An <c>ArrayBuffer</c> is a <c>TypeError</c>.</summary>
    public JsClientMemory? ViewOrNull(int index) => _call[index].IsNullish ? null : View(index);

    /// <summary>A view. Everything else is a <c>TypeError</c>.</summary>
    public JsClientMemory View(int index) => TryDescribe(index, out JsBufferRange range) && range.Element != JsBufferElement.ArrayBuffer
        ? new JsClientMemory(binding.Views, _call[index], range)
        : throw WrongType(index, "ArrayBufferView");

    /// <summary><c>Float32List</c>: a <c>Float32Array</c>, or anything else that one can walk through.</summary>
    public float[] Floats(int index) => TryRead(index, JsBufferElement.Float32Array, out float[]? numbers) ? numbers
        : binding.Lists.ReadFloats(_call[index]) ?? throw NoList(index);

    /// <summary><c>Int32List</c></summary>
    public int[] Integers(int index) => TryRead(index, JsBufferElement.Int32Array, out int[]? numbers) ? numbers
        : binding.Lists.ReadIntegers(_call[index]) ?? throw NoList(index);

    /// <summary><c>Uint32List</c></summary>
    public uint[] UnsignedIntegers(int index) => TryRead(index, JsBufferElement.Uint32Array, out uint[]? numbers) ? numbers : Sequence(index);

    /// <summary><c>sequence&lt;GLenum&gt;</c> and <c>sequence&lt;GLuint&gt;</c></summary>
    public uint[] Sequence(int index) => binding.Lists.ReadUnsignedIntegers(_call[index]) ?? throw NoList(index);

    /// <summary><c>sequence&lt;DOMString&gt;</c></summary>
    public string[] Strings(int index) => binding.Lists.ReadStrings(_call[index]) ?? throw Wrong(index, "is no list");

    /// <summary>
    /// <c>TexImageSource</c>: the pixels of an image, or null if it has none. What is no image is a <c>TypeError</c>. If
    /// the pixels come from another origin, that is a <c>SecurityError</c>, before anything else is looked at.
    /// </summary>
    /// <param name="gl">Whoever wants it. A lost context does nothing, and so nobody learns anything.</param>
    public BBitmap? Image(WebGLContext gl, int index) => TryGetImage(gl, index, out BBitmap? picture) ? picture : throw Wrong(index, "is no image, no canvas and no ImageData");

    /// <summary>The same where something else can stand in its place. False means that the value is no image.</summary>
    public bool TryGetImage(WebGLContext gl, int index, out BBitmap? picture)
    {
        picture = null;
        if (!_call[index].IsObject || binding.Host is not { } host || !host.TryGetImage(_call[index], out WebGLImage? image))
            return false;
        if (image.Unsupported is { } name)
            throw Wrong(index, $"is of type '{name}', which cannot become a texture yet");
        if (!image.IsOriginClean && !gl.IsContextLost)
            throw _call.Realm.DomError("SecurityError", $"Failed to execute '{operation}' on '{owner}': The pixels come from another origin.");
        picture = image.Picture;
        return true;
    }

    // ---- answers ---------------------------------------------------------------------------------

    /// <summary>The object of the page for something of the core, or <c>null</c> for nothing.</summary>
    public JsValue Wrap<T>(T? native) where T : class => binding.ToJs(native);

    public JsValue WrapAll<T>(IReadOnlyList<T>? natives) where T : class
    {
        WebGLBinding owner = binding;
        return natives is null ? JsValue.Null : _call.Realm.NewArray([.. natives.Select(owner.ToJs)]);
    }

    public JsValue Texts(IReadOnlyList<string>? texts) => texts is null ? JsValue.Null : _call.Realm.NewArray([.. texts.Select(JsValue.String)]);

    public JsValue Numbers(IReadOnlyList<uint>? numbers) => numbers is null ? JsValue.Null : _call.Realm.NewArray([.. numbers.Select(static number => JsValue.Number(number))]);

    public JsValue Any(WebGLValue value) => binding.ToJs(value);

    public JsValue Copy(WebGLContextAttributes? attributes) => binding.Copy(attributes);

    // ---- mistakes --------------------------------------------------------------------------------

    /// <summary>
    /// Does something that has no answer. A page can hand over more than the application has memory to copy. For that, WebGL has an
    /// error, and no exception.
    /// </summary>
    public JsValue Do<T>(T it, Command<T> body)
    {
        try
        {
            body(it, this);
        }
        catch (OutOfMemoryException) when (it is WebGLContext gl)
        {
            gl.RecordOutOfMemory(operation);
        }

        return JsValue.Undefined;
    }

    /// <summary>For an operation that has no form for this number of arguments.</summary>
    public Exception NoOverload() =>
        _call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{operation}' on '{owner}': There is no form with {Count} arguments.");

    /// <summary>For an operation of another kind of object.</summary>
    public Exception IllegalInvocation() => _call.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");

    private Exception NoList(int index) => Wrong(index, "is no list of numbers");

    private Exception WrongType(int index, string type) => Wrong(index, $"is not of type '{type}'");

    private Exception Wrong(int index, string reason) =>
        _call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{operation}' on '{owner}': parameter {index + 1} {reason}.");

    /// <summary>Copies the numbers out of the kind of array that fits exactly.</summary>
    private bool TryRead<T>(int index, JsBufferElement element, [NotNullWhen(true)] out T[]? numbers) where T : unmanaged
    {
        numbers = null;
        if (!TryDescribe(index, out JsBufferRange range) || range.Element != element)
            return false;

        numbers = new T[range.ByteLength / Marshal.SizeOf<T>()];
        new JsClientMemory(binding.Views, _call[index], range).CopyTo(0, MemoryMarshal.AsBytes(numbers.AsSpan()));
        return true;
    }

    private bool TryDescribe(int index, out JsBufferRange range)
    {
        if (!binding.Views.TryDescribe(_call[index], out range))
            return false;
        if (range.IsResizable)
            throw Wrong(index, "must not be resizable");

        // WebGL allows it, but nobody can copy out of it before U-3.
        if (range.IsShared)
            throw Wrong(index, "is a SharedArrayBuffer, which cannot be used here yet");
        return true;
    }

    private double Number(int index)
    {
        JsValue value = _call[index];
        return value.IsNumber ? value.AsNumber : _call.Realm.ToNumber(value);
    }
}
