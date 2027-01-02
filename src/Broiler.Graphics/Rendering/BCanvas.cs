using static Broiler.Graphics.Rendering.BPixelCompositor;
using static Broiler.Graphics.Rendering.BGradientSampler;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.RenderList;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// CPU raster canvas for drawing into <see cref="BBitmap"/> without a native graphics backend.
/// </summary>
/// <remarks>
/// Every primitive goes through one loop. It takes the block of pixels the primitive could touch,
/// cuts it down to what the target holds and the clip admits, shares the rows out between threads
/// when there are enough of them, and hands each run of visible pixels to a painter, which knows
/// what the primitive looks like and nothing else.
/// </remarks>
public sealed class BCanvas(BBitmap bitmap) : IDisposable
{
    public enum BlendMode
    {
        normal,
        multiply,
        screen,
        darken,
        lighten,
        overlay,
        difference,
        plus_lighter,
        source_over
    }

    private readonly RasterTarget _root = new(
        bitmap ?? throw new ArgumentNullException(nameof(bitmap)), null, new BPixelBox(0, 0, bitmap.Width - 1, bitmap.Height - 1));

    private readonly Stack<CanvasState> _stateStack = new();
    private readonly Stack<Layer> _layerStack = new();
    private readonly BClipStack _clip = new();
    private readonly BContourFiller _contours = new();
    private PointF _translation;
    private float _scale = 1f;

    /// <summary>
    /// Draws on a surface taller than the bitmap, which holds the rows of it from
    /// <paramref name="top"/> on. They come out as they would on the whole surface, to the byte.
    /// </summary>
    internal BCanvas(BBitmap bitmap, int top) : this(bitmap) =>
        _root = new RasterTarget(bitmap, null, new BPixelBox(0, top, bitmap.Width - 1, top + bitmap.Height - 1));

    public void Save() => _stateStack.Push(new CanvasState(_translation, _scale, _clip.Count));

    public void Restore()
    {
        if (_stateStack.Count == 0)
            return;

        CanvasState state = _stateStack.Pop();
        _translation = state.Translation;
        _scale = state.Scale;
        _clip.PopTo(state.ClipCount);
    }

    public void Translate(float dx, float dy) => _translation = new PointF(_translation.X + dx, _translation.Y + dy);

    /// <summary>
    /// Composes a uniform scale about the surface origin onto the current transform, so subsequent
    /// draws map <c>point → point * scale + translation</c> (a document-root viewport zoom, e.g. a
    /// pinch-zoom or <c>html { zoom }</c>). Uniform-only: <see cref="BCanvas"/> is a
    /// translate+uniform-scale rasterizer, not a full affine surface, which is exact for a viewport
    /// zoom. At scale <c>1</c> (the default) every draw path is byte-identical to the translate-only
    /// behaviour. Saved/restored with <see cref="Save"/>/<see cref="Restore"/>.
    /// </summary>
    public void Scale(float scale) => _scale *= scale;

    public void Clear(BColor color)
    {
        BPixelBox box = CurrentBox;
        if (box.IsEmpty)
            return;

        RasterTarget target = OpenTarget(box);
        for (int y = box.MinY; y <= box.MaxY; y++)
            target.Run(y, box.MinX, box.MaxX + 1).Fill(color);
    }

    public void PushClip(RectangleF rect) => _clip.Push(new ClipOperation(Translate(rect), IsExclude: false));

    public void PushClipExclude(RectangleF rect) => _clip.Push(new ClipOperation(Translate(rect), IsExclude: true));

    public void PushClipRounded(
        RectangleF rect,
        double cornerNw,
        double cornerNwY,
        double cornerNe,
        double cornerNeY,
        double cornerSe,
        double cornerSeY,
        double cornerSw,
        double cornerSwY) =>
        _clip.Push(new ClipOperation(
            Translate(rect),
            IsExclude: false,
            (float)cornerNw * _scale,
            (float)cornerNwY * _scale,
            (float)cornerNe * _scale,
            (float)cornerNeY * _scale,
            (float)cornerSe * _scale,
            (float)cornerSeY * _scale,
            (float)cornerSw * _scale,
            (float)cornerSwY * _scale));

    public void PushClipExcludeRounded(
        RectangleF rect,
        double cornerNw,
        double cornerNwY,
        double cornerNe,
        double cornerNeY,
        double cornerSe,
        double cornerSeY,
        double cornerSw,
        double cornerSwY) =>
        _clip.Push(new ClipOperation(
            Translate(rect),
            IsExclude: true,
            (float)cornerNw * _scale,
            (float)cornerNwY * _scale,
            (float)cornerNe * _scale,
            (float)cornerNeY * _scale,
            (float)cornerSe * _scale,
            (float)cornerSeY * _scale,
            (float)cornerSw * _scale,
            (float)cornerSwY * _scale));

    public void PopClip() => _clip.PopTo(Math.Max(0, _clip.Count - 1));

    // ── The loop ─────────────────────────────────────────────────────────────

    /// <summary>Paints runs of pixels, every one of them visible.</summary>
    /// <remarks>
    /// One painter paints several bands of rows at once, so it works each pixel out from what it was
    /// made with and changes nothing but the pixels it is given. Painters are structs, so that the
    /// loop is compiled once for each kind with the painter inlined into it.
    /// </remarks>
    private interface IPainter
    {
        /// <param name="pixels">The run, in the target.</param>
        /// <param name="x">The device column of its first pixel.</param>
        /// <param name="y">Its device row.</param>
        void Paint(Span<BRgba> pixels, int x, int y);
    }

