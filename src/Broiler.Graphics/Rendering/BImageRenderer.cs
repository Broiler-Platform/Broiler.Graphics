using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using Broiler.Graphics.Text;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// Platform-neutral renderer that replays <see cref="BRenderList"/> commands into
/// <see cref="BImageSurface"/> / <see cref="BBitmap"/> targets.
/// <para>
/// <b>Thread-safe.</b> One renderer may serve several threads at once: the image
/// table is concurrent, handle allocation is interlocked, and the transform state
/// a replay walks is created per <see cref="Render"/> call rather than held on the
/// instance. Two threads must still not render into the same
/// <see cref="IBroilerSurface"/>, which owns the pixels they would both write.
/// </para>
/// </summary>
public sealed class BImageRenderer : IBroilerRenderer
{
    // IDs are shared across backends so a foreign handle cannot alias a local image.
    private readonly ConcurrentDictionary<ulong, BBitmap> _images = new();
    private readonly ConcurrentDictionary<ulong, BLiveImage> _liveImages = new();
    private volatile bool _disposed;

    /// <summary>
    /// Transform state for one replay. Held per call rather than per instance so
    /// that two <see cref="Render"/> calls in flight cannot pop each other's
    /// transforms — the stack is the only thing a replay mutates, and it is
    /// meaningless outside the list being replayed.
    /// </summary>
    private sealed class ReplayState(double dpiScale)
    {
        public readonly Stack<BMatrix3x2> TransformStack = new();
        public BMatrix3x2 CurrentTransform = BMatrix3x2.Identity;
        public readonly BMatrix3x2 PixelScaleTransform = BMatrix3x2.Scale(dpiScale, dpiScale);

        private Dictionary<BLiveImage, BLiveImage.Picture?>? _pictures;

        public BMatrix3x2 Effective => CurrentTransform * PixelScaleTransform;

        /// <summary>The picture that a surface had when this replay first came across it. It may be drawn more than once.</summary>
        public BLiveImage.Picture? PictureOf(BLiveImage image)
        {
            _pictures ??= [];
            if (!_pictures.TryGetValue(image, out BLiveImage.Picture? picture))
                _pictures.Add(image, picture = image.Borrow());
            return picture;
        }

        public void ReturnPictures()
        {
            if (_pictures is null)
                return;

            foreach ((BLiveImage image, BLiveImage.Picture? picture) in _pictures)
            {
                if (picture is not null)
                    image.Return(picture);
            }
        }
    }

    public IBroilerSurface CreateSurface(BSurfaceDescriptor descriptor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new BImageSurface(descriptor);
    }

