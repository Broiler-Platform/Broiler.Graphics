using Broiler.Graphics.Tests.Shared;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>Finding a driver, and what is said when there is none (roadmap M2-2 and M2-6).</summary>
internal static class DeviceTests
{
    /// <summary>
    /// The runner calls itself with this argument, so that Mesa can be told through the environment to act
    /// like a driver that does not do.
    /// </summary>
    public const string TryDeviceArgument = "--try-device";

    private static readonly WebGLDeviceOptions s_trusted = new() { ShaderTrust = WebGLShaderTrust.HostAuthored };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("device: untrusted content gets none, and learns why", UntrustedContentIsRefused));
        tests.Add(("device: a system without a driver", NoDriver));
        tests.Add(("device: a driver without the right contexts", NoContext));
        tests.Add(("device: a context that cannot become current", NotCurrent));
        tests.Add(("device: a driver without all commands", MissingCommands));
        tests.Add(("device: a folder without a library", NoLibraryInFolder));
        if (OperatingSystem.IsWindows())
        {
            tests.Add(("device: Windows has no OpenGL ES of its own", NoOpenGLESOnWindows));
            return;
        }

        tests.Add(("device: a folder with a library", LibraryInFolder));
        tests.Add(("device: Mesa without a session", () => Says(WebGLNativeApi.OpenGLES, "DISPLAY=", 0, "WebGL on")));
        tests.Add(("device: Mesa without a display", () => Refused(WebGLNativeApi.OpenGLES, "__EGL_VENDOR_LIBRARY_DIRS=/nonexistent", "found no display")));
        tests.Add(("device: Mesa with an old OpenGL ES", () => Refused(WebGLNativeApi.OpenGLES, "MESA_GLES_VERSION_OVERRIDE=2.0", "has no OpenGL ES 3")));
        tests.Add(("device: Mesa with an old OpenGL", () => Refused(WebGLNativeApi.DesktopOpenGL, "MESA_GL_VERSION_OVERRIDE=3.3", "eglCreateContext for OpenGL 4.3 failed")));
        tests.Add(("device: Mesa without robust contexts", () => Says(WebGLNativeApi.OpenGLES, "MESA_EXTENSION_OVERRIDE=-GL_KHR_robustness", 0, "without robust buffer access")));
        foreach (WebGLNativeApi kind in WebGLDevices.Kinds)
        {
            // Graphics cards of PCs unpack the formats of phones, so nobody is to use them there.
            tests.Add(($"device: Mesa has all extensions but one ({kind})", () => Says(kind, "BROILER_NOTHING=1", 0, "WebGL is without WEBGL_compressed_texture_etc.", "WebGL 2 is without WEBGL_compressed_texture_etc.")));

            // Desktop OpenGL can always mix texels of floating-point numbers. Without S3TC, Mesa passes for the driver of a phone.
            bool isPhone = kind == WebGLNativeApi.OpenGLES;
            string rest = (isPhone ? "OES_texture_float_linear WEBGL_" : "WEBGL_compressed_texture_etc WEBGL_") + "compressed_texture_s3tc WEBGL_compressed_texture_s3tc_srgb.";
            tests.Add(($"device: Mesa with fewer extensions ({kind})", () => Says(kind, "MESA_EXTENSION_OVERRIDE=-GL_EXT_texture_filter_anisotropic -GL_ARB_texture_filter_anisotropic " +
                "-GL_OES_texture_float_linear -GL_EXT_texture_compression_s3tc -GL_EXT_texture_compression_dxt1", 0, "WebGL is without EXT_texture_filter_anisotropic " + rest, "WebGL 2 is without EXT_texture_filter_anisotropic " + rest)));
        }

        WebGLDevices.Add(tests, "device: extensions that need more than a name", FewDrawBuffers);
        WebGLDevices.Add(tests, "device: the thread keeps its choice of an interface", KeepsApi);
        WebGLDevices.Add(tests, "device: a driver that insists on a surface", WithSurface);
        WebGLDevices.Add(tests, "device: robust if the driver can be, and plain if it only says so", BrokenPromise);
        WebGLDevices.Add(tests, "device: untrusted content at the user's own risk", OwnRisk);
        WebGLDevices.Add(tests, "device: nothing is left behind by one that was closed", CleansUp);
    }

    /// <summary>What the runner does when it was called with <see cref="TryDeviceArgument"/>.</summary>
    public static int TryDevice(string kind)
    {
        bool isThere = WebGLDevice.TryCreate(WebGLDevices.Options(Enum.Parse<WebGLNativeApi>(kind)), out WebGLDevice? device, out string diagnostic);
        Console.WriteLine(diagnostic);
        if (device is not null)
        {
            Console.WriteLine($"WebGL is without {string.Join(' ', WebGLExtension.NamesOf(~device.Limits.Extensions, isWebGL2: false))}.");
            Console.WriteLine($"WebGL 2 is without {string.Join(' ', WebGLExtension.NamesOf(~device.LimitsOfWebGL2.Extensions, isWebGL2: true))}.");
        }

        device?.Dispose();
        return isThere ? 0 : 1;
    }

    /// <summary>A page can count on four buffers. A driver with fewer does not get the extension.</summary>
    private static void FewDrawBuffers(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Finish();
        foreach ((int count, string missing) in new[] { (4, ""), (3, "WEBGL_draw_buffers") })
        {
            WebGLExtensions found = WebGLExtension.FindSupported(device.Functions, device.Later, device.Limits.Shaders with { DrawBuffers = count });
            Check.Equal(missing, string.Join(' ', WebGLExtension.NamesOf(device.Limits.Extensions & ~found, isWebGL2: false)), $"extensions that are missing with {count} draw buffers");
        }
    }

    private static void UntrustedContentIsRefused()
    {
        bool isOpened = false;
        foreach (WebGLDeviceOptions options in new[] { new WebGLDeviceOptions(), s_trusted with { ShaderTrust = WebGLShaderTrust.Untrusted } })
        {
            Check.That(!WebGLDevice.TryCreate(options, Open, out WebGLDevice? device, out string diagnostic) && device is null, "no device");
            Check.Contains("not ready for untrusted content", diagnostic);
            Check.Contains("WebGLShaderTrust.HostAuthored", diagnostic);
            Check.Contains("WebGLShaderTrust.UntrustedAtOwnRisk", diagnostic);
        }

        Check.That(!isOpened, "that nobody touches the driver");
        Check.Throws<ArgumentNullException>(() => WebGLDevice.TryCreate(null!, out _, out _));

        bool Open(WebGLDeviceOptions options, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
        {
            isOpened = true;
            (driver, diagnostic) = (null, "");
            return false;
        }
    }

    private static void NoDriver()
    {
        Check.That(!WebGLDevice.TryCreate(s_trusted, Open, out WebGLDevice? device, out string diagnostic) && device is null, "no device");
        Check.Equal("There is no WebGL: The cat has eaten it.", diagnostic, "diagnostic");

        static bool Open(WebGLDeviceOptions options, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
        {
            (driver, diagnostic) = (null, "The cat has eaten it.");
            return false;
        }
    }

    private static void NoContext()
    {
        var driver = new StandInDriver { RefusesContexts = true };
        Check.Equal("There is no WebGL: No context.", Refusal(driver), "diagnostic");
        Check.Equal("robust plain", string.Join(' ', driver.Asked), "contexts it was asked for");
    }

    private static void NotCurrent() =>
        Check.Equal("There is no WebGL: Not current.", Refusal(new StandInDriver { RefusesThread = true }), "diagnostic");

    private static void MissingCommands() => Check.Contains("There is no WebGL: ", Refusal(new StandInDriver()));

    /// <summary>Whatever goes wrong, the context is destroyed and the driver closed.</summary>
    private static string Refusal(StandInDriver driver)
    {
        Check.That(!WebGLDevice.TryCreate(s_trusted, driver.Open, out WebGLDevice? device, out string diagnostic) && device is null, "no device");
        Check.Equal(0, driver.Contexts, "contexts left");
        Check.That(!driver.IsCurrent, "that no context is current");
        Check.That(driver.IsClosed, "that the driver is closed");
        return diagnostic;
    }

    private static void NoLibraryInFolder()
    {
        string folder = Directory.CreateTempSubdirectory("broiler-webgl-").FullName;
        try
        {
            WebGLDeviceOptions options = s_trusted with { LibraryDirectory = folder };
            Check.That(!WebGLDevice.TryCreate(options, out _, out string diagnostic), "no device");
            Check.Contains($"There is no EGL library in {folder}.", diagnostic);

            File.WriteAllText(Path.Combine(folder, OperatingSystem.IsWindows() ? "libEGL.dll" : "libEGL.so.1"), "not a library");
            Check.That(!WebGLDevice.TryCreate(options, out _, out diagnostic), "no device");
            Check.Contains("cannot be loaded", diagnostic);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        // This is a mistake in the application and not a matter of the PC.
        Check.Throws<ArgumentException>(() => WebGLDevice.TryCreate(s_trusted with { LibraryDirectory = "libraries" }, out _, out _));
    }

    private static void NoOpenGLESOnWindows()
    {
        Check.That(!WebGLDevice.TryCreate(s_trusted with { NativeApi = WebGLNativeApi.OpenGLES }, out _, out string diagnostic), "no device");
        Check.Contains("Name a folder with one", diagnostic);
    }

    /// <summary>The library of the system has to do here for one that the application brings.</summary>
    private static void LibraryInFolder()
    {
        string? system = new[] { "/usr/lib", "/usr/lib64", $"/usr/lib/{(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "aarch64" : "x86_64")}-linux-gnu" }
            .FirstOrDefault(folder => File.Exists(Path.Combine(folder, "libEGL.so.1")));
        if (system is null || WebGLDevices.Get(WebGLNativeApi.OpenGLES) is null)
            return;

        string chosen = Directory.CreateTempSubdirectory("broiler-webgl-").FullName;
        try
        {
            foreach (string file in new[] { "libEGL.so.1", "libGLESv2.so.2" })
                File.CreateSymbolicLink(Path.Combine(chosen, file), Path.Combine(system, file));
            Check.That(WebGLDevice.TryCreate(s_trusted with { LibraryDirectory = chosen }, out WebGLDevice? device, out string diagnostic), $"a device, and not: {diagnostic}");
            using (device)
            using (WebGLContext gl = device!.CreateContext())
            using (WebGLTurn.Enter())
            {
                Fill(gl, Prepare(gl), 0, 0, 8, 8, 0, 1, 0);
                Check.Equal("0,255,0,255", Pixel(gl, 3, 3), "pixel");
            }
        }
        finally
        {
            Directory.Delete(chosen, recursive: true);
        }
    }

    private static void Refused(WebGLNativeApi kind, string setting, string reason) => Says(kind, setting, 1, reason);

    private static void Says(WebGLNativeApi kind, string setting, int exitCode, params string[] texts)
    {
        if (WebGLDevices.Get(kind) is not { } device)
            return;
        if (!device.Description.Contains("Mesa", StringComparison.Ordinal))
        {
            Console.WriteLine($"     (not tested, {device.Description} does not listen to {setting})");
            return;
        }

        string[] parts = setting.Split('=', 2);
        var start = new ProcessStartInfo(Environment.ProcessPath!, [TryDeviceArgument, kind.ToString()]) { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment[parts[0]] = parts[1];
        using Process process = Process.Start(start)!;
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginErrorReadLine();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        foreach (string text in texts)
            Check.Contains(text, output);
        Check.Equal(exitCode, process.ExitCode, "exit code");
    }

    /// <summary>
    /// EGL has a setting for each thread that says which kind of context comes next. Somebody else on the
    /// thread, such as a presenter, may have made its choice already.
    /// </summary>
    private static void KeepsApi(WebGLDevice device)
    {
        Check.That(GlesLibrary.TryOpenSystem(out GlesLibrary? library, out string diagnostic), $"a library, and not: {diagnostic}");
        uint before = library!.Egl.QueryAPI();
        foreach (uint api in new[] { (uint)EglConstants.EGL_OPENGL_API, (uint)EglConstants.EGL_OPENGL_ES_API })
        {
            Check.That(library.Egl.BindAPI(api), "a choice");
            device.CreateContext().Dispose();
            Check.Equal(api, library.Egl.QueryAPI(), "choice of the thread");
        }

        library.Egl.BindAPI(before);
    }

    /// <summary>Mesa does without a surface. Some drivers for Android do not.</summary>
    private static void WithSurface(WebGLDevice real)
    {
        Check.That(WebGLDevice.TryCreate(s_trusted, Open, out WebGLDevice? device, out string diagnostic), $"a device, and not: {diagnostic}");
        using (device)
        {
            for (int i = 0; i < 3; i++)
            {
                using WebGLContext gl = device!.CreateContext();
                using WebGLTurn turn = WebGLTurn.Enter();
                Fill(gl, Prepare(gl), 0, 0, 8, 8, 0, 0, 1);
                Check.Equal("0,0,255,255", Pixel(gl, 5, 2), "pixel");
                Check.That(GlesLibrary.TryOpenSystem(out GlesLibrary? library, out _) && library.Egl.GetCurrentSurface(EglConstants.EGL_DRAW) != 0, "a surface");
            }
        }

        bool Open(WebGLDeviceOptions options, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
        {
            driver = null;
            return GlesLibrary.TryOpenSystem(out GlesLibrary? library, out diagnostic) &&
                EglDriver.TryOpen(library, real.IsDesktop, out driver, out diagnostic, alwaysWithSurface: true);
        }
    }

    /// <summary>A driver may promise robust contexts and then not create any.</summary>
    private static void BrokenPromise(WebGLDevice real)
    {
        Check.Equal(real.Driver.HasRobustContexts, real.IsRobust, "robustness of the real driver");
        var driver = new StandInDriver(real.Driver) { RefusesRobustContexts = true };
        Check.That(WebGLDevice.TryCreate(s_trusted, driver.Open, out WebGLDevice? device, out string diagnostic), $"a device, and not: {diagnostic}");
        Check.That(!device!.IsRobust, "a device without robust contexts");
        using (WebGLContext gl = device.CreateContext())
            Check.Equal("robust plain plain", string.Join(' ', driver.Asked), "contexts it was asked for");
        device.Dispose();
        Check.Equal(0, driver.Contexts, "contexts left");
    }

    /// <summary>A user wants to see pages although WebGL is not ready for them. That gives up no protection that there is.</summary>
    private static void OwnRisk(WebGLDevice real)
    {
        WebGLDeviceOptions options = new() { ShaderTrust = WebGLShaderTrust.UntrustedAtOwnRisk };
        var driver = new StandInDriver(real.Driver);
        Check.That(WebGLDevice.TryCreate(options, driver.Open, out WebGLDevice? device, out string diagnostic), $"a device, and not: {diagnostic}");
        Check.That(device!.IsRobust, "a robust device");
        Check.Equal("WEBGL_debug_renderer_info", Missing(real.Limits, device.Limits, isWebGL2: false), "what pages do not get");
        Check.Equal("EXT_disjoint_timer_query_webgl2 WEBGL_debug_renderer_info", Missing(real.LimitsOfWebGL2, device.LimitsOfWebGL2, isWebGL2: true), "what pages do not get of WebGL 2");
        device.Dispose();

        driver = new StandInDriver(real.Driver) { RefusesRobustContexts = true };
        Check.That(!WebGLDevice.TryCreate(options, driver.Open, out device, out diagnostic) && device is null, "no device without robust contexts");
        Check.Contains("does not keep shaders within their buffers", diagnostic);
        Check.Equal(0, driver.Contexts, "contexts left");
        Check.That(driver.IsClosed, "that the driver is closed");

        static string Missing(WebGLLimits all, WebGLLimits some, bool isWebGL2) =>
            string.Join(' ', WebGLExtension.NamesOf(all.Extensions & ~some.Extensions, isWebGL2));
    }

    private static void CleansUp(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        WebGLContext first = device.CreateContext();
        WebGLContext second = device.CreateContext();
        using (WebGLTurn.Enter())
            Prepare(second);
        first.Dispose();
        first.Dispose();
        Check.Equal(1, driver.Contexts, "contexts left");
        Check.Equal(1, device.ContextCount, "contexts of the device");

        device.Dispose();
        device.Dispose();
        Check.That(second.IsContextLost, "that a context is lost with its device");
        Check.Equal(0, driver.Contexts, "contexts left");
        Check.That(driver.IsClosed, "that the driver is closed");
        Check.Throws<ObjectDisposedException>(() => device.CreateContext());

        // A context that cannot be finished is not left behind either.
        driver = StandInDriver.Before(real, out device);
        driver.RefusesThread = true;
        Check.That(!device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? none, out string diagnostic) && none is null, "no context");
        Check.Equal("Not current.", diagnostic, "diagnostic");
        Check.Equal(0, driver.Contexts, "contexts left");
        Check.Equal(0, device.ContextCount, "contexts of the device");
        driver.RefusesContexts = true;
        Check.That(!device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out none, out diagnostic) && none is null, "no context");
        Check.Equal("No context.", diagnostic, "diagnostic");
        device.Dispose();
    }
}
