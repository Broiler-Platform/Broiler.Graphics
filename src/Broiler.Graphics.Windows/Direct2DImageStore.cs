using static Broiler.Native.Windows.Direct2D.Direct2DImageStoreApi;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.Resources;
using Broiler.Native.Windows.Direct2D;

namespace Broiler.Graphics.Windows;

/// <summary>
/// Maps <see cref="BImageHandle"/> ids to decoded image data and their lazily-created
/// Direct2D bitmaps. Decoded pixels are kept in the Direct2D-native layout (BGRA,
/// premultiplied alpha) so the GPU upload is a straight memcpy, and let go of after it. The actual
/// <c>ID2D1Bitmap</c> is created on first draw, from whichever device context is
/// available — bitmaps created through an <c>ID2D1DeviceContext</c> are owned by the
/// device and may be drawn by any of its contexts.
/// </summary>
internal sealed class Direct2DImageStore : IDisposable
{
    private readonly Dictionary<ulong, Direct2DImage> _entries = [];
    private bool _disposed;

    /// <summary>Stores decoded pixels and returns a handle that carries the pixel size.</summary>
    public BImageHandle Add(BPixelBuffer pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ObjectDisposedException.ThrowIf(_disposed, this);

        ulong id = BResourceIds.NextImageId();
        _entries[id] = new Direct2DImage(pixels.Width, pixels.Height, ToBgraPremultiplied(pixels));
        return BImageHandle.FromId(id, new BSize(pixels.Width, pixels.Height));
    }

    /// <summary>
    /// Follows a live surface, and returns a handle that carries the size it has now. The handle is not valid if there is nothing to show.
    /// </summary>
    public BImageHandle Add(ILiveSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ObjectDisposedException.ThrowIf(_disposed, this);

        Direct2DLiveImage image = _entries.Values.OfType<Direct2DLiveImage>().FirstOrDefault(it => it.DoesFor(surface)) ?? new Direct2DLiveImage(new BSurfaceReader(surface));
        if (image.Width <= 0 || image.Height <= 0)
            return BImageHandle.Invalid;

        ulong id = BResourceIds.NextImageId();
        _entries[id] = image;
        return BImageHandle.FromId(id, new BSize(image.Width, image.Height));
    }

    /// <summary>Resolves a handle to its stored image, throwing if it is not known here.</summary>
    public Direct2DImage Get(BImageHandle image)
    {
        if (!image.IsValid)
            throw new ArgumentException("The handle does not refer to a valid image resource.", nameof(image));
        if (!_entries.TryGetValue(image.Handle.Id, out Direct2DImage? entry))
            throw new ArgumentException($"Image #{image.Handle.Id} was not created by this renderer.", nameof(image));
        return entry;
    }

    /// <summary>Releases the image's GPU bitmap and forgets it. Returns false if it was unknown.</summary>
    public bool Remove(BImageHandle image)
    {
        if (!image.IsValid || !_entries.Remove(image.Handle.Id, out Direct2DImage? entry))
            return false;

        // The images of one surface share their bitmap.
        if (entry is not Direct2DLiveImage || !_entries.ContainsValue(entry))
            entry.Dispose();
        return true;
    }

    public int Count => _entries.Count;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (Direct2DImage entry in _entries.Values)
            entry.Dispose();
        _entries.Clear();
    }

    /// <summary>
    /// Converts a straight-alpha RGBA buffer into Direct2D's native B8G8R8A8 with
    /// premultiplied alpha (channels scaled by alpha, byte order swapped to BGRA).
    /// </summary>
    internal static byte[] ToBgraPremultiplied(BPixelBuffer pixels)
    {
        byte[] src = pixels.Rgba;
        byte[] dst = new byte[src.Length];
        for (int i = 0; i < src.Length; i += 4)
        {
            int a = src[i + 3];
            dst[i] = (byte)((src[i + 2] * a + 127) / 255);     // B
            dst[i + 1] = (byte)((src[i + 1] * a + 127) / 255); // G
            dst[i + 2] = (byte)((src[i] * a + 127) / 255);     // R
            dst[i + 3] = (byte)a;                              // A
        }
        return dst;
    }
}

/// <summary>One stored image: its size, and its premultiplied BGRA pixels or (once drawn) its D2D bitmap.</summary>
internal class Direct2DImage(int width, int height, byte[]? bgraPremultiplied) : IDisposable
{
    private readonly ComPtr _bitmap = new(); // ID2D1Bitmap, created lazily

