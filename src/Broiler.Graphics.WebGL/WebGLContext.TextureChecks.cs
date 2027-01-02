using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// What has to be right before an image gets new texels. Each of these says itself what is wrong.
public partial class WebGLContext
{
    /// <summary>The longest side of an image on the first level. The layers of an array texture are no side.</summary>
    private int LongestSide(uint target) => target switch
    {
        GL_TEXTURE_2D or GL_TEXTURE_2D_ARRAY => _limits.TextureSide,
        GL_TEXTURE_3D => _limits.VolumeSide,
        _ => _limits.CubeMapSide,
    };

    /// <summary>Which side of a texture a target means, or -1. Only cubes have several.</summary>
    private protected static int SideOf(uint target) => target switch
    {
        GL_TEXTURE_2D or GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY => 0,
        >= GL_TEXTURE_CUBE_MAP_POSITIVE_X and <= GL_TEXTURE_CUBE_MAP_NEGATIVE_Z => (int)(target - GL_TEXTURE_CUBE_MAP_POSITIVE_X),
        _ => -1,
    };

    /// <summary>The layout without what only counts for several images.</summary>
    private static PixelStore WithoutImages(PixelStore store) => store with { ImageHeight = 0, SkipImages = 0 };

    private bool IsTextureTarget(uint target, string operation)
    {
        if (target is GL_TEXTURE_2D or GL_TEXTURE_CUBE_MAP || (IsWebGL2 && IsVolume(target)))
            return true;

        Fail(GL_INVALID_ENUM, operation, "There is no such target for textures.");
        return false;
    }

    /// <param name="isVolume">Whether the operation is for textures with layers or a third dimension. Others are for flat images.</param>
    private protected bool TryGetSide(uint target, bool isVolume, string operation, [NotNullWhen(true)] out WebGLTexture? texture, out int side)
    {
        side = SideOf(target);
        texture = null;
        if (side < 0 || IsVolume(target) != isVolume)
        {
            Fail(GL_INVALID_ENUM, operation, isVolume ? "The target is neither TEXTURE_3D nor TEXTURE_2D_ARRAY." : "The target is neither TEXTURE_2D nor a side of a cube map.");
            return false;
        }

        return TryGetWhole(isVolume || target == GL_TEXTURE_2D ? target : GL_TEXTURE_CUBE_MAP, operation, out texture);
    }

    /// <summary>
    /// The same for new texels, with what is wrong about their source. Flipping and multiplying is not for arrays with three
    /// dimensions, and Chromium looks at that before the target.
    /// </summary>
    private bool TryGetSideToChange(uint target, ClientBytes pixels, bool isVolume, string operation, [NotNullWhen(true)] out WebGLTexture? texture, out int side)
    {
        if (pixels.IsInBuffer)
            return TryGetSide(target, isVolume, operation, out texture, out side) && HasAnyBuffer(pixels, operation) && CanStayAsTheyAre(pixels, isVolume, operation);

        texture = null;
        side = -1;
        return CanStayAsTheyAre(pixels, isVolume, operation) && TryGetSide(target, isVolume, operation, out texture, out side);
    }

    private protected bool TryGetWhole(uint target, string operation, [NotNullWhen(true)] out WebGLTexture? texture)
    {
        texture = null;
        if (!IsTextureTarget(target, operation))
            return false;

        texture = _state.TextureUnits[_state.ActiveTexture].Get(target);
        if (texture is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "No texture is bound to the target.");
        return false;
    }

    /// <summary>While a buffer is bound for texels, they cannot come from anywhere else. Only WebGL 2 has such buffers.</summary>
    private protected bool HasNoOtherSource(ClientBytes pixels, string operation)
    {
        if (pixels.IsInBuffer || _state.PixelUnpackBuffer is null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A buffer is bound to PIXEL_UNPACK_BUFFER, so the texels have to come from there.");
        return false;
    }

    private bool HasAnyBuffer(ClientBytes pixels, string operation)
    {
        if (!pixels.IsInBuffer || pixels.Buffer is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "No buffer is bound to PIXEL_UNPACK_BUFFER.");
        return false;
    }

    /// <summary>
    /// Whether nobody wants to change the texels on the way, if that is not possible. From a buffer, the driver copies them
    /// without this layer, and for three dimensions, WebGL does not want it (WebGL 2.0, 6.36).
    /// </summary>
    private bool CanStayAsTheyAre(ClientBytes pixels, bool isVolume, string operation)
    {
        if ((!_state.UnpackFlipY && !_state.UnpackPremultiplyAlpha) || pixels.IsPicture || pixels.IsMissing || (!pixels.IsInBuffer && !isVolume))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "UNPACK_FLIP_Y_WEBGL and UNPACK_PREMULTIPLY_ALPHA_WEBGL cannot be used here.");
        return false;
    }

