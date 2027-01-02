using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.Linux.OpenGL;

public sealed class LinuxOpenGlRenderer : IBroilerRenderer
{
    private readonly BImageRenderer _cpuRenderer = new();
    private readonly LinuxOpenGlRendererOptions _options;
    private bool _disposed;

    public LinuxOpenGlRenderer()
        : this(LinuxOpenGlRendererOptions.Default)
    {
    }

    public LinuxOpenGlRenderer(LinuxOpenGlRendererOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public static IReadOnlyList<LinuxNativeLibraryStatus> CheckDependencies() =>
        LinuxNativeLibraryProbe.Check(
        [
            LinuxGraphicsDependencies.Egl,
            LinuxGraphicsDependencies.OpenGl,
            LinuxGraphicsDependencies.WaylandClient,
            LinuxGraphicsDependencies.Xcb,
            LinuxGraphicsDependencies.X11,
        ]);

    public IBroilerSurface CreateSurface(BSurfaceDescriptor descriptor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new LinuxOpenGlSurface(descriptor, _options);
    }

    public LinuxOpenGlX11WindowSurface CreateX11WindowSurface(
        BSurfaceDescriptor descriptor,
        string title = "Broiler.Graphics OpenGL")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new LinuxOpenGlX11WindowSurface(descriptor, _options, title);
    }

    public BImageHandle CreateImage(ReadOnlySpan<byte> encodedImage)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _cpuRenderer.CreateImage(encodedImage);
    }

    public BImageHandle CreateImage(BPixelBuffer pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _cpuRenderer.CreateImage(pixels);
    }

    public BImageHandle CreateImage(ILiveSurface surface)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _cpuRenderer.CreateImage(surface);
    }

    public void ReleaseImage(BImageHandle image)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _cpuRenderer.ReleaseImage(image);
    }

    public void Render(IBroilerSurface surface, BRenderList renderList, BFrameContext frameContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(renderList);

        if (surface is not ILinuxOpenGlPresentSurface openGlSurface)
            throw new ArgumentException("Surface was not created by this renderer.", nameof(surface));

        renderList.Validate();
        if (openGlSurface.TryReplayNative(renderList, frameContext, frameContext.Options.VSync, out _))
            return;

        BBitmap frame = openGlSurface.CpuFrame.Render(_cpuRenderer, openGlSurface.Descriptor, renderList, frameContext);
        openGlSurface.Present(frame, frameContext.Options.VSync);
    }

    public BBitmap RenderToImage(BRenderList renderList, BSurfaceDescriptor descriptor, BFrameContext frameContext)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(renderList);

        // The CPU renderer draws the same picture, unless the host wants to see OpenGL work, or fail.
        if (!_options.EnableGpuReadbackForRenderToImage && _options.AllowCpuFallbackWhenOpenGlUnavailable)
            return _cpuRenderer.RenderToImage(renderList, descriptor, frameContext);

        using LinuxOpenGlSurface surface = new(descriptor, _options);
        Render(surface, renderList, frameContext);
        return surface.ReadToBitmap();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cpuRenderer.Dispose();
    }
}
