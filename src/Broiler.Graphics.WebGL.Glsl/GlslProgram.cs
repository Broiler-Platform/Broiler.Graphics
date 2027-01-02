using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>What a page can ask for before it puts two shaders together.</summary>
public sealed record GlslLinkRequest
{
    private static readonly Dictionary<string, uint> NoLocations = [];

    /// <summary>
    /// The places that the page wants for attributes (<c>bindAttribLocation</c>). A place that the shader itself
    /// gives goes first, and names that the shader does not have do not matter.
    /// </summary>
    public IReadOnlyDictionary<string, uint> AttributeLocations { get; init; } = NoLocations;

    /// <summary>
    /// What is to be captured from the vertex shader into buffers (<c>transformFeedbackVaryings</c>), such as
    /// <c>gl_Position</c> or <c>light.color</c>.
    /// </summary>
    public IReadOnlyList<string> CapturedVaryings { get; init; } = [];

    /// <summary>Each of them goes into a buffer of its own. Otherwise they stand in one buffer, one after the other.</summary>
    public bool CapturesSeparately { get; init; }
}

/// <summary>What came of putting two shaders together.</summary>
public sealed class GlslProgram
{
    /// <summary>Whether the shaders fit together. If not, all the rest is empty.</summary>
    public bool IsLinked { get; private init; }

    /// <summary>Why they do not fit, with one reason on each line.</summary>
    public string InfoLog { get; private init; } = "";

    /// <summary>
    /// The vertex shader to give to the driver for this program. Nearly always that is the very string that
    /// <see cref="GlslTranslation.DriverSource"/> has. It is another one if the page gives one sampler two
    /// precisions and the driver sees them (<see cref="GlslResources.KeepsPrecision"/>), because browsers accept
    /// this and drivers do not.
    /// </summary>
    public string VertexSource { get; private init; } = "";

    /// <summary>The same for the fragment shader.</summary>
    public string FragmentSource { get; private init; } = "";

    /// <summary>
    /// The attributes that the program uses, each with its place. The caller has to bind them before it links, for
    /// otherwise every driver does it in its own way.
    /// </summary>
    public IReadOnlyList<GlslActiveVariable> Attributes { get; private init; } = [];

    /// <summary>The uniforms that either shader uses, and all those that are in <see cref="Blocks"/>.</summary>
    public IReadOnlyList<GlslActiveVariable> Uniforms { get; private init; } = [];

    /// <summary>
    /// The blocks of uniforms, one for each element of an array. Those that no shader uses are here as well, for a page
    /// can ask about them, and has to give them a buffer (OpenGL ES 3.0, 2.12.6). The driver does not get to see these.
    /// </summary>
    public IReadOnlyList<GlslActiveBlock> Blocks { get; private init; } = [];

    /// <summary>
    /// What a fragment shader in GLSL ES 3.00 gives to the buffers, each with its place. One that the shader never names is
    /// not here, and then the page cannot draw to that buffer (WebGL 2.0, 6.4). In GLSL ES 1.00, only the language itself
    /// has variables for this.
    /// </summary>
    public IReadOnlyList<GlslActiveVariable> Outputs { get; private init; } = [];

    /// <summary>What the page wanted to have captured.</summary>
    public IReadOnlyList<GlslActiveVariable> CapturedVaryings { get; private init; } = [];

    /// <summary>
    /// How many buffers the program draws to, or one more than the last of them. If it is 0, the shader gives no colour
    /// at all. Drivers may write anything then, so nobody should let such a program draw into a buffer.
    /// </summary>
    public int ColorOutputs { get; private init; }

    /// <summary>
    /// The driver's name of a uniform that has to hold <c>gl_DrawID</c>, or null if the vertex shader does not ask for that.
    /// Whoever makes many draws of one call sets it before each of them, and to 0 afterwards. No page learns of it.
    /// </summary>
    public string? DrawNumber { get; private init; }

