using Broiler.JSeal;
using System;
using System.Diagnostics.CodeAnalysis;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Makes do with what JSeal has now: it can copy an <c>ArrayBuffer</c> as a whole, and create one. So every
/// copy takes as long as the buffer behind the view is large, and there is no way to a
/// <c>SharedArrayBuffer</c>.
/// </summary>
internal sealed class InterimBufferViews(IJsRealm realm, JsIntrinsics intrinsics) : IJsBufferViews
{
    public bool TryDescribe(JsValue value, out JsBufferRange range) => TryDescribe(value, out range, out _, out _);

    public JsBufferStatus CopyOut(JsValue value, long byteOffset, Span<byte> destination)
    {
        if (!TryDescribe(value, out JsBufferRange range, out JsValue buffer, out long start) || !IsInside(byteOffset, destination.Length, range) ||
            !realm.TryGetArrayBufferBytes(buffer, out byte[]? bytes))
        {
            return JsBufferStatus.OutOfRange;
        }

        bytes.AsSpan((int)(start + byteOffset), destination.Length).CopyTo(destination);
        return JsBufferStatus.Ok;
    }

    public JsBufferStatus CopyIn(JsValue value, long byteOffset, ReadOnlySpan<byte> source)
    {
        if (!TryDescribe(value, out JsBufferRange range, out JsValue buffer, out long start) || !IsInside(byteOffset, source.Length, range))
            return JsBufferStatus.OutOfRange;

        JsValue target = realm.Construct(intrinsics.Uint8Array, [buffer, JsValue.Number(start + byteOffset), JsValue.Number(source.Length)]);
        realm.Invoke(intrinsics.TypedArraySet, target, [realm.Construct(intrinsics.Uint8Array, [realm.NewArrayBuffer(source)])]);
        return JsBufferStatus.Ok;
    }

    /// <param name="buffer">The buffer behind a view, or the value itself.</param>
    /// <param name="start">Where the view starts in it.</param>
    private bool TryDescribe(JsValue value, out JsBufferRange range, out JsValue buffer, out long start)
    {
        (range, buffer, start) = (default, default, 0);

        // Lists of numbers come here often, and there is no cheap way to ask about them.
        if (!value.IsObject || value.IsArray || value.IsFunction)
            return false;

        JsBufferElement element;
        long length;
        if (realm.Invoke(intrinsics.TypedArrayTag, value).AsString is { } name)
        {
            element = Find(name);
            buffer = realm.Invoke(intrinsics.TypedArrayBuffer, value);
            start = (long)realm.Invoke(intrinsics.TypedArrayByteOffset, value).AsNumber;
            length = (long)realm.Invoke(intrinsics.TypedArrayByteLength, value).AsNumber;
        }
        else if (TryInvoke(intrinsics.ArrayBufferByteLength, value, out JsValue size) || TryInvoke(intrinsics.SharedArrayBufferByteLength, value, out size))
        {
            element = JsBufferElement.ArrayBuffer;
            buffer = value;
            length = (long)size.AsNumber;
        }
        else if (TryInvoke(intrinsics.DataViewBuffer, value, out buffer))
        {
            // These two throw if the buffer is detached. Then there is nothing left.
            element = JsBufferElement.DataView;
            bool isAttached = TryInvoke(intrinsics.DataViewByteOffset, value, out JsValue offset) & TryInvoke(intrinsics.DataViewByteLength, value, out size);
            (start, length) = isAttached ? ((long)offset.AsNumber, (long)size.AsNumber) : (0, 0);
        }
        else
            return false;

        // A shared buffer has no such property, and asking for it throws.
        bool isShared = !TryInvoke(intrinsics.ArrayBufferResizable, buffer, out JsValue isResizable);
        range = new JsBufferRange(element, length, isShared, !isShared && isResizable.AsBoolean);
        return true;
    }

    /// <summary>Asks the engine something that it answers with an exception if the value is of another kind.</summary>
    private bool TryInvoke(JsValue getter, JsValue value, [NotNullWhen(true)] out JsValue answer)
    {
        try
        {
            answer = realm.Invoke(getter, value);
            return true;
        }
        catch (JsEngineException)
        {
            answer = default;
            return false;
        }
    }

    private static JsBufferElement Find(string name) => name switch
    {
        "Int8Array" => JsBufferElement.Int8Array,
        "Uint8Array" => JsBufferElement.Uint8Array,
        "Uint8ClampedArray" => JsBufferElement.Uint8ClampedArray,
        "Int16Array" => JsBufferElement.Int16Array,
        "Uint16Array" => JsBufferElement.Uint16Array,
        "Int32Array" => JsBufferElement.Int32Array,
        "Uint32Array" => JsBufferElement.Uint32Array,
        "Float16Array" => JsBufferElement.Float16Array,
        "Float32Array" => JsBufferElement.Float32Array,
        "Float64Array" => JsBufferElement.Float64Array,
        "BigInt64Array" => JsBufferElement.BigInt64Array,
        "BigUint64Array" => JsBufferElement.BigUint64Array,
        _ => throw new InvalidOperationException($"The engine has a typed array with the unknown name {name}."),
    };

    private static bool IsInside(long offset, int count, JsBufferRange range) => offset >= 0 && offset + count <= range.ByteLength;
}
