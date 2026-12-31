using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>Some bytes of a buffer, from one offset up to another. The last one does not belong to it.</summary>
internal readonly record struct ByteRange(ulong Start, ulong End) : IComparable<ByteRange>
{
    public ulong Length => End - Start;

    public int CompareTo(ByteRange other) => Start != other.Start ? Start.CompareTo(other.Start) : End.CompareTo(other.End);
}

/// <summary>Keeps count of which bytes were ever written. All others are to read as zero, whatever is in the memory there.</summary>
internal sealed class WrittenBytes
{
    // Sorted, and no two of them touch. Mostly there is one, for the whole buffer.
    private readonly List<ByteRange> _ranges = [];

    public void Add(ByteRange range)
    {
        if (range.Length == 0)
            return;

        // The first one that reaches as far as the new one, and all that begin before that ends, become one with it.
        int first = _ranges.FindIndex(written => written.End >= range.Start);
        if (first < 0)
        {
            _ranges.Add(range);
            return;
        }

        int next = first;
        while (next < _ranges.Count && _ranges[next].Start <= range.End)
        {
            range = new ByteRange(Math.Min(range.Start, _ranges[next].Start), Math.Max(range.End, _ranges[next].End));
            next++;
        }

        _ranges.RemoveRange(first, next - first);
        _ranges.Insert(first, range);
    }

    /// <summary>What was written of a part of the buffer.</summary>
    public IEnumerable<ByteRange> Within(ByteRange part)
    {
        foreach (ByteRange written in _ranges)
        {
            var common = new ByteRange(Math.Max(part.Start, written.Start), Math.Min(part.End, written.End));
            if (common.Start < common.End)
                yield return common;
        }
    }
}
