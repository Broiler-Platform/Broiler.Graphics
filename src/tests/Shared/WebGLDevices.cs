using Broiler.Graphics.WebGL;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.Tests.Shared;

/// <summary>
/// The devices that the WebGL tests run on. Linux has both kinds of context, OpenGL ES and desktop OpenGL,
/// and every test runs on both. Windows has the second one, if the PC has a graphics driver.
/// </summary>
internal static class WebGLDevices
{
    private static readonly Dictionary<WebGLNativeApi, WebGLDevice?> s_devices = [];

    /// <summary>The kinds of context that this platform should have.</summary>
    public static IReadOnlyList<WebGLNativeApi> Kinds { get; } =
        OperatingSystem.IsWindows() ? [WebGLNativeApi.DesktopOpenGL] : [WebGLNativeApi.OpenGLES, WebGLNativeApi.DesktopOpenGL];

    public static WebGLDeviceOptions Options(WebGLNativeApi kind) => new() { ShaderTrust = WebGLShaderTrust.HostAuthored, NativeApi = kind };

    /// <summary>Adds a test for each kind of context.</summary>
    public static void Add(List<(string Name, Action Body)> tests, string name, Action<WebGLDevice> body)
    {
        foreach (WebGLNativeApi kind in Kinds)
        {
            tests.Add(($"{name} ({kind})", () =>
            {
                if (Get(kind) is { } device)
                    body(device);
            }));
        }
    }

    /// <summary>
    /// Opens a device once and keeps it. Where <c>BROILER_REQUIRE_OPENGL</c> is set, as it is in CI, its
    /// absence is a failure, because nobody would notice otherwise.
    /// </summary>
    public static WebGLDevice? Get(WebGLNativeApi kind)
    {
        if (!s_devices.TryGetValue(kind, out WebGLDevice? device))
        {
            string diagnostic = "";
            if (!WebGLDevice.TryCreate(Options(kind), out device, out diagnostic) && Environment.GetEnvironmentVariable("BROILER_REQUIRE_OPENGL") == "1")
                throw new InvalidOperationException($"BROILER_REQUIRE_OPENGL is set. {diagnostic}");
            Console.WriteLine($"     {diagnostic}");
            s_devices.Add(kind, device);
        }

        if (device is null)
            Console.WriteLine("     (not tested, there is no driver)");
        return device;
    }

    /// <summary>
    /// Creates a context, and fails the test if that does not work. Edges are not smooth unless a test asks for
    /// it, so that the pixels are the same everywhere.
    /// </summary>
    public static WebGLContext CreateContext(this WebGLDevice device, int width = 8, int height = 8, WebGLContextAttributes? attributes = null) =>
        device.TryCreateContext(attributes ?? new WebGLContextAttributes { Antialias = false }, width, height, out WebGLContext? context, out string diagnostic)
            ? context
            : throw new InvalidOperationException(diagnostic);
}
