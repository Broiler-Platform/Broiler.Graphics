using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Runs the cases in Scripts/cases: every operation, with a case for success and one for each error. The
/// answers have to be those of Chromium (roadmap M2-5, M2-7, M2-9 and M3).
/// </summary>
internal static class OperationTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string topic in Topics)
        {
            // Which names an operation takes is up to the core. These 100,000 calls need no second engine.
            foreach (string engine in Engines.Names.Take(topic == "names" ? 1 : 2))
                WebGLDevices.Add(tests, $"operations: {engine} answers like Chromium about {topic}", device => AnswersLikeChromium(topic, engine, device));
        }
    }

    /// <summary>The files with cases, without the helpers.</summary>
    public static IReadOnlyList<string> Topics { get; } =
        [.. typeof(OperationTests).Assembly.GetManifestResourceNames().Where(name => name.StartsWith("cases/") && name.EndsWith(".json")).Select(name => name["cases/".Length..^".json".Length]).Order()];

    private static void AnswersLikeChromium(string topic, string engine, WebGLDevice device)
    {
        JsonObject expected = JsonNode.Parse(Engines.Read($"cases/{topic}.json"))!["answers"]!.AsObject();
        var differences = new List<string>();
        string current = "";
        using var host = new ScriptHost(engine, device);

        // Whatever a script does wrong, the core has to find it. The driver may be one that does not.
        host.ErrorRecorded += message =>
        {
            if (message.Contains(WebGLContext.DriverReport, StringComparison.Ordinal))
                differences.Add($"{current}: the driver had to refuse something: {message}");
        };
        host.Run("cases/helpers.js");
        host.Run($"cases/{topic}.js");
        Check.Equal(string.Join('\n', expected.Select(pair => pair.Key)), host.Call("caseNames"), "names of the cases");

        bool before = WebGLContext.AsksDriverAlways;
        WebGLContext.AsksDriverAlways = true;
        try
        {
            foreach ((string name, JsonNode? answer) in expected)
            {
                current = name;
                JsonNode actual = JsonNode.Parse(host.Call("runCase", JsValue.String(name)))!;
                if (!JsonNode.DeepEquals(answer, actual))
                    differences.Add($"{name}: {Describe(answer!, actual)}");
                host.CleanUp();
            }
        }
        finally
        {
            WebGLContext.AsksDriverAlways = before;
        }

        Check.That(differences.Count == 0, $"no differences, and not {differences.Count}:\n           {string.Join("\n           ", differences)}\n");
    }

    /// <summary>The entries of two lists that are not the same.</summary>
    private static string Describe(JsonNode expected, JsonNode actual)
    {
        if (expected is not JsonArray first || actual is not JsonArray second || first.Count != second.Count)
            return $"{actual.ToJsonString()} and not {expected.ToJsonString()}";
        return string.Join("; ", Enumerable.Range(0, first.Count).Where(i => !JsonNode.DeepEquals(first[i], second[i]))
            .Select(i => $"[{i}] {second[i]?.ToJsonString() ?? "null"} and not {first[i]?.ToJsonString() ?? "null"}"));
    }
}
