using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Broiler.Graphics.Tests;

/// <summary>The drawing calls <see cref="BCanvas"/> and <see cref="ReferenceCanvas"/> have in common.</summary>
internal interface IRasterCanvas
{
    void Save();
    void Restore();
    void Translate(float dx, float dy);
    void Scale(float scale);
    void Clear(BColor color);
    void PushClip(RectangleF rect);
    void PushClipExclude(RectangleF rect);
    void PushClipRounded(RectangleF rect, double[] radii);
    void PushClipExcludeRounded(RectangleF rect, double[] radii);
    void PopClip();
    void SaveOpacityLayer(float opacity);
    void RestoreOpacityLayer();
    void SaveBlendLayer(BCanvas.BlendMode mode);
    void RestoreBlendLayer();
    void FillRect(RectangleF rect, BColor color);
    void DrawRectangleStroke(RectangleF rect, BColor color, float width);
    void FillRoundedRect(RectangleF rect, BColor color, float radiusX, float radiusY);
    void DrawRoundedRectangleStroke(RectangleF rect, BColor color, float radiusX, float radiusY, float width);
    void DrawLine(PointF start, PointF end, BColor color, float width);
    void DrawPathStroke(PointF[] points, BColor color, float width);
    void FillPolygon(PointF[] points, BColor color);
    void FillGlyphContours(IReadOnlyList<PointF[]> contours, BColor color);
    void DrawBitmap(BBitmap source, RectangleF destination, RectangleF sourceRect);
    void DrawPicture(BBitmap source, bool isPremultiplied, RectangleF destination, RectangleF sourceRect, float opacity, BImageSampling sampling);
    void FillRectTiled(BBitmap source, RectangleF destination, RectangleF sourceRect, PointF origin);
    void FillLinearGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float angle);
    void FillRadialGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float centerX, float centerY);
    void FillConicGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float centerX, float centerY, float fromAngle);
}

/// <summary>Passes every call on to the canvas being tested.</summary>
internal sealed class TestedCanvas(BCanvas canvas) : IRasterCanvas
{
    public void Save() => canvas.Save();
    public void Restore() => canvas.Restore();
    public void Translate(float dx, float dy) => canvas.Translate(dx, dy);
    public void Scale(float scale) => canvas.Scale(scale);
    public void Clear(BColor color) => canvas.Clear(color);
    public void PushClip(RectangleF rect) => canvas.PushClip(rect);
    public void PushClipExclude(RectangleF rect) => canvas.PushClipExclude(rect);
    public void PushClipRounded(RectangleF rect, double[] r) => canvas.PushClipRounded(rect, r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7]);
    public void PushClipExcludeRounded(RectangleF rect, double[] r) => canvas.PushClipExcludeRounded(rect, r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7]);
    public void PopClip() => canvas.PopClip();
    public void SaveOpacityLayer(float opacity) => canvas.SaveOpacityLayer(opacity);
    public void RestoreOpacityLayer() => canvas.RestoreOpacityLayer();
    public void SaveBlendLayer(BCanvas.BlendMode mode) => canvas.SaveBlendLayer(mode);
    public void RestoreBlendLayer() => canvas.RestoreBlendLayer();
    public void FillRect(RectangleF rect, BColor color) => canvas.FillRect(rect, color);
    public void DrawRectangleStroke(RectangleF rect, BColor color, float width) => canvas.DrawRectangleStroke(rect, color, width);
    public void FillRoundedRect(RectangleF rect, BColor color, float radiusX, float radiusY) => canvas.FillRoundedRect(rect, color, radiusX, radiusY);
    public void DrawRoundedRectangleStroke(RectangleF rect, BColor color, float radiusX, float radiusY, float width) => canvas.DrawRoundedRectangleStroke(rect, color, radiusX, radiusY, width);
    public void DrawLine(PointF start, PointF end, BColor color, float width) => canvas.DrawLine(start, end, color, width);
    public void DrawPathStroke(PointF[] points, BColor color, float width) => canvas.DrawPathStroke(points, color, width);
    public void FillPolygon(PointF[] points, BColor color) => canvas.FillPolygon(points, color);
    public void FillGlyphContours(IReadOnlyList<PointF[]> contours, BColor color) => canvas.FillGlyphContours(contours, color);
    public void DrawBitmap(BBitmap source, RectangleF destination, RectangleF sourceRect) => canvas.DrawBitmap(source, destination, sourceRect);
    public void DrawPicture(BBitmap source, bool isPremultiplied, RectangleF destination, RectangleF sourceRect, float opacity, BImageSampling sampling) =>
        canvas.DrawPicture(source, isPremultiplied, destination, sourceRect, opacity, sampling);
    public void FillRectTiled(BBitmap source, RectangleF destination, RectangleF sourceRect, PointF origin) => canvas.FillRectTiled(source, destination, sourceRect, origin);
    public void FillLinearGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float angle) => canvas.FillLinearGradientRect(rect, colors, positions, angle);
    public void FillRadialGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float centerX, float centerY) => canvas.FillRadialGradientRect(rect, colors, positions, centerX, centerY);
    public void FillConicGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float centerX, float centerY, float fromAngle) => canvas.FillConicGradientRect(rect, colors, positions, centerX, centerY, fromAngle);
}

