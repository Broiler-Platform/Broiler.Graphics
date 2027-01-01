using System;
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
