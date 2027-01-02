using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>What most tests need to put something into a drawing buffer.</summary>
internal static class Drawing
{
    public const string Vertex = "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 1.0; }";
    public const string Fragment = "precision mediump float; uniform vec4 colour; void main() { gl_FragColor = colour; }";

    /// <summary>A triangle that covers everything.</summary>
    private static readonly float[] s_everything = [-1, -1, 3, -1, -1, 3];

    public static WebGLShader Compile(WebGLContext gl, uint type, string source)
    {
        WebGLShader shader = gl.CreateShader(type)!;
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        return shader;
    }

    public static WebGLProgram Link(WebGLContext gl, string vertex = Vertex, string fragment = Fragment)
    {
        WebGLProgram program = gl.CreateProgram();
        gl.AttachShader(program, Compile(gl, GL_VERTEX_SHADER, vertex));
        gl.AttachShader(program, Compile(gl, GL_FRAGMENT_SHADER, fragment));
        gl.LinkProgram(program);
        Check.That(gl.GetProgramParameter(program, GL_LINK_STATUS).AsBoolean, $"a linked program, and not: {gl.GetProgramInfoLog(program)}");
        return program;
    }

    /// <summary>Puts a program into use, and a triangle that covers everything into a buffer.</summary>
    public static WebGLProgram Prepare(WebGLContext gl, string vertex = Vertex, string fragment = Fragment)
    {
        WebGLProgram program = Link(gl, vertex, fragment);
        gl.UseProgram(program);
        Supply(gl, 0, s_everything);
        return program;
    }

    /// <summary>Makes a list of points the values of an attribute.</summary>
    public static WebGLBuffer Supply(WebGLContext gl, uint index, ReadOnlySpan<float> values, int size = 2)
    {
        WebGLBuffer buffer = gl.CreateBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        gl.BufferData(GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(values), GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(index);
        gl.VertexAttribPointer(index, size, GL_FLOAT, false, 0, 0);
        return buffer;
    }

    public static void SetColor(WebGLContext gl, WebGLProgram program, float red, float green, float blue, float alpha = 1) =>
        gl.Uniform4f(gl.GetUniformLocation(program, "colour"), red, green, blue, alpha);

    /// <summary>Fills a part of the drawing buffer. The rows count from the bottom.</summary>
    public static void Fill(WebGLContext gl, WebGLProgram program, int x, int y, int width, int height, float red, float green, float blue, float alpha = 1)
    {
        SetColor(gl, program, red, green, blue, alpha);
        gl.Viewport(x, y, width, height);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
    }

    /// <summary>
    /// A bit of everything that WebGL 2 adds: blocks, instances, slices, samplers, samples, transform feedback, queries, fences
    /// and copies through buffers. Answers with what has come out. It has to be the same for every context in its first state,
    /// and it leaves nothing like that.
    /// </summary>
    public static string PlayWebGL2(WebGL2Context gl)
    {
        var result = new List<string>();
        WebGLProgram program = gl.CreateProgram();
        gl.AttachShader(program, Compile(gl, GL_VERTEX_SHADER, """
            #version 300 es
            layout(std140) uniform Place { vec2 steps[2]; float size; };
            layout(location = 1) in vec2 corner;
            layout(location = 2) in uint which;
            out vec3 at;
            flat out uint number;
            void main() { gl_Position = vec4(steps[which] + corner * size, 0.5, 1); at = vec3(corner, 0.9); number = which + uint(gl_VertexID); }
            """));
        gl.AttachShader(program, Compile(gl, GL_FRAGMENT_SHADER, """
            #version 300 es
            precision highp float;
            uniform highp sampler3D image;
            in vec3 at;
            layout(location = 0) out vec4 first;
            layout(location = 1) out vec4 second;
            void main() { first = texture(image, at); second = vec4(1) - first; }
            """));
        gl.TransformFeedbackVaryings(program, ["number", "at"], GL_INTERLEAVED_ATTRIBS);
        gl.LinkProgram(program);
        Check.That(gl.GetProgramParameter(program, GL_LINK_STATUS).AsBoolean, $"a linked program, and not: {gl.GetProgramInfoLog(program)}");
        gl.UseProgram(program);
        gl.UniformBlockBinding(program, gl.GetUniformBlockIndex(program, "Place"), 3);
        gl.BindBufferBase(GL_UNIFORM_BUFFER, 3, gl.CreateBuffer());
        gl.BufferData(GL_UNIFORM_BUFFER, MemoryMarshal.AsBytes<float>([-1, -1, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0]), GL_STATIC_DRAW);

        gl.BindVertexArray(gl.CreateVertexArray());
        Supply(gl, 1, [0, 0, 1, 0, 0, 1, 1, 1]);
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ARRAY_BUFFER, [0, 1], GL_STATIC_DRAW);
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribIPointer(2, 1, GL_UNSIGNED_BYTE, 0, 0);
        gl.VertexAttribDivisor(2, 1);

        // Two slices, and a sampler that takes the second one
        gl.ActiveTexture(GL_TEXTURE0);
        gl.BindTexture(GL_TEXTURE_3D, gl.CreateTexture());
        gl.TexStorage3D(GL_TEXTURE_3D, 1, GL_RGBA8, 2, 1, 2);
        gl.TexSubImage3D(GL_TEXTURE_3D, 0, 0, 0, 1, 2, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, [255, 0, 0, 255, 0, 0, 255, 255]);
        WebGLSampler sampler = gl.CreateSampler();
        gl.SamplerParameteri(sampler, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
        gl.SamplerParameteri(sampler, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
        gl.BindSampler(0, sampler);

        WebGLFramebuffer many = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, many);
        for (uint i = 0; i < 2; i++)
        {
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, 4, GL_RGBA8, 8, 8);
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0 + i, GL_RENDERBUFFER, renderbuffer);
        }

