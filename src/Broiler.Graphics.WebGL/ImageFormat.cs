using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>How many bits a pixel has for what.</summary>
internal readonly record struct PixelBits(int Red, int Green, int Blue, int Alpha, int Depth = 0, int Stencil = 0)
{
    /// <summary>All bits together.</summary>
    public int Sum => Red + Green + Blue + Alpha + Depth + Stencil;
}

/// <summary>
/// What an image of a texture or a renderbuffer keeps for each pixel, and what the driver is asked to keep.
/// </summary>
/// <remarks>
/// The driver is always told how many bits it has to keep, because left to itself it may drop some. Luminance and alpha are
/// gone from desktop OpenGL, so they become red and green, and the texture hands them out in the right places (architecture,
/// D-1). In WebGL 1, three floating-point numbers get a fourth one that no shader sees, because OpenGL ES makes smaller
/// versions only of texels that it could also draw.
/// </remarks>
/// <param name="Name">What a page calls it, for example <c>LUMINANCE</c> or <c>RGBA8</c>.</param>
/// <param name="Storage">What the driver keeps.</param>
/// <param name="Bits">The bits of a pixel.</param>
/// <param name="Layouts">How texels for it can lie in memory. The first one is the usual one.</param>
internal sealed record ImageFormat(uint Name, uint Storage, PixelBits Bits, params TexelLayout[] Layouts)
{
    private const WebGLExtensions AnyFloats = WebGLExtensions.ColorBufferFloat | WebGLExtensions.ColorBufferHalfFloat;

    private const uint R16 = 0x822A;
    private const uint Rg16 = 0x822C;
    private const uint Rgb16 = 0x8054;
    private const uint Rgba16 = 0x805B;
    private const uint R16Snorm = 0x8F98;
    private const uint Rg16Snorm = 0x8F99;
    private const uint Rgb16Snorm = 0x8F9A;
    private const uint Rgba16Snorm = 0x8F9B;

    private static readonly (int Width, int Height)[] s_sizesOfAstc =
        [(4, 4), (5, 4), (5, 5), (6, 5), (6, 6), (8, 5), (8, 6), (8, 8), (10, 5), (10, 6), (10, 8), (10, 10), (12, 10), (12, 12)];

