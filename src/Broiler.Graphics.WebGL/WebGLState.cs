using System;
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

    /// <param name="textureUnits">How many texture units there are.</param>
    /// <param name="vertexArray">What the page uses until it binds an array object of its own.</param>
    public WebGLState(int textureUnits, VertexArray vertexArray, int vertexAttributes)
    {
        TextureUnits = new TextureUnit[textureUnits];
        VertexArray = DefaultVertexArray = vertexArray;
        CurrentAttributes = new float[vertexAttributes * 4];
        for (int i = 3; i < CurrentAttributes.Length; i += 4)
            CurrentAttributes[i] = 1;
    }

    public Capability Enabled { get; set; } = Capability.Dither;

    // Blending
    public float[] BlendColor { get; } = [0, 0, 0, 0];

    public uint BlendEquationRgb { get; set; } = GL_FUNC_ADD;

    public uint BlendEquationAlpha { get; set; } = GL_FUNC_ADD;

    public uint BlendSourceRgb { get; set; } = GL_ONE;

    public uint BlendTargetRgb { get; set; } = GL_ZERO;

    public uint BlendSourceAlpha { get; set; } = GL_ONE;

    public uint BlendTargetAlpha { get; set; } = GL_ZERO;

    // What clear writes, and what drawing may write
    public float[] ClearColor { get; } = [0, 0, 0, 0];

    public float ClearDepth { get; set; } = 1;

    public int ClearStencil { get; set; }

    public bool[] ColorMask { get; } = [true, true, true, true];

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

    // How pixels lie in the memory of a script
    public int PackAlignment { get; set; } = 4;

    public int UnpackAlignment { get; set; } = 4;

    public bool UnpackFlipY { get; set; }

    public bool UnpackPremultiplyAlpha { get; set; }

    public uint UnpackColorspaceConversion { get; set; } = BrowserDefaultWebGL;

    // What is bound
    public WebGLBuffer? ArrayBuffer { get; set; }

    public WebGLFramebuffer? Framebuffer { get; set; }

    /// <summary>Whether shaders draw into the drawing buffer, which they do unless the page says otherwise.</summary>
    public uint DrawBuffer { get; set; } = GL_BACK;

    public WebGLRenderbuffer? Renderbuffer { get; set; }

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
    public float[] CurrentAttributes { get; }

    /// <summary>The sides that a name such as <c>FRONT_AND_BACK</c> stands for.</summary>
    public ReadOnlySpan<StencilFace> SidesOf(uint face) => face switch
    {
        GL_FRONT => _sides.AsSpan(0, 1),
        GL_BACK => _sides.AsSpan(1, 1),
        _ => _sides,
    };

    /// <summary>Whether something is switched on.</summary>
    public bool Has(Capability capability) => (Enabled & capability) != 0;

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
        _ => Capability.None,
    };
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

/// <summary>The textures that are bound to one unit.</summary>
internal struct TextureUnit
{
    public WebGLTexture? Texture2D { get; set; }

    public WebGLTexture? CubeMap { get; set; }
}
