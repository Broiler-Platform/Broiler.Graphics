using Broiler.JSeal;
using System;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// The arguments of an operation, converted by the rules of Web IDL. Converting can run code of the page, so
/// it has to go from the first argument to the last.
/// </summary>
internal readonly ref struct WebGLArguments(WebGLBinding binding, JsCall call, string operation)
{
    private const double TwoTo32 = 4294967296.0;
    private const double TwoTo63 = 9223372036854775808.0;
    private const double TwoTo64 = 18446744073709551616.0;

    private readonly JsCall _call = call;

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
    public JsClientMemory? ViewOrNull(int index)
    {
        if (_call[index].IsNullish)
            return null;
        return TryDescribe(index, out JsBufferRange range) && range.Element != JsBufferElement.ArrayBuffer
            ? new JsClientMemory(binding.Views, _call[index], range)
            : throw WrongType(index, "ArrayBufferView");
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
        _call.Realm.Error(JsErrorKind.TypeError, $"Failed to execute '{operation}' on 'WebGLRenderingContext': parameter {index + 1} {reason}.");
}
