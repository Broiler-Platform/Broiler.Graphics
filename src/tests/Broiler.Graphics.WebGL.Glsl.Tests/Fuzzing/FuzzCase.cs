using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

internal enum FuzzKind
{
    /// <summary>A recorded shader with a few other words.</summary>
    Words,

    /// <summary>A recorded shader with characters changed anywhere.</summary>
    Characters,

    /// <summary>Pieces that seldom fit.</summary>
    Pieces,

    /// <summary>A random program that is valid and draws one point.</summary>
    Drawing,

    /// <summary>
    /// The same, but some variables are read before they have been set, and have to be zero. And every loop hides
    /// its end from the driver, which usually only long ones do.
    /// </summary>
    Unset,

    /// <summary>The same, but short, and full of numbers that are infinite, far apart, or no numbers at all.</summary>
    Wild,

    /// <summary>Two random shaders that may or may not fit together.</summary>
    Linking,

    /// <summary>A recorded shader that is repeated until it is too much, or nearly so.</summary>
    Grown,

    /// <summary>One of <see cref="LargeShaders"/>.</summary>
    Large,
}

/// <summary>
/// One random case (roadmap M4-11). The same number always gives the same one, so whatever a night has found
/// can be looked at again anywhere.
/// </summary>
/// <param name="Text">A shader. For a program it is the vertex shader, <see cref="Between"/> and the fragment shader.</param>
internal sealed record FuzzCase(FuzzKind Kind, long Number, GlslStage Stage, GlslExtensions Extensions, string Text)
{
    public const string Between = "\n//---- the fragment shader ----\n";

    /// <summary>All the work for the driver that a case may ask for. At the real limit, some would take minutes.</summary>
    public static GlslLimits Limits { get; } = GlslLimits.Default with { DriverWork = GlslLimits.Default.DriverWork / 8 };

    private static readonly Lazy<(GlslStage Stage, GlslExtensions Extensions, string Source)[][]> Recorded = new(FindRecorded);
    private static readonly Lazy<string[]> RecordedTexts = new(() => [.. Recorded.Value.SelectMany(list => list).Select(shader => shader.Source).Where(source => source.Length < 3000)]);

    /// <summary>What the driver of the tests can take. It is the one that needs a clamp for coordinates.</summary>
    public static GlslResources Resources { get; } = Reading.ChromiumResources with
    {
        VertexUniformVectors = Reading.ChromiumResources.VertexUniformVectors - 1,
        FragmentUniformVectors = Reading.ChromiumResources.FragmentUniformVectors - 1,
        ClampsCoordinates = true,
    };

    public static FuzzCase Make(FuzzKind kind, long number)
    {
        Random random = RandomFor(kind, number);
        if (kind is FuzzKind.Drawing or FuzzKind.Unset or FuzzKind.Wild or FuzzKind.Linking)
        {
            (string vertex, string fragment) = kind == FuzzKind.Linking ? RandomProgram.Make(random) : RandomShader.Make(random, isAllSet: kind != FuzzKind.Unset, isWild: kind == FuzzKind.Wild);
            return new FuzzCase(kind, number, GlslStage.Fragment, GlslExtensions.None, vertex + Between + fragment);
        }

        if (kind == FuzzKind.Pieces)
            return new FuzzCase(kind, number, (GlslStage)random.Next(2), GlslExtensions.All, ShaderChanges.Pile(random));
        if (kind == FuzzKind.Large)
            return new FuzzCase(kind, number, GlslStage.Fragment, GlslExtensions.None, MakeLarge(random));

        // Shaders of the suite, those of them that need an extension, and small ones that are about one rule.
        var lists = Recorded.Value;
        var list = lists[random.Next(10) switch { < 5 => 0, < 7 => 1, _ => 2 }];
        (GlslStage stage, GlslExtensions extensions, string source) = list[random.Next(list.Length)];
        return new FuzzCase(kind, number, stage, extensions, kind switch
        {
            FuzzKind.Words => ShaderChanges.Change(source, random),
            FuzzKind.Characters => ShaderChanges.Damage(source, RecordedTexts.Value, random),
            _ => Grow(source, random),
        });
    }

