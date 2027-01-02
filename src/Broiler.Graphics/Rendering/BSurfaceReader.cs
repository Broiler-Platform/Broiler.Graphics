using Broiler.Graphics.Imaging;
using System;

namespace Broiler.Graphics.Rendering;

/// <summary>Reads the pictures of a live surface for somebody who keeps the last one.</summary>
internal sealed class BSurfaceReader(ILiveSurface surface)
{
    private long? _version;

    public ILiveSurface Surface { get; } = surface;

    /// <summary>The size that the surface had at the beginning. Pictures of another one are left out.</summary>
    public int Width { get; } = surface.PixelWidth;

    public int Height { get; } = surface.PixelHeight;

    /// <summary>Whether there is another picture than the one that was read last, or none any more.</summary>
    public bool HasChanged => Surface.ContentVersion != _version;

    /// <summary>Whether what was read last is still to be shown.</summary>
    public bool HasPicture { get; private set; }

    /// <summary>
    /// Whether this does for a new image of a surface, too. The new one then has the last picture at once. The surface need not have
    /// it any more: a page can have begun to draw the next one.
    /// </summary>
    public bool DoesFor(ILiveSurface other) => Surface == other && (Width, Height) == (other.PixelWidth, other.PixelHeight);

    /// <summary>
    /// Reads the newest picture, the top row first. If the answer is false, nothing was written: there is no picture of this size
    /// now, or nobody can have it for a moment.
    /// </summary>
    /// <param name="isPremultiplied">Whether the colours are multiplied with their alpha.</param>
    public bool TryRead(Span<byte> rgba, out bool isPremultiplied)
    {
        // First the version: if yet another picture comes meanwhile, it has moved again.
        long version = Surface.ContentVersion;
        BSurfaceAlpha alpha = Surface.Alpha;
        isPremultiplied = alpha == BSurfaceAlpha.Premultiplied;
        if (Surface.PixelWidth == 0 || Surface.PixelHeight == 0)
        {
            (_version, HasPicture) = (version, false);
            return false;
        }

        if (!Surface.TryCopyFrame(Width, Height, rgba, Width * BPixelBuffer.BytesPerPixel))
            return false;

        if (alpha == BSurfaceAlpha.Opaque)
            BAlpha.MakeOpaque(rgba);
        (_version, HasPicture) = (version, true);
        return true;
    }
}