    /// <summary>The textures of WebGL 1. There, a name stands for several formats, and the type decides.</summary>
    private static readonly ImageFormat[] s_ofWebGL1 =
    [
        new(GL_ALPHA, GL_R8, new PixelBits(0, 0, 0, 8), new TexelLayout(GL_ALPHA, GL_UNSIGNED_BYTE, 1, GL_RED)) { IsFilterable = true },
        new(GL_LUMINANCE, GL_R8, default, new TexelLayout(GL_LUMINANCE, GL_UNSIGNED_BYTE, 1, GL_RED)) { IsFilterable = true },
        new(GL_LUMINANCE_ALPHA, GL_RG8, new PixelBits(0, 0, 0, 8), new TexelLayout(GL_LUMINANCE_ALPHA, GL_UNSIGNED_BYTE, 2, GL_RG)) { IsFilterable = true },
        new(GL_RGB, GL_RGB8, new PixelBits(8, 8, 8, 0), new TexelLayout(GL_RGB, GL_UNSIGNED_BYTE, 3, GL_RGB)) { IsFilterable = true, IsRenderable = true },
        new(GL_RGB, GL_RGB565, new PixelBits(5, 6, 5, 0), new TexelLayout(GL_RGB, GL_UNSIGNED_SHORT_5_6_5, 2, GL_RGB)) { IsFilterable = true, IsRenderable = true },
        new(GL_RGBA, GL_RGBA8, new PixelBits(8, 8, 8, 8), new TexelLayout(GL_RGBA, GL_UNSIGNED_BYTE, 4, GL_RGBA)) { IsFilterable = true, IsRenderable = true },
        new(GL_RGBA, GL_RGBA4, new PixelBits(4, 4, 4, 4), new TexelLayout(GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4, 2, GL_RGBA)) { IsFilterable = true, IsRenderable = true },
        new(GL_RGBA, GL_RGB5_A1, new PixelBits(5, 5, 5, 1), new TexelLayout(GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1, 2, GL_RGBA)) { IsFilterable = true, IsRenderable = true },

        Floats(GL_ALPHA, GL_R32F, new TexelLayout(GL_ALPHA, GL_FLOAT, 4, GL_RED)),
        Floats(GL_LUMINANCE, GL_R32F, new TexelLayout(GL_LUMINANCE, GL_FLOAT, 4, GL_RED)),
        Floats(GL_LUMINANCE_ALPHA, GL_RG32F, new TexelLayout(GL_LUMINANCE_ALPHA, GL_FLOAT, 8, GL_RG)),
        Floats(GL_RGB, GL_RGBA32F, new TexelLayout(GL_RGB, GL_FLOAT, 12, GL_RGBA)),
        Floats(GL_RGBA, GL_RGBA32F, new TexelLayout(GL_RGBA, GL_FLOAT, 16, GL_RGBA)) with { Bits = new PixelBits(32, 32, 32, 32), DrawnBy = WebGLExtensions.ColorBufferFloat },
        Halves(GL_ALPHA, GL_R16F, new TexelLayout(GL_ALPHA, TexelLayout.HalfFloatOes, 2, GL_RED)),
        Halves(GL_LUMINANCE, GL_R16F, new TexelLayout(GL_LUMINANCE, TexelLayout.HalfFloatOes, 2, GL_RED)),
        Halves(GL_LUMINANCE_ALPHA, GL_RG16F, new TexelLayout(GL_LUMINANCE_ALPHA, TexelLayout.HalfFloatOes, 4, GL_RG)),
        Halves(GL_RGB, GL_RGBA16F, new TexelLayout(GL_RGB, TexelLayout.HalfFloatOes, 6, GL_RGBA)),
        Halves(GL_RGBA, GL_RGBA16F, new TexelLayout(GL_RGBA, TexelLayout.HalfFloatOes, 8, GL_RGBA)) with { Bits = new PixelBits(16, 16, 16, 16), DrawnBy = WebGLExtensions.ColorBufferHalfFloat },

        Depths(GL_DEPTH_COMPONENT, GL_DEPTH_COMPONENT16, new PixelBits(0, 0, 0, 0, 16), GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT) with { Needs = WebGLExtensions.DepthTexture },
        Depths(GL_DEPTH_COMPONENT, GL_DEPTH_COMPONENT24, new PixelBits(0, 0, 0, 0, 24), GL_DEPTH_COMPONENT, GL_UNSIGNED_INT) with { Needs = WebGLExtensions.DepthTexture },
        Depths(GL_DEPTH_STENCIL, GL_DEPTH24_STENCIL8, new PixelBits(0, 0, 0, 0, 24, 8), GL_DEPTH_STENCIL, GL_UNSIGNED_INT_24_8) with { Needs = WebGLExtensions.DepthTexture },
    ];

