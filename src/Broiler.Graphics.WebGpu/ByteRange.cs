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
        if (range.Length == 0 || Includes(range))
            return;

        // The first one that reaches as far as the new one, and all that begin before that ends, become one with it.
        int first = FindFrom(range.Start), next = first;
        while (next < _ranges.Count && _ranges[next].Start <= range.End)
        {
            range = new ByteRange(Math.Min(range.Start, _ranges[next].Start), Math.Max(range.End, _ranges[next].End));
            next++;
        }

        _ranges.RemoveRange(first, next - first);
        _ranges.Insert(first, range);
    }

    /// <summary>Forgets everything, as if nothing was ever written.</summary>
    public void Clear() => _ranges.Clear();

    /// <summary>Whether all of a part of the buffer was written. The part is not empty.</summary>
    public bool Includes(ByteRange part)
    {
        int index = FindFrom(part.Start);
        return index < _ranges.Count && _ranges[index].Start <= part.Start && _ranges[index].End >= part.End;
    }

    /// <summary>What was written of a part of the buffer.</summary>
    public IEnumerable<ByteRange> FindWritten(ByteRange part)
    {
        for (int i = FindFrom(part.Start); i < _ranges.Count && _ranges[i].Start < part.End; i++)
        {
            var common = new ByteRange(Math.Max(part.Start, _ranges[i].Start), Math.Min(part.End, _ranges[i].End));
            if (common.Start < common.End)
                yield return common;
        }
    }

    /// <summary>What was never written of it.</summary>
    public IEnumerable<ByteRange> FindUnwritten(ByteRange part)
    {
        ulong start = part.Start;
        foreach (ByteRange written in FindWritten(part))
        {
            if (start < written.Start)
                yield return new ByteRange(start, written.Start);
            start = written.End;
        }

        if (start < part.End)
            yield return new ByteRange(start, part.End);
    }

    /// <summary>The index of the first range that ends at an offset or after it.</summary>
    private int FindFrom(ulong offset)
    {
        int low = 0, high = _ranges.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_ranges[middle].End < offset)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }
}
