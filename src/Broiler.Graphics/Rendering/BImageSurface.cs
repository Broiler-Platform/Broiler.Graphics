using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using System;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// In-memory bitmap surface used by <see cref="BImageRenderer"/>.
/// </summary>
public sealed class BImageSurface : IBroilerSurface
{
    private BBitmap _bitmap;
    private BSurfaceDescriptor _descriptor;
    private bool _disposed;

    public BImageSurface(BSurfaceDescriptor descriptor)
    {
        _descriptor = descriptor.Validated();
        _bitmap = new BBitmap(_descriptor.PixelWidth, _descriptor.PixelHeight);
    }

    /// <summary>Uses an explicit backing size supplied by a presentation target.</summary>
    internal BImageSurface(BSurfaceDescriptor descriptor, int pixelWidth, int pixelHeight)
    {
        _descriptor = descriptor.Validated();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);
        _bitmap = new BBitmap(pixelWidth, pixelHeight);
    }

    public BSize Size => _descriptor.Size;

    public double DpiScale => _descriptor.DpiScale;

    public BBitmap Bitmap
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bitmap;
        }
    }

    public void Resize(BSize size, double dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        BSurfaceDescriptor resized = (_descriptor with { Size = size, DpiScale = dpiScale }).Validated();
        var replacement = new BBitmap(resized.PixelWidth, resized.PixelHeight);

        BBitmap previous = _bitmap;
        _bitmap = replacement;
        _descriptor = resized;
        previous.Dispose();
    }

    /// <summary>Transfers the bitmap to its caller and ends this surface's lifetime.</summary>
    internal BBitmap DetachBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _disposed = true;
        return _bitmap;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _bitmap.Dispose();
    }
}
