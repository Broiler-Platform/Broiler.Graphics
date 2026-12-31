using System.Collections.Generic;
using System.Linq;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>How many bits a pixel has for what. A framebuffer takes only pixels that have some.</summary>
internal readonly record struct PixelBits(int Red, int Green, int Blue, int Alpha, int Depth = 0, int Stencil = 0)
{
    public bool IsColor => Red > 0;
}

/// <summary>
/// A kind of texel, and what the driver gets for it. The driver is always told how many bits it has to keep,
/// because left to itself it may drop some. Luminance and alpha are gone from desktop OpenGL, so they become
/// red and green, and the texture hands them out in the right places (architecture, D-1). OpenGL ES makes smaller
/// versions only of texels that it could also draw. Three floating-point numbers are not among them, so the driver
/// gets a fourth one that no shader sees.
/// </summary>
/// <param name="Format">What a page calls it, for example <c>LUMINANCE</c>.</param>
/// <param name="Type">The type of the numbers, or 0 if the texels are compressed.</param>
/// <param name="ByteLength">The size of a texel, or of a block of 4 x 4 if they are compressed.</param>
/// <param name="Storage">What the driver keeps.</param>
/// <param name="Layout">What the driver calls the order of the numbers.</param>
/// <param name="Bits">The bits of a pixel, if a framebuffer can use the texture.</param>
/// <param name="Needs">The extension that a page has to ask for first.</param>
internal sealed record TextureFormat(uint Format, uint Type, int ByteLength, uint Storage, uint Layout, PixelBits Bits = default, WebGLExtensions Needs = WebGLExtensions.None)
{
    public const uint HalfFloatOes = 0x8D61;

    private const uint DxtRgb1 = 0x83F0;
    private const uint DxtRgba1 = 0x83F1;
    private const uint DxtRgba3 = 0x83F2;
    private const uint DxtRgba5 = 0x83F3;

    private static readonly TextureFormat[] s_all =
    [
        new(GL_ALPHA, GL_UNSIGNED_BYTE, 1, GL_R8, GL_RED),
        new(GL_LUMINANCE, GL_UNSIGNED_BYTE, 1, GL_R8, GL_RED),
        new(GL_LUMINANCE_ALPHA, GL_UNSIGNED_BYTE, 2, GL_RG8, GL_RG),
        new(GL_RGB, GL_UNSIGNED_BYTE, 3, GL_RGB8, GL_RGB, new PixelBits(8, 8, 8, 0)),
        new(GL_RGB, GL_UNSIGNED_SHORT_5_6_5, 2, GL_RGB565, GL_RGB, new PixelBits(5, 6, 5, 0)),
        new(GL_RGBA, GL_UNSIGNED_BYTE, 4, GL_RGBA8, GL_RGBA, new PixelBits(8, 8, 8, 8)),
        new(GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4, 2, GL_RGBA4, GL_RGBA, new PixelBits(4, 4, 4, 4)),
        new(GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1, 2, GL_RGB5_A1, GL_RGBA, new PixelBits(5, 5, 5, 1)),

        new(GL_ALPHA, GL_FLOAT, 4, GL_R32F, GL_RED, default, WebGLExtensions.TextureFloat),
        new(GL_LUMINANCE, GL_FLOAT, 4, GL_R32F, GL_RED, default, WebGLExtensions.TextureFloat),
        new(GL_LUMINANCE_ALPHA, GL_FLOAT, 8, GL_RG32F, GL_RG, default, WebGLExtensions.TextureFloat),
        new(GL_RGB, GL_FLOAT, 12, GL_RGBA32F, GL_RGBA, default, WebGLExtensions.TextureFloat),
        new(GL_RGBA, GL_FLOAT, 16, GL_RGBA32F, GL_RGBA, default, WebGLExtensions.TextureFloat),
        new(GL_ALPHA, HalfFloatOes, 2, GL_R16F, GL_RED, default, WebGLExtensions.TextureHalfFloat),
        new(GL_LUMINANCE, HalfFloatOes, 2, GL_R16F, GL_RED, default, WebGLExtensions.TextureHalfFloat),
        new(GL_LUMINANCE_ALPHA, HalfFloatOes, 4, GL_RG16F, GL_RG, default, WebGLExtensions.TextureHalfFloat),
        new(GL_RGB, HalfFloatOes, 6, GL_RGBA16F, GL_RGBA, default, WebGLExtensions.TextureHalfFloat),
        new(GL_RGBA, HalfFloatOes, 8, GL_RGBA16F, GL_RGBA, default, WebGLExtensions.TextureHalfFloat),

        new(GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT, 2, GL_DEPTH_COMPONENT16, GL_DEPTH_COMPONENT, new PixelBits(0, 0, 0, 0, 16), WebGLExtensions.DepthTexture),
        new(GL_DEPTH_COMPONENT, GL_UNSIGNED_INT, 4, GL_DEPTH_COMPONENT24, GL_DEPTH_COMPONENT, new PixelBits(0, 0, 0, 0, 24), WebGLExtensions.DepthTexture),
        new(GL_DEPTH_STENCIL, GL_UNSIGNED_INT_24_8, 4, GL_DEPTH24_STENCIL8, GL_DEPTH_STENCIL, new PixelBits(0, 0, 0, 0, 24, 8), WebGLExtensions.DepthTexture),

        new(DxtRgb1, 0, 8, DxtRgb1, 0, default, WebGLExtensions.CompressedTextureS3tc),
        new(DxtRgba1, 0, 8, DxtRgba1, 0, default, WebGLExtensions.CompressedTextureS3tc),
        new(DxtRgba3, 0, 16, DxtRgba3, 0, default, WebGLExtensions.CompressedTextureS3tc),
        new(DxtRgba5, 0, 16, DxtRgba5, 0, default, WebGLExtensions.CompressedTextureS3tc),
    ];