    public BImageHandle CreateImage(ReadOnlySpan<byte> encodedImage)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return AddImage(BBitmap.Decode(encodedImage));
    }

    public BImageHandle CreateImage(BPixelBuffer pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(pixels);

        // A copy, because the pixels stay the caller's, who may go on to change them.
        return AddImage(new BBitmap(pixels.Width, pixels.Height, pixels.Rgba));
    }

    public BImageHandle CreateImage(ILiveSurface surface)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(surface);

        BLiveImage image = _liveImages.Values.FirstOrDefault(it => it.DoesFor(surface)) ?? new BLiveImage(surface);
        if (image.Width <= 0 || image.Height <= 0)
            return BImageHandle.Invalid;

        ulong id = BResourceIds.NextImageId();
        _liveImages[id] = image;
        return BImageHandle.FromId(id, new BSize(image.Width, image.Height));
    }

    private BImageHandle AddImage(BBitmap image)
    {
        ulong id = BResourceIds.NextImageId();
        _images[id] = image;
        return BImageHandle.FromId(id, new BSize(image.Width, image.Height));
    }

    public void ReleaseImage(BImageHandle image)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!image.IsValid || _liveImages.TryRemove(image.Handle.Id, out _) || !_images.TryRemove(image.Handle.Id, out BBitmap? bitmap))
            return;

        bitmap.Dispose();
    }

    public void Render(IBroilerSurface surface, BRenderList renderList, BFrameContext frameContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(renderList);

        if (surface is not BImageSurface imageSurface)
            throw new ArgumentException("Surface was not created by this renderer.", nameof(surface));

        renderList.Validate();
        using BCanvas canvas = imageSurface.Bitmap.OpenCanvas();
        Replay(canvas, renderList, frameContext, imageSurface.DpiScale);
    }

    private void Replay(BCanvas canvas, BRenderList renderList, BFrameContext frameContext, double dpiScale)
    {
        var state = new ReplayState(dpiScale);
        try
        {
            canvas.Clear(frameContext.ClearColor);

            foreach (BRenderCommand command in renderList.Commands)
                Dispatch(canvas, command, state);
        }
        finally
        {
            state.ReturnPictures();
        }
    }

    public BBitmap RenderToImage(BRenderList renderList, BSurfaceDescriptor descriptor, BFrameContext frameContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(renderList);

        using var surface = new BImageSurface(descriptor);
        Render(surface, renderList, frameContext);
        return surface.DetachBitmap();
    }

    /// <summary>
    /// Renders some rows of a surface, in the memory those rows take: the same pixels, to the byte,
    /// as the whole surface would have there.
    /// </summary>
    /// <param name="width">The surface's width in pixels.</param>
    /// <param name="top">Its first pixel row to render.</param>
    /// <param name="rows">How many to render.</param>
    internal BBitmap RenderRows(BRenderList renderList, double dpiScale, BFrameContext frameContext, int width, int top, int rows)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(renderList);

        renderList.Validate();
        var bitmap = new BBitmap(width, rows);
        using var canvas = new BCanvas(bitmap, top);
        Replay(canvas, renderList, frameContext, dpiScale);
        return bitmap;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (BBitmap bitmap in _images.Values)
            bitmap.Dispose();

        _images.Clear();
        _liveImages.Clear();
    }

    private void Dispatch(BCanvas canvas, BRenderCommand command, ReplayState state)
    {
        switch (command)
        {
            case BRenderCommand.FillRect c:
                FillRect(canvas, c, state);
                break;
            case BRenderCommand.StrokeRect c:
                StrokeRect(canvas, c, state);
                break;
            case BRenderCommand.FillRoundedRect c:
                FillRoundedRect(canvas, c, state);
                break;
            case BRenderCommand.StrokeRoundedRect c:
                StrokeRoundedRect(canvas, c, state);
                break;
            case BRenderCommand.FillTriangle c:
                FillTriangle(canvas, c, state);
                break;
            case BRenderCommand.DrawText c:
                DrawText(canvas, c, state);
                break;
            case BRenderCommand.DrawImage c:
                DrawImage(canvas, c, state);
                break;
            case BRenderCommand.PushClip c:
                canvas.PushClip(TransformRect(c.Rect, state));
                break;
            case BRenderCommand.PopClip:
                canvas.PopClip();
                break;
            case BRenderCommand.PushTransform c:
                // The pushed transform maps into the space of the ones already pushed, so it
                // applies first (BRenderCommand.PushTransform).
                state.TransformStack.Push(state.CurrentTransform);
                state.CurrentTransform = c.Transform * state.CurrentTransform;
                break;
            case BRenderCommand.PopTransform:
                state.CurrentTransform = state.TransformStack.Pop();
                break;
            default:
                throw new NotSupportedException($"Unknown render command: {command.GetType().Name}");
        }
    }

    private static void FillRect(BCanvas canvas, BRenderCommand.FillRect command, ReplayState state)
    {
        if (command.Color.A == 0)
            return;

        // A rotated or skewed rectangle is a quad, not a rectangle. TransformRect answers with the
        // axis-aligned bounding box, which is right for an upright transform and badly wrong for
        // any other: a thin diagonal strip came out as the solid block that encloses it, so a
        // rotated element filled its whole bounding box and a diagonal rule became a rectangle.
        // The canvas can fill an arbitrary polygon, so hand it the four transformed corners.
        if (BRenderGeometry.IsAxisAligned(state.Effective))
        {
            RectangleF rect = TransformRect(command.Rect, state);
            if (IsDrawable(rect))
                canvas.FillRect(rect, command.Color);

            return;
        }

        PointF[]? quad = TransformQuad(command.Rect, state);
        if (quad is not null)
            canvas.FillPolygon(quad, command.Color);
    }

    /// <summary>
    /// Fills a triangle through the same antialiased scanline filler glyphs use, so a diagonal
    /// edge is smooth rather than stepped. FillPolygon is deliberately not used here: it fills
    /// the pixels whose centres are inside, whole, which is exactly the hard edge a triangle
    /// primitive exists to avoid.
    /// </summary>
    private static void FillTriangle(BCanvas canvas, BRenderCommand.FillTriangle command, ReplayState state)
    {
        if (command.Color.A == 0)
            return;

        BMatrix3x2 transform = state.Effective;
        BPoint a = transform.Transform(command.A);
        BPoint b = transform.Transform(command.B);
        BPoint c = transform.Transform(command.C);
        if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c))
            return;

        PointF[] contour =
        [
            new PointF((float)a.X, (float)a.Y),
            new PointF((float)b.X, (float)b.Y),
            new PointF((float)c.X, (float)c.Y),
        ];

        // Nonzero winding, so the corner order does not decide whether the triangle is filled.
        canvas.FillGlyphContours([contour], command.Color);
    }

    /// <summary>The rectangle's four corners in device space, or null when it is degenerate.</summary>
    private static PointF[]? TransformQuad(BRect rect, ReplayState state)
    {
        if (!(rect.Width > 0) || !(rect.Height > 0))
            return null;

        BMatrix3x2 transform = state.Effective;
        BPoint p1 = transform.Transform(new BPoint(rect.Left, rect.Top));
        BPoint p2 = transform.Transform(new BPoint(rect.Right, rect.Top));
        BPoint p3 = transform.Transform(new BPoint(rect.Right, rect.Bottom));
        BPoint p4 = transform.Transform(new BPoint(rect.Left, rect.Bottom));

        if (!IsFinite(p1) || !IsFinite(p2) || !IsFinite(p3) || !IsFinite(p4))
            return null;

        return
        [
            new PointF((float)p1.X, (float)p1.Y),
            new PointF((float)p2.X, (float)p2.Y),
            new PointF((float)p3.X, (float)p3.Y),
            new PointF((float)p4.X, (float)p4.Y),
        ];
    }

    private static bool IsFinite(BPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    private static void StrokeRect(BCanvas canvas, BRenderCommand.StrokeRect command, ReplayState state)
    {
        if (command.Color.A == 0 || command.Thickness <= 0)
            return;

        RectangleF rect = TransformRect(command.Rect, state);
        if (!IsDrawable(rect))
            return;

        canvas.DrawRectangleStroke(rect, command.Color, BRenderGeometry.ToDeviceStroke(state.Effective, command.Thickness));
    }

    private static void FillRoundedRect(BCanvas canvas, BRenderCommand.FillRoundedRect command, ReplayState state)
    {
        if (command.Color.A == 0)
            return;

        RectangleF rect = TransformRect(command.Rect, state);
        if (!IsDrawable(rect))
            return;

        float scale = (float)CurrentAverageScale(state);
        canvas.FillRoundedRect(rect, command.Color, (float)(command.RadiusX * scale), (float)(command.RadiusY * scale));
    }

    private static void StrokeRoundedRect(BCanvas canvas, BRenderCommand.StrokeRoundedRect command, ReplayState state)
    {
        if (command.Color.A == 0 || command.Thickness <= 0)
            return;

        RectangleF rect = TransformRect(command.Rect, state);
        if (!IsDrawable(rect))
            return;

        float scale = (float)CurrentAverageScale(state);
        canvas.DrawRoundedRectangleStroke(
            rect,
            command.Color,
            (float)(command.RadiusX * scale),
            (float)(command.RadiusY * scale),
            (float)Math.Max(1.0, command.Thickness * scale));
    }

    private void DrawImage(BCanvas canvas, BRenderCommand.DrawImage command, ReplayState state)
    {
        if (command.Opacity <= 0)
            return;

        BBitmap? image = null;
        BLiveImage? liveImage = null;
        if (!command.Image.IsValid || (!_images.TryGetValue(command.Image.Handle.Id, out image) && !_liveImages.TryGetValue(command.Image.Handle.Id, out liveImage)))
            throw new ArgumentException($"Image #{command.Image.Handle.Id} was not created by this renderer.", nameof(command));

        RectangleF source = BRenderGeometry.ToRectangleF(command.Source);
        if (!IsDrawable(source))
            source = new RectangleF(0, 0, (float)command.Image.PixelSize.Width, (float)command.Image.PixelSize.Height);

        RectangleF destination = TransformRect(command.Destination, state);
        if (!IsDrawable(destination))
            return;

        // Whoever makes a list for this renderer brings other images to the size in which they are shown. A picture that is not
        // there yet cannot be brought to one.
        if (image is not null)
            canvas.DrawBitmap(image, destination, source, (float)command.Opacity);
        else if (state.PictureOf(liveImage!) is { } picture)
            canvas.DrawPicture(picture.Pixels, picture.IsPremultiplied, destination, source, (float)command.Opacity, command.Sampling);
    }

    /// <summary>Reports which real font (if any) backs text rendering; for host diagnostics.</summary>
    public static string DescribeSystemTextFont() => FallbackSystemFont.Describe();

    private void DrawText(BCanvas canvas, BRenderCommand.DrawText command, ReplayState state)
    {
        BTextRun run = command.Text;
        if (string.IsNullOrEmpty(run.Text) || run.Color.A == 0 || run.Font.Size <= 0)
            return;

        double fontSize = Math.Max(1.0, run.Font.Size);

        // A face the run carries is the one its layout measured (a web font), which no family name
        // would find on this machine: draw its own outlines.
        if (run.Font.Face is { } carried)
        {
            FillRun(canvas, carried, run, fontSize, command.Origin, run.Baseline, missing: null, carried.GetMissingAdvance(fontSize), state);
            return;
        }

        bool bold = run.Font.Weight >= BFontWeight.Bold;
        bool italic = run.Font.Slant is BFontSlant.Italic or BFontSlant.Oblique;

        // Prefer the host's face for the family that was actually asked for, then any host face,
        // then the built-in block font so text still renders on a font-less system. Resolving the
        // family matters because whoever laid this text out measured it in that family: drawing it
        // in another makes each run the wrong width for the space reserved for it. Must stay in
        // step with BTextMeasurer's fallback provider, which resolves the same way.
        BFontFace? face = FallbackSystemFont.For(run.Font.FamilyName, bold, italic)?.Face;
        // The baseline is the layout's when the run states one: the text was placed so that its
        // baseline lies there, and images and the next line stand on it. Otherwise 0.8em, which is
        // what BTextMeasurer reports to a caller laying text out with it.
        double baseline = run.Baseline ?? (fontSize * 0.8);
        if (face is not null && ComplexTextShaper.RequiresShaping(run.Text))
            DrawShapedText(canvas, run, face, command.Origin, baseline, fontSize, bold, state);
        else
            DrawTextByCharacter(canvas, run, face, command.Origin, baseline, fontSize, bold, state);
    }

    /// <summary>Fills the outlines of a run at once, so that glyphs that overlap (a mark on its base) are covered once.</summary>
    /// <param name="baseline">How far the baseline is below the origin; null for the ascender of the face.</param>
    /// <param name="missing">Is given where the pen is at each character that no font has, if the caller draws them.</param>
    /// <param name="missingAdvance">How far such a character moves it.</param>
    private static void FillRun(BCanvas canvas, BFontFace face, BTextRun run, double size, BPoint origin, double? baseline,
        List<double>? missing, double missingAdvance, ReplayState state)
    {
        BMatrix3x2 transform = state.Effective;
        double baselineY = origin.Y + (baseline ?? (face.Font.Ascender * (size / face.Font.UnitsPerEm)));
        double penX = origin.X;
        canvas.BeginContours();
        foreach ((TrueTypeFont? font, int codepoint, ShapedGlyph glyph) in new RunGlyphs(run.Text, face))
        {
            if (font is not null)
            {
                double scale = size / font.UnitsPerEm;
                double glyphX = penX + (glyph.XOffset * scale), glyphY = baselineY - (glyph.YOffset * scale);
                GlyphOutline outline = font.GetOutline(glyph.Glyph);

                // As in FillGlyph: only what can be seen is worth transforming.
                if (outline.Contours.Count > 0 && canvas.Reaches(new GlyphToDevice(transform, glyphX, glyphY, scale).ToDevice(outline.Bounds)))
                    canvas.AddContours(outline.Contours, new RunToDevice(transform, glyphX, glyphY, scale));
                penX += glyph.Advance * scale;
            }
            else if (!BlankCharacters.IsLineBreak(codepoint))
            {
                missing?.Add(penX);
                penX += missingAdvance;
            }
        }

        canvas.FillContours(run.Color);
    }

    /// <summary>Rounds as <see cref="BFontFace.GetRunOutline(string, double, BPoint, double?)"/> does, so both give the same shape.</summary>
    private readonly struct RunToDevice(BMatrix3x2 transform, double glyphX, double glyphY, double scale) : IPointMap
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public PointF ToDevice(PointF point)
        {
            BPoint transformed = transform.Transform(new BPoint((float)(glyphX + (point.X * scale)), (float)(glyphY - (point.Y * scale))));
            return new PointF((float)transformed.X, (float)transformed.Y);
        }
    }

    /// <summary>Draws cursive and right-to-left text: joined, and set in visual order.</summary>
    private static void DrawShapedText(BCanvas canvas, BTextRun run, BFontFace face, BPoint origin, double baseline, double fontSize, bool bold, ReplayState state)
    {
        var missing = new List<double>();
        FillRun(canvas, face, run, fontSize, origin, baseline, missing, BBlockFont.GetAdvance(fontSize), state);
        foreach (double penX in missing)
            DrawBlockGlyph(canvas, BBlockFont.Unknown, penX, origin.Y + baseline, fontSize, run.Color, bold, state);
    }

    /// <param name="face">Null on a system without fonts, where all characters are block glyphs.</param>
    private static void DrawTextByCharacter(BCanvas canvas, BTextRun run, BFontFace? face, BPoint origin, double baselineOffset, double fontSize, bool bold, ReplayState state)
    {
        double baseline = origin.Y + baselineOffset;
        double penX = origin.X;

        foreach ((TrueTypeFont? font, int codepoint, ShapedGlyph glyph) in new RunGlyphs(run.Text, face))
        {
            bool isSpace = BlankCharacters.IsSpace(codepoint);
            if (BlankCharacters.IsLineBreak(codepoint))
            {
                penX = origin.X;
            }
            else if (font is not null)
            {
                double scale = fontSize / font.UnitsPerEm;
                if (!isSpace)
                    FillGlyph(canvas, font.GetOutline(glyph.Glyph), new GlyphToDevice(state.Effective, penX, baseline, scale), run.Color);

                penX += glyph.Advance * scale;
            }
            else
            {
                if (!isSpace)
                    DrawBlockGlyph(canvas, codepoint, penX, baseline, fontSize, run.Color, bold, state);

                penX += BBlockFont.GetAdvance(fontSize);
            }
        }
    }

    private static void FillGlyph(BCanvas canvas, GlyphOutline outline, GlyphToDevice map, BColor color)
    {
        // Text is the one primitive a document issues thousands of times, and a document is usually
        // taller than the surface it is being drawn into, so a glyph is placed by its box first and
        // its points are transformed only if some of it can be seen.
        if (canvas.Reaches(map.ToDevice(outline.Bounds)))
            canvas.FillContours(outline.Contours, map, color);
    }

    private readonly struct GlyphToDevice(BMatrix3x2 transform, double penX, double baseline, double scale) : IPointMap
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public PointF ToDevice(PointF point)
        {
            // Font outlines are y-up; the surface is y-down, so mirror around
            // the baseline before applying the render transform.
            BPoint transformed = transform.Transform(new BPoint(penX + (point.X * scale), baseline - (point.Y * scale)));
            return new PointF((float)transformed.X, (float)transformed.Y);
        }

        /// <summary>The pixels a box in font units covers, and one more all round for rounding.</summary>
        public BPixelBox ToDevice(RectangleF box)
        {
            BRect device = BRenderGeometry.ToDeviceAabb(transform, new BRect(
                penX + (box.X * scale), baseline - (box.Bottom * scale), box.Width * scale, box.Height * scale));
            return BPixelBox.Touching(device.Left - 1, device.Top - 1, device.Right + 1, device.Bottom + 1);
        }
    }

    /// <summary>Draws a character that no font has. A block glyph is one em tall, with its foot 0.2em below the baseline.</summary>
    private static void DrawBlockGlyph(BCanvas canvas, int codepoint, double x, double baseline, double fontSize, BColor color, bool bold, ReplayState state)
    {
        string[] pattern = BBlockFont.GetPattern(codepoint);
        double y = baseline - (fontSize * 0.8);
        double cellW = Math.Max(1.0, fontSize * 0.54) / 5.0;
        double cellH = fontSize / 7.0;
        double inflate = bold ? Math.Max(1.0, cellW * 0.18) : 0.0;

        for (int row = 0; row < pattern.Length; row++)
        {
            string line = pattern[row];
            for (int col = 0; col < line.Length; col++)
            {
                if (line[col] == ' ')
                    continue;

                RectangleF rect = TransformRect(new BRect(
                    x + (col * cellW),
                    y + (row * cellH),
                    cellW + inflate,
                    cellH), state);
                if (IsDrawable(rect))
                    canvas.FillRect(rect, color);
            }
        }
    }

    private static RectangleF TransformRect(BRect rect, ReplayState state) =>
        BRenderGeometry.ToDeviceRectangle(state.Effective, rect);

    private static double CurrentAverageScale(ReplayState state) =>
        BRenderGeometry.AverageScale(state.Effective);

    private static bool IsDrawable(RectangleF rect) => BRenderGeometry.IsDrawable(rect);
}