    public int Width { get; } = width;
    public int Height { get; } = height;

    /// <summary>
    /// The pixels, until the bitmap has them. Nothing asks for them again: the bitmap lasts as long as
    /// the image, and a lost device takes the renderer with it, and so its images.
    /// </summary>
    public byte[]? BgraPremultiplied { get; private set; } = bgraPremultiplied;

    /// <summary>
    /// Returns the image's <c>ID2D1Bitmap</c>, uploading the pixels through
    /// <paramref name="deviceContext"/> (an <c>ID2D1DeviceContext</c>) on first use.
    /// </summary>
    public IntPtr EnsureBitmap(IntPtr deviceContext)
    {
        if (_bitmap.IsNull)
        {
            Upload(deviceContext, BgraPremultiplied!);
            BgraPremultiplied = null;
        }

        return _bitmap.Pointer;
    }

    /// <summary>The bitmap as it is, or zero.</summary>
    protected IntPtr Bitmap => _bitmap.Pointer;

    /// <summary>The bitmap to draw in a replay, or zero if there is nothing to show.</summary>
    /// <param name="replay">The number of the replay. What belongs to one shows one and the same picture.</param>
    public virtual IntPtr GetBitmap(IntPtr deviceContext, long replay) => EnsureBitmap(deviceContext);

    /// <summary>Makes a bitmap of pixels, in place of the one that was there.</summary>
    protected void Upload(IntPtr deviceContext, byte[] bgraPremultiplied)
    {
        if (deviceContext == IntPtr.Zero)
            throw new InvalidOperationException("No Direct2D device context is available to upload the image.");

        CreateBitmapProc createBitmap = ComVtable.Method<CreateBitmapProc>(deviceContext, D2DNative.VtblCreateBitmap);

        var size = new D2DNative.D2D1_SIZE_U { Width = (uint)Width, Height = (uint)Height };
        var properties = new D2DNative.D2D1_BITMAP_PROPERTIES
        {
            PixelFormat = new D2DNative.D2D1_PIXEL_FORMAT
            {
                Format = DxgiNative.DXGI_FORMAT.B8G8R8A8_UNORM,
                AlphaMode = D2DNative.D2D1_ALPHA_MODE.PREMULTIPLIED,
            },
            DpiX = 96f,
            DpiY = 96f,
        };

        // Pin the pixels only for the call: CreateBitmap copies the source into device memory, so the
        // managed buffer need not stay fixed afterwards.
        GCHandle pin = GCHandle.Alloc(bgraPremultiplied, GCHandleType.Pinned);
        try
        {
            int hr = createBitmap(
                deviceContext, size, pin.AddrOfPinnedObject(), (uint)(Width * 4),
                ref properties, out IntPtr bitmap);
            NativeMethods.ThrowIfFailed(hr, "ID2D1DeviceContext::CreateBitmap");
            _bitmap.Attach(bitmap);
        }
        finally
        {
            pin.Free();
        }
    }

    public void Dispose() => _bitmap.Dispose();
}

/// <summary>An image whose pixels come from a live surface, each time that has new ones.</summary>
internal sealed class Direct2DLiveImage(BSurfaceReader reader) : Direct2DImage(reader.Width, reader.Height, null)
{
    private byte[]? _pixels;
    private long _replay = -1;
    private IntPtr _shown;

    /// <inheritdoc cref="BSurfaceReader.DoesFor"/>
    public bool DoesFor(ILiveSurface other) => reader.DoesFor(other);

    /// <inheritdoc/>
    /// <remarks>
    /// Within a replay, the bitmap is never replaced. Direct2D carries out its commands later, and they refer to it.
    /// </remarks>
    public override IntPtr GetBitmap(IntPtr deviceContext, long replay)
    {
        if (replay == _replay)
            return _shown;

        _replay = replay;
        if (reader.HasChanged)
        {
            _pixels ??= new byte[Width * Height * BPixelBuffer.BytesPerPixel];
            if (reader.TryRead(_pixels, out bool isPremultiplied))
            {
                if (!isPremultiplied)
                    BAlpha.Multiply(_pixels);
                SwapRedAndBlue(_pixels);
                Upload(deviceContext, _pixels);
            }
        }

        return _shown = reader.HasPicture ? Bitmap : IntPtr.Zero;
    }

    internal static void SwapRedAndBlue(Span<byte> pixels)
    {
        for (int i = 0; i < pixels.Length; i += BPixelBuffer.BytesPerPixel)
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
    }
}