    /// <summary>
    /// What can become of an image in WebGL 2 (OpenGL ES 3.0, tables 3.2, 3.3, 3.13 and 3.14). The names with a size come
    /// first. Each of them stands for one format.
    /// </summary>
    private static readonly ImageFormat[] s_ofWebGL2 =
    [
        Numbers(GL_R8, GL_RED, 8, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true },
        Numbers(GL_RG8, GL_RG, 8, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true },
        Numbers(GL_RGB8, GL_RGB, 8, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true },
        Numbers(GL_RGBA8, GL_RGBA, 8, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true },
        Numbers(GL_SRGB8, GL_RGB, 8, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsSrgb = true },
        Numbers(GL_SRGB8_ALPHA8, GL_RGBA, 8, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true, IsSrgb = true },
        Numbers(GL_R8_SNORM, GL_RED, 8, GL_BYTE) with { IsFilterable = true, ComponentType = GL_SIGNED_NORMALIZED },
        Numbers(GL_RG8_SNORM, GL_RG, 8, GL_BYTE) with { IsFilterable = true, ComponentType = GL_SIGNED_NORMALIZED },
        Numbers(GL_RGB8_SNORM, GL_RGB, 8, GL_BYTE) with { IsFilterable = true, ComponentType = GL_SIGNED_NORMALIZED },
        Numbers(GL_RGBA8_SNORM, GL_RGBA, 8, GL_BYTE) with { IsFilterable = true, ComponentType = GL_SIGNED_NORMALIZED },

        Sized(GL_RGB565, new PixelBits(5, 6, 5, 0), GL_RGB, GL_UNSIGNED_SHORT_5_6_5, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true },
        Sized(GL_RGBA4, new PixelBits(4, 4, 4, 4), GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4, GL_UNSIGNED_BYTE) with { IsFilterable = true, IsRenderable = true },
        Sized(GL_RGB5_A1, new PixelBits(5, 5, 5, 1), GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1, GL_UNSIGNED_BYTE, GL_UNSIGNED_INT_2_10_10_10_REV) with { IsFilterable = true, IsRenderable = true },
        Sized(GL_RGB10_A2, new PixelBits(10, 10, 10, 2), GL_RGBA, GL_UNSIGNED_INT_2_10_10_10_REV) with { IsFilterable = true, IsRenderable = true },

        Numbers(GL_R16F, GL_RED, 16, GL_HALF_FLOAT, GL_FLOAT) with { IsFilterable = true, ComponentType = GL_FLOAT, DrawnBy = AnyFloats },
        Numbers(GL_RG16F, GL_RG, 16, GL_HALF_FLOAT, GL_FLOAT) with { IsFilterable = true, ComponentType = GL_FLOAT, DrawnBy = AnyFloats },
        Numbers(GL_RGB16F, GL_RGB, 16, GL_HALF_FLOAT, GL_FLOAT) with { IsFilterable = true, ComponentType = GL_FLOAT },
        Numbers(GL_RGBA16F, GL_RGBA, 16, GL_HALF_FLOAT, GL_FLOAT) with { IsFilterable = true, ComponentType = GL_FLOAT, DrawnBy = AnyFloats },
        Numbers(GL_R32F, GL_RED, 32, GL_FLOAT) with { FilteredBy = WebGLExtensions.TextureFloatLinear, ComponentType = GL_FLOAT, DrawnBy = WebGLExtensions.ColorBufferFloat },
        Numbers(GL_RG32F, GL_RG, 32, GL_FLOAT) with { FilteredBy = WebGLExtensions.TextureFloatLinear, ComponentType = GL_FLOAT, DrawnBy = WebGLExtensions.ColorBufferFloat },
        Numbers(GL_RGB32F, GL_RGB, 32, GL_FLOAT) with { FilteredBy = WebGLExtensions.TextureFloatLinear, ComponentType = GL_FLOAT },
        Numbers(GL_RGBA32F, GL_RGBA, 32, GL_FLOAT) with { FilteredBy = WebGLExtensions.TextureFloatLinear, ComponentType = GL_FLOAT, DrawnBy = WebGLExtensions.ColorBufferFloat },
        Sized(GL_R11F_G11F_B10F, new PixelBits(11, 11, 10, 0), GL_RGB, GL_UNSIGNED_INT_10F_11F_11F_REV, GL_HALF_FLOAT, GL_FLOAT) with { IsFilterable = true, ComponentType = GL_FLOAT, DrawnBy = WebGLExtensions.ColorBufferFloat },
        Sized(GL_RGB9_E5, new PixelBits(9, 9, 9, 0), GL_RGB, GL_UNSIGNED_INT_5_9_9_9_REV, GL_HALF_FLOAT, GL_FLOAT) with { IsFilterable = true, ComponentType = GL_FLOAT },

        .. Fractions16(R16, R16Snorm, GL_RED),
        .. Fractions16(Rg16, Rg16Snorm, GL_RG),
        .. Fractions16(Rgb16, Rgb16Snorm, GL_RGB),
        .. Fractions16(Rgba16, Rgba16Snorm, GL_RGBA),

        .. Integers(GL_R8I, GL_R8UI, GL_RED_INTEGER, 8, GL_BYTE, GL_UNSIGNED_BYTE),
        .. Integers(GL_R16I, GL_R16UI, GL_RED_INTEGER, 16, GL_SHORT, GL_UNSIGNED_SHORT),
        .. Integers(GL_R32I, GL_R32UI, GL_RED_INTEGER, 32, GL_INT, GL_UNSIGNED_INT),
        .. Integers(GL_RG8I, GL_RG8UI, GL_RG_INTEGER, 8, GL_BYTE, GL_UNSIGNED_BYTE),
        .. Integers(GL_RG16I, GL_RG16UI, GL_RG_INTEGER, 16, GL_SHORT, GL_UNSIGNED_SHORT),
        .. Integers(GL_RG32I, GL_RG32UI, GL_RG_INTEGER, 32, GL_INT, GL_UNSIGNED_INT),
        .. Integers(GL_RGB8I, GL_RGB8UI, GL_RGB_INTEGER, 8, GL_BYTE, GL_UNSIGNED_BYTE),
        .. Integers(GL_RGB16I, GL_RGB16UI, GL_RGB_INTEGER, 16, GL_SHORT, GL_UNSIGNED_SHORT),
        .. Integers(GL_RGB32I, GL_RGB32UI, GL_RGB_INTEGER, 32, GL_INT, GL_UNSIGNED_INT),
        .. Integers(GL_RGBA8I, GL_RGBA8UI, GL_RGBA_INTEGER, 8, GL_BYTE, GL_UNSIGNED_BYTE),
        .. Integers(GL_RGBA16I, GL_RGBA16UI, GL_RGBA_INTEGER, 16, GL_SHORT, GL_UNSIGNED_SHORT),
        .. Integers(GL_RGBA32I, GL_RGBA32UI, GL_RGBA_INTEGER, 32, GL_INT, GL_UNSIGNED_INT),
        Sized(GL_RGB10_A2UI, new PixelBits(10, 10, 10, 2), GL_RGBA_INTEGER, GL_UNSIGNED_INT_2_10_10_10_REV) with { IsRenderable = true, ComponentType = GL_UNSIGNED_INT },

        Depths(GL_DEPTH_COMPONENT16, GL_DEPTH_COMPONENT16, new PixelBits(0, 0, 0, 0, 16), GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT, GL_UNSIGNED_INT),
        Depths(GL_DEPTH_COMPONENT24, GL_DEPTH_COMPONENT24, new PixelBits(0, 0, 0, 0, 24), GL_DEPTH_COMPONENT, GL_UNSIGNED_INT),
        Depths(GL_DEPTH_COMPONENT32F, GL_DEPTH_COMPONENT32F, new PixelBits(0, 0, 0, 0, 32), GL_DEPTH_COMPONENT, GL_FLOAT) with { ComponentType = GL_FLOAT },
        Depths(GL_DEPTH24_STENCIL8, GL_DEPTH24_STENCIL8, new PixelBits(0, 0, 0, 0, 24, 8), GL_DEPTH_STENCIL, GL_UNSIGNED_INT_24_8),
        Depths(GL_DEPTH32F_STENCIL8, GL_DEPTH32F_STENCIL8, new PixelBits(0, 0, 0, 0, 32, 8), GL_DEPTH_STENCIL, GL_FLOAT_32_UNSIGNED_INT_24_8_REV) with { ComponentType = GL_FLOAT },

        .. s_ofWebGL1.Where(it => it.Needs == WebGLExtensions.None).Select(TakingBytes),
    ];

