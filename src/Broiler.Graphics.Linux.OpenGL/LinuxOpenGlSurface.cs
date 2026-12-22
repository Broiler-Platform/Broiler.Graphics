using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using System;

namespace Broiler.Graphics.Linux.OpenGL;

public sealed class LinuxOpenGlSurface : ILinuxOpenGlPresentSurface
{
    private readonly LinuxOpenGlRendererOptions _options;
    private BSurfaceDescriptor _descriptor;
    private LinuxOpenGlCpuPresentSession? _session;
    private readonly BCpuFrameBuffer _cpuFrame = new();

    private string _diagnostic = "OpenGL presentation has not been initialized.";
    private bool _disposed;

    internal LinuxOpenGlSurface(BSurfaceDescriptor descriptor, LinuxOpenGlRendererOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _descriptor = descriptor.Validated();
        TryCreateSession();
    }

    BCpuFrameBuffer ICpuRenderSurface.CpuFrame
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _cpuFrame;
        }
    }

    public BSize Size => _descriptor.Size;

    public double DpiScale => _descriptor.DpiScale;

    public BSurfaceDescriptor Descriptor => _descriptor;

    public bool IsGpuBacked => _session is not null;

    public string Diagnostic => _diagnostic;

    public LinuxOpenGlDriverInfo? DriverInfo => _session?.DriverInfo;

    public bool TryReplayNative(BRenderList renderList, BFrameContext frameContext, bool vsync, out string diagnostic)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(renderList);

        diagnostic = string.Empty;
        if (!_options.EnableNativeCommandReplay)
        {
            diagnostic = "OpenGL native command replay is disabled by renderer options.";
            return false;
        }

        if (_session is null)
        {
            diagnostic = "OpenGL native command replay requires an active EGL/OpenGL session.";
            return false;
        }

        if (!LinuxOpenGlNativeReplay.TryCreatePlan(renderList, _descriptor, frameContext, out LinuxOpenGlNativeReplayPlan? plan, out diagnostic))
            return false;

        try
        {
            _session.ReplayNative(plan, _descriptor.PixelWidth, _descriptor.PixelHeight, vsync);
            _cpuFrame.Forget();
            _diagnostic = "Presented through OpenGL native command replay. " + diagnostic + " " + _session.DriverInfo.ToDiagnosticString();
            return true;
        }
        catch (Exception exception) when (_options.AllowCpuFallbackWhenOpenGlUnavailable)
        {
            diagnostic = "OpenGL native command replay failed; using CPU-present fallback. " + exception.Message;
            _diagnostic = diagnostic;
            DropSession();
            return false;
        }
    }

    public void Resize(BSize size, double dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _descriptor = (_descriptor with { Size = size, DpiScale = dpiScale }).Validated();
        _cpuFrame.Forget();
        TryCreateSession();
    }

    public void Present(BBitmap bitmap, bool vsync)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(bitmap);

        _cpuFrame.Keep(bitmap);

        if (_session is null)
            return;

        try
        {
            _session.Present(bitmap, _descriptor.PixelWidth, _descriptor.PixelHeight, vsync);
            _diagnostic = "Presented through EGL/OpenGL. " + _session.DriverInfo.ToDiagnosticString();
        }
        catch (Exception exception) when (_options.AllowCpuFallbackWhenOpenGlUnavailable)
        {
            _diagnostic = "OpenGL present failed; using CPU-present fallback. " + exception.Message;
            DropSession();
        }
    }

    public BBitmap ReadToBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // A frame that the GPU drew itself is only there.
        if (_session is { HasFrame: true } && (_options.EnableGpuReadbackForRenderToImage || !_cpuFrame.HasFrame))
        {
            try
            {
                return _session.ReadToBitmap();
            }
            catch (Exception exception) when (_options.AllowCpuFallbackWhenOpenGlUnavailable && _cpuFrame.HasFrame)
            {
                _diagnostic = "OpenGL readback failed; returning CPU-present fallback. " + exception.Message;
            }
        }

        return _cpuFrame.CopyFrame() ?? new BBitmap(_descriptor.PixelWidth, _descriptor.PixelHeight);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cpuFrame.Dispose();
        _session?.Dispose();
    }

    private void TryCreateSession()
    {
        DropSession();
        if (!_options.TryCreateEglContext)
        {
            _diagnostic = "EGL/OpenGL context creation is disabled by renderer options.";
            return;
        }

        if (!OperatingSystem.IsLinux())
        {
            _diagnostic = "EGL/OpenGL presentation requires Linux; using CPU-present fallback.";
            if (!_options.AllowCpuFallbackWhenOpenGlUnavailable)
                throw new PlatformNotSupportedException(_diagnostic);

            return;
        }

        if (LinuxOpenGlCpuPresentSession.TryCreateOffscreen(out LinuxOpenGlCpuPresentSession? session, out string diagnostic))
        {
            _session = session;
            _diagnostic = diagnostic;
            return;
        }

        _diagnostic = diagnostic;
        if (!_options.AllowCpuFallbackWhenOpenGlUnavailable)
            throw new LinuxOpenGlException(diagnostic);
    }

    private void DropSession()
    {
        _session?.Dispose();
        _session = null;
    }
}