    /// <summary>
    /// The driver's name of a uniform that says by which part the positions become smaller, for both directions. Null if no
    /// point can be larger than a pixel, or if the driver draws them as it should (<see cref="GlslResources.DropsPoints"/>).
    /// At (0, 0), where every uniform starts, nothing happens. It has to be there again for everything else that is drawn.
    /// </summary>
    public string? PointShrink { get; private init; }

    internal static GlslProgram Failed(IEnumerable<string> reasons) => new() { InfoLog = string.Join('\n', reasons) };

    internal static GlslProgram Linked(
        GlslTranslation vertex,
        GlslTranslation fragment,
        IReadOnlyList<GlslActiveVariable> attributes,
        IReadOnlyList<GlslActiveVariable> uniforms,
        IReadOnlyList<GlslActiveBlock> blocks,
        IReadOnlyList<GlslActiveVariable> outputs,
        IReadOnlyList<GlslActiveVariable> captured) => new()
        {
            IsLinked = true,
            VertexSource = vertex.DriverSource!,
            FragmentSource = fragment.DriverSource!,
            Attributes = attributes,
            Uniforms = uniforms,
            Blocks = blocks,
            Outputs = outputs,
            CapturedVaryings = captured,
            ColorOutputs = fragment.Interface!.ColorOutputs,
            DrawNumber = vertex.Interface!.BuiltIns.Any(variable => variable is { IsActive: true, Name: GlslBuiltIns.DrawNumberName }) ? GlslWriter.DrawNumber : null,
            PointShrink = vertex.ShrinksPoints ? GlslWriter.PointShrink : null,
        };
}

/// <summary>
/// An attribute or a uniform that a program uses, or something that leaves it. A driver may find out that it can do
/// without one, or without the end of an array, and then it has no location for that. A page should not notice.
/// </summary>
/// <param name="Name">The name that the page gave it, such as <c>lights[0].color</c>. For an array it ends in
/// <c>[0]</c>, and so does the next one.</param>
/// <param name="DriverName">The name that the driver knows it by. The variables of the language, whose names
/// start with <c>gl_</c>, have the same there.</param>
/// <param name="Type">The type in OpenGL's numbers, such as 0x8B51 for <c>vec3</c>. For an array, that of an element.</param>
/// <param name="Size">The number of elements, or 1.</param>
public sealed record GlslActiveVariable(string Name, string DriverName, uint Type, int Size)
{
    /// <summary>
    /// The place of an attribute, or of what a fragment shader gives to a buffer. Null for everything else, and for the
    /// attributes that OpenGL fills in itself, such as <c>gl_VertexID</c>.
    /// </summary>
    public int? Location { get; init; }

    /// <summary>Where a uniform stands in its block. Null if it is in none.</summary>
    public GlslBlockPlace? Place { get; init; }
}

/// <summary>Where a uniform stands in a block, which <c>std140</c> says alike for all drivers.</summary>
/// <param name="Block">The number of the block in <see cref="GlslProgram.Blocks"/>. For an array of blocks, that of the first one.</param>
/// <param name="Offset">Bytes from the start of the block.</param>
/// <param name="ArrayStride">Bytes from one element to the next, or 0 if it is no array.</param>
/// <param name="MatrixStride">Bytes from one column of a matrix to the next, or from one row to the next, or 0 if it is no matrix.</param>
/// <param name="IsRowMajor">It is a matrix that lies there row by row.</param>
public readonly record struct GlslBlockPlace(int Block, int Offset, int ArrayStride, int MatrixStride, bool IsRowMajor);

/// <summary>Uniforms that get their values together, from a buffer.</summary>
/// <param name="Name">The name that the page gave it. If it is one of an array, that ends in a number, as in <c>lights[1]</c>.</param>
/// <param name="DriverName">The name that the driver knows it by.</param>
/// <param name="Size">The bytes that a buffer has to have for it.</param>
/// <param name="IsInVertexShader">Whether the vertex shader uses one of the uniforms. For an array, this is the same for every element.</param>
/// <param name="IsInFragmentShader">Whether the fragment shader does.</param>
public sealed record GlslActiveBlock(string Name, string DriverName, int Size, bool IsInVertexShader, bool IsInFragmentShader);