    /// <summary>Blocks of texels. Both versions of WebGL have the same ones.</summary>
    private static readonly ImageFormat[] s_compressed =
    [
        // S3TC: red, green and blue, then with one bit, four bits or eight bits for alpha. The second four are sRGB.
        Blocks(0x83F0, 8, WebGLExtensions.CompressedTextureS3tc) with { NeedsWholeBlocks = true },
        Blocks(0x83F1, 8, WebGLExtensions.CompressedTextureS3tc) with { NeedsWholeBlocks = true },
        Blocks(0x83F2, 16, WebGLExtensions.CompressedTextureS3tc) with { NeedsWholeBlocks = true },
        Blocks(0x83F3, 16, WebGLExtensions.CompressedTextureS3tc) with { NeedsWholeBlocks = true },
        Blocks(0x8C4C, 8, WebGLExtensions.CompressedTextureS3tcSrgb) with { NeedsWholeBlocks = true },
        Blocks(0x8C4D, 8, WebGLExtensions.CompressedTextureS3tcSrgb) with { NeedsWholeBlocks = true },
        Blocks(0x8C4E, 16, WebGLExtensions.CompressedTextureS3tcSrgb) with { NeedsWholeBlocks = true },
        Blocks(0x8C4F, 16, WebGLExtensions.CompressedTextureS3tcSrgb) with { NeedsWholeBlocks = true },

        // BPTC: four numbers, the same as sRGB, and three floats with a sign and without
        Blocks(0x8E8C, 16, WebGLExtensions.CompressedTextureBptc) with { NeedsWholeBlocks = true, CanBeDeep = true },
        Blocks(0x8E8D, 16, WebGLExtensions.CompressedTextureBptc) with { NeedsWholeBlocks = true, CanBeDeep = true },
        Blocks(0x8E8E, 16, WebGLExtensions.CompressedTextureBptc) with { NeedsWholeBlocks = true, CanBeDeep = true },
        Blocks(0x8E8F, 16, WebGLExtensions.CompressedTextureBptc) with { NeedsWholeBlocks = true, CanBeDeep = true },

        // RGTC: one number without a sign and with one, and two of them
        Blocks(0x8DBB, 8, WebGLExtensions.CompressedTextureRgtc) with { NeedsWholeBlocks = true },
        Blocks(0x8DBC, 8, WebGLExtensions.CompressedTextureRgtc) with { NeedsWholeBlocks = true },
        Blocks(0x8DBD, 16, WebGLExtensions.CompressedTextureRgtc) with { NeedsWholeBlocks = true },
        Blocks(0x8DBE, 16, WebGLExtensions.CompressedTextureRgtc) with { NeedsWholeBlocks = true },

        // ETC2 and EAC: one number, two, three, three with one bit for alpha, and four
        .. ((uint[])[GL_COMPRESSED_R11_EAC, GL_COMPRESSED_SIGNED_R11_EAC, GL_COMPRESSED_RGB8_ETC2, GL_COMPRESSED_SRGB8_ETC2, GL_COMPRESSED_RGB8_PUNCHTHROUGH_ALPHA1_ETC2, GL_COMPRESSED_SRGB8_PUNCHTHROUGH_ALPHA1_ETC2])
            .Select(it => Blocks(it, 8, WebGLExtensions.CompressedTextureEtc)),
        .. ((uint[])[GL_COMPRESSED_RG11_EAC, GL_COMPRESSED_SIGNED_RG11_EAC, GL_COMPRESSED_RGBA8_ETC2_EAC, GL_COMPRESSED_SRGB8_ALPHA8_ETC2_EAC])
            .Select(it => Blocks(it, 16, WebGLExtensions.CompressedTextureEtc)),

        // ASTC: blocks of many sizes that all take 16 bytes, once more as sRGB
        .. ((uint[])[0x93B0, 0x93D0]).SelectMany(first => s_sizesOfAstc.Select((size, i) => Blocks(first + (uint)i, 16, WebGLExtensions.CompressedTextureAstc, size.Width, size.Height))),
    ];

