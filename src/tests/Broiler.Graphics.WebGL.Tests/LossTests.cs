using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Threading;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// Losing a context and getting it back (roadmap M3-11). What the operations answer in between is in the scripts
/// of Broiler.Graphics.WebGL.JSeal.Tests.
/// </summary>
internal static class LossTests
{
    private const uint ContextLost = 0x9242;
    private const uint GuiltyContextReset = 0x8253;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "loss: the graphics card was reset", Reset);
        WebGLDevices.Add(tests, "loss: noticed by the one who paints", WhilePainting);
        WebGLDevices.Add(tests, "loss: a page gives its context up and wants it back", ByPage);
        WebGLDevices.Add(tests, "loss: a page does not have to ask for what the driver has taken", ByItself);
        WebGLDevices.Add(tests, "loss: a context that is restored starts from the beginning", FromTheBeginning);
        WebGLDevices.Add(tests, "loss: and so does one for WebGL 2", FromTheBeginningInWebGL2);
        WebGLDevices.Add(tests, "loss: another size in between", AnotherSize);
        WebGLDevices.Add(tests, "loss: the driver has no context to restore", NothingToRestore);
        WebGLDevices.Add(tests, "loss: the other contexts stay", OthersStay);
        WebGLDevices.Add(tests, "loss: what the host must not do", WrongCalls);
        WebGLDevices.Add(tests, "loss: queries end before their context goes", EndsQueries);
    }

    /// <summary>
    /// Mesa's software driver frees an open query together with its context, while its threads still write into it. So a page
    /// could damage the memory of the application by leaving a query open. The driver of this test looks for that whenever a
    /// context goes.
    /// </summary>
    private static void EndsQueries(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext other = device.CreateContext())
        {
            WebGLProgram program;
            using (WebGLTurn.Enter())
                program = Prepare(other);

            // The page does it, or the host while the page is at work or later, or a thread that never had the context.
            Go(gl => gl.LoseContext());
            Go(gl => gl.Dispose());
            WebGL2Context later = Go(_ => { });
            later.Dispose();
            later = Go(_ => { });
            var thread = new Thread(later.Dispose);
            thread.Start();
            thread.Join();
            Check.Equal(1, driver.Contexts, "contexts that are left");

            // Another context of the same thread goes on as if nothing had happened, also in the middle of a turn.
            using WebGL2Context last = Go(_ => { });
            using WebGLTurn turn = WebGLTurn.Enter();
            Fill(other, program, 0, 0, 8, 8, 0, 1, 0);
            last.Dispose();
            Check.Equal("0,255,0,255", Pixel(other, 1, 1), "a pixel of the other context");
            Check.Errors(other);
        }

        WebGL2Context Go(Action<WebGL2Context> how)
        {
            WebGL2Context gl = device.CreateWebGL2Context(64, 64);
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.GetExtension("WEBGL_lose_context");
            bool hasClock = gl.GetExtension("EXT_disjoint_timer_query_webgl2") is not null;
            Prepare(gl);
            foreach (uint target in hasClock ? [GL_ANY_SAMPLES_PASSED, GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, 0x88BFu] : new[] { GL_ANY_SAMPLES_PASSED, GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN })
                gl.BeginQuery(target, gl.CreateQuery());
            for (int i = 0; i < 20; i++)
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Errors(gl);
            how(gl);
            return gl;
        }
    }

    private static void Reset(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            if (!device.IsRobust)
                return;

            int losses = 0;
            var messages = new List<string>();
            gl.Lost += () => losses++;
            gl.ErrorRecorded += messages.Add;
            using (WebGLTurn.Enter())
            {
                gl.Clear(GL_COLOR_BUFFER_BIT);
                driver.ResetStatus = GuiltyContextReset;
                gl.Clear(GL_COLOR_BUFFER_BIT);
                Check.That(!gl.IsContextLost, "no loss in the middle of a turn");
            }

            Check.That(gl.IsContextLost, "a lost context at the end of the turn");
            Check.Equal(1, losses, "events");
            Check.Equal("CONTEXT_LOST_WEBGL: WebGL: The graphics card was reset.", string.Join(" | ", messages), "messages");
            Check.Equal((0, 0L), (driver.Contexts, gl.BytesInUse), "contexts and memory");
            using (WebGLTurn.Enter())
            {
                gl.Clear(GL_COLOR_BUFFER_BIT);
                Check.Errors(gl, ContextLost);

                // The page did not do this, so it cannot undo it either.
                gl.RestoreContext();
                Check.Errors(gl, GL_INVALID_OPERATION);
            }

            Check.Equal(1, losses, "events");
            driver.ResetStatus = 0;
            Check.That(gl.TryRestore(out string diagnostic), diagnostic);
            Check.That(!gl.IsContextLost && driver.Contexts == 1, "a context again");
            using WebGLTurn turn = WebGLTurn.Enter();
            SetColor(gl, Prepare(gl), 0, 1, 0);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,255,0,255", Pixel(gl, 1, 1), "pixel after the loss");
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// The host may do something with the context as soon as it hears of the loss, and wait for another thread that
    /// does so too. Another context can have waited for the place.
    /// </summary>
    private static void WhilePainting(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        {
            if (!device.IsRobust)
                return;

            var budget = new WebGLBudget(maxBytes: long.MaxValue, maxContexts: 1);
            var events = new List<string>();
            using WebGLContext waiting = Create(), gl = Create();
            waiting.AllowRestoring();
            waiting.RestoringRequested += () => events.Add("room for another one");
            gl.Lost += () =>
            {
                var other = new Thread(() =>
                {
                    using WebGLTurn turn = WebGLTurn.Enter();
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    events.Add($"lost {gl.IsContextLost}");
                });
                other.Start();
                events.Add(other.Join(TimeSpan.FromSeconds(10)) ? "in time" : "too late");
            };
            driver.WhileReading = () => driver.ResetStatus = GuiltyContextReset;
            var picture = new byte[256];
            Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a last picture");
            Check.Equal("lost True, in time, room for another one", string.Join(", ", events), "events");
            Check.That(!gl.Surface.TryCopyFrame(8, 8, picture, 32), "no picture any more");
            Check.Equal((0, 0), (gl.Surface.PixelWidth, gl.Surface.PixelHeight), "size without a picture");

            driver.ResetStatus = 0;
            driver.WhileReading = null;
            Check.That(gl.TryRestore(out string diagnostic), diagnostic);
            Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a picture again");
            Check.Equal("lost True, in time, room for another one", string.Join(", ", events), "events, and no others");

            WebGLContext Create()
            {
                Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? it, out string problem, budget), problem);
                return it!;
            }
        }
    }

    private static void ByPage(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        var events = new List<string>();
        gl.Lost += () => events.Add("lost");
        gl.RestoringRequested += () => events.Add("wanted");
        using (WebGLTurn.Enter())
        {
            // The core has a method for this, but a page has to ask for the extension.
            gl.LoseContext();
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.GetExtension("WEBGL_lose_context");
            gl.AllowRestoring();
            gl.LoseContext();
            Check.Equal("lost", string.Join(' ', events), "events");
            Check.Errors(gl, ContextLost);
            gl.RestoreContext();
            Check.Errors(gl, GL_INVALID_OPERATION);
        }

        // This is what the host does if the page prevents the default of the event.
        gl.AllowRestoring();
        gl.RestoreContext();
        Check.Equal("lost wanted", string.Join(' ', events), "events");
        Check.That(gl.IsContextLost, "a context that is still lost");

        // Once is enough, but twice is no mistake.
        gl.RestoreContext();
        Check.Errors(gl);
        Check.That(gl.TryRestore(out string diagnostic), diagnostic);
        Check.Equal("lost wanted", string.Join(' ', events), "events");
        using (WebGLTurn.Enter())
        {
            // The extension stays, and it works again.
            gl.LoseContext();
            Check.Equal("lost wanted lost", string.Join(' ', events), "events");
        }

        gl.RestoreContext();
        Check.Errors(gl, ContextLost, GL_INVALID_OPERATION);

        // What the page has said about one loss does not count for the next one.
        gl.AllowRestoring();
        gl.RestoreContext();
        Check.Equal("lost wanted lost wanted", string.Join(' ', events), "events");
        Check.That(gl.TryRestore(out diagnostic), diagnostic);
        using (WebGLTurn.Enter())
            gl.LoseContext();
        gl.RestoreContext();
        Check.Errors(gl, ContextLost, GL_INVALID_OPERATION);
        Check.Equal("lost wanted lost wanted lost", string.Join(' ', events), "events");
    }

    /// <summary>
    /// If the page wants the context back, the host is asked to restore it. But if the driver cannot give one yet, the
    /// host has to try again by itself.
    /// </summary>
    private static void ByItself(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            int requests = 0;
            gl.RestoringRequested += () => requests++;
            gl.AllowRestoring();
            driver.RefusesThread = true;
            using (WebGLTurn.Enter())
                gl.Flush();
            driver.RefusesThread = false;
            Check.Equal((true, 0), (gl.IsContextLost, requests), "a loss, and requests before the page has said anything");
            gl.AllowRestoring();
            Check.Equal(1, requests, "requests");
            driver.RefusesNextContexts = 1;
            Check.That(!gl.TryRestore(out _) && gl.TryRestore(out string diagnostic), "a context at the second attempt");
            Check.Equal((false, 1), (gl.IsContextLost, requests), "no loss any more, and requests");
        }
    }

    private static void FromTheBeginning(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        WebGLExtension lose, floats;
        WebGLProgram program;
        WebGLBuffer before, between;
        long memory = gl.BytesInUse;
        using (WebGLTurn.Enter())
        {
            UseOwnObjects(gl);
            lose = gl.GetExtension("WEBGL_lose_context")!;
            floats = gl.GetExtension("OES_texture_float")!;
            program = Prepare(gl);
            before = (WebGLBuffer)gl.GetParameter(GL_ARRAY_BUFFER_BINDING).AsObject;
            gl.Enable(GL_BLEND);
            gl.Viewport(1, 2, 3, 4);
            gl.PixelStorei(GL_UNPACK_ALIGNMENT, 1);
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 3, 2, 0, GL_RGB, GL_UNSIGNED_BYTE, new byte[18]);
            gl.Enable(0);
            gl.LoseContext();
            Check.That(floats.IsLost && !lose.IsLost, "only one extension that is left");
            between = gl.CreateBuffer();
        }

        Check.That(gl.TryRestore(out string diagnostic), diagnostic);
        Check.Equal(memory, gl.BytesInUse, "memory in the new life");
        using WebGLTurn turn = WebGLTurn.Enter();
        Check.Errors(gl);
        Check.That(!gl.IsEnabled(GL_BLEND), "blending is off");
        Check.Equal("0 0 8 8", string.Join(' ', gl.GetParameter(GL_VIEWPORT).AsIntegers), "viewport");
        Check.Equal((4d, WebGLValue.Null, WebGLValue.Null), (gl.GetParameter(GL_UNPACK_ALIGNMENT).AsNumber, gl.GetParameter(GL_CURRENT_PROGRAM), gl.GetParameter(GL_TEXTURE_BINDING_2D)), "state");
        Check.That(floats.IsLost && !lose.IsLost && gl.GetExtension("WEBGL_lose_context") == lose, "the one that is left");
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_FLOAT);
        Check.Errors(gl, GL_INVALID_ENUM);
        Check.That(gl.GetExtension("OES_texture_float") is { IsLost: false } again && again != floats, "a new object for the other one");

        // Nothing from before works, and nothing from the time in between either.
        foreach (WebGLBuffer buffer in new[] { before, between })
        {
            Check.That(!gl.IsBuffer(buffer), "no buffer");
            gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.DeleteBuffer(buffer);
            Check.Errors(gl, GL_INVALID_OPERATION);
        }

        gl.UseProgram(program);
        Check.Errors(gl, GL_INVALID_OPERATION);

        // The driver starts with rows of 4 bytes, whatever the page had set in the life before.
        gl.PixelStorei(GL_UNPACK_ALIGNMENT, 1);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 1, 2, 0, GL_RGB, GL_UNSIGNED_BYTE, [1, 2, 3, 4, 5, 6]);
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, (WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject, 0);
        Check.Equal("4,5,6,255", Pixel(gl, 0, 1), "texel in the second row");
        gl.PixelStorei(GL_UNPACK_ALIGNMENT, 4);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 1, 2, 0, GL_RGB, GL_UNSIGNED_BYTE, [1, 2, 3, 99, 7, 8, 9]);
        Check.Equal("7,8,9,255", Pixel(gl, 0, 1), "texel in the second row, after a gap");
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        UseOwnObjects(gl);
        Check.Errors(gl);
    }

    /// <summary>
    /// Everything that a page can ask for is as at the beginning, and everything that it can do gives the same as the first
    /// time. That is more than the state of the core: it also has to know in which state the new context of the driver is.
    /// </summary>
    private static void FromTheBeginningInWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        string first, state;
        long memory = gl.BytesInUse;
        using (WebGLTurn.Enter())
            (state, first) = (StateOf(gl), PlayWebGL2(gl));

        // Three vertices twice, both colours beside each other, a texture without an image, two triangles, and samples that
        // have passed
        Check.That(first.StartsWith("0 1 2 1 2 3 | 100 001 000 000 011 110 000 000 /", StringComparison.Ordinal) && first.EndsWith($" | 0,255,0,255 | 2 1 {GL_SIGNALED}", StringComparison.Ordinal), $"another scene than {first}");
        for (int i = 0; i < 2; i++)
        {
            using (WebGLTurn.Enter())
            {
                Check.That(StateOf(gl) != state, "another state than at the beginning");
                gl.GetExtension("WEBGL_lose_context");
                gl.LoseContext();
                Check.Errors(gl, ContextLost);
            }

            Check.That(gl.TryRestore(out string diagnostic), diagnostic);
            Check.Equal(memory, gl.BytesInUse, "memory in the new life");
            using (WebGLTurn.Enter())
            {
                Check.Equal(state, StateOf(gl), "state at the beginning of the new life");
                AskDriverAlways(true, () => Check.Equal(first, PlayWebGL2(gl), "what comes out in the new life"));
            }
        }
    }

    /// <summary>All parameters that there are, and what they are.</summary>
    private static string StateOf(WebGL2Context gl)
    {
        var result = new List<string>();
        for (uint name = 1; name <= ushort.MaxValue; name++)
        {
            WebGLValue value = gl.GetParameter(name);
            if (gl.GetError() == 0)
                result.Add($"0x{name:X} {value}");
        }

        for (uint i = 0; i < 4; i++)
            result.Add($"place {i}: {gl.GetIndexedParameter(GL_UNIFORM_BUFFER_BINDING, i)} {gl.GetIndexedParameter(GL_TRANSFORM_FEEDBACK_BUFFER_BINDING, i)} {gl.GetVertexAttrib(i, GL_CURRENT_VERTEX_ATTRIB)} {gl.GetVertexAttrib(i, GL_VERTEX_ATTRIB_ARRAY_ENABLED)}");
        foreach (uint target in new[] { GL_ANY_SAMPLES_PASSED, GL_ANY_SAMPLES_PASSED_CONSERVATIVE, GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN })
            result.Add($"query 0x{target:X}: {gl.GetQuery(target, GL_CURRENT_QUERY)}");
        Check.That(result.Count > 150, $"more parameters than {result.Count}");
        return string.Join('\n', result);
    }

    /// <summary>
    /// The layer has a framebuffer and black textures for work of its own. In a new life, it needs new ones. Mesa
    /// gives all of them the same numbers again, so the driver is asked whether it knows them.
    /// </summary>
    private static void UseOwnObjects(WebGLContext gl)
    {
        AskDriverAlways(true, () =>
        {
            gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 4, 4);
            Prepare(gl, Vertex, "precision mediump float; uniform sampler2D image; uniform samplerCube sides; void main() { gl_FragColor = texture2D(image, vec2(0.5)) + textureCube(sides, vec3(1.0)); }");
            gl.Uniform1i(gl.GetUniformLocation((WebGLProgram)gl.GetParameter(GL_CURRENT_PROGRAM).AsObject, "sides"), 1);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,0,0,255", Pixel(gl, 4, 4), "pixel with textures that are not there");
            Check.Errors(gl);
        });
    }

    private static void AnotherSize(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(5, 6);
        using (WebGLTurn.Enter())
        {
            gl.GetExtension("WEBGL_lose_context");
            gl.LoseContext();
        }

        gl.Resize(7, 3);
        Check.Equal((0, 0), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size while it is lost");
        Check.That(gl.TryRestore(out string diagnostic), diagnostic);
        Check.Equal((7, 3), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size");
        using WebGLTurn turn = WebGLTurn.Enter();
        Check.Equal("0 0 7 3", string.Join(' ', gl.GetParameter(GL_VIEWPORT).AsIntegers), "viewport");
    }

    private static void NothingToRestore(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using (WebGLTurn.Enter())
            {
                gl.GetExtension("WEBGL_lose_context");
                gl.LoseContext();
            }

            driver.RefusesContexts = true;
            Check.That(!gl.TryRestore(out string diagnostic) && diagnostic == "No context.", $"no context, and not: {diagnostic}");
            driver.RefusesContexts = false;
            driver.IsOutOfMemory = true;
            Check.That(!gl.TryRestore(out diagnostic), "no context without memory");
            Check.Equal("There is not enough memory for a drawing buffer of 8x8 pixels.", diagnostic, "diagnostic");
            Check.Equal((true, 0, 0L), (gl.IsContextLost, driver.Contexts, gl.BytesInUse), "lost, contexts and memory");
            driver.IsOutOfMemory = false;
            Check.That(gl.TryRestore(out diagnostic), diagnostic);
        }

        Check.Equal(0, driver.Contexts, "contexts in the end");
    }

    private static void OthersStay(WebGLDevice device)
    {
        using WebGLContext first = device.CreateContext();
        using WebGLContext second = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        SetColor(second, Prepare(second), 0, 0, 1);
        first.GetExtension("WEBGL_lose_context");
        first.LoseContext();
        second.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,255,255", Pixel(second, 1, 1), "pixel of the other context");
        first.Clear(GL_COLOR_BUFFER_BIT);
        Check.Errors(second);
        Check.Errors(first, ContextLost);
    }

    private static void WrongCalls(WebGLDevice device)
    {
        WebGLContext gl = device.CreateContext();
        Check.Throws<InvalidOperationException>(() => gl.TryRestore(out _));
        gl.Dispose();
        gl.AllowRestoring();
        Check.Throws<ObjectDisposedException>(() => gl.TryRestore(out _));
        gl.Resize(3, 3);
        gl.Dispose();
    }
}