    /// <summary>Gives a pixel's colour from its centre alone; one without alpha leaves the pixel as it is.</summary>
    private interface IShader
    {
        BRgba ColorAt(float x, float y);
    }

    private readonly struct Shading<TShader>(TShader shader) : IPainter where TShader : struct, IShader
    {
        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            for (int i = 0; i < pixels.Length; i++)
                Blend(ref pixels[i], shader.ColorAt(x + i + 0.5f, y + 0.5f));
        }
    }

    private readonly struct Fill<TPainter>(RasterTarget target, BClipStack clip, BPixelBox box, TPainter painter) : IBandWork
        where TPainter : struct, IPainter
    {
        public void Paint(int fromY, int toY)
        {
            for (int y = fromY; y <= toY; y++)
                PaintRow(target, clip, box, y, painter);
        }
    }

    private static void PaintRow<TPainter>(RasterTarget target, BClipStack clip, BPixelBox box, int y, TPainter painter)
        where TPainter : struct, IPainter, allows ref struct
    {
        int start = box.MinX, limit = box.MaxX + 1;
        while (clip.NextRun(y, ref start, ref limit, out int end))
        {
            painter.Paint(target.Run(y, start, end), start, y);
            start = end;
        }
    }

    /// <summary>Paints the visible part of a block of pixels.</summary>
    private void Paint<TPainter>(BPixelBox bounds, TPainter painter, double pixelCost = 1) where TPainter : struct, IPainter
    {
        BPixelBox box = Narrow(bounds);
        if (!box.IsEmpty)
            ForEachBand(box, pixelCost, new Fill<TPainter>(OpenTarget(box), _clip, box, painter));
    }

    /// <summary>Paints the visible pixels an area in device space reaches into.</summary>
    private void Paint<TPainter>(RectangleF area, TPainter painter, double pixelCost = 1) where TPainter : struct, IPainter =>
        Paint(BPixelBox.Touching(area), painter, pixelCost);

    // What a pixel costs, where blending one costs 1, to the nearest power of two. It only decides
    // whether a fill is worth several threads.
    private const double CopyCost = 1.0 / 16;
    private const double GradientCost = 4;
    private const double SmoothCost = 4;

    /// <summary>
    /// Splits a fill's rows into bands across threads, or runs them inline when the fill is too small
    /// to be worth it. Multithreading roadmap item #3; the reasoning is on <see cref="BRasterParallelism"/>.
    /// </summary>
    private static void ForEachBand<TWork>(BPixelBox box, double pixelCost, TWork work) where TWork : struct, IBandWork =>
        BRasterParallelism.ForEachBand(box, pixelCost, BBitmap.SupportsConcurrentPixelWrites, work);

    /// <summary>
    /// Leaves out the pixels the target does not hold or the clip cannot admit. Painters work a pixel
    /// out from the geometry and not from where the loop began, so what is left comes out the same.
    /// </summary>
    private BPixelBox Narrow(BPixelBox box) => box.Intersect(CurrentBox).Intersect(_clip.Box);

    /// <summary>
    /// Whether anything drawn within a block of pixels could be seen. Lets a caller leave geometry
    /// out before going to the trouble of transforming it.
    /// </summary>
    internal bool Reaches(BPixelBox box) => !Narrow(box).IsEmpty;

    // ── Rectangles, lines and polygons ───────────────────────────────────────

    public void FillRect(RectangleF rect, BColor color)
    {
        if (color.A != 0)
            Paint(Translate(rect), new SolidPainter(color), SolidCost(color));
    }

    private static double SolidCost(BColor color) => color.A == 255 ? CopyCost : 1;

    private readonly struct SolidPainter(BRgba color) : IPainter
    {
        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            if (color.A == 255)
            {
                pixels.Fill(color);
                return;
            }

            if (color.A == 0)
                return;

            foreach (ref BRgba pixel in pixels)
                Blend(ref pixel, color);
        }
    }

    public void DrawLine(PointF start, PointF end, BColor color, float strokeWidth = 1f)
    {
        PointF p1 = Translate(start);
        PointF p2 = Translate(end);
        float radius = LineRadius(strokeWidth);
        Paint(LineBounds(p1, p2, radius), new LinePainter(new LineShader(p1, p2, radius, color), p1, p2, radius));
    }

    private float LineRadius(float strokeWidth) => Math.Max(0.5f, strokeWidth * _scale / 2f);

    private static BPixelBox LineBounds(PointF p1, PointF p2, float radius) => BPixelBox.Touching(
        Math.Min(p1.X, p2.X) - radius, Math.Min(p1.Y, p2.Y) - radius,
        Math.Max(p1.X, p2.X) + radius, Math.Max(p1.Y, p2.Y) + radius);

    /// <summary>Asks only about the pixels of a row that are near the line, which are few however long it is.</summary>
    private readonly struct LinePainter(LineShader shader, PointF start, PointF end, float radius) : IPainter
    {
        /// <summary>In a shorter run than this, asking about every pixel is quicker than finding the near ones.</summary>
        private const int ShortRun = 32;

        // Added on every side, so that rounding never leaves out a pixel the shader would have painted.
        private const double Margin = 2;

        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            if (pixels.Length >= ShortRun)
            {
                (double left, double right) = NearRow(y + 0.5);
                int first = (int)Math.Clamp(Math.Floor(left) - x, 0, pixels.Length);
                int limit = (int)Math.Clamp(Math.Ceiling(right) - x, first, pixels.Length);
                pixels = pixels[first..limit];
                x += first;
            }

            new Shading<LineShader>(shader).Paint(pixels, x, y);
        }

        /// <summary>Holds, of a row, all that is within the radius of the segment.</summary>
        private (double Left, double Right) NearRow(double y)
        {
            double reach = radius + Margin;
            double height = (double)end.Y - start.Y;
            double from = start.X, to = end.X;
            if (height != 0)
            {
                // Only the part of the segment that is within reach of the row can be near it.
                double width = (double)end.X - start.X;
                from = start.X + (Math.Clamp((y - reach - start.Y) / height, 0, 1) * width);
                to = start.X + (Math.Clamp((y + reach - start.Y) / height, 0, 1) * width);
            }

            return (Math.Min(from, to) - reach, Math.Max(from, to) + reach);
        }
    }

    private readonly struct LineShader(PointF start, PointF end, float radius, BRgba color) : IShader
    {
        public BRgba ColorAt(float x, float y) => DistanceToSegment(x, y, start, end) <= radius ? color : default;
    }

    public void DrawRectangleStroke(RectangleF rect, BColor color, float strokeWidth = 1f)
    {
        Span<RectangleF> sides = stackalloc RectangleF[4];
        BRenderGeometry.GetOutline(rect, Math.Max(1f, strokeWidth), sides);

        int clips = _clip.Count;
        foreach (RectangleF side in sides)
        {
            FillRect(side, color);
            if (color.A == 255)
                continue;

            // The sides share the corners. Each leaves out what those before it have covered, so that
            // a translucent colour is laid on once there.
            BPixelBox covered = Narrow(BPixelBox.Touching(Translate(side)));
            if (!covered.IsEmpty)
                _clip.Push(new ClipOperation(new RectangleF(covered.MinX, covered.MinY, covered.Width, covered.Height), IsExclude: true));
        }

        _clip.PopTo(clips);
    }

    public void FillRoundedRect(RectangleF rect, BColor color, float radiusX, float radiusY)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || color.A == 0)
            return;

        radiusX = Math.Clamp(radiusX, 0f, rect.Width / 2f);
        radiusY = Math.Clamp(radiusY, 0f, rect.Height / 2f);
        if (radiusX <= 0 || radiusY <= 0)
        {
            FillRect(rect, color);
            return;
        }

        Save();
        PushClipRounded(rect, radiusX, radiusY, radiusX, radiusY, radiusX, radiusY, radiusX, radiusY);
        FillRect(rect, color);
        Restore();
    }

    public void DrawRoundedRectangleStroke(RectangleF rect, BColor color, float radiusX, float radiusY, float strokeWidth = 1f)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || color.A == 0 || strokeWidth <= 0)
            return;

        strokeWidth = Math.Max(1f, strokeWidth);
        radiusX = Math.Clamp(radiusX, 0f, rect.Width / 2f);
        radiusY = Math.Clamp(radiusY, 0f, rect.Height / 2f);
        if (radiusX <= 0 || radiusY <= 0)
        {
            DrawRectangleStroke(rect, color, strokeWidth);
            return;
        }

        Save();
        PushClipRounded(rect, radiusX, radiusY, radiusX, radiusY, radiusX, radiusY, radiusX, radiusY);
        RectangleF inner = Inset(rect, strokeWidth);
        if (inner.Width > 0 && inner.Height > 0)
        {
            float innerRadiusX = Math.Max(0f, radiusX - strokeWidth);
            float innerRadiusY = Math.Max(0f, radiusY - strokeWidth);
            PushClipExcludeRounded(inner, innerRadiusX, innerRadiusY, innerRadiusX, innerRadiusY, innerRadiusX, innerRadiusY, innerRadiusX, innerRadiusY);
        }

        FillRect(rect, color);
        Restore();
    }

    public void FillPolygon(PointF[] points, BColor color)
    {
        if (points == null || points.Length < 3)
            return;

        PointF[] translated = new PointF[points.Length];
        float minX = float.PositiveInfinity;
        float minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float maxY = float.NegativeInfinity;

        for (int i = 0; i < points.Length; i++)
        {
            PointF point = Translate(points[i]);
            translated[i] = point;
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
        }

        Paint(BPixelBox.Touching(minX, minY, maxX, maxY), new PolygonPainter(translated, color), SolidCost(color));
    }

    /// <summary>Finds where the sides cross a row, and fills it between every other two of the crossings.</summary>
    private readonly struct PolygonPainter(PointF[] points, BRgba color) : IPainter
    {
        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            float[] rented = ArrayPool<float>.Shared.Rent(points.Length);
            int count = 0;
            float centre = y + 0.5f;
            for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
            {
                PointF pi = points[i];
                PointF pj = points[j];
                if ((pi.Y > centre) == (pj.Y > centre))
                    continue;

                float crossing = (((pj.X - pi.X) * (centre - pi.Y)) / ((pj.Y - pi.Y) + float.Epsilon)) + pi.X;
                if (!float.IsNaN(crossing))
                    rented[count++] = crossing;
            }

            Span<float> crossings = rented.AsSpan(0, count);
            crossings.Sort();

            // A pixel is inside if an odd number of crossings is to the right of its centre. That number
            // is even left of them all, unless points that are not finite have left out a crossing.
            var solid = new SolidPainter(color);
            for (int i = count - 1; i >= 0; i -= 2)
            {
                int limit = FirstFrom(crossings[i], x, pixels.Length);
                int first = i > 0 ? FirstFrom(crossings[i - 1], x, pixels.Length) : 0;
                solid.Paint(pixels[first..limit], x + first, y);
            }

            ArrayPool<float>.Shared.Return(rented);
        }

        /// <summary>The first pixel of a run whose centre is not left of a crossing.</summary>
        private static int FirstFrom(float crossing, int x, int length) =>
            (int)Math.Clamp(Math.Ceiling(crossing - 0.5) - x, 0, length);
    }

    // ── Antialiased outlines ─────────────────────────────────────────────────

    public void FillGlyphContours(IReadOnlyList<PointF[]> contours, BColor color)
    {
        if (contours != null)
            FillContours(contours, LayoutToDevice, color);
    }

    /// <summary>
    /// Fills closed polygons under the nonzero winding rule, antialiased, having taken their points
    /// to device space with <paramref name="map"/>.
    /// </summary>
    internal void FillContours<TMap>(IReadOnlyList<PointF[]> contours, TMap map, BColor color) where TMap : struct, IPointMap
    {
        if (color.A == 0)
            return;

        BeginContours();
        AddContours(contours, map);
        FillContours(color);
    }

    /// <summary>Starts a shape made of the contours that are added until it is filled.</summary>
    internal void BeginContours() => _contours.Begin();

    /// <summary>Adds closed polygons, having taken their points to device space with <paramref name="map"/>.</summary>
    internal void AddContours<TMap>(IReadOnlyList<PointF[]> contours, TMap map) where TMap : struct, IPointMap
    {
        for (int i = 0; i < contours.Count; i++)
            _contours.Add(contours[i], map);
    }

    /// <summary>
    /// Fills the contours added since <see cref="BeginContours"/> as one shape, under the nonzero
    /// winding rule and antialiased.
    /// </summary>
    internal void FillContours(BColor color)
    {
        if (color.A == 0)
            return;

        BPixelBox box = Narrow(_contours.Bounds);
        if (!box.IsEmpty)
            ForEachBand(box, _contours.PixelCost(box), new ContourFill(OpenTarget(box), _clip, _contours, box, color));
    }

    private readonly struct ContourFill(RasterTarget target, BClipStack clip, BContourFiller shape, BPixelBox box, BRgba color) : IBandWork
    {
        public void Paint(int fromY, int toY)
        {
            using BContourFiller.Scanner scanner = shape.Scan(box with { MinY = fromY, MaxY = toY });
            for (int y = fromY; y <= toY; y++)
                PaintRow(target, clip, box, y, new CoveragePainter(scanner.NextRow(), box.MinX, color));
        }
    }

    /// <summary>Lays a colour on as thick as a row of coverage, which begins at <c>left</c>, says.</summary>
    private readonly ref struct CoveragePainter(ReadOnlySpan<float> coverage, int left, BRgba color) : IPainter
    {
        private readonly ReadOnlySpan<float> _coverage = coverage;

        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            ReadOnlySpan<float> covered = _coverage.Slice(x - left, pixels.Length);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (covered[i] >= 1f)
                    Blend(ref pixels[i], color);
                else if (covered[i] > 0f)
                    Blend(ref pixels[i], color.WithAlpha((byte)Math.Round(color.A * covered[i])));
            }
        }
    }

    // ── Images ───────────────────────────────────────────────────────────────

    public void DrawBitmap(BBitmap source, RectangleF destRect, RectangleF srcRect) => DrawBitmap(source, destRect, srcRect, 1f);

    /// <summary>
    /// Draws an image at an opacity: the pixels an opacity layer around the image would give, without
    /// the layer.
    /// </summary>
    internal void DrawBitmap(BBitmap source, RectangleF destRect, RectangleF srcRect, float opacity)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (destRect.Width <= 0 || destRect.Height <= 0 || srcRect.Width <= 0 || srcRect.Height <= 0)
            return;

        DrawUnscaled<StraightColors>(source, Translate(destRect), srcRect, opacity);
    }

    /// <summary>
    /// Draws a picture that can have premultiplied colours, and smooths it if it is not drawn in its own size. Each pixel is then a
    /// mix of the four around it, however small the picture becomes: that is what browsers do with a canvas.
    /// </summary>
    internal void DrawPicture(BBitmap source, bool isPremultiplied, RectangleF destRect, RectangleF srcRect, float opacity, BImageSampling sampling)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (destRect.Width <= 0 || destRect.Height <= 0 || srcRect.Width <= 0 || srcRect.Height <= 0)
            return;

        RectangleF translatedDest = Translate(destRect);
        if (sampling == BImageSampling.Linear && (Math.Abs(translatedDest.Width - srcRect.Width) > 0.01f || Math.Abs(translatedDest.Height - srcRect.Height) > 0.01f))
            DrawSmoothed(source, isPremultiplied, translatedDest, srcRect, opacity);
        else if (isPremultiplied)
            DrawUnscaled<PremultipliedColors>(source, translatedDest, srcRect, opacity);
        else
            DrawUnscaled<StraightColors>(source, translatedDest, srcRect, opacity);
    }

    /// <summary>Draws an image whose pixels stay whole, whatever size it is drawn in.</summary>
    private void DrawUnscaled<TColors>(BBitmap source, RectangleF dest, RectangleF srcRect, float opacity) where TColors : struct, IColors
    {
        BPixelBox box = Narrow(BPixelBox.Touching(dest));
        if (box.IsEmpty)
            return;

        // Which column of the image each column of the target shows is the same in every row.
        int[] columns = ArrayPool<int>.Shared.Rent(box.Width);
        bool isPixelForPixel = true;
        for (int i = 0; i < box.Width; i++)
        {
            float normalizedX = (box.MinX + i + 0.5f - dest.Left) / dest.Width;
            columns[i] = normalizedX < 0f || normalizedX >= 1f ? -1 : NearestIndex(srcRect.Left + (normalizedX * srcRect.Width), source.Width);
            isPixelForPixel &= i == 0 || columns[i] < 0 || columns[i - 1] < 0 || columns[i] == columns[i - 1] + 1;
        }

        Paint(box, new ImagePainter<TColors>(source, dest, srcRect, opacity, columns, box.MinX, isPixelForPixel));
        ArrayPool<int>.Shared.Return(columns);
    }

    /// <summary>What the colours of an image are, and with that, how they are put on top of something.</summary>
    private interface IColors
    {
        static abstract void Blend(ref BRgba pixel, BRgba color, float opacity);
    }

    private readonly struct StraightColors : IColors
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Blend(ref BRgba pixel, BRgba color, float opacity) =>
            BPixelCompositor.Blend(ref pixel, opacity < 1f ? ApplyOpacity(color, opacity) : color);
    }

    private readonly struct PremultipliedColors : IColors
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Blend(ref BRgba pixel, BRgba color, float opacity) =>
            BlendPremultiplied(ref pixel, opacity < 1f ? Fade(color, opacity) : color);
    }

    /// <param name="isPixelForPixel">Whether the columns of the image follow each other as they do in the image.</param>
    private readonly struct ImagePainter<TColors>(
        BBitmap source, RectangleF dest, RectangleF srcRect, float opacity, int[] columns, int left, bool isPixelForPixel) : IPainter
        where TColors : struct, IColors
    {
        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            float normalizedY = (y + 0.5f - dest.Top) / dest.Height;
            if (normalizedY < 0f || normalizedY >= 1f)
                return;

            ReadOnlySpan<BRgba> row = source.Row(NearestIndex(srcRect.Top + (normalizedY * srcRect.Height), source.Height));
            ReadOnlySpan<int> from = columns.AsSpan(x - left, pixels.Length);

            // A canvas is nearly always drawn like this, and most of them are opaque.
            if (isPixelForPixel && opacity >= 1f && from.Length > 0 && from[0] >= 0 && from[^1] >= 0)
            {
                ReadOnlySpan<BRgba> shown = row.Slice(from[0], from.Length);
                if (BAlpha.IsOpaque(shown))
                {
                    shown.CopyTo(pixels);
                    return;
                }
            }

            for (int i = 0; i < pixels.Length; i++)
            {
                if ((uint)from[i] < (uint)row.Length)
                    TColors.Blend(ref pixels[i], row[from[i]], opacity);
            }
        }
    }

    private void DrawSmoothed(BBitmap source, bool isPremultiplied, RectangleF dest, RectangleF srcRect, float opacity)
    {
        BPixelBox box = Narrow(BPixelBox.Touching(dest));
        if (box.IsEmpty)
            return;

        Blending[] columns = ArrayPool<Blending>.Shared.Rent(box.Width);
        for (int i = 0; i < box.Width; i++)
            columns[i] = Blending.At((box.MinX + i + 0.5f - dest.Left) / dest.Width, srcRect.Left, srcRect.Width, source.Width);

        Paint(box, new SmoothImagePainter(source, isPremultiplied, dest, srcRect, opacity, columns, box.MinX), SmoothCost);
        ArrayPool<Blending>.Shared.Return(columns);
    }

    /// <summary>Two neighbours along an axis, and how much of the second one is in their mix, in parts of 256.</summary>
    private readonly record struct Blending(int First, int Second, int Share)
    {
        /// <param name="normalized">The place in the part of the image that is drawn, from 0 to 1. Everywhere else, <see cref="First"/> is negative.</param>
        public static Blending At(float normalized, float start, float length, int size)
        {
            if (normalized is not (>= 0f and < 1f))
                return new Blending(-1, -1, 0);

            // A colour belongs to the centre of its pixel.
            float place = start + (normalized * length) - 0.5f;
            float first = MathF.Floor(place);
            return new Blending(Math.Clamp((int)first, 0, size - 1), Math.Clamp((int)first + 1, 0, size - 1), (int)(((place - first) * 256f) + 0.5f));
        }
    }

    private readonly struct SmoothImagePainter(
        BBitmap source, bool isPremultiplied, RectangleF dest, RectangleF srcRect, float opacity, Blending[] columns, int left) : IPainter
    {
        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            Blending rows = Blending.At((y + 0.5f - dest.Top) / dest.Height, srcRect.Top, srcRect.Height, source.Height);
            if (rows.First < 0)
                return;

            ReadOnlySpan<BRgba> upper = source.Row(rows.First), lower = source.Row(rows.Second);
            ReadOnlySpan<Blending> from = columns.AsSpan(x - left, pixels.Length);
            for (int i = 0; i < pixels.Length; i++)
            {
                Blending across = from[i];
                if (across.First < 0)
                    continue;

                // Only premultiplied colours can be mixed: one that cannot be seen would otherwise tint its neighbours.
                ulong above = Mix(Channels(upper[across.First]), Channels(upper[across.Second]), across.Share);
                ulong below = Mix(Channels(lower[across.First]), Channels(lower[across.Second]), across.Share);
                PremultipliedColors.Blend(ref pixels[i], MixRows(above, below, rows.Share), opacity);
            }
        }

        /// <summary>The channels of a pixel, with sixteen bits for each.</summary>
        private ulong Channels(BRgba pixel)
        {
            ulong word = (isPremultiplied ? pixel : MultiplyByAlpha(pixel)).Word;
            word = (word | (word << 16)) & 0x0000FFFF0000FFFF;
            return (word | (word << 8)) & 0x00FF00FF00FF00FF;
        }

        /// <summary>The result is 256 times as large, which still fits.</summary>
        private static ulong Mix(ulong first, ulong second, int share) => (first * (ulong)(256 - share)) + (second * (ulong)share);

        private static BRgba MixRows(ulong above, ulong below, int share)
        {
            const ulong channels = 0x0000FFFF0000FFFF;
            const ulong half = 0x0000800000008000;
            ulong even = ((Mix(above & channels, below & channels, share) + half) >> 16) & 0x000000FF000000FF;
            ulong odd = ((Mix((above >> 16) & channels, (below >> 16) & channels, share) + half) >> 16) & 0x000000FF000000FF;
            return new BRgba((uint)(even | (even >> 16)) | ((uint)(odd | (odd >> 16)) << 8));
        }
    }

    public void DrawPathStroke(IReadOnlyList<PointF> points, BColor color, float strokeWidth = 1f)
    {
        if (points == null || points.Count < 2 || color.A == 0)
            return;

        // Segments overlap where they join, and wherever the path crosses itself. A translucent one is
        // drawn opaque in a layer that has its alpha, so that the colour is laid on once there.
        bool layered = color.A != 255;
        if (layered)
        {
            BPixelBox bounds = BPixelBox.Empty;
            for (int i = 1; i < points.Count; i++)
                bounds = bounds.Union(LineBounds(Translate(points[i - 1]), Translate(points[i]), LineRadius(strokeWidth)));
            PushLayer(color.A / 255f, BlendMode.normal, bounds);
            color = new BColor(color.R, color.G, color.B);
        }

        for (int i = 1; i < points.Count; i++)
            DrawLine(points[i - 1], points[i], color, strokeWidth);

        if (layered)
            PopLayer();
    }

    public void FillRectTiled(BBitmap source, RectangleF destRect, RectangleF srcRect, PointF tileOrigin)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (destRect.Width <= 0 || destRect.Height <= 0 || srcRect.Width <= 0 || srcRect.Height <= 0)
            return;

        BPixelBox box = Narrow(BPixelBox.Touching(Translate(destRect)));
        if (box.IsEmpty)
            return;

        PointF origin = Translate(tileOrigin);
        int[] columns = ArrayPool<int>.Shared.Rent(box.Width);
        for (int i = 0; i < box.Width; i++)
            columns[i] = NearestIndex(srcRect.Left + PositiveModulo(box.MinX + i + 0.5f - origin.X, srcRect.Width), source.Width);

        Paint(box, new TilePainter(source, srcRect, origin, columns, box.MinX));
        ArrayPool<int>.Shared.Return(columns);
    }

    private readonly struct TilePainter(BBitmap source, RectangleF srcRect, PointF origin, int[] columns, int left) : IPainter
    {
        public void Paint(Span<BRgba> pixels, int x, int y)
        {
            float sourceY = srcRect.Top + PositiveModulo(y + 0.5f - origin.Y, srcRect.Height);
            ReadOnlySpan<BRgba> row = source.Row(NearestIndex(sourceY, source.Height));
            ReadOnlySpan<int> from = columns.AsSpan(x - left, pixels.Length);
            for (int i = 0; i < pixels.Length; i++)
                Blend(ref pixels[i], row[from[i]]);
        }
    }

    /// <summary>The row or column a sample falls in, or failing that the nearest one there is.</summary>
    private static int NearestIndex(float position, int count) => Math.Clamp((int)Math.Floor(position), 0, count - 1);

    // ── Gradients ────────────────────────────────────────────────────────────

    public void FillLinearGradientRect(RectangleF rect, IReadOnlyList<BColor> colors, IReadOnlyList<float>? positions, float angle)
    {
        if (FillWithoutGradient(rect, colors))
            return;

        RectangleF translatedRect = Translate(rect);
        (PointF startPoint, PointF endPoint) = GetGradientEndpoints(translatedRect, angle);
        var gradient = new PointF(endPoint.X - startPoint.X, endPoint.Y - startPoint.Y);
        float gradientLengthSquared = (gradient.X * gradient.X) + (gradient.Y * gradient.Y);
        if (gradientLengthSquared <= 0f)
        {
            FillRect(rect, colors[^1]);
            return;
        }

        var shader = new LinearGradientShader(startPoint, gradient, gradientLengthSquared, new GradientStops(colors, positions));
        if (gradient.X == 0)
            Paint(translatedRect, new RowPainter<LinearGradientShader>(shader));
        else
            PaintGradient(translatedRect, shader);
    }

    /// <summary>For a shader that gives all of a row one colour, as a gradient does that runs straight up or down.</summary>
    private readonly struct RowPainter<TShader>(TShader shader) : IPainter where TShader : struct, IShader
    {
        public void Paint(Span<BRgba> pixels, int x, int y) =>
            new SolidPainter(shader.ColorAt(x + 0.5f, y + 0.5f)).Paint(pixels, x, y);
    }

    private readonly struct LinearGradientShader(PointF start, PointF gradient, float lengthSquared, GradientStops stops) : IShader
    {
        public BRgba ColorAt(float x, float y)
        {
            float t = (((x - start.X) * gradient.X) + ((y - start.Y) * gradient.Y)) / lengthSquared;
            return stops.ColorAt(Math.Clamp(t, 0f, 1f));
        }
    }

    public void FillRadialGradientRect(RectangleF rect, IReadOnlyList<BColor> colors, IReadOnlyList<float>? positions, float centerX, float centerY)
    {
        if (FillWithoutGradient(rect, colors))
            return;

        RectangleF translatedRect = Translate(rect);
        float cx = translatedRect.Left + (centerX * translatedRect.Width);
        float cy = translatedRect.Top + (centerY * translatedRect.Height);
        float rx = Math.Max(Math.Abs(cx - translatedRect.Left), Math.Abs(cx - translatedRect.Right));
        float ry = Math.Max(Math.Abs(cy - translatedRect.Top), Math.Abs(cy - translatedRect.Bottom));
        if (rx <= 0 || ry <= 0)
            return;

        PaintGradient(translatedRect, new RadialGradientShader(cx, cy, rx, ry, new GradientStops(colors, positions)));
    }

    private readonly struct RadialGradientShader(float cx, float cy, float rx, float ry, GradientStops stops) : IShader
    {
        public BRgba ColorAt(float x, float y)
        {
            float dx = (x - cx) / rx;
            float dy = (y - cy) / ry;
            return stops.ColorAt(Math.Clamp((float)Math.Sqrt((dx * dx) + (dy * dy)), 0f, 1f));
        }
    }

    public void FillConicGradientRect(
        RectangleF rect,
        IReadOnlyList<BColor> colors,
        IReadOnlyList<float>? positions,
        float centerX,
        float centerY,
        float fromAngleDeg)
    {
        if (FillWithoutGradient(rect, colors))
            return;

        RectangleF translatedRect = Translate(rect);
        float cx = translatedRect.Left + (centerX * translatedRect.Width);
        float cy = translatedRect.Top + (centerY * translatedRect.Height);
        PaintGradient(translatedRect, new ConicGradientShader(cx, cy, fromAngleDeg, new GradientStops(colors, positions)));
    }

    private readonly struct ConicGradientShader(float cx, float cy, float fromAngleDeg, GradientStops stops) : IShader
    {
        public BRgba ColorAt(float x, float y)
        {
            float angleDeg = (float)(Math.Atan2(x - cx, -(y - cy)) * 180.0 / Math.PI);
            return stops.ColorAt(PositiveModulo(angleDeg - fromAngleDeg, 360f) / 360f);
        }
    }

    /// <summary>Deals with a rectangle or colours that make no gradient; false if there is one to draw.</summary>
    private bool FillWithoutGradient(RectangleF rect, IReadOnlyList<BColor> colors)
    {
        if (colors == null || colors.Count == 0 || rect.Width <= 0 || rect.Height <= 0)
            return true;

        if (colors.Count > 1)
            return false;

        FillRect(rect, colors[0]);
        return true;
    }

    private void PaintGradient<TShader>(RectangleF area, TShader shader) where TShader : struct, IShader =>
        Paint(area, new Shading<TShader>(shader), GradientCost);

    private readonly struct GradientStops
    {
        private readonly BRgba[] _colors;
        private readonly float[] _positions;

        public GradientStops(IReadOnlyList<BColor> colors, IReadOnlyList<float>? positions)
        {
            _colors = new BRgba[colors.Count];
            for (int i = 0; i < _colors.Length; i++)
                _colors[i] = colors[i];
            _positions = NormalizeGradientPositions(colors.Count, positions);
        }

        public BRgba ColorAt(float t) => SampleGradientColor(_colors, _positions, t);
    }

    // ── Layers ───────────────────────────────────────────────────────────────

    public void SaveOpacityLayer(float opacity) => PushLayer(opacity, BlendMode.normal, BPixelBox.Everything);

    public void RestoreOpacityLayer() => PopLayer();

    public void SaveBlendLayer(BlendMode? blendMode) => PushLayer(1f, blendMode ?? BlendMode.normal, BPixelBox.Everything);

    public void RestoreBlendLayer() => PopLayer();

    /// <summary>
    /// Starts a layer that holds the pixels the clip now admits, within <paramref name="bounds"/>. What
    /// is drawn elsewhere before the layer is popped is lost, whatever becomes of the clip in the
    /// meantime.
    /// </summary>
    private void PushLayer(float opacity, BlendMode blendMode, BPixelBox bounds) =>
        _layerStack.Push(new Layer(Narrow(bounds), opacity, blendMode));

    /// <summary>
    /// Blends the top layer into what is underneath it. The clip has no say in it: it had its say when
    /// the layer was drawn on.
    /// </summary>
    private void PopLayer()
    {
        if (_layerStack.Count == 0)
            return;

        Layer layer = _layerStack.Pop();
        BPixelBox box = layer.Drawn;
        if (!box.IsEmpty)
            ForEachBand(box, pixelCost: 1, new LayerBlend(layer.Open(box), OpenTarget(box), box, layer.Opacity, layer.BlendMode));
        layer.Release();
    }

    private readonly struct LayerBlend(RasterTarget layer, RasterTarget target, BPixelBox box, float opacity, BlendMode blendMode) : IBandWork
    {
        public void Paint(int fromY, int toY)
        {
            for (int y = fromY; y <= toY; y++)
            {
                ReadOnlySpan<BRgba> source = layer.Run(y, box.MinX, box.MaxX + 1);
                Span<BRgba> destination = target.Run(y, box.MinX, box.MaxX + 1);
                for (int i = 0; i < source.Length; i++)
                    Blend(ref destination[i], opacity < 1f ? ApplyOpacity(source[i], opacity) : source[i], blendMode);
            }
        }
    }

    public void Dispose()
    {
        while (_layerStack.Count > 0)
            _layerStack.Pop().Release();
    }

    /// <summary>
    /// A layer, which holds the block of device pixels its clip admitted when it was started. That is
    /// often the whole surface, for a few words in the middle of it. So it has no pixels until it is
    /// drawn on, clears only the rows that are, and blends no more than the block that was.
    /// </summary>
    private sealed class Layer(BPixelBox box, float opacity, BlendMode blendMode)
    {
        private BRgba[]? _pixels;

        public BPixelBox Box => box;

        public float Opacity => opacity;

        public BlendMode BlendMode => blendMode;

        /// <summary>Holds every pixel that was drawn on. The rows it reaches over are the cleared ones.</summary>
        public BPixelBox Drawn { get; private set; } = BPixelBox.Empty;

        /// <summary>Gives the pixels, of which a block in <see cref="Box"/> is to be drawn on.</summary>
        public RasterTarget Open(BPixelBox drawn)
        {
            _pixels ??= ArrayPool<BRgba>.Shared.Rent(checked(box.Width * box.Height));

            BPixelBox all = Drawn.Union(drawn);
            if (Drawn.IsEmpty)
            {
                ClearRows(all.MinY, all.MaxY);
            }
            else
            {
                ClearRows(all.MinY, Drawn.MinY - 1);
                ClearRows(Drawn.MaxY + 1, all.MaxY);
            }

            Drawn = all;
            return new RasterTarget(null, _pixels, box);
        }

        private void ClearRows(int fromY, int toY)
        {
            if (fromY <= toY)
                _pixels.AsSpan((fromY - box.MinY) * box.Width, (toY - fromY + 1) * box.Width).Clear();
        }

        public void Release()
        {
            if (_pixels is not null)
                ArrayPool<BRgba>.Shared.Return(_pixels);
            _pixels = null;
        }
    }

    /// <summary>The block of device pixels being drawn into, which are a bitmap's or a layer's.</summary>
    private readonly record struct RasterTarget(BBitmap? Bitmap, BRgba[]? Layer, BPixelBox Box)
    {
        /// <summary>The pixels of a device row, from one device column up to another.</summary>
        public Span<BRgba> Run(int y, int start, int end)
        {
            int from = ((y - Box.MinY) * Box.Width) + start - Box.MinX;
            return Bitmap is not null ? Bitmap.Pixels(from, end - start) : Layer.AsSpan(from, end - start);
        }
    }

    private BPixelBox CurrentBox => _layerStack.Count > 0 ? _layerStack.Peek().Box : _root.Box;

    /// <summary>The target to draw on, within a block of the pixels it holds.</summary>
    private RasterTarget OpenTarget(BPixelBox box) => _layerStack.Count > 0 ? _layerStack.Peek().Open(box) : _root;

    // ── Layout space to device space ─────────────────────────────────────────

    /// <summary>
    /// <c>point * scale + translation</c>. At scale 1 this is the original translate-only mapping
    /// (size and position unchanged but for the pan).
    /// </summary>
    private readonly struct LayoutMap(float scale, PointF translation) : IPointMap
    {
        public PointF ToDevice(PointF point) => new((point.X * scale) + translation.X, (point.Y * scale) + translation.Y);
    }

    private LayoutMap LayoutToDevice => new(_scale, _translation);

    private PointF Translate(PointF point) => LayoutToDevice.ToDevice(point);

    private RectangleF Translate(RectangleF rect) =>
        new(Translate(rect.Location), new SizeF(rect.Width * _scale, rect.Height * _scale));

    // ── Geometry ─────────────────────────────────────────────────────────────

    private static RectangleF Inset(RectangleF rect, float amount) =>
        new(rect.X + amount, rect.Y + amount, Math.Max(0, rect.Width - amount * 2), Math.Max(0, rect.Height - amount * 2));

    private static float PositiveModulo(float value, float modulus)
    {
        float result = value % modulus;
        if (result < 0)
            result += modulus;
        return result;
    }

    private static float DistanceToSegment(float px, float py, PointF start, PointF end)
    {
        float dx = end.X - start.X;
        float dy = end.Y - start.Y;

        if (Math.Abs(dx) < float.Epsilon && Math.Abs(dy) < float.Epsilon)
            return Distance(px, py, start.X, start.Y);

        float t = ((px - start.X) * dx + ((py - start.Y) * dy)) / ((dx * dx) + (dy * dy));
        t = Math.Clamp(t, 0f, 1f);

        float nearestX = start.X + (t * dx);
        float nearestY = start.Y + (t * dy);
        return Distance(px, py, nearestX, nearestY);
    }

    private static float Distance(float x1, float y1, float x2, float y2)
    {
        float dx = x2 - x1;
        float dy = y2 - y1;
        return (float)Math.Sqrt((dx * dx) + (dy * dy));
    }

    private readonly record struct CanvasState(PointF Translation, float Scale, int ClipCount);
}
