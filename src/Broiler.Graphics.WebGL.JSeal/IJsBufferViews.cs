using Broiler.JSeal;
using System;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Looks at buffers and views of scripts, and copies parts of them. This is what the layer has asked
/// Broiler.JSeal for (docs/webgl/roadmap.md, U-3). When JSeal has it, this interface and its only
/// implementation go away.
/// </summary>
internal interface IJsBufferViews
{
    /// <summary>
    /// Says what a value is, if it is an <c>ArrayBuffer</c>, a <c>SharedArrayBuffer</c>, a typed array or a
    /// <c>DataView</c>. No code of the page runs.
    /// </summary>
    bool TryDescribe(JsValue value, out JsBufferRange range);

    /// <summary>Copies bytes out. The offset counts from the start of the view.</summary>
    JsBufferStatus CopyOut(JsValue value, long byteOffset, Span<byte> destination);

    /// <summary>Copies bytes in. The offset counts from the start of the view.</summary>
    JsBufferStatus CopyIn(JsValue value, long byteOffset, ReadOnlySpan<byte> source);
}

/// <summary>A buffer, or the part of one that a view shows.</summary>
/// <param name="Element">What the script takes the bytes for.</param>
/// <param name="ByteLength">How many bytes there are. A buffer that is detached has none.</param>
/// <param name="IsShared">Whether the memory is a <c>SharedArrayBuffer</c>.</param>
/// <param name="IsResizable">
/// Whether the buffer can change its size. Web IDL lets no operation of WebGL take such a buffer.
/// </param>
internal readonly record struct JsBufferRange(JsBufferElement Element, long ByteLength, bool IsShared, bool IsResizable);

/// <summary>What came of copying.</summary>
internal enum JsBufferStatus
{
    /// <summary>All bytes were copied.</summary>
    Ok,

    /// <summary>The value is no buffer, or the range does not lie inside it. Nothing was copied.</summary>
    OutOfRange,
}

/// <summary>The kinds of buffers and views.</summary>
internal enum JsBufferElement
{
    /// <summary>The buffer itself, shared or not.</summary>
    ArrayBuffer,
    DataView,
    Int8Array,
    Uint8Array,
    Uint8ClampedArray,
    Int16Array,
    Uint16Array,
    Int32Array,
    Uint32Array,
    Float16Array,
    Float32Array,
    Float64Array,
    BigInt64Array,
    BigUint64Array,
}
