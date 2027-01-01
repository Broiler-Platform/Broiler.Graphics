using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Stands between the shaders of a page and the graphics driver. It checks WebGL 1 shaders and writes new
/// ones that do the same, so the driver never sees what the page wrote.
/// </summary>
public static class GlslFrontEnd
{
    /// <summary>Checks a shader, and writes it for the driver if it has no error.</summary>
    /// <param name="stage">Whether it is a vertex shader or a fragment shader.</param>
    /// <param name="source">What the page wrote.</param>
    /// <param name="extensions">The extensions that the page has enabled on its context by now.</param>
    /// <param name="resources">What the driver can take.</param>
    public static GlslTranslation Translate(GlslStage stage, string source, GlslExtensions extensions, GlslResources resources)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(resources);
        return GlslTranslation.Of(stage, source, extensions, resources, GlslLimits.Default, samplersAreHigh: false);
    }

    /// <summary>
    /// Decides whether two shaders fit together. If they do, the driver takes them too, and what the page
    /// may ask about the program is known.
    /// </summary>
    /// <param name="vertex">A vertex shader. If it had an error, the program has one as well, and the same
    /// goes for the other one.</param>
    /// <param name="fragment">A fragment shader.</param>
    /// <param name="resources">What the driver can take.</param>
    public static GlslProgram Link(GlslTranslation vertex, GlslTranslation fragment, GlslResources resources)
    {
        ArgumentNullException.ThrowIfNull(vertex);
        ArgumentNullException.ThrowIfNull(fragment);
        ArgumentNullException.ThrowIfNull(resources);
        if (vertex.Stage != GlslStage.Vertex)
            throw new ArgumentException("This is a fragment shader.", nameof(vertex));
        if (fragment.Stage != GlslStage.Fragment)
            throw new ArgumentException("This is a vertex shader.", nameof(fragment));
        return GlslLinker.Link(vertex, fragment, resources);
    }
}

/// <summary>What came of a shader.</summary>
public sealed class GlslTranslation
{
    private readonly string _source;
    private readonly GlslExtensions _extensions;
    private readonly GlslResources _resources;
    private readonly GlslLimits _limits;

    private GlslTranslation(
        GlslStage stage, string source, GlslExtensions extensions, GlslResources resources, GlslLimits limits, string infoLog, string? driverSource, GlslInterface? shared)
    {
        Stage = stage;
        _source = source;
        _extensions = extensions;
        _resources = resources;
        _limits = limits;
        InfoLog = infoLog;
        DriverSource = driverSource;
        Interface = shared;
    }

    /// <summary>Whether it is a vertex shader or a fragment shader.</summary>
    public GlslStage Stage { get; }

    /// <summary>
    /// Errors and warnings, one on each line, in the form that browsers use:
    /// <c>ERROR: 0:7: 'foo' : syntax error</c>.
    /// </summary>
    public string InfoLog { get; }

    /// <summary>
    /// The shader for the driver, in GLSL ES 3.00. Null if there was an error. Drivers for OpenGL ES 3 and
    /// those for desktop OpenGL 4.3 or later take it. Pages can see it through <c>WEBGL_debug_shaders</c>.
    /// </summary>
    public string? DriverSource { get; }

    /// <summary>What <see cref="GlslLinker"/> needs. Null if there was an error.</summary>
    internal GlslInterface? Interface { get; }

    internal static GlslTranslation Of(GlslStage stage, string source, GlslExtensions extensions, GlslResources resources, GlslLimits limits, bool samplersAreHigh)
    {
        var diagnostics = new GlslDiagnostics(limits);
        GlslShader shader = GlslReader.Check(stage, source, extensions, resources, limits, diagnostics);
        string? written = diagnostics.HasErrors ? null : GlslWriter.Write(shader, resources, limits, diagnostics, samplersAreHigh);
        return new GlslTranslation(
            stage, source, extensions, resources, limits, diagnostics.ToLog(), written, written is null ? null : GlslInterface.Of(shader, resources));
    }

    /// <summary>The same shader, with <c>highp</c> for every sampler.</summary>
    internal GlslTranslation WithHighSamplers() => Of(Stage, _source, _extensions, _resources, _limits, samplersAreHigh: true);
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
    /// precisions, because browsers accept this and drivers do not.
    /// </summary>
    public string VertexSource { get; private init; } = "";

    /// <summary>The same for the fragment shader.</summary>
    public string FragmentSource { get; private init; } = "";

    /// <summary>The attributes that the program uses.</summary>
    public IReadOnlyList<GlslActiveVariable> Attributes { get; private init; } = [];

    /// <summary>The uniforms that either shader uses.</summary>
    public IReadOnlyList<GlslActiveVariable> Uniforms { get; private init; } = [];

    /// <summary>
    /// How many buffers the program draws to. If it is 0, the shader gives no colour at all, and the caller
    /// has to see to it that what is in the buffers stays as it is (WebGL 1.0, 6.38).
    /// </summary>
    public int ColorOutputs { get; private init; }

    internal static GlslProgram Failed(IEnumerable<string> reasons) => new() { InfoLog = string.Join('\n', reasons) };

    internal static GlslProgram Linked(
        GlslTranslation vertex, GlslTranslation fragment, IReadOnlyList<GlslActiveVariable> attributes, IReadOnlyList<GlslActiveVariable> uniforms) => new()
        {
            IsLinked = true,
            VertexSource = vertex.DriverSource!,
            FragmentSource = fragment.DriverSource!,
            Attributes = attributes,
            Uniforms = uniforms,
            ColorOutputs = fragment.Interface!.ColorOutputs,
        };
}

/// <summary>
/// An attribute or a uniform that a program uses. A driver may find out that it can do without one, or
/// without the end of an array, and then it has no location for that. A page should not notice.
/// </summary>
/// <param name="Name">The name that the page gave it, such as <c>lights[0].color</c>. For an array it ends in
/// <c>[0]</c>, and so does the next one.</param>
/// <param name="DriverName">The name that the driver knows it by. The variables of the language, whose names
/// start with <c>gl_</c>, have the same there.</param>
/// <param name="Type">The type in OpenGL's numbers, such as 0x8B51 for <c>vec3</c>. For an array, that of an element.</param>
/// <param name="Size">The number of elements, or 1.</param>
public sealed record GlslActiveVariable(string Name, string DriverName, uint Type, int Size);
