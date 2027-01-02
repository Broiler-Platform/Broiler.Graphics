using System;

namespace Broiler.Graphics.WebGL;

/// <summary>Some pixels of a row or a column, one next to the other.</summary>
internal readonly record struct PixelRange(int First, int Length)
{
    /// <summary>
    /// What a blit has to change: the pixels that lie within the target and whose centre comes from within the source.
    /// Everything is counted exactly, because a centre can lie right on the edge.
    /// </summary>
    /// <param name="sourceSize">How many pixels the source has in this direction.</param>
    /// <param name="targetSize">How many the target has.</param>
    public static PixelRange OfBlit(int source0, int source1, int sourceSize, int target0, int target1, int targetSize)
    {
        // The centre of pixel p comes from source0 + (p + 1/2 - target0) * scale, and scale is (source1 - source0) /
        // (target1 - target0). Times 2 * (target1 - target0), all of this is whole: slope * p + start.
        long whole = (long)target1 - target0;
        long part = (long)source1 - source0;
        if (whole == 0 || part == 0)
            return default;

        Int128 slope = 2 * (Int128)part;
        Int128 start = (2 * (Int128)source0 * whole) + ((1 - (2 * (Int128)target0)) * part);
        Int128 end = 2 * (Int128)sourceSize * whole;
        if (whole < 0)
            (slope, start, end) = (-slope, -start, -end);

        // 0 <= slope * p + start < end
        (Int128 first, Int128 last) = slope > 0
            ? (Ceiling(-start, slope), Ceiling(end - start, slope))
            : (Floor(start - end, -slope) + 1, Floor(start, -slope) + 1);
        first = Int128.Max(first, Math.Max(0, Math.Min(target0, target1)));
        last = Int128.Min(last, Math.Min(targetSize, Math.Max(target0, target1)));
        return last <= first ? default : new PixelRange((int)first, (int)(last - first));
    }

    /// <summary>What of it lies between two pixels.</summary>
    public PixelRange Intersect(long from, long to)
    {
        long first = Math.Max(First, from);
        long last = Math.Min((long)First + Length, to);
        return last <= first ? default : new PixelRange((int)first, (int)(last - first));
    }

    private static Int128 Floor(Int128 value, Int128 by)
    {
        Int128 result = value / by;
        return value % by < 0 ? result - 1 : result;
    }

    private static Int128 Ceiling(Int128 value, Int128 by) => -Floor(-value, by);
}
