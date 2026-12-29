using static Broiler.Native.Windows.Direct2D.Direct2DOffscreenSurfaceApi;
using System;
using System.Runtime.InteropServices;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Native.Windows.Direct2D;

namespace Broiler.Graphics.Windows;

internal sealed class Direct2DOffscreenSurface : IDirect2DSurface
{

    private readonly ComPtr _d2dContext = new();
    private readonly ComPtr _targetBitmap = new();

    private BSurfaceDescriptor _descriptor;
    private bool _disposed;

    internal Direct2DOffscreenSurface(Direct2DDevice device, BSurfaceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(device);
        _descriptor = descriptor.Validated();

        try
        {
            _d2dContext.Attach(Direct2DTarget.CreateDeviceContext(device));
            CreateTargetBitmap();
        }
        catch
        {
            ReleaseNativeResources();
            throw;
        }
    }

    public BSize Size => _descriptor.Size;

    public double DpiScale => _descriptor.DpiScale;

    public IntPtr Context => _d2dContext.Pointer;

    public void Resize(BSize size, double dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _descriptor = (_descriptor with { Size = size, DpiScale = dpiScale }).Validated();
        ReleaseTargetBitmap();
        CreateTargetBitmap();
    }

    public void Present(bool vsync)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public BBitmap ReadToBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using ComPtr readback = CreateBitmap(
            D2DNative.D2D1_BITMAP_OPTIONS.CPU_READ | D2DNative.D2D1_BITMAP_OPTIONS.CANNOT_DRAW);

        CopyFromBitmapProc copyFromBitmap =
            ComVtable.Method<CopyFromBitmapProc>(readback.Pointer, D2DNative.VtblBitmapCopyFromBitmap);
        int hr = copyFromBitmap(readback.Pointer, IntPtr.Zero, _targetBitmap.Pointer, IntPtr.Zero);
        NativeMethods.ThrowIfFailed(hr, "ID2D1Bitmap::CopyFromBitmap");

        MapProc map = ComVtable.Method<MapProc>(readback.Pointer, D2DNative.VtblBitmap1Map);
        UnmapProc unmap = ComVtable.Method<UnmapProc>(readback.Pointer, D2DNative.VtblBitmap1Unmap);

        hr = map(readback.Pointer, D2DNative.D2D1_MAP_OPTIONS.READ, out D2DNative.D2D1_MAPPED_RECT mapped);
        NativeMethods.ThrowIfFailed(hr, "ID2D1Bitmap1::Map");

        try
        {
            return CopyMappedPixels(mapped);
        }
        finally
        {
            NativeMethods.ThrowIfFailed(unmap(readback.Pointer), "ID2D1Bitmap1::Unmap");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ReleaseNativeResources();
    }

    private void CreateTargetBitmap()
    {
        using ComPtr bitmap = CreateBitmap(D2DNative.D2D1_BITMAP_OPTIONS.TARGET);
        _targetBitmap.Attach(bitmap.Pointer);
        bitmap.AddRef();

        Direct2DTarget.SetDpi(_d2dContext.Pointer, _descriptor.DpiScale);
        Direct2DTarget.SetTarget(_d2dContext.Pointer, _targetBitmap.Pointer);
    }

    private ComPtr CreateBitmap(D2DNative.D2D1_BITMAP_OPTIONS options)
    {
        CreateBitmap1Proc createBitmap =
            ComVtable.Method<CreateBitmap1Proc>(_d2dContext.Pointer, D2DNative.VtblCreateBitmap1);

        var size = new D2DNative.D2D1_SIZE_U { Width = (uint)_descriptor.PixelWidth, Height = (uint)_descriptor.PixelHeight };
        D2DNative.D2D1_BITMAP_PROPERTIES1 properties = Direct2DTarget.BitmapProperties(_descriptor, options);

        int hr = createBitmap(_d2dContext.Pointer, size, IntPtr.Zero, 0, ref properties, out IntPtr bitmap);
        NativeMethods.ThrowIfFailed(hr, "ID2D1DeviceContext::CreateBitmap");
        return new ComPtr(bitmap);
    }

    private BBitmap CopyMappedPixels(D2DNative.D2D1_MAPPED_RECT mapped)
    {
        int width = _descriptor.PixelWidth;
        int height = _descriptor.PixelHeight;
        int rowBytes = checked(width * BPixelBuffer.BytesPerPixel);
        byte[] row = new byte[rowBytes];
        byte[] rgba = new byte[checked(rowBytes * height)];

        for (int y = 0; y < height; y++)
        {
            Marshal.Copy(IntPtr.Add(mapped.Bits, checked((int)(y * mapped.Pitch))), row, 0, rowBytes);
            int dst = y * rowBytes;

            for (int src = 0; src < rowBytes; src += 4)
            {
                byte a = row[src + 3];
                if (_descriptor.PixelFormat == BPixelFormat.Bgra8)
                {
                    rgba[dst++] = Unpremultiply(row[src + 2], a);
                    rgba[dst++] = Unpremultiply(row[src + 1], a);
                    rgba[dst++] = Unpremultiply(row[src], a);
                }
                else
                {
                    rgba[dst++] = Unpremultiply(row[src], a);
                    rgba[dst++] = Unpremultiply(row[src + 1], a);
                    rgba[dst++] = Unpremultiply(row[src + 2], a);
                }

                rgba[dst++] = a;
            }
        }

        return new BBitmap(width, height, rgba, takeOwnership: true);
    }

    private void ReleaseNativeResources()
    {
        ReleaseTargetBitmap();
        _d2dContext.Dispose();
    }

    private void ReleaseTargetBitmap()
    {
        if (!_d2dContext.IsNull)
            Direct2DTarget.SetTarget(_d2dContext.Pointer, IntPtr.Zero);

        _targetBitmap.Release();
    }

    private static byte Unpremultiply(byte value, byte alpha)
    {
        if (alpha == 0)
            return 0;
        if (alpha == 255)
            return value;

        return (byte)Math.Clamp(((value * 255) + (alpha / 2)) / alpha, 0, 255);
    }
}
