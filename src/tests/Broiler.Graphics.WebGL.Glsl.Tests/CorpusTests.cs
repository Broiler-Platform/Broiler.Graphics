using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Compares the front end with Chromium (roadmap M4-10): on the shaders of the Khronos conformance suite,
/// and on small shaders for questions that the specification leaves open.
/// </summary>
internal static partial class CorpusTests
{
    private const string ReservedWords = "conformance/glsl/misc/shader-with-reserved-words.html";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach ((string name, Func<IReadOnlyList<RecordedShader>> shaders) in new[]
        {
            ("suite", (Func<IReadOnlyList<RecordedShader>>)(() => ShaderCorpus.Suite)),
            ("suite for WebGL 2", () => ShaderCorpus.SuiteOfWebGL2),
            ("corner cases", () => ShaderCorpus.CornerCases),
        })
        {
            tests.Add(($"{name}: whatever Chromium accepts is accepted", () => VerdictsAreTheSame(shaders(), whereAccepted: true)));
            tests.Add(($"{name}: whatever Chromium refuses is refused", () => VerdictsAreTheSame(shaders(), whereAccepted: false)));
            tests.Add(($"{name}: the first error is on a line that Chromium names", () => LinesAreTheSame(shaders())));
            tests.Add(($"{name}: a shader written back from its tree has the same tree", () => TreesSurviveWriting(shaders())));
        }

        tests.Add(("suite: hardly any shader needs an extension that does not exist here", FewShadersAreLeftOut));
    }

    private static void VerdictsAreTheSame(IReadOnlyList<RecordedShader> shaders, bool whereAccepted)
    {
        var wrong = new List<string>();
        foreach ((RecordedShader shader, GlslDiagnostics diagnostics) in CheckAll(shaders.Where(shader => shader.Accepted == whereAccepted)))
        {
            bool isDifferent = shader.Different is not null || IsDoubleUnderscore(shader);
            if (diagnostics.HasErrors != (shader.Accepted == isDifferent))
                wrong.Add($"{shader.Name} ({shader.Stage}): {Reading.FirstError(diagnostics)?.ToString() ?? shader.Log}");
        }

        AssertEx.IsTrue(wrong.Count == 0, Describe(wrong, whereAccepted ? "shaders are refused although Chromium accepts them" : "shaders are accepted although Chromium refuses them"));
    }

    /// <summary>Chromium still refuses names with two underscores in a row. WebGL 1.0 allows them (6.44).</summary>
    private static bool IsDoubleUnderscore(RecordedShader shader) =>
        !shader.Accepted && shader.Log.Split('\n')[0].Contains("two consecutive underscores", StringComparison.Ordinal);

    private static void LinesAreTheSame(IReadOnlyList<RecordedShader> shaders)
    {
        var different = new List<string>();
        foreach ((RecordedShader shader, GlslDiagnostics diagnostics) in CheckAll(shaders.Where(shader => !shader.Accepted)))
        {
            // For a few errors, such as a missing main function, Chromium names no line or line -1. It looks at some things
            // later than at others, so the first line that it names need not be the first one in the text.
            MatchCollection places = PlaceOfError().Matches(shader.Log);
            if (Reading.FirstError(diagnostics) is not { } error || places.Count == 0 || Number(places[0], "line") < 0)
                continue;
            bool isTheSame = shader.Line is { } line
                ? error.Position.Line == line
                : places.Any(place => (Number(place, "source"), Number(place, "line")) == (error.Position.Source, error.Position.Line));

            // Chromium looks at the name of a structure after its fields.
            bool isKnown = shader.Name == ReservedWords && shader.Source.Contains("struct ", StringComparison.Ordinal);
            if (!isTheSame && !isKnown)
                different.Add($"{shader.Name}: {error} | Chromium: {places[0].Value}");
        }

        AssertEx.IsTrue(different.Count == 0, Describe(different, "errors are on another line"));

        static int Number(Match place, string part) => int.Parse(place.Groups[part].Value, CultureInfo.InvariantCulture);
    }

    private static void TreesSurviveWriting(IReadOnlyList<RecordedShader> shaders)
    {
        var changed = new List<string>();
        foreach (RecordedShader shader in shaders)
        {
            if (shader.Extensions is not { } extensions)
                continue;
            (GlslShaderSyntax tree, GlslDiagnostics diagnostics) = Reading.Read(shader.Source, extensions, isWebGL2: shader.IsWebGL2);
            if (diagnostics.HasErrors)
                continue;
            string written = SyntaxText.Of(tree);
            (GlslShaderSyntax again, GlslDiagnostics diagnosticsAgain) = Reading.Read(written, extensions, Reading.LimitsForWritten, shader.IsWebGL2);
            if (diagnosticsAgain.HasErrors || SyntaxText.Of(again) != written)
                changed.Add($"{shader.Name} ({shader.Stage}): {Reading.FirstError(diagnosticsAgain)}");
        }

        AssertEx.IsTrue(changed.Count == 0, Describe(changed, "shaders change when they are written and read again"));
    }

    private static void FewShadersAreLeftOut()
    {
        int left = ShaderCorpus.Suite.Count(shader => shader.Extensions is null);
        AssertEx.AreEqual(8, left, $"{left} shaders of the suite are left out because of their extensions.");
    }

    private static IEnumerable<(RecordedShader Shader, GlslDiagnostics Diagnostics)> CheckAll(IEnumerable<RecordedShader> shaders)
    {
        foreach (RecordedShader shader in shaders)
        {
            if (shader.Extensions is { } extensions)
                yield return (shader, Reading.Check(shader.Stage, shader.Source, extensions, isWebGL2: shader.IsWebGL2).Diagnostics);
        }
    }

    public static string Describe(List<string> items, string what) =>
        $"{items.Count} {what}:\n           {string.Join("\n           ", items.Take(20))}";

    [GeneratedRegex(@"^ERROR: (?<source>-?\d+):(?<line>-?\d+): .*", RegexOptions.Multiline)]
    private static partial Regex PlaceOfError();
}
