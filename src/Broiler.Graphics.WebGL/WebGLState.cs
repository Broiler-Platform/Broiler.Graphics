using System;
using System.Linq;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>What <c>enable</c> and <c>disable</c> switch.</summary>
[Flags]
internal enum Capability
{
    None = 0,
    Blend = 1 << 0,
    CullFace = 1 << 1,
    DepthTest = 1 << 2,
    Dither = 1 << 3,
    PolygonOffsetFill = 1 << 4,
    SampleAlphaToCoverage = 1 << 5,
    SampleCoverage = 1 << 6,
    ScissorTest = 1 << 7,
    StencilTest = 1 << 8,

    /// <summary>Only in WebGL 2.</summary>
    RasterizerDiscard = 1 << 9,
}

/// <summary>
/// How pixels lie in the memory of a script or in a buffer. Lengths count pixels, rows and images. 0 means as many as the
/// image has. Only the alignment exists in WebGL 1.
/// </summary>
internal readonly record struct PixelStore()
{
    /// <summary>Each row starts at a multiple of this many bytes.</summary>
    public int Alignment { get; init; } = 4;

    public int RowLength { get; init; }

    public int ImageHeight { get; init; }

    public int SkipPixels { get; init; }

    public int SkipRows { get; init; }

    public int SkipImages { get; init; }
}

/// <summary>How a draw buffer takes new colours: how they are mixed with those that are there, and which ones get through.</summary>
internal sealed class ColorWriting
{
    /// <summary>Whether they are mixed at all.</summary>
    public bool Blends { get; set; }

    public uint EquationRgb { get; set; } = GL_FUNC_ADD;

    public uint EquationAlpha { get; set; } = GL_FUNC_ADD;

    public uint SourceRgb { get; set; } = GL_ONE;

    public uint TargetRgb { get; set; } = GL_ZERO;

    public uint SourceAlpha { get; set; } = GL_ONE;

    public uint TargetAlpha { get; set; } = GL_ZERO;

    /// <summary>Red, green, blue and alpha.</summary>
    public bool[] Mask { get; } = [true, true, true, true];

    public bool LetsAnythingThrough => Mask[0] || Mask[1] || Mask[2] || Mask[3];
}

/// <summary>
/// Everything that a page can set in a context, except for what belongs to objects. The driver has it too, but
/// nobody asks it: answers from here cost nothing, and they stay right while the layer uses the driver for work
/// of its own. A context that was restored starts with a new one, which has the values of OpenGL ES.
/// </summary>
internal sealed class WebGLState
{
    public const uint UnpackFlipYWebGL = 0x9240;
    public const uint UnpackPremultiplyAlphaWebGL = 0x9241;
    public const uint UnpackColorspaceConversionWebGL = 0x9243;
    public const uint BrowserDefaultWebGL = 0x9244;

    private readonly StencilFace[] _sides = [new(), new()];

    /// <param name="limits">How many there are of everything.</param>
    /// <param name="vertexArray">What the page uses until it binds an array object of its own.</param>
    public WebGLState(WebGLLimits limits, VertexArray vertexArray)
    {
        TextureUnits = new TextureUnit[limits.Shaders.CombinedTextureImageUnits];
        VertexArray = DefaultVertexArray = vertexArray;
        CurrentAttributes = new CurrentAttribute[limits.VertexAttributes];
        Array.Fill(CurrentAttributes, CurrentAttribute.Of(0f, 0f, 0f, 1f));
        UniformRanges = new BufferRange[limits.Shaders.IsWebGL2 ? limits.UniformBufferBindings : 0];
        Capture = DefaultCapture = new Capture(0, limits.Shaders.IsWebGL2 ? limits.CaptureBuffers : 0);
        Writing = [.. Enumerable.Range(0, Math.Max(limits.Shaders.DrawBuffers, 1)).Select(_ => new ColorWriting())];
    }

    public Capability Enabled { get; set; } = Capability.Dither;

    // Blending
    public float[] BlendColor { get; } = [0, 0, 0, 0];

    /// <summary>
    /// How each of the draw buffers takes new colours. They are all alike, unless a page has <c>OES_draw_buffers_indexed</c>.
    /// </summary>
    public ColorWriting[] Writing { get; }

    /// <summary>Whether some of them let other colours through than the first one.</summary>
    public bool HasOwnMasks { get; set; }

    // What clear writes, and what drawing may write
    public float[] ClearColor { get; } = [0, 0, 0, 0];

    public float ClearDepth { get; set; } = 1;

    public int ClearStencil { get; set; }

    public bool DepthMask { get; set; } = true;

    // Depth, culling, lines, polygons and coverage
    public uint DepthFunc { get; set; } = GL_LESS;

