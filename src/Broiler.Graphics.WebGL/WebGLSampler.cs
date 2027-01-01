using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// How shaders read from textures, apart from any texture. While one is bound to a unit, the settings of the textures
/// there do not count.
/// </summary>
public sealed class WebGLSampler : WebGLObject
{
    internal WebGLSampler(WebGLContext context, uint name) : base(context, name)
    {
    }

    internal Sampling Sampling { get; set; } = new();
}

/// <summary>How a shader gets a value between texels, outside of an image, or from a smaller version of it.</summary>
internal readonly record struct Sampling()
{
    public uint MinFilter { get; init; } = GL_NEAREST_MIPMAP_LINEAR;

    public uint MagFilter { get; init; } = GL_LINEAR;

    public uint WrapS { get; init; } = GL_REPEAT;

    public uint WrapT { get; init; } = GL_REPEAT;

    public uint WrapR { get; init; } = GL_REPEAT;

    public float MinLod { get; init; } = -1000;

    public float MaxLod { get; init; } = 1000;

    public uint CompareMode { get; init; } = GL_NONE;

    public uint CompareFunc { get; init; } = GL_LEQUAL;

    /// <summary>For the extension <c>EXT_texture_filter_anisotropic</c>.</summary>
    public float Anisotropy { get; init; } = 1;

    /// <summary>Whether smaller versions of an image count.</summary>
    public bool UsesLevels => MinFilter is not (GL_NEAREST or GL_LINEAR);

    /// <summary>Whether a value can come from more than one texel.</summary>
    public bool MixesTexels => MagFilter == GL_LINEAR || MinFilter is not (GL_NEAREST or GL_NEAREST_MIPMAP_NEAREST);

    /// <summary>Whether a shader gets the outcome of a comparison, and not the depth itself.</summary>
    public bool Compares => CompareMode == GL_COMPARE_REF_TO_TEXTURE;
}
