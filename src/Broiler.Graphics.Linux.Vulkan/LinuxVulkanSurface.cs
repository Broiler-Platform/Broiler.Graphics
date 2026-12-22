using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using System;

namespace Broiler.Graphics.Linux.Vulkan;

public sealed class LinuxVulkanSurface : ILinuxVulkanPresentSurface, ICpuRenderSurface
{
    private readonly LinuxVulkanRendererOptions _options;
    private BSurfaceDescriptor _descriptor;
    private LinuxVulkanDeviceSession? _session;
    private readonly BCpuFrameBuffer _cpuFrame = new();

    private string _diagnostic = "Vulkan presentation has not been initialized.";
    private bool _disposed;

    internal LinuxVulkanSurface(BSurfaceDescriptor descriptor, LinuxVulkanRendererOptions options)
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

    public bool IsDeviceBacked => _session is not null;

    public string Diagnostic => _diagnostic;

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
            _session.AcknowledgeCpuPresentFrame(bitmap, vsync);
            _diagnostic = "CPU-present frame validated against Vulkan loader/device path. " + _session.Diagnostic;
        }
        catch (Exception exception) when (_options.AllowCpuFallbackWhenVulkanUnavailable)
        {
            _diagnostic = "Vulkan device path failed; using CPU-present fallback. " + exception.Message;
            DropSession();
        }
    }

    public BBitmap ReadToBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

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
        if (!_options.TryCreateVulkanDevice)
        {
            _diagnostic = "Vulkan device creation is disabled by renderer options.";
            return;
        }

        if (!OperatingSystem.IsLinux())
        {
            _diagnostic = "Vulkan loader/device creation requires Linux; using CPU-present fallback.";
            if (!_options.AllowCpuFallbackWhenVulkanUnavailable)
                throw new PlatformNotSupportedException(_diagnostic);

            return;
        }

        if (LinuxVulkanDeviceSession.TryCreate(_options, out LinuxVulkanDeviceSession? session, out string diagnostic))
        {
            _session = session;
            _diagnostic = diagnostic;
            return;
        }

        _diagnostic = diagnostic;
        if (!_options.AllowCpuFallbackWhenVulkanUnavailable)
            throw new LinuxVulkanException(diagnostic);
    }

    private void DropSession()
    {
        _session?.Dispose();
        _session = null;
    }
}
