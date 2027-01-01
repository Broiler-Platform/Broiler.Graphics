using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Several pages at the same time, and how they end (roadmap M5-9). A frame can go away at any moment, even while one of
/// its own scripts runs.
/// </summary>
internal static class RealmTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"realm: {engine} takes its contexts along, and leaves those of others", device => TakesContextsAlong(engine, device));
            WebGLDevices.Add(tests, $"realm: {engine}, binding and device go in any order", device => AnyOrder(engine, device));
            WebGLDevices.Add(tests, $"realm: {engine} goes while a script runs", device => WhileScriptRuns(engine, device));
            WebGLDevices.Add(tests, $"realm: {engine} leaves nothing behind", device => LeavesNothing(engine, device));
        }
    }

    private static void TakesContextsAlong(string engine, WebGLDevice real)
    {
        const string Draw = "gl.clearColor(0, 1, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT); var pixel = new Uint8Array(4); gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel); Array.prototype.join.call(pixel) + ' ' + gl.getError()";
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (var page = new TestPage(engine, device))
        {
            page.Run("var gl = newCanvas(4, 4).getContext('webgl')");
            using (var frame = new TestPage(engine, device))
            {
                frame.Run("var gl = newCanvas(4, 4).getContext('webgl'), other = newCanvas(4, 4).getContext('webgl'), lost = 0; gl.canvas.addEventListener('webglcontextlost', function () { lost++; });");
                Check.Equal(("0,255,0,255 0", "0,255,0,255 0"), (page.Run(Draw), frame.Run(Draw)), "pixels of both");
                Check.Equal(3, driver.Contexts, "contexts");

                // Without a page, nobody has to hear of it.
                frame.Binding.Dispose();
                Check.Equal(1, driver.Contexts, "contexts after the frame has gone");
                Check.Equal((0, "0 true"), (frame.RunTasks(), frame.Run("lost + ' ' + gl.isContextLost()")), "tasks and events of the frame");
            }

            Check.Equal("0,255,0,255 0", page.Run(Draw), "pixel of the page");
        }

        Check.Equal(0, driver.Contexts, "contexts in the end");
    }

    private static void AnyOrder(string engine, WebGLDevice real)
    {
        foreach (string order in new[] { "RBD", "RDB", "BRD", "BDR", "DRB", "DBR" })
        {
            StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
            var page = new TestPage(engine, device);
            page.Run("""
                var canvas = newCanvas(4, 4), gl = canvas.getContext("webgl"), other = newCanvas(4, 4).getContext("webgl");
                canvas.addEventListener("webglcontextlost", function (event) { event.preventDefault(); });
                other.canvas.addEventListener("webglcontextlost", function (event) { event.preventDefault(); });
                gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
                other.getExtension("WEBGL_lose_context").loseContext();
                """);

            // One of them is lost already, and its page does not know yet.
            foreach (char what in order)
            {
                switch (what)
                {
                    case 'R':
                        page.DisposeOfRealm();
                        break;
                    case 'B':
                        page.Binding.Dispose();
                        break;
                    default:
                        device.Dispose();
                        break;
                }
            }

            page.RunTasks();
            Check.Equal(0, driver.Contexts, $"contexts after {order}");

            // Everybody may say it again.
            page.Binding.Dispose();
            device.Dispose();
        }
    }

    /// <summary>A script can remove the frame that it runs in. It goes on until it ends, but draws nothing any more.</summary>
    private static void WhileScriptRuns(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (var page = new TestPage(engine, device))
        {
            page.Realm.DefineValue(page.Realm.Global, "leave", page.Realm.NewMethod("leave", (in _) =>
            {
                page.Binding.Dispose();
                return JsValue.Undefined;
            }));
            Check.Equal("before 0 | true 37442 0 null | no context null | still a function function | TypeError", page.Run("""
                (function () {
                  var canvas = newCanvas(4, 4), gl = canvas.getContext("webgl"), log = [];
                  gl.clear(gl.COLOR_BUFFER_BIT);
                  log.push("before " + gl.getError());
                  leave();
                  gl.clear(gl.COLOR_BUFFER_BIT);
                  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(4), gl.STATIC_DRAW);
                  var buffer = gl.createBuffer();
                  log.push([gl.isContextLost(), gl.getError(), gl.getError(), String(gl.getParameter(gl.VERSION))].join(" "));
                  log.push("no context " + newCanvas(4, 4).getContext("webgl"));
                  log.push("still a function " + typeof WebGLShader);
                  try { gl.bindBuffer(gl.ARRAY_BUFFER, {}); } catch (error) { log.push(error.name); }
                  return log.join(" | ");
                })()
                """), "answer");
            Check.Equal(0, driver.Contexts, "contexts");
        }
    }

    /// <summary>
    /// A browser opens many pages with one device. Nothing of a page may stay when it is gone. Broiler.JS keeps each realm
    /// with a script that has called a method of a prototype, whether there is WebGL or not (roadmap, U-10). When that is
    /// over, this test says so.
    /// </summary>
    private static void LeavesNothing(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        {
            WeakReference[] left = [.. Enumerable.Range(0, 3).Select(i => Visit(engine, device, isPolite: i != 2))];

            // The last one was only dropped. Its contexts go with the next turn after the garbage collector has found them.
            bool keepsRealms = engine == "broiler-js";
            for (int i = 0; i < (keepsRealms ? 3 : 10) && (driver.Contexts > 0 || left.Any(it => it.IsAlive)); i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                WebGLTurn.Enter().Dispose();
            }

            Check.Equal(keepsRealms ? "True True True 1" : "False False False 0", $"{string.Join(' ', left.Select(it => it.IsAlive))} {driver.Contexts}", "pages that are left, and contexts");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Visit(string engine, WebGLDevice device, bool isPolite)
    {
        var page = new TestPage(engine, device);
        page.Run("""
            var gl = newCanvas(4, 4).getContext("webgl"), buffer = gl.createBuffer();
            gl.canvas.addEventListener("webglcontextlost", function () { gl.mine = 1; });
            gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
            """);
        if (isPolite)
            page.Dispose();
        return new WeakReference(page.Binding);
    }
}
