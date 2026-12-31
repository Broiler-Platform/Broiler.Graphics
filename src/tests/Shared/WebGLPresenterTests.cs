using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.WebGL;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Broiler.Graphics.Tests.Shared;

/// <summary>
/// WebGL and a presenter on one thread. Broiler.JS runs page script on the thread that also presents, so a
/// frame can be shown while a script is in the middle of drawing (docs/webgl/roadmap.md, M2-3).
/// </summary>
internal static class WebGLPresenterTests
{
    private const uint ColorBufferBit = 0x4000;
    private const uint Rgba = 0x1908;
    private const uint UnsignedByte = 0x1401;

    /// <param name="read">What a surface shows.</param>
    /// <param name="isGpuBacked">Whether a surface has a context of its own. Without one, there is nothing to test.</param>
    /// <param name="meanwhile">Something else that the presenter does between two calls of a script.</param>
    internal static void Register(List<(string Name, Action Body)> tests, string presenter, Func<IBroilerRenderer> createRenderer,
        Func<IBroilerSurface, BBitmap> read, Func<IBroilerSurface, bool> isGpuBacked, Action<IBroilerRenderer>? meanwhile = null)
    {
        foreach (WebGLNativeApi kind in WebGLDevices.Kinds)
            tests.Add(($"{presenter}: shares a thread with WebGL ({kind})", () => ShareAThread(kind, createRenderer, read, isGpuBacked, meanwhile)));
    }

    private static void ShareAThread(WebGLNativeApi kind, Func<IBroilerRenderer> createRenderer,
        Func<IBroilerSurface, BBitmap> read, Func<IBroilerSurface, bool> isGpuBacked, Action<IBroilerRenderer>? meanwhile)
    {
        var list = new BRenderList();
        list.FillRect(new BRect(0, 0, 2, 2), BColor.Red);
        using IBroilerRenderer renderer = createRenderer();
        using IBroilerSurface surface = renderer.CreateSurface(BSurfaceDescriptor.Default(new BSize(8, 8)));

        // A device that is gone before the presenter is. The one for Android closes EGL's display at the end.
        // Android counts who uses that, but Mesa does not.
        string diagnostic = "The presenter has no context.";
        if (!isGpuBacked(surface) || !WebGLDevice.TryCreate(WebGLDevices.Options(kind), out WebGLDevice? device, out diagnostic))
        {
            if (Environment.GetEnvironmentVariable("BROILER_REQUIRE_OPENGL") == "1")
                throw new InvalidOperationException($"BROILER_REQUIRE_OPENGL is set. {diagnostic}");
            Console.WriteLine($"     (not tested. {diagnostic})");
            return;
        }

        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using (WebGLTurn.Enter())
            {
                for (int i = 1; i <= 20; i++)
                {
                    // The script has not finished its turn when the presenter takes the thread.
                    gl.ClearColor(i / 255f, 0, 0, 1);
                    Present(i);
                    gl.Clear(ColorBufferBit);
                    if (i % 5 == 0)
                        meanwhile?.Invoke(renderer);
                    Expect(new BColor((byte)i, 0, 0, 255), Pixel(gl), $"pixel of WebGL in round {i}");
                    using BBitmap frame = read(surface);
                    Expect(new BColor(0, 0, (byte)i, 255), frame.GetPixel(5, 5), $"pixel of the presenter in round {i}");
                    Expect(BColor.Red, frame.GetPixel(1, 1), $"pixel of the presenter's rectangle in round {i}");
                }

                // The turn ends while nobody has the thread.
                Present(1);
            }

            // Neither of them has left the context on this thread.
            BColor seen = default;
            var other = new Thread(() =>
            {
                using WebGLTurn turn = WebGLTurn.Enter();
                seen = Pixel(gl);
            });
            other.Start();
            other.Join();
            Expect(new BColor(20, 0, 0, 255), seen, "pixel on another thread");
        }

        void Present(int shade) => renderer.Render(surface, list, new BFrameContext(new BColor(0, 0, (byte)shade, 255)));
    }

    private static BColor Pixel(WebGLContext gl)
    {
        var pixel = new byte[4];
        gl.ReadPixels(3, 3, 1, 1, Rgba, UnsignedByte, pixel);
        return new BColor(pixel[0], pixel[1], pixel[2], pixel[3]);
    }

    private static void Expect(BColor expected, BColor actual, string what)
    {
        if (expected != actual)
            throw new InvalidOperationException($"{what}: expected {expected}, got {actual}.");
    }
}
