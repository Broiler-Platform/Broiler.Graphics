using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>A file of cases in Scripts/cases, and Chromium's answers.</summary>
/// <param name="Script">The name of the file. Those in the folder <c>webgl2</c> are for WebGL 2 alone.</param>
/// <param name="IsWebGL2">Whether the cases run on contexts for WebGL 2. Most cases for WebGL 1 do, too.</param>
internal sealed record CaseList(string Script, bool IsWebGL2)
{
    private const string OnlyWebGL2 = "webgl2/";

    public static IReadOnlyList<CaseList> All { get; } =
        [.. typeof(CaseList).Assembly.GetManifestResourceNames().Where(name => name.StartsWith("cases/") && name.EndsWith(".js") && name != "cases/helpers.js").Order()
            .Select(name => name["cases/".Length..^".js".Length])
            .SelectMany(script => script.StartsWith(OnlyWebGL2, StringComparison.Ordinal) ? new CaseList[] { new(script, true) } : [new(script, false), new(script, true)])];

    /// <summary>What the cases are about.</summary>
    public string Topic => Script.StartsWith(OnlyWebGL2, StringComparison.Ordinal) ? Script[OnlyWebGL2.Length..] : Script;

    /// <summary>The answers by the names of the cases. Null stands for a case that needs WebGL 1.</summary>
    public IReadOnlyDictionary<string, JsonNode?> ReadAnswers() =>
        JsonNode.Parse(Engines.Read($"cases/{Script}{(IsWebGL2 && Topic == Script ? ".webgl2" : "")}.json"))!["answers"]!.AsObject().ToDictionary();

    public override string ToString() => $"{Topic}{(!IsWebGL2 ? "" : Topic == Script ? ", in WebGL 2" : " of WebGL 2")}";
}

/// <summary>
/// Runs the cases in Scripts/cases: every operation, with a case for success and one for each error. The
/// answers have to be those of Chromium (roadmap M2-5, M2-7, M2-9 and M3).
/// </summary>
internal static class OperationTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (CaseList list in CaseList.All)
        {
            // Which names an operation takes is up to the core. These 100,000 calls need no second engine.
            foreach (string engine in Engines.Names.Take(list.Topic == "names" ? 1 : 2))
                WebGLDevices.Add(tests, $"operations: {engine} answers like Chromium about {list}", device => AnswersLikeChromium(list, engine, device));
        }
    }

    private static void AnswersLikeChromium(CaseList list, string engine, WebGLDevice device)
    {
        IReadOnlyDictionary<string, JsonNode?> expected = list.ReadAnswers();
        var differences = new List<string>();
        string current = "";
        using var host = new ScriptHost(engine, device, list.IsWebGL2);

        // Whatever a script does wrong, the core has to find it. The driver may be one that does not.
        host.ErrorRecorded += message =>
        {
            if (message.Contains(WebGLContext.DriverReport, StringComparison.Ordinal))
                differences.Add($"{current}: the driver had to refuse something: {message}");
        };
        host.Run("cases/helpers.js");
        host.Run($"cases/{list.Script}.js");
        Check.Equal(string.Join('\n', expected.Select(pair => pair.Key)), host.Call("caseNames"), "names of the cases");

        bool before = WebGLContext.AsksDriverAlways;
        WebGLContext.AsksDriverAlways = true;
        try
        {
            foreach ((string name, JsonNode? answer) in expected)
            {
                current = name;
                JsonNode actual = JsonNode.Parse(host.Call("runCase", JsValue.String(name)))!;

                // Some of the cases for WebGL 1 need something that WebGL 2 does not have.
                if (answer is null)
                {
                    if (actual is not JsonArray { Count: 2 } || actual[0]!.ToString() != "the case itself threw")
                        differences.Add($"{name}: works, but not in Chromium");
                }
                else if (!JsonNode.DeepEquals(answer, actual))
                    differences.Add($"{name}: {Describe(answer, actual)}");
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
