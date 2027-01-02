using Broiler.Graphics.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// A live surface as an image of <see cref="BImageRenderer"/>. Several threads can draw it at once. Each draws the picture that was
/// the newest one when it asked, and that picture stays as it is until the thread is done.
/// </summary>
internal sealed class BLiveImage(ILiveSurface surface)
{
    private readonly Lock _gate = new();
    private readonly BSurfaceReader _reader = new(surface);
    private Picture? _newest;

    /// <summary>One that nobody draws any more. Its memory does for the next picture.</summary>
    private Picture? _spare;

    public int Width => _reader.Width;

    public int Height => _reader.Height;

    /// <inheritdoc cref="BSurfaceReader.DoesFor"/>
    public bool DoesFor(ILiveSurface other) => _reader.DoesFor(other);

    /// <summary>The newest picture, or null if there is nothing to show. It has to come back with <see cref="Return"/>.</summary>
    public Picture? Borrow()
    {
        lock (_gate)
        {
            if (_reader.HasChanged)
            {
                Picture next = _newest is { Readers: 0 } ? _newest : _spare ?? new Picture(new BBitmap(Width, Height));
                if (_reader.TryRead(MemoryMarshal.AsBytes(next.Pixels.Pixels(0, Width * Height)), out bool isPremultiplied))
                {
                    next.IsPremultiplied = isPremultiplied;
                    (_newest, _spare) = (next, null);
                }
                else if (next != _newest)
                {
                    _spare = next;
                }
            }

            if (!_reader.HasPicture || _newest is null)
                return null;

            _newest.Readers++;
            return _newest;
        }
    }

    public void Return(Picture picture)
    {
        lock (_gate)
        {
            picture.Readers--;
            if (picture.Readers == 0 && picture != _newest)
                _spare = picture;
        }
    }

    public sealed class Picture(BBitmap pixels)
    {
        public BBitmap Pixels { get; } = pixels;

        /// <summary>Whether the colours are multiplied with their alpha.</summary>
        public bool IsPremultiplied { get; set; }

        /// <summary>How many are drawing it now.</summary>
        public int Readers { get; set; }
    }
}