        gl.DrawBuffers([GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT0 + 1]);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, gl.CreateTransformFeedback());
        gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, gl.CreateBuffer());
        gl.BufferData(GL_TRANSFORM_FEEDBACK_BUFFER, 12 * 16, GL_DYNAMIC_READ);
        WebGLQuery written = gl.CreateQuery(), passed = gl.CreateQuery();
        gl.BeginQuery(GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, written);
        gl.BeginQuery(GL_ANY_SAMPLES_PASSED, passed);
        gl.BeginTransformFeedback(GL_TRIANGLES);
        gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 2);
        gl.EndTransformFeedback();
        gl.DrawArraysInstanced(GL_TRIANGLE_STRIP, 0, 4, 2);
        gl.EndQuery(GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN);
        gl.EndQuery(GL_ANY_SAMPLES_PASSED);
        WebGLSync fence = gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)!;
        var captured = new byte[6 * 16];
        gl.GetBufferSubData(GL_TRANSFORM_FEEDBACK_BUFFER, 0, new Memory(captured));
        result.Add(string.Join(' ', MemoryMarshal.Cast<byte, uint>(captured).ToArray().Chunk(4).Select(vertex => vertex[0])));

        // Both colours into the drawing buffer, one beside the other, and from there through a buffer
        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
        WebGLFramebuffer single = gl.CreateFramebuffer();
        for (uint i = 0; i < 2; i++)
        {
            gl.BindFramebuffer(GL_READ_FRAMEBUFFER, many);
            gl.ReadBuffer(GL_COLOR_ATTACHMENT0 + i);
            gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, single);
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, 8, 8);
            gl.FramebufferRenderbuffer(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, renderbuffer);
            gl.BlitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            gl.BindFramebuffer(GL_READ_FRAMEBUFFER, single);
            gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
            gl.BlitFramebuffer(0, 0, 8, 8, (int)i * 4, 0, ((int)i * 4) + 4, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        }

        gl.BindFramebuffer(GL_READ_FRAMEBUFFER, null);
        gl.BindBuffer(GL_PIXEL_PACK_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_PIXEL_PACK_BUFFER, 8 * 8 * 4, GL_STREAM_READ);
        gl.ReadPixels(0, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, 0L);
        var pixels = new byte[8 * 8 * 4];
        gl.GetBufferSubData(GL_PIXEL_PACK_BUFFER, 0, new Memory(pixels));
        result.Add(string.Join('/', pixels.Chunk(32).Select(row => string.Concat(row.Chunk(4).Select(pixel => $"{pixel[0] >> 7}{pixel[1] >> 7}{pixel[2] >> 7} ")))));

        // A texture without an image is black.
        WebGLProgram painter = Link(gl, "#version 300 es\nvoid main() { gl_Position = vec4(gl_VertexID == 1 ? 3 : -1, gl_VertexID == 2 ? 3 : -1, 0, 1); }",
            "#version 300 es\nprecision mediump float; uniform sampler2D none; out vec4 o; void main() { o = texture(none, vec2(0.5)) + vec4(0, 1, 0, 0); }");
        gl.UseProgram(painter);
        gl.Uniform1i(gl.GetUniformLocation(painter, "none"), 7);
        gl.BindVertexArray(null);
        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        gl.BindBuffer(GL_PIXEL_PACK_BUFFER, null);
        result.Add(Pixel(gl, 1, 1));
        gl.UseProgram(program);
        gl.Finish();
        gl.EndTask();
        result.Add($"{gl.GetQueryParameter(written, GL_QUERY_RESULT)} {gl.GetQueryParameter(passed, GL_QUERY_RESULT)} {gl.GetSyncParameter(fence, GL_SYNC_STATUS)}");
        Check.Errors(gl);

        // And now everything that could get in the way of whoever comes next
        foreach (uint name in new[]
        {
            GL_UNPACK_ROW_LENGTH, GL_UNPACK_IMAGE_HEIGHT, GL_UNPACK_SKIP_ROWS, GL_UNPACK_SKIP_PIXELS, GL_UNPACK_SKIP_IMAGES, GL_PACK_ROW_LENGTH, GL_PACK_SKIP_ROWS, GL_PACK_SKIP_PIXELS,
        })
        {
            gl.PixelStorei(name, 9);
        }

        foreach (uint capability in new[] { GL_RASTERIZER_DISCARD, GL_SCISSOR_TEST, GL_STENCIL_TEST, GL_DEPTH_TEST, GL_CULL_FACE, GL_BLEND })
            gl.Enable(capability);
        gl.ColorMask(false, true, false, true);
        gl.DrawBuffers([GL_NONE]);
        gl.ReadBuffer(GL_NONE);
        gl.BindFramebuffer(GL_FRAMEBUFFER, many);
        gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, gl.CreateBuffer());
        gl.BeginQuery(GL_ANY_SAMPLES_PASSED_CONSERVATIVE, gl.CreateQuery());
        gl.BeginTransformFeedback(GL_POINTS);
        gl.PauseTransformFeedback();
        gl.VertexAttribI4i(3, 1, 2, 3, 4);
        Check.Errors(gl);
        return string.Join(" | ", result);
    }

    /// <summary>
    /// Lets the core ask the driver after every operation whether it had to refuse something, or not. Debug builds always
    /// ask, and an assertion ends the process if there is an answer. Here, it is the test that looks for it.
    /// </summary>
    public static void AskDriverAlways(bool asks, Action body)
    {
        bool before = WebGLContext.AsksDriverAlways;
        TraceListener[] listeners = [.. Trace.Listeners.Cast<TraceListener>()];
        WebGLContext.AsksDriverAlways = asks;
        Trace.Listeners.Clear();
        try
        {
            body();
        }
        finally
        {
            WebGLContext.AsksDriverAlways = before;
            Trace.Listeners.AddRange(listeners);
        }
    }

    /// <summary>One pixel, such as <c>255,0,0,255</c>. The rows count from the bottom.</summary>
    public static string Pixel(WebGLContext gl, int x, int y)
    {
        Span<byte> pixel = stackalloc byte[4];
        gl.ReadPixels(x, y, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, pixel);
        return $"{pixel[0]},{pixel[1]},{pixel[2]},{pixel[3]}";
    }
}
