using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>Reads shaders for the tests and says what came of it.</summary>
internal static class Reading
{
    /// <summary>What every fragment shader here starts with. It takes up the first line.</summary>
    public const string Start = "precision mediump float;\n";

    /// <summary>The end of a shader that has said all it wants to.</summary>
    public const string Main = "\nvoid main() { }\n";

    /// <summary>
    /// For shaders that <see cref="SyntaxText"/> has written, which have many more parentheses than the
    /// ones they come from.
    /// </summary>
    public static GlslLimits LimitsForWritten { get; } = GlslLimits.WebGL2 with { Nesting = 4 * GlslLimits.Default.Nesting };

    /// <summary>What Chromium said about its graphics driver when the shaders were recorded.</summary>
    public static GlslResources ChromiumResources { get; } = new()
    {
        VertexAttribs = 16,
        VertexUniformVectors = 4096,
        VaryingVectors = 31,
        VertexTextureImageUnits = 32,
        CombinedTextureImageUnits = 64,
        TextureImageUnits = 32,
        FragmentUniformVectors = 4096,
        DrawBuffers = 8,
    };

    /// <summary>The same for a context of WebGL 2.</summary>
    public static GlslResources ChromiumResourcesOfWebGL2 { get; } = ChromiumResources with
    {
        IsWebGL2 = true,
        VertexOutputVectors = 32,
        FragmentInputVectors = 32,
        VertexUniformBlocks = 14,
        FragmentUniformBlocks = 14,
        CombinedUniformBlocks = 60,
        UniformBlockSize = 65536,
        CapturedComponents = 128,
        SeparatelyCapturedComponents = 4,
    };

    /// <param name="keepsPrecision">
    /// As on phones, the driver sees <c>lowp</c> and <c>mediump</c>. Otherwise it is one for desktop OpenGL, which has an idea of
    /// its own about points.
    /// </param>
    public static GlslResources ResourcesFor(bool isWebGL2, bool keepsPrecision = false) =>
        (isWebGL2 ? ChromiumResourcesOfWebGL2 : ChromiumResources) with { KeepsPrecision = keepsPrecision, DropsPoints = !keepsPrecision };

    /// <summary>Checks everything about a shader.</summary>
    public static (GlslShader Shader, GlslDiagnostics Diagnostics) Check(
        GlslStage stage, string source, GlslExtensions extensions = GlslExtensions.None, GlslLimits? limits = null, bool isWebGL2 = false)
    {
        limits ??= isWebGL2 ? GlslLimits.WebGL2 : GlslLimits.Default;
        var diagnostics = new GlslDiagnostics(limits);
        return (GlslReader.Check(stage, source, extensions, ResourcesFor(isWebGL2), limits, diagnostics), diagnostics);
    }

    /// <summary>Checks a shader and writes it for the driver, with other limits than usual. Answers null if it has an error.</summary>
    public static string? Write(GlslStage stage, string source, GlslExtensions extensions, GlslLimits limits, GlslResources? resources = null)
    {
        resources ??= ChromiumResources;
        (GlslShader shader, GlslDiagnostics diagnostics) = Check(stage, source, extensions, limits, resources.IsWebGL2);
        return diagnostics.HasErrors ? null : GlslWriter.Write(shader, resources, limits, diagnostics);
    }

    /// <summary>Checks only the text and the grammar.</summary>
    public static (GlslShaderSyntax Shader, GlslDiagnostics Diagnostics) Read(
        string source, GlslExtensions extensions = GlslExtensions.None, GlslLimits? limits = null, bool isWebGL2 = false)
    {
        limits ??= isWebGL2 ? GlslLimits.WebGL2 : GlslLimits.Default;
        var diagnostics = new GlslDiagnostics(limits);
        return (GlslReader.Read(source, extensions, ResourcesFor(isWebGL2).Newest, limits, diagnostics), diagnostics);
    }

    /// <summary>Expects no error.</summary>
    /// <param name="stage">With a stage, everything is checked, and without one only the text and the grammar.</param>
    public static GlslShaderSyntax Accept(string source, GlslExtensions extensions = GlslExtensions.None, GlslLimits? limits = null, GlslStage? stage = null)
    {
        (GlslShaderSyntax shader, GlslDiagnostics diagnostics) = JudgeOf(source, extensions, limits, stage);
        AssertEx.IsFalse(diagnostics.HasErrors, $"Expected no error in {Quote(source)}, but got {diagnostics.ToLog().Trim()}");
        return shader;
    }

    /// <summary>Expects an error, the first one of which is on <paramref name="line"/> and contains <paramref name="text"/>.</summary>
    /// <param name="stage">With a stage, everything is checked, and without one only the text and the grammar.</param>
    public static void Refuse(string source, int line, string text, GlslExtensions extensions = GlslExtensions.None, GlslLimits? limits = null, GlslStage? stage = null)
    {
        GlslDiagnostic? first = FirstError(JudgeOf(source, extensions, limits, stage).Diagnostics);
        AssertEx.IsTrue(first is not null, $"Expected an error in {Quote(source)}.");
        AssertEx.IsTrue(
            first!.Value.Position.Line == line && first.Value.ToString().Contains(text, StringComparison.Ordinal),
            $"Expected '{text}' in line {line} of {Quote(source)}, but got {first}");
    }

    private static (GlslShaderSyntax Shader, GlslDiagnostics Diagnostics) JudgeOf(string source, GlslExtensions extensions, GlslLimits? limits, GlslStage? stage)
    {
        if (stage is null)
            return Read(source, extensions, limits);
        (GlslShader shader, GlslDiagnostics diagnostics) = Check(stage.Value, source, extensions, limits);
        return (shader.Syntax, diagnostics);
    }

    public static GlslDiagnostic? FirstError(GlslDiagnostics diagnostics)
    {
        foreach (GlslDiagnostic item in diagnostics.Items)
        {
            if (item.Severity == GlslSeverity.Error)
                return item;
        }

        return null;
    }

    /// <summary>The tokens that the preprocessor hands out, with a space between each two.</summary>
    public static string Tokens(string source, GlslExtensions extensions = GlslExtensions.None) =>
        string.Join(' ', TokenList(source, extensions).Select(token => token.Text));

    public static List<GlslToken> TokenList(string source, GlslExtensions extensions = GlslExtensions.None)
    {
        var diagnostics = new GlslDiagnostics(GlslLimits.Default);
        var preprocessor = new GlslPreprocessor(source, extensions, GlslVersion.Es100, GlslLimits.Default, diagnostics);
        var tokens = new List<GlslToken>();
        for (GlslToken token = preprocessor.Next(); token.Kind != GlslTokenKind.EndOfFile; token = preprocessor.Next())
            tokens.Add(token);
        AssertEx.IsFalse(diagnostics.HasErrors, $"Expected no error in {Quote(source)}, but got {diagnostics.ToLog().Trim()}");
        return tokens;
    }

    public static string Quote(string source)
    {
        string text = source.Replace("\r", "\\r").Replace("\n", "\\n");
        return text.Length <= 160 ? $"\"{text}\"" : $"\"{text[..160]}…\"";
    }
}
