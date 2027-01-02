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
    private int _edits;

    public ulong Id { get; } = ILiveSurface.NewId();

    public int PixelWidth => Volatile.Read(ref _picture)?.Width ?? 0;

    public int PixelHeight => Volatile.Read(ref _picture)?.Height ?? 0;

    public long ContentVersion => Volatile.Read(ref _version);

    public BSurfaceAlpha Alpha { get; } = alpha;

    /// <summary>
    /// Shows another bitmap, or nothing. It is not copied, so whoever goes on to draw into it does that between
    /// <see cref="BeginEdit"/> and <see cref="EndEdit"/>.
    /// </summary>
    public void Show(BBitmap? picture)
    {
        lock (_gate)
        {
            Volatile.Write(ref _picture, picture);
            if (_edits == 0)
                Volatile.Write(ref _version, _version + 1);
        }
    }

    /// <summary>
    /// Says that the bitmap is going to change. Until it is ready, nobody can copy it: painters keep the picture that they have,
    /// and nobody gets to see half of the next one. That can take as long as a script does, and nobody waits for it.
    /// </summary>
    public void BeginEdit()
    {
        lock (_gate)
            _edits++;
    }

    /// <summary>
    /// Says that the bitmap is ready, and then there is a new picture. It can come from another thread than
    /// <see cref="BeginEdit"/>. If there were several of these, the last end counts.
    /// </summary>
    public void EndEdit()
    {
        lock (_gate)
        {
            if (_edits == 0)
                throw new InvalidOperationException("Nobody has begun to change this picture.");
            if (--_edits == 0)
                Volatile.Write(ref _version, _version + 1);
        }
    }

    /// <summary>Changes the bitmap until the answer is disposed of.</summary>
    /// <inheritdoc cref="BeginEdit"/>
    public Editing Edit()
    {
        BeginEdit();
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
            if (_edits > 0 || _picture is null || (width, height) != (_picture.Width, _picture.Height))
                return false;

            int length = (int)rowLength;
            for (int y = 0; y < height; y++)
                _picture.Rgba.Slice(y * length, length).CopyTo(rgba[(y * stride)..]);
            return true;
        }
    }

    /// <summary>A change of the picture that is under way.</summary>
    public readonly ref struct Editing : IDisposable
    {
        private readonly BBitmapSurface? _surface;

        internal Editing(BBitmapSurface surface) => _surface = surface;

        public void Dispose() => _surface?.EndEdit();
    }
}
