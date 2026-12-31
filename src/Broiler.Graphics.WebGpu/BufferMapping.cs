using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>A part of a buffer that is mapped. The application works on a copy of it.</summary>
/// <remarks>
/// The copy is ordinary memory of .NET. So nothing bad can come of it if the application goes on using it after the buffer was unmapped, or
/// has gone back. What it writes then is just lost.
/// </remarks>
internal sealed class BufferMapping
{
    private readonly byte[] _bytes;

    // Sorted. They may be empty.
    private readonly List<ByteRange> _ranges = [];

    /// <exception cref="OutOfMemoryException">There is not enough memory for a copy.</exception>
    public BufferMapping(GpuMapMode mode, ByteRange part)
    {
        if (part.Length > (ulong)Array.MaxLength)
            throw new OutOfMemoryException($"No more than {Array.MaxLength} bytes can be mapped at a time, and these are {part.Length}.");

        Mode = mode;
        Part = part;
        _bytes = new byte[part.Length];
    }

    public GpuMapMode Mode { get; }

    /// <summary>Which part of the buffer it is.</summary>
    public ByteRange Part { get; }

    /// <summary>What the application has asked for. It cannot have changed anything else.</summary>
    public IReadOnlyList<ByteRange> Ranges => _ranges;

    /// <summary>The bytes of a range that lies within the part.</summary>
    public Memory<byte> this[ByteRange range] => _bytes.AsMemory((int)(range.Start - Part.Start), (int)range.Length);

    /// <summary>Notes that the application asks for a range.</summary>
    /// <returns>Whether it may have it. No two of them may overlap.</returns>
    public bool TryAdd(ByteRange range)
    {
        int index = _ranges.BinarySearch(range);
        if (index < 0)
            index = ~index;

        // As these are sorted and do not overlap, only the two next to the new one can be in its way. An empty one is in the way if it lies
        // inside of another, and not if it lies at its edge. The specification has it so.
        if ((index > 0 && _ranges[index - 1].End > range.Start) || (index < _ranges.Count && _ranges[index].Start < range.End))
            return false;

        _ranges.Insert(index, range);
        return true;
    }
}
