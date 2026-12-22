using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// A block of device pixels, its first and last columns and rows included. Empty when a last comes
/// before its first.
/// </summary>
internal readonly record struct BPixelBox(int MinX, int MinY, int MaxX, int MaxY)
{
    public static BPixelBox Everything => new(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);

    public static BPixelBox Empty => new(0, 0, -1, -1);

    public bool IsEmpty => MaxX < MinX || MaxY < MinY;

    public int Width => MaxX - MinX + 1;

    public int Height => MaxY - MinY + 1;

    /// <summary>The pixels an area reaches into at all.</summary>
    public static BPixelBox Touching(double left, double top, double right, double bottom) =>
        new((int)Math.Floor(left), (int)Math.Floor(top), (int)(Math.Ceiling(right) - 1), (int)(Math.Ceiling(bottom) - 1));

    /// <inheritdoc cref="Touching(double, double, double, double)"/>
    public static BPixelBox Touching(RectangleF area) => Touching(area.Left, area.Top, area.Right, area.Bottom);

    /// <summary>
    /// The pixels whose centres a rectangle contains: exactly those, by the comparisons
    /// <see cref="RectangleF.Contains(float, float)"/> makes.
    /// </summary>
    public static BPixelBox CentredIn(RectangleF rect) => new(
        (int)Math.Ceiling(rect.Left - 0.5),
        (int)Math.Ceiling(rect.Top - 0.5),
        (int)(Math.Ceiling(rect.Right - 0.5) - 1),
        (int)(Math.Ceiling(rect.Bottom - 0.5) - 1));

    public BPixelBox Intersect(BPixelBox other) => new(
        Math.Max(MinX, other.MinX), Math.Max(MinY, other.MinY), Math.Min(MaxX, other.MaxX), Math.Min(MaxY, other.MaxY));

    /// <summary>The smallest block that holds both.</summary>
    public BPixelBox Union(BPixelBox other) => IsEmpty ? other : other.IsEmpty ? this : new(
        Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));
}

/// <summary>
/// The clip a <see cref="BCanvas"/> draws under: rectangles, square or rounded, that each admit or
/// exclude the pixels whose centres they contain.
/// </summary>
/// <remarks>
/// A square rectangle that admits is exactly a block of pixels. The stack keeps the intersection of
/// those blocks, and a draw confined to it (<see cref="Box"/>) has nothing left to ask them; only
/// what a block cannot express — rounded corners and exclusions — is asked about pixels, in
/// <see cref="NextRun"/>.
/// </remarks>
internal sealed class BClipStack
{
    /// <param name="Shapes">How many of <see cref="_shapes"/> are in force.</param>
    /// <param name="OneRunPerRow">Whether all of them leave a row in one piece.</param>
    private readonly record struct Level(BPixelBox Box, int Shapes, bool OneRunPerRow);

    private readonly Stack<Level> _outer = new();
    private readonly List<ClipOperation> _shapes = [];
    private Level _current = new(BPixelBox.Everything, 0, OneRunPerRow: true);

    public int Count => _outer.Count;

    /// <summary>Holds every pixel the clip admits.</summary>
    public BPixelBox Box => _current.Box;

    public void Push(ClipOperation operation)
    {
        _outer.Push(_current);
        if (operation.IsRounded || operation.IsExclude)
            _shapes.Add(operation);

        _current = new Level(
            operation.IsExclude ? _current.Box : _current.Box.Intersect(BPixelBox.CentredIn(operation.Rect)),
            _shapes.Count,
            _current.OneRunPerRow && operation.LeavesOneRunPerRow);
    }

    /// <summary>Pops back to an earlier <see cref="Count"/>.</summary>
    public void PopTo(int count)
    {
        while (_outer.Count > count)
            _current = _outer.Pop();

        _shapes.RemoveRange(_current.Shapes, _shapes.Count - _current.Shapes);
    }

