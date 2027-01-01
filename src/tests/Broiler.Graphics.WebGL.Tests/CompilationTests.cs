using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>Shaders that compile while the page goes on (roadmap M8-11, <c>KHR_parallel_shader_compile</c>).</summary>
internal static class CompilationTests
{
    private const uint CompletionStatus = 0x91B1;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "compilation: a page can go on while a large shader compiles", GoesOn);
        WebGLDevices.Add(tests, "compilation: many programs at once do not get mixed up", ManyAtOnce);
        WebGLDevices.Add(tests, "compilation: a link keeps to what the page had at that time", KeepsToItsTime);
        WebGLDevices.Add(tests, "compilation: what nobody needs any more goes", NothingIsLeft);
    }

    /// <summary>
    /// Whether the driver works on threads of its own is up to the driver, but the front end does. So the first answer is no,
    /// and it comes at once.
    /// </summary>
    private static void GoesOn(WebGLDevice device)
    {
        foreach (bool isWebGL2 in new[] { false, true })
        {
            using WebGLContext gl = isWebGL2 ? device.CreateWebGL2Context() : device.CreateContext();
            using WebGLTurn turn = WebGLTurn.Enter();
            WebGLProgram program = Link(gl);
            WebGLShader shader = Compile(gl, GL_VERTEX_SHADER, "this is no shader");
            gl.GetProgramParameter(program, CompletionStatus);
            gl.GetShaderParameter(shader, CompletionStatus);
            Check.Errors(gl, GL_INVALID_ENUM);
            Check.That(gl.GetExtension("KHR_parallel_shader_compile") is not null, "the extension");
            Check.That(gl.GetProgramParameter(program, CompletionStatus).AsBoolean && gl.GetProgramParameter(gl.CreateProgram(), CompletionStatus).AsBoolean &&
                gl.GetShaderParameter(gl.CreateShader(GL_VERTEX_SHADER)!, CompletionStatus).AsBoolean, "nothing to wait for if there is nothing to do");

            string body = string.Concat(Enumerable.Repeat("if (true) { result += vec4(0.0000001); }\n", 10_000));
            WebGLShader vertex = Compile(gl, GL_VERTEX_SHADER, $"attribute vec4 position; void main() {{ vec4 result = position;\n{body} gl_Position = vec4(result.xy, 0, 1); }}");
            WebGLShader fragment = Compile(gl, GL_FRAGMENT_SHADER, $"precision highp float; void main() {{ vec4 result = vec4(0, 1, 0, 1);\n{body} gl_FragColor = result; }}");
            program = gl.CreateProgram();
            gl.AttachShader(program, vertex);
            gl.AttachShader(program, fragment);
            gl.LinkProgram(program);
            var watch = Stopwatch.StartNew();
            bool wasDone = gl.GetProgramParameter(program, CompletionStatus).AsBoolean;
            double question = watch.Elapsed.TotalMilliseconds;
            if (Environment.ProcessorCount > 2)
                Check.That(!wasDone, "a program that is not done yet");
            while (!gl.GetProgramParameter(program, CompletionStatus).AsBoolean)
                Thread.Sleep(1);
            Check.That(gl.GetShaderParameter(vertex, CompletionStatus).AsBoolean && gl.GetShaderParameter(fragment, CompletionStatus).AsBoolean, "no program without its shaders");
            Check.That(question < watch.Elapsed.TotalMilliseconds / 2, $"a question that does not wait, and not {question} of {watch.Elapsed.TotalMilliseconds} ms");
            Check.That(gl.GetProgramParameter(program, GL_LINK_STATUS).AsBoolean, $"a program, and not: {gl.GetProgramInfoLog(program)}");
            gl.UseProgram(program);
            Supply(gl, 0, [-1, -1, 3, -1, -1, 3]);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,255,0,255", Pixel(gl, 4, 4), "pixel");
            Check.Errors(gl);

            // Nobody is to wait for a lost context.
            gl.CompileShader(vertex);
            gl.LinkProgram(program);
            gl.GetExtension("WEBGL_lose_context");
            gl.LoseContext();
            Check.That(gl.GetProgramParameter(program, CompletionStatus).AsBoolean && gl.GetShaderParameter(vertex, CompletionStatus).AsBoolean, "that a lost context has nothing to do");
        }
    }

    /// <summary>More programs than there are threads, and some with mistakes among them. Each has its own result.</summary>
    private static void ManyAtOnce(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        Supply(gl, 0, [-1, -1, 3, -1, -1, 3]);
        var programs = new List<WebGLProgram>();
        for (int i = 0; i < 120; i++)
        {
            string green = (i / 255.0).ToString("0.0000", CultureInfo.InvariantCulture);
            WebGLProgram program = gl.CreateProgram();
            gl.AttachShader(program, Compile(gl, GL_VERTEX_SHADER, Vertex));
            gl.AttachShader(program, Compile(gl, GL_FRAGMENT_SHADER, $"precision mediump float; void main() {{ gl_FragColor = vec4(1, {(i % 10 == 9 ? $"nothing{i}" : green)}, 0, 1); }}"));
            gl.LinkProgram(program);
            programs.Add(program);
        }

        for (int i = programs.Count - 1; i >= 0; i--)
        {
            bool isGood = i % 10 != 9;
            Check.Equal(isGood, gl.GetProgramParameter(programs[i], GL_LINK_STATUS).AsBoolean, $"whether program {i} is linked");
            if (!isGood)
            {
                Check.Contains($"nothing{i}", gl.GetShaderInfoLog(gl.GetAttachedShaders(programs[i])![1])!);
                Check.Contains("the fragment shader has errors of its own", gl.GetProgramInfoLog(programs[i])!);
                continue;
            }

            gl.UseProgram(programs[i]);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal($"255,{i},0,255", Pixel(gl, 4, 4), $"pixel of program {i}");
        }

        Check.Errors(gl);
    }

    private static void KeepsToItsTime(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = gl.CreateProgram();
        WebGLShader vertex = Compile(gl, GL_VERTEX_SHADER, "#version 300 es\nin vec4 a, b; out float first, second; void main() { first = a.x; second = b.x; gl_Position = a + b; }");
        WebGLShader fragment = Compile(gl, GL_FRAGMENT_SHADER, "#version 300 es\nprecision mediump float; uniform vec4 old; out vec4 colour; void main() { colour = old; }");
        gl.AttachShader(program, vertex);
        gl.AttachShader(program, fragment);
        gl.BindAttribLocation(program, 3, "a");
        gl.TransformFeedbackVaryings(program, ["first"], GL_INTERLEAVED_ATTRIBS);
        gl.LinkProgram(program);

        // All of this counts for the next link.
        gl.BindAttribLocation(program, 5, "a");
        gl.TransformFeedbackVaryings(program, ["first", "second"], GL_SEPARATE_ATTRIBS);
        gl.ShaderSource(fragment, "#version 300 es\nprecision mediump float; uniform vec4 young; out vec4 colour; void main() { colour = young; }");
        gl.CompileShader(fragment);
        gl.DetachShader(program, vertex);
        Check.Equal((3, "old", 1.0), (gl.GetAttribLocation(program, "a"), gl.GetActiveUniform(program, 0)!.Name, gl.GetProgramParameter(program, GL_TRANSFORM_FEEDBACK_VARYINGS).AsNumber), "what the first link has made");

        gl.AttachShader(program, vertex);
        gl.LinkProgram(program);
        gl.DeleteShader(vertex);
        gl.DeleteShader(fragment);
        Check.Equal((5, "young", 2.0), (gl.GetAttribLocation(program, "a"), gl.GetActiveUniform(program, 0)!.Name, gl.GetProgramParameter(program, GL_TRANSFORM_FEEDBACK_VARYINGS).AsNumber), "what the second link has made");

        // A program in use changes at once, and a link that fails leaves nothing to draw with.
        gl.UseProgram(program);
        gl.DetachShader(program, fragment);
        gl.LinkProgram(program);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Errors(gl, GL_INVALID_OPERATION);
        Check.Contains("The program has no fragment shader.", gl.GetProgramInfoLog(program)!);
    }

    /// <summary>A page can link again or delete a program before anybody has looked at the result.</summary>
    private static void NothingIsLeft(WebGLDevice real)
    {
        StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            WebGLProgram kept;
            using (WebGLTurn.Enter())
            {
                kept = Link(gl);
                for (int i = 0; i < 20; i++)
                {
                    WebGLProgram program = gl.CreateProgram();
                    gl.AttachShader(program, Compile(gl, GL_VERTEX_SHADER, Vertex));
                    gl.AttachShader(program, Compile(gl, GL_FRAGMENT_SHADER, Fragment));
                    gl.LinkProgram(program);
                    if (i % 2 == 0)
                        gl.LinkProgram(program);

                    // By the time of the question, the driver may have some of the others.
                    if (i % 5 == 0)
                        gl.GetProgramParameter(kept, GL_LINK_STATUS);
                    Thread.Sleep(i % 3);
                    gl.DeleteProgram(program);
                }

                Check.Errors(gl);
            }

            // The next turn gives the driver what has waited.
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.Finish();
            string left = string.Join(' ', Enumerable.Range(1, 300).Select(name => (uint)name).Where(name => device.Functions.IsShader(name) || device.Functions.IsProgram(name)));
            Check.Equal($"{kept.Linked!.Name}", left, "programs and shaders that are left");
        }
    }
}
