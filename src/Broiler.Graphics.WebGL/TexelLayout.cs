using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>How a texel lies in the memory of a page: which numbers it has, and of what type they are.</summary>
/// <param name="Format">What a page calls the numbers, for example <c>LUMINANCE</c>.</param>
/// <param name="Type">The type of the numbers, or 0 if the texels are compressed.</param>
/// <param name="ByteLength">The size of a texel, or of a block if they are compressed.</param>
/// <param name="DriverFormat">What the driver calls the numbers.</param>
internal sealed record TexelLayout(uint Format, uint Type, int ByteLength, uint DriverFormat)
{
    public const uint HalfFloatOes = 0x8D61;

    /// <summary>Whether the driver has four numbers for each texel, and the page three.</summary>
    public bool IsWidened => Format == GL_RGB && DriverFormat == GL_RGBA;

    /// <summary>The size of a texel in the memory that the driver gets.</summary>
    public int DriverByteLength => IsWidened ? ByteLength / 3 * 4 : ByteLength;

    /// <summary>What the driver calls the type of the numbers.</summary>
    public uint DriverType => Type == HalfFloatOes ? GL_HALF_FLOAT : Type;

    /// <summary>Whether the last of its numbers is an alpha value.</summary>
    public bool HasAlpha => Format is GL_ALPHA or GL_LUMINANCE_ALPHA or GL_RGBA or GL_RGBA_INTEGER;

    /// <summary>Whether the layer can make texels with this type of a picture.</summary>
    public static bool TakesPictures(uint type) => type is GL_UNSIGNED_BYTE or GL_FLOAT or GL_HALF_FLOAT or HalfFloatOes or GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or
        GL_UNSIGNED_SHORT_5_5_5_1 or GL_UNSIGNED_INT_2_10_10_10_REV or GL_UNSIGNED_INT_10F_11F_11F_REV;

    /// <summary>
    /// The size of a texel for any format together with any type, also if there is no such texture. The array of a
    /// page has to be large enough even if the call is wrong for another reason.
    /// </summary>
    public static int SizeOf(uint format, uint type) => type switch
    {
        GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or GL_UNSIGNED_SHORT_5_5_5_1 => 2,
        GL_UNSIGNED_INT_24_8 or GL_UNSIGNED_INT_2_10_10_10_REV or GL_UNSIGNED_INT_10F_11F_11F_REV or GL_UNSIGNED_INT_5_9_9_9_REV => 4,
        GL_FLOAT_32_UNSIGNED_INT_24_8_REV => 8,
        _ => NumbersOf(format) * NumberSizeOf(type),
    };

    /// <summary>How many numbers a texel has.</summary>
    public static int NumbersOf(uint format) => format switch
    {
        GL_RGBA or GL_RGBA_INTEGER => 4,
        GL_RGB or GL_RGB_INTEGER => 3,
        GL_RG or GL_RG_INTEGER or GL_LUMINANCE_ALPHA => 2,
        _ => 1,
    };

    /// <summary>The size of a number, or of several that are packed into one. An offset in a buffer has to be a multiple of it.</summary>
    public static int NumberSizeOf(uint type) => type switch
    {
        GL_UNSIGNED_BYTE or GL_BYTE => 1,
        GL_FLOAT or GL_UNSIGNED_INT or GL_INT or GL_UNSIGNED_INT_24_8 or GL_UNSIGNED_INT_2_10_10_10_REV or GL_UNSIGNED_INT_10F_11F_11F_REV or
            GL_UNSIGNED_INT_5_9_9_9_REV or GL_FLOAT_32_UNSIGNED_INT_24_8_REV => 4,
        _ => 2,
    };

    /// <summary>Whether it is the right kind of array for texels of a type.</summary>
    public static bool IsArrayFor(uint type, WebGLElementType elements) => type switch
    {
        GL_UNSIGNED_BYTE => elements is WebGLElementType.Uint8 or WebGLElementType.Uint8Clamped,
        GL_BYTE => elements == WebGLElementType.Int8,
        GL_SHORT => elements == WebGLElementType.Int16,
        GL_INT => elements == WebGLElementType.Int32,
        GL_FLOAT => elements == WebGLElementType.Float32,
        GL_UNSIGNED_INT or GL_UNSIGNED_INT_24_8 or GL_UNSIGNED_INT_2_10_10_10_REV or GL_UNSIGNED_INT_10F_11F_11F_REV or GL_UNSIGNED_INT_5_9_9_9_REV =>
            elements == WebGLElementType.Uint32,

        // No array has such texels (WebGL 2.0, 6.30).
        GL_FLOAT_32_UNSIGNED_INT_24_8_REV => false,
        _ => elements == WebGLElementType.Uint16,
    };
}

/// <summary>
/// Where the rows of an image are in the memory of a page, or in a buffer. There can be gaps before the first one, between
/// them and between images. With <c>pixelStorei</c>, a page can ask for more than 64 bits can say. Then a number here is the
/// greatest there is. Nobody has that much memory, so the page gets its error.
/// </summary>
/// <param name="Start">Where the first row begins.</param>
/// <param name="RowLength">How many bytes of a row belong to the image.</param>
/// <param name="Stride">How many bytes lie between the beginnings of two rows.</param>
/// <param name="ImageStride">How many bytes lie between the beginnings of two images.</param>
internal readonly record struct TexelRows(long Start, long RowLength, long Stride, int Count, long ImageStride, int Images)
{
    /// <summary>Whether there is nothing at all.</summary>
    public bool IsEmpty => RowLength == 0 || Count == 0 || Images == 0;

    /// <summary>How many bytes there have to be, from the beginning of the memory to the end of the last row.</summary>
    public long End => IsEmpty ? 0 : Limit((Int128)Start + ((Images - 1) * (Int128)ImageStride) + ((Count - 1) * (Int128)Stride) + RowLength);

    /// <summary>The rows as a page has described them with <c>pixelStorei</c>.</summary>
    public static TexelRows Of(int width, int height, int depth, int bytesPerTexel, PixelStore store)
    {
        long stride = Align((long)(store.RowLength == 0 ? width : store.RowLength) * bytesPerTexel, store.Alignment);
        Int128 imageStride = (Int128)stride * (store.ImageHeight == 0 ? height : store.ImageHeight);
        Int128 start = (store.SkipImages * imageStride) + (store.SkipRows * (Int128)stride) + ((long)store.SkipPixels * bytesPerTexel);
        return new TexelRows(Limit(start), (long)width * bytesPerTexel, stride, height, Limit(imageStride), depth);
    }

    /// <summary>Rows of one image without any gap.</summary>
    public static TexelRows Packed(int width, int height, int bytesPerTexel)
    {
        long length = (long)width * bytesPerTexel;
        return new TexelRows(0, length, length, height, length * height, 1);
    }

    private static long Align(long length, int alignment) => (length + alignment - 1) / alignment * alignment;

    private static long Limit(Int128 bytes) => (long)Int128.Min(bytes, long.MaxValue);
}
