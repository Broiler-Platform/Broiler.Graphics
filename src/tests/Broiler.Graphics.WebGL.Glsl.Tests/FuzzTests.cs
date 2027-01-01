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
        tests.Add(($"fuzz: {Rounds} damaged shaders end in a tree or a message", DamagedShadersAreHarmless));
        tests.Add(("fuzz: shaders put together from pieces end in a tree or a message", PiecesAreHarmless));
        tests.Add(("fuzz: the first cases of the long run find nothing", ShortRunFindsNothing));
    }

    private static void DamagedShadersAreHarmless()
    {
        var random = new Random(20261230);
        string[] sources =
        [
            .. ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases).Select(shader => shader.Source).Where(source => source.Length < 3000),
            .. ShaderCorpus.Snippets.SelectMany(group => group.Accepted.Select(snippet => group.Before + snippet + group.After)),
        ];
        int accepted = 0;
        for (int round = 0; round < Rounds; round++)
        {
            if (Check(ShaderChanges.Damage(sources[random.Next(sources.Length)], sources, random), $"round {round}"))
                accepted++;
        }

        // If nearly everything were refused, only the first few steps of the front end would be tested.
        AssertEx.IsTrue(accepted > Rounds / 20, $"Only {accepted} of {Rounds} damaged shaders are still in order.");
    }

    private static void PiecesAreHarmless()
    {
        var random = new Random(4711);
        for (int round = 0; round < Rounds; round++)
            Check(ShaderChanges.Pile(random), $"round {round}");
    }

    /// <summary>
    /// What a nightly job does for much longer (<see cref="FuzzRun"/>). It works in processes of its own, so a
    /// driver that crashes does not end the tests.
    /// </summary>
    private static void ShortRunFindsNothing()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"broiler-fuzz-{Environment.ProcessId}");
        string[] contexts = OpenGlDriver.IsAvailable ? ["es", "desktop"] : ["none"];
        var said = new List<string>();
        int findings = contexts.Select((context, i) => (context, i)).AsParallel().Sum(run => FuzzRun.Run(
            ["--from", $"{1 + (run.i * 1000)}", "--count", "400", "--minutes", "10", "--context", run.context, "--out", Path.Combine(folder, run.context)],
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
    private static bool Check(string source, string name)
    {
        // Little macros can still ask for a lot, so the work they may cause is kept small here.
        GlslLimits limits = GlslLimits.Default with { ExpansionSteps = 20_000 };
        try
        {
            Reading.Check(GlslStage.Vertex, source, GlslExtensions.All, limits);
            Reading.Check(GlslStage.Fragment, source, GlslExtensions.All, limits);
            (GlslShaderSyntax tree, GlslDiagnostics diagnostics) = Reading.Read(source, GlslExtensions.All, limits);
            string written = SyntaxText.Of(tree);
            if (diagnostics.HasErrors)
                return false;
            AssertEx.AreEqual(written, SyntaxText.Of(Reading.Accept(written, GlslExtensions.All, Reading.LimitsForWritten)), "The tree changes when it is written and read again.");
            return true;
        }
        catch (Exception ex)
        {
            throw new AssertException($"{name}: {ex.GetType().Name}: {ex.Message}\n{source}");
        }
    }
}
