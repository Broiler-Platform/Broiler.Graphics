using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>Memory of the graphics card that holds vertices or indices.</summary>
public sealed class WebGLBuffer : WebGLObject
{
    internal WebGLBuffer(WebGLContext context, uint name) : base(context, name)
    {
    }

    /// <summary>
    /// The target that it was first bound to, or 0. A buffer holds vertices or indices, and never changes
    /// from one to the other (WebGL 1.0, 6.1).
    /// </summary>
    internal uint Target { get; set; }

    internal long ByteLength { get; set; }

    internal uint Usage { get; set; } = GL_STATIC_DRAW;

    /// <summary>
    /// A copy of the indices, or null. Only a device without robust buffer access needs it: there, an index
    /// beyond the vertices would make the driver read memory that is none of its business.
    /// </summary>
    internal IndexData? Indices { get; set; }
}

/// <summary>The content of an index buffer, and the greatest index in the parts of it that were drawn.</summary>
internal sealed class IndexData
{
    /// <summary>Pages draw the same few ranges again and again. One that does not is not worth remembering.</summary>
    private const int MostRanges = 256;

    private readonly Dictionary<(uint Type, long Offset, int Count), uint> _greatest = [];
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

    /// <summary>The greatest index in a range that lies inside the buffer.</summary>
    public uint GreatestIn(uint type, long offset, int count)
    {
        if (_greatest.TryGetValue((type, offset, count), out uint greatest))
            return greatest;

        ReadOnlySpan<byte> bytes = _bytes.AsSpan((int)offset);
        greatest = type switch
        {
            GL_UNSIGNED_BYTE => Greatest(bytes[..count]),
            GL_UNSIGNED_SHORT => Greatest(MemoryMarshal.Cast<byte, ushort>(bytes)[..count]),
            _ => Greatest(MemoryMarshal.Cast<byte, uint>(bytes)[..count]),
        };
        if (_greatest.Count == MostRanges)
            _greatest.Clear();
        _greatest.Add((type, offset, count), greatest);
        return greatest;
    }

    private static uint Greatest(ReadOnlySpan<byte> indices)
    {
        byte greatest = 0;
        foreach (byte index in indices)
            greatest = Math.Max(greatest, index);
        return greatest;
    }

    private static uint Greatest(ReadOnlySpan<ushort> indices)
    {
        ushort greatest = 0;
        foreach (ushort index in indices)
            greatest = Math.Max(greatest, index);
        return greatest;
    }

    private static uint Greatest(ReadOnlySpan<uint> indices)
    {
        uint greatest = 0;
        foreach (uint index in indices)
            greatest = Math.Max(greatest, index);
        return greatest;
    }
}