    /// <summary>
    /// Finds the next run of admitted pixels in a row of <see cref="Box"/>, between the columns
    /// <paramref name="start"/> and <paramref name="limit"/>.
    /// </summary>
    /// <param name="start">Where to look from; becomes the run's first column.</param>
    /// <param name="limit">Where to stop, which may come closer as pixels are ruled out.</param>
    /// <param name="end">One past the run's last column, and where to look from next.</param>
    /// <remarks>
    /// A rounded rectangle is convex, so any number of them leave at most one run in a row, and only
    /// its two ends have to be looked for. An exclusion can cut a row in two, so under one every
    /// pixel is asked about.
    /// </remarks>
    public bool NextRun(int y, ref int start, ref int limit, out int end)
    {
        end = limit;
        if (_shapes.Count > 0)
        {
            while (start < limit && !IsAdmitted(start, y))
                start++;

            if (_current.OneRunPerRow)
            {
                while (limit > start && !IsAdmitted(limit - 1, y))
                    limit--;
                end = limit;
            }
            else
            {
                end = start;
                while (end < limit && IsAdmitted(end, y))
                    end++;
            }
        }

        return start < end;
    }

    private bool IsAdmitted(int x, int y)
    {
        foreach (ref readonly ClipOperation shape in CollectionsMarshal.AsSpan(_shapes))
        {
            if (shape.Contains(x + 0.5f, y + 0.5f) == shape.IsExclude)
                return false;
        }

        return true;
    }
}

/// <summary>
/// One clip rectangle, with a horizontal and a vertical radius for each corner. A corner is square
/// unless both of its radii are positive.
/// </summary>
internal readonly record struct ClipOperation(RectangleF Rect, bool IsExclude,
    float CornerNw = 0, float CornerNwY = 0, float CornerNe = 0, float CornerNeY = 0,
    float CornerSe = 0, float CornerSeY = 0, float CornerSw = 0, float CornerSwY = 0)
{
    public bool IsRounded =>
        (CornerNw > 0 && CornerNwY > 0) || (CornerNe > 0 && CornerNeY > 0)
        || (CornerSe > 0 && CornerSeY > 0) || (CornerSw > 0 && CornerSwY > 0);

    /// <summary>
    /// Whether what this admits of any row is one run of pixels: true of every shape that admits,
    /// unless two corners on the same side are so tall that they overlap.
    /// </summary>
    public bool LeavesOneRunPerRow =>
        !IsExclude && CornerNwY + CornerSwY <= Rect.Height && CornerNeY + CornerSeY <= Rect.Height;

    /// <summary>Whether a point is inside the shape.</summary>
    /// <remarks>
    /// <para>
    /// Only the four corner boxes are curved — a corner box spanning that corner's two radii —
    /// and a point inside one is inside the shape only if it is inside that corner's ellipse.
    /// Everything else within the rect is simply inside. A zero radius makes its corner box
    /// empty, so that corner stays square with no special case.
    /// </para>
    /// <para>
    /// This replaces a test that asked whether the point lay in a horizontal or vertical band
    /// between opposing radii. Those bands span the whole box as soon as the opposing corner is
    /// square: with only a top-left radius set, the "between the bottom corners" band covered
    /// every row, so the shape reported itself as the full rectangle and a single rounded corner
    /// clipped nothing. It only clipped correctly when all four corners were rounded.
    /// </para>
    /// </remarks>
    public bool Contains(float x, float y)
    {
        if (!Rect.Contains(x, y))
            return false;

        if (x < Rect.Left + CornerNw && y < Rect.Top + CornerNwY)
            return InEllipse(x, y, Rect.Left + CornerNw, Rect.Top + CornerNwY, CornerNw, CornerNwY);

        if (x > Rect.Right - CornerNe && y < Rect.Top + CornerNeY)
            return InEllipse(x, y, Rect.Right - CornerNe, Rect.Top + CornerNeY, CornerNe, CornerNeY);

        if (x > Rect.Right - CornerSe && y > Rect.Bottom - CornerSeY)
            return InEllipse(x, y, Rect.Right - CornerSe, Rect.Bottom - CornerSeY, CornerSe, CornerSeY);

        if (x < Rect.Left + CornerSw && y > Rect.Bottom - CornerSwY)
            return InEllipse(x, y, Rect.Left + CornerSw, Rect.Bottom - CornerSwY, CornerSw, CornerSwY);

        return true;
    }

    private static bool InEllipse(float x, float y, float centerX, float centerY, float radiusX, float radiusY)
    {
        float dx = (x - centerX) / radiusX;
        float dy = (y - centerY) / radiusY;

        return ((dx * dx) + (dy * dy)) <= 1f;
    }
}
