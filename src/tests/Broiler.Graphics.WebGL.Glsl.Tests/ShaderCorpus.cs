using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>A shader, and what Chromium thought of it.</summary>
/// <param name="Name">The page it comes from, or the name of a corner case.</param>
/// <param name="Extensions">Null if the page used an extension that the front end does not have.</param>
/// <param name="Log">Chromium's messages.</param>
/// <param name="Different">Why the front end decides against Chromium here. Null if it does not.</param>
/// <param name="Line">The line of the first error, if it is on purpose not the one that Chromium names.</param>
internal sealed record RecordedShader(
    string Name, GlslStage Stage, GlslExtensions? Extensions, bool Accepted, string Log, string Source, string? Different, int? Line);

/// <summary>Two shaders, and what Chromium said when they were linked.</summary>
/// <param name="Name">The page they come from, or the name of a pair.</param>
/// <param name="Attributes">Those that Chromium reports as active, each as <c>vec4 name 1</c>.</param>
/// <param name="Uniforms">The same for uniforms.</param>
/// <param name="Different">Why the front end decides against Chromium here. Null if it does not.</param>
internal sealed record RecordedProgram(
    string Name, RecordedShader Vertex, RecordedShader Fragment, bool Linked, string Log, IReadOnlyList<string> Attributes, IReadOnlyList<string> Uniforms, string? Different);

/// <summary>Pieces of shaders, each of which was compiled alone between the same two texts.</summary>
/// <param name="Accepted">Those that Chromium accepts.</param>
/// <param name="Refused">Those that it refuses.</param>
/// <param name="Different">Those where the front end decides against Chromium, and why.</param>
internal sealed record SnippetGroup(
    string Name, GlslStage Stage, string Before, string After, IReadOnlyList<string> Accepted, IReadOnlyList<string> Refused, IReadOnlyDictionary<string, string> Different);

/// <summary>The recorded shaders. Corpus/README.md says where they come from.</summary>
internal static class ShaderCorpus
{
    private static readonly Lazy<IReadOnlyList<RecordedShader>> LoadedSuite = new(LoadSuite);
    private static readonly Lazy<IReadOnlyList<RecordedShader>> LoadedCornerCases = new(LoadCornerCases);
    private static readonly Lazy<IReadOnlyList<SnippetGroup>> LoadedSnippets = new(LoadSnippets);
    private static readonly Lazy<JsonElement> LoadedTables = new(() => Load("tables.json"));
    private static readonly Lazy<IReadOnlyList<RecordedProgram>> LoadedPrograms = new(LoadPrograms);
    private static readonly Lazy<IReadOnlyList<RecordedProgram>> LoadedPairs = new(LoadPairs);
    private static readonly Dictionary<RecordedShader, GlslTranslation> Translations = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the pages of the Khronos conformance suite compile.</summary>
    public static IReadOnlyList<RecordedShader> Suite => LoadedSuite.Value;

    /// <summary>Small shaders written for questions that the specification leaves open.</summary>
    public static IReadOnlyList<RecordedShader> CornerCases => LoadedCornerCases.Value;

    public static IReadOnlyList<SnippetGroup> Snippets => LoadedSnippets.Value;

    /// <summary>Which types operators, constructors and functions take, and the values of constants.</summary>
    public static JsonElement Tables => LoadedTables.Value;

    /// <summary>The programs that the pages of the suite link from their shaders.</summary>
    public static IReadOnlyList<RecordedProgram> Programs => LoadedPrograms.Value;

    /// <summary>Pairs of small shaders, written for questions about linking.</summary>
    public static IReadOnlyList<RecordedProgram> Pairs => LoadedPairs.Value;

    /// <summary>What the front end makes of a recorded shader. Several tests need that, so it is kept.</summary>
    public static GlslTranslation Translate(RecordedShader shader)
    {
        if (!Translations.TryGetValue(shader, out GlslTranslation? translation))
        {
            translation = GlslFrontEnd.Translate(shader.Stage, shader.Source, shader.Extensions!.Value, Reading.ChromiumResources);
            Translations.Add(shader, translation);
        }

        return translation;
    }

    private static List<RecordedShader> LoadSuite() => LoadLines("shaders", shader => Parse(shader, "page"));

    private static List<RecordedProgram> LoadPrograms() => LoadLines("programs", program =>
        ParseProgram(program, "page", Suite[program.GetProperty("vertex").GetInt32()], Suite[program.GetProperty("fragment").GetInt32()]));

    private static List<RecordedProgram> LoadPairs()
    {
        var pairs = new List<RecordedProgram>();
        foreach (JsonElement pair in Load("links.json").GetProperty("pairs").EnumerateArray())
        {
            string name = pair.GetProperty("name").GetString()!;
            RecordedShader Shader(GlslStage stage, string property) => new(name, stage, GlslExtensions.None, true, "", pair.GetProperty(property).GetString()!, null, null);
            pairs.Add(ParseProgram(pair, "name", Shader(GlslStage.Vertex, "vertex"), Shader(GlslStage.Fragment, "fragment")));
        }

        return pairs;
    }

