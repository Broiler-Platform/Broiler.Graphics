using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>A shader that has been read.</summary>
/// <param name="InvariantPragma">Where the shader asks for everything that leaves it to be invariant, or null.</param>
/// <param name="Declarations">Everything up to the first syntax error. The last one can be a function that
/// is not finished.</param>
/// <param name="End">The place where reading ended.</param>
/// <param name="IsComplete">There was no syntax error, so nothing is missing at the end.</param>
internal sealed record GlslShaderSyntax(
    GlslVersion Version, IReadOnlyList<GlslDeclaration> Declarations, GlslExtensionSet Extensions, GlslPosition? InvariantPragma, GlslPosition End, bool IsComplete);

/// <summary>A shader that has been read and checked. If there was an error, some of this can be missing.</summary>
/// <param name="Globals">The variables that the shader declares outside of functions, in the order of the text. Uniforms in
/// a block are not among them.</param>
/// <param name="BuiltIns">The variables of the language, whether the shader uses them or not.</param>
/// <param name="Main">Null if there is none.</param>
internal sealed record GlslShader(
    GlslStage Stage, GlslShaderSyntax Syntax, IReadOnlyList<GlslVariable> Globals, IReadOnlyList<GlslUniformBlock> Blocks, IReadOnlyList<GlslVariable> BuiltIns,
    GlslFunction? Main)
{
    /// <summary>
    /// How many buffers a fragment shader can write to. For more than one, not only the page but also the
    /// shader has to enable the extension (WEBGL_draw_buffers).
    /// </summary>
    public int DrawBuffers(GlslResources resources) =>
        Syntax.Extensions[GlslExtensions.DrawBuffers] == GlslExtensionBehavior.Disable ? 1 : resources.DrawBuffers;
}

/// <summary>Reads and checks shaders. A shader is right if this leaves no error in the messages.</summary>
internal static class GlslReader
{
    /// <summary>
    /// Reads a shader and checks everything that can be said about it alone: its text, its directives,
    /// its grammar, the types and names in it, and what WebGL forbids. The messages come in the order
    /// of the text. If there is no error, the tree also says what is active in it (<see cref="GlslPruner"/>),
    /// and what is left is not too much for a driver (<see cref="GlslEstimator"/>).
    /// </summary>
    /// <param name="available">The extensions that the page has enabled on its context.</param>
    public static GlslShader Check(
        GlslStage stage, string source, GlslExtensions available, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        GlslShaderSyntax syntax = Read(source, available, resources.Newest, limits, diagnostics);
        GlslShader shader = GlslChecker.Check(syntax, stage, resources, limits, diagnostics);
        diagnostics.Sort();
        if (!diagnostics.HasErrors)
            GlslPruner.Prune(shader, diagnostics);
        if (!diagnostics.HasErrors)
            GlslArrayCopies.Mark(shader, diagnostics);
        if (!diagnostics.HasErrors)
            GlslEstimator.Check(shader, resources, limits, diagnostics);
        return shader;
    }

    /// <summary>Reads the text, the directives and the grammar, without asking what a name means.</summary>
    /// <param name="available">The extensions that the page has enabled on its context.</param>
    /// <param name="newest">The newest version of the language that the context knows.</param>
    public static GlslShaderSyntax Read(string source, GlslExtensions available, GlslVersion newest, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var preprocessor = new GlslPreprocessor(source, available, newest, limits, diagnostics);
        return GlslParser.Parse(preprocessor, limits, diagnostics);
    }
}
