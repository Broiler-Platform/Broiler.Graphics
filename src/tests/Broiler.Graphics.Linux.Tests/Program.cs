using Broiler.Native.Linux.Vulkan;
using Broiler.Native.Linux.OpenGL;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Linux.OpenGL;
using Broiler.Graphics.Linux.Vulkan;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using Broiler.Media;
using Broiler.Media.Image.Managed;

namespace Broiler.Graphics.Linux.Tests;

internal static class Program
{
    private static int Main()
    {
        // Composition root: register the concrete image codecs Broiler.Graphics decodes/encodes with.
        BImageCodecs.Use(new MediaCodecCatalog(ManagedImageCodecs.CreateCodecs()));

        var tests = new List<(string Name, Action Body)>
        {
            ("linux graphics baseline dependency probe is stable", BaselineDependencyProbeIsStable),
            ("linux graphics runtime diagnostics are stable", RuntimeDiagnosticsAreStable),
            ("opengl dependency probe is scoped", OpenGlDependencyProbeIsScoped),
            ("opengl driver info formats diagnostics", OpenGlDriverInfoFormatsDiagnostics),
            ("vulkan dependency probe is scoped", VulkanDependencyProbeIsScoped),
            ("vulkan device info formats diagnostics", VulkanDeviceInfoFormatsDiagnostics),
            ("linux graphics assemblies avoid windows references", LinuxAssembliesAvoidWindowsReferences),
            ("opengl render-to-image matches managed baseline", OpenGlRenderToImageMatchesManagedBaseline),
            ("opengl render-to-image needs opengl only when asked to use it", OpenGlRenderToImageNeedsOpenGlOnlyWhenAsked),
            ("opengl surface stores cpu-present frame", OpenGlSurfaceStoresCpuPresentFrame),
            ("opengl pixel conversion preserves top-down order", OpenGlPixelConversionPreservesTopDownOrder),
            ("opengl native replay accepts solid rect subset", OpenGlNativeReplayAcceptsSolidRectSubset),
            ("opengl native replay rejects unsupported commands", OpenGlNativeReplayRejectsUnsupportedCommands),
            ("opengl native replay draws the pixels the cpu renderer draws", OpenGlNativeReplayMatchesCpuRenderer),
            ("opengl x11 window surface is linux-only", OpenGlX11WindowSurfaceIsLinuxOnly),
            ("opengl surface stays on the gpu when another is disposed", OpenGlSurfaceOutlivesAnother),
            ("opengl frame replayed on the gpu is not blank without readback", OpenGlReplayedFrameIsNotBlankWithoutReadback),
            ("opengl frame read back is the last one", OpenGlReadsBackTheLastFrame),
            ("opengl window shows the frame the right way up", OpenGlWindowShowsTheFrame),
            ("opengl window shows frames again after one fails", OpenGlWindowRecoversFromFailedFrame),
            ("opengl window that cannot start leaves nothing behind", OpenGlWindowThatCannotStartLeavesNothing),
            ("vulkan render-to-image matches managed baseline", VulkanRenderToImageMatchesManagedBaseline),
            ("vulkan surface stores cpu-present frame", VulkanSurfaceStoresCpuPresentFrame),
            ("vulkan strict device creation is linux-only", VulkanStrictDeviceCreationIsLinuxOnly),
            ("vulkan strict render-to-image needs a device", VulkanStrictRenderToImageNeedsDevice),
        };

        // Without a driver these all take the CPU fallback.
        foreach ((string name, LinuxOpenGlRendererOptions options) in new (string, LinuxOpenGlRendererOptions)[]
        {
            ("OpenGL CPU fallback", new(TryCreateEglContext: false)),
            ("OpenGL read from the GPU", new(EnableGpuReadbackForRenderToImage: true)),
            ("OpenGL read from the CPU", new(EnableGpuReadbackForRenderToImage: false)),
        })
        {
            Broiler.Graphics.Tests.Shared.CpuPresentationTests.Register(tests, name,
                () => new LinuxOpenGlRenderer(options),
                surface => ((LinuxOpenGlSurface)surface).ReadToBitmap(),
                (surface, bitmap) => ((LinuxOpenGlSurface)surface).Present(bitmap, vsync: true));
        }

        Broiler.Graphics.Tests.Shared.WebGLPresenterTests.Register(tests, "OpenGL",
            () => new LinuxOpenGlRenderer(),
            surface => ((LinuxOpenGlSurface)surface).ReadToBitmap(),
            surface => ((LinuxOpenGlSurface)surface).IsGpuBacked,
            // It has a context of its own for this, which comes and goes.
            renderer => renderer.RenderToImage(new BRenderList(), BSurfaceDescriptor.Default(new BSize(8, 8)), new BFrameContext(BColor.White)).Dispose());

        foreach ((string name, bool device) in new[] { ("Vulkan CPU fallback", false), ("Vulkan", true) })
        {
            Broiler.Graphics.Tests.Shared.CpuPresentationTests.Register(tests, name,
                () => new LinuxVulkanRenderer(new LinuxVulkanRendererOptions(TryCreateVulkanDevice: device)),
                surface => ((LinuxVulkanSurface)surface).ReadToBitmap(),
                (surface, bitmap) => ((LinuxVulkanSurface)surface).Present(bitmap, vsync: true));
        }

        int failures = 0;
        foreach ((string name, Action body) in tests)
        {
            try
            {
                body();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }

        return failures;
    }

    private static void BaselineDependencyProbeIsStable()
    {
        IReadOnlyList<LinuxNativeLibraryStatus> statuses = LinuxGraphicsDependencies.CheckWindowingBaseline();
        AssertContains(statuses, "egl");
        AssertContains(statuses, "opengl");
        AssertContains(statuses, "vulkan");
        AssertContains(statuses, "wayland-client");
        AssertContains(statuses, "xcb");
        AssertContains(statuses, "x11");
        AssertTrue(statuses.All(static status => !string.IsNullOrWhiteSpace(status.Diagnostic)),
            "Every dependency status should carry an actionable diagnostic.");
    }

    private static void OpenGlDependencyProbeIsScoped()
    {
        string[] ids = LinuxOpenGlRenderer.CheckDependencies().Select(static status => status.Id).ToArray();
        AssertTrue(ids.Contains("egl", StringComparer.Ordinal), "OpenGL probe should include EGL.");
        AssertTrue(ids.Contains("opengl", StringComparer.Ordinal), "OpenGL probe should include OpenGL.");
        AssertTrue(ids.Contains("x11", StringComparer.Ordinal), "OpenGL probe should include the first concrete X11 window path.");
        AssertFalse(ids.Contains("vulkan", StringComparer.Ordinal), "OpenGL probe should not require Vulkan.");
    }

    private static void RuntimeDiagnosticsAreStable()
    {
        LinuxGraphicsRuntimeReport report = LinuxGraphicsRuntimeDiagnostics.Capture();
        AssertFalse(string.IsNullOrWhiteSpace(report.OperatingSystemDescription), "Runtime diagnostics should include the OS description.");
        AssertFalse(string.IsNullOrWhiteSpace(report.RuntimeIdentifier), "Runtime diagnostics should include the runtime identifier.");
        AssertFalse(string.IsNullOrWhiteSpace(report.FrameworkDescription), "Runtime diagnostics should include the framework description.");
        AssertFalse(string.IsNullOrWhiteSpace(report.DisplayServer.Diagnostic), "Display diagnostics should explain the display-server state.");
    }

    private static void OpenGlDriverInfoFormatsDiagnostics()
    {
        var info = new LinuxOpenGlDriverInfo("Mesa", "llvmpipe", "4.5", "4.50");
        string diagnostic = info.ToDiagnosticString();
        AssertTrue(diagnostic.Contains("Mesa", StringComparison.Ordinal), "OpenGL driver diagnostic should include the vendor.");
        AssertTrue(diagnostic.Contains("llvmpipe", StringComparison.Ordinal), "OpenGL driver diagnostic should include the renderer.");
        AssertTrue(diagnostic.Contains("4.5", StringComparison.Ordinal), "OpenGL driver diagnostic should include the GL version.");
    }

    private static void VulkanDependencyProbeIsScoped()
    {
        string[] ids = LinuxVulkanRenderer.CheckDependencies().Select(static status => status.Id).ToArray();
        AssertTrue(ids.Contains("vulkan", StringComparer.Ordinal), "Vulkan probe should include Vulkan.");
        AssertTrue(ids.Contains("wayland-client", StringComparer.Ordinal), "Vulkan probe should include the planned Wayland WSI path.");
        AssertTrue(ids.Contains("xcb", StringComparer.Ordinal), "Vulkan probe should include the planned XCB WSI path.");
        AssertFalse(ids.Contains("egl", StringComparer.Ordinal), "Vulkan probe should not require EGL.");
    }

    private static void VulkanDeviceInfoFormatsDiagnostics()
    {
        var info = new LinuxVulkanDeviceInfo("lavapipe", "cpu", "1.3.0", "0x01020304", 0x10005, 0x0001);
        string diagnostic = info.ToDiagnosticString();
        AssertTrue(diagnostic.Contains("lavapipe", StringComparison.Ordinal), "Vulkan device diagnostic should include the device name.");
        AssertTrue(diagnostic.Contains("cpu", StringComparison.Ordinal), "Vulkan device diagnostic should include the device type.");
        AssertTrue(diagnostic.Contains("api=1.3.0", StringComparison.Ordinal), "Vulkan device diagnostic should include the device API version.");
    }

    private static void LinuxAssembliesAvoidWindowsReferences()
    {
        Assembly[] assemblies =
        [
            typeof(LinuxGraphicsDependencies).Assembly,
            typeof(LinuxOpenGlRenderer).Assembly,
            typeof(LinuxVulkanRenderer).Assembly,
        ];

        foreach (Assembly assembly in assemblies)
        {
            string[] references = assembly.GetReferencedAssemblies()
                .Select(static reference => reference.Name ?? string.Empty)
                .ToArray();
            AssertFalse(references.Any(static reference => reference.Contains("Windows", StringComparison.OrdinalIgnoreCase)),
                $"{assembly.GetName().Name} must not reference Windows assemblies.");
        }
    }

    private static void OpenGlRenderToImageMatchesManagedBaseline()
    {
        var list = new BRenderList();
        list.FillRect(new BRect(1, 1, 4, 4), BColor.Red);
        list.PushClip(new BRect(3, 3, 4, 4));
        list.FillRect(new BRect(0, 0, 8, 8), BColor.Blue);
        list.PopClip();

        BSurfaceDescriptor descriptor = BSurfaceDescriptor.Default(new BSize(8, 8));
        BFrameContext frame = new(BColor.White);

        using BImageRenderer managed = new();
        using LinuxOpenGlRenderer openGl = new(new LinuxOpenGlRendererOptions(TryCreateEglContext: false));
        using BBitmap expected = managed.RenderToImage(list, descriptor, frame);
        using BBitmap actual = openGl.RenderToImage(list, descriptor, frame);

        AssertEqual(expected.Width, actual.Width, "OpenGL CPU-present width should match baseline.");
        AssertEqual(expected.Height, actual.Height, "OpenGL CPU-present height should match baseline.");
        AssertEqual(expected.GetPixel(0, 0), actual.GetPixel(0, 0), "Clear pixel should match baseline.");
        AssertEqual(expected.GetPixel(2, 2), actual.GetPixel(2, 2), "Filled pixel should match baseline.");
        AssertEqual(expected.GetPixel(4, 4), actual.GetPixel(4, 4), "Clipped pixel should match baseline.");
    }

    /// <summary>
    /// The CPU renderer draws the same picture without a detour through the GPU. A host can still ask
    /// for one to see that OpenGL works, or ask to be told if it does not.
    /// </summary>
    private static void OpenGlRenderToImageNeedsOpenGlOnlyWhenAsked()
    {
        var list = new BRenderList();
        list.FillRect(new BRect(1.2, 0.4, 9.7, 5.1), BColor.Red);
        list.FillRoundedRect(new BRect(3, 2, 12, 9), new BColor(0, 0, 255, 128), 3, 3);
        BSurfaceDescriptor descriptor = new(new BSize(20, 14), 1.5);
        BFrameContext frame = new(BColor.White);
        using BImageRenderer cpu = new();
        using BBitmap expected = cpu.RenderToImage(list, descriptor, frame);

        double direct = Draw(new());
        double detour = Draw(new(EnableGpuReadbackForRenderToImage: true));

        var strict = new LinuxOpenGlRendererOptions(AllowCpuFallbackWhenOpenGlUnavailable: false);
        using LinuxOpenGlRenderer probe = new();
        using LinuxOpenGlSurface surface = (LinuxOpenGlSurface)probe.CreateSurface(descriptor);
        if (surface.IsGpuBacked)
        {
            // Starting OpenGL takes a hundred times as long as this little picture.
            AssertTrue(direct * 5 < detour, $"RenderToImage should not start OpenGL unasked. It took {direct:F2} ms, and {detour:F2} ms by way of the GPU.");
            Draw(strict);
        }
        else
        {
            AssertThrows<LinuxOpenGlException>(() => Draw(strict), "EGL");
        }

        // The fastest of a few times, in milliseconds.
        double Draw(LinuxOpenGlRendererOptions options)
        {
            using LinuxOpenGlRenderer openGl = new(options);
            double fastest = double.MaxValue;
            for (int i = 0; i < 5; i++)
            {
                long start = Stopwatch.GetTimestamp();
                using BBitmap actual = openGl.RenderToImage(list, descriptor, frame);
                fastest = Math.Min(fastest, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                AssertTrue(expected.Rgba.SequenceEqual(actual.Rgba), $"The picture should be the CPU renderer's with {options}.");
            }

            return fastest;
        }
    }

    private static void OpenGlSurfaceStoresCpuPresentFrame()
    {
        using LinuxOpenGlRenderer openGl = new(new LinuxOpenGlRendererOptions(TryCreateEglContext: false));
        using LinuxOpenGlSurface surface = (LinuxOpenGlSurface)openGl.CreateSurface(BSurfaceDescriptor.Default(new BSize(6, 5)));
        var list = new BRenderList();
        list.FillRect(new BRect(2, 2, 2, 2), BColor.Green);

        openGl.Render(surface, list, new BFrameContext(BColor.Transparent));
        using BBitmap readback = surface.ReadToBitmap();

        AssertFalse(surface.IsGpuBacked, "The Windows-hosted test should use CPU fallback rather than pretending to own EGL.");
        AssertFalse(string.IsNullOrWhiteSpace(surface.Diagnostic), "Surface diagnostic should explain the presentation state.");
        AssertEqual(6, readback.Width, "Surface readback width should match descriptor.");
        AssertEqual(5, readback.Height, "Surface readback height should match descriptor.");
        AssertEqual(BColor.Green, readback.GetPixel(2, 2), "Rendered frame should be stored for readback.");
    }

    private static void OpenGlPixelConversionPreservesTopDownOrder()
    {
        using BBitmap bitmap = new(2, 2, [
            255, 0, 0, 255, 0, 255, 0, 255,
            0, 0, 255, 255, 255, 255, 255, 255,
        ], takeOwnership: true);

        byte[] bottomUp = LinuxOpenGlPixelConversion.ToBottomUpRgba(bitmap);
        using BBitmap roundTrip = LinuxOpenGlPixelConversion.FromBottomUpRgba(2, 2, bottomUp);

        AssertEqual(BColor.Red, roundTrip.GetPixel(0, 0), "Top-left pixel should survive OpenGL bottom-up conversion.");
        AssertEqual(BColor.White, roundTrip.GetPixel(1, 1), "Bottom-right pixel should survive OpenGL bottom-up conversion.");
    }

    private static void OpenGlNativeReplayAcceptsSolidRectSubset()
    {
        var list = new BRenderList();
        list.FillRect(new BRect(1, 1, 4, 4), BColor.Red);
        list.StrokeRect(new BRect(0, 0, 8, 8), BColor.Blue, 1);
        list.PushClip(new BRect(2, 2, 3, 3));
        list.FillRect(new BRect(0, 0, 8, 8), BColor.Green);
        list.PopClip();

        LinuxOpenGlNativeReplayInspection inspection = LinuxOpenGlNativeReplay.Inspect(
            list,
            BSurfaceDescriptor.Default(new BSize(8, 8)),
            new BFrameContext(BColor.White));

        AssertTrue(inspection.IsSupported, inspection.Diagnostic);
        AssertTrue(inspection.NativeOperationCount >= 7, "Clear, fill, four stroke strips, and clipped fill should become native operations.");
        AssertTrue(inspection.Diagnostic.Contains("native replay", StringComparison.OrdinalIgnoreCase), "Inspection diagnostic should mention native replay.");
    }

    private static void OpenGlNativeReplayRejectsUnsupportedCommands()
    {
        var alphaList = new BRenderList();
        alphaList.FillRect(new BRect(0, 0, 4, 4), new BColor(255, 0, 0, 128));
        AssertUnsupportedNativeReplay(alphaList, "opaque fill");

        var transformList = new BRenderList();
        transformList.PushTransform(BMatrix3x2.Translation(1, 1));
        transformList.FillRect(new BRect(0, 0, 4, 4), BColor.Red);
        transformList.PopTransform();
        AssertUnsupportedNativeReplay(transformList, "transforms");

        var imageList = new BRenderList();
        imageList.DrawImage(BImageHandle.FromId(1, new BSize(1, 1)), new BRect(0, 0, 1, 1), new BRect(0, 0, 4, 4));
        AssertUnsupportedNativeReplay(imageList, "image");

        var textList = new BRenderList();
        textList.DrawText(new BTextRun("Phase 6"), new BPoint(0, 0));
        AssertUnsupportedNativeReplay(textList, "text");
    }

    /// <summary>
    /// Whether the GPU replays a frame or the CPU draws it depends on what else is in it, so both have to
    /// put a rectangle on the same pixels. Next to the edge of one they did not always agree.
    /// </summary>
    private static void OpenGlNativeReplayMatchesCpuRenderer()
    {
        using BImageRenderer cpu = new();
        using LinuxOpenGlRenderer openGl = new();
        using LinuxOpenGlSurface surface = (LinuxOpenGlSurface)openGl.CreateSurface(BSurfaceDescriptor.Default(new BSize(40, 30)));
        if (IsWithoutDriver(surface))
            return;

        double[] scales = [1, 1.25, 1.5, 2];
        for (int seed = 0; seed < 600; seed++)
        {
            if (seed % 150 == 0)
                surface.Resize(new BSize(40, 30), scales[seed / 150]);

            var random = new Random(seed);
            BRenderList list = RandomOpaqueRectangles(random);
            BFrameContext frame = new(new BColor(250, 240, 230, (byte)random.Next(256)));
            openGl.Render(surface, list, frame);
            AssertTrue(surface.Diagnostic.Contains("native command replay", StringComparison.Ordinal), surface.Diagnostic);

            using BBitmap expected = cpu.RenderToImage(list, surface.Descriptor, frame);
            using BBitmap actual = surface.ReadToBitmap();
            for (int y = 0; y < expected.Height; y++)
            {
                for (int x = 0; x < expected.Width; x++)
                    AssertEqual(expected.GetPixel(x, y), actual.GetPixel(x, y), $"List {seed} at scale {surface.DpiScale}, pixel {x}, {y}.");
            }
        }
    }

    /// <summary>A few fills, outlines and clips, at whole positions in every third list.</summary>
    private static BRenderList RandomOpaqueRectangles(Random random)
    {
        bool whole = random.Next(3) == 0;
        int clips = 0;
        var list = new BRenderList();
        for (int left = random.Next(1, 7); left > 0; left--)
        {
            var rect = new BRect(Number(40) - 5, Number(30) - 5, Number(25) + 0.5, Number(20) + 0.5);
            var color = new BColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            switch (random.Next(6))
            {
                case 0:
                    list.PushClip(rect);
                    clips++;
                    break;
                case 1 when clips > 0:
                    list.PopClip();
                    clips--;
                    break;
                case 2 or 3:
                    list.StrokeRect(rect, color, Number(4) + 0.25);
                    break;
                default:
                    list.FillRect(rect, color);
                    break;
            }
        }

        while (clips-- > 0)
            list.PopClip();
        return list;

        double Number(int below) => whole ? random.Next(below) : Math.Round(random.NextDouble() * below, random.Next(1, 4));
    }

    private static void OpenGlX11WindowSurfaceIsLinuxOnly()
    {
        if (OperatingSystem.IsLinux())
            return;

        using LinuxOpenGlRenderer renderer = new(new LinuxOpenGlRendererOptions(TryCreateEglContext: false));
        AssertThrows<PlatformNotSupportedException>(
            () => renderer.CreateX11WindowSurface(BSurfaceDescriptor.Default(new BSize(8, 8))),
            "Linux");
    }

    /// <summary>
    /// Offscreen surfaces share the process's one default EGL display, and disposing a surface used to
    /// terminate it, which takes every other context on it along. RenderToImage disposes one too.
    /// </summary>
    private static void OpenGlSurfaceOutlivesAnother()
    {
        BSurfaceDescriptor descriptor = BSurfaceDescriptor.Default(new BSize(8, 8));
        BFrameContext frame = new(BColor.White);
        var list = new BRenderList();
        list.FillRect(new BRect(1, 1, 4, 4), new BColor(255, 0, 0, 128)); // translucent: drawn on the CPU and uploaded

        using LinuxOpenGlRenderer renderer = new(new LinuxOpenGlRendererOptions(EnableGpuReadbackForRenderToImage: true));
        using LinuxOpenGlSurface survivor = (LinuxOpenGlSurface)renderer.CreateSurface(descriptor);
        if (IsWithoutDriver(survivor))
            return;

        using (IBroilerSurface other = renderer.CreateSurface(descriptor))
            renderer.Render(other, list, frame);
        renderer.Render(survivor, list, frame);
        AssertTrue(survivor.IsGpuBacked, "Disposing a surface should leave the others alone. " + survivor.Diagnostic);

        renderer.RenderToImage(list, descriptor, frame).Dispose();
        renderer.Render(survivor, list, frame);
        AssertTrue(survivor.IsGpuBacked, "RenderToImage should leave live surfaces alone. " + survivor.Diagnostic);

        using BBitmap pixels = survivor.ReadToBitmap();
        AssertEqual(new BColor(255, 127, 127), pixels.GetPixel(2, 2), "The survivor should still draw.");
    }

    /// <summary>
    /// A list the GPU replays itself leaves no copy with the CPU, so with readback switched off there
    /// was nothing to answer with, and the answer was an empty picture.
    /// </summary>
    private static void OpenGlReplayedFrameIsNotBlankWithoutReadback()
    {
        BSurfaceDescriptor descriptor = BSurfaceDescriptor.Default(new BSize(8, 8));
        BFrameContext frame = new(BColor.White);
        var list = new BRenderList();
        list.FillRect(new BRect(1, 1, 4, 4), BColor.Red);

        using LinuxOpenGlRenderer renderer = new(new LinuxOpenGlRendererOptions(EnableGpuReadbackForRenderToImage: false));
        using LinuxOpenGlSurface surface = (LinuxOpenGlSurface)renderer.CreateSurface(descriptor);
        if (IsWithoutDriver(surface))
            return;

        using BBitmap image = renderer.RenderToImage(list, descriptor, frame);
        AssertEqual(BColor.Red, image.GetPixel(2, 2), "RenderToImage should return what was drawn.");
        AssertEqual(BColor.White, image.GetPixel(7, 7), "RenderToImage should return the background.");

        renderer.Render(surface, list, frame);
        AssertTrue(surface.Diagnostic.Contains("native command replay", StringComparison.Ordinal), surface.Diagnostic);
        using BBitmap pixels = surface.ReadToBitmap();
        AssertEqual(BColor.Red, pixels.GetPixel(2, 2), "A live surface should return what was drawn.");
        AssertEqual(BColor.White, pixels.GetPixel(7, 7), "A live surface should return the background.");
    }

    /// <summary>
    /// Mesa's software driver answered one read in a few dozen with an older frame, if the GPU had drawn
    /// the new one itself. It draws on threads of its own, and reading did not always wait for them.
    /// </summary>
    private static void OpenGlReadsBackTheLastFrame()
    {
        using LinuxOpenGlRenderer renderer = new();
        using LinuxOpenGlSurface surface = (LinuxOpenGlSurface)renderer.CreateSurface(BSurfaceDescriptor.Default(new BSize(200, 200)));
        if (IsWithoutDriver(surface))
            return;

        for (int i = 0; i < 400; i++)
        {
            var color = new BColor((byte)(i * 37), (byte)(i * 91), (byte)(i * 13), (byte)(i * 53));
            var list = new BRenderList();
            list.FillRect(new BRect(0, 0, 1, 1), BColor.Red);
            renderer.Render(surface, list, new BFrameContext(color));
            using BBitmap pixels = surface.ReadToBitmap();
            AssertEqual(color, pixels.GetPixel(100, 100), $"Frame {i}.");
        }
    }

    /// <summary>
    /// Compares the window on the X screen with the CPU renderer's picture. Reading a frame back does
    /// not show what became of it on the way to the window, which counts its rows from the bottom.
    /// </summary>
    private static void OpenGlWindowShowsTheFrame()
    {
        if (IsWithoutWindows())
            return;

        using BImageRenderer cpu = new();
        using LinuxOpenGlRenderer renderer = new();
        using LinuxOpenGlX11WindowSurface window = renderer.CreateX11WindowSurface(BSurfaceDescriptor.Default(new BSize(24, 16)));

        AssertShows();
        window.Resize(new BSize(37, 29), 1);
        AssertShows();
        window.Resize(new BSize(15, 20), 1);
        AssertShows();

        void AssertShows()
        {
            // The GPU replays opaque rectangles itself. A translucent one has the frame drawn on the CPU and uploaded.
            AssertShowsWith(alpha: 255);
            AssertShowsWith(alpha: 128);
        }

        void AssertShowsWith(byte alpha)
        {
            var list = new BRenderList();
            list.FillRect(new BRect(0, 0, 24, 3), BColor.Red);
            list.FillRect(new BRect(1, 5, 7, 4), new BColor(0, 0, 255, alpha));
            BFrameContext frame = new(BColor.White);

            // A window manager may take its time to show the window, and give it another size.
            string difference = "";
            for (int attempt = 0; attempt < 100; attempt++)
            {
                window.ProcessPendingEvents();
                renderer.Render(window, list, frame);
                using BBitmap expected = cpu.RenderToImage(list, window.Descriptor, frame);
                difference = CompareWithScreen(window, expected);
                if (difference.Length == 0)
                    break;

                Thread.Sleep(20);
            }

            AssertEqual("", difference, $"The window should show the frame at {window.Size.Width} x {window.Size.Height} (blue with alpha {alpha}).");
        }
    }

    /// <summary>What the screen shows of a window that a bitmap does not, or nothing if they are the same.</summary>
    private static string CompareWithScreen(LinuxOpenGlX11WindowSurface window, BBitmap expected)
    {
        IntPtr display = (IntPtr)PrivateField(window, "_display").GetValue(window)!;
        IntPtr id = (IntPtr)PrivateField(window, "_window").GetValue(window)!;
        LinuxX11Native.Sync(display, LinuxX11Native.False);
        IntPtr image = XGetImage(display, id, 0, 0, (uint)expected.Width, (uint)expected.Height, UIntPtr.MaxValue, ZPixmap);
        if (image == IntPtr.Zero)
            return "The window is not on the screen.";

        try
        {
            for (int y = 0; y < expected.Height; y++)
            {
                for (int x = 0; x < expected.Width; x++)
                {
                    ulong pixel = XGetPixel(image, x, y);
                    var shown = new BColor((byte)(pixel >> 16), (byte)(pixel >> 8), (byte)pixel);
                    if (shown != expected.GetPixel(x, y))
                        return $"Pixel {x}, {y} is {shown} instead of {expected.GetPixel(x, y)}.";
                }
            }

            return "";
        }
        finally
        {
            XDestroyImage(image);
        }
    }

    private const int ZPixmap = 2;

    [DllImport("libX11.so.6")]
    private static extern IntPtr XGetImage(IntPtr display, IntPtr window, int x, int y, uint width, uint height, UIntPtr planes, int format);

    [DllImport("libX11.so.6")]
    private static extern nuint XGetPixel(IntPtr image, int x, int y);

    [DllImport("libX11.so.6")]
    private static extern int XDestroyImage(IntPtr image);

    /// <summary>
    /// One failed frame used to be a window's last: its session was dropped and never replaced, and a
    /// window has no other way to show anything.
    /// </summary>
    private static void OpenGlWindowRecoversFromFailedFrame()
    {
        if (IsWithoutWindows())
            return;

        foreach (bool allowCpuFallback in new[] { true, false })
        {
            using LinuxOpenGlRenderer renderer = new(new LinuxOpenGlRendererOptions(AllowCpuFallbackWhenOpenGlUnavailable: allowCpuFallback));
            using LinuxOpenGlX11WindowSurface window = renderer.CreateX11WindowSurface(BSurfaceDescriptor.Default(new BSize(8, 8)));

            // The GPU replays an opaque rectangle itself. A translucent one is drawn on the CPU and uploaded.
            TakeEglSurface(window);
            AssertShows(BColor.Red, BColor.Red);
            TakeEglSurface(window);
            AssertShows(new BColor(0, 0, 255, 128), new BColor(127, 127, 255));

            // While there is no new session to be had, every frame asks for one.
            FieldInfo handle = PrivateField(window, "_window");
            object id = handle.GetValue(window)!;
            handle.SetValue(window, IntPtr.Zero);
            TakeEglSurface(window);
            if (allowCpuFallback)
                Render(BColor.Red);
            else
                AssertThrows<ArgumentException>(() => Render(BColor.Red), "window handle");
            AssertFalse(window.IsGpuBacked, "Nothing should have shown the frame. " + window.Diagnostic);
            handle.SetValue(window, id);
            AssertShows(BColor.Blue, BColor.Blue);

            void Render(BColor color)
            {
                var list = new BRenderList();
                list.FillRect(new BRect(1, 1, 4, 4), color);
                renderer.Render(window, list, new BFrameContext(BColor.White));
            }

            void AssertShows(BColor color, BColor expected)
            {
                Render(color);
                AssertTrue(window.IsGpuBacked, "The window should have a new session. " + window.Diagnostic);
                using BBitmap pixels = window.ReadToBitmap();
                AssertEqual(expected, pixels.GetPixel(2, 2), "The new session should show the frame.");
            }
        }
    }

    /// <summary>
    /// A window that cannot show anything is not handed out, so nobody else can close it. Without the
    /// CPU fallback nobody did: it stayed on the screen, and its connection to the X server open.
    /// </summary>
    private static void OpenGlWindowThatCannotStartLeavesNothing()
    {
        if (IsWithoutWindows())
            return;

        // X counts pixels in 16 bits. It has no window this wide, which leaves OpenGL nothing to start on.
        BSurfaceDescriptor tooWide = BSurfaceDescriptor.Default(new BSize(65536, 8));
        using LinuxOpenGlRenderer lenient = new();
        using LinuxOpenGlRenderer strict = new(new LinuxOpenGlRendererOptions(AllowCpuFallbackWhenOpenGlUnavailable: false));

        // The first failure opens some files that the driver keeps.
        AssertThrows<LinuxOpenGlException>(() => lenient.CreateX11WindowSurface(tooWide), "failed");
        int before = OpenFiles();
        for (int i = 0; i < 3; i++)
            AssertThrows<LinuxOpenGlException>(() => strict.CreateX11WindowSurface(tooWide), "failed");
        AssertTrue(OpenFiles() <= before, $"Three windows that could not start left {OpenFiles() - before} connections open.");

        static int OpenFiles() => Directory.GetFiles("/proc/self/fd").Length;
    }

    /// <summary>Destroys the EGL surface a window draws on, so that its session fails from now on.</summary>
    private static void TakeEglSurface(LinuxOpenGlX11WindowSurface window)
    {
        object session = PrivateField(window, "_session").GetValue(window)!;
        LinuxEglNative.DestroySurface(
            (IntPtr)PrivateField(session, "_display").GetValue(session)!,
            (IntPtr)PrivateField(session, "_surface").GetValue(session)!);
    }

    private static FieldInfo PrivateField(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingFieldException(owner.GetType().Name, name);

    /// <summary>Whether no OpenGL window can be made here to test with, saying so if none can.</summary>
    private static bool IsWithoutWindows()
    {
        try
        {
            using LinuxOpenGlRenderer renderer = new();
            renderer.CreateX11WindowSurface(BSurfaceDescriptor.Default(new BSize(8, 8))).Dispose();
            return false;
        }
        catch (Exception exception) when (exception is LinuxOpenGlException or PlatformNotSupportedException)
        {
            return Skip($"no X server or no EGL driver: {exception.Message}");
        }
    }

    /// <summary>Whether there is no EGL driver here to test with, saying so if there is not.</summary>
    private static bool IsWithoutDriver(LinuxOpenGlSurface surface) =>
        !surface.IsGpuBacked && Skip($"no EGL driver: {surface.Diagnostic}");

    /// <summary>
    /// Says that a test cannot run here. That fails it where <c>BROILER_REQUIRE_OPENGL</c> is set, as
    /// it is in CI, where nobody would notice that the driver has gone.
    /// </summary>
    private static bool Skip(string reason)
    {
        if (Environment.GetEnvironmentVariable("BROILER_REQUIRE_OPENGL") == "1")
            throw new InvalidOperationException($"BROILER_REQUIRE_OPENGL is set, but there is {reason}");

        Console.WriteLine($"     (not tested, {reason})");
        return true;
    }

    private static void VulkanRenderToImageMatchesManagedBaseline()
    {
        var list = new BRenderList();
        list.FillRect(new BRect(1, 1, 4, 4), BColor.Red);
        list.PushClip(new BRect(3, 3, 4, 4));
        list.FillRect(new BRect(0, 0, 8, 8), BColor.Blue);
        list.PopClip();

        BSurfaceDescriptor descriptor = BSurfaceDescriptor.Default(new BSize(8, 8));
        BFrameContext frame = new(BColor.White);

        using BImageRenderer managed = new();
        using LinuxVulkanRenderer vulkan = new(new LinuxVulkanRendererOptions(TryCreateVulkanDevice: false));
        using BBitmap expected = managed.RenderToImage(list, descriptor, frame);
        using BBitmap actual = vulkan.RenderToImage(list, descriptor, frame);

        AssertEqual(expected.Width, actual.Width, "Vulkan CPU-present width should match baseline.");
        AssertEqual(expected.Height, actual.Height, "Vulkan CPU-present height should match baseline.");
        AssertEqual(expected.GetPixel(0, 0), actual.GetPixel(0, 0), "Clear pixel should match baseline.");
        AssertEqual(expected.GetPixel(2, 2), actual.GetPixel(2, 2), "Filled pixel should match baseline.");
        AssertEqual(expected.GetPixel(4, 4), actual.GetPixel(4, 4), "Clipped pixel should match baseline.");
    }

    private static void VulkanSurfaceStoresCpuPresentFrame()
    {
        using LinuxVulkanRenderer vulkan = new(new LinuxVulkanRendererOptions(TryCreateVulkanDevice: false));
        using LinuxVulkanSurface surface = (LinuxVulkanSurface)vulkan.CreateSurface(BSurfaceDescriptor.Default(new BSize(6, 5)));
        var list = new BRenderList();
        list.FillRect(new BRect(2, 2, 2, 2), BColor.Green);

        vulkan.Render(surface, list, new BFrameContext(BColor.Transparent));
        using BBitmap readback = surface.ReadToBitmap();

        AssertFalse(surface.IsDeviceBacked, "Disabled Vulkan device creation should use CPU-present fallback.");
        AssertTrue(surface.Diagnostic.Contains("disabled", StringComparison.OrdinalIgnoreCase), "Surface diagnostic should explain disabled Vulkan device creation.");
        AssertEqual(6, readback.Width, "Surface readback width should match descriptor.");
        AssertEqual(5, readback.Height, "Surface readback height should match descriptor.");
        AssertEqual(BColor.Green, readback.GetPixel(2, 2), "Rendered frame should be stored for readback.");
    }

    /// <summary>The picture does not depend on the device, but a strict host is still told if there is none.</summary>
    private static void VulkanStrictRenderToImageNeedsDevice()
    {
        BSurfaceDescriptor descriptor = BSurfaceDescriptor.Default(new BSize(4, 4));
        using LinuxVulkanRenderer probe = new();
        using LinuxVulkanSurface surface = (LinuxVulkanSurface)probe.CreateSurface(descriptor);
        using LinuxVulkanRenderer strict = new(new LinuxVulkanRendererOptions(AllowCpuFallbackWhenVulkanUnavailable: false));
        if (surface.IsDeviceBacked)
        {
            using BBitmap image = strict.RenderToImage(new BRenderList(), descriptor, new BFrameContext(BColor.Red));
            AssertEqual(BColor.Red, image.GetPixel(3, 3), "A strict host with a device should get the picture.");
        }
        else if (OperatingSystem.IsLinux())
        {
            AssertThrows<LinuxVulkanException>(() => strict.RenderToImage(new BRenderList(), descriptor, BFrameContext.Default), "Vulkan");
        }
    }

    private static void VulkanStrictDeviceCreationIsLinuxOnly()
    {
        if (OperatingSystem.IsLinux())
            return;

        using LinuxVulkanRenderer vulkan = new(new LinuxVulkanRendererOptions(AllowCpuFallbackWhenVulkanUnavailable: false));
        AssertThrows<PlatformNotSupportedException>(
            () => vulkan.CreateSurface(BSurfaceDescriptor.Default(new BSize(8, 8))),
            "Linux");
    }

    private static void AssertContains(IReadOnlyList<LinuxNativeLibraryStatus> statuses, string id)
    {
        AssertTrue(statuses.Any(status => status.Id == id), $"Expected dependency probe to include '{id}'.");
    }

    private static void AssertUnsupportedNativeReplay(BRenderList list, string expectedMessageFragment)
    {
        LinuxOpenGlNativeReplayInspection inspection = LinuxOpenGlNativeReplay.Inspect(
            list,
            BSurfaceDescriptor.Default(new BSize(8, 8)),
            new BFrameContext(BColor.White));

        AssertFalse(inspection.IsSupported, "Native replay inspection should reject the unsupported command.");
        AssertTrue(inspection.Diagnostic.Contains(expectedMessageFragment, StringComparison.OrdinalIgnoreCase),
            $"Inspection diagnostic should mention {expectedMessageFragment}. Actual: {inspection.Diagnostic}");
    }

    private static void AssertThrows<TException>(Action action, string expectedMessageFragment)
        where TException : Exception
    {
        try
        {
            action();
            throw new InvalidOperationException($"Expected {typeof(TException).Name} was not thrown.");
        }
        catch (TException exception)
        {
            AssertTrue(exception.Message.Contains(expectedMessageFragment, StringComparison.Ordinal),
                $"Expected exception message to mention {expectedMessageFragment}.");
        }
    }

    private static void AssertFalse(bool condition, string message)
    {
        if (condition)
            throw new InvalidOperationException(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"{message} Expected '{expected}', got '{actual}'.");
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
