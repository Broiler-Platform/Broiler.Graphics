using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Broiler.Graphics.Tests;

/// <summary>
/// Images that follow a live surface, and the surface over a bitmap. What a picture looks like when it is scaled or
/// translucent is in <see cref="RasterReferenceTests"/>.
/// </summary>
internal static class LiveImageTests
{
    private static readonly BColor Gray = new(128, 128, 128);

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("A live image shows each new picture, with one handle and one list", OneHandleForAllPictures));
        tests.Add(("The image of the next list has the last picture", NextListHasThePicture));
        tests.Add(("A live image copies a picture once, and nothing as long as there is no other", CopiesOnlyNewPictures));
        tests.Add(("A picture that nobody can have for a moment is fetched later", AsksAgain));
        tests.Add(("A live image knows what alpha means", AlphaMeansWhatTheSurfaceSays));
        tests.Add(("A live image keeps its picture while the surface has another size", KeepsItsSize));
        tests.Add(("A live image shows nothing when there is nothing", ShowsNothing));
        tests.Add(("All that one replay draws of a surface is the same picture", OnePicturePerReplay));
        tests.Add(("A released live image cannot be drawn, and lets go of its surface", ReleasedImageIsGone));
        tests.Add(("Threads that draw a live image never see half a picture", PicturesAreWhole));
        tests.Add(("A renderer that knows no live images shows the picture of now", OtherRenderersTakeAPicture));
        tests.Add(("A picture can be taken of a surface", TakesPictures));
        tests.Add(("A bitmap surface says when it has a new picture", BitmapSurfaceCountsPictures));
        tests.Add(("A bitmap surface copies with gaps between the rows, and refuses what does not fit", BitmapSurfaceCopies));
        tests.Add(("Nobody sees half of a picture of a bitmap surface, and nobody waits for the rest", NobodySeesHalfOfAPicture));
        tests.Add(("Who comes in the middle of a change gets the picture before, once somebody has got none", WhoComesInTheMiddleGetsThePictureBefore));
    }

    private static void OneHandleForAllPictures()
    {
        using var renderer = new BImageRenderer();
        var surface = new BBitmapSurface();
        using BBitmap bitmap = Plain(2, 2, BColor.Red);
        surface.Show(bitmap);
        BImageHandle image = renderer.CreateImage(surface);
        AssertEx.AreEqual(new BSize(2, 2), image.PixelSize);

        BRenderList list = ListOf(image);
        AssertDraws(renderer, list, BColor.Red, "the first picture");

        using (surface.Edit())
            bitmap.Clear(BColor.Blue);
        AssertDraws(renderer, list, BColor.Blue, "a changed picture");

        using BBitmap other = Plain(2, 2, BColor.Green);
        surface.Show(other);
        AssertDraws(renderer, list, BColor.Green, "another bitmap");

        // Two images of one surface come and go as they like.
        BImageHandle second = renderer.CreateImage(surface);
        AssertEx.AreNotEqual(image, second);
        AssertDraws(renderer, ListOf(second), BColor.Green, "the second image");
        renderer.ReleaseImage(image);
        AssertDraws(renderer, ListOf(second), BColor.Green, "the second image after the first one has gone");
        AssertEx.Throws<ArgumentException>(() => Draw(renderer, list), "The first image was released.");
    }

    /// <summary>
    /// A page is scrolled, so its list is made anew. The page has begun to draw its next picture already, and only the renderer still
    /// has the last one.
    /// </summary>
    private static void NextListHasThePicture()
    {
        using var renderer = new BImageRenderer();
        var surface = new ScriptedSurface();
        BImageHandle first = renderer.CreateImage(surface);
        AssertDraws(renderer, ListOf(first), BColor.Red, "the first list");

        surface.IsBusy = true;
        BImageHandle second = renderer.CreateImage(surface);
        renderer.ReleaseImage(first);
        AssertDraws(renderer, ListOf(second), BColor.Red, "the second list");
        AssertEx.AreEqual(1, surface.Copies);

        // With nobody to hand it on, it is gone.
        renderer.ReleaseImage(second);
        AssertDraws(renderer, ListOf(renderer.CreateImage(surface)), Gray, "a list without a predecessor");
    }

    private static void CopiesOnlyNewPictures()
    {
        using var renderer = new BImageRenderer();
        var surface = new ScriptedSurface();
        BRenderList list = ListOf(renderer.CreateImage(surface));
        AssertEx.AreEqual(0, surface.Copies, "Nothing is copied before somebody draws.");

        for (int i = 0; i < 3; i++)
            AssertDraws(renderer, list, BColor.Red, "the picture");
        AssertEx.AreEqual(1, surface.Copies);

        surface.Change(BColor.Blue);
        for (int i = 0; i < 3; i++)
            AssertDraws(renderer, list, BColor.Blue, "the next picture");
        AssertEx.AreEqual(2, surface.Copies);

        // What is not drawn is not copied either.
        surface.Change(BColor.Green);
        Draw(renderer, new BRenderList()).Dispose();
        AssertEx.AreEqual(2, surface.Copies);
        AssertDraws(renderer, list, BColor.Green, "the third picture");

        // One bitmap does for all pictures.
        long before = GC.GetAllocatedBytesForCurrentThread();
        var large = new ScriptedSurface(300, 200);
        list = ListOf(renderer.CreateImage(large));
        for (int i = 0; i < 20; i++)
        {
            large.Change(i % 2 == 0 ? BColor.Red : BColor.Blue);
            Draw(renderer, list).Dispose();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        AssertEx.IsTrue(allocated < 2 * 300 * 200 * 4, $"20 pictures took {allocated} bytes.");
    }

    private static void AsksAgain()
    {
        using var renderer = new BImageRenderer();
        var surface = new ScriptedSurface { IsBusy = true };
        BRenderList list = ListOf(renderer.CreateImage(surface));
        AssertDraws(renderer, list, Gray, "nothing, because there has never been a picture");

        surface.IsBusy = false;
        AssertDraws(renderer, list, BColor.Red, "the first picture");

        surface.Change(BColor.Blue);
        surface.IsBusy = true;
        AssertDraws(renderer, list, BColor.Red, "the last picture");
        surface.IsBusy = false;
        AssertDraws(renderer, list, BColor.Blue, "the new picture, at last");
    }

    private static void AlphaMeansWhatTheSurfaceSays()
    {
        // Chromium shows the same on the same grey, for a canvas with a context of WebGL.
        AssertShown(BSurfaceAlpha.Opaque, new BColor(204, 102, 0, 0), new BColor(204, 102, 0));
        AssertShown(BSurfaceAlpha.Premultiplied, new BColor(51, 102, 128, 128), new BColor(115, 166, 192));
        AssertShown(BSurfaceAlpha.Premultiplied, new BColor(204, 204, 204, 128), BColor.White);
        AssertShown(BSurfaceAlpha.Premultiplied, new BColor(128, 64, 0, 0), new BColor(255, 192, 128));
        AssertShown(BSurfaceAlpha.Premultiplied, new BColor(128, 64, 0, 0), new BColor(192, 160, 128), opacity: 0.5);
        AssertShown(BSurfaceAlpha.Premultiplied, new BColor(204, 204, 204, 128), new BColor(198, 198, 198), opacity: 0.5);
        AssertShown(BSurfaceAlpha.Straight, new BColor(204, 102, 0, 0), Gray);
        AssertShown(BSurfaceAlpha.Straight, new BColor(204, 102, 0, 128), new BColor(166, 115, 64));

        static void AssertShown(BSurfaceAlpha alpha, BColor color, BColor expected, double opacity = 1)
        {
            using var renderer = new BImageRenderer();
            var surface = new BBitmapSurface(alpha);
            surface.Show(Plain(2, 2, color));
            AssertEx.AreEqual(alpha, surface.Alpha);
            AssertDraws(renderer, ListOf(renderer.CreateImage(surface), opacity), expected, $"{color} as {alpha}, opacity {opacity}");
        }
    }

    private static void KeepsItsSize()
    {
        using var renderer = new BImageRenderer();
        var surface = new BBitmapSurface();
        surface.Show(Plain(2, 2, BColor.Red));
        BRenderList list = ListOf(renderer.CreateImage(surface));
        AssertDraws(renderer, list, BColor.Red, "the first picture");

        surface.Show(Plain(4, 4, BColor.Blue));
        AssertDraws(renderer, list, BColor.Red, "the last picture of the right size");
        BImageHandle next = renderer.CreateImage(surface);
        AssertEx.AreEqual(new BSize(4, 4), next.PixelSize);
        AssertDraws(renderer, ListOf(next), BColor.Blue, "an image of the new size");

        surface.Show(Plain(2, 2, BColor.Green));
        AssertDraws(renderer, list, BColor.Green, "the old size again");
    }

    private static void ShowsNothing()
    {
        using var renderer = new BImageRenderer();
        var surface = new BBitmapSurface();
        AssertEx.IsFalse(renderer.CreateImage(surface).IsValid, "There is nothing to show yet.");

        surface.Show(Plain(2, 2, BColor.Red));
        BRenderList list = ListOf(renderer.CreateImage(surface));
        AssertDraws(renderer, list, BColor.Red, "a picture");
        surface.Show(null);
        AssertDraws(renderer, list, Gray, "nothing");
        surface.Show(Plain(2, 2, BColor.Blue));
        AssertDraws(renderer, list, BColor.Blue, "a picture again");
    }

    private static void OnePicturePerReplay()
    {
        using var renderer = new BImageRenderer();
        var surface = new ScriptedSurface { ChangesAfterEachCopy = true };
        BImageHandle image = renderer.CreateImage(surface);
        var list = new BRenderList();
        for (int x = 0; x < 4; x += 2)
            list.DrawImage(image, new BRect(0, 0, 2, 2), new BRect(x, 0, 2, 2));

        for (int i = 0; i < 4; i++)
        {
            using BBitmap drawn = Draw(renderer, list);
            AssertEx.AreEqual(drawn.GetPixel(0, 0), drawn.GetPixel(2, 0));
            AssertEx.AreEqual(i + 1, surface.Copies);
        }
    }

    private static void ReleasedImageIsGone()
    {
        using var renderer = new BImageRenderer();
        WeakReference surface = CreateAndRelease(renderer);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        AssertEx.IsFalse(surface.IsAlive, "The renderer still has the surface.");

        static WeakReference CreateAndRelease(BImageRenderer renderer)
        {
            var surface = new ScriptedSurface();
            BImageHandle image = renderer.CreateImage(surface);
            BRenderList list = ListOf(image);
            AssertDraws(renderer, list, BColor.Red, "the picture");
            renderer.ReleaseImage(image);
            AssertEx.Throws<ArgumentException>(() => Draw(renderer, list), "The image was released.");
            renderer.ReleaseImage(image);
            return new WeakReference(surface);
        }
    }

    private static void PicturesAreWhole()
    {
        using var renderer = new BImageRenderer();
        var surface = new BBitmapSurface();
        using BBitmap bitmap = Plain(64, 64, BColor.Red);
        surface.Show(bitmap);
        var list = new BRenderList();
        list.DrawImage(renderer.CreateImage(surface), new BRect(0, 0, 64, 64), new BRect(0, 0, 64, 64));
        var descriptor = BSurfaceDescriptor.Default(new BSize(64, 64));

        bool isDone = false;
        var artist = new Thread(() =>
        {
            for (int i = 0; !Volatile.Read(ref isDone); i++)
            {
                using (surface.Edit())
                    bitmap.Clear(new BColor((byte)i, (byte)(i >> 2), (byte)(255 - i)));
            }
        });
        artist.Start();

        int mixed = 0;
        var seen = new HashSet<BColor>();
        try
        {
            Parallel.For(0, 8, _ =>
            {
                for (int i = 0; i < 100; i++)
                {
                    using BBitmap drawn = renderer.RenderToImage(list, descriptor, new BFrameContext(Gray));
                    BColor first = drawn.GetPixel(0, 0);
                    lock (seen)
                        seen.Add(first);
                    for (int pixel = 0; pixel < 64 * 64; pixel++)
                    {
                        if (drawn.GetPixel(pixel % 64, pixel / 64) != first)
                        {
                            Interlocked.Increment(ref mixed);
                            break;
                        }
                    }
                }
            });
        }
        finally
        {
            Volatile.Write(ref isDone, true);
            artist.Join();
        }

        AssertEx.AreEqual(0, mixed, $"{mixed} of 800 pictures had more than one colour.");
        AssertEx.IsTrue(seen.Count > 10, $"Only {seen.Count} different pictures were drawn, so this proves nothing.");
    }

    private static void OtherRenderersTakeAPicture()
    {
        using var inner = new BImageRenderer();
        IBroilerRenderer renderer = new OldRenderer(inner);
        var surface = new BBitmapSurface(BSurfaceAlpha.Premultiplied);
        AssertEx.IsFalse(renderer.CreateImage(surface).IsValid, "There is nothing to show yet.");

        surface.Show(Plain(2, 2, new BColor(51, 102, 128, 128)));
        BRenderList list = ListOf(renderer.CreateImage(surface));
        surface.Show(Plain(2, 2, BColor.Red));
        AssertDraws(renderer, list, new BColor(115, 166, 192), "the picture of then");
    }

    private static void TakesPictures()
    {
        ILiveSurface surface = new BBitmapSurface(BSurfaceAlpha.Premultiplied);
        AssertEx.IsTrue(surface.TakePicture() is null, "There is none.");

        using BBitmap bitmap = Plain(3, 2, new BColor(51, 102, 200, 128));
        ((BBitmapSurface)surface).Show(bitmap);
        using BBitmap picture = surface.TakePicture()!;
        AssertEx.AreEqual((3, 2), (picture.Width, picture.Height));
        AssertEx.AreEqual(new BColor(102, 203, 255, 128), picture.GetPixel(2, 1), "Its alpha is straight, and the last channel was brighter than that can be.");
        bitmap.Clear(BColor.Red);
        AssertEx.AreEqual(new BColor(102, 203, 255, 128), picture.GetPixel(2, 1), "It no longer changes.");

        surface = new ScriptedSurface { IsBusy = true };
        AssertEx.IsTrue(surface.TakePicture() is null, "Nobody can have it now.");
    }

    private static void BitmapSurfaceCountsPictures()
    {
        var surface = new BBitmapSurface();
        AssertEx.AreNotEqual(new BBitmapSurface().Id, surface.Id);
        AssertEx.AreEqual((0, 0), (surface.PixelWidth, surface.PixelHeight));

        long version = surface.ContentVersion;
        using BBitmap bitmap = Plain(3, 2, BColor.Red);
        surface.Show(bitmap);
        AssertEx.AreEqual((3, 2), (surface.PixelWidth, surface.PixelHeight));
        AssertEx.AreNotEqual(version, surface.ContentVersion);

        version = surface.ContentVersion;
        surface.TryCopyFrame(3, 2, new byte[24], 12);
        AssertEx.AreEqual(version, surface.ContentVersion, "To look at it changes nothing.");
        using (surface.Edit())
            bitmap.Clear(BColor.Blue);
        AssertEx.AreNotEqual(version, surface.ContentVersion);

        // One change can lie in another.
        version = surface.ContentVersion;
        using (surface.Edit())
        {
            using (surface.Edit())
                bitmap.Clear(BColor.Green);
        }

        AssertEx.AreNotEqual(version, surface.ContentVersion);
        AssertEx.IsTrue(surface.TryCopyFrame(3, 2, new byte[24], 12));
        default(BBitmapSurface.Editing).Dispose();
    }

    private static void BitmapSurfaceCopies()
    {
        var surface = new BBitmapSurface();
        AssertEx.IsFalse(surface.TryCopyFrame(0, 0, [], 0), "no picture");

        using var bitmap = new BBitmap(3, 2);
        for (int i = 0; i < 6; i++)
            bitmap.SetPixel(i % 3, i / 3, new BColor((byte)i, 1, 2, 3));
        surface.Show(bitmap);

        byte[] pixels = Enumerable.Repeat((byte)9, 28).ToArray();
        AssertEx.IsTrue(surface.TryCopyFrame(3, 2, pixels, 16));
        AssertEx.IsTrue(pixels.AsSpan().SequenceEqual((ReadOnlySpan<byte>)[0, 1, 2, 3, 1, 1, 2, 3, 2, 1, 2, 3, 9, 9, 9, 9, 3, 1, 2, 3, 4, 1, 2, 3, 5, 1, 2, 3]));

        pixels.AsSpan().Fill(9);
        AssertEx.IsFalse(surface.TryCopyFrame(2, 3, pixels, 8), "a picture of another size");
        AssertEx.IsTrue(!pixels.AsSpan().ContainsAnyExcept((byte)9), "Then nothing is written.");

        // A copy stays as it is, whatever becomes of the other one. Colours may be brighter than their alpha in it.
        var light = new BBitmapSurface(BSurfaceAlpha.Premultiplied);
        AssertEx.AreEqual((0, 0), (BBitmapSurface.CopyOf(light).PixelWidth, BBitmapSurface.CopyOf(light).PixelHeight));
        using BBitmap glow = Plain(3, 2, new BColor(200, 100, 0, 0));
        light.Show(glow);
        BBitmapSurface copy = BBitmapSurface.CopyOf(light);
        glow.Clear(BColor.Black);
        light.Show(null);
        AssertEx.AreEqual((BSurfaceAlpha.Premultiplied, 3, 2), (copy.Alpha, copy.PixelWidth, copy.PixelHeight));
        AssertEx.IsTrue(copy.TryCopyFrame(3, 2, pixels, 12) && pixels is [200, 100, 0, 0, 200, ..]);
        light.Show(glow);
        light.BeginEdit();
        AssertEx.AreEqual(0, BBitmapSurface.CopyOf(light).PixelWidth, "Nobody can have it now.");

        foreach ((int length, int stride) in new[] { (23, 12), (27, 16), (24, 8), (28, 13) })
            AssertEx.Throws<ArgumentException>(() => surface.TryCopyFrame(3, 2, new byte[length], stride), $"{length} bytes with a stride of {stride}");
        AssertEx.Throws<ArgumentOutOfRangeException>(() => surface.TryCopyFrame(-1, 2, new byte[24], 12));
        AssertEx.Throws<ArgumentOutOfRangeException>(() => surface.TryCopyFrame(3, -1, new byte[24], 12));
    }

    private static void NobodySeesHalfOfAPicture()
    {
        var surface = new BBitmapSurface();
        using BBitmap bitmap = Plain(4, 4, BColor.Red);
        surface.Show(bitmap);
        using var renderer = new BImageRenderer();
        BRenderList list = ListOf(renderer.CreateImage(surface));
        AssertDraws(renderer, list, BColor.Red, "the first picture");

        // A script begins to draw. Painters go on with what they have, and do not wait for it.
        long version = surface.ContentVersion;
        surface.BeginEdit();
        bitmap.Clear(BColor.Black);
        var pixels = new byte[64];
        AssertEx.IsFalse(surface.TryCopyFrame(4, 4, pixels, 16));
        AssertEx.IsTrue(!pixels.AsSpan().ContainsAnyExcept((byte)0), "Then nothing is written.");
        AssertEx.IsTrue(((ILiveSurface)surface).TakePicture() is null, "There is none to take.");
        AssertDraws(renderer, list, BColor.Red, "the picture before");
        surface.Show(bitmap);
        AssertEx.AreEqual(version, surface.ContentVersion, "There is no new picture yet.");

        // The end can come from another thread, and the last one counts.
        surface.BeginEdit();
        bitmap.Clear(BColor.Blue);
        surface.EndEdit();
        AssertDraws(renderer, list, BColor.Red, "still the picture before");
        var other = new Thread(surface.EndEdit);
        other.Start();
        other.Join();
        AssertEx.AreNotEqual(version, surface.ContentVersion);
        AssertDraws(renderer, list, BColor.Blue, "the next picture");

        version = surface.ContentVersion;
        AssertEx.Throws<InvalidOperationException>(surface.EndEdit);
        AssertEx.AreEqual(version, surface.ContentVersion);
        AssertEx.IsTrue(surface.TryCopyFrame(4, 4, pixels, 16));
    }

    /// <summary>
    /// A page is loading. Its scripts draw on a thread of their own, and each of them goes on to work for a while: whenever the window
    /// paints, the canvas is changing.
    /// </summary>
    private static void WhoComesInTheMiddleGetsThePictureBefore()
    {
        var surface = new BBitmapSurface();
        using BBitmap bitmap = Plain(4, 4, BColor.Red);
        surface.Show(bitmap);

        surface.BeginEdit();
        AssertEx.IsTrue(Seen(surface) is null, "The first who comes gets nothing.");
        AssertEx.AreEqual((4, 4), (surface.PixelWidth, surface.PixelHeight), "But the size is known.");
        bitmap.Clear(BColor.Green);
        surface.EndEdit();

        // From now on, the surface is prepared. The next picture can have another size, and until it is ready there is the one before.
        using BBitmap same = Plain(4, 4, new BColor(0, 60, 0)), flat = Plain(4, 2, new BColor(0, 90, 0)), large = Plain(8, 2, BColor.Blue);
        (BBitmap now, BColor color) = (bitmap, BColor.Green);
        foreach (BBitmap next in new[] { same, flat, large })
        {
            long version = surface.ContentVersion;
            surface.BeginEdit();
            now.Clear(BColor.Black);
            surface.Show(next);

            // One change can lie in another. What is there then is half a picture, and nobody gets to see that.
            surface.BeginEdit();
            AssertEx.AreEqual((now.Width, now.Height), (surface.PixelWidth, surface.PixelHeight));
            AssertEx.AreEqual(color, Seen(surface), "the picture before");
            surface.EndEdit();
            AssertEx.AreEqual(version, surface.ContentVersion, "It is not ready yet.");
            using var renderer = new BImageRenderer();
            AssertDraws(renderer, ListOf(renderer.CreateImage(surface)), color, "for a new painter");
            surface.EndEdit();
            AssertEx.AreNotEqual(version, surface.ContentVersion);
            (now, color) = (next, next.GetPixel(0, 0));
        }

        AssertEx.AreEqual((8, 2), (surface.PixelWidth, surface.PixelHeight));
        AssertEx.AreEqual(BColor.Blue, Seen(surface), "the picture after that");

        // The last painter came between two changes. So the next change does not prepare for anybody.
        surface.BeginEdit();
        AssertEx.IsTrue(Seen(surface) is null, "It is as in the beginning.");
        surface.EndEdit();

        // Without a picture there is nothing to prepare either.
        var empty = new BBitmapSurface();
        for (int i = 0; i < 2; i++)
        {
            empty.BeginEdit();
            AssertEx.IsTrue(Seen(empty) is null, "There is none.");
            AssertEx.AreEqual(0, empty.PixelWidth);
            empty.EndEdit();
        }
    }

    /// <summary>The colour that the surface shows, or null if there is no picture to have.</summary>
    private static BColor? Seen(ILiveSurface surface) => surface.TakePicture() is { } picture ? picture.GetPixel(picture.Width - 1, picture.Height - 1) : null;

    // ---- helpers -----------------------------------------------------------------------------------

    private static BBitmap Plain(int width, int height, BColor color)
    {
        var bitmap = new BBitmap(width, height);
        bitmap.Clear(color);
        return bitmap;
    }

    private static BRenderList ListOf(BImageHandle image, double opacity = 1)
    {
        var list = new BRenderList();
        list.DrawImage(image, new BRect(0, 0, image.PixelSize.Width, image.PixelSize.Height), new BRect(0, 0, 4, 4), opacity);
        return list;
    }

    private static BBitmap Draw(IBroilerRenderer renderer, BRenderList list) =>
        renderer.RenderToImage(list, BSurfaceDescriptor.Default(new BSize(4, 4)), new BFrameContext(Gray));

    private static void AssertDraws(IBroilerRenderer renderer, BRenderList list, BColor expected, string what)
    {
        using BBitmap drawn = Draw(renderer, list);
        for (int i = 0; i < 16; i++)
            AssertEx.AreEqual(expected, drawn.GetPixel(i % 4, i / 4), $"{what}: expected {expected}, but was {drawn.GetPixel(i % 4, i / 4)}.");
    }

    /// <summary>A surface that does what a test tells it to, and counts who asks.</summary>
    private sealed class ScriptedSurface(int width = 2, int height = 2) : ILiveSurface
    {
        private BColor _color = BColor.Red;

        public ulong Id { get; } = ILiveSurface.NewId();

        public int PixelWidth => width;

        public int PixelHeight => height;

        public long ContentVersion { get; private set; } = -5;

        public BSurfaceAlpha Alpha => BSurfaceAlpha.Opaque;

        public int Copies { get; private set; }

        public bool IsBusy { get; set; }

        public bool ChangesAfterEachCopy { get; init; }

        public void Change(BColor color) => (_color, ContentVersion) = (color, ContentVersion + 1);

        public bool TryCopyFrame(int width, int height, Span<byte> rgba, int stride)
        {
            if (IsBusy)
                return false;

            Copies++;
            for (int i = 0; i < rgba.Length; i += 4)
                (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (_color.R, _color.G, _color.B, 0);
            if (ChangesAfterEachCopy)
                Change(Copies % 2 == 0 ? BColor.Red : BColor.Blue);
            return true;
        }
    }

    /// <summary>A renderer that was written before there were live surfaces.</summary>
    private sealed class OldRenderer(BImageRenderer inner) : IBroilerRenderer
    {
        public IBroilerSurface CreateSurface(BSurfaceDescriptor descriptor) => inner.CreateSurface(descriptor);

        public BImageHandle CreateImage(ReadOnlySpan<byte> encodedImage) => inner.CreateImage(encodedImage);

        public BImageHandle CreateImage(BPixelBuffer pixels) => inner.CreateImage(pixels);

        public void ReleaseImage(BImageHandle image) => inner.ReleaseImage(image);

        public void Render(IBroilerSurface surface, BRenderList renderList, BFrameContext frameContext) => inner.Render(surface, renderList, frameContext);

        public BBitmap RenderToImage(BRenderList renderList, BSurfaceDescriptor descriptor, BFrameContext frameContext) => inner.RenderToImage(renderList, descriptor, frameContext);

        public void Dispose() => inner.Dispose();
    }
}