/// <summary>
/// What a <see cref="BCanvas"/> drawing means, written to be read rather than to be fast.
/// </summary>
/// <remarks>
/// <para>
/// There is one pixel loop, and nothing is skipped, split, remembered or special-cased: every pixel
/// asks every clip, every row asks every edge of a shape, and every blend is the floating-point
/// formula. <see cref="RasterReferenceTests"/> holds the canvas to this byte for byte, so the canvas
/// can be made faster without anyone having to argue that its output stayed the same.
/// </para>
/// <para>
/// It is the definition of the output, not a second opinion on it. A change that means to alter
/// pixels changes this file too.
/// </para>
/// </remarks>
internal sealed class ReferenceCanvas(int width, int height) : IRasterCanvas
{
    private sealed record Layer(BColor[] Pixels, float Opacity, BCanvas.BlendMode Mode);

    private readonly record struct Clip(RectangleF Rect, bool Exclude, float[] Radii);

    private readonly Stack<Layer> _layers = new([new Layer(new BColor[width * height], 1f, BCanvas.BlendMode.normal)]);
    private readonly List<Clip> _clips = [];
    private readonly Stack<(PointF Translation, float Scale, int Clips)> _states = new();
    private PointF _translation;
    private float _scale = 1f;

    public byte[] ToRgba() => [.. _layers.Peek().Pixels.SelectMany(static pixel => new[] { pixel.R, pixel.G, pixel.B, pixel.A })];

    public void Save() => _states.Push((_translation, _scale, _clips.Count));

    public void Restore()
    {
        (_translation, _scale, int clips) = _states.Pop();
        _clips.RemoveRange(clips, _clips.Count - clips);
    }

    public void Translate(float dx, float dy) => _translation = new PointF(_translation.X + dx, _translation.Y + dy);

    public void Scale(float scale) => _scale *= scale;

    public void Clear(BColor color) => Array.Fill(_layers.Peek().Pixels, color);

    // ── Clips ────────────────────────────────────────────────────────────────

    public void PushClip(RectangleF rect) => _clips.Add(new Clip(Map(rect), false, new float[8]));

    public void PushClipExclude(RectangleF rect) => _clips.Add(new Clip(Map(rect), true, new float[8]));

    public void PushClipRounded(RectangleF rect, double[] radii) => _clips.Add(new Clip(Map(rect), false, Map(radii)));

    public void PushClipExcludeRounded(RectangleF rect, double[] radii) => _clips.Add(new Clip(Map(rect), true, Map(radii)));

    public void PopClip() => _clips.RemoveAt(_clips.Count - 1);

    private bool IsVisible(float x, float y) => _clips.All(clip => Contains(clip, x, y) != clip.Exclude);

