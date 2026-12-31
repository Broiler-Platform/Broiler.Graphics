using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>What scripts find on the interface objects, and what the binding does around a call (roadmap M2-7).</summary>
internal static class InterfaceTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            tests.Add(($"interface: {engine} has the constants and methods of Chromium", () => LikeChromium(engine)));
            WebGLDevices.Add(tests, $"interface: {engine} sees one object for each context", device => OneObject(engine, device));
            WebGLDevices.Add(tests, $"interface: {engine} names extensions as the specification does", device => NamesExtensions(engine, device));
            WebGLDevices.Add(tests, $"interface: {engine} says which attributes the context has", device => SaysAttributes(engine, device));
            WebGLDevices.Add(tests, $"interface: {engine} converts arguments first, whatever that does", device => ConvertsFirst(engine, device));
            WebGLDevices.Add(tests, $"interface: {engine} says which argument is wrong", device => NamesArguments(engine, device));
            WebGLDevices.Add(tests, $"interface: {engine} says that shared memory is not supported yet", device => RefusesSharedMemory(engine, device));
            WebGLDevices.Add(tests, $"interface: {engine} leaves no context current", device => LeavesNothingCurrent(engine, device));
        }

        WebGLDevices.Add(tests, "interface: the turn of the host spans all calls of a script", HostTurn);
    }

    private static void LikeChromium(string engine)
    {
        JsonNode chromium = JsonNode.Parse(Engines.Read("interface.json"))!;
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding.Install(realm);
        JsonNode own = JsonNode.Parse(realm.EvaluateHostScript("""
            (function () {
              var result = { constants: {}, methods: {} };
              Object.getOwnPropertyNames(WebGLRenderingContext.prototype).forEach(function (name) {
                var value = Object.getOwnPropertyDescriptor(WebGLRenderingContext.prototype, name).value;
                if (typeof value === "number") result.constants[name] = value;
                else if (typeof value === "function" && name !== "constructor") result.methods[name] = value.length;
                if (typeof value === "number" && WebGLRenderingContext[name] !== value) throw new Error(name);
              });
              return JSON.stringify(result);
            })()
            """, "interface.js").AsString!)!;

        // Chromium has one constant that the interface definition does not have.
        JsonObject expected = chromium["constants"]!.AsObject();
        Check.That(expected.Remove("RGB8"), "RGB8 in Chromium");
        Check.That(JsonNode.DeepEquals(Sorted(expected), Sorted(own["constants"]!.AsObject())), "the same constants");
        Check.Equal(297, own["constants"]!.AsObject().Count, "constants");

        // It also has a method that is still a proposal.
        JsonObject methods = chromium["methods"]!.AsObject();
        Check.That(methods.Remove("texElementSubImage2D"), "texElementSubImage2D in Chromium");
        Check.Equal(Sorted(methods).ToJsonString(), Sorted(own["methods"]!.AsObject()).ToJsonString(), "methods and their lengths");
        Check.Equal(137, methods.Count, "methods");

        static JsonObject Sorted(JsonObject from) => new(from.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
    }

    private static void OneObject(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        using WebGLContext first = device.CreateContext();
        using WebGLContext second = device.CreateContext();
        realm.DefineValue(realm.Global, "a", binding.Wrap(first));
        realm.DefineValue(realm.Global, "b", binding.Wrap(first));
        realm.DefineValue(realm.Global, "c", binding.Wrap(second));
        Check.Equal("true false", realm.EvaluateHostScript("(a === b) + ' ' + (a === c)", "same.js").AsString, "comparison");

        Check.That(binding.TryGetContext(realm.GetProperty(realm.Global, "b"), out WebGLContext? found) && found == first, "the first context");
        Check.That(!binding.TryGetContext(realm.NewObject(), out found) && found is null, "no context behind an ordinary object");
        Check.That(!binding.TryGetContext(JsValue.Number(1), out _) && !binding.TryGetContext(JsValue.Null, out _), "no context behind other values");

        // Another realm has interfaces of its own, and does not take the objects of this one.
        using IJsRealm another = Engines.CreateRealm(engine);
        WebGLBinding stranger = WebGLBinding.Install(another);
        Check.That(!stranger.TryGetContext(realm.GetProperty(realm.Global, "a"), out _), "no context of another realm");
        Check.That(!ReferenceEquals(stranger.Wrap(first).ObjectIdentity, binding.Wrap(first).ObjectIdentity), "another object in another realm");
    }

    /// <summary>
    /// A page can put code into its arguments. When that has run, the memory that the call copies has to be
    /// the one that is there then.
    /// </summary>
    /// <summary>In Chromium, the objects have the names of its classes, such as WebGLLoseContext.</summary>
    private static void NamesExtensions(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        using WebGLContext gl = device.CreateContext();
        realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(gl));
        string[] names = realm.EvaluateHostScript("""
            gl.getSupportedExtensions().map(function (name) { return name + " " + Object.prototype.toString.call(gl.getExtension(name)); }).join("\n")
            """, "names.js").AsString!.Split('\n');
        Check.That(names.Length >= 12, $"at least 12 extensions, and not {names.Length}");
        foreach (string[] it in names.Select(line => line.Split(' ', 2)))
            Check.Equal($"[object {it[0]}]", it[1], "name of the object");
    }

    /// <summary>Scripts ask for these with getContext, which belongs to the browser. So they come from the host here.</summary>
    private static void SaysAttributes(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        foreach ((WebGLPowerPreference preference, string name) in new[] { (WebGLPowerPreference.Default, "default"), (WebGLPowerPreference.LowPower, "low-power"), (WebGLPowerPreference.HighPerformance, "high-performance") })
        {
            using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, PowerPreference = preference });
            realm.SetProperty(realm.Global, "gl", binding.Wrap(gl));
            Check.Equal($"{name} true false", realm.EvaluateHostScript("var it = gl.getContextAttributes(); it.powerPreference + ' ' + it.depth + ' ' + it.antialias", "attributes.js").AsString, "attributes");
        }
    }

    private static void ConvertsFirst(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        using WebGLContext gl = device.CreateContext();
        realm.DefineValue(realm.Global, "gl", binding.Wrap(gl));
        string answer = realm.EvaluateHostScript("""
            (function () {
              var log = [];
              function make(type, source) { var it = gl.createShader(type); gl.shaderSource(it, source); gl.compileShader(it); return it; }
              var program = gl.createProgram();
              gl.attachShader(program, make(gl.VERTEX_SHADER, "attribute vec4 position; void main() { gl_Position = position; }"));
              gl.attachShader(program, make(gl.FRAGMENT_SHADER, "void main() { gl_FragColor = vec4(0, 1, 0, 1); }"));
              gl.linkProgram(program);
              gl.useProgram(program);
              gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
              gl.enableVertexAttribArray(0);
              gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);

              // The last argument fills the array, and it calls the context while a call is on its way.
              var numbers = new Float32Array(6);
              gl.bufferData(gl.ARRAY_BUFFER, numbers, { valueOf: function () {
                numbers.set([-1, -1, 3, -1, -1, 3]);
                gl.clearColor(1, 0, 0, 1);
                gl.clear(gl.COLOR_BUFFER_BIT);
                return gl.STATIC_DRAW;
              } });
              var pixel = new Uint8Array(4);
              gl.readPixels({ valueOf: function () { gl.drawArrays(gl.TRIANGLES, 0, 3); return 2; } }, 2, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel);
              log.push(Array.prototype.join.call(pixel));

              // An exception of the page ends the call before anything has happened.
              try { gl.bufferData(gl.ARRAY_BUFFER, 4, { valueOf: function () { throw new RangeError("mine"); } }); } catch (error) { log.push(error.name + " " + error.message); }
              gl.drawArrays(gl.TRIANGLES, 0, 3);
              log.push(gl.getError());

              // Nobody can hand in other functions than those of the engine.
              var tag = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(Uint8Array.prototype), Symbol.toStringTag);
              Object.defineProperty(numbers, "byteLength", { value: 1e9 });
              Object.defineProperty(numbers, "buffer", { value: new ArrayBuffer(4) });
              Object.defineProperty(Object.getPrototypeOf(Uint8Array.prototype), Symbol.toStringTag, { get: function () { return "Int8Array"; }, configurable: true });
              Function.prototype.call = Uint8Array.prototype.set = Object.getOwnPropertyDescriptor = function () { throw new Error("not this one"); };
              gl.bufferData(gl.ARRAY_BUFFER, numbers, gl.STATIC_DRAW);
              gl.clear(gl.COLOR_BUFFER_BIT);
              gl.drawArrays(gl.TRIANGLES, 0, 3);
              gl.readPixels(7, 7, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel);
              log.push([pixel[0], pixel[1], pixel[2], pixel[3]].join(), gl.getError());
              return log.join(" | ");
            })()
            """, "converts.js").AsString!;
        Check.Equal("0,255,0,255 | RangeError mine | 0 | 0,255,0,255 | 0", answer, "answer");
    }

    /// <summary>The words are for people who look for their mistake, so they are not those of Chromium.</summary>
    private static void NamesArguments(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        using WebGLContext gl = device.CreateContext();
        realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(gl));
        string answer = realm.EvaluateHostScript("""
            [
              function () { gl.bindBuffer(gl.ARRAY_BUFFER, gl.createTexture()); },
              function () { gl.attachShader({}, null); },
              function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new ArrayBuffer(4)); },
              function () { gl.clear(); },
              function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, {}); },
              function () { gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, {}); }
            ].map(function (call) { try { call(); return "nothing"; } catch (error) { return error.name + ": " + error.message; } }).join("\n")
            """, "arguments.js").AsString!;
        Check.Equal("""
            TypeError: Failed to execute 'bindBuffer' on 'WebGLRenderingContext': parameter 2 is not of type 'WebGLBuffer'.
            TypeError: Failed to execute 'attachShader' on 'WebGLRenderingContext': parameter 1 is not of type 'WebGLProgram'.
            TypeError: Failed to execute 'readPixels' on 'WebGLRenderingContext': parameter 7 is not of type 'ArrayBufferView'.
            TypeError: Failed to execute 'clear' on 'WebGLRenderingContext': 1 argument required, but only 0 present.
            TypeError: Failed to execute 'texImage2D' on 'WebGLRenderingContext': Images, videos and canvases cannot become textures yet.
            TypeError: Failed to execute 'texSubImage2D' on 'WebGLRenderingContext': Images, videos and canvases cannot become textures yet.
            """.ReplaceLineEndings("\n"), answer, "messages");
    }

    /// <summary>
    /// Chromium takes shared memory. Until JSeal can copy out of it, a script gets an error that it can catch,
    /// and not an empty buffer without a word.
    /// </summary>
    private static void RefusesSharedMemory(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        using WebGLContext gl = device.CreateContext();
        realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(gl));
        string answer = realm.EvaluateHostScript("""
            (function () {
              var shared = new SharedArrayBuffer(8);
              gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
              return [
                function () { gl.bufferData(gl.ARRAY_BUFFER, shared, gl.STATIC_DRAW); },
                function () { gl.bufferData(gl.ARRAY_BUFFER, new Uint8Array(shared), gl.STATIC_DRAW); },
                function () { gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(shared)); }
              ].map(function (call) { try { call(); return "nothing"; } catch (error) { return error.name + (error.message.indexOf("SharedArrayBuffer") > 0); } }).concat(gl.getError()).join();
            })()
            """, "shared.js").AsString!;
        Check.Equal("TypeErrortrue,TypeErrortrue,TypeErrortrue,0", answer, "answer");
    }

    /// <summary>
    /// The VM runs each turn on a new thread, and JSeal cannot say when one ends. A context that stayed there
    /// could not be used again. So without a turn of the host, every call lets go of the thread.
    /// </summary>
    private static void LeavesNothingCurrent(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (IJsRealm realm = Engines.CreateRealm(engine))
        using (WebGLContext gl = device.CreateContext())
        {
            realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(gl));
            realm.DefineValue(realm.Global, "isCurrent", realm.NewMethod("isCurrent", (in _) => JsValue.Boolean(driver.IsCurrent)));
            for (int i = 0; i < 5; i++)
                Check.Equal("false", realm.EvaluateHostScript("gl.clear(gl.COLOR_BUFFER_BIT); gl.clear(1); String(isCurrent())", "clear.js").AsString, "current context between two calls");
            Check.That(!driver.IsCurrent, "no current context after the script");
        }
    }

    private static void HostTurn(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (IJsRealm realm = Engines.CreateRealm("broiler-js"))
        using (WebGLContext gl = device.CreateContext())
        {
            realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(gl));
            int before = driver.Switches;
            using (WebGLTurn.Enter())
                realm.EvaluateHostScript("for (var i = 0; i < 50; i++) gl.clear(gl.COLOR_BUFFER_BIT);", "clear.js");
            Check.Equal(before + 1, driver.Switches, "switches of a script with 50 calls");
            Check.That(!driver.IsCurrent, "no current context after the turn");
        }
    }
}
