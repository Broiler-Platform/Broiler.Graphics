using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Compares the front end with Chromium on small pieces of shaders, one rule at a time (roadmap M4-4 and
/// M4-5). Corpus/README.md says how to add one.
/// </summary>
internal static class SnippetTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (SnippetGroup group in ShaderCorpus.Snippets)
        {
            int count = group.Accepted.Count + group.Refused.Count;
            tests.Add(($"snippets: {group.Name}, {count} pieces are judged as in Chromium", () => VerdictsAreTheSame(group)));
        }
    }

    private static void VerdictsAreTheSame(SnippetGroup group)
    {
        var wrong = new List<string>();
        foreach ((string snippet, bool isAccepted) in group.Accepted.Select(snippet => (snippet, true)).Concat(group.Refused.Select(snippet => (snippet, false))))
        {
            GlslDiagnostics diagnostics = Reading.Check(group.Stage, group.Before + snippet + group.After, isWebGL2: group.IsWebGL2).Diagnostics;
            bool shouldBeAccepted = isAccepted != group.Different.ContainsKey(snippet);
            if (diagnostics.HasErrors == shouldBeAccepted)
                wrong.Add($"{snippet}   {Reading.FirstError(diagnostics)?.ToString() ?? "is accepted"}");
        }

        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "pieces are judged differently"));
    }
}
