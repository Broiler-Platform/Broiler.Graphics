using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>Canvases, their contexts and their events (roadmap M5-7).</summary>
internal static class CanvasTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"canvas: {engine} tells the same story as Chromium", device => LikeChromium(engine, device));
            WebGLDevices.Add(tests, $"canvas: {engine} hears why there is no context", device => HasNoContext(engine, device));
            WebGLDevices.Add(tests, $"canvas: {engine} hears the right event, whatever the page has replaced", device => HearsTheRightEvent(engine, device));
            WebGLDevices.Add(tests, $"canvas: {engine} gets a context back when there is room again", device => WaitsForRoom(engine, device));
            WebGLDevices.Add(tests, $"canvas: {engine} gets a context back after a reset of the graphics card", device => SurvivesReset(engine, device));
            WebGLDevices.Add(tests, $"canvas: {engine} gets answers from a host that opens no turns", device => LearnsLater(engine, device));
        }
    }

    private static void LikeChromium(string engine, WebGLDevice device)
    {
        JsonObject expected = JsonNode.Parse(Engines.Read("events.json"))!["answers"]!.AsObject();
        string events = Engines.Read("events.js");
        var differences = new List<string>();
        using var page = new TestPage(engine, device);
        page.Run(events);
        string[][] scenarios = [.. page.Call("scenarioNames").Split('\n').Select(line => line.Split('\t'))];
        Check.Equal(string.Join('\n', expected.Select(pair => pair.Key)), string.Join('\n', scenarios.Select(it => it[0])), "names of the scenarios");
        foreach (string[] scenario in scenarios)
        {
            string answer = "";
            for (int step = 0; step < int.Parse(scenario[1]); step++)
            {
                // The graphics card may need some time before a step can go on.
                for (int tries = 0; tries < 500 && (tries == 0 || answer == "again"); tries++)
                {
                    if (tries > 0)
                        Thread.Sleep(10);
                    answer = page.Call("runStep", JsValue.String(scenario[0]), JsValue.Number(step));
                    page.RunTasks();
                }
            }

            if (answer != expected[scenario[0]]!.GetValue<string>())
                differences.Add($"{scenario[0]}:\n             {answer}\n             and not\n             {expected[scenario[0]]}");
        }

        Check.That(differences.Count == 0, $"no differences, and not {differences.Count}:\n           {string.Join("\n           ", differences)}\n");
    }

    /// <summary>The page learns that there is no WebGL, but not which graphics card the user has.</summary>
    private static void HasNoContext(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device) { HasNoContexts = true };
        Check.Equal("null,webglcontextcreationerror,WebGL is not available.,true,true", page.Run("""
            var log = [], canvas = newCanvas(4, 4);
            canvas.addEventListener("webglcontextcreationerror", function (event) { log.push(event.type, event.statusMessage, event instanceof WebGLContextEvent, event.target === canvas); });
            var gl = canvas.getContext("webgl");
            [String(gl)].concat(log).join()
            """), "what the page hears");

        // A canvas of two dimensions never gets one. In Chromium, it hears this.
        page.HasOtherContexts = true;
        Check.Equal("null,webglcontextcreationerror,Canvas has an existing context of a different type,true,true", page.Run("log = []; [String(canvas.getContext('webgl'))].concat(log).join()"), "what a page with another context hears");
        page.Run("log = [0, 0, 0, 0]");
        page.HasOtherContexts = false;

        // Later there can be one after all.
        page.HasNoContexts = false;
        Check.Equal("true 5", page.Run("canvas.getContext('webgl') instanceof WebGLRenderingContext && log.length === 4 ? 'true 5' : log.join()"), "a context later");
        Check.Equal(0, page.RunTasks(), "tasks");
    }

    private static void HearsTheRightEvent(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device);
        page.Run("""
            var log = [], canvas = newCanvas(4, 4), gl = canvas.getContext("webgl"), real = WebGLContextEvent;
            canvas.addEventListener("webglcontextlost", function (event) { log.push(event.constructor === real, event instanceof real, event.type, event.cancelable, event.bubbles, event.statusMessage === ""); });
            WebGLContextEvent = function () { log.push("the page's own"); };
            Event = function () { log.push("the page's other one"); };
            ["bubbles", "cancelable", "statusMessage"].forEach(function (name) {
              Object.defineProperty(Object.prototype, name, { get: function () { log.push("read " + name); return true; }, configurable: true });
            });
            gl.getExtension("WEBGL_lose_context").loseContext();
            "done"
            """);
        page.RunTasks();
        Check.Equal("true,true,webglcontextlost,true,false,true", page.Run("log.join()"), "what the page hears");

        using IJsRealm empty = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(empty);
        Check.Contains("no interface Event", Check.Throws<InvalidOperationException>(() => binding.NewContextEvent("webglcontextlost", "")).Message);
    }

    /// <summary>
    /// With one context too many, the one that was not used for the longest time goes. Its page can want it back, and then
    /// it waits until another one goes. Otherwise two canvases would take it away from each other forever.
    /// </summary>
    private static void WaitsForRoom(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device, new WebGLBudget(maxBytes: 1 << 26, maxContexts: 2));
        page.Run("""
            var log = [], all = [];
            function add(name, wants) {
              var canvas = newCanvas(4, 4), gl = canvas.getContext("webgl");
              ["lost", "restored"].forEach(function (what) { canvas.addEventListener("webglcontext" + what, function (event) { if (wants) event.preventDefault(); log.push(name + " " + what); }); });
              all.push(gl);
            }
            function state() { var it = log.join() + " | " + all.map(function (gl) { return gl.isContextLost() ? "-" : "+"; }).join(""); log = []; return it; }
            add("a", true); add("b", false); add("c", true); add("d", true);
            """);
        page.RunTasks();
        Check.Equal("a lost,b lost | --++", page.Run("state()"), "after two contexts too many");
        page.RunTasks();
        Check.Equal(" | --++", page.Run("state()"), "while there is no room");
        page.Run("all[2].getExtension('WEBGL_lose_context').loseContext()");
        page.RunTasks();

        // "c" was lost by its page, so it only comes back when the page says so.
        Check.Equal("c lost,a restored | +--+", page.Run("state()"), "after another one has gone");
        page.Run("all[3].getExtension('WEBGL_lose_context').loseContext()");
        page.RunTasks();
        Check.Equal("d lost | +---", page.Run("state()"), "when nobody waits any more");
    }

    /// <summary>
    /// The answer of a fence or a query may not come within the script that has asked (WebGL 2.0, 6.23 and 6.39). Without a turn
    /// around the script, the binding asks the host for a task to learn when it is over.
    /// </summary>
    private static void LearnsLater(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device) { HasNoTurns = true };
        page.Run("""
            var gl = newCanvas(4, 4).getContext("webgl2"), query = gl.createQuery(), sync = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0);
            gl.beginQuery(gl.ANY_SAMPLES_PASSED, query);
            gl.endQuery(gl.ANY_SAMPLES_PASSED);
            function ask() { gl.finish(); return [gl.getSyncParameter(sync, gl.SYNC_STATUS) === gl.SIGNALED, gl.getQueryParameter(query, gl.QUERY_RESULT_AVAILABLE)].join(); }
            """);
        Check.Equal("false,false,false,false", page.Run("ask() + ',' + ask()"), "answers in the same script");
        Check.Equal(1, page.RunTasks(), "tasks for all these calls");
        Check.Equal("true,true", page.Run("ask()"), "answers in a later one");
        page.RunTasks();
        page.Run("ask()");
        Check.Equal(0, page.RunTasks(), "tasks when nobody waits");

        // The next question needs a task of its own.
        page.Run("sync = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0); gl.beginQuery(gl.ANY_SAMPLES_PASSED, query); gl.endQuery(gl.ANY_SAMPLES_PASSED);");
        Check.Equal("false,false", page.Run("ask()"), "answers to the next question in the same script");
        Check.Equal(1, page.RunTasks(), "tasks for the next question");
        Check.Equal("true,true", page.Run("ask()"), "answers to it");
    }

    /// <summary>A graphics card that starts anew takes all contexts with it. The first attempts to get new ones can fail.</summary>
    private static void SurvivesReset(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (var page = new TestPage(engine, device))
        {
            page.Run("""
                var log = [], canvas = newCanvas(4, 4), gl = canvas.getContext("webgl");
                canvas.addEventListener("webglcontextlost", function (event) { event.preventDefault(); log.push("lost"); });
                canvas.addEventListener("webglcontextrestored", function () { log.push("restored", gl.isContextLost()); });
                """);
            driver.RefusesThread = true;
            driver.RefusesNextContexts = 3;
            page.Run("gl.clear(gl.COLOR_BUFFER_BIT)");
            driver.RefusesThread = false;
            page.RunTasks();
            Check.Equal("lost,restored,false", page.Run("log.join()"), "events");
            Check.Equal(7.0, page.Waited.TotalSeconds, "seconds between four attempts");
        }
    }
}
