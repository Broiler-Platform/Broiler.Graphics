using Broiler.JSeal;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// The arguments of an operation, converted by the rules of Web IDL. Converting can run code of the page, so
/// it has to go from the first argument to the last.
/// </summary>
/// <param name="owner">The interface that has the operation, for messages.</param>
internal readonly ref struct WebGLArguments(WebGLBinding binding, JsCall call, string operation, string owner)
{
    private const double TwoTo32 = 4294967296.0;
    private const double TwoTo63 = 9223372036854775808.0;
    private const double TwoTo64 = 18446744073709551616.0;

    private readonly JsCall _call = call;

    /// <summary>How many there are.</summary>
    public int Count => _call.Length;

    /// <summary><c>unsigned long</c>, for <c>GLenum</c>, <c>GLuint</c> and <c>GLbitfield</c></summary>
    public uint UInt32(int index) => unchecked((uint)Int32(index));

    /// <summary><c>long</c>, for <c>GLint</c> and <c>GLsizei</c></summary>
    public int Int32(int index)
    {
        double number = Number(index);
        int small = (int)number;
        if (small == number)
            return small;
        return double.IsFinite(number) ? unchecked((int)(long)(Math.Truncate(number) % TwoTo32)) : 0;
    }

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

    /// <summary><c>unrestricted float</c>, for <c>GLfloat</c> and <c>GLclampf</c></summary>
    public float Single(int index) => (float)Number(index);

    /// <summary><c>boolean</c></summary>
    public bool Boolean(int index) => _call.Realm.ToBoolean(_call[index]);

    /// <summary><c>DOMString</c></summary>
    public string String(int index) => _call[index].AsString ?? _call.Realm.ToJsString(_call[index]);

    /// <summary>An object of an interface. Anything else is a <c>TypeError</c>.</summary>
    public T Object<T>(int index) where T : class =>
        binding.TryGet(_call[index], out T? native) ? native : throw WrongType(index, typeof(T).Name);

    /// <summary>An object of an interface, or null for <c>null</c> and <c>undefined</c>.</summary>
    public T? ObjectOrNull<T>(int index) where T : class => _call[index].IsNullish ? null : Object<T>(index);

    /// <summary>Whether an argument is <c>null</c> or <c>undefined</c>.</summary>
    public bool IsNull(int index) => _call[index].IsNullish;

    /// <summary>Whether an argument is an <c>ArrayBuffer</c> or a view.</summary>
    public bool IsMemory(int index) => TryDescribe(index, out _);

    /// <summary>
    /// An <c>ArrayBuffer</c> or a view. To be called after all arguments are converted; see
    /// <see cref="JsClientMemory"/>.
    /// </summary>
    public JsClientMemory Memory(int index) => TryDescribe(index, out JsBufferRange range)
        ? new JsClientMemory(binding.Views, _call[index], range)
        : throw WrongType(index, "ArrayBuffer");

    /// <summary>A view, or null for <c>null</c> and <c>undefined</c>. An <c>ArrayBuffer</c> is a <c>TypeError</c>.</summary>
    public JsClientMemory? ViewOrNull(int index) => _call[index].IsNullish ? null : View(index);

    /// <summary>A view. Everything else is a <c>TypeError</c>.</summary>
    public JsClientMemory View(int index) => TryDescribe(index, out JsBufferRange range) && range.Element != JsBufferElement.ArrayBuffer
        ? new JsClientMemory(binding.Views, _call[index], range)
        : throw WrongType(index, "ArrayBufferView");

    /// <summary><c>Float32List</c>: a <c>Float32Array</c>, or anything else that one can walk through.</summary>
    public float[] Floats(int index) =>
        TryRead(index, JsBufferElement.Float32Array, out float[]? numbers) ? numbers : binding.Lists.ReadFloats(_call[index]);

    /// <summary><c>Int32List</c></summary>
    public int[] Integers(int index) =>
        TryRead(index, JsBufferElement.Int32Array, out int[]? numbers) ? numbers : binding.Lists.ReadIntegers(_call[index]);

    /// <summary><c>sequence&lt;GLenum&gt;</c></summary>
    public uint[] Enums(int index) => binding.Lists.ReadUnsignedIntegers(_call[index]);

    /// <summary>For an operation that has no version for this number of arguments, or this kind.</summary>
    public Exception NoOverload(string reason) =>
        _call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{operation}' on '{owner}': {reason}");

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

    private Exception WrongType(int index, string type) => Wrong(index, $"is not of type '{type}'");

    private Exception Wrong(int index, string reason) =>
        _call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{operation}' on '{owner}': parameter {index + 1} {reason}.");
}
