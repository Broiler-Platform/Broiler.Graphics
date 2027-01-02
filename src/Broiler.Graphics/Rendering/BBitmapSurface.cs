using Broiler.Graphics.Imaging;
using System;
using System.Threading;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// A live surface whose picture is a bitmap: that of a canvas which is drawn on the CPU, or the frames of a video. Whoever
/// changes the picture and whoever paints it can be on two threads.
/// </summary>
/// <param name="alpha">What the alpha of the bitmaps means.</param>
public sealed class BBitmapSurface(BSurfaceAlpha alpha = BSurfaceAlpha.Straight) : ILiveSurface
{
    private readonly Lock _gate = new();
    private BBitmap? _picture;
    private long _version = 1;

    public ulong Id { get; } = ILiveSurface.NewId();

    public int PixelWidth => Volatile.Read(ref _picture)?.Width ?? 0;

    public int PixelHeight => Volatile.Read(ref _picture)?.Height ?? 0;

    public long ContentVersion => Volatile.Read(ref _version);

    public BSurfaceAlpha Alpha { get; } = alpha;

    /// <summary>
    /// Shows another bitmap, or nothing. It is not copied, so whoever goes on to draw into it does that with <see cref="Edit"/>.
    /// </summary>
    public void Show(BBitmap? picture)
    {
        using (Edit())
            Volatile.Write(ref _picture, picture);
    }

    /// <summary>
    /// Begins to change the bitmap that is shown. Painters wait until the answer is disposed of, and then there is a new picture.
    /// </summary>
    public Editing Edit()
    {
        _gate.Enter();
        return new Editing(this);
    }

    public bool TryCopyFrame(int width, int height, Span<byte> rgba, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        long rowLength = (long)width * BPixelBuffer.BytesPerPixel;
        if (stride < rowLength || stride % BPixelBuffer.BytesPerPixel != 0 || ((height - 1L) * stride) + rowLength > rgba.Length)
            throw new ArgumentException($"{height} rows of {width} pixels do not fit.", nameof(rgba));

        lock (_gate)
        {
            if (_picture is null || (width, height) != (_picture.Width, _picture.Height))
                return false;

            int length = (int)rowLength;
            for (int y = 0; y < height; y++)
                _picture.Rgba.Slice(y * length, length).CopyTo(rgba[(y * stride)..]);
            return true;
        }
    }

    /// <summary>A change of the picture that is under way. Only the thread that has begun it may end it.</summary>
    public readonly ref struct Editing : IDisposable
    {
        private readonly BBitmapSurface? _surface;

        internal Editing(BBitmapSurface surface) => _surface = surface;

        public void Dispose()
        {
            if (_surface is null)
                return;

            Volatile.Write(ref _surface._version, _surface._version + 1);
            _surface._gate.Exit();
        }
    }
}
