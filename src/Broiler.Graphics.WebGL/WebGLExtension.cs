using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL;

/// <summary>The extensions that the layer knows, as a set.</summary>
[Flags]
internal enum WebGLExtensions : ulong
{
    None = 0,
    InstancedArrays = 1UL << 0,
    BlendMinMax = 1UL << 1,
    TextureFilterAnisotropic = 1UL << 2,
    ElementIndexUint = 1UL << 3,
    TextureFloat = 1UL << 4,
    TextureFloatLinear = 1UL << 5,
    TextureHalfFloat = 1UL << 6,
    TextureHalfFloatLinear = 1UL << 7,
    VertexArrayObject = 1UL << 8,
    CompressedTextureS3tc = 1UL << 9,
    DepthTexture = 1UL << 10,
    LoseContext = 1UL << 11,
    FragmentDepth = 1UL << 12,
    ShaderTextureLod = 1UL << 13,
    StandardDerivatives = 1UL << 14,
    DebugShaders = 1UL << 15,
    DrawBuffers = 1UL << 16,

    /// <summary>Colours with 32 bits. The two versions of WebGL have different names for this.</summary>
    ColorBufferFloat = 1UL << 17,
    ColorBufferHalfFloat = 1UL << 18,
    DisjointTimerQuery = 1UL << 19,
    FloatBlend = 1UL << 20,
    CompressedTextureBptc = 1UL << 21,
    CompressedTextureRgtc = 1UL << 22,
    TextureNorm16 = 1UL << 23,
    ParallelShaderCompile = 1UL << 24,
    DrawBuffersIndexed = 1UL << 25,
    CompressedTextureAstc = 1UL << 26,
    CompressedTextureEtc = 1UL << 27,
    CompressedTextureS3tcSrgb = 1UL << 28,
    MultiDraw = 1UL << 29,
    DebugRendererInfo = 1UL << 30,
}

/// <summary>
/// An extension that a page has asked for with <see cref="WebGLContext.GetExtension"/>. From then on, the
/// context has the names and the methods that belong to it.
/// </summary>
public sealed class WebGLExtension
{
    internal const uint TextureMaxAnisotropy = 0x84FE;
    internal const uint MaxTextureMaxAnisotropy = 0x84FF;
    internal const uint UnmaskedVendor = 0x9245;
    internal const uint UnmaskedRenderer = 0x9246;

    /// <summary>In the order in which <c>getSupportedExtensions</c> names them, with the versions of WebGL that have them.</summary>
    private static readonly (string Name, WebGLExtensions Flag, Versions Versions)[] s_all =
    [
        ("ANGLE_instanced_arrays", WebGLExtensions.InstancedArrays, Versions.One),
        ("EXT_blend_minmax", WebGLExtensions.BlendMinMax, Versions.One),
        ("EXT_color_buffer_float", WebGLExtensions.ColorBufferFloat, Versions.Two),
        ("EXT_color_buffer_half_float", WebGLExtensions.ColorBufferHalfFloat, Versions.Both),
        ("EXT_disjoint_timer_query_webgl2", WebGLExtensions.DisjointTimerQuery, Versions.Two),
        ("EXT_float_blend", WebGLExtensions.FloatBlend, Versions.Both),
        ("EXT_frag_depth", WebGLExtensions.FragmentDepth, Versions.One),
        ("EXT_shader_texture_lod", WebGLExtensions.ShaderTextureLod, Versions.One),
        ("EXT_texture_compression_bptc", WebGLExtensions.CompressedTextureBptc, Versions.Both),
        ("EXT_texture_compression_rgtc", WebGLExtensions.CompressedTextureRgtc, Versions.Both),
        ("EXT_texture_filter_anisotropic", WebGLExtensions.TextureFilterAnisotropic, Versions.Both),
        ("EXT_texture_norm16", WebGLExtensions.TextureNorm16, Versions.Two),
        ("KHR_parallel_shader_compile", WebGLExtensions.ParallelShaderCompile, Versions.Both),
        ("OES_draw_buffers_indexed", WebGLExtensions.DrawBuffersIndexed, Versions.Two),
        ("OES_element_index_uint", WebGLExtensions.ElementIndexUint, Versions.One),
        ("OES_standard_derivatives", WebGLExtensions.StandardDerivatives, Versions.One),
        ("OES_texture_float", WebGLExtensions.TextureFloat, Versions.One),
        ("OES_texture_float_linear", WebGLExtensions.TextureFloatLinear, Versions.Both),
        ("OES_texture_half_float", WebGLExtensions.TextureHalfFloat, Versions.One),
        ("OES_texture_half_float_linear", WebGLExtensions.TextureHalfFloatLinear, Versions.One),
        ("OES_vertex_array_object", WebGLExtensions.VertexArrayObject, Versions.One),
        ("WEBGL_color_buffer_float", WebGLExtensions.ColorBufferFloat, Versions.One),
        ("WEBGL_compressed_texture_astc", WebGLExtensions.CompressedTextureAstc, Versions.Both),
        ("WEBGL_compressed_texture_etc", WebGLExtensions.CompressedTextureEtc, Versions.Both),
        ("WEBGL_compressed_texture_s3tc", WebGLExtensions.CompressedTextureS3tc, Versions.Both),
        ("WEBGL_compressed_texture_s3tc_srgb", WebGLExtensions.CompressedTextureS3tcSrgb, Versions.Both),
        ("WEBGL_debug_renderer_info", WebGLExtensions.DebugRendererInfo, Versions.Both),
        ("WEBGL_debug_shaders", WebGLExtensions.DebugShaders, Versions.Both),
        ("WEBGL_depth_texture", WebGLExtensions.DepthTexture, Versions.One),
        ("WEBGL_draw_buffers", WebGLExtensions.DrawBuffers, Versions.One),
        ("WEBGL_lose_context", WebGLExtensions.LoseContext, Versions.Both),
        ("WEBGL_multi_draw", WebGLExtensions.MultiDraw, Versions.Both),
    ];

