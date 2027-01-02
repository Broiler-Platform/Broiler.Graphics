using Broiler.Graphics.Imaging;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using System;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// Creates surfaces and replays render lists onto them. A renderer owns a backend device and must be
/// disposed. The interface is fully safe and platform-neutral; implementations live in backends such
/// as <c>Broiler.Graphics.Windows</c>.
/// </summary>
public interface IBroilerRenderer : IDisposable
{
    /// <summary>Creates a new surface from the descriptor. The caller owns and must dispose it.</summary>
    IBroilerSurface CreateSurface(BSurfaceDescriptor descriptor);

    /// <summary>
    /// Decodes encoded image bytes (PNG/JPEG/BMP/GIF/WebP) through Broiler.Media
    /// and uploads them as a backend image resource, returning a handle to use in
    /// <see cref="BRenderCommand.DrawImage"/>.
    /// </summary>
    BImageHandle CreateImage(ReadOnlySpan<byte> encodedImage);

    /// <summary>Uploads an already-decoded pixel buffer as a backend image resource.</summary>
    BImageHandle CreateImage(BPixelBuffer pixels);

    /// <summary>
    /// Creates an image of something that keeps changing, such as a canvas or a video. Each <see cref="Render"/> draws the picture
    /// that the surface has then, so one handle and one render list do for all of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The image has the size that the surface has now. When that changes, a new image is needed, and until then the last picture stays.
    /// </para>
    /// <para>
    /// Whoever replaces a render list creates the images of the new one first, and releases those of the old one afterwards. Then the
    /// last picture goes over to the new list, even if the surface does not have it any more.
    /// </para>
    /// <para>A renderer that does not implement this goes on drawing the picture of now.</para>
    /// </remarks>
    /// <returns>An invalid handle if the surface has nothing to show now.</returns>
    BImageHandle CreateImage(ILiveSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return surface.TakePicture() is { } picture ? CreateImage(picture.ToPixelBuffer(copy: false)) : BImageHandle.Invalid;
    }

    /// <summary>Releases an image that one of the <c>CreateImage</c> methods has created.</summary>
    void ReleaseImage(BImageHandle image);

    /// <summary>
    /// Replays <paramref name="renderList"/> onto <paramref name="surface"/> using
    /// <paramref name="frameContext"/>. Implementations should call
    /// <see cref="BRenderList.Validate"/> before replay. May throw <see cref="BDeviceLostException"/>
    /// if the GPU device was reset.
    /// </summary>
    void Render(IBroilerSurface surface, BRenderList renderList, BFrameContext frameContext);

    /// <summary>
    /// Replays <paramref name="renderList"/> into a backend-owned off-screen surface and returns
    /// the rendered pixels as a straight-alpha RGBA bitmap.
    /// </summary>
    BBitmap RenderToImage(BRenderList renderList, BSurfaceDescriptor descriptor, BFrameContext frameContext);
}
