using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Damages recorded shaders at random and checks them (a first step of roadmap M4-11). Whatever comes in,
/// the front end has to answer with a tree or with a message. The random numbers always start the same
/// way, so a failure can be repeated.
/// </summary>
internal static class FuzzTests
{
    private const int Rounds = 40_000;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (bool isWebGL2 in new[] { false, true })
        {
            string version = isWebGL2 ? " of WebGL 2" : "";
            tests.Add(($"fuzz: {Rounds} damaged shaders{version} end in a tree or a message", () => DamagedShadersAreHarmless(isWebGL2)));
            tests.Add(($"fuzz: shaders{version} put together from pieces end in a tree or a message", () => PiecesAreHarmless(isWebGL2)));
        }

        tests.Add(("fuzz: the first cases of the long run find nothing", ShortRunFindsNothing));
    }

    private static void DamagedShadersAreHarmless(bool isWebGL2)
    {
        var random = new Random(20261230);
        string[] sources =
        [
            .. (isWebGL2 ? ShaderCorpus.SuiteOfWebGL2 : ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases)).Select(shader => shader.Source).Where(source => source.Length < 3000),
            .. ShaderCorpus.Snippets.Where(group => group.IsWebGL2 == isWebGL2).SelectMany(group => group.Accepted.Select(snippet => group.Before + snippet + group.After)),
        ];
        int accepted = 0;
        for (int round = 0; round < Rounds; round++)
        {
            if (Check(ShaderChanges.Damage(sources[random.Next(sources.Length)], sources, random, isWebGL2), isWebGL2, $"round {round}"))
                accepted++;
        }

        // If nearly everything were refused, only the first few steps of the front end would be tested.
        AssertEx.IsTrue(accepted > Rounds / 20, $"Only {accepted} of {Rounds} damaged shaders are still in order.");
    }

    private static void PiecesAreHarmless(bool isWebGL2)
    {
        var random = new Random(4711);
        for (int round = 0; round < Rounds; round++)
            Check(ShaderChanges.Pile(random, isWebGL2), isWebGL2, $"round {round}");
    }

    /// <summary>
    /// What a nightly job does for much longer (<see cref="FuzzRun"/>). It works in processes of its own, so a
    /// driver that crashes does not end the tests.
    /// </summary>
    private static void ShortRunFindsNothing()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"broiler-fuzz-{Environment.ProcessId}");
        string[] contexts = OpenGlDriver.IsAvailable ? ["es", "desktop"] : ["none"];
        (string Version, string Context, int From)[] runs = [.. from version in new[] { "1", "2" } from i in Enumerable.Range(0, contexts.Length) select (version, contexts[i], 1 + (i * 1000))];
        var said = new List<string>();
        int findings = runs.AsParallel().Sum(run => FuzzRun.Run(
            ["--webgl", run.Version, "--from", $"{run.From}", "--count", "400", "--minutes", "10", "--context", run.Context, "--out", Path.Combine(folder, run.Context + run.Version)],
            line =>
            {
                lock (said)
                    said.Add(line);
            }));
        AssertEx.IsTrue(findings == 0 && !said.Any(line => line.StartsWith("UNSURE", StringComparison.Ordinal)), string.Join('\n', said));
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>
    /// Checks a shader in both roles. If its grammar is in order, it is also written and read again.
    /// Answers whether the grammar is in order.
    /// </summary>
    private static bool Check(string source, bool isWebGL2, string name)
    {
        // Little macros can still ask for a lot, so the work they may cause is kept small here.
        GlslLimits limits = (isWebGL2 ? GlslLimits.WebGL2 : GlslLimits.Default) with { ExpansionSteps = 20_000 };
        GlslExtensions extensions = isWebGL2 ? GlslExtensions.None : GlslExtensions.All;
        try
        {
            Reading.Check(GlslStage.Vertex, source, extensions, limits, isWebGL2);
            Reading.Check(GlslStage.Fragment, source, extensions, limits, isWebGL2);
            (GlslShaderSyntax tree, GlslDiagnostics diagnostics) = Reading.Read(source, extensions, limits, isWebGL2);
            string written = SyntaxText.Of(tree);
            if (diagnostics.HasErrors)
                return false;
            (GlslShaderSyntax again, GlslDiagnostics diagnosticsAgain) = Reading.Read(written, extensions, Reading.LimitsForWritten, isWebGL2);
            AssertEx.IsFalse(diagnosticsAgain.HasErrors, diagnosticsAgain.ToLog());
            AssertEx.AreEqual(written, SyntaxText.Of(again), "The tree changes when it is written and read again.");
            return true;
        }
        catch (Exception ex)
        {
            throw new AssertException($"{name}: {ex.GetType().Name}: {ex.Message}\n{source}");
        }
    }
}
