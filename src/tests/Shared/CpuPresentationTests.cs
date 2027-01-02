using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.Tests.Shared;

/// <summary>Behavior contracts shared by the real CPU and CPU-presentation backends.</summary>
internal static class CpuPresentationTests
{
    /// <param name="present">Shows a caller's bitmap on a surface; none for a backend that cannot.</param>
    internal static void Register(List<(string Name, Action Body)> tests, string backend,
        Func<IBroilerRenderer> createRenderer, Func<IBroilerSurface, BBitmap> read, Action<IBroilerSurface, BBitmap>? present = null)
    {
        tests.Add(($"{backend}: repeated frames preserve snapshots and isolate surfaces", () =>
        {
            using var renderer = createRenderer();
            var descriptor = BSurfaceDescriptor.Default(new BSize(4, 4));
            using var first = renderer.CreateSurface(descriptor);
            using var second = renderer.CreateSurface(descriptor);
            var list = new BRenderList();
            list.FillRect(new BRect(0, 0, 2, 2), BColor.Red);
            renderer.Render(first, list, new BFrameContext(BColor.White));
            using var snapshot = read(first);
            renderer.Render(second, new BRenderList(), new BFrameContext(BColor.Green));
            list.Clear();
            renderer.Render(first, list, new BFrameContext(BColor.Blue));
            using var next = read(first);
            using var other = read(second);
            Equal(BColor.Red, snapshot.GetPixel(0, 0));
            Equal(BColor.White, snapshot.GetPixel(3, 3));
            Equal(BColor.Blue, next.GetPixel(0, 0));
            Equal(BColor.Blue, next.GetPixel(3, 3));
            Equal(BColor.Green, other.GetPixel(0, 0));

            first.Resize(new BSize(3, 2), 2);
            renderer.Render(first, list, new BFrameContext(BColor.Red));
            using var resized = read(first);
            Equal(6, resized.Width);
            Equal(4, resized.Height);
            Equal(BColor.Red, resized.GetPixel(5, 3));
            first.Dispose();
            Throws<ObjectDisposedException>(() => renderer.Render(first, list, BFrameContext.Default));
        }));

        tests.Add(($"{backend}: foreign image cannot draw or release local resource", () =>
        {
            using var owner = createRenderer();
            using var other = createRenderer();
            var foreign = owner.CreateImage(new BPixelBuffer(1, 1, [255, 0, 0, 255]));
            var local = other.CreateImage(new BPixelBuffer(1, 1, [0, 0, 255, 255]));
            var descriptor = BSurfaceDescriptor.Default(new BSize(1, 1));
            using var surface = other.CreateSurface(descriptor);
            var list = new BRenderList();
            list.DrawImage(foreign, new BRect(0, 0, 1, 1), new BRect(0, 0, 1, 1));
            Throws<ArgumentException>(() => other.Render(surface, list, BFrameContext.Default));
            other.ReleaseImage(foreign);
            list.Clear();
            list.DrawImage(local, new BRect(0, 0, 1, 1), new BRect(0, 0, 1, 1));
            other.Render(surface, list, BFrameContext.Default);
            using var result = read(surface);
            Equal(BColor.Blue, result.GetPixel(0, 0));
        }));

        tests.Add(($"{backend}: an image of a surface shows each new picture", () =>
        {
            using var renderer = createRenderer();
            using var surface = renderer.CreateSurface(BSurfaceDescriptor.Default(new BSize(4, 2)));
            using var picture = new BBitmap(2, 2);
            var canvas = new BBitmapSurface(BSurfaceAlpha.Premultiplied);
            canvas.Show(picture);

            // The list stays the same for all pictures.
            var list = new BRenderList();
            var image = renderer.CreateImage(canvas);
            list.DrawImage(image, new BRect(0, 0, 2, 2), new BRect(0, 0, 2, 2));
            AssertShows(new BColor(0, 0, 0, 0), BColor.Green);
            AssertShows(BColor.Red, BColor.Red);
            AssertShows(new BColor(0, 0, 255, 0), new BColor(0, BColor.Green.G, 255));
            renderer.ReleaseImage(image);
            Throws<ArgumentException>(() => renderer.Render(surface, list, new BFrameContext(BColor.Green)));

            void AssertShows(BColor color, BColor expected)
            {
                using (canvas.Edit())
                    picture.Clear(color);
                renderer.Render(surface, list, new BFrameContext(BColor.Green));
                using var result = read(surface);
                Equal(expected, result.GetPixel(1, 1));
                Equal(BColor.Green, result.GetPixel(3, 1));
            }
        }));

        tests.Add(($"{backend}: an image is the picture the CPU renderer draws", () =>
        {
            using var renderer = createRenderer();
            using var cpu = new BImageRenderer();
            var descriptor = new BSurfaceDescriptor(new BSize(20, 14), 1.5);
            var frame = new BFrameContext(new BColor(250, 240, 230, 100));

            // Once of what a GPU may draw itself, and once with something that it leaves to the CPU.
            var list = new BRenderList();
            list.FillRect(new BRect(1.2, 0.4, 9.7, 5.1), BColor.Red);
            AssertSamePicture();
            list.FillRoundedRect(new BRect(3, 2, 12, 9), new BColor(0, 0, 255, 128), 3, 3);
            AssertSamePicture();

            void AssertSamePicture()
            {
                using var expected = cpu.RenderToImage(list, descriptor, frame);
                using var actual = renderer.RenderToImage(list, descriptor, frame);
                Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
                for (int y = 0; y < expected.Height; y++)
                {
                    for (int x = 0; x < expected.Width; x++)
                        Equal(expected.GetPixel(x, y), actual.GetPixel(x, y));
                }
            }
        }));

        if (present is null)
            return;

        tests.Add(($"{backend}: what is read back is what was shown last", () =>
        {
            using var renderer = createRenderer();
            using var surface = renderer.CreateSurface(BSurfaceDescriptor.Default(new BSize(4, 3)));
            var nothing = new BColor(0, 0, 0, 0);
            AssertReads(4, 3, nothing);

            // Drawn by the backend itself if it can, then by the CPU.
            Draw(BColor.Red);
            AssertReads(4, 3, BColor.Red);
            Draw(new BColor(0, 0, 255, 128));
            AssertReads(4, 3, new BColor(127, 127, 255));

            // A bitmap that was presented stays the caller's, who may draw on it and dispose it.
            var bitmap = new BBitmap(4, 3);
            Fill(BColor.Green);
            present(surface, bitmap);
            AssertReads(4, 3, BColor.Green);
            Fill(BColor.Black);
            AssertReads(4, 3, BColor.Green);
            bitmap.Dispose();
            AssertReads(4, 3, BColor.Green);

            Draw(new BColor(255, 0, 0, 128));
            AssertReads(4, 3, new BColor(255, 127, 127));
            Draw(BColor.Blue);
            AssertReads(4, 3, BColor.Blue);

            surface.Resize(new BSize(2, 5), 2);
            AssertReads(4, 10, nothing);
            Draw(new BColor(0, 0, 255, 128));
            AssertReads(4, 10, new BColor(127, 127, 255));

            void Draw(BColor color)
            {
                var list = new BRenderList();
                list.FillRect(new BRect(0, 0, 9, 9), color);
                renderer.Render(surface, list, new BFrameContext(BColor.White));
            }

            void Fill(BColor color)
            {
                for (int y = 0; y < bitmap.Height; y++)
                {
                    for (int x = 0; x < bitmap.Width; x++)
                        bitmap.SetPixel(x, y, color);
                }
            }

            void AssertReads(int width, int height, BColor color)
            {
                using BBitmap pixels = read(surface);
                Equal((width, height), (pixels.Width, pixels.Height));
                Equal(color, pixels.GetPixel(0, 0));
                Equal(color, pixels.GetPixel(width - 1, height - 1));
            }
        }));
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
