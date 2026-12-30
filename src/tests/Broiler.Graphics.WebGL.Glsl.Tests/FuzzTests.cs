using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Damages recorded shaders at random and checks them (a first step of roadmap M4-11). Whatever comes in,
/// the front end has to answer with a tree or with a message. The random numbers always start the same
/// way, so a failure can be repeated.
/// </summary>
internal static class FuzzTests
{
    private const int Rounds = 40_000;

    private static readonly string[] Pieces =
    [
        "(", ")", "[", "]", "{", "}", ",", ";", ".", "?", ":", "=", "==", "+", "-", "*", "/", "%", "!", "<", "<<", ">", "&", "&&", "|", "||", "^", "^^", "~", "++", "--",
        "#", "\n", "\r", "\\\n", "\\", "/*", "*/", "//", " ", "\t", "\0", "@", "\"", "é", "\ud800", "0", "1.", "0x", "08", "1e", "1u", ".5f", "4294967296", "-2147483648",
        "\n#define A A B\n", "\n#define B A A\n", "\n#define F(x) x F(x)\n", "\n#define G(x, y) F(x) y\n", "\n#undef A\n", "\n#if A\n", "\n#if 1\n", "\n#if 0\n", "\n#ifdef A\n",
        "\n#elif B\n", "\n#else\n", "\n#endif\n", "\n#line 7\n", "\n#line -1 2\n", "\n#error a\n", "\n#pragma STDGL invariant(all)\n", "\n#extension all : warn\n", "\n#version 100\n", " defined ", " __LINE__ ",
        " A ", " B ", " F(", " G(1, ", " if (", " else ", " for (;;) ", " while (", " do ", " return ", " struct ", " struct S { ", " const ", " uniform ", " varying ", " invariant ", " highp ", " precision ",
        " void ", " float ", " vec4 ", " vec4(", " mat2 ", " sampler2D ", " true ", " a ", " gl_FragColor ", " switch ", " in ", " out ",
        " for (int i = 0; i < 3; i++) ", " float a = 1.; ", " const int B = 2; ", " struct S { float a[2]; vec4 b; } s; ", " s ", " S(", ".xyzw", ".a[1]", "[i]", "[2]", " uniform S t; ", " a = a * 2.; ", " float f(float a) { return a; } ", " f(a) ", " vec2(1, 2.) ", " true ? ", " mat3(1.) ",
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(($"fuzz: {Rounds} damaged shaders end in a tree or a message", DamagedShadersAreHarmless));
        tests.Add(("fuzz: shaders put together from pieces end in a tree or a message", PiecesAreHarmless));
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
            var text = new StringBuilder(sources[random.Next(sources.Length)]);
            for (int changes = random.Next(1, 5); changes > 0; changes--)
                Damage(text, sources, random);
            if (Check(text.ToString(), $"round {round}"))
                accepted++;
        }

        // If nearly everything were refused, only the first few steps of the front end would be tested.
        AssertEx.IsTrue(accepted > Rounds / 20, $"Only {accepted} of {Rounds} damaged shaders are still in order.");
    }

    private static void PiecesAreHarmless()
    {
        var random = new Random(4711);
        for (int round = 0; round < Rounds; round++)
        {
            var text = new StringBuilder(random.Next(2) == 0 ? "void main() { " : "");
            for (int i = random.Next(1, 40); i > 0; i--)
                text.Append(Pieces[random.Next(Pieces.Length)]);
            Check(text.ToString(), $"round {round}");
        }
    }

    private static void Damage(StringBuilder text, string[] sources, Random random)
    {
        int at = random.Next(text.Length + 1);
        int length = Math.Min(random.Next(1, 20), text.Length - at);
        switch (random.Next(5))
        {
            case 0:
                text.Remove(at, length);
                break;
            case 1:
                text.Insert(at, Pieces[random.Next(Pieces.Length)]);
                break;
            case 2:
                text.Insert(at, text.ToString(at, length), random.Next(1, 4));
                break;
            case 3:
                string other = sources[random.Next(sources.Length)];
                int from = random.Next(other.Length + 1);
                text.Insert(at, other.AsSpan(from, Math.Min(random.Next(1, 80), other.Length - from)));
                break;
            default:
                if (length > 0)
                    text[at] = (char)random.Next(1, random.Next(10) == 0 ? 0x10000 : 128);
                break;
        }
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
