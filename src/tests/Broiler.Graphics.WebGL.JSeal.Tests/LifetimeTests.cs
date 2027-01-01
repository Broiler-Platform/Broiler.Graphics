using Broiler.Graphics.Rendering;
using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// How long the objects of a page live, and which ones are the same (roadmap M5-3). The garbage collector decides when
/// something goes, so these tests ask it to.
/// </summary>
internal static class LifetimeTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"lifetime: {engine} gives back the object that the page has created", device => SameObjects(engine, device));
            WebGLDevices.Add(tests, $"lifetime: {engine} keeps what a page has written on an object", device => KeepsProperties(engine, device));
            WebGLDevices.Add(tests, $"lifetime: {engine} deletes what nobody has any more", device => DeletesObjects(engine, device));
            WebGLDevices.Add(tests, $"lifetime: {engine} does both for the objects of WebGL 2", device => ObjectsOfWebGL2(engine, device));
            WebGLDevices.Add(tests, $"lifetime: {engine} lets canvases go with their contexts", device => DropsCanvases(engine, device));
            WebGLDevices.Add(tests, $"lifetime: {engine} lets a canvas go whose picture somebody still has", device => KeepsPicture(engine, device));
            WebGLDevices.Add(tests, $"lifetime: {engine} does not wait for a graphics card for ever", device => StopsWaiting(engine, device));
        }
    }

    private static void SameObjects(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device);
        Check.Equal("", page.Run("""
            var gl = newCanvas(4, 4).getContext("webgl"), wrong = [];
            function same(name, a, b) { if (a !== b || a === null || a === undefined) wrong.push(name); }
            var buffer = gl.createBuffer(), indices = gl.createBuffer(), texture = gl.createTexture(), framebuffer = gl.createFramebuffer(), renderbuffer = gl.createRenderbuffer(), program = gl.createProgram(), shader = gl.createShader(gl.VERTEX_SHADER);
            gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
            gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, indices);
            gl.bindTexture(gl.TEXTURE_2D, texture);
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 4, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
            gl.bindFramebuffer(gl.FRAMEBUFFER, framebuffer);
            gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);
            gl.bindRenderbuffer(gl.RENDERBUFFER, renderbuffer);
            gl.vertexAttribPointer(1, 2, gl.FLOAT, false, 0, 0);
            gl.attachShader(program, shader);
            same("array buffer", gl.getParameter(gl.ARRAY_BUFFER_BINDING), buffer);
            same("element buffer", gl.getParameter(gl.ELEMENT_ARRAY_BUFFER_BINDING), indices);
            same("texture", gl.getParameter(gl.TEXTURE_BINDING_2D), texture);
            same("framebuffer", gl.getParameter(gl.FRAMEBUFFER_BINDING), framebuffer);
            same("renderbuffer", gl.getParameter(gl.RENDERBUFFER_BINDING), renderbuffer);
            same("attachment", gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_NAME), texture);
            same("attribute", gl.getVertexAttrib(1, gl.VERTEX_ATTRIB_ARRAY_BUFFER_BINDING), buffer);
            same("shader", gl.getAttachedShaders(program)[0], shader);
            same("extension", gl.getExtension("OES_vertex_array_object"), gl.getExtension("oes_vertex_array_object"));
            var arrays = gl.getExtension("OES_vertex_array_object"), array = arrays.createVertexArrayOES();
            arrays.bindVertexArrayOES(array);
            same("vertex array", gl.getParameter(arrays.VERTEX_ARRAY_BINDING_OES), array);
            same("context", gl.canvas.getContext("webgl"), gl);
            wrong.concat(gl.getError() || []).join()
            """), "what is not the same");

        // The host gets and gives the same one, too.
        JsValue context = page.Realm.GetProperty(page.Realm.Global, "gl");
        Check.That(page.Binding.TryGetContext(context, out WebGLContext? gl) && page.Binding.Wrap(gl) == context, "the object of the page");
    }

    /// <summary>
    /// The page has dropped these, but the context has them. When the page gets them again, it finds its own properties,
    /// so the objects must not be made anew.
    /// </summary>
    private static void KeepsProperties(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device);
        page.Run("""
            var gl = newCanvas(4, 4).getContext("webgl"), kept = newCanvas(4, 4);
            function create(name, value) { value.mine = name; return value; }
            (function () {
              gl.canvas.mine = "canvas";
              kept.getContext("webgl").mine = "context";
              gl.bindBuffer(gl.ARRAY_BUFFER, create("buffer", gl.createBuffer()));
              gl.bindFramebuffer(gl.FRAMEBUFFER, create("framebuffer", gl.createFramebuffer()));
              gl.bindTexture(gl.TEXTURE_2D, create("attached", gl.createTexture()));
              gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, gl.getParameter(gl.TEXTURE_BINDING_2D), 0);
              gl.bindTexture(gl.TEXTURE_2D, create("texture", gl.createTexture()));
              var program = gl.createProgram();
              ["attribute vec4 a; void main() { gl_Position = a; }", "void main() { gl_FragColor = vec4(1); }"].forEach(function (source, index) {
                var shader = create("shader", gl.createShader(index ? gl.FRAGMENT_SHADER : gl.VERTEX_SHADER));
                gl.shaderSource(shader, source);
                gl.compileShader(shader);
                gl.attachShader(program, shader);
              });
              gl.linkProgram(program);
              gl.useProgram(create("program", program));
              gl.getExtension("OES_texture_float").mine = "extension";
            })();
            """);
        for (int i = 0; i < 3; i++)
            Collect();
        Check.Equal("canvas,context,buffer,texture,framebuffer,attached,program,shader,extension,0", page.Run("""
            [
              gl.canvas, kept.getContext("webgl"), gl.getParameter(gl.ARRAY_BUFFER_BINDING), gl.getParameter(gl.TEXTURE_BINDING_2D), gl.getParameter(gl.FRAMEBUFFER_BINDING),
              gl.getFramebufferAttachmentParameter(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_NAME), gl.getParameter(gl.CURRENT_PROGRAM),
              gl.getAttachedShaders(gl.getParameter(gl.CURRENT_PROGRAM))[1], gl.getExtension("OES_texture_float")
            ].map(function (it) { return it.mine; }).concat(gl.getError()).join()
            """), "own properties");
    }

    /// <summary>
    /// A page that forgets a buffer gives its memory back. This happens in a turn, because on the thread of the garbage
    /// collector no context is current.
    /// </summary>
    private static void DeletesObjects(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device);
        page.Run("""
            var gl = newCanvas(4, 4).getContext("webgl"), keep = [];
            (function () {
              for (var i = 0; i < 100; i++) {
                var it = gl.createBuffer();
                gl.bindBuffer(gl.ARRAY_BUFFER, it);
                gl.bufferData(gl.ARRAY_BUFFER, 1 << 20, gl.STATIC_DRAW);
                if (i % 10 === 0) keep.push(it);
              }
              gl.bindBuffer(gl.ARRAY_BUFFER, null);
            })();
            """);
        Check.That(page.Binding.TryGetContext(page.Realm.GetProperty(page.Realm.Global, "gl"), out WebGLContext? gl), "the context");
        long before = gl!.BytesInUse;
        Check.That(before >= 100 << 20, $"100 MiB in use, and not {before}");
        for (int i = 0; i < 10 && gl.BytesInUse >= before - (89 << 20); i++)
        {
            Collect();
            page.Run("gl.getParameter(gl.VIEWPORT); gl.flush()");
        }

        Check.Equal((90L << 20, "10"), (before - gl.BytesInUse, page.Run("keep.filter(function (it) { return gl.isBuffer(it); }).length")), "bytes that came back, and buffers that the page has kept");
    }

    private static void ObjectsOfWebGL2(string engine, WebGLDevice device)
    {
        using var page = new TestPage(engine, device);
        Check.Equal("", page.Run("""
            var gl = newCanvas(4, 4).getContext("webgl2"), wrong = [];
            function same(name, a, b) { if (a !== b || a === null || a === undefined) wrong.push(name); }
            var buffer = gl.createBuffer(), texture = gl.createTexture(), framebuffer = gl.createFramebuffer(), sampler = gl.createSampler(), query = gl.createQuery(), array = gl.createVertexArray(), feedback = gl.createTransformFeedback();
            ["COPY_READ_BUFFER", "COPY_WRITE_BUFFER", "PIXEL_PACK_BUFFER", "PIXEL_UNPACK_BUFFER", "UNIFORM_BUFFER", "TRANSFORM_FEEDBACK_BUFFER"].forEach(function (name) {
              gl.bindBuffer(gl[name], buffer);
              same(name, gl.getParameter(gl[name + "_BINDING"] || gl[name]), buffer);
              gl.bindBuffer(gl[name], null);
            });
            gl.bindBufferRange(gl.UNIFORM_BUFFER, 3, buffer, 0, 16);
            gl.bindTexture(gl.TEXTURE_3D, texture);
            gl.texStorage3D(gl.TEXTURE_3D, 1, gl.RGBA8, 2, 2, 2);
            gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, framebuffer);
            gl.framebufferTextureLayer(gl.DRAW_FRAMEBUFFER, gl.COLOR_ATTACHMENT3, texture, 0, 1);
            gl.bindSampler(5, sampler);
            gl.activeTexture(gl.TEXTURE5);
            gl.beginQuery(gl.ANY_SAMPLES_PASSED, query);
            gl.bindVertexArray(array);
            gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, feedback);
            gl.activeTexture(gl.TEXTURE0);
            same("indexed buffer", gl.getIndexedParameter(gl.UNIFORM_BUFFER_BINDING, 3), buffer);
            same("texture with slices", gl.getParameter(gl.TEXTURE_BINDING_3D), texture);
            same("framebuffer", gl.getParameter(gl.DRAW_FRAMEBUFFER_BINDING), framebuffer);
            same("slice", gl.getFramebufferAttachmentParameter(gl.DRAW_FRAMEBUFFER, gl.COLOR_ATTACHMENT3, gl.FRAMEBUFFER_ATTACHMENT_OBJECT_NAME), texture);
            gl.activeTexture(gl.TEXTURE5);
            same("sampler", gl.getParameter(gl.SAMPLER_BINDING), sampler);
            same("query", gl.getQuery(gl.ANY_SAMPLES_PASSED, gl.CURRENT_QUERY), query);
            same("vertex array", gl.getParameter(gl.VERTEX_ARRAY_BINDING), array);
            same("transform feedback", gl.getParameter(gl.TRANSFORM_FEEDBACK_BINDING), feedback);
            gl.endQuery(gl.ANY_SAMPLES_PASSED);
            wrong.concat(gl.getError() || []).join()
            """), "what is not the same");

        // All kinds, each bound at least once so that the driver knows it
        Check.That(page.Binding.TryGetContext(page.Realm.GetProperty(page.Realm.Global, "gl"), out WebGLContext? gl), "the context");
        string before = InDriver();
        page.Run("""
            var keep = [];
            (function () {
              for (var i = 0; i < 20; i++) {
                var all = [gl.createSampler(), gl.createQuery(), gl.createVertexArray(), gl.createTransformFeedback(), gl.createBuffer(), gl.createTexture(), gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0)];
                gl.beginQuery(gl.ANY_SAMPLES_PASSED, all[1]);
                gl.endQuery(gl.ANY_SAMPLES_PASSED);
                gl.bindVertexArray(all[2]);
                gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, all[3]);
                gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER, 0, all[4]);
                gl.bindTexture(gl.TEXTURE_2D_ARRAY, all[5]);
                if (i % 10 === 0) keep.push(all);
              }
              gl.bindVertexArray(null);
              gl.bindTransformFeedback(gl.TRANSFORM_FEEDBACK, null);
              gl.bindBuffer(gl.TRANSFORM_FEEDBACK_BUFFER, null);
              gl.bindTexture(gl.TEXTURE_2D_ARRAY, null);
            })();
            """);
        string[] counts = [.. before.Split(' ')];
        string expected = string.Join(' ', Array.ConvertAll(counts, count => (int.Parse(count) + 2).ToString()));
        for (int i = 0; i < 10 && InDriver() != expected; i++)
        {
            Collect();
            page.Run("gl.flush()");
        }

        Check.Equal(expected, InDriver(), "samplers, queries, vertex arrays, transform feedback objects, buffers and textures in the driver");
        Check.Equal("2 true 0", page.Run("""
            keep.length + " " + keep.every(function (all) { return gl.isSampler(all[0]) && gl.isQuery(all[1]) && gl.isVertexArray(all[2]) && gl.isTransformFeedback(all[3]) && gl.isBuffer(all[4]) && gl.isTexture(all[5]) && gl.isSync(all[6]); }) + " " + gl.getError()
            """), "what the page has kept");

        string InDriver()
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl!.Flush();
            GlesFunctions driver = device.Functions;
            return string.Join(' ', Count(driver.IsSampler), Count(driver.IsQuery), Count(driver.IsVertexArray), Count(driver.IsTransformFeedback), Count(driver.IsBuffer), Count(driver.IsTexture));
        }

        static int Count(Func<uint, bool> isThere)
        {
            int count = 0;
            for (uint name = 1; name < 200; name++)
                count += isThere(name) ? 1 : 0;
            return count;
        }
    }

    /// <summary>
    /// The device knows all contexts, and each of them knows what is bound in it. From there, a page can lead back to the
    /// context and the canvas, as many libraries do. Still, both can go. A page that has one of them has both.
    /// </summary>
    private static void DropsCanvases(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        {
            using (var page = new TestPage(engine, device))
            {
                page.Run("""
                    var canvases = [], contexts = [];
                    (function () {
                      for (var i = 0; i < 12; i++) (function () {
                        var canvas = newCanvas(4, 4), gl = canvas.getContext("webgl");
                        canvas.addEventListener("webglcontextlost", function (event) { event.preventDefault(); gl.mine = canvas; });
                        var buffer = gl.createBuffer();
                        buffer.gl = gl;
                        gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
                        if (i === 3) canvases.push(canvas);
                        if (i === 6) contexts.push(gl);
                      })();
                    })();
                    """);
                Check.Equal(12, driver.Contexts, "contexts at the beginning");
                for (int i = 0; i < 10 && driver.Contexts > 2; i++)
                {
                    Collect();
                    page.Run("0");
                }

                Check.Equal(2, driver.Contexts, "contexts after the page has forgotten ten of them");
                Check.Equal("true true false false", page.Run("""
                    [canvases[0].getContext("webgl").canvas === canvases[0], contexts[0].canvas.getContext("webgl") === contexts[0], canvases[0].getContext("webgl").isContextLost(), contexts[0].isContextLost()].join(" ")
                    """), "those that the page has kept");
            }

            Check.Equal(0, driver.Contexts, "contexts after the page has gone");
        }
    }

    /// <summary>A painter needs the context for its picture, but nothing else of the page.</summary>
    private static void KeepsPicture(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (var page = new TestPage(engine, device))
        {
            (WeakReference canvas, ILiveSurface surface) = Paint(page);
            for (int i = 0; i < 10 && canvas.IsAlive; i++)
            {
                Collect();
                page.Run("0");
            }

            var picture = new byte[4];
            Check.That(surface.TryCopyFrame(1, 1, picture, 4), "the picture");
            Check.Equal((false, 1, "0 255 0 255"), (canvas.IsAlive, driver.Contexts, string.Join(' ', picture)), "the canvas, contexts and the picture");
        }
    }

    /// <summary>As long as the page has the canvas, somebody tries to get its context back. After that, nobody does.</summary>
    private static void StopsWaiting(string engine, WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (var page = new TestPage(engine, device))
        {
            page.Run("var canvas = newCanvas(1, 1), gl = canvas.getContext('webgl'); canvas.addEventListener('webglcontextlost', function (event) { event.preventDefault(); });");
            driver.RefusesThread = driver.RefusesContexts = true;
            page.Run("gl.clear(gl.COLOR_BUFFER_BIT)");

            // The event and the first attempt come at once. Then it waits twice as long each time, and a minute at most.
            Check.Equal((20, 1.0 + 2 + 4 + 8 + 16 + 32 + (12 * 60)), (page.RunTasks(20), page.Waited.TotalSeconds), "tasks, and the seconds between them");
            page.Run("canvas = gl = null");
            for (int i = 0; i < 10; i++)
            {
                Collect();
                if (page.RunTasks(1) == 0)
                    return;
            }

            throw new InvalidOperationException("Somebody still waits for the graphics card.");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Canvas, ILiveSurface Surface) Paint(TestPage page)
    {
        page.Run("var canvas = newCanvas(1, 1), gl = canvas.getContext('webgl'); gl.clearColor(0, 1, 0, 1); gl.clear(gl.COLOR_BUFFER_BIT);");
        JsValue canvas = page.Realm.GetProperty(page.Realm.Global, "canvas");
        Check.That(page.Binding.TryGetContext(page.Realm.GetProperty(page.Realm.Global, "gl"), out WebGLContext? gl), "the context");
        page.Run("canvas = gl = null");
        return (new WeakReference(canvas.ObjectIdentity), gl!.Surface);
    }

    /// <summary>Lets the garbage collector do all of its work, finalizers included.</summary>
    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
