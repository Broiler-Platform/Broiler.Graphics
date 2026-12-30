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

    /// <summary>What the pages of the Khronos conformance suite compile.</summary>
    public static IReadOnlyList<RecordedShader> Suite => LoadedSuite.Value;

    /// <summary>Small shaders written for questions that the specification leaves open.</summary>
    public static IReadOnlyList<RecordedShader> CornerCases => LoadedCornerCases.Value;

    public static IReadOnlyList<SnippetGroup> Snippets => LoadedSnippets.Value;

    /// <summary>Which types operators, constructors and functions take, and the values of constants.</summary>
    public static JsonElement Tables => LoadedTables.Value;

    private static List<RecordedShader> LoadSuite()
    {
        using Stream packed = Open("shaders.jsonl.br");
        using var reader = new StreamReader(new BrotliStream(packed, CompressionMode.Decompress));

        // The first line describes the recording.
        using JsonDocument header = JsonDocument.Parse(reader.ReadLine()!);
        int expected = header.RootElement.GetProperty("shaders").GetInt32();
        var shaders = new List<RecordedShader>(expected);
        while (reader.ReadLine() is { } line)
        {
            using JsonDocument shader = JsonDocument.Parse(line);
            shaders.Add(Parse(shader.RootElement, "page"));
        }

        AssertEx.AreEqual(expected, shaders.Count, "The corpus is not complete.");
        return shaders;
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