    /// <summary>Radii run clockwise from the top left, each corner's horizontal one first.</summary>
    private static bool Contains(Clip clip, float x, float y)
    {
        RectangleF rect = clip.Rect;
        float[] r = clip.Radii;
        if (!rect.Contains(x, y))
            return false;
        if (x < rect.Left + r[0] && y < rect.Top + r[1])
            return InEllipse(x, y, rect.Left + r[0], rect.Top + r[1], r[0], r[1]);
        if (x > rect.Right - r[2] && y < rect.Top + r[3])
            return InEllipse(x, y, rect.Right - r[2], rect.Top + r[3], r[2], r[3]);
        if (x > rect.Right - r[4] && y > rect.Bottom - r[5])
            return InEllipse(x, y, rect.Right - r[4], rect.Bottom - r[5], r[4], r[5]);
        if (x < rect.Left + r[6] && y > rect.Bottom - r[7])
            return InEllipse(x, y, rect.Left + r[6], rect.Bottom - r[7], r[6], r[7]);

        return true;
    }

    private static bool InEllipse(float x, float y, float centerX, float centerY, float radiusX, float radiusY)
    {
        float dx = (x - centerX) / radiusX;
        float dy = (y - centerY) / radiusY;
        return (dx * dx) + (dy * dy) <= 1f;
    }

    // ── Layers ───────────────────────────────────────────────────────────────

    public void SaveOpacityLayer(float opacity) => _layers.Push(new Layer(new BColor[width * height], opacity, BCanvas.BlendMode.normal));

    public void SaveBlendLayer(BCanvas.BlendMode mode) => _layers.Push(new Layer(new BColor[width * height], 1f, mode));

    public void RestoreOpacityLayer() => RestoreLayer();

    public void RestoreBlendLayer() => RestoreLayer();

    private void RestoreLayer()
    {
        Layer layer = _layers.Pop();
        BColor[] target = _layers.Peek().Pixels;
        for (int i = 0; i < target.Length; i++)
        {
            BColor source = layer.Pixels[i];
            byte alpha = layer.Opacity < 1f ? (byte)Math.Clamp((int)Math.Round(source.A * layer.Opacity), 0, 255) : source.A;
            target[i] = Blend(new BColor(source.R, source.G, source.B, alpha), target[i], layer.Mode);
        }
    }

    // ── Pixels ───────────────────────────────────────────────────────────────

    /// <summary>Asks <paramref name="colorAt"/> about the centre of every visible pixel the bounds touch.</summary>
    private void Paint(float left, float top, float right, float bottom, Func<float, float, BColor> colorAt) =>
        Paint(left, top, right, bottom, colorAt, static (source, destination) => Blend(source, destination, BCanvas.BlendMode.normal));

    private void Paint(float left, float top, float right, float bottom, Func<float, float, BColor> colorAt, Func<BColor, BColor, BColor> blend)
    {
        BColor[] pixels = _layers.Peek().Pixels;
        for (int y = Math.Max(0, (int)Math.Floor(top)); y < Math.Min(height, (int)Math.Ceiling(bottom)); y++)
        {
            for (int x = Math.Max(0, (int)Math.Floor(left)); x < Math.Min(width, (int)Math.Ceiling(right)); x++)
            {
                if (IsVisible(x + 0.5f, y + 0.5f))
                    pixels[(y * width) + x] = blend(colorAt(x + 0.5f, y + 0.5f), pixels[(y * width) + x]);
            }
        }
    }

    private void Paint(RectangleF bounds, Func<float, float, BColor> colorAt) =>
        Paint(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, colorAt);

    internal static BColor Blend(BColor source, BColor destination, BCanvas.BlendMode mode)
    {
        if (source.A == 0)
            return destination;

        byte Mix(byte s, byte d) => mode switch
        {
            BCanvas.BlendMode.multiply => (byte)(((s * d) + 127) / 255),
            BCanvas.BlendMode.screen => (byte)(255 - ((((255 - s) * (255 - d)) + 127) / 255)),
            BCanvas.BlendMode.darken => Math.Min(s, d),
            BCanvas.BlendMode.lighten => Math.Max(s, d),
            BCanvas.BlendMode.overlay when d < 128 => (byte)(((2 * s * d) + 127) / 255),
            BCanvas.BlendMode.overlay => (byte)Math.Clamp(255 - (((2 * (255 - s) * (255 - d)) + 127) / 255), 0, 255),
            BCanvas.BlendMode.difference => (byte)Math.Abs(s - d),
            BCanvas.BlendMode.plus_lighter => (byte)Math.Min(255, s + d),
            _ => s,
        };

        // Straight-alpha source-over.
        float sourceAlpha = source.A / 255f;
        float destinationAlpha = destination.A / 255f;
        float alpha = sourceAlpha + (destinationAlpha * (1f - sourceAlpha));
        byte Over(byte s, byte d) => (byte)Math.Clamp(
            (int)Math.Round(((Mix(s, d) * sourceAlpha) + (d * destinationAlpha * (1f - sourceAlpha))) / alpha), 0, 255);

        return new BColor(
            Over(source.R, destination.R),
            Over(source.G, destination.G),
            Over(source.B, destination.B),
            (byte)Math.Clamp((int)Math.Round(alpha * 255f), 0, 255));
    }