    /// <summary>Reads a compressed file with one item on each line. The first line describes the recording.</summary>
    /// <param name="name">The name of the file, and that of the number of items in the first line.</param>
    private static List<T> LoadLines<T>(string name, Func<JsonElement, T> parse)
    {
        using Stream packed = Open(name + ".jsonl.br");
        using var reader = new StreamReader(new BrotliStream(packed, CompressionMode.Decompress));
        using JsonDocument header = JsonDocument.Parse(reader.ReadLine()!);
        int expected = header.RootElement.GetProperty(name).GetInt32();
        var items = new List<T>(expected);
        while (reader.ReadLine() is { } line)
        {
            using JsonDocument item = JsonDocument.Parse(line);
            items.Add(parse(item.RootElement));
        }

        AssertEx.AreEqual(expected, items.Count, $"{name}.jsonl.br is not complete.");
        return items;
    }

    private static List<RecordedShader> LoadCornerCases()
    {
        var shaders = new List<RecordedShader>();
        foreach (JsonElement item in Load("corner-cases.json").GetProperty("cases").EnumerateArray())
            shaders.Add(Parse(item, "name"));
        return shaders;
    }

    private static List<SnippetGroup> LoadSnippets()
    {
        var groups = new List<SnippetGroup>();
        foreach (JsonElement group in Load("snippets.json").GetProperty("groups").EnumerateArray())
        {
            var different = new Dictionary<string, string>(StringComparer.Ordinal);
            if (group.TryGetProperty("different", out JsonElement reasons))
            {
                foreach (JsonProperty reason in reasons.EnumerateObject())
                    different.Add(reason.Name, reason.Value.GetString()!);
            }

            groups.Add(new SnippetGroup(
                group.GetProperty("name").GetString()!,
                ParseStage(group.GetProperty("stage")),
                group.GetProperty("before").GetString()!,
                group.GetProperty("after").GetString()!,
                Texts(group.GetProperty("accepted")),
                Texts(group.GetProperty("refused")),
                different));
        }

        return groups;
    }

    public static IReadOnlyList<string> Texts(JsonElement list) => [.. list.EnumerateArray().Select(item => item.GetString()!)];

    private static JsonElement Load(string name)
    {
        using Stream stream = Open(name);
        using JsonDocument document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    private static Stream Open(string name) => typeof(ShaderCorpus).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"{name} is missing from the test assembly.");

    private static RecordedShader Parse(JsonElement shader, string nameProperty) => new(
        shader.GetProperty(nameProperty).GetString()!,
        shader.TryGetProperty("stage", out JsonElement stage) ? ParseStage(stage) : GlslStage.Fragment,
        shader.TryGetProperty("extensions", out JsonElement extensions) ? ParseExtensions(extensions) : GlslExtensions.None,
        shader.GetProperty("accepted").GetBoolean(),
        shader.TryGetProperty("log", out JsonElement log) ? log.GetString()! : "",
        shader.GetProperty("source").GetString()!,
        shader.TryGetProperty("different", out JsonElement different) ? different.GetString() : null,
        shader.TryGetProperty("line", out JsonElement line) ? line.GetInt32() : null);

    private static RecordedProgram ParseProgram(JsonElement program, string nameProperty, RecordedShader vertex, RecordedShader fragment) => new(
        program.GetProperty(nameProperty).GetString()!,
        vertex,
        fragment,
        program.GetProperty("linked").GetBoolean(),
        program.TryGetProperty("log", out JsonElement log) ? log.GetString()! : "",
        program.TryGetProperty("attributes", out JsonElement attributes) ? Texts(attributes) : [],
        program.TryGetProperty("uniforms", out JsonElement uniforms) ? Texts(uniforms) : [],
        program.TryGetProperty("different", out JsonElement different) ? different.GetString() : null);

    private static GlslStage ParseStage(JsonElement stage) => stage.GetString() == "vertex" ? GlslStage.Vertex : GlslStage.Fragment;

    private static GlslExtensions? ParseExtensions(JsonElement names)
    {
        GlslExtensions extensions = GlslExtensions.None;
        foreach (JsonElement name in names.EnumerateArray())
        {
            switch (name.GetString())
            {
                case "OES_standard_derivatives": extensions |= GlslExtensions.StandardDerivatives; break;
                case "EXT_frag_depth": extensions |= GlslExtensions.FragmentDepth; break;
                case "EXT_shader_texture_lod": extensions |= GlslExtensions.ShaderTextureLod; break;
                case "WEBGL_draw_buffers": extensions |= GlslExtensions.DrawBuffers; break;
                default: return null;
            }
        }

        return extensions;
    }
}
