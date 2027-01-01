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
/// <param name="IsWebGL2">It is for WebGL 2, and most of these are written in GLSL ES 3.00.</param>
internal sealed record FuzzCase(FuzzKind Kind, long Number, GlslStage Stage, GlslExtensions Extensions, string Text, bool IsWebGL2 = false)
{
    public const string Between = "\n//---- the fragment shader ----\n";

    private static readonly Dictionary<bool, (GlslStage Stage, GlslExtensions Extensions, string Source)[][]> Recorded = [];
    private static readonly Dictionary<bool, string[]> RecordedTexts = [];

    /// <summary>What the driver of the tests can take. It is the one that needs a clamp for coordinates.</summary>
    public static GlslResources Resources { get; } = WithLimitsOfDriver(Reading.ChromiumResources);

    /// <summary>The same for WebGL 2.</summary>
    public static GlslResources ResourcesOfWebGL2 { get; } = WithLimitsOfDriver(Reading.ChromiumResourcesOfWebGL2);

    public GlslResources OwnResources => IsWebGL2 ? ResourcesOfWebGL2 : Resources;

    /// <summary>The limits of the front end, with less work for the driver. At the real limit, some would take minutes.</summary>
    public GlslLimits SmallLimits => LimitsFor(IsWebGL2) with { DriverWork = GlslLimits.Default.DriverWork / 8 };

    private static GlslLimits LimitsFor(bool isWebGL2) => isWebGL2 ? GlslLimits.WebGL2 : GlslLimits.Default;

    private static GlslResources WithLimitsOfDriver(GlslResources resources) => resources with { VertexUniformVectors = 1024, FragmentUniformVectors = 1024, ClampsCoordinates = true };

    public static FuzzCase Make(FuzzKind kind, long number, bool isWebGL2 = false)
    {
        Random random = RandomFor(kind, number);
        if (kind is FuzzKind.Drawing or FuzzKind.Unset or FuzzKind.Wild or FuzzKind.Linking)
        {
            (string vertex, string fragment) = kind == FuzzKind.Linking
                ? isWebGL2 ? RandomProgramOfEs300.Make(random) : RandomProgram.Make(random)
                : RandomShader.Make(random, isAllSet: kind != FuzzKind.Unset, isWild: kind == FuzzKind.Wild, isEs300: isWebGL2);
            return new FuzzCase(kind, number, GlslStage.Fragment, GlslExtensions.None, vertex + Between + fragment, isWebGL2);
        }

        if (kind == FuzzKind.Pieces)
            return new FuzzCase(kind, number, (GlslStage)random.Next(2), isWebGL2 ? GlslExtensions.None : GlslExtensions.All, ShaderChanges.Pile(random, isWebGL2), isWebGL2);
        if (kind == FuzzKind.Large)
            return new FuzzCase(kind, number, GlslStage.Fragment, GlslExtensions.None, MakeLarge(random, isWebGL2), isWebGL2);

        // Shaders of the suite, those of them that need an extension, and small ones that are about one rule.
        if (!Recorded.TryGetValue(isWebGL2, out var lists))
        {
            lists = isWebGL2 ? FindRecordedOfWebGL2() : FindRecorded();
            Recorded.Add(isWebGL2, lists);
            RecordedTexts.Add(isWebGL2, [.. lists.SelectMany(list => list).Select(shader => shader.Source).Where(source => source.Length < 3000)]);
        }

        var list = lists[random.Next(10) switch { < 5 => 0, < 7 => 1, _ => 2 }];
        (GlslStage stage, GlslExtensions extensions, string source) = list[random.Next(list.Length)];
        return new FuzzCase(
            kind,
            number,
            stage,
            extensions,
            kind switch
            {
                FuzzKind.Words => ShaderChanges.Change(source, random, isWebGL2),
                FuzzKind.Characters => ShaderChanges.Damage(source, RecordedTexts[isWebGL2], random, isWebGL2),
                _ => Grow(source, random),
            },
            isWebGL2);
    }

    /// <summary>Gives a shader of this case to the front end.</summary>
    public GlslTranslation Translate(GlslStage stage, string source, GlslResources resources) => GlslTranslation.Of(
        stage, source, Extensions, resources, Kind == FuzzKind.Unset ? LimitsFor(IsWebGL2) with { Repetition = 0 } : LimitsFor(IsWebGL2), samplersAreHigh: false);

