using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What the graphics driver can take. All contexts of a device that are for the same version of WebGL have the same
/// limits.
/// </summary>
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

    /// <summary>
    /// What a page with WebGL 2 can count on, for a vertex shader and for a fragment shader (OpenGL ES 3.0, tables 6.31 and
    /// 6.32). Some phones have exactly that.
    /// </summary>
    private const int LeastVertexUniformVectors = 256;

    private const int LeastFragmentUniformVectors = 224;

    /// <summary>More than this many samples cost a lot and show little. Browsers use four, too.</summary>
    private const int MostSamples = 4;

    /// <summary>
    /// What a page with WebGL 2 can have for a renderbuffer of its own. The budget counts each sample, so this only keeps
    /// the numbers small.
    /// </summary>
    private const int MostRenderbufferSamples = 32;

    /// <summary>A block of uniforms is looked through before each draw. Every driver has room for this much.</summary>
    private const int LargestUniformBlock = 1 << 16;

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

    // ---- what only a page with WebGL 2 can use -----------------------------------------------------

    /// <summary>The longest side of a texture with three dimensions.</summary>
    public required int VolumeSide { get; init; }

    /// <summary>How many layers an array texture can have.</summary>
    public required int ArrayLayers { get; init; }

    /// <summary>The most samples that a pixel of a renderbuffer can have.</summary>
    public required int RenderbufferSamples { get; init; }

    /// <summary>How many buffers can be bound for blocks of uniforms at the same time.</summary>
    public required int UniformBufferBindings { get; init; }

    /// <summary>
    /// A range of a buffer for a block of uniforms has to start at a multiple of this, and this is a multiple of 4
    /// (WebGL 2.0, 6.38).
    /// </summary>
    public required int UniformBufferAlignment { get; init; }

    /// <summary>How many buffers transform feedback can fill at the same time, each with one variable.</summary>
    public required int CaptureBuffers { get; init; }

    /// <summary>What a driver would like a draw to have at most. Nothing happens if it has more.</summary>
    public required (int Indices, int Vertices) Elements { get; init; }

    /// <summary>
    /// The greatest index that the driver knows. What a greater one does is open, so a draw with one is refused
    /// (WebGL 2.0, 6.6).
    /// </summary>
    public required long GreatestIndex { get; init; }

    /// <summary>How far a shader can move the level of a texture.</summary>
    public required float LodBias { get; init; }

    /// <summary>
    /// The longest side of a drawing buffer. A page has to be able to draw into all of it.
    /// </summary>
    public int DrawingBufferSide => Math.Min(RenderbufferSide, Math.Min(Viewport[0], Viewport[1]));

    /// <summary>The same driver for a context of WebGL 2.</summary>
    public WebGLLimits ForWebGL2(GlesFunctions gl, LaterCommands later)
    {
        GlslResources shaders = Shaders with
        {
            IsWebGL2 = true,
            VertexOutputVectors = Ask(gl, GL_MAX_VERTEX_OUTPUT_COMPONENTS) / 4,
            FragmentInputVectors = Ask(gl, GL_MAX_FRAGMENT_INPUT_COMPONENTS) / 4,
            VertexUniformBlocks = Ask(gl, GL_MAX_VERTEX_UNIFORM_BLOCKS),
            FragmentUniformBlocks = Ask(gl, GL_MAX_FRAGMENT_UNIFORM_BLOCKS),
            CombinedUniformBlocks = Ask(gl, GL_MAX_COMBINED_UNIFORM_BLOCKS),
            UniformBlockSize = Math.Min(Ask(gl, GL_MAX_UNIFORM_BLOCK_SIZE), LargestUniformBlock),
            CapturedComponents = Ask(gl, GL_MAX_TRANSFORM_FEEDBACK_INTERLEAVED_COMPONENTS),
            SeparatelyCapturedComponents = Ask(gl, GL_MAX_TRANSFORM_FEEDBACK_SEPARATE_COMPONENTS),
            MinTexelOffset = Ask(gl, GL_MIN_PROGRAM_TEXEL_OFFSET),
            MaxTexelOffset = Ask(gl, GL_MAX_PROGRAM_TEXEL_OFFSET),
        };
        return this with { Shaders = shaders, Extensions = WebGLExtension.FindSupported(gl, later, shaders) };
    }

    /// <summary>Asks the driver. A context has to be current. The answer is for WebGL 1.</summary>
    public static WebGLLimits Read(GlesFunctions gl, LaterCommands later)
    {
        int vertexAttributes = Math.Min(Ask(gl, GL_MAX_VERTEX_ATTRIBS), MostVertexAttributes);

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

            // Three vectors are for the front end, and one of a fragment shader.
            VertexUniformVectors = VectorsFor(Ask(gl, GL_MAX_VERTEX_UNIFORM_VECTORS), 3, LeastVertexUniformVectors),
            VaryingVectors = Ask(gl, GL_MAX_VARYING_VECTORS),
            VertexTextureImageUnits = Ask(gl, GL_MAX_VERTEX_TEXTURE_IMAGE_UNITS),
            CombinedTextureImageUnits = Ask(gl, GL_MAX_COMBINED_TEXTURE_IMAGE_UNITS),
            TextureImageUnits = Ask(gl, GL_MAX_TEXTURE_IMAGE_UNITS),
            FragmentUniformVectors = VectorsFor(Ask(gl, GL_MAX_FRAGMENT_UNIFORM_VECTORS), 1, LeastFragmentUniformVectors),
            DrawBuffers = Math.Min(Ask(gl, GL_MAX_DRAW_BUFFERS), Ask(gl, GL_MAX_COLOR_ATTACHMENTS)),

            // Mesa's software driver has this name, also when another driver uses it.
            ClampsCoordinates = gl.GetString(GL_RENDERER)?.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase) ?? false,
            KeepsPrecision = OperatingSystem.IsAndroid(),
            DropsPoints = gl.IsDesktop,
        };
        WebGLExtensions extensions = WebGLExtension.FindSupported(gl, later, shaders);
        var anisotropy = new float[] { 1 };
        var lodBias = new float[1];
        var greatestIndex = new long[1];
        gl.GetFloatv(GL_MAX_TEXTURE_LOD_BIAS, lodBias);
        gl.GetInteger64v(GL_MAX_ELEMENT_INDEX, greatestIndex);
        if (extensions.HasFlag(WebGLExtensions.TextureFilterAnisotropic))
            gl.GetFloatv(WebGLExtension.MaxTextureMaxAnisotropy, anisotropy);
        return new WebGLLimits
        {
            VertexAttributes = vertexAttributes,
            TextureSide = Math.Min(Ask(gl, GL_MAX_TEXTURE_SIZE), LongestSide),
            CubeMapSide = Math.Min(Ask(gl, GL_MAX_CUBE_MAP_TEXTURE_SIZE), LongestSide),
            RenderbufferSide = Math.Min(Ask(gl, GL_MAX_RENDERBUFFER_SIZE), LongestSide),
            Viewport = viewport,
            Samples = Math.Min(Ask(gl, GL_MAX_SAMPLES), MostSamples),
            LineWidths = lineWidths,
            PointSizes = pointSizes,
            SubpixelBits = Ask(gl, GL_SUBPIXEL_BITS),
            Shaders = shaders,
            Anisotropy = anisotropy[0],
            Extensions = extensions,
            VolumeSide = Math.Min(Ask(gl, GL_MAX_3D_TEXTURE_SIZE), LongestSide),
            ArrayLayers = Math.Min(Ask(gl, GL_MAX_ARRAY_TEXTURE_LAYERS), LongestSide),
            RenderbufferSamples = Math.Min(Ask(gl, GL_MAX_SAMPLES), MostRenderbufferSamples),
            UniformBufferBindings = Ask(gl, GL_MAX_UNIFORM_BUFFER_BINDINGS),
            UniformBufferAlignment = Math.Max(Ask(gl, GL_UNIFORM_BUFFER_OFFSET_ALIGNMENT), 4),
            CaptureBuffers = Ask(gl, GL_MAX_TRANSFORM_FEEDBACK_SEPARATE_ATTRIBS),
            Elements = (Ask(gl, GL_MAX_ELEMENTS_INDICES), Ask(gl, GL_MAX_ELEMENTS_VERTICES)),
            GreatestIndex = greatestIndex[0],
            LodBias = lodBias[0],
        };
    }

    /// <summary>
    /// How many vectors of uniforms a page can have. Some are for what the front end adds to a shader, as long as that leaves
    /// the page what it can count on. Otherwise it gets all of them. Then the driver refuses a program that uses every single
    /// one and something of the front end as well, and the page learns that it does not link.
    /// </summary>
    private static int VectorsFor(int driver, int own, int least) =>
        Math.Min(Math.Max(driver - own, Math.Min(driver, least)), MostUniformVectors);

    private static int Ask(GlesFunctions gl, uint name)
    {
        Span<int> value = [0];
        gl.GetIntegerv(name, value);
        return value[0];
    }
}
