using System;
using System.IO;
using System.Runtime.InteropServices;
using Broiler.Graphics.Color;
using Broiler.Graphics.Rendering;
using Broiler.Media.Image;

namespace Broiler.Graphics.Imaging;

/// <summary>
/// A dependency-free RGBA bitmap owned by Broiler.Graphics.
/// </summary>
public sealed class BBitmap : IDisposable
{
    private readonly byte[] _rgba;
    private bool _disposed;

    public BBitmap(int width, int height) : this(width, height, new byte[checked(width * height * BPixelBuffer.BytesPerPixel)], takeOwnership: true) { }

    public BBitmap(BPixelBuffer pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);

        Width = pixels.Width;
        Height = pixels.Height;
        _rgba = pixels.Rgba;
    }

    public BBitmap(int width, int height, byte[] rgba, bool takeOwnership = false)
    {
        ValidateDimensions(width, height);
        ArgumentNullException.ThrowIfNull(rgba);

        long expected = (long)width * height * BPixelBuffer.BytesPerPixel;
        if (rgba.Length != expected)
            throw new ArgumentException(
                $"Pixel buffer length {rgba.Length} does not match {width}x{height}x{BPixelBuffer.BytesPerPixel} = {expected}.", nameof(rgba));

        Width = width;
        Height = height;
        _rgba = takeOwnership ? rgba : (byte[])rgba.Clone();
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlySpan<byte> Rgba => _rgba;

    public BColor GetPixel(int x, int y)
    {
        ThrowIfDisposed();
        ValidatePixelCoordinates(x, y);

        int index = GetPixelIndex(x, y);
        return new BColor(_rgba[index], _rgba[index + 1], _rgba[index + 2], _rgba[index + 3]);
    }

    public void SetPixel(int x, int y, BColor color)
    {
        ThrowIfDisposed();
        ValidatePixelCoordinates(x, y);

        int index = GetPixelIndex(x, y);
        _rgba[index] = color.R;
        _rgba[index + 1] = color.G;
        _rgba[index + 2] = color.B;
        _rgba[index + 3] = color.A;
    }

    public void Clear(BColor color)
    {
        ThrowIfDisposed();
        ErasePixels(color);
    }

    public BCanvas OpenCanvas()
    {
        ThrowIfDisposed();
        return new BCanvas(this);
    }

    public BPixelBuffer ToPixelBuffer(bool copy = true)
    {
        ThrowIfDisposed();
        return new BPixelBuffer(Width, Height, copy ? (byte[])_rgba.Clone() : _rgba);
    }

    public byte[] CopyRgba()
    {
        ThrowIfDisposed();
        return (byte[])_rgba.Clone();
    }

    public BBitmap Copy()
    {
        ThrowIfDisposed();
        return new BBitmap(Width, Height, _rgba);
    }

    /// <summary>Holds the pixels in place for native code to read, until the caller frees the handle.</summary>
    internal GCHandle Pin()
    {
        ThrowIfDisposed();
        return GCHandle.Alloc(_rgba, GCHandleType.Pinned);
    }

    /// <summary>Updates a retained frame without reallocating an unchanged-size buffer.</summary>
    internal void CopyTo(ref BBitmap? destination)
    {
        ThrowIfDisposed();
        if (destination is null || destination._disposed || destination.Width != Width || destination.Height != Height)
        {
            BBitmap replacement = Copy();
            destination?.Dispose();
            destination = replacement;
        }
        else
        {
            _rgba.AsSpan().CopyTo(destination._rgba);
        }
    }

    public BBitmap ResizeNearest(int width, int height)
    {
        ThrowIfDisposed();
        ValidateDimensions(width, height);

        if (width == Width && height == Height)
            return Copy();

        var resized = new BBitmap(width, height);
        for (int y = 0; y < height; y++)
        {
            int srcY = Math.Min(Height - 1, (int)((long)y * Height / height));
            ReadOnlySpan<BRgba> source = Row(srcY);
            Span<BRgba> target = resized.Row(y);
            for (int x = 0; x < target.Length; x++)
                target[x] = source[Math.Min(Width - 1, (int)((long)x * Width / width))];
        }

        return resized;
    }

    public byte[] Encode(ImageEncodeFormat format = ImageEncodeFormat.Png, int quality = 100)
    {
        ThrowIfDisposed();
        return MediaImageBridge.Encode(ToPixelBuffer(copy: false), format, quality);
    }

    public void Save(string filePath, ImageEncodeFormat format = ImageEncodeFormat.Png, int quality = 100)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrEmpty(filePath);

        File.WriteAllBytes(filePath, Encode(format, quality));
    }

    public static BBitmap Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new BBitmap(MediaImageBridge.DecodeInPlace(data));
    }

    public static BBitmap Decode(ReadOnlySpan<byte> data) => new BBitmap(MediaImageBridge.Decode(data));

    public static BBitmap Decode(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // A stream in memory is read from its beginning, wherever it is; any other from where it is.
        if (stream is not MemoryStream memory)
        {
            memory = new MemoryStream(stream.CanSeek ? (int)Math.Clamp(stream.Length - stream.Position, 0, Array.MaxLength) : 0);
            stream.CopyTo(memory);
        }

        return new BBitmap(MediaImageBridge.DecodeInPlace(memory.TryGetBuffer(out ArraySegment<byte> data) ? data : memory.ToArray()));
    }

    public static BBitmap Decode(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Decode(File.ReadAllBytes(path));
    }

    public void Dispose() => _disposed = true;

    /// <summary>
    /// Whether pixels of this bitmap may be written from several threads at once, given each
    /// thread writes its own pixels. Gates the rasterizer's band parallelism (multithreading
    /// roadmap item #3).
    /// </summary>
    /// <remarks>
    /// <b>Unconditionally true here, and the constant is the interesting part.</b> A write reaches
    /// exactly one place — <see cref="_rgba"/>, a <c>byte[]</c>, whose distinct elements tolerate
    /// concurrent writes by construction. The sibling rasterizer in <c>Broiler.HTML.Image</c> has
    /// the same member and it is <em>not</em> constant there: that bitmap also mirrors each write
    /// into a compat surface, which carries a platform bitmap's threading rules once it has
    /// materialized one. This copy has no such mirror, so there is nothing for the answer to
    /// depend on. It is a property rather than an inlined <c>true</c> at the call site so that the
    /// day a platform-backed surface does land here, the gate is already the thing to change —
    /// and so the two rasterizers still read alike when they are unified.
    /// </remarks>
    internal static bool SupportsConcurrentPixelWrites => true;

    internal void ErasePixels(BColor color) => MemoryMarshal.Cast<byte, BRgba>(_rgba.AsSpan()).Fill(color);

    /// <summary>The pixels of one row, to read and to write; the rasterizer's way in.</summary>
    internal Span<BRgba> Row(int y) => Pixels(y * Width, Width);

    /// <summary>Some pixels, counted row by row from the top left.</summary>
    internal Span<BRgba> Pixels(int start, int count)
    {
        ThrowIfDisposed();
        return MemoryMarshal.Cast<byte, BRgba>(_rgba.AsSpan(start * BPixelBuffer.BytesPerPixel, count * BPixelBuffer.BytesPerPixel));
    }

    private int GetPixelIndex(int x, int y) => checked(((y * Width) + x) * BPixelBuffer.BytesPerPixel);

    private void ValidatePixelCoordinates(int x, int y)
    {
        if ((uint)x >= (uint)Width)
            throw new ArgumentOutOfRangeException(nameof(x));

        if ((uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(y));
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static void ValidateDimensions(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
    }
}
