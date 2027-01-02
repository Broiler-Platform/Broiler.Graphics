using Broiler.Graphics.Tests.Shared;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Broiler.Graphics.WebGL.Tests;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Plays sequences of random calls for Scripts/compare.mjs, which plays the same ones in Chromium
/// (roadmap M3-14). Each line of the input asks for one sequence, and each line of the output answers.
/// </summary>
internal static class RandomPlayer
{
    /// <param name="engine">The JavaScript engine.</param>
    /// <param name="kind">The kind of context.</param>
    public static int Run(string engine, WebGLNativeApi kind, bool isWebGL2)
    {
        WebGLContext.AsksDriverAlways = true;

        // On a device without robust contexts, the core looks for vertices outside of their buffer itself, also for
        // drawElements. Otherwise the driver would make something up, and so would Chromium, but not the same.
        WebGLDeviceOptions options = WebGLDevices.Options(kind);
        if (!NativeDriver.TryOpen(options, out NativeDriver? driver, out string diagnostic) ||
            !WebGLDevice.TryCreate(options, new StandInDriver(driver) { RefusesRobustContexts = true }.Open, out WebGLDevice? device, out diagnostic))
        {
            Console.Error.WriteLine(diagnostic);
            return 1;
        }

        // The other side plays the files as they are now. If this program was built before somebody changed them, the two would
        // not play the same.
        using WebGLDevice owned = device;
        string scripts = string.Concat(ScriptsFor(isWebGL2).ConvertAll(Engines.Read));
        Console.WriteLine($"ready {Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(scripts)))}");
        string? again = null;
        while (PlaySome(engine, device, isWebGL2, ref again))
        {
        }

        return 0;
    }

    private static List<string> ScriptsFor(bool isWebGL2) => isWebGL2 ? ["random.js", "random.webgl2.js"] : ["random.js"];

    /// <summary>
    /// Plays some sequences in one realm. The VM has a limit for everything that a realm ever does (roadmap U-4),
    /// and a hundred sequences are too much for it. On a slow machine, fewer are.
    /// </summary>
    /// <param name="next">What was read already, but the realm before this one has come to its end.</param>
    /// <returns>Whether there may be more.</returns>
    private static bool PlaySome(string engine, WebGLDevice device, bool isWebGL2, ref string? next)
    {
        using var host = new ScriptHost(engine, device, isWebGL2);
        var reasons = new Dictionary<int, List<string>>();
        int step = 0;
        host.Define("stepBegins", (in call) =>
        {
            step = (int)call[0].AsNumber;
            return JsValue.Undefined;
        });
        host.ErrorRecorded += message =>
        {
            if (!reasons.TryGetValue(step, out List<string>? list))
                reasons.Add(step, list = []);
            list.Add(message);
        };
        ScriptsFor(isWebGL2).ForEach(host.Run);
        host.Realm.EvaluateHostScript("function answer(request) { var it = JSON.parse(request); return JSON.stringify(play(it.seed, it.count, it.skipped)); }", "answer.js");
        for (int i = 0; i < 20; i++)
        {
            string? request = next ?? Console.ReadLine();
            next = null;
            if (string.IsNullOrEmpty(request))
                return false;

            reasons.Clear();
            var answer = new JsonObject();
            try
            {
                answer["trace"] = JsonNode.Parse(host.Call("answer", JsValue.String(request)));
            }
            catch (Exception) when (i > 0)
            {
                // If it is not the realm's fault, the same will happen in a new one.
                next = request;
                return true;
            }
            catch (Exception exception)
            {
                answer["exception"] = exception.ToString();
            }

            host.CleanUp();
            answer["reasons"] = JsonSerializer.SerializeToNode(reasons);
            Console.WriteLine(answer.ToJsonString());
        }

        return true;
    }
}
