using Broiler.JSeal;
using System;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// A buffer or a view of a script, for the core. It has to be made after the last argument of a call is
/// converted: converting can run code of the page, and that could change the buffer. From then on until the
/// core has copied, no code of the page runs.
/// </summary>
internal sealed class JsClientMemory(IJsBufferViews views, JsValue value, JsBufferRange range) : IWebGLClientMemory
{
    public WebGLElementType ElementType => range.Element switch
    {
        JsBufferElement.Int8Array => WebGLElementType.Int8,
        JsBufferElement.Uint8Array => WebGLElementType.Uint8,
        JsBufferElement.Uint8ClampedArray => WebGLElementType.Uint8Clamped,
        JsBufferElement.Int16Array => WebGLElementType.Int16,
        JsBufferElement.Uint16Array => WebGLElementType.Uint16,
        JsBufferElement.Int32Array => WebGLElementType.Int32,
        JsBufferElement.Uint32Array => WebGLElementType.Uint32,
        JsBufferElement.Float16Array => WebGLElementType.Float16,
        JsBufferElement.Float32Array => WebGLElementType.Float32,
        JsBufferElement.Float64Array => WebGLElementType.Float64,
        JsBufferElement.BigInt64Array => WebGLElementType.BigInt64,
        JsBufferElement.BigUint64Array => WebGLElementType.BigUint64,
        _ => WebGLElementType.None,
    };

    public long ByteLength => range.ByteLength;

    public void CopyTo(long offset, Span<byte> destination) => Expect(views.CopyOut(value, offset, destination));

    public void CopyFrom(long offset, ReadOnlySpan<byte> source) => Expect(views.CopyIn(value, offset, source));

    /// <summary>
    /// The core stays within the length, and nobody else has run since it was asked for. So this cannot fail.
    /// If it did, a block of memory with unknown content would go to the driver or stay with the script.
    /// </summary>
    private static void Expect(JsBufferStatus status)
    {
        if (status != JsBufferStatus.Ok)
            throw new InvalidOperationException("The memory of a script has changed in the middle of a call.");
    }
}
