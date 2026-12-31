using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL;

/// <summary>The extensions that the layer knows, as a set.</summary>
[Flags]
internal enum WebGLExtensions
{
    None = 0,
    InstancedArrays = 1 << 0,
    BlendMinMax = 1 << 1,
    TextureFilterAnisotropic = 1 << 2,
    ElementIndexUint = 1 << 3,
    TextureFloat = 1 << 4,
    TextureFloatLinear = 1 << 5,
    TextureHalfFloat = 1 << 6,
    TextureHalfFloatLinear = 1 << 7,
    VertexArrayObject = 1 << 8,
    CompressedTextureS3tc = 1 << 9,
    DepthTexture = 1 << 10,
    LoseContext = 1 << 11,
    FragmentDepth = 1 << 12,
    ShaderTextureLod = 1 << 13,
    StandardDerivatives = 1 << 14,
    DebugShaders = 1 << 15,
    DrawBuffers = 1 << 16,
}

/// <summary>
/// An extension that a page has asked for with <see cref="WebGLContext.GetExtension"/>. From then on, the
/// context has the names and the methods that belong to it.
/// </summary>
public sealed class WebGLExtension
{
    internal const uint TextureMaxAnisotropy = 0x84FE;
    internal const uint MaxTextureMaxAnisotropy = 0x84FF;

    /// <summary>In the order in which <c>getSupportedExtensions</c> names them.</summary>
    private static readonly (string Name, WebGLExtensions Flag)[] s_all =
    [
        ("ANGLE_instanced_arrays", WebGLExtensions.InstancedArrays),
        ("EXT_blend_minmax", WebGLExtensions.BlendMinMax),
        ("EXT_frag_depth", WebGLExtensions.FragmentDepth),
        ("EXT_shader_texture_lod", WebGLExtensions.ShaderTextureLod),
        ("EXT_texture_filter_anisotropic", WebGLExtensions.TextureFilterAnisotropic),
        ("OES_element_index_uint", WebGLExtensions.ElementIndexUint),
        ("OES_standard_derivatives", WebGLExtensions.StandardDerivatives),
        ("OES_texture_float", WebGLExtensions.TextureFloat),
        ("OES_texture_float_linear", WebGLExtensions.TextureFloatLinear),
        ("OES_texture_half_float", WebGLExtensions.TextureHalfFloat),
        ("OES_texture_half_float_linear", WebGLExtensions.TextureHalfFloatLinear),
        ("OES_vertex_array_object", WebGLExtensions.VertexArrayObject),
        ("WEBGL_compressed_texture_s3tc", WebGLExtensions.CompressedTextureS3tc),
        ("WEBGL_debug_shaders", WebGLExtensions.DebugShaders),
        ("WEBGL_depth_texture", WebGLExtensions.DepthTexture),
        ("WEBGL_draw_buffers", WebGLExtensions.DrawBuffers),
        ("WEBGL_lose_context", WebGLExtensions.LoseContext),
    ];

    private readonly int _life;

    internal WebGLExtension(WebGLContext context, string name, WebGLExtensions flag)
    {
        Context = context;
        Name = name;
        Flag = flag;
        _life = context.Life;
    }

    /// <summary>Its name in the registry, for example <c>OES_texture_float</c>.</summary>
    public string Name { get; }

    /// <summary>
    /// Whether it is from before the context was lost. Its methods do nothing then, and the page has to ask for
    /// it again. Only <c>WEBGL_lose_context</c> stays.
    /// </summary>
    public bool IsLost => Flag != WebGLExtensions.LoseContext && _life != Context.Life;

    /// <summary>The context that has it.</summary>
    public WebGLContext Context { get; }

    internal WebGLExtensions Flag { get; }

    /// <summary>Finds an extension by its name. Whether the letters are large or small does not matter.</summary>
    internal static (string Name, WebGLExtensions Flag) Find(string name) =>
        Array.Find(s_all, it => it.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    internal static IReadOnlyList<string> NamesOf(WebGLExtensions extensions)
    {
        var names = new List<string>();
        foreach ((string name, WebGLExtensions flag) in s_all)
        {
            if (extensions.HasFlag(flag))
                names.Add(name);
        }

        return names;
    }

    /// <summary>
    /// What a driver can do. OpenGL ES 3.0 and OpenGL 4.3 both have most of it. A context has to be current.
    /// </summary>
    internal static WebGLExtensions FindSupported(GlesFunctions gl, GlslResources shaders)
    {
        IReadOnlySet<string> driver = gl.Extensions;
        WebGLExtensions found = WebGLExtensions.None;
        foreach ((_, WebGLExtensions flag) in s_all)
            found |= flag;

        // Four are the fewest that a page can count on.
        if (shaders.DrawBuffers < 4)
            found &= ~WebGLExtensions.DrawBuffers;
        if (!driver.Contains("GL_EXT_texture_filter_anisotropic") && !driver.Contains("GL_ARB_texture_filter_anisotropic"))
            found &= ~WebGLExtensions.TextureFilterAnisotropic;
        if (!gl.IsDesktop && !driver.Contains("GL_OES_texture_float_linear"))
            found &= ~WebGLExtensions.TextureFloatLinear;
        bool hasS3tc = driver.Contains("GL_EXT_texture_compression_s3tc") || (driver.Contains("GL_EXT_texture_compression_dxt1") &&
            driver.Contains("GL_ANGLE_texture_compression_dxt3") && driver.Contains("GL_ANGLE_texture_compression_dxt5"));
        return hasS3tc ? found : found & ~WebGLExtensions.CompressedTextureS3tc;
    }

    /// <summary>The ones that change what a shader may contain.</summary>
    internal static GlslExtensions InShaders(WebGLExtensions extensions) =>
        (extensions.HasFlag(WebGLExtensions.StandardDerivatives) ? GlslExtensions.StandardDerivatives : 0) |
        (extensions.HasFlag(WebGLExtensions.FragmentDepth) ? GlslExtensions.FragmentDepth : 0) |
        (extensions.HasFlag(WebGLExtensions.ShaderTextureLod) ? GlslExtensions.ShaderTextureLod : 0) |
        (extensions.HasFlag(WebGLExtensions.DrawBuffers) ? GlslExtensions.DrawBuffers : 0);
}