    public bool IsCompressed => Type == 0;

    /// <summary>Whether it holds depths, and maybe stencil values. These have rules of their own.</summary>
    public bool IsDepth => Bits.Depth > 0;

    /// <summary>Whether the driver has four numbers for each texel, and the page three.</summary>
    public bool IsWidened => Format == GL_RGB && Layout == GL_RGBA;

    /// <summary>The size of a texel in the memory that the driver gets.</summary>
    public int DriverByteLength => IsWidened ? ByteLength / 3 * 4 : ByteLength;

    /// <summary>What the driver calls the type of the numbers.</summary>
    public uint DriverType => Type == HalfFloatOes ? GL_HALF_FLOAT : Type;

    /// <summary>Whether the last of its numbers is an alpha value.</summary>
    public bool HasAlpha => Format is GL_ALPHA or GL_LUMINANCE_ALPHA or GL_RGBA;

    /// <summary>
    /// Which of the driver's numbers a shader gets as red, green, blue and alpha. Depths come as a grey.
    /// </summary>
    public (uint Red, uint Green, uint Blue, uint Alpha) Swizzle => Format switch
    {
        GL_ALPHA => (GL_ZERO, GL_ZERO, GL_ZERO, GL_RED),
        GL_LUMINANCE or GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL => (GL_RED, GL_RED, GL_RED, GL_ONE),
        GL_LUMINANCE_ALPHA => (GL_RED, GL_RED, GL_RED, GL_GREEN),
        GL_RGB when IsWidened => (GL_RED, GL_GREEN, GL_BLUE, GL_ONE),
        _ => (GL_RED, GL_GREEN, GL_BLUE, GL_ALPHA),
    };

    /// <summary>
    /// The size of a texel for any format together with any type, also if there is no such texture. The array of a
    /// page has to be large enough even if the call is wrong for another reason.
    /// </summary>
    public static int SizeOf(uint format, uint type) => type switch
    {
        GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or GL_UNSIGNED_SHORT_5_5_5_1 => 2,
        GL_UNSIGNED_INT_24_8 => 4,
        _ => (format switch { GL_RGBA => 4, GL_RGB => 3, GL_LUMINANCE_ALPHA => 2, _ => 1 }) *
            (type switch { GL_UNSIGNED_BYTE => 1, GL_FLOAT or GL_UNSIGNED_INT => 4, _ => 2 }),
    };

    /// <summary>Whether it is the right kind of array for texels of a type.</summary>
    public static bool IsArrayFor(uint type, WebGLElementType elements) => type switch
    {
        GL_UNSIGNED_BYTE => elements is WebGLElementType.Uint8 or WebGLElementType.Uint8Clamped,
        GL_FLOAT => elements == WebGLElementType.Float32,
        GL_UNSIGNED_INT or GL_UNSIGNED_INT_24_8 => elements == WebGLElementType.Uint32,
        _ => elements == WebGLElementType.Uint16,
    };

    /// <summary>How many bytes an image of this size takes.</summary>
    public long SizeOf(int width, int height) => IsCompressed
        ? (width + 3L) / 4 * ((height + 3L) / 4) * ByteLength
        : (long)width * height * ByteLength;

    /// <summary>The format for a pair of names, or null if they do not go together.</summary>
    public static TextureFormat? Find(uint format, uint type, WebGLExtensions enabled)
    {
        foreach (TextureFormat it in s_all)
        {
            if (it.Format == format && it.Type == type && (it.Needs & ~enabled) == 0)
                return it;
        }

        return null;
    }

    /// <summary>Whether there is such a format at all, for texels that are not compressed.</summary>
    public static bool IsFormat(uint format, WebGLExtensions enabled)
    {
        foreach (TextureFormat it in s_all)
        {
            if (it.Format == format && !it.IsCompressed && (it.Needs & ~enabled) == 0)
                return true;
        }

        return false;
    }

    /// <summary>Whether there is such a type at all.</summary>
    public static bool IsType(uint type, WebGLExtensions enabled)
    {
        // With depth textures, pages may also name the types for depths alone.
        foreach (TextureFormat it in s_all)
        {
            if (it.Type == type && type != 0 && (it.Needs & ~enabled) == 0)
                return true;
        }

        return false;
    }

    /// <summary>The names of the compressed formats.</summary>
    public static uint[] CompressedFormats(WebGLExtensions enabled) =>
        [.. s_all.Where(it => it.IsCompressed && (it.Needs & ~enabled) == 0).Select(it => it.Format)];

    /// <summary>All of them, for tests.</summary>
    internal static IReadOnlyList<TextureFormat> All => s_all;
}
