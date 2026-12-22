using System;
using System.Collections.Generic;
using System.Drawing;

namespace Broiler.Graphics.Text;

/// <summary>A glyph's closed contours, in font units, and the box around them.</summary>
internal sealed class GlyphOutline
{
    public static GlyphOutline Empty { get; } = new([]);

    public GlyphOutline(List<PointF[]> contours)
    {
        Contours = contours;

        float minX = float.PositiveInfinity;
        float minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float maxY = float.NegativeInfinity;
        foreach (PointF[] contour in contours)
        {
            foreach (PointF point in contour)
            {
                minX = Math.Min(minX, point.X);
                minY = Math.Min(minY, point.Y);
                maxX = Math.Max(maxX, point.X);
                maxY = Math.Max(maxY, point.Y);
            }
        }

        Bounds = minX <= maxX ? RectangleF.FromLTRB(minX, minY, maxX, maxY) : RectangleF.Empty;
    }

    public List<PointF[]> Contours { get; }

    /// <summary>Empty for a glyph that draws nothing, such as a space.</summary>
    public RectangleF Bounds { get; }
}