    /// <summary>
    /// What a renderbuffer can have in WebGL 1. Drivers do not like a stencil buffer alone, so it comes with depths that are
    /// not attached.
    /// </summary>
    private static readonly ImageFormat[] s_renderbuffersOfWebGL1 =
    [
        Sized(GL_RGBA4, new PixelBits(4, 4, 4, 4), GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4) with { IsRenderable = true },
        Sized(GL_RGB565, new PixelBits(5, 6, 5, 0), GL_RGB, GL_UNSIGNED_SHORT_5_6_5) with { IsRenderable = true },
        Sized(GL_RGB5_A1, new PixelBits(5, 5, 5, 1), GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1) with { IsRenderable = true },
        new(GL_DEPTH_COMPONENT16, GL_DEPTH_COMPONENT16, new PixelBits(0, 0, 0, 0, 16)) { IsRenderable = true },
        new(GL_STENCIL_INDEX8, GL_DEPTH24_STENCIL8, new PixelBits(0, 0, 0, 0, 0, 8)) { IsRenderable = true },
        new(GL_DEPTH_STENCIL, GL_DEPTH24_STENCIL8, new PixelBits(0, 0, 0, 0, 24, 8)) { IsRenderable = true },
        Sized(GL_RGBA16F, new PixelBits(16, 16, 16, 16), GL_RGBA, TexelLayout.HalfFloatOes) with { Needs = WebGLExtensions.ColorBufferHalfFloat, IsRenderable = true, ComponentType = GL_FLOAT },
        Sized(GL_RGBA32F, new PixelBits(32, 32, 32, 32), GL_RGBA, GL_FLOAT) with { Needs = WebGLExtensions.ColorBufferFloat, IsRenderable = true, ComponentType = GL_FLOAT },

        // A page can ask for this, but has to find out whether it can draw into it. It cannot, as not all drivers can.
        new(GL_RGB16F, GL_RGBA16F, new PixelBits(16, 16, 16, 0), new TexelLayout(GL_RGB, TexelLayout.HalfFloatOes, 6, GL_RGBA)) { Needs = WebGLExtensions.ColorBufferHalfFloat, ComponentType = GL_FLOAT },
    ];

    /// <summary>In WebGL 2, these are everything that can be drawn into and has a size in its name, and two names of old.</summary>
    private static readonly ImageFormat[] s_renderbuffersOfWebGL2 =
        [.. s_ofWebGL2.Where(it => it.IsSized), .. s_renderbuffersOfWebGL1.Where(it => it.Name is GL_STENCIL_INDEX8 or GL_DEPTH_STENCIL)];

    /// <summary>What the numbers are, in the words of OpenGL.</summary>
    public uint ComponentType { get; init; } = GL_UNSIGNED_NORMALIZED;

    /// <summary>Whether a framebuffer can use it at all, as colours or as depths and stencil values.</summary>
    public bool IsRenderable { get; init; }

    /// <summary>The extensions with which it can, if it cannot by itself. One of them is enough.</summary>
    public WebGLExtensions DrawnBy { get; init; }

    /// <summary>Whether a shader can get a mixture of texels.</summary>
    public bool IsFilterable { get; init; }

