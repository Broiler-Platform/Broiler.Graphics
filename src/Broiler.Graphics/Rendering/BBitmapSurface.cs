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

    /// <summary>A copy of the last finished picture while the bitmap changes, if painters have come at such a moment before.</summary>
    private BBitmap? _finished;

    /// <summary>Whether the last painter who came got nothing, because the bitmap was changing.</summary>
    private bool _isMissed;

    public ulong Id { get; } = ILiveSurface.NewId();

    public int PixelWidth => Newest?.Width ?? 0;

    public int PixelHeight => Newest?.Height ?? 0;

    public long ContentVersion => Volatile.Read(ref _version);

    public BSurfaceAlpha Alpha { get; } = alpha;

    /// <summary>
    /// A surface that goes on to show what another one shows now, for somebody who paints it when that is gone. If nobody can have
    /// the picture at the moment, it shows nothing.
    /// </summary>
    public static BBitmapSurface CopyOf(ILiveSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        var copy = new BBitmapSurface(surface.Alpha);
        (int width, int height) = (surface.PixelWidth, surface.PixelHeight);
        if (width > 0 && height > 0)
        {
            int stride = checked(width * BPixelBuffer.BytesPerPixel);
            var rgba = new byte[checked(stride * height)];
            if (surface.TryCopyFrame(width, height, rgba, stride))
                copy.Show(new BBitmap(width, height, rgba, takeOwnership: true));
        }

        return copy;
    }

    /// <summary>
    /// Shows another bitmap, or nothing. It is not copied, so whoever goes on to draw into it does that between
    /// <see cref="BeginEdit"/> and <see cref="EndEdit"/>.
    /// </summary>
    public void Show(BBitmap? picture)
    {
        lock (_gate)
        {
            _picture = picture;
            if (_edits == 0)
                Volatile.Write(ref _version, _version + 1);
        }
    }

    /// <summary>
    /// Says that the bitmap is going to change. Until it is ready, nobody can copy it: painters keep the picture that they have,
    /// and nobody gets to see half of the next one. That can take as long as a script does, and nobody waits for it.
    /// </summary>
    /// <remarks>
    /// Who paints for the first time at such a moment has nothing to keep. Once that has happened, the surface copies the last
    /// finished picture before the next change, and gives that to everybody who comes in the middle. A script on another thread
    /// can be drawing at almost any time, and then nobody would ever see its canvas. If scripts and painters take turns, as they
    /// do on one thread, nothing is copied.
    /// </remarks>
    public void BeginEdit()
    {
        lock (_gate)
        {
            if (_edits++ == 0)
                _finished = _isMissed ? CopyPicture(_finished) : null;
        }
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
            bool isChanging = _edits > 0 && _finished is null;
            if (isChanging || _edits == 0)
                _isMissed = isChanging;
            if (isChanging || Newest is not { } picture || (width, height) != (picture.Width, picture.Height))
                return false;

            int length = (int)rowLength;
            for (int y = 0; y < height; y++)
                picture.Rgba.Slice(y * length, length).CopyTo(rgba[(y * stride)..]);
            return true;
        }
    }

    /// <summary>The newest picture that is finished. If there is none to have, the one that is changing: its size is known already.</summary>
    private BBitmap? Newest
    {
        get
        {
            lock (_gate)
                return _edits > 0 ? _finished ?? _picture : _picture;
        }
    }

    /// <param name="room">A bitmap that nobody needs any more, which may do for the copy.</param>
    private BBitmap? CopyPicture(BBitmap? room)
    {
        if (_picture is null)
            return null;

        if (room is null || (room.Width, room.Height) != (_picture.Width, _picture.Height))
            room = new BBitmap(_picture.Width, _picture.Height);
        int count = checked(room.Width * room.Height);
        _picture.Pixels(0, count).CopyTo(room.Pixels(0, count));
        return room;
    }

    /// <summary>A change of the picture that is under way.</summary>
    public readonly ref struct Editing : IDisposable
    {
        private readonly BBitmapSurface? _surface;

        internal Editing(BBitmapSurface surface) => _surface = surface;

        public void Dispose() => _surface?.EndEdit();
    }
}
