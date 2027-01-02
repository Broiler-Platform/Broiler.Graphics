using System;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Stands between the shaders of a page and the graphics driver. It checks shaders and writes new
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
        return GlslTranslation.Of(stage, source, extensions, resources, resources.IsWebGL2 ? GlslLimits.WebGL2 : GlslLimits.Default, samplersAreHigh: false);
    }

    /// <summary>
    /// Decides whether two shaders fit together. If they do, the driver takes them too, and what the page
    /// may ask about the program is known.
    /// </summary>
    /// <param name="vertex">A vertex shader. If it had an error, the program has one as well, and the same
    /// goes for the other one.</param>
    /// <param name="fragment">A fragment shader.</param>
    /// <param name="resources">What the driver can take.</param>
    /// <param name="request">What the page has asked for, if it has.</param>
    public static GlslProgram Link(GlslTranslation vertex, GlslTranslation fragment, GlslResources resources, GlslLinkRequest? request = null)
    {
        ArgumentNullException.ThrowIfNull(vertex);
        ArgumentNullException.ThrowIfNull(fragment);
        ArgumentNullException.ThrowIfNull(resources);
        if (vertex.Stage != GlslStage.Vertex)
            throw new ArgumentException("This is a fragment shader.", nameof(vertex));
        if (fragment.Stage != GlslStage.Fragment)
            throw new ArgumentException("This is a vertex shader.", nameof(fragment));
        return GlslLinker.Link(vertex, fragment, resources, request ?? new GlslLinkRequest());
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

    /// <summary>Whether it has the uniform for <see cref="GlslProgram.PointShrink"/>.</summary>
    internal bool ShrinksPoints => Stage == GlslStage.Vertex && _resources.DropsPoints && Interface!.BuiltIns.Any(variable => variable is { IsActive: true, Name: GlslBuiltIns.PointSizeName });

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
