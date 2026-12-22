using Broiler.Graphics.Rendering;

namespace Broiler.Graphics.Android;

/// <summary>
/// Renderer behavior knobs, mirroring <c>LinuxOpenGlRendererOptions</c>.
/// </summary>
/// <param name="TryCreateEglContext">
/// Attempt EGL/GLES presentation. When false the surface keeps the last CPU-rendered frame and
/// presents nothing, which is what the offscreen and test paths want.
/// </param>
/// <param name="AllowCpuFallbackWhenOpenGlUnavailable">
/// Fall back to holding the CPU frame when a context cannot be created or a present fails. A window
/// first tries again in a new context, and once more with every frame that follows. Turning this off
/// makes those conditions throw, which is the right choice for a host that would rather fail loudly
/// than show a stale frame.
/// </param>
/// <param name="EnableGpuReadbackForRenderToImage">
/// Send the picture of <see cref="IBroilerRenderer.RenderToImage"/> through the GPU and read it back,
/// and read a surface's frame from there too. The pixels are the same as the CPU has already, so this
/// is a check that presentation works, and it starts OpenGL ES for every picture.
/// </param>
/// <param name="PreferRgbaWindowFormat">
/// Ask the native window for an RGBA_8888 buffer geometry. Leave it on unless the host has already
/// configured the surface format itself.
/// </param>
public sealed record AndroidOpenGlEsRendererOptions(
    bool TryCreateEglContext = true,
    bool AllowCpuFallbackWhenOpenGlUnavailable = true,
    bool EnableGpuReadbackForRenderToImage = false,
    bool PreferRgbaWindowFormat = true)
{
    public static AndroidOpenGlEsRendererOptions Default { get; } = new();
}
