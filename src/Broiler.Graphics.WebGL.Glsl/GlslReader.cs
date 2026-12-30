using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>A shader that has been read.</summary>
/// <param name="Declarations">Everything up to the first syntax error. The last one can be a function that
/// is not finished.</param>
/// <param name="End">The place where reading ended.</param>
/// <param name="IsComplete">There was no syntax error, so nothing is missing at the end.</param>
internal sealed record GlslShaderSyntax(
    IReadOnlyList<GlslDeclaration> Declarations, GlslExtensionSet Extensions, bool InvariantVaryings, GlslPosition End, bool IsComplete);

/// <summary>Reads and checks WebGL 1 shaders. A shader is right if this leaves no error in the messages.</summary>
internal static class GlslReader
{
    /// <summary>
    /// Reads a shader and checks everything that can be said about it alone: its text, its directives,
    /// its grammar, the types and names in it, and what WebGL 1 forbids. The messages come in the order
    /// of the text.
    /// </summary>
    /// <param name="available">The extensions that the page has enabled on its context.</param>
    public static GlslShaderSyntax Check(
        GlslStage stage, string source, GlslExtensions available, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        GlslShaderSyntax shader = Read(source, available, limits, diagnostics);
        GlslChecker.Check(shader, stage, resources, limits, diagnostics);
        diagnostics.Sort();
        return shader;
    }

    /// <summary>Reads the text, the directives and the grammar, without asking what a name means.</summary>
    /// <param name="available">The extensions that the page has enabled on its context.</param>
    public static GlslShaderSyntax Read(string source, GlslExtensions available, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var preprocessor = new GlslPreprocessor(source, available, limits, diagnostics);
        return GlslParser.Parse(preprocessor, limits, diagnostics);
    }
}
