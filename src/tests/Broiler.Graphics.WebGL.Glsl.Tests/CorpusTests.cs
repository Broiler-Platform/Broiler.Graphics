using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Compares the front end with Chromium (roadmap M4-10): on the shaders of the Khronos conformance suite,
/// and on small shaders for questions that the specification leaves open.
/// <para>
/// A shader that Chromium accepts must never be refused. The other way round the front end is not
/// finished: it does not know types and scopes yet, so many bad shaders still pass. The numbers of those
/// it does refuse may only rise.
/// </para>
/// </summary>
internal static partial class CorpusTests
{
    // Raise these when more bad shaders are caught. Never lower them.
    private const int SuiteFloor = 1365;
    private const int CornerCaseFloor = 360;

    /// <summary>
    /// Where the first error is on another line than in Chromium, and why that is right or will change.
    /// </summary>
    private static readonly Dictionary<string, string> OtherLines = new(StringComparer.Ordinal)
    {
        ["text: line after continuation counts as"] = "Chromium knows that a name is no type without looking at the next token, which has an error of its own.",
        ["statements: { do {} while (k) }"] = "Chromium first complains about the kind of loop. That check comes with roadmap task M4-5.",
    };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach ((string name, Func<IReadOnlyList<RecordedShader>> shaders, int floor) in new[]
        {
            ("suite", (Func<IReadOnlyList<RecordedShader>>)(() => ShaderCorpus.Suite), SuiteFloor),
            ("corner cases", () => ShaderCorpus.CornerCases, CornerCaseFloor),
        })
        {
            tests.Add(($"{name}: whatever Chromium accepts is accepted", () => AcceptedShadersAreAccepted(shaders())));
            tests.Add(($"{name}: no fewer bad shaders are refused than before", () => BadShadersAreRefused(shaders(), floor)));
            tests.Add(($"{name}: the first error is on the line that Chromium names", () => LinesAreTheSame(shaders())));
            tests.Add(($"{name}: a shader written back from its tree has the same tree", () => TreesSurviveWriting(shaders())));
        }

        tests.Add(("suite: hardly any shader needs an extension that does not exist here", FewShadersAreLeftOut));
    }

    private static void AcceptedShadersAreAccepted(IReadOnlyList<RecordedShader> shaders)
    {
        var refused = new List<string>();
        foreach ((RecordedShader shader, GlslDiagnostics diagnostics) in ReadAll(shaders))
        {
            if (shader.Accepted && diagnostics.HasErrors)
                refused.Add($"{shader.Name} ({shader.Stage}): {Reading.FirstError(diagnostics)}");
        }

        AssertEx.IsTrue(refused.Count == 0, Describe(refused, "shaders are refused although Chromium accepts them"));
    }

    private static void BadShadersAreRefused(IReadOnlyList<RecordedShader> shaders, int floor)
    {
        int refused = ReadAll(shaders).Count(result => !result.Shader.Accepted && result.Diagnostics.HasErrors);
        int all = shaders.Count(shader => !shader.Accepted);
        Console.WriteLine($"         {refused} of {all} that Chromium refuses");
        AssertEx.IsTrue(refused >= floor, $"Only {refused} bad shaders are refused, and it was {floor} before.");
        AssertEx.IsTrue(refused == floor, $"{refused} bad shaders are refused now. Please raise the floor from {floor}, so that it stays that way.");
    }

    private static void LinesAreTheSame(IReadOnlyList<RecordedShader> shaders)
    {
        var different = new List<string>();
        foreach ((RecordedShader shader, GlslDiagnostics diagnostics) in ReadAll(shaders))
        {
            // For a few errors, such as an expression that is too complex, Chromium names no line.
            Match place = PlaceOfError().Match(shader.Log);
            if (shader.Accepted || !place.Success || Reading.FirstError(diagnostics) is not { } error)
                continue;
            var expected = new GlslPosition(
                int.Parse(place.Groups["source"].Value, CultureInfo.InvariantCulture),
                int.Parse(place.Groups["line"].Value, CultureInfo.InvariantCulture));
            if (error.Position != expected && !OtherLines.ContainsKey(shader.Name))
                different.Add($"{shader.Name}: {error} | Chromium: {place.Value}");
        }

        AssertEx.IsTrue(different.Count == 0, Describe(different, "errors are on another line"));
    }

    private static void TreesSurviveWriting(IReadOnlyList<RecordedShader> shaders)
    {
        var changed = new List<string>();
        foreach (RecordedShader shader in shaders)
        {
            if (shader.Extensions is not { } extensions)
                continue;
            (GlslShaderSyntax tree, GlslDiagnostics diagnostics) = Reading.Read(shader.Source, extensions);
            if (diagnostics.HasErrors)
                continue;
            string written = SyntaxText.Of(tree);
            (GlslShaderSyntax again, GlslDiagnostics diagnosticsAgain) = Reading.Read(written, extensions, Reading.LimitsForWritten);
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

    private static IEnumerable<(RecordedShader Shader, GlslDiagnostics Diagnostics)> ReadAll(IReadOnlyList<RecordedShader> shaders)
    {
        foreach (RecordedShader shader in shaders)
        {
            if (shader.Extensions is { } extensions)
                yield return (shader, Reading.Read(shader.Source, extensions).Diagnostics);
        }
    }

    private static string Describe(List<string> items, string what) =>
        $"{items.Count} {what}:\n           {string.Join("\n           ", items.Take(20))}";

    [GeneratedRegex(@"^ERROR: (?<source>-?\d+):(?<line>-?\d+): .*", RegexOptions.Multiline)]
    private static partial Regex PlaceOfError();
}
