using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// Drawing on drivers that do not keep to their buffers, and what calls cost (roadmap M3-5 and exit gate).
/// </summary>
internal static class DrawingTests
{
    private static readonly WebGLDeviceOptions s_options = new() { ShaderTrust = WebGLShaderTrust.HostAuthored };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "draw: without robust access, the core looks at every index", LooksAtIndices);
        WebGLDevices.Add(tests, "draw: indices that are too great for the driver", GreatIndices);
        WebGLDevices.Add(tests, "draw: what changes with the instance has to be there", InstancesNeedValues);
        WebGLDevices.Add(tests, "draw: with robust access, the driver keeps to its buffers", LeavesIndicesToDriver);
        WebGLDevices.Add(tests, "draw: points at the edge count once, although they can take two steps", CapturedPoints);
        WebGLDevices.Add(tests, "draw: instances outside of their buffer", Instances);
        WebGLDevices.Add(tests, "draw: a framebuffer that only the driver finds fault with", DriverRefusesFramebuffer);
        WebGLDevices.Add(tests, "draw: the stencil test goes on when the framebuffer is deleted", StencilAfterDeleting);
        WebGLDevices.Add(tests, "draw: lines are as wide as the driver can draw them", WideLines);
        WebGLDevices.Add(tests, "draw: calls with numbers allocate nothing", AllocatesNothing);
        WebGLDevices.Add(tests, "draw: and neither do those of WebGL 2", NoGarbageInWebGL2);
        WebGLDevices.Add(tests, "draw: a driver that refuses something is noticed", NoticesTheDriver);
        tests.Add(("draw: the greatest index of any range", GreatestIndex));
    }

    /// <summary>Chromium leaves it off then, until the page binds something. So no recorded case can show this.</summary>
    private static void StencilAfterDeleting(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, Stencil = true });
        using WebGLTurn turn = WebGLTurn.Enter();
        SetColor(gl, Prepare(gl), 1, 1, 1);
        gl.Enable(GL_STENCIL_TEST);
        gl.StencilFunc(GL_NEVER, 0, 0xFF);
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, 8, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        WebGLFramebuffer framebuffer = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);

        // Without a stencil buffer, the test always passes.
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("255,255,255,255", Pixel(gl, 1, 1), "pixel of the texture");
        gl.DeleteFramebuffer(framebuffer);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,0,0", Pixel(gl, 1, 1), "pixel of the drawing buffer");
        Check.Errors(gl);
    }

    /// <summary>A driver may say how great an index can be (WebGL 2.0, 6.6). Those that start a new line or strip do not count.</summary>
    private static void GreatIndices(WebGLDevice real)
    {
        var driver = new StandInDriver(real.Driver) { GreatestIndex = 1000 };
        Check.That(WebGLDevice.TryCreate(s_options, driver.Open, out WebGLDevice? device, out string diagnostic), diagnostic);
        using (device)
        using (WebGL2Context gl = device!.CreateWebGL2Context())
        using (WebGLTurn.Enter())
        {
            Check.Equal(1000d, gl.GetParameter(GL_MAX_ELEMENT_INDEX).AsNumber, "the greatest index");

            // The shader needs no buffer, so every other index would be fine.
            gl.UseProgram(Link(gl, "#version 300 es\nvoid main() { gl_Position = vec4(0, 0, 0, 1); gl_PointSize = 4.0; }", "#version 300 es\nprecision mediump float; out vec4 o; void main() { o = vec4(1); }"));
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, MemoryMarshal.AsBytes<ushort>([1000, 999, 1001, 65535, 65535, 65535, 0]), GL_STATIC_DRAW);
            foreach ((int first, int count, bool isFine) in new[] { (0, 2, true), (0, 3, false), (2, 1, false), (3, 3, true), (3, 4, true), (1, 1, true) })
            {
                gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.DrawElements(GL_POINTS, count, GL_UNSIGNED_SHORT, first * 2);
                Check.Equal(isFine ? 0u : GL_INVALID_OPERATION, gl.GetError(), $"error for {count} indices from number {first} on");

                // Three of them are no vertices at all.
                Check.Equal(isFine && count != 3 ? "255,255,255,255" : "0,0,0,0", Pixel(gl, gl.DrawingBufferWidth / 2, gl.DrawingBufferHeight / 2), $"what comes of {count} indices from number {first} on");
                gl.DrawElementsInstanced(GL_POINTS, count, GL_UNSIGNED_SHORT, first * 2, 2);
                Check.Equal(isFine ? 0u : GL_INVALID_OPERATION, gl.GetError(), $"error for two instances of {count} indices from number {first} on");
            }
        }
    }

    /// <summary>
    /// Both are allowed if there are too few values (6.6), and Chromium makes something up. But a page of the Khronos suite
    /// wants the error, with and without indices.
    /// </summary>
    private static void InstancesNeedValues(WebGLDevice real)
    {
        foreach (bool isRobust in new[] { true, false })
        {
            var driver = new StandInDriver(real.Driver) { RefusesRobustContexts = !isRobust };
            Check.That(WebGLDevice.TryCreate(s_options, driver.Open, out WebGLDevice? device, out string diagnostic), diagnostic);
            using (device)
            {
                foreach (bool isWebGL2 in new[] { false, true })
                {
                    using WebGLContext gl = isWebGL2 ? device!.CreateWebGL2Context() : device!.CreateContext();
                    using WebGLTurn turn = WebGLTurn.Enter();
                    gl.GetExtension("ANGLE_instanced_arrays");
                    gl.GetExtension("WEBGL_multi_draw");
                    Prepare(gl, "attribute vec4 position; attribute vec2 more; void main() { gl_Position = position + vec4(more, 0, 0); }", "void main() { gl_FragColor = vec4(1); }");
                    gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
                    gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
                    foreach ((int values, uint divisor, int most) in new[] { (0, 1u, 0), (1, 1u, 1), (1, 3u, 3), (2, 2u, 4), (2, uint.MaxValue, 7) })
                    {
                        WebGLBuffer buffer = gl.CreateBuffer();
                        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
                        gl.BufferData(GL_ARRAY_BUFFER, values * 8, GL_STATIC_DRAW);
                        gl.EnableVertexAttribArray(1);
                        gl.VertexAttribPointer(1, 2, GL_FLOAT, false, 0, 0);
                        gl.VertexAttribDivisor(1, divisor);
                        for (int instances = 0; instances < 7; instances++)
                        {
                            uint expected = instances <= most ? 0 : GL_INVALID_OPERATION;
                            string what = $"{instances} instances with {values} values for {divisor} each";
                            gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, instances);
                            Check.Equal(expected, gl.GetError(), $"error for {what}");
                            gl.DrawElementsInstanced(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0, instances);
                            Check.Equal(expected, gl.GetError(), $"error for {what} and indices");
                            gl.MultiDrawElementsInstanced(GL_TRIANGLES, [3, 3], 0, GL_UNSIGNED_BYTE, [0, 0], 0, [0, instances], 0, 2);
                            Check.Equal(expected, gl.GetError(), $"error for {what} in the second of two draws");
                        }

                        // Without a number of instances, there is one.
                        gl.DrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0);
                        Check.Equal(most > 0 ? 0 : GL_INVALID_OPERATION, gl.GetError(), $"error for a draw with {values} values");
                        gl.VertexAttribDivisor(1, 0);
                        gl.DisableVertexAttribArray(1);
                        gl.DrawElementsInstanced(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0, 7);
                        Check.Errors(gl);
                    }
                }
            }
        }
    }

    /// <summary>
    /// On desktop OpenGL, points whose middle lies outside take two steps if transform feedback captures them: one without
    /// pixels, and one without transform feedback. Queries have to count everything once.
    /// </summary>
    private static void CapturedPoints(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context(8, 8);
        WebGLQuery written, seen;
        using (WebGLTurn.Enter())
        {
            WebGLProgram program = gl.CreateProgram();
            foreach ((uint type, string text) in new[]
            {
                (GL_VERTEX_SHADER, "#version 300 es\nout float number; void main() { number = float(gl_VertexID); gl_Position = vec4(1.1, 0.1, 0.0, 1.0); gl_PointSize = 4.0; }"),
                (GL_FRAGMENT_SHADER, "#version 300 es\nprecision mediump float; out vec4 o; void main() { o = vec4(1); }"),
            })
            {
                WebGLShader shader = gl.CreateShader(type)!;
                gl.ShaderSource(shader, text);
                gl.CompileShader(shader);
                gl.AttachShader(program, shader);
            }

            gl.TransformFeedbackVaryings(program, ["number"], GL_INTERLEAVED_ATTRIBS);
            gl.LinkProgram(program);
            gl.UseProgram(program);
            gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, gl.CreateBuffer());

            // There is exactly enough room, so a second time would be too much.
            gl.BufferData(GL_TRANSFORM_FEEDBACK_BUFFER, 12, GL_DYNAMIC_READ);
            (written, seen) = (gl.CreateQuery(), gl.CreateQuery());
            gl.BeginQuery(GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, written);
            gl.BeginQuery(GL_ANY_SAMPLES_PASSED, seen);
            gl.BeginTransformFeedback(GL_POINTS);
            gl.DrawArrays(GL_POINTS, 0, 3);
            gl.EndTransformFeedback();
            gl.EndQuery(GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN);
            gl.EndQuery(GL_ANY_SAMPLES_PASSED);
            Check.Equal("255,255,255,255", Pixel(gl, 7, 4), "a pixel of a point at the edge");
            var captured = new byte[12];
            gl.GetBufferSubData(GL_TRANSFORM_FEEDBACK_BUFFER, 0, new Memory(captured));
            Check.Equal("0 1 2", string.Join(' ', MemoryMarshal.Cast<byte, float>(captured).ToArray()), "what was captured");
            gl.Finish();
            Check.Errors(gl);
        }

        using (WebGLTurn.Enter())
        {
            Check.Equal(3, gl.GetQueryParameter(written, GL_QUERY_RESULT).AsNumber, "points that were captured");
            Check.Equal(1, gl.GetQueryParameter(seen, GL_QUERY_RESULT).AsNumber, "whether there were pixels");
            Check.Errors(gl);
        }
    }

    private static void LooksAtIndices(WebGLDevice real)
    {
        var driver = new StandInDriver(real.Driver) { RefusesRobustContexts = true };
        Check.That(WebGLDevice.TryCreate(s_options, driver.Open, out WebGLDevice? device, out string diagnostic), diagnostic);
        using (device)
        using (WebGLContext gl = device!.CreateContext())
        {
            Check.That(!device!.IsRobust, "a device without robust access");
            using WebGLTurn turn = WebGLTurn.Enter();
            var messages = new List<string>();
            gl.ErrorRecorded += messages.Add;
            gl.GetExtension("OES_element_index_uint");
            SetColor(gl, Prepare(gl), 1, 0, 0);
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());

            // The triangle has three vertices.
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2, 3, 0, 1, 2, 0], GL_STATIC_DRAW);
            gl.DrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl);
            Check.Equal("255,0,0,255", Pixel(gl, 4, 4), "pixel");
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl, GL_INVALID_OPERATION);
            Check.Equal("INVALID_OPERATION: drawElements: A buffer does not have that many vertices.", messages[^1], "message");
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 4);
            Check.Errors(gl);

            // Two bytes together are a much larger index.
            gl.DrawElements(GL_POINTS, 1, GL_UNSIGNED_SHORT, 0);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.DrawElements(GL_POINTS, 1, GL_UNSIGNED_INT, 4);
            Check.Errors(gl, GL_INVALID_OPERATION);

            // What was found out before must not outlive a change of the buffer, by whatever operation.
            gl.BufferSubData(GL_ELEMENT_ARRAY_BUFFER, 3, [2]);
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl);
            gl.BufferSubData(GL_ELEMENT_ARRAY_BUFFER, 0, new Memory([9]));
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, 8, GL_STATIC_DRAW);
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl);
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, new Memory([0, 1, 2, 3]), GL_STATIC_DRAW);
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl, GL_INVALID_OPERATION);

            // An attribute that is off has the same value for every vertex.
            gl.DisableVertexAttribArray(0);
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl);

            // Even the index 0 needs a vertex.
            gl.EnableVertexAttribArray(0);
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 0, 0, 0], GL_STATIC_DRAW);
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl);
            gl.BufferData(GL_ARRAY_BUFFER, 7, GL_STATIC_DRAW);
            gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_BYTE, 0);
            Check.Errors(gl, GL_INVALID_OPERATION);
        }
    }

    private static void LeavesIndicesToDriver(WebGLDevice device)
    {
        if (!device.IsRobust)
            return;

        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        Prepare(gl);
        WebGLBuffer indices = gl.CreateBuffer();
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, indices);
        gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [255, 255, 255, 255, 0, 0], GL_STATIC_DRAW);
        Check.That(indices.Indices is null, "no copy of the indices");
        gl.DrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_SHORT, 0);
        gl.DrawElements(GL_POINTS, 4, GL_UNSIGNED_SHORT, 0);
        Check.Errors(gl, GL_INVALID_OPERATION);
    }

    private static void Instances(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("ANGLE_instanced_arrays");
        WebGLProgram program = Prepare(gl, "attribute vec4 position; attribute float shift; void main() { gl_Position = position + vec4(shift); }");
        uint shift = (uint)gl.GetAttribLocation(program, "shift");
        Supply(gl, shift, [0, 0.1f, 0.2f], 1);
        gl.VertexAttribDivisor(shift, 1);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 3);
        Check.Errors(gl);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 4);
        Check.Errors(gl, GL_INVALID_OPERATION);

        // Each value is for four instances now.
        gl.VertexAttribDivisor(shift, 4);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 12);
        Check.Errors(gl);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 13);
        Check.Errors(gl, GL_INVALID_OPERATION);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 4, 1);
        Check.Errors(gl, GL_INVALID_OPERATION);
        gl.VertexAttribDivisor(shift, uint.MaxValue);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 100);
        Check.Errors(gl);
    }

    private static void DriverRefusesFramebuffer(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            var messages = new List<string>();
            gl.ErrorRecorded += messages.Add;
            Prepare(gl);
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, texture);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, 8, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            driver.RefusesFramebuffers = true;
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            Check.Equal(GL_FRAMEBUFFER_UNSUPPORTED, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), "status");
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Errors(gl, GL_INVALID_FRAMEBUFFER_OPERATION);
            Check.Contains("INVALID_FRAMEBUFFER_OPERATION: ", messages[^1]);

            // With the next image, it may be another matter.
            driver.RefusesFramebuffers = false;
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 4, 4, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            Check.Equal(GL_FRAMEBUFFER_COMPLETE, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), "status with another image");
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Errors(gl);
        }
    }

    private static void WideLines(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(16, 16);
        using WebGLTurn turn = WebGLTurn.Enter();
        SetColor(gl, Prepare(gl), 1, 1, 1);

        // Through the middle of a row of pixels
        Supply(gl, 0, [-2, 0.0625f, 2, 0.0625f]);
        ReadOnlySpan<float> range = gl.GetParameter(GL_ALIASED_LINE_WIDTH_RANGE).AsFloats;
        foreach (float width in new[] { 1, 5, 3, 1e9f, float.PositiveInfinity, 1e-9f })
        {
            gl.LineWidth(width);
            Check.Equal(width, gl.GetParameter(GL_LINE_WIDTH).AsNumber, "width that the page asked for");
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawArrays(GL_LINES, 0, 2);
            var pixels = new byte[16 * 4];
            gl.ReadPixels(8, 0, 1, 16, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
            int expected = Math.Min((int)Math.Max(Math.Min(width, range[1]), 1), 16);
            Check.Equal(expected, Enumerable.Range(0, 16).Count(row => pixels[row * 4] == 255), $"rows of a line with width {width}, if {range[1]} is the most");
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// Pages make thousands of calls for every picture. Garbage from them would stop the page now and then.
    /// </summary>
    private static void AllocatesNothing(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("ANGLE_instanced_arrays");
        gl.GetExtension("OES_vertex_array_object");
        WebGLProgram program = Prepare(gl, Vertex,
            "precision mediump float; uniform vec4 colour; uniform mat4 turn; uniform sampler2D image; uniform int many[3]; void main() { gl_FragColor = turn * colour + texture2D(image, vec2(0.5)) + vec4(many[0] + many[1] + many[2]); }");
        WebGLUniformLocation colour = gl.GetUniformLocation(program, "colour")!, turned = gl.GetUniformLocation(program, "turn")!, image = gl.GetUniformLocation(program, "image")!, many = gl.GetUniformLocation(program, "many[1]")!;
        WebGLBuffer vertices = (WebGLBuffer)gl.GetParameter(GL_ARRAY_BUFFER_BINDING).AsObject, indices = gl.CreateBuffer();
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, indices);
        gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
        WebGLTexture texture = gl.CreateTexture(), target = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, target);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, 8, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        gl.BindTexture(GL_TEXTURE_2D, texture);
        WebGLFramebuffer framebuffer = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, target, 0);
        float[] matrix = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
        var texel = new byte[4];
        (string Name, Action Call)[] calls =
        [
            ("state", () =>
            {
                gl.Enable(GL_BLEND);
                gl.IsEnabled(GL_BLEND);
                gl.Disable(GL_BLEND);
                gl.BlendFunc(GL_ONE, GL_ZERO);
                gl.BlendFuncSeparate(GL_ONE, GL_ZERO, GL_ONE, GL_ZERO);
                gl.BlendEquation(GL_FUNC_ADD);
                gl.BlendColor(0, 0, 0, 0);
                gl.ClearColor(0, 0, 0, 0);
                gl.ColorMask(true, true, true, true);
                gl.DepthFunc(GL_LESS);
                gl.DepthRange(0, 1);
                gl.Scissor(0, 0, 8, 8);
                gl.StencilFunc(GL_ALWAYS, 0, 0);
                gl.StencilMaskSeparate(GL_FRONT, 0);
                gl.StencilOp(GL_KEEP, GL_KEEP, GL_KEEP);
                gl.Viewport(0, 0, 8, 8);
                gl.PixelStorei(GL_UNPACK_ALIGNMENT, 4);
            }),
            ("binding", () =>
            {
                gl.BindBuffer(GL_ARRAY_BUFFER, vertices);
                gl.ActiveTexture(GL_TEXTURE0);
                gl.BindTexture(GL_TEXTURE_2D, texture);
                gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
                gl.BindRenderbuffer(GL_RENDERBUFFER, null);
                gl.UseProgram(program);
                gl.EnableVertexAttribArray(0);
                gl.VertexAttribPointer(0, 2, GL_FLOAT, false, 0, 0);
                gl.VertexAttrib4f(1, 1, 2, 3, 4);
                gl.BindVertexArray(null);
            }),
            ("uniforms", () =>
            {
                gl.Uniform4f(colour, 1, 0, 0, 1);
                gl.Uniform1i(image, 0);
                gl.Uniform1i(many, 0);
                gl.UniformMatrix4fv(turned, false, matrix);
            }),
            ("drawing", () =>
            {
                gl.BindFramebuffer(GL_FRAMEBUFFER, null);
                gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                gl.DrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0);
                gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 2);
                gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
                gl.CheckFramebufferStatus(GL_FRAMEBUFFER);
                gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
            }),
            ("texels", () =>
            {
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, texel);
                gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, texel);
                gl.CopyTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 0, 0, 1, 1);
                gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, texel);
            }),
            ("wrong calls", () =>
            {
                gl.Enable(0);
                gl.DrawArrays(99, 0, 3);
                gl.GetError();
            }),
        ];
        ExpectNoGarbage(calls);
        Check.Errors(gl);
    }

    private static void ExpectNoGarbage(ReadOnlySpan<(string Name, Action Call)> calls)
    {
        foreach ((string name, Action call) in calls)
        {
            for (int i = 0; i < 50; i++)
                call();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
                call();
            Check.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before, $"bytes for {name}");
        }
    }

    /// <summary>The same for what WebGL 2 adds. Only fences are objects that a page needs anew for each picture.</summary>
    private static void NoGarbageInWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl, """
            #version 300 es
            layout(location = 0) in vec4 position; layout(location = 1) in ivec2 whole; layout(std140) uniform Place { vec4 shift; }; out vec4 taken; void main() { gl_Position = position + shift + vec4(whole, 0, 0); taken = position; }
            """, """
            #version 300 es
            precision highp float; uniform uvec3 tally; uniform mat2x3 turn; uniform highp sampler2DArray layers; layout(location = 0) out vec4 first; layout(location = 1) out vec4 second;
            void main() { first = texture(layers, vec3(0)) + vec4(tally, 1); second = vec4(turn[0], 1); }
            """);
        gl.TransformFeedbackVaryings(program, ["taken"], GL_INTERLEAVED_ATTRIBS);
        gl.LinkProgram(program);
        gl.UseProgram(program);
        WebGLUniformLocation tally = gl.GetUniformLocation(program, "tally")!, turned = gl.GetUniformLocation(program, "turn")!;
        WebGLBuffer uniforms = gl.CreateBuffer(), captured = gl.CreateBuffer(), indices = gl.CreateBuffer();
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, indices);
        gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
        gl.BindBufferBase(GL_UNIFORM_BUFFER, 0, uniforms);
        gl.BufferData(GL_UNIFORM_BUFFER, 1024, GL_DYNAMIC_DRAW);
        WebGLTransformFeedback feedback = gl.CreateTransformFeedback();
        gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, feedback);
        gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, captured);
        gl.BufferData(GL_TRANSFORM_FEEDBACK_BUFFER, 1024, GL_DYNAMIC_COPY);
        WebGLTexture layers = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D_ARRAY, layers);
        gl.TexStorage3D(GL_TEXTURE_2D_ARRAY, 2, GL_RGBA8, 8, 8, 4);
        WebGLSampler sampler = gl.CreateSampler();
        WebGLQuery query = gl.CreateQuery();
        WebGLVertexArray array = gl.CreateVertexArray();
        WebGLTexture target = gl.CreateTexture(), changing = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D_ARRAY, target);
        gl.TexStorage3D(GL_TEXTURE_2D_ARRAY, 1, GL_RGBA8, 8, 8, 2);
        gl.BindTexture(GL_TEXTURE_2D_ARRAY, layers);
        WebGLFramebuffer many = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, many);
        gl.FramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, target, 0, 0);
        gl.FramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0 + 1, target, 0, 1);
        uint[] both = [GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT0 + 1], colors = [GL_COLOR_ATTACHMENT0];
        gl.DrawBuffers(both);
        float[] matrix = [1, 0, 0, 0, 1, 0], color = [0, 0, 0, 0];
        uint[] numbers = [1, 2, 3];
        var texel = new byte[16];
        var memory = new Memory(new byte[16]);
        Check.Errors(gl);
        ExpectNoGarbage(
        [
            ("binding", () =>
            {
                gl.BindVertexArray(array);
                gl.BindVertexArray(null);
                gl.BindBufferBase(GL_UNIFORM_BUFFER, 0, uniforms);
                gl.BindBufferRange(GL_UNIFORM_BUFFER, 0, uniforms, 0, 16);
                gl.BindSampler(0, sampler);
                gl.SamplerParameteri(sampler, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
                gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, null);
                gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, feedback);
                gl.VertexAttribDivisor(1, 0);
                gl.VertexAttribI4i(1, 0, 0, 0, 0);
                gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 0);
            }),
            ("uniforms", () =>
            {
                gl.Uniform3ui(tally, 1, 2, 3);
                gl.Uniform3uiv(tally, numbers);
                gl.UniformMatrix2x3fv(turned, false, matrix);
                gl.BufferSubData(GL_UNIFORM_BUFFER, 0, texel);
            }),
            ("buffers", () =>
            {
                gl.BindBuffer(GL_COPY_READ_BUFFER, uniforms);
                gl.BindBuffer(GL_COPY_WRITE_BUFFER, uniforms);
                gl.CopyBufferSubData(GL_COPY_READ_BUFFER, GL_COPY_WRITE_BUFFER, 0, 512, 16);
                gl.GetBufferSubData(GL_COPY_READ_BUFFER, 0, memory);
            }),
            ("texels", () =>
            {
                gl.TexSubImage3D(GL_TEXTURE_2D_ARRAY, 0, 0, 0, 1, 2, 2, 1, GL_RGBA, GL_UNSIGNED_BYTE, texel);
                gl.CopyTexSubImage3D(GL_TEXTURE_2D_ARRAY, 0, 0, 0, 1, 0, 0, 2, 2);
                gl.GenerateMipmap(GL_TEXTURE_2D_ARRAY);
            }),
            ("other images, after which the framebuffer has to be looked at again", () =>
            {
                gl.BindTexture(GL_TEXTURE_2D, changing);
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, texel);
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 2, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, texel);
                gl.CheckFramebufferStatus(GL_FRAMEBUFFER);
            }),
            ("drawing", () =>
            {
                gl.BindFramebuffer(GL_FRAMEBUFFER, many);
                gl.DrawBuffers(both);
                gl.ClearBufferfv(GL_COLOR, 1, color);
                gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 2);
                gl.DrawRangeElements(GL_TRIANGLES, 0, 2, 3, GL_UNSIGNED_BYTE, 0);
                gl.InvalidateFramebuffer(GL_FRAMEBUFFER, colors);
                gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
                gl.ReadBuffer(GL_COLOR_ATTACHMENT0 + 1);
                gl.BlitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST);
                gl.BlitFramebuffer(-1, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_LINEAR);
                gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, many);
            }),
            ("queries and transform feedback", () =>
            {
                gl.BeginQuery(GL_ANY_SAMPLES_PASSED, query);
                gl.BeginTransformFeedback(GL_TRIANGLES);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                gl.PauseTransformFeedback();
                gl.ResumeTransformFeedback();
                gl.EndTransformFeedback();
                gl.EndQuery(GL_ANY_SAMPLES_PASSED);
                gl.EndTask();
                gl.GetQueryParameter(query, GL_QUERY_RESULT_AVAILABLE);
            }),
        ]);
        Check.Errors(gl);
    }

    /// <summary>
    /// The driver never has to refuse a call of a page. Tests and debug builds make sure of that after every one.
    /// </summary>
    private static void NoticesTheDriver(WebGLDevice device) => AskDriverAlways(true, () =>
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        var messages = new List<string>();
        gl.ErrorRecorded += messages.Add;
        gl.Finish();
        gl.Flush();
        Check.Equal("", string.Join(" | ", messages), "messages");
        device.Functions.Enable(1);
        gl.Finish();
        Check.Equal($"INVALID_ENUM: Flush: {WebGLContext.DriverReport}", string.Join(" | ", messages), "messages");
        Check.Errors(gl, GL_INVALID_ENUM);

        // The last operation of a turn has no other one after it.
        messages.Clear();
        gl.ClearStencil(0);
        device.Functions.Enable(1);
        turn.Dispose();
        Check.Equal($"INVALID_ENUM: ClearStencil: {WebGLContext.DriverReport}", string.Join(" | ", messages), "messages at the end of a turn");
    });

    private static void GreatestIndex()
    {
        var random = new Random(1);
        var bytes = new byte[1024];
        random.NextBytes(bytes);
        IndexData data = new(restarts: false), dataWithRestarts = new(restarts: true);
        data.Reset(bytes.Length);
        Check.Equal(0L, data.GreatestIn(GL_UNSIGNED_SHORT, 0, 512), "greatest index of new memory");
        data.Write(0, bytes);
        dataWithRestarts.Reset(bytes.Length);
        dataWithRestarts.Copy(data, 0, 0, bytes.Length);
        for (int i = 0; i < 2000; i++)
        {
            (uint type, int size) = random.Next(3) switch { 0 => (GL_UNSIGNED_BYTE, 1), 1 => (GL_UNSIGNED_SHORT, 2), _ => (GL_UNSIGNED_INT, 4) };
            int count = random.Next(1, (1024 / size) + 1);
            int offset = random.Next((1024 - (count * size)) / size + 1) * size;
            ReadOnlySpan<byte> part = bytes.AsSpan(offset, count * size);
            long expected = 0, expectedWithRestarts = -1, restart = (1L << (size * 8)) - 1;
            for (int k = 0; k < count; k++)
            {
                long index = size switch { 1 => part[k], 2 => MemoryMarshal.Cast<byte, ushort>(part)[k], _ => MemoryMarshal.Cast<byte, uint>(part)[k] };
                expected = Math.Max(expected, index);
                if (index != restart)
                    expectedWithRestarts = Math.Max(expectedWithRestarts, index);
            }

            Check.Equal(expected, data.GreatestIn(type, offset, count), $"greatest of {count} indices of {size} bytes at {offset}");

            // In WebGL 2, the greatest number begins a new strip and is no index.
            Check.Equal(expectedWithRestarts, dataWithRestarts.GreatestIn(type, offset, count), $"greatest of {count} indices of {size} bytes at {offset} that are no restarts");
            if (i % 100 != 99)
                continue;

            var change = new byte[random.Next(1, 50)];
            random.NextBytes(change);
            int at = random.Next(1024 - change.Length);
            change.CopyTo(bytes, at);
            data.Write(at, change);
            dataWithRestarts.Write(at, change);
        }
    }
}

/// <summary>Memory of a script that is only an array.</summary>
internal sealed class Memory(byte[] bytes, WebGLElementType type = WebGLElementType.Uint8) : IWebGLClientMemory
{
    public WebGLElementType ElementType => type;

    public long ByteLength => bytes.Length;

    public void CopyTo(long offset, Span<byte> destination) => bytes.AsSpan((int)offset, destination.Length).CopyTo(destination);

    public void CopyFrom(long offset, ReadOnlySpan<byte> source) => source.CopyTo(bytes.AsSpan((int)offset));
}
