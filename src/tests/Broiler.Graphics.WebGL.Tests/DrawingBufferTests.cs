using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Tests.Shared;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>The buffer that a page draws into, and the copy that a host takes of it (roadmap M2-4).</summary>
internal static class DrawingBufferTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "buffer: a picture comes out the right way up", RightWayUp);
        WebGLDevices.Add(tests, "buffer: the copy has straight alpha", StraightAlpha);
        WebGLDevices.Add(tests, "buffer: without alpha everything is opaque", Opaque);
        WebGLDevices.Add(tests, "buffer: a new size empties it and changes nothing else", Resizing);
        WebGLDevices.Add(tests, "buffer: impossible sizes", ImpossibleSizes);
        WebGLDevices.Add(tests, "buffer: no larger than the viewport can be", SmallViewport);
        WebGLDevices.Add(tests, "buffer: no memory for one", NoMemory);
        WebGLDevices.Add(tests, "buffer: depth and stencil are there if the page wants them", DepthAndStencil);
    }

    /// <summary>
    /// Every corner has a colour of its own, and the sides have different lengths. No turned or mirrored
    /// picture looks the same.
    /// </summary>
    private static void RightWayUp(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(7, 5);
        using (WebGLTurn.Enter())
        {
            WebGLProgram program = Prepare(gl);
            Fill(gl, program, 0, 0, 3, 2, 1, 0, 0);
            Fill(gl, program, 6, 0, 1, 1, 0, 1, 0);
            Fill(gl, program, 0, 4, 2, 1, 0, 0, 1);
            Fill(gl, program, 5, 3, 2, 2, 1, 1, 0);
            Check.Errors(gl);
        }

        // OpenGL counts rows from the bottom, and a bitmap from the top.
        string[] expected =
        [
            "BB...YY",
            ".....YY",
            ".......",
            "RRR....",
            "RRR...G",
        ];
        using BBitmap picture = gl.CopyDrawingBuffer();
        string[] actual = [.. Enumerable.Range(0, 5).Select(y => string.Concat(Enumerable.Range(0, 7).Select(x => Letter(picture.GetPixel(x, y)))))];
        Check.Equal(string.Join('\n', expected), string.Join('\n', actual), "picture");

        static char Letter(BColor color) => (color.R, color.G, color.B, color.A) switch
        {
            (255, 0, 0, 255) => 'R',
            (0, 255, 0, 255) => 'G',
            (0, 0, 255, 255) => 'B',
            (255, 255, 0, 255) => 'Y',
            (0, 0, 0, 0) => '.',
            _ => '?',
        };
    }

    /// <summary>The colours and what comes of them are those of Chromium, which draws the canvas onto another.</summary>
    private static void StraightAlpha(WebGLDevice device)
    {
        (float[] Color, string Premultiplied, string Straight)[] cases =
        [
            ([1, 0.2f, 0.4f, 1], "255,51,102,255", "255,51,102,255"),
            ([64 / 255f, 128 / 255f, 0, 128 / 255f], "128,255,0,128", "64,128,0,128"),

            // Brighter than its alpha allows.
            ([1, 26 / 255f, 0, 128 / 255f], "255,52,0,128", "255,26,0,128"),
            ([1 / 255f, 1 / 255f, 0, 3 / 255f], "85,85,0,3", "1,1,0,3"),
            ([1, 1, 1, 0], "0,0,0,0", "255,255,255,0"),
        ];
        foreach (bool isPremultiplied in new[] { true, false })
        {
            using WebGLContext gl = device.CreateContext(2, 1, new WebGLContextAttributes { PremultipliedAlpha = isPremultiplied });
            foreach ((float[] color, string premultiplied, string straight) in cases)
            {
                using (WebGLTurn.Enter())
                {
                    gl.ClearColor(color[0], color[1], color[2], color[3]);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    Check.Equal(straight, Pixel(gl, 0, 0), "what a page reads");
                }

                using BBitmap picture = gl.CopyDrawingBuffer();
                BColor copied = picture.GetPixel(1, 0);
                Check.Equal(isPremultiplied ? premultiplied : straight, $"{copied.R},{copied.G},{copied.B},{copied.A}", "what a host copies");
            }
        }
    }

    private static void Opaque(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(2, 2, new WebGLContextAttributes { Alpha = false });
        using (WebGLTurn.Enter())
        {
            Check.Equal("0,0,0,255", Pixel(gl, 0, 0), "empty buffer");
            gl.ClearColor(0.2f, 0.4f, 0.6f, 0.4f);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            Check.Equal("51,102,153,255", Pixel(gl, 1, 1), "cleared buffer");
        }

        using BBitmap picture = gl.CopyDrawingBuffer();
        Check.Equal(new BColor(51, 102, 153, 255), picture.GetPixel(0, 0), "copy");
    }

    private static void Resizing(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(8, 8);
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl);
        gl.ClearColor(1, 0, 0, 1);
        gl.Viewport(1, 1, 3, 3);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.Resize(8, 8);
        Check.Equal("255,0,0,255", Pixel(gl, 7, 7), "pixel after the same size");

        gl.Clear(1);
        gl.Resize(11, 6);
        Check.Equal((11, 6), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size");
        Check.Errors(gl, GL_INVALID_VALUE);
        Check.Equal("0,0,0,0 0,0,0,0", $"{Pixel(gl, 0, 0)} {Pixel(gl, 10, 5)}", "pixels after a new size");
        SetColor(gl, program, 0, 0, 1);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,0,0 0,0,255,255 0,0,255,255 0,0,0,0", $"{Pixel(gl, 0, 0)} {Pixel(gl, 1, 1)} {Pixel(gl, 3, 3)} {Pixel(gl, 4, 4)}", "pixels of a triangle");
        gl.Clear(GL_COLOR_BUFFER_BIT);
        Check.Equal("255,0,0,255", Pixel(gl, 10, 5), "pixel after clearing");

        // One side alone is a new size, too.
        gl.Resize(11, 7);
        Check.Equal((11, 7), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size");
        gl.Resize(12, 7);
        Check.Equal((12, 7), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size");
        Check.Equal("0,0,0,0", Pixel(gl, 11, 6), "pixel after a new width");
        Check.Errors(gl);
    }

    private static void ImpossibleSizes(WebGLDevice device)
    {
        foreach ((int width, int height, int gotWidth, int gotHeight) in new[] { (0, 0, 1, 1), (0, 5, 1, 5), (5, 0, 5, 1) })
        {
            using WebGLContext small = device.CreateContext(width, height);
            Check.Equal((gotWidth, gotHeight), (small.DrawingBufferWidth, small.DrawingBufferHeight), $"size for {width}x{height}");
        }

        int longest = device.Limits.DrawingBufferSide;
        using WebGLContext gl = device.CreateContext(longest + 32, 2);
        Check.Equal((longest, 2), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size of a buffer that is too wide");
        gl.Resize(2, int.MaxValue);
        Check.Equal((2, longest), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size of a buffer that is too high");
        gl.Resize(0, 0);
        Check.Equal((1, 1), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size of a buffer without a size");
        Check.Throws<ArgumentOutOfRangeException>(() => gl.Resize(-1, 1));
        Check.Throws<ArgumentOutOfRangeException>(() => gl.Resize(1, -1));
        Check.Throws<ArgumentOutOfRangeException>(() => device.CreateContext(-1, 1));
        Check.Throws<ArgumentOutOfRangeException>(() => device.CreateContext(1, -1));
    }

    /// <summary>A page has to be able to draw into all of its buffer, so the viewport counts as well.</summary>
    private static void SmallViewport(WebGLDevice real)
    {
        var driver = new StandInDriver(real.Driver) { ViewportHeight = 100 };
        Check.That(WebGLDevice.TryCreate(WebGLDevices.Options(WebGLNativeApi.Automatic), driver.Open, out WebGLDevice? device, out string diagnostic), $"a device, and not: {diagnostic}");
        using (device)
        using (WebGLContext gl = device!.CreateContext(200, 300))
            Check.Equal((100, 100), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size");
    }

    private static void NoMemory(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            driver.IsOutOfMemory = true;
            Check.That(!device.TryCreateContext(new WebGLContextAttributes(), 30, 20, out _, out string diagnostic), "no context");
            Check.Equal("There is not enough memory for a drawing buffer of 30x20 pixels.", diagnostic, "diagnostic");

            // A context without a drawing buffer is of no use to anybody.
            var messages = new List<string>();
            gl.ErrorRecorded += messages.Add;
            gl.Resize(40, 20);
            Check.That(gl.IsContextLost, "a lost context");
            Check.Equal("CONTEXT_LOST_WEBGL: WebGL: There is not enough memory for a drawing buffer of 40x20 pixels.", string.Join(" | ", messages), "messages");
            driver.IsOutOfMemory = false;
        }

        Check.Equal(0, driver.Contexts, "contexts left");
    }

    /// <summary>
    /// No operation of a page uses these buffers yet, except for clearing them. So the test talks to the
    /// driver behind the context's back.
    /// </summary>
    private static void DepthAndStencil(WebGLDevice device)
    {
        GlesFunctions driver = device.Functions;
        foreach (bool depth in new[] { true, false })
        {
            foreach (bool stencil in new[] { true, false })
            {
                using WebGLContext gl = device.CreateContext(4, 4, new WebGLContextAttributes { Depth = depth, Stencil = stencil });
                using WebGLTurn turn = WebGLTurn.Enter();
                for (int round = 0; round < 2; round++)
                {
                    // The nearer triangle is drawn first. If there is a depth buffer, the other one cannot
                    // cover it.
                    WebGLProgram program = Prepare(gl, "attribute vec4 position; uniform vec4 place; void main() { gl_Position = position + place; }");
                    WebGLUniformLocation place = gl.GetUniformLocation(program, "place")!;
                    driver.Enable(GL_DEPTH_TEST);
                    SetColor(gl, program, 1, 0, 0);
                    gl.Uniform4f(place, 0, 0, -0.5f, 0);
                    gl.DrawArrays(GL_TRIANGLES, 0, 3);
                    SetColor(gl, program, 0, 0, 1);
                    gl.Uniform4f(place, 0, 0, 0.5f, 0);
                    gl.DrawArrays(GL_TRIANGLES, 0, 3);
                    Check.Equal(depth ? "255,0,0,255" : "0,0,255,255", Pixel(gl, 2, 2), $"pixel with depth {depth} and stencil {stencil}");
                    driver.Disable(GL_DEPTH_TEST);

                    // The first triangle counts up, and the second one needs a zero.
                    driver.Enable(GL_STENCIL_TEST);
                    driver.StencilFunc(GL_EQUAL, 0, 0xFF);
                    driver.StencilOp(GL_KEEP, GL_KEEP, GL_INCR);
                    SetColor(gl, program, 0, 1, 0);
                    gl.DrawArrays(GL_TRIANGLES, 0, 3);
                    SetColor(gl, program, 1, 1, 1);
                    gl.DrawArrays(GL_TRIANGLES, 0, 3);
                    Check.Equal(stencil ? "0,255,0,255" : "255,255,255,255", Pixel(gl, 2, 2), $"pixel with depth {depth} and stencil {stencil}");
                    driver.Disable(GL_STENCIL_TEST);
                    Check.Errors(gl);

                    // A new size starts afresh.
                    gl.Resize(5, 5);
                }
            }
        }
    }
}
