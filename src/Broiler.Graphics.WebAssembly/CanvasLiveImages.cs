using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebAssembly;

/// <summary>
/// Hands the pixels of live surfaces to the browser, each time that a frame draws one and it has a new picture.
/// </summary>
/// <remarks>
/// The browser takes straight alpha only. So a colour that is brighter than its alpha allows loses that here, while all
/// other renderers add its light to what is below it.
/// </remarks>
/// <param name="upload">Takes the id of an image, its size and its pixels. It replaces what the image showed before.</param>
/// <param name="release">Takes the id of an image that has nothing to show any more.</param>
internal sealed class CanvasLiveImages(Action<ulong, int, int, byte[]> upload, Action<ulong> release)
{
    private readonly Dictionary<ulong, LiveImage> _images = [];

    public void Add(BImageHandle image, ILiveSurface surface) => _images.Add(image.Handle.Id, new LiveImage(new BSurfaceReader(surface)));

    public bool Remove(BImageHandle image)
    {
        if (!_images.Remove(image.Handle.Id, out LiveImage? removed))
            return false;

        if (removed.IsUploaded)
            release(image.Handle.Id);
        return true;
    }

    /// <summary>Brings the images up to date that a frame draws.</summary>
    public void Update(BRenderList renderList)
    {
        if (_images.Count == 0)
            return;

        HashSet<ulong> done = [];
        foreach (BRenderCommand command in renderList.Commands)
        {
            if (command is BRenderCommand.DrawImage { Image.Handle.Id: var id } && _images.TryGetValue(id, out LiveImage? image) && done.Add(id))
                Update(id, image);
        }
    }

    private void Update(ulong id, LiveImage image)
    {
        BSurfaceReader reader = image.Reader;
        if (!reader.HasChanged)
            return;

        image.Pixels ??= new byte[checked(reader.Width * reader.Height * BPixelBuffer.BytesPerPixel)];
        if (reader.TryRead(image.Pixels, out bool isPremultiplied))
        {
            if (isPremultiplied)
                BAlpha.Divide(image.Pixels);
            upload(id, reader.Width, reader.Height, image.Pixels);
            image.IsUploaded = true;
        }
        else if (!reader.HasPicture && image.IsUploaded)
        {
            release(id);
            image.IsUploaded = false;
        }
    }

    private sealed class LiveImage(BSurfaceReader reader)
    {
        public BSurfaceReader Reader { get; } = reader;

        public byte[]? Pixels { get; set; }

        /// <summary>Whether the browser has a picture of it.</summary>
        public bool IsUploaded { get; set; }
    }
}
