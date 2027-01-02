using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebAssembly.Tests;

/// <summary>What <see cref="CanvasLiveImages"/> hands to the browser, and when.</summary>
internal static class CanvasLiveImagesTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("Live images are uploaded when a frame draws them and they have a new picture", UploadsNewPictures));
        tests.Add(("Live images are uploaded with straight alpha", UploadsStraightAlpha));
        tests.Add(("A live image without a picture is taken from the browser", ReleasesEmptyImages));
        tests.Add(("The CPU fallback draws live images, too", FallbackDraws));
    }

    private static void UploadsNewPictures()
    {
        var log = new List<string>();
        var images = new CanvasLiveImages((id, width, height, rgba) => log.Add($"{id}: {width}x{height} {string.Join(',', rgba[..4])}"), id => log.Add($"{id} gone"));
        var surface = new BBitmapSurface();
        using BBitmap picture = Plain(new BColor(1, 2, 3));
        surface.Show(picture);
        BImageHandle image = BImageHandle.FromId(7, new BSize(2, 1));
        images.Add(image, surface);

        images.Update(new BRenderList());
        AssertEx.AreEqual("", string.Join("; ", log), "A frame without the image needs nothing.");

        BRenderList list = ListOf(image, image, BImageHandle.FromId(8, new BSize(1, 1)));
        images.Update(list);
        images.Update(list);
        AssertEx.AreEqual("7: 2x1 1,2,3,255", string.Join("; ", log), "One picture is uploaded once.");

        using (surface.Edit())
            picture.Clear(new BColor(4, 5, 6));
        images.Update(list);
        AssertEx.AreEqual("7: 2x1 1,2,3,255; 7: 2x1 4,5,6,255", string.Join("; ", log));

        AssertEx.IsTrue(images.Remove(image));
        AssertEx.AreEqual("7 gone", log[^1]);
        AssertEx.IsTrue(!images.Remove(image), "It was removed.");
        images.Update(list);
        AssertEx.AreEqual(3, log.Count);

        // The browser never had this one.
        images.Add(image, surface);
        AssertEx.IsTrue(images.Remove(image));
        AssertEx.AreEqual(3, log.Count);
    }

    private static void UploadsStraightAlpha()
    {
        string seen = "";
        var images = new CanvasLiveImages((_, _, _, rgba) => seen = string.Join(',', rgba[..4]), static _ => { });
        foreach ((BSurfaceAlpha alpha, string expected) in new[]
        {
            (BSurfaceAlpha.Premultiplied, "102,203,255,128"), (BSurfaceAlpha.Straight, "51,102,200,128"), (BSurfaceAlpha.Opaque, "51,102,200,255"),
        })
        {
            var surface = new BBitmapSurface(alpha);
            surface.Show(Plain(new BColor(51, 102, 200, 128)));
            BImageHandle image = BImageHandle.FromId(1, new BSize(2, 1));
            images.Add(image, surface);
            images.Update(ListOf(image));
            AssertEx.AreEqual(expected, seen, $"{alpha}: {seen}");
            images.Remove(image);
        }
    }

    private static void ReleasesEmptyImages()
    {
        var log = new List<string>();
        var images = new CanvasLiveImages((id, _, _, _) => log.Add($"{id}"), id => log.Add($"{id} gone"));
        var surface = new BBitmapSurface();
        surface.Show(Plain(BColor.Red));
        BImageHandle image = BImageHandle.FromId(7, new BSize(2, 1));
        images.Add(image, surface);
        BRenderList list = ListOf(image);
        images.Update(list);
        surface.Show(null);
        images.Update(list);
        images.Update(list);
        surface.Show(Plain(BColor.Blue));
        images.Update(list);
        AssertEx.AreEqual("7; 7 gone; 7", string.Join("; ", log));
    }

    private static void FallbackDraws()
    {
        using var renderer = new BImageRenderer();
        using var fallback = new CanvasCpuFallback();
        var surface = new BBitmapSurface();
        using BBitmap picture = Plain(BColor.Red);
        surface.Show(picture);
        BRenderList list = ListOf(renderer.CreateImage(surface));
        foreach (BColor color in new[] { BColor.Red, BColor.Blue })
        {
            using (surface.Edit())
                picture.Clear(color);
            BBitmap frame = fallback.Render(renderer, list, 4, 2, 2, 2, 1, new BFrameContext(BColor.White));
            AssertEx.AreEqual(color, frame.GetPixel(3, 1));
        }
    }

    private static BBitmap Plain(BColor color)
    {
        var bitmap = new BBitmap(2, 1);
        bitmap.Clear(color);
        return bitmap;
    }

    private static BRenderList ListOf(params BImageHandle[] images)
    {
        var list = new BRenderList();
        foreach (BImageHandle image in images)
            list.DrawImage(image, new BRect(0, 0, 2, 1), new BRect(0, 0, 2, 1));
        return list;
    }
}
