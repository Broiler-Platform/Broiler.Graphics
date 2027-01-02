using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// What becomes of arguments (roadmap M5-2). Most of it is in Scripts/cases/conversions.js, where Chromium has its say.
/// Here is what Web IDL wants and Chromium does not do.
/// </summary>
internal static class ConversionTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"conversion: {engine} walks through lists as their iterators say", device => WalksThroughLists(engine, device));
            WebGLDevices.Add(tests, $"conversion: {engine} does not read a list for ever", device => StopsSomewhere(engine, device));
        }

        // What numbers mean is up to the core, so this needs only one of the engines. The other one does not let a script go on
        // for that long.
        foreach (bool isWebGL2 in new[] { false, true })
            WebGLDevices.Add(tests, $"conversion: no number takes WebGL {(isWebGL2 ? 2 : 1)} by surprise", device => TakesAnyNumber(device, isWebGL2));
    }

    /// <summary>
    /// Every operation with the smallest and the greatest numbers, and with those whose products are a little more than 32 or
    /// 64 bits can hold. All that a page may get is an error of WebGL. An exception ends the test, and so does an error that
    /// only the driver has noticed.
    /// </summary>
    private static void TakesAnyNumber(WebGLDevice device, bool isWebGL2)
    {
        string current = "";
        var surprises = new List<string>();
        using var host = new ScriptHost(Engines.Names[0], device, isWebGL2) { Budget = new WebGLBudget(maxBytes: 64 << 20, maxContexts: 16) };
        host.ErrorRecorded += message =>
        {
            if (message.Contains(WebGLContext.DriverReport, StringComparison.Ordinal))
                surprises.Add($"{current}: {message}");
        };
        host.Run("cases/helpers.js");
        host.Run(isWebGL2 ? "cases/webgl2/conversions.js" : "cases/conversions.js");
        host.Run("extremes.js");

        bool before = WebGLContext.AsksDriverAlways;
        WebGLContext.AsksDriverAlways = true;
        try
        {
            long calls = 0;
            foreach (string label in JsonSerializer.Deserialize<string[]>(host.Call("extremeLabels"))!)
            {
                current = label;
                calls += Play("tryExtremes", label);
                if (isWebGL2 && (label.StartsWith("tex", StringComparison.Ordinal) || label.StartsWith("compressedTex", StringComparison.Ordinal) || label.StartsWith("readPixels", StringComparison.Ordinal)))
                    Play("tryStores", label);
            }

            current = "WEBGL_multi_draw";
            Play("tryLists", current);
            Check.That(calls > 30_000, $"more than {calls} calls");
        }
        finally
        {
            WebGLContext.AsksDriverAlways = before;
        }

        Check.Equal("", string.Join('\n', surprises), "what only the driver has noticed");

        long Play(string function, string label)
        {
            Dictionary<string, long> codes = JsonSerializer.Deserialize<Dictionary<string, long>>(host.Call(function, JsValue.String(label)))!;
            Check.That(!host.Contexts[^1].IsContextLost, $"a context after '{label}'");
            host.CleanUp();
            return codes.Values.Sum();
        }
    }

    /// <summary>
    /// A list is whatever its iterator makes of it, and that is also true for arrays. Of a step, only "done" is read if
    /// it is the last one.
    /// </summary>
    private static void WalksThroughLists(string engine, WebGLDevice device)
    {
        using var host = new ScriptHost(engine, device);
        string answer = host.Realm.ToJsString(host.Realm.EvaluateHostScript("""
            (function () {
              var gl = newContext(), log = [];
              function make(type, source) { var it = gl.createShader(type); gl.shaderSource(it, source); gl.compileShader(it); return it; }
              var program = gl.createProgram();
              gl.attachShader(program, make(gl.VERTEX_SHADER, "void main() { gl_Position = vec4(0); }"));
              gl.attachShader(program, make(gl.FRAGMENT_SHADER, "precision mediump float; uniform vec2 two; void main() { gl_FragColor = vec4(two, 0, 1); }"));
              gl.linkProgram(program);
              gl.useProgram(program);
              var two = gl.getUniformLocation(program, "two");
              function see(label, list) {
                gl.uniform2f(two, 0, 0);
                var problem = "";
                try { gl.uniform2fv(two, list); } catch (error) { problem = " " + error.name; }
                var it = gl.getUniform(program, two);
                log.push(label + " " + it[0] + "," + it[1] + problem);
              }

              see("plain", [1, 2]);
              var own = [1, 2];
              own[Symbol.iterator] = function* () { yield 3; yield 4; };
              see("own", own);
              own[Symbol.iterator] = undefined;
              see("none", own);

              var steps = Object.getPrototypeOf([].values()), next = steps.next, values = Array.prototype[Symbol.iterator];
              steps.next = function () { var step = next.call(this); return step.done ? step : { done: false, value: step.value * 10 }; };
              see("next", [1, 2]);
              steps.next = next;
              Array.prototype[Symbol.iterator] = function () { return values.call([7, 8]); };
              see("values", [1, 2]);
              Array.prototype[Symbol.iterator] = values;
              see("plain again", [1, 2]);

              var read = [], list = {};
              list[Symbol.iterator] = function () {
                var i = 0;
                return { next: function () { var index = i++; return { get value() { read.push("value"); return index; }, get done() { read.push("done"); return index === 2; } }; } };
              };
              see("steps", list);
              return log.concat(read.join()).join(" | ");
            })()
            """, "lists.js"));
        Check.Equal("plain 1,2 | own 3,4 | none 0,0 TypeError | next 10,20 | values 7,8 | plain again 1,2 | steps 0,1 | done,value,done,value,done", answer, "answer");
    }

    /// <summary>A browser runs until it has no memory left. Here the page gets an exception.</summary>
    private static void StopsSomewhere(string engine, WebGLDevice device)
    {
        // This takes the VM longer than its realm may live.
        if (engine == "broiler-vm")
            return;

        using var host = new ScriptHost(engine, device);
        Check.Equal("RangeError", host.Realm.ToJsString(host.Realm.EvaluateHostScript("""
            (function () {
              var step = { done: false, value: 1 }, list = {};
              list[Symbol.iterator] = function () { return { next: function () { return step; } }; };
              try { newContext().uniform1fv(null, list); return "nothing"; } catch (error) { return error.name; }
            })()
            """, "endless.js")), "answer");
    }
}