    /// <summary>
    /// A colour that is multiplied with its alpha, over one that is not. It can be brighter than its alpha allows, and then it adds
    /// its light to what is there. That is how Chromium puts a canvas on a page.
    /// </summary>
    internal static BColor BlendPremultiplied(BColor source, BColor destination)
    {
        float through = destination.A / 255f * (1f - (source.A / 255f));
        float alpha = (source.A / 255f) + through;
        if (alpha == 0f)
            return destination;

        byte Over(byte s, byte d) => (byte)Math.Clamp((int)Math.Round((s + (d * through)) / alpha), 0, 255);

        return new BColor(
            Over(source.R, destination.R),
            Over(source.G, destination.G),
            Over(source.B, destination.B),
            (byte)Math.Clamp((int)Math.Round(alpha * 255f), 0, 255));
    }

    // ── Rectangles, lines and polygons ───────────────────────────────────────

    public void FillRect(RectangleF rect, BColor color) => Paint(Map(rect), (_, _) => color);

    /// <summary>A pixel is painted once, however many of the four sides reach into it.</summary>
    public void DrawRectangleStroke(RectangleF rect, BColor color, float strokeWidth)
    {
        strokeWidth = Math.Max(1f, strokeWidth);
        RectangleF[] sides =
        [
            Map(new RectangleF(rect.X, rect.Y, rect.Width, strokeWidth)),
            Map(new RectangleF(rect.X, rect.Bottom - strokeWidth, rect.Width, strokeWidth)),
            Map(new RectangleF(rect.X, rect.Y, strokeWidth, rect.Height)),
            Map(new RectangleF(rect.Right - strokeWidth, rect.Y, strokeWidth, rect.Height)),
        ];
        Paint(0, 0, width, height, (x, y) => sides.Any(side =>
            x > Math.Floor(side.Left) && x < Math.Ceiling(side.Right) && y > Math.Floor(side.Top) && y < Math.Ceiling(side.Bottom)) ? color : default);
    }