    /// <summary>The extension with which it can, if it cannot by itself.</summary>
    public WebGLExtensions FilteredBy { get; init; }

    /// <summary>Whether the colours are kept as sRGB. Shaders and blending see linear ones.</summary>
    public bool IsSrgb { get; init; }

    /// <summary>The extension that a page has to ask for first.</summary>
    public WebGLExtensions Needs { get; init; }

    /// <summary>The bytes of a block of texels, or 0 if the texels are not compressed.</summary>
    public int BlockLength { get; private init; }

    /// <summary>How many texels lie beside each other in a block.</summary>
    public int BlockWidth { get; private init; } = 1;

    /// <summary>How many lie above each other.</summary>
    public int BlockHeight { get; private init; } = 1;

    public bool IsCompressed => BlockLength > 0;

    /// <summary>Whether the first level has to consist of whole blocks. Formats for phones do not want that.</summary>
    public bool NeedsWholeBlocks { get; private init; }

    /// <summary>Whether a texture with three dimensions can have these blocks.</summary>
    public bool CanBeDeep { get; private init; }

    /// <summary>Whether it holds depths, and maybe stencil values. These have rules of their own.</summary>
    public bool IsDepth => Bits.Depth > 0 || Bits.Stencil > 0;

    /// <summary>What a shader gets from it or writes into it.</summary>
    public NumberKind Kind => ComponentType switch
    {
        GL_INT => NumberKind.Signed,
        GL_UNSIGNED_INT => NumberKind.Unsigned,
        _ => NumberKind.Float,
    };

    /// <summary>
    /// Whether the name says how many bits there are. Without that, OpenGL ES 3.0 is more lenient, because pages for
    /// WebGL 1 know nothing else.
    /// </summary>
    public bool IsSized => Name is not (GL_ALPHA or GL_LUMINANCE or GL_LUMINANCE_ALPHA or GL_RGB or GL_RGBA or GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL);

    /// <summary>The numbers that it has: <c>RED</c>, <c>RG</c> and so on, without the word for integers.</summary>
    public uint Base => Layouts.Length == 0 ? GL_NONE : Layouts[0].Format switch
    {
        GL_RED_INTEGER => GL_RED,
        GL_RG_INTEGER => GL_RG,
        GL_RGB_INTEGER => GL_RGB,
        GL_RGBA_INTEGER => GL_RGBA,
        var format => format,
    };

    /// <summary>
    /// What a page can read for a framebuffer with such colours, besides the one format that always works. Each driver would
    /// choose something else here, so the layer decides, and does it the same way as Chromium.
    /// </summary>
    public (uint Format, uint Type) ReadFormat => Layouts[0] is { Format: GL_RGB, Type: GL_UNSIGNED_BYTE } ? (GL_RGBA, GL_UNSIGNED_BYTE) : (Layouts[0].Format, Layouts[0].Type);

    /// <summary>The format in which every driver hands out such colours (OpenGL ES 3.0, 4.3.2).</summary>
    public (uint Format, uint Type) UsualReadFormat => ComponentType switch
    {
        GL_INT => (GL_RGBA_INTEGER, GL_INT),
        GL_UNSIGNED_INT => (GL_RGBA_INTEGER, GL_UNSIGNED_INT),
        GL_FLOAT => (GL_RGBA, GL_FLOAT),
        _ => (GL_RGBA, HasLongFractions ? GL_UNSIGNED_SHORT : GL_UNSIGNED_BYTE),
    };

    /// <summary>Whether it has fractions with 16 bits. These can also be read as bytes.</summary>
    public bool HasLongFractions => ComponentType == GL_UNSIGNED_NORMALIZED && Bits.Red == 16;

    /// <summary>
    /// Which of the driver's numbers a shader gets as red, green, blue and alpha. In WebGL 1, depths come as a grey.
    /// </summary>
    public (uint Red, uint Green, uint Blue, uint Alpha) Swizzle => Name switch
    {
        GL_ALPHA => (GL_ZERO, GL_ZERO, GL_ZERO, GL_RED),
        GL_LUMINANCE or GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL => (GL_RED, GL_RED, GL_RED, GL_ONE),
        GL_LUMINANCE_ALPHA => (GL_RED, GL_RED, GL_RED, GL_GREEN),
        GL_RGB when Layouts[0].IsWidened => (GL_RED, GL_GREEN, GL_BLUE, GL_ONE),
        _ => (GL_RED, GL_GREEN, GL_BLUE, GL_ALPHA),
    };

