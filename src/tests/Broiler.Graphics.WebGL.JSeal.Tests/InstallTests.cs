using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// The interfaces come into being when somebody asks for them (roadmap M5-8). By then, the page can have replaced
/// everything that the engine gave it, and that must not matter (M5-5).
/// </summary>
internal static class InstallTests
{
    /// <summary>A bit of everything. It only calls functions that it had before the page did anything.</summary>
    private const string Use = """
        var use = (function () {
          var own = { Float32Array: Float32Array, Int32Array: Int32Array, Uint32Array: Uint32Array, Uint8Array: Uint8Array, Array: Array, TypeError: TypeError, String: String };
          var vertices = new Float32Array([-1, -1, 3, -1, -1, 3]), colour = new Float32Array([0, 1, 0, 1]), pixel = new Uint8Array(4), view = new DataView(vertices.buffer, 4), buffer = vertices.buffer;
          return function (canvas) {
            var gl = canvas.getContext("webgl", { antialias: false }), out = "";
            function list(it) {
              var kind = it instanceof own.Float32Array ? "floats" : it instanceof own.Int32Array ? "integers" : it instanceof own.Uint32Array ? "unsigned" : it instanceof own.Array ? "array" : "other";
              for (var i = 0; i < it.length; i++) kind += " " + own.String(it[i]);
              out += kind + "\n";
            }
            function make(type, source) { var it = gl.createShader(type); gl.shaderSource(it, source); gl.compileShader(it); return it; }
            list(gl.getParameter(gl.VIEWPORT));
            list(gl.getParameter(gl.DEPTH_RANGE));
            list(gl.getParameter(gl.COLOR_WRITEMASK));
            list(gl.getSupportedExtensions());
            gl.getExtension("WEBGL_compressed_texture_s3tc");
            list(gl.getParameter(gl.COMPRESSED_TEXTURE_FORMATS));
            var program = gl.createProgram();
            gl.attachShader(program, make(gl.VERTEX_SHADER, "attribute vec4 position; void main() { gl_Position = position; }"));
            gl.attachShader(program, make(gl.FRAGMENT_SHADER, "precision mediump float; uniform vec4 colour; uniform vec2 two; void main() { gl_FragColor = colour + two.xxxy; }"));
            gl.linkProgram(program);
            gl.useProgram(program);
            out += gl.getAttachedShaders(program).length + "\n";
            gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
            gl.bufferData(gl.ARRAY_BUFFER, buffer, gl.STATIC_DRAW);
            gl.bufferSubData(gl.ARRAY_BUFFER, 0, vertices);
            gl.bufferSubData(gl.ARRAY_BUFFER, 4, view);
            gl.enableVertexAttribArray(0);
            gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
            gl.uniform4fv(gl.getUniformLocation(program, "colour"), colour);
            gl.uniform2fv(gl.getUniformLocation(program, "two"), [0, 0]);
            list(gl.getUniform(program, gl.getUniformLocation(program, "colour")));
            gl.drawArrays(gl.TRIANGLES, 0, 3);
            gl.readPixels(1, 1, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel);
            list(pixel);
            try { gl.bindBuffer(gl.ARRAY_BUFFER, {}); } catch (error) { out += (error instanceof own.TypeError) + " " + error.message + "\n"; }
            var info = gl.getActiveUniform(program, 0), format = gl.getShaderPrecisionFormat(gl.FRAGMENT_SHADER, gl.HIGH_FLOAT), attributes = gl.getContextAttributes(), names = "";
            for (var name in attributes) names += name + " " + attributes[name] + " ";
            return out + info.name + " " + info.size + " " + format.precision + "\n" + names + "\n" + (gl.getExtension("WEBGL_lose_context") !== null) + "\n" + gl.getError();
          };
        })();
        """;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            tests.Add(($"install: {engine} makes no interface before somebody reads its name", () => MakesNothing(engine)));
            tests.Add(($"install: {engine} lets a page have names of its own", () => LeavesNames(engine)));
            tests.Add(($"install: {engine} keeps no page", () => KeepsNothing(engine)));
            WebGLDevices.Add(tests, $"install: {engine} does not use what the page has replaced", device => UsesEngine(engine, device));
        }
    }

    /// <summary>Until somebody reads the name, there is a getter in its place. That is the only trace.</summary>
    private static void MakesNothing(string engine)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding.Install(realm);
        realm.EvaluateHostScript("""
            function kind(name) { var it = Object.getOwnPropertyDescriptor(globalThis, name); return it === undefined ? "nothing" : (it.get ? "getter" : typeof it.value) + (it.enumerable ? " enumerable" : "") + (it.configurable ? " configurable" : ""); }
            """, "kind.js");
        string[] names = ["WebGLRenderingContext", "WebGLObject", "WebGLBuffer"];
        foreach (string look in new[] { "'WebGLRenderingContext' in globalThis", "Object.keys(globalThis).length", "globalThis.hasOwnProperty('WebGLBuffer')", "Object.getOwnPropertyNames(globalThis).length" })
        {
            realm.EvaluateHostScript(look, "look.js");
            foreach (string name in names)
                Check.Equal("getter configurable", Kind(name), $"{name} after {look}");
        }

        Check.Equal("nothing", Kind("WebGLContextEvent"), "events without a document");
        Check.Equal("nothing", Kind("WebGL2RenderingContext"), "the other interface");

        // One that needs another one gets it, but leaves its name alone.
        Check.Equal("function", realm.EvaluateHostScript("typeof WebGLBuffer", "typeof.js").AsString, "the first look");
        Check.Equal("function configurable", Kind("WebGLBuffer"), "a property like any other");
        Check.Equal("getter configurable", Kind("WebGLObject"), "the one behind it");
        Check.Equal("true true", realm.EvaluateHostScript("(Object.getPrototypeOf(WebGLBuffer) === WebGLObject) + ' ' + (WebGLBuffer === WebGLBuffer)", "parent.js").AsString, "the same objects");

        string Kind(string name) => realm.Invoke(realm.GetProperty(realm.Global, "kind"), JsValue.Undefined, [JsValue.String(name)]).AsString!;
    }

    /// <summary>
    /// Every page gets the interfaces, so they must not be a reason to keep it. Broiler.JS still knows the last function
    /// that the host has made, and with it the last realm.
    /// </summary>
    private static void KeepsNothing(string engine)
    {
        WeakReference[] left = [.. Enumerable.Range(0, 5).Select(_ => Visit(engine))];
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Check.That(left.Count(it => it.IsAlive) <= 1, $"at most the last page to be left, and not {string.Join(' ', left.Select(it => it.IsAlive))}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Visit(string engine)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        Check.Equal(32.0, realm.EvaluateHostScript("WebGLRenderingContext.POINTS + WebGLRenderingContext.BLEND - 3010", "page.js").AsNumber, "a number");
        return new WeakReference(binding);
    }

    /// <summary>A page can use the names for something else, and delete them.</summary>
    private static void LeavesNames(string engine)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding.Install(realm);
        realm.EvaluateClassicScript("WebGLBuffer = 5; var WebGLProgram = 6; function WebGLShader() { return 7; } let WebGLTexture = 8; class WebGLFramebuffer {} delete globalThis.WebGLRenderbuffer;", "names.js");
        Check.Equal("5 6 7 8 class undefined false", realm.ToJsString(realm.EvaluateClassicScript(
            "[WebGLBuffer, WebGLProgram, WebGLShader(), WebGLTexture, /^class/.test(WebGLFramebuffer) ? 'class' : 'other', typeof WebGLRenderbuffer, 'WebGLRenderbuffer' in globalThis].join(' ')", "see.js")), "names of the page");

        // Somebody can take the getter, and read the name only later.
        Check.Equal("true 5 undefined", realm.ToJsString(realm.EvaluateClassicScript("""
            (function () {
              var it = Object.getOwnPropertyDescriptor(globalThis, "WebGLObject"), first = it.get.call(globalThis), same = first === it.get.call(globalThis) && first === WebGLObject;
              globalThis.WebGLObject = 5;
              it.get.call(globalThis);
              var then = WebGLObject;
              delete globalThis.WebGLObject;
              it.get.call(globalThis);
              it.set.call(globalThis, 9);
              return [same, then, typeof WebGLObject].join(" ");
            })()
            """, "getter.js")), "a getter that somebody has kept");
    }

    private static void UsesEngine(string engine, WebGLDevice device)
    {
        string expected, actual;
        using (var page = new TestPage(engine, device))
        {
            page.Run(Use);
            expected = page.Run("use(newCanvas(4, 4))");
        }

        Check.Contains("integers 0 0 4 4\n", expected);
        Check.Contains("other 0 255 0 255\n", expected);
        Check.Equal('0', expected[^1], "error");
        using (var page = new TestPage(engine, device))
        {
            page.Run(Use);
            page.Run("""
                (function () {
                  var canvas = newCanvas(4, 4), names = Object.getOwnPropertyNames, describe = Object.getOwnPropertyDescriptor, define = Object.defineProperty, create = Object.create, Problem = Error, count = 0;
                  function no() { throw new Problem("This is a function of the page."); }
                  function spoil(object) {
                    names(object).forEach(function (name) {
                      var it = describe(object, name);
                      // The script below needs the length of its own arrays.
                      if (!it.configurable || name === "constructor" || name === "length") return;
                      if (it.get) define(object, name, { get: no, set: no, configurable: true });
                      else if (typeof it.value === "function") define(object, name, { value: no, writable: true, configurable: true });
                      else return;
                      count++;
                    });
                  }
                  globalThis.start = function () {
                    var arrays = Object.getPrototypeOf(Uint8Array), all = [Reflect, arrays, arrays.prototype, DataView.prototype, ArrayBuffer, ArrayBuffer.prototype, SharedArrayBuffer.prototype, Symbol, Symbol.prototype, Number, Number.prototype, String, String.prototype, Object, Object.prototype, Function.prototype];
                    define(arrays.prototype, Symbol.toStringTag, { get: no, configurable: true });
                    all.forEach(function (it) { spoil(it); });
                    ["Float32Array", "Int32Array", "Uint32Array", "Uint8Array", "DataView", "ArrayBuffer", "Object", "Reflect", "Symbol", "TypeError", "Error", "Event", "Array"].forEach(function (name) { globalThis[name] = no; count++; });
                    spoil(own.array);

                    // Every object that somebody makes to describe a property now has these.
                    for (var i = 0, more = ["get", no, "value", 5, "enumerable", true]; i < more.length; i += 2) {
                      var descriptor = create(null);
                      descriptor.value = more[i + 1];
                      define(own.object, more[i], descriptor);
                    }
                    return canvas;
                  };
                  var own = { array: Array.prototype, object: Object.prototype };
                  globalThis.spoilt = function () { return count; };
                })();
                """);
            page.Run("var spoiltCanvas = start()");
            Check.That(int.Parse(page.Run("spoilt()")) > 150, "more than 150 functions that the page has replaced");
            actual = page.Run("use(spoiltCanvas)");
        }

        Check.Equal(expected, actual, "answers");
    }
}
