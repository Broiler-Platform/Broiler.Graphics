using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.Tests;

/// <summary>
/// Which frame a presentation surface can read back, and that keeping it costs nothing. What the
/// surfaces make of it is in the contract that the backends share.
/// </summary>
internal static class CpuFrameBufferTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("CPU frame: one drawn here is kept without a copy", OwnFrameIsNotCopied));
        tests.Add(("CPU frame: a caller's bitmap is copied", ForeignFrameIsCopied));
        tests.Add(("CPU frame: a frame that fails is not mistaken for the last one", FailedFrameIsNotKept));
    }

    private static void OwnFrameIsNotCopied()
    {
        using var renderer = new BImageRenderer();
        using var frames = new BCpuFrameBuffer();
        BBitmap drawn = Draw(frames, renderer, 1000, BColor.Red);
        AssertEx.IsFalse(frames.HasFrame, "Nothing has been presented.");

        long before = GC.GetAllocatedBytesForCurrentThread();
        frames.Keep(drawn);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        AssertEx.IsTrue(allocated < 1000, $"Keeping a frame of 4 MB took {allocated} bytes.");
        AssertHolds(frames, BColor.Red);

        frames.Keep(Draw(frames, renderer, 500, BColor.Blue));
        AssertHolds(frames, BColor.Blue);
        frames.Forget();
        AssertEx.IsFalse(frames.HasFrame);
        AssertEx.IsTrue(frames.CopyFrame() is null);
    }

    private static void ForeignFrameIsCopied()
    {
        using var renderer = new BImageRenderer();
        using var frames = new BCpuFrameBuffer();
        using (var bitmap = new BBitmap(1, 1))
        {
            bitmap.SetPixel(0, 0, BColor.Green);
            frames.Keep(bitmap);
            bitmap.SetPixel(0, 0, BColor.Black);
        }

        AssertHolds(frames, BColor.Green);

        // Drawing the next frame leaves it alone until that one is presented.
        BBitmap drawn = Draw(frames, renderer, 1, BColor.Red);
        AssertHolds(frames, BColor.Green);
        frames.Keep(drawn);
        AssertHolds(frames, BColor.Red);
    }

    private static void FailedFrameIsNotKept()
    {
        using var renderer = new BImageRenderer();
        using var frames = new BCpuFrameBuffer();
        frames.Keep(Draw(frames, renderer, 1, BColor.Red));

        var list = new BRenderList();
        list.FillRect(new BRect(0, 0, 1, 1), BColor.Blue);
        list.DrawImage(default, new BRect(0, 0, 1, 1), new BRect(0, 0, 1, 1));
        AssertEx.Throws<ArgumentException>(() =>
            frames.Render(renderer, BSurfaceDescriptor.Default(new BSize(1, 1)), list, BFrameContext.Default));
        AssertEx.IsFalse(frames.HasFrame, "Half a frame is not the last one that was shown.");
    }

    private static BBitmap Draw(BCpuFrameBuffer frames, BImageRenderer renderer, int size, BColor color)
    {
        var list = new BRenderList();
        list.FillRect(new BRect(0, 0, size, size), color);
        return frames.Render(renderer, BSurfaceDescriptor.Default(new BSize(size, size)), list, BFrameContext.Default);
    }

    private static void AssertHolds(BCpuFrameBuffer frames, BColor color)
    {
        AssertEx.IsTrue(frames.HasFrame);
        using BBitmap copy = frames.CopyFrame()!;
        AssertEx.AreEqual(color, copy.GetPixel(copy.Width - 1, copy.Height - 1));
    }
}