    [Flags]
    private enum Versions
    {
        One = 1,
        Two = 2,
        Both = One | Two,
    }

    /// <summary>
    /// What extensions have added to WebGL 1 and WebGL 2 has by itself. There, a page cannot ask for them, and need not
    /// (WebGL 2.0, 2). What they add to shaders is part of GLSL ES 3.00 only.
    /// </summary>
    private const WebGLExtensions InWebGL2 = WebGLExtensions.InstancedArrays | WebGLExtensions.BlendMinMax | WebGLExtensions.ElementIndexUint |
        WebGLExtensions.VertexArrayObject | WebGLExtensions.DrawBuffers | WebGLExtensions.StandardDerivatives | WebGLExtensions.TextureHalfFloatLinear;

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
    internal static (string Name, WebGLExtensions Flag) Find(string name, bool isWebGL2)
    {
        (string found, WebGLExtensions flag, _) = Array.Find(s_all, it => it.Versions.HasFlag(VersionOf(isWebGL2)) && it.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return (found, flag);
    }

    internal static IReadOnlyList<string> NamesOf(WebGLExtensions extensions, bool isWebGL2)
    {
        var names = new List<string>();
        foreach ((string name, WebGLExtensions flag, Versions versions) in s_all)
        {
            if (extensions.HasFlag(flag) && versions.HasFlag(VersionOf(isWebGL2)))
                names.Add(name);
        }

        return names;
    }

    /// <summary>
    /// What a page gets along with an extension. Pages have relied on some of these since before they had names of their own.
    /// </summary>
    internal static WebGLExtensions BroughtBy(WebGLExtensions extension) => extension switch
    {
        WebGLExtensions.TextureFloat => WebGLExtensions.ColorBufferFloat | WebGLExtensions.FloatBlend,
        WebGLExtensions.TextureHalfFloat => WebGLExtensions.ColorBufferHalfFloat,
        WebGLExtensions.ColorBufferFloat => WebGLExtensions.FloatBlend,
        WebGLExtensions.MultiDraw => WebGLExtensions.InstancedArrays,
        _ => WebGLExtensions.None,
    };

    /// <summary>What a page can use without asking for it.</summary>
    internal static WebGLExtensions PartOf(bool isWebGL2) => isWebGL2 ? InWebGL2 : WebGLExtensions.None;

    /// <summary>
    /// The ones that content may have. With an exact clock, a page can find out what others do on the same graphics card, and how
    /// its memory is laid out. The name of the card helps to recognise a user.
    /// </summary>
    internal static WebGLExtensions AllowedFor(WebGLDeviceOptions options, WebGLExtensions extensions)
    {
        if (options.ShaderTrust != WebGLShaderTrust.HostAuthored)
            extensions &= ~WebGLExtensions.DisjointTimerQuery;
        if (!options.RevealsGraphicsCard)
            extensions &= ~WebGLExtensions.DebugRendererInfo;
        return extensions;
    }

    /// <summary>
    /// What a driver can do. OpenGL ES 3.0 and OpenGL 4.3 both have most of it. A context has to be current.
    /// </summary>
    internal static WebGLExtensions FindSupported(GlesFunctions gl, LaterCommands later, GlslResources shaders)
    {
        IReadOnlySet<string> driver = gl.Extensions;
        WebGLExtensions found = WebGLExtensions.None;
        foreach ((_, WebGLExtensions flag, Versions versions) in s_all)
        {
            if (versions.HasFlag(VersionOf(shaders.IsWebGL2)))
                found |= flag;
        }

        // OpenGL ES 3.2 has some of these by itself, and desktop OpenGL 4.3 nearly all.
        bool isLater = gl.IsDesktop || gl.Version >= new Version(3, 2);

        // Four are the fewest that a page can count on.
        if (shaders.DrawBuffers < 4)
            found &= ~WebGLExtensions.DrawBuffers;
        if (!driver.Contains("GL_EXT_texture_filter_anisotropic") && !driver.Contains("GL_ARB_texture_filter_anisotropic"))
            found &= ~WebGLExtensions.TextureFilterAnisotropic;
        if (!gl.IsDesktop && !driver.Contains("GL_OES_texture_float_linear"))
            found &= ~WebGLExtensions.TextureFloatLinear;
        if (!isLater && !driver.Contains("GL_EXT_color_buffer_float"))
        {
            found &= ~WebGLExtensions.ColorBufferFloat;
            if (!driver.Contains("GL_EXT_color_buffer_half_float"))
                found &= ~WebGLExtensions.ColorBufferHalfFloat;
        }

        if (!gl.IsDesktop && !driver.Contains("GL_EXT_float_blend"))
            found &= ~WebGLExtensions.FloatBlend;
        if (!gl.IsDesktop && !driver.Contains("GL_EXT_texture_norm16"))
            found &= ~WebGLExtensions.TextureNorm16;
        if (!later.HasIndexedBuffers)
            found &= ~WebGLExtensions.DrawBuffersIndexed;
        if (!later.HasTimers)
            found &= ~WebGLExtensions.DisjointTimerQuery;
        return found & ~FindMissingBlocks(gl);
    }

    /// <summary>
    /// The families of compressed formats that the driver does not have. Graphics cards of PCs have one set of them, and those
    /// of phones another. Each implementation needs at least one set (WebGL 2.0, 6.43).
    /// </summary>
    private static WebGLExtensions FindMissingBlocks(GlesFunctions gl)
    {
        IReadOnlySet<string> driver = gl.Extensions;
        const WebGLExtensions OfPcs = WebGLExtensions.CompressedTextureS3tc | WebGLExtensions.CompressedTextureS3tcSrgb | WebGLExtensions.CompressedTextureRgtc;
        WebGLExtensions missing = WebGLExtensions.None;
        if (!driver.Contains("GL_EXT_texture_compression_s3tc") && !(driver.Contains("GL_EXT_texture_compression_dxt1") &&
            driver.Contains("GL_ANGLE_texture_compression_dxt3") && driver.Contains("GL_ANGLE_texture_compression_dxt5")))
        {
            missing |= WebGLExtensions.CompressedTextureS3tc | WebGLExtensions.CompressedTextureS3tcSrgb;
        }

        if (!driver.Contains("GL_EXT_texture_compression_s3tc_srgb") && !driver.Contains("GL_NV_sRGB_formats") && !(gl.IsDesktop && driver.Contains("GL_EXT_texture_sRGB")))
            missing |= WebGLExtensions.CompressedTextureS3tcSrgb;
        if (!gl.IsDesktop && !driver.Contains("GL_EXT_texture_compression_rgtc"))
            missing |= WebGLExtensions.CompressedTextureRgtc;
        if (!gl.IsDesktop && !driver.Contains("GL_EXT_texture_compression_bptc"))
            missing |= WebGLExtensions.CompressedTextureBptc;
        if (!driver.Contains("GL_KHR_texture_compression_astc_ldr"))
            missing |= WebGLExtensions.CompressedTextureAstc;

        // Every driver takes the formats of OpenGL ES 3.0, but one for a PC unpacks them, and pages are not to use them then.
        // Nobody can ask for that. But a graphics card with the other set is most likely one of a PC.
        if (gl.IsDesktop || (missing & OfPcs) == 0)
            missing |= WebGLExtensions.CompressedTextureEtc;
        return missing;
    }

    private static Versions VersionOf(bool isWebGL2) => isWebGL2 ? Versions.Two : Versions.One;

    /// <summary>The ones that change what a shader may contain.</summary>
    internal static GlslExtensions InShaders(WebGLExtensions extensions) =>
        (extensions.HasFlag(WebGLExtensions.StandardDerivatives) ? GlslExtensions.StandardDerivatives : 0) |
        (extensions.HasFlag(WebGLExtensions.FragmentDepth) ? GlslExtensions.FragmentDepth : 0) |
        (extensions.HasFlag(WebGLExtensions.ShaderTextureLod) ? GlslExtensions.ShaderTextureLod : 0) |
        (extensions.HasFlag(WebGLExtensions.DrawBuffers) ? GlslExtensions.DrawBuffers : 0) |
        (extensions.HasFlag(WebGLExtensions.MultiDraw) ? GlslExtensions.MultiDraw : 0);
}