    /// <summary>
    /// Whether two images can be levels of one texture. A name without a size means the same as the format that it gets
    /// (OpenGL ES 3.0, table 3.12).
    /// </summary>
    public bool IsLike(ImageFormat other) => this == other || (Storage == other.Storage && Swizzle == other.Swizzle && Layouts[0].IsWidened == other.Layouts[0].IsWidened);

    /// <summary>Whether a shader can get a mixture of texels on a context with these extensions.</summary>
    public bool CanFilter(WebGLExtensions enabled) => IsFilterable || (FilteredBy & enabled) != 0;

    /// <summary>Whether a framebuffer can use it on a context with these extensions.</summary>
    public bool CanDraw(WebGLExtensions enabled) => IsRenderable || (DrawnBy & enabled) != 0;

    /// <summary>
    /// Whether an image on a level can have this width and this height, as far as the blocks are concerned. A smaller version
    /// belongs to a first level, and that one has to consist of whole blocks.
    /// </summary>
    public bool HasWholeBlocks(int level, int width, int height) =>
        !NeedsWholeBlocks || (((long)width << level) % BlockWidth == 0 && ((long)height << level) % BlockHeight == 0);

    /// <summary>How many bytes an image of this size takes.</summary>
    public long SizeOf(int width, int height, int depth = 1) => IsCompressed
        ? (width + BlockWidth - 1L) / BlockWidth * ((height + BlockHeight - 1L) / BlockHeight) * depth * BlockLength
        : (long)width * height * depth * (Layouts.Length > 0 ? Layouts[0].ByteLength : Storage == GL_DEPTH24_STENCIL8 ? 4 : 2);

    /// <summary>How texels with these names lie in memory, or null if the format cannot have any like that.</summary>
    public TexelLayout? FindLayout(uint format, uint type)
    {
        foreach (TexelLayout layout in Layouts)
        {
            if (layout.Format == format && layout.Type == type)
                return layout;
        }

        return null;
    }

    /// <summary>The format for three names, or null if they do not go together.</summary>
    public static ImageFormat? Find(bool isWebGL2, uint name, uint format, uint type, WebGLExtensions enabled)
    {
        // Pages upload textures while they draw. So none of these searches may leave anything for the garbage collector.
        foreach (ImageFormat found in Table(isWebGL2))
        {
            if (found.Name == name && found.IsIn(enabled) && found.FindLayout(format, type) is not null)
                return found;
        }

        return null;
    }

    /// <summary>The format of WebGL 2 with a size in its name, or null if there is none.</summary>
    public static ImageFormat? FindSized(uint name, WebGLExtensions enabled) => Find(s_ofWebGL2, name, enabled) is { IsSized: true } found ? found : null;

    public static ImageFormat? FindCompressed(uint name, WebGLExtensions enabled) => Find(s_compressed, name, enabled);

    /// <summary>What a renderbuffer can have. In WebGL 2, the caller has to look whether the format can be drawn into.</summary>
    public static ImageFormat? FindForRenderbuffer(bool isWebGL2, uint name, WebGLExtensions enabled) => Find(isWebGL2 ? s_renderbuffersOfWebGL2 : s_renderbuffersOfWebGL1, name, enabled);

    /// <summary>Whether a page can name this as the internal format of an image that is not compressed.</summary>
    public static bool IsName(bool isWebGL2, uint name, WebGLExtensions enabled) => Find(Table(isWebGL2), name, enabled) is not null;

