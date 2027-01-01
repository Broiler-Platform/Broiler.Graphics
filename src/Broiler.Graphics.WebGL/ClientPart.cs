using System;

namespace Broiler.Graphics.WebGL;

/// <summary>A part of the memory of a script. In WebGL 2, a page can say where an operation starts, and how much it takes.</summary>
internal sealed class ClientPart : IWebGLClientMemory
{
    private readonly IWebGLClientMemory _whole;
    private readonly long _start;

    private ClientPart(IWebGLClientMemory whole, long start, long length)
    {
        _whole = whole;
        _start = start;
        ByteLength = length;
    }

    public WebGLElementType ElementType => _whole.ElementType;

    public long ByteLength { get; }

    /// <summary>Finds the part, or answers with null if it does not lie within the array.</summary>
    /// <param name="first">The first element.</param>
    /// <param name="count">How many elements there are, or 0 for all from the first one on.</param>
    public static IWebGLClientMemory? Of(IWebGLClientMemory whole, ulong first, uint count)
    {
        if (first == 0 && count == 0)
            return whole;

        long size = SizeOf(whole.ElementType);
        ulong length = (ulong)(whole.ByteLength / size);
        if (first > length || count > length - first)
            return null;
        return new ClientPart(whole, (long)first * size, (count == 0 ? (long)(length - first) : count) * size);
    }

    public void CopyTo(long offset, Span<byte> destination) => _whole.CopyTo(_start + offset, destination);

    public void CopyFrom(long offset, ReadOnlySpan<byte> source) => _whole.CopyFrom(_start + offset, source);

    /// <summary>The size of an element. A <c>DataView</c> counts in bytes.</summary>
    public static int SizeOf(WebGLElementType type) => type switch
    {
        WebGLElementType.Int16 or WebGLElementType.Uint16 or WebGLElementType.Float16 => 2,
        WebGLElementType.Int32 or WebGLElementType.Uint32 or WebGLElementType.Float32 => 4,
        WebGLElementType.Float64 or WebGLElementType.BigInt64 or WebGLElementType.BigUint64 => 8,
        _ => 1,
    };
}
