using Broiler.Graphics.Imaging;
using System;
using System.Buffers;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// The ways of texels into an image: from the memory of a script, from a buffer, from a picture and from the framebuffer.
public partial class WebGLContext
{
    /// <summary>How the driver takes texels to lie in memory now. It never skips any.</summary>
    private PixelStore _driverUnpack = new();

    private void Upload(uint target, int level, TexelBox box, TexelLayout layout, TexelRows rows, ClientBytes pixels)
    {
        if (box.IsEmpty)
            return;
        if (pixels.Picture is { } picture)
        {
            Upload(target, level, box, layout, picture);
            return;
        }

        // How long rows and images are does not matter if there is only one. Then it can be more than a driver can calculate
        // with.
        bool hasSeveral = rows.Images > 1;
        SetUnpack(new PixelStore
        {
            Alignment = _state.Unpack.Alignment,
            RowLength = hasSeveral || rows.Count > 1 ? _state.Unpack.RowLength : 0,
            ImageHeight = hasSeveral ? _state.Unpack.ImageHeight : 0,
        });
        if (pixels.Buffer is { } buffer)
        {
            _gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, buffer.Name);
            nint start = (nint)(pixels.Offset + rows.Start);
            if (IsVolume(target))
                _gl.TexSubImage3DFromBuffer(target, level, box.X, box.Y, box.Z, box.Width, box.Height, box.Depth, layout.DriverFormat, layout.DriverType, start);
            else
                _gl.TexSubImage2DFromBuffer(target, level, box.X, box.Y, box.Width, box.Height, layout.DriverFormat, layout.DriverType, start);
            _gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
            return;
        }