    /// <summary>Gives a shader of this case to the front end.</summary>
    public GlslTranslation Translate(GlslStage stage, string source, GlslResources resources) => GlslTranslation.Of(
        stage, source, Extensions, resources, Kind == FuzzKind.Unset ? GlslLimits.Default with { Repetition = 0 } : GlslLimits.Default, samplersAreHigh: false);

    /// <summary>For a program that leaves variables unset: the same one with the zeros that it relies on.</summary>
    public FuzzCase WithZeros()
    {
        (string vertex, string fragment) = RandomShader.Make(RandomFor(Kind, Number), isAllSet: false, writesZeros: true);
        return this with { Text = vertex + Between + fragment };
    }

    /// <summary>The two shaders of a program. The second one is null if there is something wrong with the text.</summary>
    public static (string Vertex, string? Fragment) Split(string text)
    {
        int at = text.IndexOf(Between, StringComparison.Ordinal);
        return at < 0 ? (text, null) : (text[..at], text[(at + Between.Length)..]);
    }

    private static Random RandomFor(FuzzKind kind, long number)
    {
        // Numbers that follow each other shall have nothing to do with each other. These are the last steps of
        // MurmurHash3, which carry every bit into every other one.
        ulong bits = ((ulong)number * 16) + (ulong)kind;
        bits = (bits ^ (bits >> 33)) * 0xFF51AFD7ED558CCD;
        bits = (bits ^ (bits >> 33)) * 0xC4CEB9FE1A85EC53;
        return new Random((int)(bits ^ (bits >> 33)));
    }

    private static (GlslStage, GlslExtensions, string)[][] FindRecorded()
    {
        RecordedShader[] shaders = [.. ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases).Where(shader => shader.Extensions is not null && shader.Source.Length < 6000)];
        return
        [
            [.. shaders.Where(shader => shader.Accepted && shader.Extensions == GlslExtensions.None).Select(shader => (shader.Stage, shader.Extensions!.Value, shader.Source))],
            [.. shaders.Where(shader => shader.Accepted && shader.Extensions != GlslExtensions.None).Select(shader => (shader.Stage, shader.Extensions!.Value, shader.Source))],
            [.. ShaderCorpus.Snippets.SelectMany(group => group.Accepted.Select(snippet => (group.Stage, GlslExtensions.None, group.Before + snippet + group.After)))],
        ];
    }

    /// <summary>
    /// Makes a function of everything that the shader does, and calls it again and again. The driver has to
    /// translate all that, but it never runs, because no limit of the front end is about the time for that.
    /// </summary>
    private static string Grow(string source, Random random)
    {
        var text = new StringBuilder("#define main part0\n");
        text.Append(source.Replace("#version 100", "", StringComparison.Ordinal)).Append("\n#undef main\n");
        int parts = random.Next(1, 22);
        for (int i = 0; i < parts; i++)
        {
            text.Append($"void part{i + 1}() {{ ").Append(random.Next(4) switch
            {
                0 => $"for (int i = 0; i < {1 << random.Next(9)}; i++) part{i}();",
                1 => $"part{i}(); part{random.Next(i + 1)}(); part{random.Next(i + 1)}();",
                _ => $"part{i}(); part{i}();",
            }).Append(" }\n");
        }

        return text.Append($"uniform mediump float never; void main() {{ if (never > 1.0) part{parts}(); }}\n").ToString();
    }

    private static string MakeLarge(Random random)
    {
        if (random.Next(2) == 0)
        {
            (_, int most, Func<int, string> makeLong) = LargeShaders.ForFrontEnd[random.Next(LargeShaders.ForFrontEnd.Count)];
            return makeLong(Math.Max((int)(most * Math.Pow(2, -8 * random.NextDouble())), 1));
        }

        // Close to the size from which on the front end refuses them.
        (_, Func<int, string> make) = LargeShaders.ForDriver[random.Next(LargeShaders.ForDriver.Count)];
        int size = LargeShaders.LargestAccepted(make, Limits with { DriverWork = Limits.DriverWork >> random.Next(5) });
        return make(Math.Max((int)(size * (0.9 + (0.2 * random.NextDouble()))), 1));
    }
}
