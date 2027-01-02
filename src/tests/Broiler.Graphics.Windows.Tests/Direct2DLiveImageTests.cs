using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.Windows.Tests;

/// <summary>Direct2D draws the newest picture of a live surface, as the CPU renderer does.</summary>
internal static class Direct2DLiveImageTests
{
    private static readonly BColor Gray = new(128, 128, 128);

    public static void Register(ICollection<(string Name, Action Body)> tests)
    {
        tests.Add(("Red and blue change places for Direct2D", RedAndBlueChangePlaces));
        tests.Add(("Direct2D shows each new picture of a surface, with one handle and one list", OneHandleForAllPictures));
        tests.Add(("Direct2D knows what the alpha of a surface means", AlphaMeansWhatTheSurfaceSays));
        tests.Add(("Direct2D draws a picture once, and lets the next list have it", NextListHasThePicture));
    }

    private static void RedAndBlueChangePlaces()
    {
        byte[] pixels = [1, 2, 3, 4, 5, 6, 7, 8];
        Direct2DLiveImage.SwapRedAndBlue(pixels);
        Assert.True(pixels.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[3, 2, 1, 4, 7, 6, 5, 8]), string.Join(',', pixels));
    }

    private static void OneHandleForAllPictures()
    {
        using var renderer = new Direct2DRenderer();
        var surface = new BBitmapSurface();
        Assert.True(!renderer.CreateImage(surface).IsValid, "there is nothing to show yet");

        using BBitmap bitmap = Plain(BColor.Red);
        surface.Show(bitmap);
        BImageHandle image = renderer.CreateImage(surface);
        Assert.AreEqual(new BSize(2, 2), image.PixelSize, "size");
        BRenderList list = ListOf(image);
        AssertDraws(renderer, list, BColor.Red, "the first picture");
        using (surface.Edit())
            bitmap.Clear(BColor.Blue);
        AssertDraws(renderer, list, BColor.Blue, "a changed picture");
        AssertDraws(renderer, list, BColor.Blue, "the same again");

        surface.Show(null);
        AssertDraws(renderer, list, Gray, "nothing");
        surface.Show(Plain(BColor.Green));
        AssertDraws(renderer, list, BColor.Green, "a picture again");
    }

    private static void AlphaMeansWhatTheSurfaceSays()
    {
        foreach ((BSurfaceAlpha alpha, BColor color, BColor expected) in new[]
        {
            (BSurfaceAlpha.Opaque, new BColor(204, 102, 0, 0), new BColor(204, 102, 0)),
            (BSurfaceAlpha.Premultiplied, new BColor(51, 102, 128, 128), new BColor(115, 166, 192)),
            (BSurfaceAlpha.Premultiplied, new BColor(128, 64, 0, 0), new BColor(255, 192, 128)),
            (BSurfaceAlpha.Straight, new BColor(204, 102, 0, 128), new BColor(166, 115, 64)),
        })
        {
            using var renderer = new Direct2DRenderer();
            var surface = new BBitmapSurface(alpha);
            surface.Show(Plain(color));
            AssertDraws(renderer, ListOf(renderer.CreateImage(surface)), expected, $"{color} as {alpha}");
        }
    }

    private static void NextListHasThePicture()
    {
        using var renderer = new Direct2DRenderer();
        var surface = new BBitmapSurface();
        surface.Show(Plain(BColor.Red));
        BImageHandle first = renderer.CreateImage(surface);
        AssertDraws(renderer, ListOf(first), BColor.Red, "the first list");

        // The page has begun to draw the next picture, in another size for the moment.
        BImageHandle second = renderer.CreateImage(surface);
        surface.Show(new BBitmap(5, 5));
        renderer.ReleaseImage(first);
        AssertDraws(renderer, ListOf(second), BColor.Red, "the second list");
        Assert.Throws<ArgumentException>(() => Draw(renderer, ListOf(first)), "a released image");
        renderer.ReleaseImage(second);
    }

    private static BBitmap Plain(BColor color)
    {
        var bitmap = new BBitmap(2, 2);
        bitmap.Clear(color);
        return bitmap;
    }

    private static BRenderList ListOf(BImageHandle image)
    {
        var list = new BRenderList();
        list.DrawImage(image, new BRect(0, 0, 2, 2), new BRect(0, 0, 2, 2));
        return list;
    }

    private static BBitmap Draw(Direct2DRenderer renderer, BRenderList list) =>
        renderer.RenderToImage(list, BSurfaceDescriptor.Default(new BSize(2, 2)), new BFrameContext(Gray));

    /// <summary>A graphics card may round each step of its own accord.</summary>
    private static void AssertDraws(Direct2DRenderer renderer, BRenderList list, BColor expected, string what)
    {
        using BBitmap drawn = Draw(renderer, list);
        for (int i = 0; i < 4; i++)
        {
            BColor actual = drawn.GetPixel(i % 2, i / 2);
            bool isNear = Math.Abs(expected.R - actual.R) <= 1 && Math.Abs(expected.G - actual.G) <= 1 && Math.Abs(expected.B - actual.B) <= 1 && expected.A == actual.A;
            Assert.True(isNear, $"{what}: expected {expected}, but was {actual}");
        }
    }
}
