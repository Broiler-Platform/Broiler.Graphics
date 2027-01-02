using Broiler.Graphics.Imaging;
using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Textures with fixed storage, with layers and with a third dimension, and texels from buffers and from parts of arrays.
public sealed partial class WebGL2Context
{
    /// <summary>
    /// <c>texStorage2D</c>: all levels of a flat texture or a cube map at once. They are empty, and nobody can change their
    /// size or format any more.
    /// </summary>
    public void TexStorage2D(uint target, int levels, uint internalFormat, int width, int height) =>
        SetStorage("texStorage2D", target, levels, internalFormat, new TexelBox(width, height), isVolume: false);

    /// <summary><c>texStorage3D</c>: the same for a texture with layers or a third dimension.</summary>
    public void TexStorage3D(uint target, int levels, uint internalFormat, int width, int height, int depth) =>
        SetStorage("texStorage3D", target, levels, internalFormat, new TexelBox(width, height, depth), isVolume: true);

    /// <summary><c>texImage2D</c> with a part of an array, from an element on.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, IWebGLClientMemory pixels, ulong sourceOffset)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(width, height), border, format, type, new ClientBytes(pixels, sourceOffset));
    }

    /// <summary><c>texImage2D</c> with texels from the buffer that is bound to <c>PIXEL_UNPACK_BUFFER</c>.</summary>
    /// <param name="offset">Where they begin in the buffer, in bytes.</param>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, long offset) =>
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(width, height), border, format, type, FromBuffer(offset));

    /// <summary>
    /// <c>texImage2D</c> with a part of an image. Where it begins, <c>UNPACK_SKIP_PIXELS</c> and <c>UNPACK_SKIP_ROWS</c> say
    /// (6.35).
    /// </summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, BBitmap? picture) =>
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(width, height), border, format, type, new ClientBytes(picture));

    /// <summary><c>texSubImage2D</c> with a part of an array, from an element on.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, IWebGLClientMemory pixels, ulong sourceOffset)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        SetPart("texSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, type, new ClientBytes(pixels, sourceOffset));
    }

    /// <summary><c>texSubImage2D</c> with texels from a buffer.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, long offset) =>
        SetPart("texSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, type, FromBuffer(offset));

    /// <summary><c>texSubImage2D</c> with a part of an image.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, BBitmap? picture) =>
        SetPart("texSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, type, new ClientBytes(picture));

    /// <summary><c>texImage3D</c> with memory of the script. Without any, the texels are zero, and depths are 1.</summary>
    public void TexImage3D(uint target, int level, uint internalFormat, int width, int height, int depth, int border, uint format, uint type, IWebGLClientMemory? pixels) =>
        SetImage("texImage3D", target, level, internalFormat, new TexelBox(width, height, depth), border, format, type, new ClientBytes(pixels), isVolume: true);

    /// <summary><c>texImage3D</c> with a part of an array, from an element on.</summary>
    public void TexImage3D(
        uint target, int level, uint internalFormat, int width, int height, int depth, int border, uint format, uint type, IWebGLClientMemory pixels, ulong sourceOffset)
    {
        const string Operation = "texImage3D";
        ArgumentNullException.ThrowIfNull(pixels);
        var texels = new ClientBytes(pixels, sourceOffset);
        if (Begin() && HasNoOtherSource(texels, Operation))
            SetImage(Operation, target, level, internalFormat, new TexelBox(width, height, depth), border, format, type, texels, isVolume: true);
    }

    /// <summary><c>texImage3D</c> with bytes, laid out as <c>pixelStorei</c> says.</summary>
    public void TexImage3D(uint target, int level, uint internalFormat, int width, int height, int depth, int border, uint format, uint type, ReadOnlySpan<byte> pixels) =>
        SetImage("texImage3D", target, level, internalFormat, new TexelBox(width, height, depth), border, format, type, new ClientBytes(pixels), isVolume: true);

    /// <summary><c>texImage3D</c> with texels from a buffer.</summary>
    public void TexImage3D(uint target, int level, uint internalFormat, int width, int height, int depth, int border, uint format, uint type, long offset) =>
        SetImage("texImage3D", target, level, internalFormat, new TexelBox(width, height, depth), border, format, type, FromBuffer(offset), isVolume: true);

    /// <summary><c>texImage3D</c> with parts of an image that lie under each other.</summary>
    public void TexImage3D(uint target, int level, uint internalFormat, int width, int height, int depth, int border, uint format, uint type, BBitmap? picture) =>
        SetImage("texImage3D", target, level, internalFormat, new TexelBox(width, height, depth), border, format, type, new ClientBytes(picture), isVolume: true);

    /// <summary><c>texSubImage3D</c> with memory of the script. Null is an error.</summary>
    public void TexSubImage3D(
        uint target, int level, int x, int y, int z, int width, int height, int depth, uint format, uint type, IWebGLClientMemory? pixels, ulong sourceOffset = 0) =>
        SetPart("texSubImage3D", target, level, new TexelBox(x, y, z, width, height, depth), format, type, new ClientBytes(pixels, sourceOffset), isVolume: true);

    /// <summary><c>texSubImage3D</c> with bytes.</summary>
    public void TexSubImage3D(uint target, int level, int x, int y, int z, int width, int height, int depth, uint format, uint type, ReadOnlySpan<byte> pixels) =>
        SetPart("texSubImage3D", target, level, new TexelBox(x, y, z, width, height, depth), format, type, new ClientBytes(pixels), isVolume: true);

    /// <summary><c>texSubImage3D</c> with texels from a buffer.</summary>
    public void TexSubImage3D(uint target, int level, int x, int y, int z, int width, int height, int depth, uint format, uint type, long offset) =>
        SetPart("texSubImage3D", target, level, new TexelBox(x, y, z, width, height, depth), format, type, FromBuffer(offset), isVolume: true);

    /// <summary><c>texSubImage3D</c> with parts of an image.</summary>
    public void TexSubImage3D(uint target, int level, int x, int y, int z, int width, int height, int depth, uint format, uint type, BBitmap? picture) =>
        SetPart("texSubImage3D", target, level, new TexelBox(x, y, z, width, height, depth), format, type, new ClientBytes(picture), isVolume: true);

    /// <summary><c>copyTexSubImage3D</c>: a part of the framebuffer goes into one layer. What lies outside of it stays as it is.</summary>
    public void CopyTexSubImage3D(uint target, int level, int x, int y, int z, int sourceX, int sourceY, int width, int height) =>
        CopyPart("copyTexSubImage3D", target, level, x, y, z, sourceX, sourceY, width, height, isVolume: true);

    /// <summary><c>compressedTexImage2D</c> with a part of an array.</summary>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void CompressedTexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, IWebGLClientMemory data, ulong sourceOffset, uint length = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressed("compressedTexImage2D", target, level, internalFormat, new TexelBox(width, height), border, new ClientBytes(data, sourceOffset, length));
    }

    /// <summary><c>compressedTexImage2D</c> with blocks from a buffer.</summary>
    /// <param name="size">How many bytes they take.</param>
    public void CompressedTexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, int size, long offset) =>
        SetCompressed("compressedTexImage2D", target, level, internalFormat, new TexelBox(width, height), border, FromBuffer(offset, size));

    /// <summary><c>compressedTexSubImage2D</c> with a part of an array.</summary>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void CompressedTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, IWebGLClientMemory data, ulong sourceOffset, uint length = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressedPart("compressedTexSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, new ClientBytes(data, sourceOffset, length));
    }

    /// <summary><c>compressedTexSubImage2D</c> with blocks from a buffer.</summary>
    /// <param name="size">How many bytes they take.</param>
    public void CompressedTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, int size, long offset) =>
        SetCompressedPart("compressedTexSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, FromBuffer(offset, size));

    /// <summary><c>compressedTexImage3D</c> with an array, or with a part of it.</summary>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void CompressedTexImage3D(
        uint target, int level, uint internalFormat, int width, int height, int depth, int border, IWebGLClientMemory data, ulong sourceOffset = 0, uint length = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressed("compressedTexImage3D", target, level, internalFormat, new TexelBox(width, height, depth), border, new ClientBytes(data, sourceOffset, length), isVolume: true);
    }

    /// <summary><c>compressedTexImage3D</c> with blocks from a buffer.</summary>
    /// <param name="size">How many bytes they take.</param>
    public void CompressedTexImage3D(uint target, int level, uint internalFormat, int width, int height, int depth, int border, int size, long offset) =>
        SetCompressed("compressedTexImage3D", target, level, internalFormat, new TexelBox(width, height, depth), border, FromBuffer(offset, size), isVolume: true);

    /// <summary><c>compressedTexSubImage3D</c> with an array, or with a part of it.</summary>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void CompressedTexSubImage3D(
        uint target, int level, int x, int y, int z, int width, int height, int depth, uint format, IWebGLClientMemory data, ulong sourceOffset = 0, uint length = 0)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressedPart("compressedTexSubImage3D", target, level, new TexelBox(x, y, z, width, height, depth), format, new ClientBytes(data, sourceOffset, length), isVolume: true);
    }

    /// <summary><c>compressedTexSubImage3D</c> with blocks from a buffer.</summary>
    /// <param name="size">How many bytes they take.</param>
    public void CompressedTexSubImage3D(uint target, int level, int x, int y, int z, int width, int height, int depth, uint format, int size, long offset) =>
        SetCompressedPart("compressedTexSubImage3D", target, level, new TexelBox(x, y, z, width, height, depth), format, FromBuffer(offset, size), isVolume: true);

    private ClientBytes FromBuffer(long offset, int? length = null) => new(_state?.PixelUnpackBuffer, offset, length);

    private void SetStorage(string operation, uint target, int levels, uint internalFormat, TexelBox box, bool isVolume)
    {
        if (!Begin())
            return;

        // Chromium notices what is negative before everything else, and what is 0 much later.
        int smallest = Math.Min(Math.Min(box.Width, box.Height), Math.Min(box.Depth, levels));
        if (smallest < 0)
        {
            Fail(GL_INVALID_VALUE, operation, "A side or the number of levels is negative.");
            return;
        }

        if (target is not (GL_TEXTURE_2D or GL_TEXTURE_CUBE_MAP or GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY) || IsVolume(target) != isVolume)
        {
            Fail(GL_INVALID_ENUM, operation, "The operation is not for this target.");
            return;
        }

        if (!TryGetWhole(target, operation, out WebGLTexture? texture) || !IsNotFixed(texture, operation))
            return;

        ImageFormat? format = ImageFormat.FindSized(internalFormat, _extensions) ?? ImageFormat.FindCompressed(internalFormat, _extensions);
        if (format is null)
        {
            Fail(GL_INVALID_ENUM, operation, "The format has no size in its name, or there is no such format.");
            return;
        }

        if (smallest == 0)
        {
            Fail(GL_INVALID_VALUE, operation, "A side or the number of levels is 0.");
            return;
        }

        uint side = target == GL_TEXTURE_CUBE_MAP ? GL_TEXTURE_CUBE_MAP_POSITIVE_X : target;
        if (!IsSmallEnough(side, 0, box.Width, box.Height, box.Depth, operation) || !IsSquare(side, box.Width, box.Height, operation))
            return;

        var first = new TextureImage(format, box.Width, box.Height, box.Depth);
        if (levels > texture.LevelsOf(first))
        {
            Fail(GL_INVALID_OPERATION, operation, "An image of this size does not have that many smaller versions.");
            return;
        }

        if (target == GL_TEXTURE_3D && (format.IsDepth || (format.IsCompressed && !format.CanBeDeep)))
        {
            Fail(GL_INVALID_OPERATION, operation, "A texture with three dimensions cannot have this format.");
            return;
        }

        if (!format.HasWholeBlocks(0, box.Width, box.Height))
        {
            Fail(GL_INVALID_OPERATION, operation, "The texture would not consist of whole blocks.");
            return;
        }

        long size = 0;
        for (int level = 0; level < levels; level++)
            size += first.SmallerVersion(level, target == GL_TEXTURE_3D).ByteLength * texture.Sides;
        bool hadImages = texture.Charge > 0;
        if (!TryCharge(texture, size, operation))
            return;

        KeepDriverErrors();

        // If a shader has seen the texture before, Mesa goes on showing it what was there then, until an image is replaced.
        if (hadImages)
            DefineInDriver(side, 0, new TextureImage(ImageFormat.FindSized(GL_RGBA8, _extensions), 0, 0, 0));
        if (isVolume)
            _gl.TexStorage3D(target, levels, format.Storage, box.Width, box.Height, box.Depth);
        else
            _gl.TexStorage2D(target, levels, format.Storage, box.Width, box.Height);
        texture.ClearImages();
        if (!HasMemory(operation))
        {
            Refund(texture);
            return;
        }

        texture.FixedLevels = levels;
        for (int level = 0; level < levels; level++)
        {
            TextureImage image = first.SmallerVersion(level, target == GL_TEXTURE_3D);
            for (int i = 0; i < texture.Sides; i++)
            {
                FillWithZeros(side + (uint)i, level, new TexelBox(image.Width, image.Height, image.Depth), format);
                texture.SetImage(i, level, image);
            }
        }

        SetUp(texture);
    }
}
