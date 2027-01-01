using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;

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
