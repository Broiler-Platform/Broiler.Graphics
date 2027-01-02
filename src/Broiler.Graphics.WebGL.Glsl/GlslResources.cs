namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// What a context and its graphics driver can take. Shaders read most of these numbers as
/// <c>gl_MaxVertexAttribs</c> and so on, and pages as <c>MAX_VERTEX_ATTRIBS</c>. The defaults are what every
/// implementation has at least: one of OpenGL ES 2.0 for what WebGL 1 knows, and one of OpenGL ES 3.0 for the rest.
/// <para>
/// What the front end writes can have uniforms of its own: three in a vertex shader and one in a fragment shader. So
/// the numbers of vectors for uniforms should be smaller than the driver's by as many. Otherwise a program that uses
/// them all may not link.
/// </para>
/// </summary>
public sealed record GlslResources
{
    /// <summary>
    /// The context is one of WebGL 2. Then a shader can be written in GLSL ES 3.00 as well, and names can have 1,024
    /// characters in place of 256.
    /// </summary>
    public bool IsWebGL2 { get; init; }

    /// <summary>Attributes of a vertex shader. A matrix counts once for each column.</summary>
    public int VertexAttribs { get; init; } = 8;

    /// <summary>Vectors of four numbers for the uniforms of a vertex shader.</summary>
    public int VertexUniformVectors { get; init; } = 128;

    /// <summary>Vectors of four numbers that go from the vertex shader to the fragment shader.</summary>
    public int VaryingVectors { get; init; } = 8;

    /// <summary>The same for what leaves a vertex shader in GLSL ES 3.00, where the two sides are counted apart.</summary>
    public int VertexOutputVectors { get; init; } = 16;

    /// <summary>The same for what comes into a fragment shader in GLSL ES 3.00.</summary>
    public int FragmentInputVectors { get; init; } = 15;

    /// <summary>Samplers of a vertex shader.</summary>
    public int VertexTextureImageUnits { get; init; }

    /// <summary>Samplers of both shaders together. One that both use counts twice.</summary>
    public int CombinedTextureImageUnits { get; init; } = 8;

    /// <summary>Samplers of a fragment shader.</summary>
    public int TextureImageUnits { get; init; } = 8;

    /// <summary>Vectors of four numbers for the uniforms of a fragment shader.</summary>
    public int FragmentUniformVectors { get; init; } = 16;

    /// <summary>
    /// Buffers that a fragment shader can draw to. In WebGL 1, this counts only while the page has
    /// <c>WEBGL_draw_buffers</c> enabled. Otherwise there is one.
    /// </summary>
    public int DrawBuffers { get; init; } = 1;

    /// <summary>The smallest offset, in pixels of the texture, for functions like <c>textureOffset</c>.</summary>
    public int MinTexelOffset { get; init; } = -8;

    /// <summary>The largest one.</summary>
    public int MaxTexelOffset { get; init; } = 7;

    /// <summary>Blocks of uniforms in a vertex shader. An array counts once for each element.</summary>
    public int VertexUniformBlocks { get; init; } = 12;

    /// <summary>Blocks of uniforms in a fragment shader.</summary>
    public int FragmentUniformBlocks { get; init; } = 12;

    /// <summary>Blocks of uniforms in both shaders together. One that both use counts twice.</summary>
    public int CombinedUniformBlocks { get; init; } = 24;

    /// <summary>Bytes in one block of uniforms.</summary>
    public int UniformBlockSize { get; init; } = 16384;

    /// <summary>Numbers that can be captured from a vertex shader into one buffer.</summary>
    public int CapturedComponents { get; init; } = 64;

    /// <summary>The same for a buffer that takes only one variable.</summary>
    public int SeparatelyCapturedComponents { get; init; } = 4;

    /// <summary>
    /// Whether the driver must not get coordinates for a texture that are not a number, such as <c>0.0 / 0.0</c>.
    /// Mesa's software driver then reads from an accidental address if it knows the coordinates when it
    /// translates the shader. That ends the process, or shows the page what is there. If this is set, the
    /// front end writes a <c>clamp</c> around them.
    /// </summary>
    public bool ClampsCoordinates { get; init; }

    /// <summary>
    /// Whether the driver sees <c>lowp</c> and <c>mediump</c> where the page wrote them. Otherwise everything becomes
    /// <c>highp</c>, as in browsers on PCs. Graphics hardware there calculates with 32 bits, and pages count on
    /// that, often without knowing it. But a driver may take 16 bits if it is allowed to, and Mesa does. Then there
    /// is nothing left of a noise like <c>fract(sin(x) * 43758.5453)</c>, and what comes from a texture with 32 bits has only
    /// 16, because <c>lowp</c> is the default for samplers. On phones, fewer bits make shaders faster, and browsers
    /// pass the words on.
    /// </summary>
    public bool KeepsPrecision { get; init; }

    /// <summary>
    /// Whether the driver leaves out a point as soon as its centre is outside of the view, as desktop OpenGL does. OpenGL ES
    /// still draws what can be seen of it. If this is set, whoever draws points has to make the view larger, and the shader
    /// makes its positions smaller by the same factor (<see cref="GlslProgram.PointShrink"/>).
    /// </summary>
    public bool DropsPoints { get; init; }

    /// <summary>The newest version of the language that the context knows.</summary>
    internal GlslVersion Newest => IsWebGL2 ? GlslVersion.Es300 : GlslVersion.Es100;
}