    public float[] DepthRange { get; } = [0, 1];

    public uint CullFaceMode { get; set; } = GL_BACK;

    public uint FrontFace { get; set; } = GL_CCW;

    public float LineWidth { get; set; } = 1;

    public float PolygonOffsetFactor { get; set; }

    public float PolygonOffsetUnits { get; set; }

    public float SampleCoverageValue { get; set; } = 1;

    public bool SampleCoverageInvert { get; set; }

    public uint GenerateMipmapHint { get; set; } = GL_DONT_CARE;

    public uint DerivativeHint { get; set; } = GL_DONT_CARE;

    // Stencil, for each side of a triangle
    public StencilFace Front => _sides[0];

    public StencilFace Back => _sides[1];

    // Boxes: x, y, width, height
    public int[] Viewport { get; } = [0, 0, 0, 0];

    public int[] Scissor { get; } = [0, 0, 0, 0];

    // How pixels lie in the memory of a script: where they go, and where they come from
    public PixelStore Pack { get; set; } = new();

    public PixelStore Unpack { get; set; } = new();

    public bool UnpackFlipY { get; set; }

    public bool UnpackPremultiplyAlpha { get; set; }

    public uint UnpackColorspaceConversion { get; set; } = BrowserDefaultWebGL;

    // What is bound
    public WebGLBuffer? ArrayBuffer { get; set; }

    /// <summary>What the page draws into. Null means the drawing buffer.</summary>
    public WebGLFramebuffer? Framebuffer { get; set; }

    /// <summary>What the page reads from. In WebGL 1, that is always the same one.</summary>
    public WebGLFramebuffer? ReadFramebuffer { get; set; }

    /// <summary>Whether shaders draw into the drawing buffer, which they do unless the page says otherwise.</summary>
    public uint DrawBuffer { get; set; } = GL_BACK;

    /// <summary>Whether the page can read from the drawing buffer. It can, unless it says otherwise.</summary>
    public uint ReadBuffer { get; set; } = GL_BACK;

    public WebGLRenderbuffer? Renderbuffer { get; set; }

    // Buffers for what only WebGL 2 does. The driver knows nothing of them until an operation needs one.
    public WebGLBuffer? CopyReadBuffer { get; set; }

    public WebGLBuffer? CopyWriteBuffer { get; set; }

    public WebGLBuffer? PixelPackBuffer { get; set; }

    public WebGLBuffer? PixelUnpackBuffer { get; set; }

    public WebGLBuffer? UniformBuffer { get; set; }

    /// <summary>It belongs to the context, and not to the object for transform feedback (WebGL 2.0, 6.46).</summary>
    public WebGLBuffer? TransformFeedbackBuffer { get; set; }

    /// <summary>Where blocks of uniforms find their values.</summary>
    public BufferRange[] UniformRanges { get; }

    /// <summary>What transform feedback does now: for the context's own object, or for one that the page has bound.</summary>
    public Capture Capture { get; set; }

    public WebGLTransformFeedback? TransformFeedback { get; set; }

    public Capture DefaultCapture { get; }

    /// <summary>The query that counts whether any sample is drawn, or null.</summary>
    public WebGLQuery? SampleQuery { get; set; }

    /// <summary>The query that counts what transform feedback writes, or null.</summary>
    public WebGLQuery? PrimitiveQuery { get; set; }

    /// <summary>The query that measures how long drawing takes, or null.</summary>
    public WebGLQuery? TimeQuery { get; set; }

    /// <summary>How many queries and fences have not given their answer yet.</summary>
    public int OpenQuestions { get; set; }

    public WebGLProgram? Program { get; set; }

    /// <summary>Where the vertex attributes are set now: the context's own, or that of an array object.</summary>
    public VertexArray VertexArray { get; set; }

    public WebGLVertexArray? VertexArrayObject { get; set; }

    public VertexArray DefaultVertexArray { get; }

    /// <summary>The unit that <c>activeTexture</c> has chosen.</summary>
    public int ActiveTexture { get; set; }

    public TextureUnit[] TextureUnits { get; }

    /// <summary>
    /// Four numbers for each vertex attribute. All vertices get them if the attribute is not enabled.
    /// </summary>
    public CurrentAttribute[] CurrentAttributes { get; }

    /// <summary>The sides that a name such as <c>FRONT_AND_BACK</c> stands for.</summary>
    public ReadOnlySpan<StencilFace> SidesOf(uint face) => face switch
    {
        GL_FRONT => _sides.AsSpan(0, 1),
        GL_BACK => _sides.AsSpan(1, 1),
        _ => _sides,
    };

    /// <summary>Whether something is switched on.</summary>
    public bool Has(Capability capability) => (Enabled & capability) != 0;

