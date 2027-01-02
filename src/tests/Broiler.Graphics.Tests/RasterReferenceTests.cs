using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Broiler.Graphics.Tests;

/// <summary>
/// Holds the rasterizer to <see cref="ReferenceCanvas"/>, byte for byte.
/// </summary>
/// <remarks>
/// <para>
/// Every primitive is drawn at random — place, size, colour, transform, clips, layers and backdrop —
/// on a <see cref="BCanvas"/> and on the reference, and the two must agree on every byte, both on one
/// thread and with each fill split into bands. The drawings come from fixed seeds, so a failure names
/// one that can be drawn again.
/// </para>
/// <para>
/// <b>Why random rather than chosen.</b> The canvas is fast because it leaves things out: pixels the
/// clip cannot admit, edges a line cannot cross, arithmetic whose answer is known. Each omission is
/// right for the cases its author thought of, which are also the cases a hand-written test would try.
/// </para>
/// </remarks>
internal static class RasterReferenceTests
{
    private const int Width = 64;
    private const int Height = 48;
    private const int DrawingsPerPrimitive = 60;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach ((string name, Action<IRasterCanvas, Random> draw) in Primitives())
            tests.Add(($"Random {name} match the reference rasterizer", () => AssertMatchesReference(draw)));

        tests.Add(("A clip's block of pixels is the pixels whose centres it contains", ClipBlockIsExact));
        tests.Add(("A clip whose corners overlap can cut a row in two", OverlappingCornersMatchReference));
        tests.Add(("Many exclusions leave the gaps between them", ManyExclusionsMatchReference));
        tests.Add(("Lines that begin and end far away match the reference", DistantLinesMatchReference));
        tests.Add(("Polygons with points infinitely far away match the reference", InfinitePolygonsMatchReference));
        tests.Add(("Text that cannot be seen costs no outlines", UnseenTextAllocatesNoOutlines));
        tests.Add(("Thousands of edges in no order match the reference", TangledEdgesMatchReference));
        tests.Add(("Blending matches the reference for every colour, backdrop and alpha", BlendingMatchesReference));
        tests.Add(("Blending premultiplied colours matches the reference, however bright they are", PremultipliedBlendingMatchesReference));
        tests.Add(("An image that is drawn from far outside of it matches the reference", ImageFromOutsideMatchesReference));
        tests.Add(("Text matches its glyphs filled one by one by the reference", TextMatchesReference));
        tests.Add(("Text in a carried face matches its outline filled by the reference", CarriedFaceTextMatchesReference));
        tests.Add(("A translucent image matches the image in an opacity layer", TranslucentImageMatchesLayer));
        tests.Add(("A live image matches its picture on the reference", LiveImageMatchesPicture));
    }

    // ── Primitives on a canvas ───────────────────────────────────────────────

    private static IEnumerable<(string Name, Action<IRasterCanvas, Random> Draw)> Primitives()
    {
        yield return ("rectangles", (canvas, random) => canvas.FillRect(Rect(random), Color(random)));

        yield return ("rectangle strokes", (canvas, random) => canvas.DrawRectangleStroke(Rect(random), Color(random), random.Next(12) / 2f));

        yield return ("rounded rectangles", (canvas, random) =>
            canvas.FillRoundedRect(Rect(random), Color(random), Radius(random), Radius(random)));

        yield return ("rounded rectangle strokes", (canvas, random) =>
            canvas.DrawRoundedRectangleStroke(Rect(random), Color(random), Radius(random), Radius(random), random.Next(12) / 2f));

        yield return ("lines", (canvas, random) => canvas.DrawLine(Point(random), Point(random), Color(random), random.Next(20) / 2f));

        yield return ("path strokes", (canvas, random) => canvas.DrawPathStroke(Points(random, 1), Color(random), random.Next(20) / 2f));

        yield return ("polygons", (canvas, random) => canvas.FillPolygon(Points(random, 3), Color(random)));

        yield return ("outlines", (canvas, random) =>
        {
            var contours = new PointF[random.Next(1, 4)][];
            for (int i = 0; i < contours.Length; i++)
                contours[i] = Points(random, 1);
            canvas.FillGlyphContours(contours, Color(random));
        });

        yield return ("images", (canvas, random) =>
        {
            using BBitmap image = Image(random);
            canvas.DrawBitmap(image, Rect(random), SourceRect(random, image));
        });

        yield return ("pictures", (canvas, random) =>
        {
            using BBitmap image = Image(random);
            RectangleF source = SourceRect(random, image);
            RectangleF destination = Rect(random);
            if (random.Next(2) == 0)
                destination.Size = random.Next(2) == 0 ? source.Size : new SizeF(source.Width / 2, source.Height);
            canvas.DrawPicture(image, random.Next(2) == 0, destination, source, random.Next(1, 5) / 4f, (BImageSampling)random.Next(2));
        });

        yield return ("tiles", (canvas, random) =>
        {
            using BBitmap image = Image(random);
            canvas.FillRectTiled(image, Rect(random), SourceRect(random, image), Point(random));
        });

        yield return ("linear gradients", (canvas, random) =>
        {
            (BColor[] colors, float[]? stops) = Stops(random);
            canvas.FillLinearGradientRect(Rect(random), colors, stops, random.Next(-1, 9) * 45f + (random.Next(2) * random.NextSingle()));
        });

        yield return ("radial gradients", (canvas, random) =>
        {
            (BColor[] colors, float[]? stops) = Stops(random);
            canvas.FillRadialGradientRect(Rect(random), colors, stops, random.NextSingle(), random.NextSingle());
        });

        yield return ("conic gradients", (canvas, random) =>
        {
            (BColor[] colors, float[]? stops) = Stops(random);
            canvas.FillConicGradientRect(Rect(random), colors, stops, random.NextSingle(), random.NextSingle(), random.Next(-360, 360));
        });
    }

    private static void AssertMatchesReference(Action<IRasterCanvas, Random> primitive)
    {
        for (int seed = 0; seed < DrawingsPerPrimitive; seed++)
        {
            var reference = new ReferenceCanvas(Width, Height);
            DrawScene(reference, new Random(seed), primitive);
            byte[] expected = reference.ToRgba();

            foreach (int threads in (ReadOnlySpan<int>)[1, 4])
            {
                using var bitmap = new BBitmap(Width, Height);
                WithThreads(threads, () =>
                {
                    using BCanvas canvas = bitmap.OpenCanvas();
                    DrawScene(new TestedCanvas(canvas), new Random(seed), primitive);
                });
                AssertSame(expected, bitmap, $"drawing {seed} on {threads} thread(s)");
            }
        }
    }

    private static void DrawScene(IRasterCanvas canvas, Random random, Action<IRasterCanvas, Random> primitive)
    {
        // An untouched backdrop is transparent, which is what a layer starts from too.
        if (random.Next(3) is var backdrop and > 0)
            canvas.Clear(backdrop == 1 ? BColor.White : Color(random));

        canvas.Save();
        if (random.Next(2) == 0)
            canvas.Translate(Coordinate(random) / 8f, Coordinate(random) / 8f);
        if (random.Next(3) == 0)
            canvas.Scale(((ReadOnlySpan<float>)[0.5f, 1.37f, 2f])[random.Next(3)]);

        DrawNested(canvas, random, primitive, depth: 0);
        canvas.Restore();
    }

    /// <summary>A few drawings under a few clips, sometimes in a layer, sometimes in a layer in a layer.</summary>
    private static void DrawNested(IRasterCanvas canvas, Random random, Action<IRasterCanvas, Random> primitive, int depth)
    {
        int clips = random.Next(3);
        for (int i = 0; i < clips; i++)
            PushClip(canvas, random);

        for (int i = 0; i < 2; i++)
            primitive(canvas, random);

        if (depth < 2 && random.Next(2) == 0)
        {
            if (random.Next(2) == 0)
            {
                canvas.SaveOpacityLayer(random.Next(5) / 4f);
                DrawNested(canvas, random, primitive, depth + 1);
                canvas.RestoreOpacityLayer();
            }
            else
            {
                canvas.SaveBlendLayer(Enum.GetValues<BCanvas.BlendMode>()[random.Next(9)]);
                DrawNested(canvas, random, primitive, depth + 1);
                canvas.RestoreBlendLayer();
            }
        }

        for (int i = 0; i < clips; i++)
            canvas.PopClip();
    }

    private static void PushClip(IRasterCanvas canvas, Random random)
    {
        // Large enough, as a rule, for something to be left to draw.
        var rect = new RectangleF((Coordinate(random) / 4) - 4, (Coordinate(random) / 4) - 4, 12 + Math.Abs(Coordinate(random)), 12 + Math.Abs(Coordinate(random)));
        double[] Radii() => [.. Enumerable.Range(0, 8).Select(_ => (double)Radius(random))];
        switch (random.Next(6))
        {
            case 0: canvas.PushClipExclude(Rect(random)); break;
            case 1: canvas.PushClipExcludeRounded(Rect(random), Radii()); break;
            case 2: canvas.PushClipRounded(rect, Radii()); break;
            case 3: canvas.PushClipRounded(rect, [.. Enumerable.Repeat((double)Radius(random), 8)]); break;
            default: canvas.PushClip(rect); break;
        }
    }

    // ── Clips ────────────────────────────────────────────────────────────────

    /// <summary>
    /// A square clip is never asked about a pixel: its block stands in for it. So the block has to
    /// agree with the rectangle everywhere, above all where an edge runs through a pixel's centre.
    /// </summary>
    private static void ClipBlockIsExact()
    {
        var random = new Random(1);
        for (int i = 0; i < 4_000; i++)
        {
            RectangleF rect = i % 2 == 0
                ? new RectangleF(random.Next(-8, 40) / 4f, random.Next(-8, 40) / 4f, random.Next(-4, 40) / 4f, random.Next(-4, 40) / 4f)
                : new RectangleF((random.NextSingle() * 12) - 2, (random.NextSingle() * 12) - 2, random.NextSingle() * 10, random.NextSingle() * 10);
            BPixelBox box = BPixelBox.CentredIn(rect);

            for (int y = -4; y < 24; y++)
            {
                for (int x = -4; x < 24; x++)
                {
                    bool inBlock = x >= box.MinX && x <= box.MaxX && y >= box.MinY && y <= box.MaxY;
                    AssertEx.IsTrue(inBlock == rect.Contains(x + 0.5f, y + 0.5f), $"Pixel ({x},{y}) of {rect}.");
                }
            }
        }
    }

    /// <summary>
    /// Every other rounded clip leaves a row in one piece, so this is the one that looking for the two
    /// ends of a row gets wrong. A narrow corner sits above a wide one, both nearly as tall as the
    /// shape, and low down a row is inside the first, outside the second, and inside again.
    /// </summary>
    private static void OverlappingCornersMatchReference()
    {
        var shape = new RectangleF(4, 2, 52, 44);
        double[] radii = [3, 40, 0, 0, 0, 0, 32, 32];

        var reference = new ReferenceCanvas(Width, Height);
        reference.PushClipRounded(shape, radii);
        reference.FillRect(shape, BColor.Red);
        byte[] expected = reference.ToRgba();
        bool Painted(int x, int y) => expected[(((y * Width) + x) * 4) + 3] != 0;
        AssertEx.IsTrue(Painted(5, 40) && !Painted(12, 40) && Painted(40, 40), "The shape should cut row 40 in two.");

        using var bitmap = new BBitmap(Width, Height);
        using (BCanvas canvas = bitmap.OpenCanvas())
        {
            new TestedCanvas(canvas).PushClipRounded(shape, radii);
            canvas.FillRect(shape, BColor.Red);
        }

        AssertSame(expected, bitmap, "overlapping corners");
    }

    /// <summary>A row is cut into many runs, found from exclusions that overlap, touch and are in no order.</summary>
    private static void ManyExclusionsMatchReference() => AssertDrawsAsReference(200, static (canvas, random) =>
    {
        for (int i = random.Next(3, 14); i > 0; i--)
        {
            var rect = new RectangleF(random.Next(-8, 128) / 2f, random.Next(-8, 96) / 2f, random.Next(1, 40) / 2f, random.Next(1, 80) / 2f);
            if (random.Next(5) == 0)
                canvas.PushClipRounded(new RectangleF(random.Next(8), random.Next(8), 56, 40), [.. Enumerable.Repeat((double)random.Next(20), 8)]);
            else if (random.Next(2) == 0)
                canvas.PushClipExclude(rect);
            else
                canvas.PushClipExcludeRounded(rect, [.. Enumerable.Repeat((double)random.Next(12), 8)]);
        }

        canvas.FillRect(new RectangleF(0, 0, Width, Height), Color(random));
    });

    /// <summary>
    /// Only the pixels near a line are asked about. Far from the origin the arithmetic that decides
    /// about them is coarse, and none that it would paint may be left out.
    /// </summary>
    private static void DistantLinesMatchReference() => AssertDrawsAsReference(400, static (canvas, random) =>
    {
        float reach = MathF.Pow(10, random.Next(2, 7));
        PointF through = new(random.NextSingle() * Width, random.NextSingle() * Height);
        double angle = random.Next(3) == 0 ? random.Next(8) * Math.PI / 4 : random.NextDouble() * Math.Tau;
        (float x, float y) = ((float)Math.Cos(angle) * reach, (float)Math.Sin(angle) * reach);
        canvas.DrawLine(new PointF(through.X - x, through.Y - y), new PointF(through.X + x, through.Y + y), Color(random), random.Next(12));
    });

    private static void InfinitePolygonsMatchReference() => AssertDrawsAsReference(200, static (canvas, random) =>
    {
        PointF[] points = Points(random, 3);
        ReadOnlySpan<float> far = [float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, 1e30f];
        points[random.Next(points.Length)].X = far[random.Next(far.Length)];
        canvas.FillPolygon(points, Color(random));
    });

    private static void AssertDrawsAsReference(int drawings, Action<IRasterCanvas, Random> draw)
    {
        for (int seed = 0; seed < drawings; seed++)
        {
            var reference = new ReferenceCanvas(Width, Height);
            draw(reference, new Random(seed));

            using var bitmap = new BBitmap(Width, Height);
            using (BCanvas canvas = bitmap.OpenCanvas())
                draw(new TestedCanvas(canvas), new Random(seed));
            AssertSame(reference.ToRgba(), bitmap, $"drawing {seed}");
        }
    }

    /// <summary>
    /// Edges are let in one by one, each at its place, until that is too much work and the line is sorted
    /// instead. These slivers all start on one line and then cross each other: both take the other way.
    /// </summary>
    private static void TangledEdgesMatchReference()
    {
        var random = new Random(11);
        PointF[][] slivers = [.. Enumerable.Range(0, 6000).Select(_ =>
        {
            (float top, float bottom) = (random.NextSingle() * Width, random.NextSingle() * Width);
            return new PointF[] { new(top, 1), new(top + 0.02f, 1), new(bottom + 0.02f, Height - 1), new(bottom, Height - 1) };
        })];

        var reference = new ReferenceCanvas(Width, Height);
        reference.FillGlyphContours(slivers, BColor.Red);
        byte[] expected = reference.ToRgba();
        AssertEx.IsTrue(expected.Where((_, i) => i % 4 == 3).Distinct().Count() > 50, "They cover parts of the pixels.");
        foreach (int threads in (ReadOnlySpan<int>)[1, 4])
        {
            using var bitmap = new BBitmap(Width, Height);
            WithThreads(threads, () =>
            {
                using BCanvas canvas = bitmap.OpenCanvas();
                canvas.FillGlyphContours(slivers, BColor.Red);
            });
            AssertSame(expected, bitmap, $"slivers on {threads} thread(s)");
        }

        // Let in one by one, 120,000 edges on a single line would have to move three billion times.
        PointF[][] flat = [.. Enumerable.Range(0, 60_000).Select(_ => random.NextSingle() * Width).Select(static x =>
            new PointF[] { new(x, 1), new(x + 0.02f, 1), new(x + 0.02f, 1.3f), new(x, 1.3f) })];
        AssertEx.FinishesWithin(TimeSpan.FromSeconds(1), "Filling a line", () =>
        {
            using var bitmap = new BBitmap(Width, Height);
            using BCanvas canvas = bitmap.OpenCanvas();
            canvas.FillGlyphContours(flat, BColor.Red);
        });
    }

    // ── Blending ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Every value a source channel can have over every value a backdrop channel can, at every source
    /// alpha: on an opaque backdrop, on an empty one, and on one translucent one per alpha.
    /// </summary>
    private static void BlendingMatchesReference()
    {
        // The three channels run through their values in different orders, so a carry from one into
        // the next would show.
        static BColor Source(int value, int alpha) => new((byte)value, (byte)(255 - value), (byte)(value ^ 0xA5), (byte)alpha);
        static BColor Backdrop(int value, int alpha) => new((byte)value, (byte)(value ^ 0x3C), (byte)(255 - value), (byte)alpha);

        Parallel.For(0, 256, alpha =>
        {
            foreach (int backdropAlpha in (ReadOnlySpan<int>)[255, 0, ((alpha * 7) + 1) % 256])
            {
                using var bitmap = new BBitmap(256, 256);
                using BCanvas canvas = bitmap.OpenCanvas();
                for (int y = 0; y < 256; y++)
                {
                    for (int x = 0; x < 256; x++)
                        bitmap.SetPixel(x, y, Backdrop(x, backdropAlpha));
                    canvas.FillRect(new RectangleF(0, y, 256, 1), Source(y, alpha));
                }

                for (int y = 0; y < 256; y++)
                {
                    for (int x = 0; x < 256; x++)
                    {
                        BColor expected = ReferenceCanvas.Blend(Source(y, alpha), Backdrop(x, backdropAlpha), BCanvas.BlendMode.normal);
                        if (bitmap.GetPixel(x, y) != expected)
                            throw new AssertException($"{Source(y, alpha)} over {Backdrop(x, backdropAlpha)} should be {expected}, but was {bitmap.GetPixel(x, y)}.");
                    }
                }
            }
        });
    }

    /// <summary>As above, and most of these colours are brighter than their alpha allows.</summary>
    private static void PremultipliedBlendingMatchesReference()
    {
        static BColor Source(int value, int alpha) => new((byte)value, (byte)(255 - value), (byte)(value ^ 0xA5), (byte)alpha);
        static BColor Backdrop(int value, int alpha) => new((byte)value, (byte)(value ^ 0x3C), (byte)(255 - value), (byte)alpha);

        Parallel.For(0, 256, alpha =>
        {
            foreach (int backdropAlpha in (ReadOnlySpan<int>)[255, 0, ((alpha * 7) + 1) % 256])
            {
                using var picture = new BBitmap(256, 256);
                using var bitmap = new BBitmap(256, 256);
                for (int y = 0; y < 256; y++)
                {
                    for (int x = 0; x < 256; x++)
                    {
                        picture.SetPixel(x, y, Source(y, alpha));
                        bitmap.SetPixel(x, y, Backdrop(x, backdropAlpha));
                    }
                }

                var all = new RectangleF(0, 0, 256, 256);
                using (BCanvas canvas = bitmap.OpenCanvas())
                    canvas.DrawPicture(picture, isPremultiplied: true, all, all, 1f, BImageSampling.Linear);

                for (int y = 0; y < 256; y++)
                {
                    for (int x = 0; x < 256; x++)
                    {
                        BColor expected = ReferenceCanvas.BlendPremultiplied(Source(y, alpha), Backdrop(x, backdropAlpha));
                        if (bitmap.GetPixel(x, y) != expected)
                            throw new AssertException($"{Source(y, alpha)} over {Backdrop(x, backdropAlpha)} should be {expected}, but was {bitmap.GetPixel(x, y)}.");
                    }
                }
            }
        });
    }

    /// <summary>
    /// The first columns show the edge of the image again and again, and the others leave out every second column. So many columns
    /// lie between the first and the last one as if none was left out.
    /// </summary>
    private static void ImageFromOutsideMatchesReference()
    {
        using var image = new BBitmap(8, 8);
        for (int i = 0; i < 64; i++)
            image.SetPixel(i % 8, i / 8, new BColor((byte)(i * 4), (byte)(255 - i), (byte)i));

        foreach (RectangleF source in new[] { new RectangleF(-6, -6, 12, 12), new RectangleF(3, 3, 12, 12), new RectangleF(-3, -3, 8, 8), new RectangleF(0, 0, 8, 8) })
        {
            var reference = new ReferenceCanvas(Width, Height);
            using var bitmap = new BBitmap(Width, Height);
            using (BCanvas canvas = bitmap.OpenCanvas())
            {
                foreach (IRasterCanvas target in new IRasterCanvas[] { reference, new TestedCanvas(canvas) })
                {
                    target.DrawBitmap(image, new RectangleF(1, 1, 6, 6), source);
                    target.DrawBitmap(image, new RectangleF(10.3f, 1.6f, 8, 8), source);
                    target.DrawPicture(image, isPremultiplied: true, new RectangleF(20, 1, 6, 6), source, 1f, BImageSampling.NearestNeighbor);
                }
            }

            AssertSame(reference.ToRgba(), bitmap, $"drawing from {source}");
        }
    }

    // ── Text and images through the renderer ─────────────────────────────────

    private static void TextMatchesReference()
    {
        if (FallbackSystemFont.Shared is null)
        {
            Console.WriteLine("         (no host font; text not compared)");
            return;
        }

        AssertRendererMatchesReference((random, list, reference, transform) =>
        {
            BTextRun run = Run(random, face: null);
            var origin = new BPoint(random.Next(-40, 60), random.Next(-20, 48) + random.NextDouble());
            list.DrawText(run, origin);

            BFontFace face = FallbackSystemFont.For(run.Font.FamilyName, run.Font.Weight >= BFontWeight.Bold, italic: false)!.Face;
            double penX = origin.X;
            double baseline = origin.Y + (run.Font.Size * 0.8);
            foreach (char character in run.Text)
            {
                TrueTypeFont font = face.FindGlyph(character, out int glyph) ?? throw new AssertException($"No installed font has a '{character}'.");
                double scale = run.Font.Size / font.UnitsPerEm;
                reference.FillGlyphContours(
                    [.. font.GetGlyphContours(glyph).Select(contour => ToDevice(contour, transform, p => new BPoint(penX + (p.X * scale), baseline - (p.Y * scale))))], run.Color);
                penX += font.GetAdvanceWidth(glyph) * scale;
            }
        });
    }

    private static void CarriedFaceTextMatchesReference()
    {
        if (FallbackSystemFont.Shared is not { } font || BFontFace.Load(File.ReadAllBytes(font.FilePath)) is not { } face)
        {
            Console.WriteLine("         (no host font; text not compared)");
            return;
        }

        AssertRendererMatchesReference((random, list, reference, transform) =>
        {
            BTextRun run = Run(random, face);
            var origin = new BPoint(random.Next(-40, 60), random.Next(-20, 48) + random.NextDouble());
            list.DrawText(run, origin);

            // One fill for the whole run, so glyphs that overlap are covered once.
            reference.FillGlyphContours(
                [.. face.GetRunOutline(run.Text, run.Font.Size, origin).Select(contour => ToDevice(contour, transform, p => new BPoint(p.X, p.Y)))], run.Color);
        });
    }

    /// <summary>
    /// A page in a web font is mostly out of sight. Its outlines used to be built all the same, on every
    /// frame and for every band of a printed page: 60 MB for a thousand lines.
    /// </summary>
    private static void UnseenTextAllocatesNoOutlines()
    {
        if (FallbackSystemFont.Shared is not { } font || BFontFace.Load(File.ReadAllBytes(font.FilePath)) is not { } face)
        {
            Console.WriteLine("         (no host font; allocations not measured)");
            return;
        }

        var list = new BRenderList();
        var run = new BTextRun("The quick brown fox jumps over the lazy dog", new BFontStyle("Web", 14) { Face = face }, BColor.Black);
        for (int i = 0; i < 100; i++)
            list.DrawText(run, new BPoint(0, 1000 + (i * 18)));

        using var renderer = new BImageRenderer();
        using IBroilerSurface surface = renderer.CreateSurface(new BSurfaceDescriptor(new BSize(Width, Height), 1));
        var frame = new BFrameContext(BColor.White);
        renderer.Render(surface, list, frame);

        long before = GC.GetAllocatedBytesForCurrentThread();
        renderer.Render(surface, list, frame);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        AssertEx.IsTrue(allocated < 64 * 1024, $"A frame of unseen text allocated {allocated} bytes.");
    }

    private static void TranslucentImageMatchesLayer() => AssertRendererMatchesReference((random, list, reference, transform) =>
    {
        BBitmap image = Image(random);
        RectangleF source = SourceRect(random, image);
        var destination = new BRect(random.Next(-8, 50), random.Next(-8, 40), random.Next(1, 40), random.Next(1, 40));
        double opacity = random.Next(1, 5) / 4.0;

        list.DrawImage(list.Upload(image), new BRect(source.X, source.Y, source.Width, source.Height), destination, opacity);
        reference.SaveOpacityLayer((float)opacity);
        reference.DrawBitmap(image, ToRectangleF(BRenderGeometry.ToDeviceAabb(transform, destination)), source);
        reference.RestoreOpacityLayer();
    });

    private static void LiveImageMatchesPicture() => AssertRendererMatchesReference((random, list, reference, transform) =>
    {
        BBitmap image = Image(random);
        RectangleF source = SourceRect(random, image);
        var destination = new BRect(random.Next(-8, 50), random.Next(-8, 40), random.Next(1, 40), random.Next(1, 40));
        double opacity = random.Next(1, 5) / 4.0;
        bool isPremultiplied = random.Next(2) == 0;
        var surface = new BBitmapSurface(isPremultiplied ? BSurfaceAlpha.Premultiplied : BSurfaceAlpha.Straight);
        surface.Show(image);

        list.DrawImage(list.Upload(surface), new BRect(source.X, source.Y, source.Width, source.Height), destination, opacity);
        reference.DrawPicture(image, isPremultiplied, ToRectangleF(BRenderGeometry.ToDeviceAabb(transform, destination)), source, (float)opacity, BImageSampling.Linear);
    });

    /// <summary>A render list and the renderer whose images it draws.</summary>
    private sealed class RecordingList(BImageRenderer renderer)
    {
        public BRenderList Commands { get; } = new();

        public BImageHandle Upload(BBitmap image) => renderer.CreateImage(image.ToPixelBuffer());

        public BImageHandle Upload(ILiveSurface surface) => renderer.CreateImage(surface);

        public void DrawText(BTextRun run, BPoint origin) => Commands.DrawText(run, origin);

        public void DrawImage(BImageHandle image, BRect source, BRect destination, double opacity) =>
            Commands.DrawImage(image, source, destination, opacity);
    }

    /// <summary>
    /// Replays random lists through <see cref="BImageRenderer"/>, each a few items under a clip and a
    /// transform, against the same items drawn on the reference in device space.
    /// </summary>
    private static void AssertRendererMatchesReference(Action<Random, RecordingList, ReferenceCanvas, BMatrix3x2> item)
    {
        for (int seed = 0; seed < DrawingsPerPrimitive; seed++)
        {
            var random = new Random(seed);
            double dpiScale = ((ReadOnlySpan<double>)[1, 1.25, 2])[random.Next(3)];
            BMatrix3x2 transform = random.Next(4) switch
            {
                0 => BMatrix3x2.Identity,
                1 => BMatrix3x2.Translation(random.NextDouble() * 9, -random.NextDouble() * 9),
                2 => BMatrix3x2.Scale(0.5 + random.NextDouble(), 0.5 + random.NextDouble()),
                _ => new BMatrix3x2(0.9, 0.3 * random.NextDouble(), -0.4 * random.NextDouble(), 1.1, 5, -3),
            };
            BMatrix3x2 device = transform * BMatrix3x2.Scale(dpiScale, dpiScale);
            var clip = new BRect(random.Next(-9, 20), random.Next(-9, 20), random.Next(9, 60), random.Next(9, 60));

            using var renderer = new BImageRenderer();
            var list = new RecordingList(renderer);
            var reference = new ReferenceCanvas((int)Math.Ceiling(Width * dpiScale), (int)Math.Ceiling(Height * dpiScale));
            reference.Clear(BColor.White);

            list.Commands.PushTransform(transform);
            for (int i = 0; i < 3; i++)
            {
                bool clipped = random.Next(3) > 0;
                if (clipped)
                {
                    list.Commands.PushClip(clip);
                    reference.PushClip(ToRectangleF(BRenderGeometry.ToDeviceAabb(device, clip)));
                }

                item(random, list, reference, device);
                if (clipped)
                {
                    list.Commands.PopClip();
                    reference.PopClip();
                }
            }

            list.Commands.PopTransform();
            byte[] expected = reference.ToRgba();
            foreach (int threads in (ReadOnlySpan<int>)[1, 4])
            {
                WithThreads(threads, () =>
                {
                    using BBitmap actual = renderer.RenderToImage(
                        list.Commands, new BSurfaceDescriptor(new BSize(Width, Height), dpiScale), new BFrameContext(BColor.White));
                    AssertSame(expected, actual, $"list {seed} on {threads} thread(s)");
                });
            }
        }
    }

    private static BTextRun Run(Random random, BFontFace? face)
    {
        const string text = "Sphinx of black quartz, judge my vow: 0123456789 & @%";
        int start = random.Next(text.Length - 12);
        var font = new BFontStyle(string.Empty, random.Next(5, 40), random.Next(4) == 0 ? BFontWeight.Bold : BFontWeight.Normal) { Face = face };
        return new BTextRun(text.Substring(start, random.Next(1, 12)), font, Color(random));
    }

    private static PointF[] ToDevice(PointF[] contour, BMatrix3x2 transform, Func<PointF, BPoint> place) =>
        [.. contour.Select(place).Select(transform.Transform).Select(p => new PointF((float)p.X, (float)p.Y))];

    private static RectangleF ToRectangleF(BRect rect) => new((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);

    // ── Random input ─────────────────────────────────────────────────────────

    /// <summary>
    /// Somewhere on the surface or a little off it, half the time on an eighth of a pixel: that is
    /// where the pixel centres and an outline's sample lines are, and so where a comparison that is
    /// off by its equality goes wrong.
    /// </summary>
    private static float Coordinate(Random random)
    {
        float value = (random.NextSingle() * 90) - 12;
        return random.Next(2) == 0 ? MathF.Round(value * 8) / 8 : value;
    }

    private static PointF Point(Random random) => new(Coordinate(random), Coordinate(random));

    private static PointF[] Points(Random random, int atLeast)
    {
        var points = new PointF[random.Next(atLeast, 13)];
        for (int i = 0; i < points.Length; i++)
            points[i] = i > 0 && random.Next(5) == 0 ? new PointF(Coordinate(random), points[i - 1].Y) : Point(random);
        return points;
    }

    private static RectangleF Rect(Random random) =>
        new(Coordinate(random), Coordinate(random), Math.Max(0, Coordinate(random)), Math.Max(0, Coordinate(random)));

    private static float Radius(Random random) => random.Next(3) switch
    {
        0 => 0,
        1 => random.Next(1, 24) / 2f,
        _ => random.NextSingle() * 60,
    };

    private static BColor Color(Random random)
    {
        int alpha = random.Next(8) switch { 0 => 0, 1 => 1, 2 => 254, 3 or 4 => random.Next(256), _ => 255 };
        return new BColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)alpha);
    }

    private static BBitmap Image(Random random)
    {
        // An opaque image is copied where that is possible, so there have to be enough of them.
        var image = new BBitmap(random.Next(1, 12), random.Next(1, 12));
        bool isOpaque = random.Next(2) == 0;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                BColor color = Color(random);
                image.SetPixel(x, y, isOpaque ? new BColor(color.R, color.G, color.B) : color);
            }
        }

        return image;
    }

    /// <summary>The whole image, or a region that may reach past its edges.</summary>
    private static RectangleF SourceRect(Random random, BBitmap image) => random.Next(2) == 0
        ? new RectangleF(0, 0, image.Width, image.Height)
        : new RectangleF(random.Next(-2, 9) + random.NextSingle(), random.Next(-2, 9), 0.5f + (random.NextSingle() * 12), random.Next(1, 12));

    private static (BColor[] Colors, float[]? Stops) Stops(Random random)
    {
        BColor[] colors = [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => Color(random))];
        float[]? stops = random.Next(3) switch
        {
            0 => null,
            1 => [.. colors.Select(_ => (random.NextSingle() * 1.4f) - 0.2f).Order()],
            _ => [.. colors.Select(_ => random.Next(5) / 4f)],
        };
        return (colors, stops);
    }

    // ── Comparing ────────────────────────────────────────────────────────────

    /// <summary>Runs with a thread budget, and with every fill large enough to use it.</summary>
    private static void WithThreads(int threads, Action render)
    {
        (int degree, int area, int bandArea) =
            (BRasterParallelism.MaxDegreeOfParallelism, BRasterParallelism.MinimumParallelArea, BRasterParallelism.MinimumBandArea);
        (BRasterParallelism.MaxDegreeOfParallelism, BRasterParallelism.MinimumParallelArea, BRasterParallelism.MinimumBandArea) = (threads, 1, 1);
        try
        {
            render();
        }
        finally
        {
            (BRasterParallelism.MaxDegreeOfParallelism, BRasterParallelism.MinimumParallelArea, BRasterParallelism.MinimumBandArea) = (degree, area, bandArea);
        }
    }

    private static void AssertSame(byte[] expected, BBitmap actual, string drawing)
    {
        int difference = expected.AsSpan().CommonPrefixLength(actual.Rgba);
        if (difference == expected.Length && expected.Length == actual.Rgba.Length)
            return;

        int pixel = difference / 4;
        (int x, int y) = (pixel % actual.Width, pixel / actual.Width);
        throw new AssertException(
            $"{drawing}: pixel ({x},{y}) should be [{string.Join(", ", expected[(pixel * 4)..((pixel * 4) + 4)])}], but was {actual.GetPixel(x, y)}.");
    }
}
