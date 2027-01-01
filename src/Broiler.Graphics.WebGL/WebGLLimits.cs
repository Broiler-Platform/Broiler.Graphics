using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>What the graphics driver can take. All contexts of a device have the same limits.</summary>
internal sealed record WebGLLimits
{
    /// <summary>
    /// The core keeps one bit for each vertex attribute. No driver is known to have more than 32.
    /// </summary>
    private const int MostVertexAttributes = 32;

    /// <summary>
    /// The core reserves memory for some rows of an image at a time. No driver is known to have longer ones.
    /// </summary>
    private const int LongestSide = 1 << 15;

    /// <summary>
    /// Mesa needs ten seconds for a shader that uses so many uniforms, and minutes for four times as many. Browsers
    /// offer no more on most computers.
    /// </summary>
    private const int MostUniformVectors = 1024;

    /// <summary>More than this many samples cost a lot and show little. Browsers use four, too.</summary>
    private const int MostSamples = 4;

    public required int VertexAttributes { get; init; }

    /// <summary>The longest side of a flat texture.</summary>
    public required int TextureSide { get; init; }

    public required int CubeMapSide { get; init; }

    public required int RenderbufferSide { get; init; }

    /// <summary>The greatest width and height of a viewport.</summary>
    public required int[] Viewport { get; init; }

    /// <summary>The samples for each pixel of a drawing buffer that is antialiased.</summary>
    public required int Samples { get; init; }

    public required float[] LineWidths { get; init; }

    public required float[] PointSizes { get; init; }

    public required int SubpixelBits { get; init; }

    /// <summary>How far a texture can be stretched and still look sharp. 1 without the extension for it.</summary>
    public required float Anisotropy { get; init; }

    /// <summary>The extensions that a page can ask for.</summary>
    public required WebGLExtensions Extensions { get; init; }

    /// <summary>What shaders may use.</summary>
    public required GlslResources Shaders { get; init; }

    /// <summary>
    /// The longest side of a drawing buffer. A page has to be able to draw into all of it.
    /// </summary>
    public int DrawingBufferSide => Math.Min(RenderbufferSide, Math.Min(Viewport[0], Viewport[1]));

    /// <summary>Asks the driver. A context has to be current.</summary>
    public static WebGLLimits Read(GlesFunctions gl)
    {
        int vertexAttributes = Math.Min(Ask(GL_MAX_VERTEX_ATTRIBS), MostVertexAttributes);

        // The core profile of desktop OpenGL knows this one by the name that it had first.
        const uint GL_POINT_SIZE_RANGE = 0x0B12;
        var viewport = new int[2];
        var lineWidths = new float[2];
        var pointSizes = new float[2];
        gl.GetIntegerv(GL_MAX_VIEWPORT_DIMS, viewport);
        gl.GetFloatv(GL_ALIASED_LINE_WIDTH_RANGE, lineWidths);
        gl.GetFloatv(gl.IsDesktop ? GL_POINT_SIZE_RANGE : GL_ALIASED_POINT_SIZE_RANGE, pointSizes);
        var shaders = new GlslResources
        {
            VertexAttribs = vertexAttributes,

            // One vector is for the front end.
            VertexUniformVectors = Math.Min(Ask(GL_MAX_VERTEX_UNIFORM_VECTORS) - 1, MostUniformVectors),
            VaryingVectors = Ask(GL_MAX_VARYING_VECTORS),
            VertexTextureImageUnits = Ask(GL_MAX_VERTEX_TEXTURE_IMAGE_UNITS),
            CombinedTextureImageUnits = Ask(GL_MAX_COMBINED_TEXTURE_IMAGE_UNITS),
            TextureImageUnits = Ask(GL_MAX_TEXTURE_IMAGE_UNITS),
            FragmentUniformVectors = Math.Min(Ask(GL_MAX_FRAGMENT_UNIFORM_VECTORS) - 1, MostUniformVectors),
            DrawBuffers = Math.Min(Ask(GL_MAX_DRAW_BUFFERS), Ask(GL_MAX_COLOR_ATTACHMENTS)),

            // Mesa's software driver has this name, also when another driver uses it.
            ClampsCoordinates = gl.GetString(GL_RENDERER)?.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase) ?? false,
        };
        WebGLExtensions extensions = WebGLExtension.FindSupported(gl, shaders);
        var anisotropy = new float[] { 1 };
        if (extensions.HasFlag(WebGLExtensions.TextureFilterAnisotropic))
            gl.GetFloatv(WebGLExtension.MaxTextureMaxAnisotropy, anisotropy);
        return new WebGLLimits
        {
            VertexAttributes = vertexAttributes,
            TextureSide = Math.Min(Ask(GL_MAX_TEXTURE_SIZE), LongestSide),
            CubeMapSide = Math.Min(Ask(GL_MAX_CUBE_MAP_TEXTURE_SIZE), LongestSide),
            RenderbufferSide = Math.Min(Ask(GL_MAX_RENDERBUFFER_SIZE), LongestSide),
            Viewport = viewport,
            Samples = Math.Min(Ask(GL_MAX_SAMPLES), MostSamples),
            LineWidths = lineWidths,
            PointSizes = pointSizes,
            SubpixelBits = Ask(GL_SUBPIXEL_BITS),
            Shaders = shaders,
            Anisotropy = anisotropy[0],
            Extensions = extensions,
        };

        int Ask(uint name)
        {
            Span<int> value = [0];
            gl.GetIntegerv(name, value);
            return value[0];
        }
    }
}
