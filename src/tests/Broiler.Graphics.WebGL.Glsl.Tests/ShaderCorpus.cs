using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>A shader, and what Chromium thought of it.</summary>
/// <param name="Name">The page it comes from, or the name of a corner case.</param>
/// <param name="Extensions">Null if the page used an extension that the front end does not have.</param>
/// <param name="Log">Chromium's messages.</param>
internal sealed record RecordedShader(string Name, string Stage, GlslExtensions? Extensions, bool Accepted, string Log, string Source);

/// <summary>The recorded shaders. Corpus/README.md says where they come from.</summary>
internal static class ShaderCorpus
{
    private static readonly Lazy<IReadOnlyList<RecordedShader>> LoadedSuite = new(LoadSuite);
    private static readonly Lazy<IReadOnlyList<RecordedShader>> LoadedCornerCases = new(LoadCornerCases);

    /// <summary>What the pages of the Khronos conformance suite compile.</summary>
    public static IReadOnlyList<RecordedShader> Suite => LoadedSuite.Value;

    /// <summary>Small shaders written for questions that the specification leaves open.</summary>
    public static IReadOnlyList<RecordedShader> CornerCases => LoadedCornerCases.Value;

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
        using Stream stream = Open("corner-cases.json");
        using JsonDocument document = JsonDocument.Parse(stream);
        var shaders = new List<RecordedShader>();
        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
            shaders.Add(Parse(item, "name"));
        return shaders;
    }

    private static Stream Open(string name) => typeof(ShaderCorpus).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"{name} is missing from the test assembly.");

    private static RecordedShader Parse(JsonElement shader, string nameProperty) => new(
        shader.GetProperty(nameProperty).GetString()!,
        shader.TryGetProperty("stage", out JsonElement stage) ? stage.GetString()! : "fragment",
        shader.TryGetProperty("extensions", out JsonElement extensions) ? ParseExtensions(extensions) : GlslExtensions.None,
        shader.GetProperty("accepted").GetBoolean(),
        shader.TryGetProperty("log", out JsonElement log) ? log.GetString()! : "",
        shader.GetProperty("source").GetString()!);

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