    /// <summary>Whether there is such a format for texels in memory at all.</summary>
    public static bool IsFormat(bool isWebGL2, uint format, WebGLExtensions enabled)
    {
        foreach (ImageFormat found in Table(isWebGL2))
        {
            foreach (TexelLayout layout in found.Layouts)
            {
                if (layout.Format == format && found.IsIn(enabled))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Whether there is such a type for texels in memory at all.</summary>
    public static bool IsType(bool isWebGL2, uint type, WebGLExtensions enabled)
    {
        foreach (ImageFormat found in Table(isWebGL2))
        {
            foreach (TexelLayout layout in found.Layouts)
            {
                if (layout.Type == type && found.IsIn(enabled))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether an image or a canvas can go into this format of WebGL 2. Those have bytes, and nobody knows what to make of
    /// them where numbers have a sign or more bits (WebGL 2.0, 4.7.6).
    /// </summary>
    public static bool TakesPictures(uint name) => Find(s_ofWebGL2, name, WebGLExtensions.None) is { IsDepth: false } found &&
        (found.ComponentType is GL_UNSIGNED_NORMALIZED or GL_FLOAT || (found.ComponentType == GL_UNSIGNED_INT && found.Bits.Red == 8));

    /// <summary>The names of the compressed formats.</summary>
    public static uint[] CompressedNames(WebGLExtensions enabled) => [.. s_compressed.Where(it => it.IsIn(enabled)).Select(it => it.Name)];

    /// <summary>All formats for textures, for tests.</summary>
    internal static IReadOnlyList<ImageFormat> All(bool isWebGL2) => [.. Table(isWebGL2), .. s_compressed];

    private static ImageFormat[] Table(bool isWebGL2) => isWebGL2 ? s_ofWebGL2 : s_ofWebGL1;

    private static ImageFormat? Find(ImageFormat[] table, uint name, WebGLExtensions enabled)
    {
        foreach (ImageFormat found in table)
        {
            if (found.Name == name && found.IsIn(enabled))
                return found;
        }

        return null;
    }

    private bool IsIn(WebGLExtensions enabled) => (Needs & ~enabled) == 0;

    /// <summary>A format with a size, whose numbers can have several types in memory. The first one fits exactly.</summary>
    private static ImageFormat Sized(uint name, PixelBits bits, uint format, params uint[] types) =>
        new(name, name, bits, [.. types.Select(type => new TexelLayout(format, type, TexelLayout.SizeOf(format, type), format))]);

    /// <summary>The same for numbers that all have equally many bits.</summary>
    private static ImageFormat Numbers(uint name, uint format, int bits, params uint[] types)
    {
        int count = TexelLayout.NumbersOf(format);
        return Sized(name, new PixelBits(bits, count > 1 ? bits : 0, count > 2 ? bits : 0, count > 3 ? bits : 0), format, types);
    }

    /// <summary>
    /// The same format for WebGL 2, where a page can replace a part of an image by bytes even if all its colours share two
    /// bytes. For a whole new image, bytes still mean eight bits for each colour, because that format comes first.
    /// </summary>
    private static ImageFormat TakingBytes(ImageFormat format) => format.Storage switch
    {
        GL_RGB565 => format with { Layouts = [.. format.Layouts, new TexelLayout(GL_RGB, GL_UNSIGNED_BYTE, 3, GL_RGB)] },
        GL_RGBA4 or GL_RGB5_A1 => format with { Layouts = [.. format.Layouts, new TexelLayout(GL_RGBA, GL_UNSIGNED_BYTE, 4, GL_RGBA)] },
        _ => format,
    };

    /// <summary>Whole numbers, with a sign and without. Three of them cannot be drawn into.</summary>
    private static ImageFormat[] Integers(uint signed, uint unsigned, uint format, int bits, uint signedType, uint unsignedType) =>
    [
        Numbers(signed, format, bits, signedType) with { IsRenderable = format != GL_RGB_INTEGER, ComponentType = GL_INT },
        Numbers(unsigned, format, bits, unsignedType) with { IsRenderable = format != GL_RGB_INTEGER, ComponentType = GL_UNSIGNED_INT },
    ];

    private static ImageFormat Depths(uint name, uint storage, PixelBits bits, uint format, params uint[] types) =>
        new(name, storage, bits, [.. types.Select(type => new TexelLayout(format, type, TexelLayout.SizeOf(format, type), format))]) { IsRenderable = true };

    private static ImageFormat Floats(uint name, uint storage, TexelLayout layout) => new(name, storage, default, layout) { Needs = WebGLExtensions.TextureFloat, FilteredBy = WebGLExtensions.TextureFloatLinear, ComponentType = GL_FLOAT };

    private static ImageFormat Halves(uint name, uint storage, TexelLayout layout) => new(name, storage, default, layout) { Needs = WebGLExtensions.TextureHalfFloat, FilteredBy = WebGLExtensions.TextureHalfFloatLinear, ComponentType = GL_FLOAT };

    /// <summary>Fractions with 16 bits, without a sign and with one. Only some of the first kind can be drawn into.</summary>
    private static ImageFormat[] Fractions16(uint unsigned, uint signed, uint format) =>
    [
        Numbers(unsigned, format, 16, GL_UNSIGNED_SHORT) with { Needs = WebGLExtensions.TextureNorm16, IsFilterable = true, IsRenderable = format != GL_RGB },
        Numbers(signed, format, 16, GL_SHORT) with { Needs = WebGLExtensions.TextureNorm16, IsFilterable = true, ComponentType = GL_SIGNED_NORMALIZED },
    ];

    private static ImageFormat Blocks(uint name, int length, WebGLExtensions needs, int width = 4, int height = 4) =>
        new(name, name, default, new TexelLayout(name, 0, length, name)) { BlockLength = length, BlockWidth = width, BlockHeight = height, IsFilterable = true, Needs = needs };
}