    /// <summary>For a program that leaves variables unset: the same one with the zeros that it relies on.</summary>
    public FuzzCase WithZeros()
    {
        (string vertex, string fragment) = RandomShader.Make(RandomFor(Kind, Number), isAllSet: false, writesZeros: true, isEs300: IsWebGL2);
        return this with { Text = vertex + Between + fragment };
    }

    /// <summary>The values that the uniforms of a random program get.</summary>
    public IReadOnlyList<(string Name, object Value)[]> Uniforms => IsWebGL2 ? RandomShader.UniformsOfEs300 : RandomShader.Uniforms;

    /// <summary>The same under the names that the front end gives to uniforms and to blocks of them.</summary>
    public IReadOnlyList<(string Name, object Value)[]> UniformsForDriver =>
        [.. Uniforms.Select(set => set.Select(uniform => ((uniform.Value is byte[] ? "block_" : "_") + uniform.Name, uniform.Value)).ToArray())];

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
        RecordedShader[] shaders = [.. ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases).Where(shader => shader.Extensions is not null && !shader.IsWebGL2 && shader.Source.Length < 6000)];
        return
        [
            [.. shaders.Where(shader => shader.Accepted && shader.Extensions == GlslExtensions.None).Select(shader => (shader.Stage, shader.Extensions!.Value, shader.Source))],
            [.. shaders.Where(shader => shader.Accepted && shader.Extensions != GlslExtensions.None).Select(shader => (shader.Stage, shader.Extensions!.Value, shader.Source))],
            [.. FindSnippets(isWebGL2: false)],
        ];
    }

    /// <summary>In place of shaders with extensions, these have some in GLSL ES 1.00, which WebGL 2 takes as well.</summary>
    private static (GlslStage, GlslExtensions, string)[][] FindRecordedOfWebGL2() =>
    [
        [.. ShaderCorpus.SuiteOfWebGL2.Where(shader => shader.Accepted && shader.Extensions == GlslExtensions.None && shader.Source.Length < 6000).Select(shader => (shader.Stage, GlslExtensions.None, shader.Source))],
        [
            .. ShaderCorpus.CornerCases.Where(shader => shader.Accepted && shader.IsWebGL2 && shader.Extensions == GlslExtensions.None).Select(shader => (shader.Stage, GlslExtensions.None, shader.Source)),
            .. ShaderCorpus.Suite.Where(shader => shader.Accepted && shader.Extensions == GlslExtensions.None && shader.Source.Length < 600).Select(shader => (shader.Stage, GlslExtensions.None, shader.Source)),
        ],
        [.. FindSnippets(isWebGL2: true)],
    ];

    private static IEnumerable<(GlslStage, GlslExtensions, string)> FindSnippets(bool isWebGL2) =>
        ShaderCorpus.Snippets.Where(group => group.IsWebGL2 == isWebGL2).SelectMany(group => group.Accepted.Select(snippet => (group.Stage, GlslExtensions.None, group.Before + snippet + group.After)));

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

    /// <summary>
    /// Whether the front end has hidden some indices from the driver (<see cref="GlslArrayCopies"/>). The page's own text
    /// does not, so Mesa can get that wrong, or never finish it.
    /// </summary>
    public static bool ExchangesArrays(GlslProgram program) => (program.VertexSource + program.FragmentSource).Contains("zero]", StringComparison.Ordinal);

    private static string MakeLarge(Random random, bool isWebGL2)
    {
        if (random.Next(2) == 0)
        {
            IReadOnlyList<(string, int, Func<int, string>)> forFrontEnd = isWebGL2 ? LargeShaders.ForFrontEndOfEs300 : LargeShaders.ForFrontEnd;
            (_, int most, Func<int, string> makeLong) = forFrontEnd[random.Next(forFrontEnd.Count)];
            return makeLong(Math.Max((int)(most * Math.Pow(2, -8 * random.NextDouble())), 1));
        }

        // Close to the size from which on the front end refuses them.
        IReadOnlyList<(string, Func<int, string>)> forDriver = isWebGL2 ? LargeShaders.ForDriverOfEs300 : LargeShaders.ForDriver;
        (_, Func<int, string> make) = forDriver[random.Next(forDriver.Count)];
        int size = LargeShaders.LargestAccepted(make, GlslLimits.Default with { DriverWork = GlslLimits.Default.DriverWork / 8 >> random.Next(5) });
        return make(Math.Max((int)(size * (0.9 + (0.2 * random.NextDouble()))), 1));
    }
}
