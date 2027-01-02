using Broiler.Graphics.Imaging;
using System;
using System.Threading;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// A picture that keeps changing, such as that of a canvas or a video. A document only has to know which one
/// it is. Whoever paints asks for the pixels when there are new ones, and the document stays as it is.
/// </summary>
public interface ILiveSurface
{
    /// <summary>A number that no other surface in this process has. <see cref="NewId"/> gives one.</summary>
    ulong Id { get; }

    /// <summary>
    /// The width of the picture. It can change with each new picture, and it is 0 if there is nothing to show.
    /// </summary>
    int PixelWidth { get; }

    /// <summary>The height of the picture.</summary>
    int PixelHeight { get; }

    /// <summary>
    /// Moves when there is a new picture to show. As long as it stays the same, what was copied last is still
    /// right. To be read before the copy: if yet another picture comes in between, it has moved again.
    /// </summary>
    long ContentVersion { get; }

    /// <summary>What the alpha of the pixels means.</summary>
    BSurfaceAlpha Alpha { get; }

    /// <summary>Copies the picture, the top row first, with red, green, blue and alpha as one byte each.</summary>
    /// <param name="width">The width that the painter has room for: <see cref="PixelWidth"/> a moment ago.</param>
    /// <param name="height">The same for the height.</param>
    /// <param name="rgba">Where the pixels go.</param>
    /// <param name="stride">How many bytes lie between the beginnings of two rows. A multiple of 4.</param>
    /// <returns>
    /// False if there is no picture of this size now. The size may have changed since the painter has asked for it,
    /// or a script is still drawing on another thread. Then nothing was written. What the painter already has stays
    /// right, and it can ask again later.
    /// </returns>
    /// <exception cref="ArgumentException">Rows of this size do not fit.</exception>
    bool TryCopyFrame(int width, int height, Span<byte> rgba, int stride);

    /// <summary>
    /// The picture of now, as a bitmap of its own that no longer changes. Null if there is none, or if nobody can have it for
    /// a moment.
    /// </summary>
    BBitmap? TakePicture()
    {
        var reader = new BSurfaceReader(this);
        if (reader.Width <= 0 || reader.Height <= 0)
            return null;

        var rgba = new byte[checked(reader.Width * reader.Height * BPixelBuffer.BytesPerPixel)];
        if (!reader.TryRead(rgba, out bool isPremultiplied))
            return null;

        if (isPremultiplied)
            BAlpha.Divide(rgba);
        return new BBitmap(reader.Width, reader.Height, rgba, takeOwnership: true);
    }

    /// <summary>A number for a new surface.</summary>
    static ulong NewId() => Interlocked.Increment(ref s_lastId);

    private static ulong s_lastId;
}

/// <summary>What the alpha of a picture means for whoever puts it on top of something else.</summary>
public enum BSurfaceAlpha
{
    /// <summary>Nothing shines through, whatever the alpha is.</summary>
    Opaque,

    /// <summary>The colours are already multiplied with it.</summary>
    Premultiplied,

    /// <summary>The colours are not multiplied with it, as in a <see cref="Imaging.BBitmap"/>.</summary>
    Straight,
}