    /// <summary>
    /// Forgets a buffer that was deleted, wherever it is bound. Objects that are not in use keep it.
    /// </summary>
    /// <returns>In how many places of the objects it was that are in use.</returns>
    public int Remove(WebGLBuffer buffer)
    {
        ArrayBuffer = Without(ArrayBuffer);
        CopyReadBuffer = Without(CopyReadBuffer);
        CopyWriteBuffer = Without(CopyWriteBuffer);
        PixelPackBuffer = Without(PixelPackBuffer);
        PixelUnpackBuffer = Without(PixelUnpackBuffer);
        UniformBuffer = Without(UniformBuffer);
        TransformFeedbackBuffer = Without(TransformFeedbackBuffer);
        BufferRange.Remove(buffer, UniformRanges);
        return VertexArray.Remove(buffer) + BufferRange.Remove(buffer, Capture.Buffers);

        WebGLBuffer? Without(WebGLBuffer? bound) => bound == buffer ? null : bound;
    }

    /// <summary>One of the names that <c>enable</c> takes, or none.</summary>
    public static Capability CapabilityOf(uint name) => name switch
    {
        GL_BLEND => Capability.Blend,
        GL_CULL_FACE => Capability.CullFace,
        GL_DEPTH_TEST => Capability.DepthTest,
        GL_DITHER => Capability.Dither,
        GL_POLYGON_OFFSET_FILL => Capability.PolygonOffsetFill,
        GL_SAMPLE_ALPHA_TO_COVERAGE => Capability.SampleAlphaToCoverage,
        GL_SAMPLE_COVERAGE => Capability.SampleCoverage,
        GL_SCISSOR_TEST => Capability.ScissorTest,
        GL_STENCIL_TEST => Capability.StencilTest,
        GL_RASTERIZER_DISCARD => Capability.RasterizerDiscard,
        _ => Capability.None,
    };
}

/// <summary>A part of a buffer that is bound to one of several numbered places.</summary>
/// <param name="Size">How many bytes, or 0 for everything that the buffer has.</param>
internal readonly record struct BufferRange(WebGLBuffer? Buffer, long Offset = 0, long Size = 0)
{
    /// <summary>
    /// How many bytes an operation can use there now. The buffer may have got less memory since it was bound.
    /// </summary>
    public long Available => Buffer is null ? 0 : Size == 0 ? Buffer.ByteLength : Math.Clamp(Buffer.ByteLength - Offset, 0, Size);

    /// <summary>Takes a buffer out of a list.</summary>
    /// <returns>In how many places it was.</returns>
    public static int Remove(WebGLBuffer buffer, BufferRange[] ranges)
    {
        int count = 0;
        foreach (ref BufferRange range in ranges.AsSpan())
        {
            if (range.Buffer != buffer)
                continue;

            range = default;
            count++;
        }

        return count;
    }
}

/// <summary>What the stencil test does for one side of a triangle.</summary>
internal sealed class StencilFace
{
    public uint Func { get; set; } = GL_ALWAYS;

    public int Reference { get; set; }

    public uint ValueMask { get; set; } = uint.MaxValue;

    public uint WriteMask { get; set; } = uint.MaxValue;

    public uint Fail { get; set; } = GL_KEEP;

    public uint DepthFail { get; set; } = GL_KEEP;

    public uint DepthPass { get; set; } = GL_KEEP;
}

/// <summary>The textures that are bound to one unit, one for each target.</summary>
internal struct TextureUnit
{
    public WebGLTexture? Texture2D { get; set; }

    public WebGLTexture? CubeMap { get; set; }

    /// <summary>A texture with three dimensions.</summary>
    public WebGLTexture? Texture3D { get; set; }

    /// <summary>A texture with several layers.</summary>
    public WebGLTexture? Array2D { get; set; }

    /// <summary>If there is one, it says how shaders read from these textures, and not the textures themselves.</summary>
    public WebGLSampler? Sampler { get; set; }

    /// <summary>What is bound to a target. The caller has checked that there is such a target.</summary>
    public readonly WebGLTexture? Get(uint target) => target switch
    {
        GL_TEXTURE_2D => Texture2D,
        GL_TEXTURE_CUBE_MAP => CubeMap,
        GL_TEXTURE_3D => Texture3D,
        _ => Array2D,
    };

    public void Set(uint target, WebGLTexture? texture)
    {
        switch (target)
        {
            case GL_TEXTURE_2D:
                Texture2D = texture;
                break;
            case GL_TEXTURE_CUBE_MAP:
                CubeMap = texture;
                break;
            case GL_TEXTURE_3D:
                Texture3D = texture;
                break;
            default:
                Array2D = texture;
                break;
        }
    }
}