        // Several small images go together, and a large one in parts. The gaps come along, because asking a script for each
        // row costs more.
        int step = (int)Math.Clamp(LongestCopy / rows.Stride, 1, rows.Count);
        int images = step < rows.Count ? 1 : (int)Math.Clamp(LongestCopy / rows.ImageStride, 1, rows.Images);
        byte[] block = ArrayPool<byte>.Shared.Rent((int)(rows with { Start = 0, Count = step, Images = images }).End);
        try
        {
            for (int image = 0; image < rows.Images; image += images)
            {
                for (int first = 0; first < rows.Count; first += step)
                {
                    TexelRows part = rows with { Start = 0, Count = Math.Min(step, rows.Count - first), Images = Math.Min(images, rows.Images - image) };
                    Span<byte> texels = block.AsSpan(0, (int)part.End);
                    pixels.CopyTo(rows.Start + (image * rows.ImageStride) + (first * rows.Stride), texels);
                    if (_state.UnpackPremultiplyAlpha)
                        Texels.Premultiply(texels, part, layout);
                    if (_state.UnpackFlipY)
                        Texels.Flip(texels, part);
                    int row = _state.UnpackFlipY ? rows.Count - first - part.Count : first;
                    Send(target, level, box with { Y = box.Y + row, Z = box.Z + image, Height = part.Count, Depth = part.Images }, layout, part, texels);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>
    /// Puts a picture into an image, in the format that the page wants. In WebGL 2, the page can choose a part of it. A
    /// picture that is turned upside down is turned first. The layers of a texture come from under each other.
    /// </summary>
    private void Upload(uint target, int level, TexelBox box, TexelLayout layout, BBitmap picture)
    {
        SetUnpack(new PixelStore { Alignment = 1 });
        PixelStore store = _state.Unpack;
        int between = IsVolume(target) && store.ImageHeight > 0 ? store.ImageHeight : box.Height;
        int step = Math.Clamp(LongestCopy / (box.Width * Math.Max(BytesPerPixel, layout.ByteLength)), 1, box.Height);
        byte[] pixels = ArrayPool<byte>.Shared.Rent(step * box.Width * BytesPerPixel);
        byte[] texels = ArrayPool<byte>.Shared.Rent(step * box.Width * layout.ByteLength);
        try
        {
            for (int layer = 0; layer < box.Depth; layer++)
            {
                for (int first = 0; first < box.Height; first += step)
                {
                    int count = Math.Min(step, box.Height - first);
                    Span<byte> from = pixels.AsSpan(0, count * box.Width * BytesPerPixel);
                    Span<byte> to = texels.AsSpan(0, count * box.Width * layout.ByteLength);
                    int top = store.SkipRows + ((IsVolume(target) ? store.SkipImages + layer : 0) * between) + first;
                    for (int row = 0; row < count; row++)
                    {
                        int source = _state.UnpackFlipY ? picture.Height - 1 - top - row : top + row;
                        picture.Rgba.Slice(((source * picture.Width) + store.SkipPixels) * BytesPerPixel, box.Width * BytesPerPixel).CopyTo(from[(row * box.Width * BytesPerPixel)..]);
                    }

                    if (_state.UnpackColorspaceConversion != GL_NONE)
                        ColorSpaces.Convert(from, WebGLColorSpace.Srgb, UnpackColorSpace);
                    Texels.Convert(from, layout, _state.UnpackPremultiplyAlpha, to);
                    Send(target, level, new TexelBox(box.X, box.Y + first, box.Z + layer, box.Width, count, 1), layout, TexelRows.Packed(box.Width, count, layout.ByteLength), to);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
            ArrayPool<byte>.Shared.Return(texels);
        }
    }

    private void UploadBlocks(uint target, int level, TexelBox box, ImageFormat format, ClientBytes data, bool isVolume)
    {
        if (data.Buffer is { } buffer)
        {
            _gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, buffer.Name);
            if (isVolume)
                _gl.CompressedTexSubImage3DFromBuffer(target, level, box.X, box.Y, box.Z, box.Width, box.Height, box.Depth, format.Storage, (int)data.ByteLength, (nint)data.Offset);
            else
                _gl.CompressedTexSubImage2DFromBuffer(target, level, box.X, box.Y, box.Width, box.Height, format.Storage, (int)data.ByteLength, (nint)data.Offset);
            _gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
            return;
        }

        byte[] block = ArrayPool<byte>.Shared.Rent((int)data.ByteLength);
        try
        {
            Span<byte> all = block.AsSpan(0, (int)data.ByteLength);
            data.CopyTo(0, all);
            if (isVolume)
                _gl.CompressedTexSubImage3D(target, level, box.X, box.Y, box.Z, box.Width, box.Height, box.Depth, format.Storage, all);
            else
                _gl.CompressedTexSubImage2D(target, level, box.X, box.Y, box.Width, box.Height, format.Storage, all);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>Hands texels to the driver, which knows already how they lie in memory.</summary>
    private void Send(uint target, int level, TexelBox box, TexelLayout layout, TexelRows rows, ReadOnlySpan<byte> texels)
    {
        if (IsVolume(target))
        {
            _gl.TexSubImage3D(target, level, box.X, box.Y, box.Z, box.Width, box.Height, box.Depth, layout.DriverFormat, layout.DriverType, texels);
            return;
        }

        if (!layout.IsWidened)
        {
            _gl.TexSubImage2D(target, level, box.X, box.Y, box.Width, box.Height, layout.DriverFormat, layout.DriverType, texels);
            return;
        }

        // Four numbers take a multiple of 8 bytes. So no alignment leaves a gap between two rows.
        int length = box.Width * layout.DriverByteLength * rows.Count;
        byte[] block = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Span<byte> wide = block.AsSpan(0, length);
            Texels.Widen(texels, rows, layout.ByteLength, wide);
            _gl.TexSubImage2D(target, level, box.X, box.Y, box.Width, box.Height, layout.DriverFormat, layout.DriverType, wide);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>
    /// New memory holds whatever another program left in it, which is none of the page's business. Texels
    /// become 0, and depths 1.
    /// </summary>
    private protected void FillWithZeros(uint target, int level, TexelBox box, ImageFormat format)
    {
        if (box.IsEmpty)
            return;

        SetUnpack(new PixelStore { Alignment = 1 });
        TexelLayout layout = format.Layouts[0];
        bool isVolume = IsVolume(target);

        // Blocks count as rows that are as high as a block.
        int lines = (box.Height + format.BlockHeight - 1) / format.BlockHeight;
        int lineLength = format.IsCompressed ? (box.Width + format.BlockWidth - 1) / format.BlockWidth * format.BlockLength : box.Width * layout.DriverByteLength;
        int step = Math.Clamp(s_zeros.Length / lineLength, 1, lines);
        int layers = step < lines ? 1 : (int)Math.Clamp(s_zeros.Length / ((long)lineLength * lines), 1, box.Depth);
        byte[]? block = format.IsDepth ? ArrayPool<byte>.Shared.Rent(lineLength * step * layers) : null;
        try
        {
            if (block is not null)
                Texels.FillWithOnes(block.AsSpan(0, lineLength * step * layers), layout.Type);
            for (int layer = 0; layer < box.Depth; layer += layers)
            {
                int depth = Math.Min(layers, box.Depth - layer);
                for (int line = 0; line < lines; line += step)
                {
                    int count = Math.Min(step, lines - line);
                    ReadOnlySpan<byte> texels = (block ?? s_zeros).AsSpan(0, count * lineLength * depth);
                    if (format.IsCompressed)
                    {
                        int y = line * format.BlockHeight;
                        int height = Math.Min(count * format.BlockHeight, box.Height - y);
                        if (isVolume)
                            _gl.CompressedTexSubImage3D(target, level, 0, y, layer, box.Width, height, depth, format.Storage, texels);
                        else
                            _gl.CompressedTexSubImage2D(target, level, 0, y, box.Width, height, format.Storage, texels);
                    }
                    else if (isVolume)
                        _gl.TexSubImage3D(target, level, 0, line, layer, box.Width, count, depth, layout.DriverFormat, layout.DriverType, texels);
                    else
                        _gl.TexSubImage2D(target, level, 0, line, box.Width, count, layout.DriverFormat, layout.DriverType, texels);
                }
            }
        }
        finally
        {
            if (block is not null)
                ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>Copies pixels of the framebuffer into an image, as far as there are any.</summary>
    /// <param name="source">The colours of the framebuffer.</param>
    private void Copy(uint target, int level, int x, int y, int z, int sourceX, int sourceY, int width, int height, ImageFormat format, ImageFormat source)
    {
        (int sourceWidth, int sourceHeight) = SourceSize;
        int left = Math.Max(sourceX, 0);
        int bottom = Math.Max(sourceY, 0);
        int columns = Math.Min(sourceX + width, sourceWidth) - left;
        int rows = Math.Min(sourceY + height, sourceHeight) - bottom;
        if (columns <= 0 || rows <= 0)
            return;

        x += left - sourceX;
        y += bottom - sourceY;
        TexelLayout layout = format.Layouts[0];
        if (IsCopiedByDriver(format, source))
        {
            bool isResolved = BindForReading();
            if (IsVolume(target))
                _gl.CopyTexSubImage3D(target, level, x, y, z, left, bottom, columns, rows);
            else
                _gl.CopyTexSubImage2D(target, level, x, y, left, bottom, columns, rows);
            if (isResolved)
                BindCurrentFramebuffer();
            return;
        }

        (uint type, int pixelSize) = source.ComponentType == GL_FLOAT ? (GL_FLOAT, 4 * sizeof(float)) : (GL_UNSIGNED_BYTE, BytesPerPixel);
        int step = Math.Clamp(LongestCopy / (columns * pixelSize), 1, rows);
        byte[] pixels = ArrayPool<byte>.Shared.Rent(step * columns * pixelSize);
        byte[] texels = ArrayPool<byte>.Shared.Rent(step * columns * layout.ByteLength);
        try
        {
            SetUnpack(new PixelStore { Alignment = 1 });
            for (int row = 0; row < rows; row += step)
            {
                int count = Math.Min(step, rows - row);
                Span<byte> from = pixels.AsSpan(0, count * columns * pixelSize);
                Span<byte> to = texels.AsSpan(0, count * columns * layout.ByteLength);
                Read(left, bottom + row, columns, count, GL_RGBA, type, columns * pixelSize, from);
                if (type == GL_FLOAT)
                    Texels.ConvertFloats(from, layout, to);
                else
                    Texels.Convert(from, layout, multiplies: false, to);
                Send(target, level, new TexelBox(x, y + row, z, columns, count, 1), layout, TexelRows.Packed(columns, count, layout.ByteLength), to);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
            ArrayPool<byte>.Shared.Return(texels);
        }
    }

    /// <summary>
    /// Whether every driver can make the copy. It keeps alpha as green or red, so it does not find that by itself. In WebGL 1,
    /// floating-point numbers can also become bytes, and the other way round, which is not for OpenGL ES 3.0.
    /// </summary>
    private bool IsCopiedByDriver(ImageFormat format, ImageFormat source)
    {
        if (format.Name is GL_ALPHA or GL_LUMINANCE_ALPHA)
            return false;
        uint type = format.Layouts[0].DriverType;
        return IsWebGL2 || (type is GL_FLOAT or GL_HALF_FLOAT ? type == source.Layouts[0].DriverType : source.ComponentType != GL_FLOAT);
    }

    /// <summary>Tells the driver how texels lie in memory.</summary>
    private void SetUnpack(PixelStore store)
    {
        if (_driverUnpack == store)
            return;
        if (_driverUnpack.Alignment != store.Alignment)
            _gl.PixelStorei(GL_UNPACK_ALIGNMENT, store.Alignment);
        if (_driverUnpack.RowLength != store.RowLength)
            _gl.PixelStorei(GL_UNPACK_ROW_LENGTH, store.RowLength);
        if (_driverUnpack.ImageHeight != store.ImageHeight)
            _gl.PixelStorei(GL_UNPACK_IMAGE_HEIGHT, store.ImageHeight);
        _driverUnpack = store;
    }

    /// <summary>Whether a texture has layers or a third dimension.</summary>
    private protected static bool IsVolume(uint target) => target is GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY;
}
