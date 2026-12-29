using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace Broiler.Graphics.Tests;

internal static class BitmapCanvasTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("BBitmap stores and copies RGBA pixels", BitmapStoresPixels));
        tests.Add(("BCanvas fills and clips rectangles", CanvasFillRespectsClip));
        tests.Add(("BCanvas scales draws about the origin", CanvasScaleMagnifiesDraws));
        tests.Add(("BCanvas composites opacity layers", CanvasOpacityLayerComposites));
        tests.Add(("BCanvas fills gradients", CanvasGradientFills));
        tests.Add(("BCanvas draws bitmap regions", CanvasDrawsBitmapRegions));
        tests.Add(("BCanvas rounds one corner without squaring the rest", CanvasRoundsASingleCorner));
        tests.Add(("BCanvas lays a translucent outline on once where its sides meet", TranslucentOutlineIsEven));
        tests.Add(("BCanvas rejects drawing on or from a disposed bitmap", DisposedBitmapsAreRejected));
        tests.Add(("BCanvas survives coordinates that are not on any surface", UnusableCoordinatesAreHarmless));
        tests.Add(("BCanvas draws nothing in a layer its clip leaves empty", LayerUnderEmptyClipDrawsNothing));
        tests.Add(("BCanvas layers take no more memory than their clip admits", LayerIsNoLargerThanItsClip));
        tests.Add(("BCanvas layers reuse memory, and show nothing of what was in it", LayersReuseMemory));
        tests.Add(("BCanvas layers keep to the clip they were started under", LayerKeepsToItsClip));
        tests.Add(("A frame of text and shapes allocates next to nothing", RepeatedFrameAllocatesLittle));
    }

    private static void BitmapStoresPixels()
    {
        using var bitmap = new BBitmap(2, 1);
        bitmap.SetPixel(0, 0, BColor.Red);
        bitmap.SetPixel(1, 0, new BColor(1, 2, 3, 4));

        AssertEx.AreEqual(BColor.Red, bitmap.GetPixel(0, 0));
        AssertEx.AreEqual(new BColor(1, 2, 3, 4), bitmap.GetPixel(1, 0));

        using BBitmap copy = bitmap.Copy();
        copy.SetPixel(0, 0, BColor.Blue);

        AssertEx.AreEqual(BColor.Red, bitmap.GetPixel(0, 0));
        AssertEx.AreEqual(BColor.Blue, copy.GetPixel(0, 0));
    }

    private static void CanvasFillRespectsClip()
    {
        using var bitmap = new BBitmap(4, 4);
        using BCanvas canvas = bitmap.OpenCanvas();

        canvas.PushClip(new RectangleF(1, 1, 2, 2));
        canvas.FillRect(new RectangleF(0, 0, 4, 4), BColor.Green);
        canvas.PopClip();

        AssertEx.AreEqual(BColor.Transparent, bitmap.GetPixel(0, 0));
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(1, 1));
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(2, 2));
        AssertEx.AreEqual(BColor.Transparent, bitmap.GetPixel(3, 3));
    }

    private static void CanvasScaleMagnifiesDraws()
    {
        using var bitmap = new BBitmap(8, 8);
        using BCanvas canvas = bitmap.OpenCanvas();

        // A uniform 2× scale maps the layout rect (1,1,2,2) to device (2,2,4,4): pixels x,y in [2,5].
        canvas.Save();
        canvas.Scale(2f);
        canvas.FillRect(new RectangleF(1, 1, 2, 2), BColor.Green);
        canvas.Restore();

        AssertEx.AreEqual(BColor.Transparent, bitmap.GetPixel(1, 1)); // above/left of the scaled rect
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(2, 2));       // scaled top-left
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(5, 5));       // scaled bottom-right
        AssertEx.AreEqual(BColor.Transparent, bitmap.GetPixel(6, 6)); // just past the scaled rect

        // Restore() returned the scale to 1, so a subsequent draw is unscaled again.
        canvas.FillRect(new RectangleF(0, 0, 1, 1), BColor.Blue);
        AssertEx.AreEqual(BColor.Blue, bitmap.GetPixel(0, 0));
    }

    private static void CanvasOpacityLayerComposites()
    {
        using var bitmap = new BBitmap(1, 1);
        bitmap.Clear(BColor.White);

        using BCanvas canvas = bitmap.OpenCanvas();
        canvas.SaveOpacityLayer(0.5f);
        canvas.FillRect(new RectangleF(0, 0, 1, 1), BColor.Black);
        canvas.RestoreOpacityLayer();

        BColor pixel = bitmap.GetPixel(0, 0);
        AssertEx.AreEqual(255, pixel.A);
        AssertEx.IsTrue(pixel.R is >= 126 and <= 128, $"Expected half-gray red channel, got {pixel.R}.");
        AssertEx.IsTrue(pixel.G is >= 126 and <= 128, $"Expected half-gray green channel, got {pixel.G}.");
        AssertEx.IsTrue(pixel.B is >= 126 and <= 128, $"Expected half-gray blue channel, got {pixel.B}.");
    }

    private static void CanvasGradientFills()
    {
        using var bitmap = new BBitmap(3, 1);
        using BCanvas canvas = bitmap.OpenCanvas();

        canvas.FillLinearGradientRect(
            new RectangleF(0, 0, 3, 1),
            new[] { BColor.Black, BColor.White },
            new[] { 0f, 1f },
            90f);

        AssertEx.IsTrue(bitmap.GetPixel(0, 0).R < bitmap.GetPixel(2, 0).R);
    }

    private static void CanvasDrawsBitmapRegions()
    {
        using var source = new BBitmap(2, 1);
        source.SetPixel(0, 0, BColor.Red);
        source.SetPixel(1, 0, BColor.Blue);

        using var destination = new BBitmap(2, 1);
        using BCanvas canvas = destination.OpenCanvas();
        canvas.DrawBitmap(source, new RectangleF(0, 0, 2, 1), new RectangleF(0, 0, 2, 1));

        AssertEx.AreEqual(BColor.Red, destination.GetPixel(0, 0));
        AssertEx.AreEqual(BColor.Blue, destination.GetPixel(1, 0));
    }

    /// <summary>
    /// A rounded clip with only one non-zero corner must cut that corner and leave the other three
    /// square. The containment test used to answer "in the band between two opposing radii?", and a
    /// band spans the whole box once its opposing corner is square — so a lone rounded corner
    /// clipped nothing at all and the shape came out a plain rectangle.
    /// </summary>
    private static void CanvasRoundsASingleCorner()
    {
        using var bitmap = new BBitmap(10, 10);
        using BCanvas canvas = bitmap.OpenCanvas();

        // Top-left corner rounded by 6px; the other three square.
        canvas.PushClipRounded(new RectangleF(0, 0, 10, 10), 6, 6, 0, 0, 0, 0, 0, 0);
        canvas.FillRect(new RectangleF(0, 0, 10, 10), BColor.Green);
        canvas.PopClip();

        // (0,0) is 8.0 from the corner arc's centre (6,6) — outside it, so cut away.
        AssertEx.AreEqual(BColor.Transparent, bitmap.GetPixel(0, 0));

        // The three square corners, and the middle, all survive.
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(9, 0));
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(9, 9));
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(0, 9));
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(5, 5));
    }

    /// <summary>
    /// An outline is drawn as its four sides and a path as its segments, which share the pixels at the
    /// corners. A translucent colour used to be blended there twice, so the corners came out darker.
    /// </summary>
    private static void TranslucentOutlineIsEven()
    {
        var half = new BColor(0, 0, 0, 128);
        using var bitmap = new BBitmap(40, 20);
        bitmap.Clear(BColor.White);
        using BCanvas canvas = bitmap.OpenCanvas();
        canvas.DrawRectangleStroke(new RectangleF(1, 1, 16, 16), half, 3);
        canvas.DrawPathStroke([new PointF(22, 4), new PointF(35, 4), new PointF(35, 16)], half, 4);

        BColor gray = bitmap.GetPixel(9, 2);
        AssertEx.AreEqual(127, (int)gray.R);
        foreach ((int x, int y) in new[] { (1, 1), (16, 1), (1, 16), (16, 16), (3, 3), (1, 9), (16, 9), (9, 16), (28, 4), (35, 4), (35, 12) })
            AssertEx.AreEqual(gray, bitmap.GetPixel(x, y), $"Pixel ({x},{y}) of the outline.");
        AssertEx.AreEqual(BColor.White, bitmap.GetPixel(9, 9));
    }

    private static void DisposedBitmapsAreRejected()
    {
        var image = new BBitmap(4, 4);
        image.Dispose();
        using var bitmap = new BBitmap(8, 8);
        using BCanvas canvas = bitmap.OpenCanvas();
        AssertEx.Throws<ObjectDisposedException>(() => canvas.DrawBitmap(image, new RectangleF(0, 0, 8, 8), new RectangleF(0, 0, 4, 4)));
        AssertEx.Throws<ObjectDisposedException>(() => canvas.FillRectTiled(image, new RectangleF(0, 0, 8, 8), new RectangleF(0, 0, 4, 4), PointF.Empty));

        bitmap.Dispose();
        AssertEx.Throws<ObjectDisposedException>(() => canvas.FillRect(new RectangleF(0, 0, 8, 8), BColor.Red));
        AssertEx.Throws<ObjectDisposedException>(() => canvas.FillGlyphContours([[new PointF(0, 0), new PointF(8, 0), new PointF(4, 8)]], BColor.Red));
    }

    /// <summary>
    /// Layout can hand over an infinity or a NaN, or a box a transform has thrown a long way off.
    /// Nothing sensible can be drawn of those, but what follows them must be.
    /// </summary>
    private static void UnusableCoordinatesAreHarmless()
    {
        using var bitmap = new BBitmap(16, 16);
        using BCanvas canvas = bitmap.OpenCanvas();
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f, -1e30f, 3e9f, -3e9f })
        {
            var rect = new RectangleF(value, value, 4, 4);
            canvas.FillRect(rect, BColor.Red);
            canvas.FillRect(new RectangleF(2, 2, value, value), BColor.Transparent);
            canvas.DrawLine(new PointF(value, 1), new PointF(4, value), BColor.Red);
            canvas.FillPolygon([new PointF(value, 0), new PointF(8, value), new PointF(0, 8)], BColor.Red);
            canvas.FillGlyphContours([[new PointF(value, 0), new PointF(8, value), new PointF(0, 8), new PointF(3, value)]], BColor.Red);
            canvas.PushClip(rect);
            canvas.PushClipRounded(new RectangleF(0, 0, value, 8), value, value, 1, 1, 1, 1, 1, 1);
            canvas.SaveOpacityLayer(0.5f);
            canvas.FillRect(new RectangleF(0, 0, 16, 16), BColor.Red);
            canvas.RestoreOpacityLayer();
            canvas.PopClip();
            canvas.PopClip();
        }

        canvas.FillRect(new RectangleF(0, 0, 16, 16), BColor.Green);
        for (int i = 0; i < 16; i++)
            AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(i, 15 - i));
    }

    private static void LayerUnderEmptyClipDrawsNothing()
    {
        using var bitmap = new BBitmap(8, 8);
        bitmap.Clear(BColor.White);
        using BCanvas canvas = bitmap.OpenCanvas();
        canvas.PushClip(new RectangleF(20, 20, 4, 4));
        canvas.SaveOpacityLayer(0.5f);
        canvas.Clear(BColor.Red);
        canvas.SaveBlendLayer(BCanvas.BlendMode.multiply);
        canvas.FillRect(new RectangleF(0, 0, 40, 40), BColor.Red);
        canvas.RestoreBlendLayer();
        canvas.RestoreOpacityLayer();
        canvas.PopClip();
        AssertEx.AreEqual(BColor.White, bitmap.GetPixel(4, 4));

        // What comes after the layer is unaffected by it.
        canvas.FillRect(new RectangleF(0, 0, 8, 8), BColor.Green);
        AssertEx.AreEqual(BColor.Green, bitmap.GetPixel(4, 4));
    }

    /// <summary>
    /// A layer lands on the pixels its clip admitted when it was started, whether or not the clip is
    /// still there when the layer is drawn on.
    /// </summary>
    /// <remarks>
    /// The two used to differ at an edge that runs through a pixel: with the clip popped inside the
    /// layer, a pixel the clip only touched was let through as well.
    /// </remarks>
    private static void LayerKeepsToItsClip()
    {
        foreach (bool popInsideLayer in new[] { false, true })
        {
            using var bitmap = new BBitmap(8, 1);
            using BCanvas canvas = bitmap.OpenCanvas();
            canvas.PushClip(new RectangleF(1.7f, 0, 4, 1));
            canvas.SaveOpacityLayer(1f);
            if (popInsideLayer)
                canvas.PopClip();
            canvas.FillRect(new RectangleF(0, 0, 8, 1), BColor.Red);
            canvas.RestoreOpacityLayer();

            // From 1.7 to 5.7 lie the centres of pixels 2 to 5.
            for (int x = 0; x < 8; x++)
                AssertEx.AreEqual(x is >= 2 and <= 5 ? BColor.Red : BColor.Transparent, bitmap.GetPixel(x, 0), $"Pixel {x}, clip popped inside the layer: {popInsideLayer}.");
        }
    }

    private static void LayerIsNoLargerThanItsClip()
    {
        using var bitmap = new BBitmap(1000, 1000);
        using BCanvas canvas = bitmap.OpenCanvas();
        canvas.PushClip(new RectangleF(400, 400, 20, 20));

        long before = GC.GetAllocatedBytesForCurrentThread();
        canvas.SaveOpacityLayer(0.5f);
        canvas.FillRect(new RectangleF(0, 0, 1000, 1000), BColor.Red);
        canvas.RestoreOpacityLayer();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        AssertEx.IsTrue(allocated < 20 * 20 * 4 * 4, $"A 20×20 layer on a 1000×1000 surface allocated {allocated:N0} bytes.");
        AssertEx.AreEqual(128, (int)bitmap.GetPixel(410, 410).A);
    }

    /// <summary>
    /// A layer over the whole surface used to allocate as much as the surface. Its memory now comes with
    /// the pixels of an earlier layer in it, which must not show: not between two things that are drawn
    /// far apart, above or below them, nor under a translucent one.
    /// </summary>
    private static void LayersReuseMemory()
    {
        using var bitmap = new BBitmap(500, 500);
        using BCanvas canvas = bitmap.OpenCanvas();
        var everything = new RectangleF(0, 0, 500, 500);

        void DrawLayers()
        {
            canvas.Clear(BColor.White);
            canvas.SaveOpacityLayer(0f);
            canvas.FillRect(everything, BColor.Red);
            canvas.RestoreOpacityLayer();

            canvas.SaveOpacityLayer(1f);
            canvas.FillRect(new RectangleF(200, 300, 10, 10), BColor.Blue);
            canvas.FillRect(new RectangleF(20, 100, 10, 10), new BColor(0, 0, 255, 128));
            canvas.RestoreOpacityLayer();
        }

        DrawLayers();
        long before = GC.GetAllocatedBytesForCurrentThread();
        DrawLayers();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        AssertEx.IsTrue(allocated < 16 * 1024, $"Two layers of a megabyte allocated {allocated:N0} bytes again.");

        for (int y = 0; y < 500; y++)
        {
            for (int x = 0; x < 500; x++)
            {
                BColor expected = x is >= 200 and < 210 && y is >= 300 and < 310 ? BColor.Blue
                    : x is >= 20 and < 30 && y is >= 100 and < 110 ? new BColor(127, 127, 255)
                    : BColor.White;
                AssertEx.AreEqual(expected, bitmap.GetPixel(x, y), $"Pixel ({x},{y}).");
            }
        }
    }

    /// <summary>
    /// A window redraws the same few hundred things over and over, so what a fill allocates is
    /// allocated thousands of times a second. It used to be megabytes a frame.
    /// </summary>
    private static void RepeatedFrameAllocatesLittle()
    {
        var list = new BRenderList();
        for (int i = 0; i < 40; i++)
        {
            list.FillRect(new BRect(4, i * 12, 200, 11), BColor.FromRgba(10, 90, 200, 60));
            list.FillRoundedRect(new BRect(210, i * 12, 60, 11), BColor.Blue, 4, 4);
            list.DrawText(new BTextRun("The quick brown fox jumps over it", new BFontStyle(string.Empty, 11), BColor.Black), new BPoint(6, i * 12));
        }

        using var renderer = new BImageRenderer();
        using IBroilerSurface surface = renderer.CreateSurface(BSurfaceDescriptor.Default(new BSize(280, 480)));
        renderer.Render(surface, list, BFrameContext.Default);

        long before = GC.GetAllocatedBytesForCurrentThread();
        renderer.Render(surface, list, BFrameContext.Default);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        AssertEx.IsTrue(allocated < 64 * 1024, $"Drawing the frame again allocated {allocated:N0} bytes.");
    }
}