    public void FillRoundedRect(RectangleF rect, BColor color, float radiusX, float radiusY)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        bool rounded = PushRounded(rect, ref radiusX, ref radiusY);
        FillRect(rect, color);
        if (rounded)
            PopClip();
    }

    public void DrawRoundedRectangleStroke(RectangleF rect, BColor color, float radiusX, float radiusY, float strokeWidth)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || strokeWidth <= 0)
            return;

        strokeWidth = Math.Max(1f, strokeWidth);
        if (!PushRounded(rect, ref radiusX, ref radiusY))
        {
            DrawRectangleStroke(rect, color, strokeWidth);
            return;
        }

        var inner = new RectangleF(rect.X + strokeWidth, rect.Y + strokeWidth, Math.Max(0, rect.Width - (strokeWidth * 2)), Math.Max(0, rect.Height - (strokeWidth * 2)));
        double innerX = Math.Max(0f, radiusX - strokeWidth);
        double innerY = Math.Max(0f, radiusY - strokeWidth);
        PushClipExcludeRounded(inner, [innerX, innerY, innerX, innerY, innerX, innerY, innerX, innerY]);
        FillRect(rect, color);
        PopClip();
        PopClip();
    }

    /// <summary>Clips to the rounded shape; false, and no clip, when it has no curve to clip to.</summary>
    private bool PushRounded(RectangleF rect, ref float radiusX, ref float radiusY)
    {
        radiusX = Math.Clamp(radiusX, 0f, rect.Width / 2f);
        radiusY = Math.Clamp(radiusY, 0f, rect.Height / 2f);
        if (radiusX <= 0 || radiusY <= 0)
            return false;

        PushClipRounded(rect, [radiusX, radiusY, radiusX, radiusY, radiusX, radiusY, radiusX, radiusY]);
        return true;
    }

    public void DrawLine(PointF start, PointF end, BColor color, float strokeWidth) => DrawPathStroke([start, end], color, strokeWidth);

    /// <summary>A pixel is painted once, however many of the path's segments pass over it.</summary>
    public void DrawPathStroke(PointF[] points, BColor color, float strokeWidth)
    {
        PointF[] path = [.. points.Select(Map)];
        float radius = Math.Max(0.5f, strokeWidth * _scale / 2f);
        Paint(0, 0, width, height, (x, y) =>
            Enumerable.Range(1, Math.Max(0, path.Length - 1)).Any(i => DistanceToSegment(x, y, path[i - 1], path[i]) <= radius) ? color : default);
    }

    private static float DistanceToSegment(float x, float y, PointF start, PointF end)
    {
        float dx = end.X - start.X;
        float dy = end.Y - start.Y;
        if (Math.Abs(dx) >= float.Epsilon || Math.Abs(dy) >= float.Epsilon)
        {
            float t = Math.Clamp((((x - start.X) * dx) + ((y - start.Y) * dy)) / ((dx * dx) + (dy * dy)), 0f, 1f);
            start = new PointF(start.X + (t * dx), start.Y + (t * dy));
        }

        float awayX = start.X - x;
        float awayY = start.Y - y;
        return (float)Math.Sqrt((awayX * awayX) + (awayY * awayY));
    }

    /// <summary>Even-odd, decided at the pixel's centre.</summary>
    public void FillPolygon(PointF[] points, BColor color)
    {
        PointF[] polygon = [.. points.Select(Map)];
        Paint(polygon.Min(p => p.X), polygon.Min(p => p.Y), polygon.Max(p => p.X), polygon.Max(p => p.Y), (x, y) =>
        {
            bool inside = false;
            for (int i = 0; i < polygon.Length; i++)
            {
                PointF p = polygon[i];
                PointF q = polygon[(i + polygon.Length - 1) % polygon.Length];
                if ((p.Y > y) != (q.Y > y) && x < (((q.X - p.X) * (y - p.Y)) / ((q.Y - p.Y) + float.Epsilon)) + p.X)
                    inside = !inside;
            }

            return inside ? color : default;
        });
    }

    /// <summary>
    /// Nonzero winding. A pixel's coverage is the mean, over four lines through its row, of how much
    /// of its width the shape covers on that line.
    /// </summary>
    public void FillGlyphContours(IReadOnlyList<PointF[]> contours, BColor color)
    {
        const int samples = 4;
        var coverage = new float[width];
        for (int row = 0; row < height; row++)
        {
            Array.Clear(coverage);
            for (int sample = 0; sample < samples; sample++)
            {
                float line = row + ((sample + 0.5f) / samples);
                var crossings = new List<(float X, int Winding)>();
                foreach (PointF[] contour in contours)
                {
                    for (int i = 0; i < contour.Length; i++)
                    {
                        PointF p = Map(contour[i]);
                        PointF q = Map(contour[(i + 1) % contour.Length]);
                        if (line >= Math.Min(p.Y, q.Y) && line < Math.Max(p.Y, q.Y))
                            crossings.Add((p.X + ((line - p.Y) / (q.Y - p.Y) * (q.X - p.X)), q.Y > p.Y ? 1 : -1));
                    }
                }

                crossings.Sort(static (a, b) => a.X.CompareTo(b.X));
                int winding = 0;
                for (int i = 0; i + 1 < crossings.Count; i++)
                {
                    winding += crossings[i].Winding;
                    for (int x = 0; winding != 0 && x < width; x++)
                        coverage[x] += Math.Max(0f, Math.Min(crossings[i + 1].X, x + 1f) - Math.Max(crossings[i].X, x)) * (1f / samples);
                }
            }

            Paint(0, row, width, row + 1, (x, _) =>
                new BColor(color.R, color.G, color.B, (byte)Math.Clamp((int)Math.Round(color.A * Math.Clamp(coverage[(int)x], 0f, 1f)), 0, 255)));
        }
    }

    // ── Images and gradients ─────────────────────────────────────────────────

    public void DrawBitmap(BBitmap source, RectangleF destination, RectangleF sourceRect)
    {
        if (destination.Width <= 0 || destination.Height <= 0 || sourceRect.Width <= 0 || sourceRect.Height <= 0)
            return;

        RectangleF device = Map(destination);
        Paint(device, (x, y) =>
        {
            float u = (x - device.Left) / device.Width;
            float v = (y - device.Top) / device.Height;
            return u is < 0f or >= 1f || v is < 0f or >= 1f
                ? default
                : Sample(source, sourceRect.Left + (u * sourceRect.Width), sourceRect.Top + (v * sourceRect.Height));
        });
    }

    /// <summary>In its own size, a picture is drawn pixel for pixel. In any other, each pixel is a mix of the four around it.</summary>
    public void DrawPicture(BBitmap source, bool isPremultiplied, RectangleF destination, RectangleF sourceRect, float opacity, BImageSampling sampling)
    {
        if (destination.Width <= 0 || destination.Height <= 0 || sourceRect.Width <= 0 || sourceRect.Height <= 0)
            return;

        RectangleF device = Map(destination);
        bool isSmooth = sampling == BImageSampling.Linear
            && (Math.Abs(device.Width - sourceRect.Width) > 0.01f || Math.Abs(device.Height - sourceRect.Height) > 0.01f);
        Func<BColor, BColor, BColor> blend = isPremultiplied || isSmooth
            ? BlendPremultiplied
            : static (source, destination) => Blend(source, destination, BCanvas.BlendMode.normal);
        Paint(device.Left, device.Top, device.Right, device.Bottom, ColorAt, blend);

        BColor ColorAt(float x, float y)
        {
            float u = (x - device.Left) / device.Width;
            float v = (y - device.Top) / device.Height;
            if (u is < 0f or >= 1f || v is < 0f or >= 1f)
                return default;

            (float left, float top) = (sourceRect.Left + (u * sourceRect.Width), sourceRect.Top + (v * sourceRect.Height));
            if (isSmooth)
                return Faded(Mixed(left - 0.5f, top - 0.5f));

            BColor color = Sample(source, left, top);
            return isPremultiplied ? Faded(color) : new BColor(color.R, color.G, color.B, (byte)Math.Round(color.A * opacity));
        }

        BColor Mixed(float x, float y)
        {
            int right = Share(x), bottom = Share(y);
            BColor a = Premultiplied(x, y), b = Premultiplied(x + 1, y), c = Premultiplied(x, y + 1), d = Premultiplied(x + 1, y + 1);
            return new BColor(Mix(a.R, b.R, c.R, d.R), Mix(a.G, b.G, c.G, d.G), Mix(a.B, b.B, c.B, d.B), Mix(a.A, b.A, c.A, d.A));

            static int Share(float place) => (int)(((place - MathF.Floor(place)) * 256f) + 0.5f);
            byte Mix(int a, int b, int c, int d) => (byte)((
                (((a * (256 - right)) + (b * right)) * (256 - bottom)) +
                (((c * (256 - right)) + (d * right)) * bottom) + 32768) >> 16);
        }

        BColor Premultiplied(float x, float y)
        {
            BColor color = Sample(source, x, y);
            byte Times(byte channel) => (byte)(((channel * color.A) + 127) / 255);
            return isPremultiplied ? color : new BColor(Times(color.R), Times(color.G), Times(color.B), color.A);
        }

        BColor Faded(BColor color)
        {
            byte Times(byte channel) => (byte)((channel * opacity) + 0.5f);
            return new BColor(Times(color.R), Times(color.G), Times(color.B), Times(color.A));
        }
    }

    public void FillRectTiled(BBitmap source, RectangleF destination, RectangleF sourceRect, PointF origin)
    {
        if (destination.Width <= 0 || destination.Height <= 0 || sourceRect.Width <= 0 || sourceRect.Height <= 0)
            return;

        PointF start = Map(origin);
        Paint(Map(destination), (x, y) => Sample(source,
            sourceRect.Left + Modulo(x - start.X, sourceRect.Width),
            sourceRect.Top + Modulo(y - start.Y, sourceRect.Height)));
    }

    private static BColor Sample(BBitmap source, float x, float y) => source.GetPixel(
        Math.Clamp((int)Math.Floor(x), 0, source.Width - 1), Math.Clamp((int)Math.Floor(y), 0, source.Height - 1));

    private static float Modulo(float value, float modulus)
    {
        float rest = value % modulus;
        return rest < 0 ? rest + modulus : rest;
    }

    public void FillLinearGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float angle)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        RectangleF device = Map(rect);
        double radians = angle * Math.PI / 180.0;
        float sin = (float)Math.Sin(radians);
        float cos = (float)Math.Cos(radians);
        float centerX = device.X + (device.Width / 2f);
        float centerY = device.Y + (device.Height / 2f);
        float reach = Math.Max(device.Width, device.Height) / 2f;
        var start = new PointF(centerX - (sin * reach), centerY + (cos * reach));
        float dx = centerX + (sin * reach) - start.X;
        float dy = centerY - (cos * reach) - start.Y;
        float length = (dx * dx) + (dy * dy);
        Paint(device, (x, y) => length <= 0f
            ? colors[^1]
            : Gradient(colors, positions, Math.Clamp((((x - start.X) * dx) + ((y - start.Y) * dy)) / length, 0f, 1f)));
    }

    public void FillRadialGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float centerX, float centerY)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        RectangleF device = Map(rect);
        float cx = device.Left + (centerX * device.Width);
        float cy = device.Top + (centerY * device.Height);
        float rx = Math.Max(Math.Abs(cx - device.Left), Math.Abs(cx - device.Right));
        float ry = Math.Max(Math.Abs(cy - device.Top), Math.Abs(cy - device.Bottom));
        Paint(device, (x, y) =>
        {
            float dx = (x - cx) / rx;
            float dy = (y - cy) / ry;
            return Gradient(colors, positions, Math.Clamp((float)Math.Sqrt((dx * dx) + (dy * dy)), 0f, 1f));
        });
    }

    public void FillConicGradientRect(RectangleF rect, BColor[] colors, float[]? positions, float centerX, float centerY, float fromAngle)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        RectangleF device = Map(rect);
        float cx = device.Left + (centerX * device.Width);
        float cy = device.Top + (centerY * device.Height);
        Paint(device, (x, y) =>
        {
            float angle = (float)(Math.Atan2(x - cx, -(y - cy)) * 180.0 / Math.PI);
            return Gradient(colors, positions, Modulo(angle - fromAngle, 360f) / 360f);
        });
    }

    private static BColor Gradient(BColor[] colors, float[]? positions, float t)
    {
        if (colors.Length == 1)
            return colors[0];

        // Stops are evenly spaced unless there is one for each colour, and never run backwards.
        var stops = new float[colors.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            stops[i] = positions?.Length == colors.Length
                ? Math.Max(i > 0 ? stops[i - 1] : 0f, Math.Clamp(positions[i], 0f, 1f))
                : (float)i / (colors.Length - 1);
        }

        if (t <= stops[0])
            return colors[0];

        for (int i = 1; i < colors.Length; i++)
        {
            if (t > stops[i])
                continue;
            if (stops[i] <= stops[i - 1])
                return colors[i];

            float local = (t - stops[i - 1]) / (stops[i] - stops[i - 1]);
            BColor a = colors[i - 1];
            BColor b = colors[i];
            return new BColor(Lerp(a.R, b.R, local), Lerp(a.G, b.G, local), Lerp(a.B, b.B, local), Lerp(a.A, b.A, local));
        }

        return colors[^1];
    }

    private static byte Lerp(byte start, byte end, float t) => (byte)Math.Clamp((int)Math.Round(start + ((end - start) * t)), 0, 255);

    // ── Layout space to device space ─────────────────────────────────────────

    private RectangleF Map(RectangleF rect) =>
        new((rect.X * _scale) + _translation.X, (rect.Y * _scale) + _translation.Y, rect.Width * _scale, rect.Height * _scale);

    private PointF Map(PointF point) => new((point.X * _scale) + _translation.X, (point.Y * _scale) + _translation.Y);

    private float[] Map(double[] radii) => [.. radii.Select(radius => (float)radius * _scale)];
}
