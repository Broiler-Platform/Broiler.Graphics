using Broiler.Graphics.Rendering;

namespace Broiler.Graphics.Linux.OpenGL;

/// <summary>Renderer behavior knobs.</summary>
/// <param name="TryCreateEglContext">
/// Attempt EGL/OpenGL presentation for offscreen surfaces. When false they keep the last CPU-rendered
/// frame and present nothing.
/// </param>
/// <param name="AllowCpuFallbackWhenOpenGlUnavailable">
/// Fall back to the CPU frame when a context cannot be created or a present fails. Turning this off
/// makes those conditions throw, from <see cref="IBroilerRenderer.RenderToImage"/> too.
/// </param>
/// <param name="EnableGpuReadbackForRenderToImage">
/// Send the picture of <see cref="IBroilerRenderer.RenderToImage"/> through the GPU and read it back,
/// and read a surface's frame from there too. The pixels are the same as the CPU has already, so this
/// is a check that presentation works, and it starts OpenGL for every picture.
/// </param>
/// <param name="EnableNativeCommandReplay">
/// Have the GPU draw a frame from its commands if it can. It can if there is nothing but opaque
/// rectangles in it.
/// </param>
public sealed record LinuxOpenGlRendererOptions(
    bool TryCreateEglContext = true,
    bool AllowCpuFallbackWhenOpenGlUnavailable = true,
    bool EnableGpuReadbackForRenderToImage = false,
    bool EnableNativeCommandReplay = true)
{
    public static LinuxOpenGlRendererOptions Default { get; } = new();
}
