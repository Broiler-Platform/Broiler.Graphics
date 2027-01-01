using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>Memory of the graphics card that holds vertices or indices. In WebGL 2, it can also hold uniforms and pixels.</summary>
public sealed class WebGLBuffer : WebGLObject
{
    internal WebGLBuffer(WebGLContext context, uint name) : base(context, name)
    {
    }

    /// <summary>
    /// Whether it was first bound to <c>ELEMENT_ARRAY_BUFFER</c>. A buffer holds either indices or something else, and never
    /// changes from one to the other (WebGL 1.0, 6.1; WebGL 2.0, 6.1).
    /// </summary>
    internal bool HoldsIndices { get; set; }

    internal long ByteLength { get; set; }

    /// <summary>
    /// How many objects for transform feedback fill it or are to go on with that. Until they end, it is of no use for anything
    /// else, and the driver keeps it, even if the page deletes it.
    /// </summary>
    internal int Captures { get; set; }

    internal uint Usage { get; set; } = GL_STATIC_DRAW;

    /// <summary>
    /// A copy of the indices, or null. Only some devices need it, above all those without robust buffer access: there, an
    /// index beyond the vertices would make the driver read memory that is none of its business.
    /// </summary>
    internal IndexData? Indices { get; set; }
}

/// <summary>The content of an index buffer, and the greatest index in the parts of it that were drawn.</summary>
/// <param name="restarts">Whether the greatest number of a type is no index, but begins a new line or strip. That is so in WebGL 2.</param>
internal sealed class IndexData(bool restarts)
{
    /// <summary>Pages draw the same few ranges again and again. One that does not is not worth remembering.</summary>
    private const int MostRanges = 256;

    private readonly Dictionary<(uint Type, long Offset, int Count), long> _greatest = [];
    private byte[] _bytes = [];

    /// <summary>Replaces everything by zeros.</summary>
    public void Reset(long size)
    {
        _bytes = new byte[size];
        _greatest.Clear();
    }

    /// <summary>Replaces a part.</summary>
    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        data.CopyTo(_bytes.AsSpan((int)offset));
        _greatest.Clear();
    }

    /// <summary>Replaces a part by what another buffer has.</summary>
    public void Copy(IndexData source, long from, long to, long size) => Write(to, source._bytes.AsSpan((int)from, (int)size));

    /// <summary>The greatest index in a range that lies inside the buffer, or -1 if there is none.</summary>
    public long GreatestIn(uint type, long offset, int count)
    {
        if (_greatest.TryGetValue((type, offset, count), out long greatest))
            return greatest;

        ReadOnlySpan<byte> bytes = _bytes.AsSpan((int)offset);
        greatest = type switch
        {
            GL_UNSIGNED_BYTE => Greatest(bytes[..count], restarts),
            GL_UNSIGNED_SHORT => Greatest(MemoryMarshal.Cast<byte, ushort>(bytes)[..count], restarts),
            _ => Greatest(MemoryMarshal.Cast<byte, uint>(bytes)[..count], restarts),
        };
        if (_greatest.Count == MostRanges)
            _greatest.Clear();
        _greatest.Add((type, offset, count), greatest);
        return greatest;
    }

    private static long Greatest<T>(ReadOnlySpan<T> indices, bool restarts) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        long greatest = -1;
        foreach (T index in indices)
        {
            if (!restarts || index != T.MaxValue)
                greatest = Math.Max(greatest, long.CreateTruncating(index));
        }

        return greatest;
    }
}