    private protected bool IsLevel(uint target, int level, string operation)
    {
        if (level >= 0 && level < WebGLTexture.LevelsOf(LongestSide(target), 1))
            return true;

        Fail(GL_INVALID_VALUE, operation, "There is no such level.");
        return false;
    }

    private bool IsFormatAndType(uint format, uint type, ClientBytes pixels, string operation)
    {
        // In WebGL 2, there are formats that no picture has.
        bool takesAll = !IsWebGL2 || !pixels.IsPicture;
        if (!ImageFormat.IsFormat(IsWebGL2, format, _extensions) || (!takesAll && format is GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            Fail(GL_INVALID_ENUM, operation, "There is no such format.");
        else if (!ImageFormat.IsType(IsWebGL2, type, _extensions) || (!takesAll && !TexelLayout.TakesPictures(type)))
            Fail(GL_INVALID_ENUM, operation, "There is no such type.");
        else
            return true;
        return false;
    }

    /// <summary>In WebGL 1, a depth texture has only one level.</summary>
    private bool IsLevelFor(uint format, int level, string operation)
    {
        if (IsWebGL2 || level == 0 || format is not (GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A depth texture has only one level.");
        return false;
    }

    private bool IsTargetFor(uint format, uint target, string operation)
    {
        if (IsWebGL2 || target == GL_TEXTURE_2D || format is not (GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A cube map cannot hold depths.");
        return false;
    }

    private bool CanUpload(uint format, string operation)
    {
        if (IsWebGL2 || format is not (GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "Only drawing can fill a depth texture.");
        return false;
    }

    private bool IsCompressedFormat(uint name, string operation, [NotNullWhen(true)] out ImageFormat? format)
    {
        format = ImageFormat.FindCompressed(name, _extensions);
        if (format is not null)
            return true;

        Fail(GL_INVALID_ENUM, operation, "There is no such format.");
        return false;
    }

    /// <summary>Whether a texture can have an image of this size on this level.</summary>
    private bool IsImage(uint target, int level, TexelBox box, int border, string operation) =>
        IsBox(box, operation) && HasNoBorder(border, operation) && IsSmallEnough(target, level, box.Width, box.Height, box.Depth, operation);

    private bool IsBox(TexelBox box, string operation) => IsBox(box.Width, box.Height, operation) && IsBox(box.Depth, 0, operation);

    private bool HasNoBorder(int border, string operation)
    {
        if (border == 0)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The border is not 0.");
        return false;
    }

    private protected bool IsSmallEnough(uint target, int level, int width, int height, int depth, string operation)
    {
        // The sides of a cube are squares. That is checked elsewhere, or a part has to lie within one.
        int longest = LongestSide(target) >> level;
        int layers = target == GL_TEXTURE_3D ? longest : target == GL_TEXTURE_2D_ARRAY ? _limits.ArrayLayers : 1;
        bool isCube = target is >= GL_TEXTURE_CUBE_MAP_POSITIVE_X and <= GL_TEXTURE_CUBE_MAP_NEGATIVE_Z;
        if (width <= longest && (isCube || height <= longest) && depth <= layers)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The image is larger than the driver allows.");
        return false;
    }

    private protected bool IsSquare(uint target, int width, int height, string operation)
    {
        if (width == height || target is GL_TEXTURE_2D or GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The sides of a cube map have to be squares.");
        return false;
    }

    /// <summary>Only images whose sides are powers of two have smaller versions in WebGL 1.</summary>
    private bool HasLevels(int level, int width, int height, string operation)
    {
        if (IsWebGL2 || level == 0 || (BitOperations.IsPow2(width) && BitOperations.IsPow2(height)))
            return true;

        Fail(GL_INVALID_VALUE, operation, "The level is not 0, and the width or the height is no power of two.");
        return false;
    }

    private bool IsPosition(TexelBox box, string operation)
    {
        if (box.X >= 0 && box.Y >= 0 && box.Z >= 0 && (long)box.X + box.Width <= int.MaxValue && (long)box.Y + box.Height <= int.MaxValue && (long)box.Z + box.Depth <= int.MaxValue)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The position is negative, or the part ends beyond the greatest number.");
        return false;
    }

    private bool IsInside(TextureImage image, TexelBox box, string operation)
    {
        if ((long)box.X + box.Width <= image.Width && (long)box.Y + box.Height <= image.Height && (long)box.Z + box.Depth <= image.Depth)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The part does not lie within the image.");
        return false;
    }

    /// <summary>Whether drivers can count that far. Everything else is allowed, also outside (6.11).</summary>
    private bool IsSource(int x, int y, int width, int height, string operation)
    {
        if ((long)x + width <= int.MaxValue && (long)y + height <= int.MaxValue)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The area ends beyond the greatest number.");
        return false;
    }

    /// <summary>Whether an image can be used at all. What does not come from an image can.</summary>
    private bool HasPixels(ClientBytes pixels, uint format, string operation)
    {
        if (!pixels.IsPicture)
            return true;
        if (format is GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL)
            Fail(GL_INVALID_OPERATION, operation, "An image has no depths.");
        else if (pixels.Picture is null)
            Fail(GL_INVALID_VALUE, operation, "The image has no pixels. It may be broken, or still loading.");
        else
            return true;
        return false;
    }

    /// <summary>Whether a buffer can have texels there, if they come from one.</summary>
    private bool IsOffset(ClientBytes pixels, string operation)
    {
        if (!pixels.IsInBuffer || pixels.Offset is >= 0 and <= int.MaxValue)
            return true;

        Fail(pixels.Offset < 0 ? GL_INVALID_VALUE : GL_INVALID_OPERATION, operation, "The offset is negative, or no buffer is that long.");
        return false;
    }

    private bool HasTexels(ClientBytes pixels, uint type, TexelRows rows, string operation)
    {
        if (!pixels.Suits(type))
            Fail(GL_INVALID_OPERATION, operation, "The type does not go with this kind of array.");
        else if (!IsOffset(pixels, operation))
            return false;
        else if (pixels.IsInBuffer && pixels.Offset % TexelLayout.NumberSizeOf(type) != 0)
            Fail(GL_INVALID_OPERATION, operation, "The offset is no multiple of the size of the type.");
        else if (pixels.ByteLength < 0 || rows.End > pixels.ByteLength)
            Fail(GL_INVALID_OPERATION, operation, pixels.IsInBuffer ? "The buffer is too small." : "The array is too small.");
        else
            return pixels.Buffer is not { } buffer || CanUse(buffer, operation);
        return false;
    }

    /// <summary>
    /// Whether a part lies within the rows and images that <c>pixelStorei</c> describes (WebGL 2.0, 6.36), or within a
    /// picture (6.35).
    /// </summary>
    private bool IsWithinStore(TexelBox box, ClientBytes pixels, bool isVolume, string operation)
    {
        PixelStore store = isVolume ? _state.Unpack : WithoutImages(_state.Unpack);
        if (pixels.Picture is { } picture)
        {
            long between = store.ImageHeight == 0 ? box.Height : store.ImageHeight;
            if ((long)store.SkipPixels + box.Width <= picture.Width && store.SkipRows + (((long)store.SkipImages + box.Depth - 1) * between) + box.Height <= picture.Height)
                return true;

            Fail(GL_INVALID_OPERATION, operation, "The part does not lie within the image that the pixels come from.");
            return false;
        }

        if ((long)store.SkipPixels + box.Width <= (store.RowLength == 0 ? box.Width : store.RowLength) &&
            (!isVolume || (long)store.SkipRows + box.Height <= (store.ImageHeight == 0 ? box.Height : store.ImageHeight)))
        {
            return true;
        }

        Fail(GL_INVALID_OPERATION, operation, "What UNPACK_SKIP_PIXELS or UNPACK_SKIP_ROWS skips leaves too little of a row or an image.");
        return false;
    }

    /// <summary>Whether an array has the elements that the page wants from it.</summary>
    private bool HasPart(ClientBytes data, string operation)
    {
        if (!data.IsBeyondEnd)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The array does not have that many elements.");
        return false;
    }

    private bool HasBlocks(ClientBytes data, long size, string operation)
    {
        if (size != data.ByteLength)
            Fail(GL_INVALID_VALUE, operation, "The array does not have the size that the blocks need.");
        else if (size > System.Array.MaxLength)
            Fail(GL_OUT_OF_MEMORY, operation, "The image is too large.");
        else if (!data.IsInBuffer)
            return true;
        else if (!IsOffset(data, operation))
            return false;
        else if (size > data.Buffer!.ByteLength - data.Offset)
            Fail(GL_INVALID_OPERATION, operation, "The buffer is too small.");
        else
            return CanUse(data.Buffer, operation);
        return false;
    }

    /// <summary>Whether a page may still change the size and the format of a texture (OpenGL ES 3.0, 3.8.4).</summary>
    private protected bool IsNotFixed(WebGLTexture texture, string operation)
    {
        if (texture.FixedLevels == 0)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "texStorage2D or texStorage3D has fixed the size and the format of the texture.");
        return false;
    }

    /// <summary>
    /// Whether the pixels of the framebuffer have what the texture needs, and are not themselves the image that
    /// they are to be copied into.
    /// </summary>
    private bool CanCopy(WebGLTexture texture, int side, int level, int layer, ImageFormat format, ImageFormat source, string operation)
    {
        if (_state.ReadFramebuffer?.ReadAttachment == new Attachment(texture, side, level, layer))
            Fail(GL_INVALID_OPERATION, operation, "The framebuffer has this very image.");
        else if (IsWebGL2 ? !CanConvert(source, format) : format.Layouts[0].HasAlpha && source.Bits.Alpha == 0)
            Fail(GL_INVALID_OPERATION, operation, "The texture has something that the framebuffer does not have.");
        else
            return true;
        return false;
    }

    /// <summary>
    /// Whether an image can come from the framebuffer at all. Some formats of WebGL 2 cannot. Floating-point numbers can as soon
    /// as a framebuffer may have such colours, also those three that no framebuffer has.
    /// </summary>
    private bool CanBeCopied(ImageFormat format)
    {
        if (!format.IsSized)
            return true;
        if (format.ComponentType == GL_FLOAT && !format.IsDepth)
            return format.Storage != GL_RGB9_E5 && Has(format.Bits.Red == 16 ? AnyFloatColors : WebGLExtensions.ColorBufferFloat);
        return !format.IsDepth && format.ComponentType != GL_SIGNED_NORMALIZED;
    }

    /// <summary>
    /// Which pixels can become which texels (OpenGL ES 3.0, 3.8.5): numbers can be left out, but not added, and they stay of
    /// the same kind. If the page has said how many bits there should be, there have to be as many already.
    /// </summary>
    private static bool CanConvert(ImageFormat source, ImageFormat format)
    {
        int numbers = TexelLayout.NumbersOf(source.Base);
        bool hasAll = format.Base switch
        {
            GL_RED or GL_LUMINANCE => true,
            GL_RG => numbers >= 2,
            GL_RGB => numbers >= 3,
            _ => numbers == 4,
        };
        if (!hasAll || source.ComponentType != format.ComponentType || source.IsSrgb != format.IsSrgb)
            return false;

        // Without a size, there are 8 bits at most, and some would get lost.
        if (!format.IsSized)
            return source.Bits.Red <= 8;
        return IsLike(format.Bits.Red, source.Bits.Red) && IsLike(format.Bits.Green, source.Bits.Green) && IsLike(format.Bits.Blue, source.Bits.Blue) &&
            IsLike(format.Bits.Alpha, source.Bits.Alpha);

        static bool IsLike(int wanted, int found) => wanted == 0 || wanted == found;
    }
}
