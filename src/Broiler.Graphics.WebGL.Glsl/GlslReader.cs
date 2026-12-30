using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>A shader that has been read.</summary>
/// <param name="Declarations">Everything up to the first syntax error.</param>
internal sealed record GlslShaderSyntax(IReadOnlyList<GlslDeclaration> Declarations, GlslExtensionSet Extensions, bool InvariantVaryings);

/// <summary>
/// Reads a WebGL 1 shader: its text, its directives and its grammar. Types, scopes and the other rules
/// that need to know what a name means are not checked yet, so a shader without an error here can still
/// be wrong.
/// </summary>
internal static class GlslReader
{
    /// <param name="available">The extensions that the page has enabled on its context.</param>
    public static GlslShaderSyntax Read(string source, GlslExtensions available, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var preprocessor = new GlslPreprocessor(source, available, limits, diagnostics);
        IReadOnlyList<GlslDeclaration> declarations = GlslParser.Parse(preprocessor, limits, diagnostics);
        return new GlslShaderSyntax(declarations, preprocessor.Extensions, preprocessor.InvariantVaryings);
    }
}
