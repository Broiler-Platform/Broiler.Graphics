using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Runs the script operations.js: every operation of the layer, with a case for success and one for each
/// error. The answers have to be those of Chromium (roadmap M2-5, M2-7 and M2-9).
/// </summary>
internal static class OperationTests
{
    private const uint InvalidOperation = 0x0502;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
            WebGLDevices.Add(tests, $"operations: {engine} answers like Chromium", device => AnswersLikeChromium(engine, device));
    }

    private static void AnswersLikeChromium(string engine, WebGLDevice device)
    {
        JsonObject expected = JsonNode.Parse(Engines.Read("operations.json"))!["answers"]!.AsObject();
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        var contexts = new List<WebGLContext>();
        var differences = new List<string>();
        string current = "";
        realm.DefineValue(realm.Global, "newContext", realm.NewMethod("newContext", (in _) =>
        {
            WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Stencil = true });
            contexts.Add(gl);

            // Whatever a script does wrong, the core has to find it. The driver may be one that does not.
            gl.ErrorRecorded += message =>
            {
                if (message.Contains(WebGLContext.DriverReport, StringComparison.Ordinal))
                    differences.Add($"{current}: the driver had to refuse something: {message}");
            };
            return binding.Wrap(gl);
        }));

        // The core refuses to draw vertices that do not exist. Chromium makes something up.
        realm.DefineValue(realm.Global, "outside", realm.NewMethod("outside", (in call) =>
            JsValue.String(binding.TryGetContext(call[0], out WebGLContext? gl) && gl.GetError() is var error and not InvalidOperation ? $"error {error}" : "allowed")));
        realm.EvaluateHostScript(Engines.Read("operations.js"), "operations.js");
        JsValue run = realm.GetProperty(realm.Global, "runCase");
        Check.Equal(string.Join('\n', Names(expected)), realm.Invoke(realm.GetProperty(realm.Global, "caseNames"), JsValue.Undefined).AsString, "names of the cases");

        foreach (string name in Names(expected))
        {
            current = name;
            string actual = realm.Invoke(run, JsValue.Undefined, [JsValue.String(name)]).AsString!;
            if (!JsonNode.DeepEquals(expected[name], JsonNode.Parse(actual)))
                differences.Add($"{name}: {actual} and not {expected[name]!.ToJsonString()}");
            foreach (WebGLContext gl in contexts)
            {
                // This is where an error of the driver that the script did not ask for comes out.
                using (WebGLTurn.Enter())
                {
                    while (gl.GetError() != 0)
                    {
                    }
                }

                gl.Dispose();
            }

            contexts.Clear();
        }

        Check.That(differences.Count == 0, $"no differences, and not {differences.Count}:\n           {string.Join("\n           ", differences)}\n");
    }

    private static IEnumerable<string> Names(JsonObject answers)
    {
        foreach ((string name, _) in answers)
            yield return name;
    }
}
