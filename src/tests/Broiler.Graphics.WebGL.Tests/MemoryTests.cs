using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// Memory that the driver hands out may still hold what another program had there, and none of that may reach a page
/// (roadmap M3-4, M3-6 and M3-7). Mesa clears most of it by itself, so a driver stands in that does the opposite.
/// </summary>
internal static class MemoryTests
{
    private static readonly WebGLDeviceOptions s_options = new() { ShaderTrust = WebGLShaderTrust.HostAuthored };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "memory: a new drawing buffer is empty", device => WithDirt(device, NewDrawingBuffer));
        WebGLDevices.Add(tests, "memory: a new buffer is full of zeros", device => WithDirt(device, NewBuffer));
        WebGLDevices.Add(tests, "memory: a new texture is empty, whatever its format", device => WithDirt(device, NewTexture));
        WebGLDevices.Add(tests, "memory: a large texture is empty everywhere", device => WithDirt(device, LargeTexture));
        WebGLDevices.Add(tests, "memory: a large depth texture starts with the greatest depth everywhere", device => WithDirt(device, LargeDepthTexture));
        WebGLDevices.Add(tests, "memory: a new renderbuffer is empty", device => WithDirt(device, NewRenderbuffer));
        WebGLDevices.Add(tests, "memory: what a copy leaves out is empty", device => WithDirt(device, CopyFromOutside));
        WebGLDevices.Add(tests, "memory: part of a buffer, in several steps", PartInSteps);
        WebGLDevices.Add(tests, "memory: indices of a large buffer, in several steps", IndicesInSteps);
        WebGLDevices.Add(tests, "memory: shaders do not stay in the driver", NoShadersLeft);
    }

    private static void WithDirt(WebGLDevice real, Action<WebGLDevice> test)
    {
        // Contexts need buffers from the beginning, so the driver has to be like that before there is a device.
        var driver = new StandInDriver(real.Driver) { LeavesDirt = true };
        Check.That(WebGLDevice.TryCreate(s_options with { NativeApi = real.IsDesktop ? WebGLNativeApi.DesktopOpenGL : WebGLNativeApi.OpenGLES }, driver.Open, out WebGLDevice? device, out string diagnostic), diagnostic);
        using (device)
            test(device!);
    }

    private static void NewDrawingBuffer(WebGLDevice device)
    {
        foreach (bool isSmooth in new[] { false, true })
        {
            using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = isSmooth, Stencil = true });
            using WebGLTurn turn = WebGLTurn.Enter();
            CheckAllValues(gl);
            gl.Resize(9, 7);
            CheckAllValues(gl);
        }

        // Colour 0, depth 1 and stencil 0
        static void CheckAllValues(WebGLContext gl)
        {
            Check.Equal("0,0,0,0", Pixel(gl, 5, 5), "colour");
            WebGLProgram program = Prepare(gl);
            gl.Enable(GL_DEPTH_TEST);
            gl.DepthRange(0.9f, 0.9f);
            Fill(gl, program, 0, 0, 9, 9, 1, 0, 0);
            Check.Equal("255,0,0,255", Pixel(gl, 5, 5), "what is in front of depth 1");
            gl.Disable(GL_DEPTH_TEST);
            gl.Enable(GL_STENCIL_TEST);
            gl.StencilFunc(GL_EQUAL, 0, 0xFF);
            Fill(gl, program, 0, 0, 9, 9, 0, 1, 0);
            Check.Equal("0,255,0,255", Pixel(gl, 5, 5), "what is drawn at stencil 0");
            gl.Disable(GL_STENCIL_TEST);
            Check.Errors(gl);
        }
    }

    private static void NewBuffer(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl, "attribute vec4 position; attribute vec4 tint; varying vec4 colour; void main() { gl_Position = position; colour = tint; }",
            "precision mediump float; varying vec4 colour; void main() { gl_FragColor = colour; }");
        uint tint = (uint)gl.GetAttribLocation(program, "tint");
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.EnableVertexAttribArray(tint);
        gl.ClearColor(1, 1, 1, 1);

        // Large ones are cleared in steps of 1 MiB.
        foreach (int size in new[] { 12, 1 << 20, (3 << 20) + 12 })
        {
            gl.BufferData(GL_ARRAY_BUFFER, size, GL_STATIC_DRAW);
            foreach (int offset in new[] { 0, (1 << 20) - 12, (1 << 20) - 4, 1 << 20, (2 << 20) + 500, size - 12 }.Where(offset => offset <= size - 12))
            {
                gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.VertexAttribPointer(tint, 4, GL_UNSIGNED_BYTE, true, 0, offset);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                Check.Equal("0,0,0,0", Pixel(gl, 1, 1), $"colour out of new memory at {offset} of {size} bytes");
                Check.Errors(gl);
            }
        }
    }

    private static void NewTexture(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        Prepare(gl, Vertex, "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, vec2(0.9)); }");
        foreach (ImageFormat format in ImageFormat.All(isWebGL2: false).Where(format => !format.IsCompressed))
        {
            uint type = format.Layouts[0].Type;
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            gl.TexImage2D(GL_TEXTURE_2D, 0, format.Name, 5, 3, 0, format.Name, type);
            gl.ClearColor(1, 0, 1, 0);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            string expected = format.IsDepth ? "255,255,255,255" : format.Name is GL_LUMINANCE or GL_RGB ? "0,0,0,255" : "0,0,0,0";
            Check.Equal(expected, Pixel(gl, 4, 4), $"pixel with format 0x{format.Name:X} and type 0x{type:X}");
            Check.Errors(gl);
        }
    }

    /// <summary>The layer has 1 MiB of zeros, so it needs several steps for these.</summary>
    private static void LargeTexture(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        foreach ((int width, int height) in new[] { (1024, 1024), (1023, 700), (1, 3000), (4000, 1), (2048, 129) })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, texture);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, width, height, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            var pixels = new byte[width * height * 4];
            pixels.AsSpan().Fill(1);
            gl.ReadPixels(0, 0, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
            Check.That(!pixels.AsSpan().ContainsAnyExcept((byte)0), $"{width}x{height} empty texels");
            Check.Errors(gl);
        }
    }

    private static void LargeDepthTexture(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(1, 1024);
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("WEBGL_depth_texture");
        Prepare(gl, Vertex, "precision highp float; uniform sampler2D image; void main() { gl_FragColor = vec4(texture2D(image, vec2(0.999, gl_FragCoord.y / 1024.0)).r); }");
        foreach ((uint format, uint type) in new[] { (GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT), (GL_DEPTH_COMPONENT, GL_UNSIGNED_INT), (GL_DEPTH_STENCIL, GL_UNSIGNED_INT_24_8) })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, texture);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);

            // An odd number of texels in a row, so that the steps do not end with a multiple of 4 bytes.
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            gl.TexImage2D(GL_TEXTURE_2D, 0, format, 1023, 1024, 0, format, type);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            var pixels = new byte[4096];
            gl.ReadPixels(0, 0, 1, 1024, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
            Check.That(!pixels.AsSpan().ContainsAnyExcept((byte)255), $"depth 1 in every row with type 0x{type:X}");
            Check.Errors(gl);
            if (format == GL_DEPTH_STENCIL)
                CheckStencil(gl, texture);
        }

        // It is 0 everywhere, so nothing is drawn where it is 1 or more.
        static void CheckStencil(WebGLContext gl, WebGLTexture texture)
        {
            WebGLTexture colors = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, colors);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1023, 1024, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, colors, 0);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_STENCIL_ATTACHMENT, GL_TEXTURE_2D, texture, 0);
            SetColor(gl, Prepare(gl), 1, 1, 1);
            gl.Enable(GL_STENCIL_TEST);
            gl.StencilFunc(GL_EQUAL, 0, 0xFF);
            gl.Viewport(0, 0, 1023, 1024);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("255,255,255,255 255,255,255,255", $"{Pixel(gl, 0, 0)} {Pixel(gl, 1022, 1023)}", "what is drawn at stencil 0");
            Check.Errors(gl);
        }
    }

    private static void NewRenderbuffer(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl);
        gl.Scissor(0, 0, 1, 1);
        foreach ((uint format, bool isMasked) in new[] { GL_RGBA4, GL_RGB565, GL_RGB5_A1, GL_DEPTH_COMPONENT16, GL_STENCIL_INDEX8, GL_DEPTH_STENCIL }.SelectMany(format => new[] { (format, false), (format, true) }))
        {
            // What the page has set is for its own draws, and not for this.
            if (isMasked)
            {
                gl.ColorMask(false, false, false, false);
                gl.DepthMask(false);
                gl.StencilMask(0);
                gl.Enable(GL_SCISSOR_TEST);
            }

            uint place = format switch { GL_DEPTH_COMPONENT16 => GL_DEPTH_ATTACHMENT, GL_STENCIL_INDEX8 => GL_STENCIL_ATTACHMENT, GL_DEPTH_STENCIL => GL_DEPTH_STENCIL_ATTACHMENT, _ => GL_COLOR_ATTACHMENT0 };
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            if (place != GL_COLOR_ATTACHMENT0)
                Attach(GL_RGBA4, GL_COLOR_ATTACHMENT0);
            Attach(format, place);
            gl.ColorMask(true, true, true, true);
            gl.DepthMask(true);
            gl.StencilMask(uint.MaxValue);
            gl.Disable(GL_SCISSOR_TEST);
            Check.Equal(GL_FRAMEBUFFER_COMPLETE, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"status with format 0x{format:X}");
            Check.Equal(format == GL_RGB565 ? "0,0,0,255" : "0,0,0,0", Pixel(gl, 3, 3), $"colour with format 0x{format:X}");
            gl.Enable(GL_DEPTH_TEST);
            gl.Enable(GL_STENCIL_TEST);
            gl.StencilFunc(GL_EQUAL, 0, 0xFF);
            gl.DepthRange(0.9f, 0.9f);
            Fill(gl, program, 0, 0, 8, 8, 1, 1, 1);
            Check.Equal("255,255,255,255", Pixel(gl, 3, 3), $"what is drawn at depth 0.9 and stencil 0 with format 0x{format:X}");
            gl.Disable(GL_DEPTH_TEST);
            gl.Disable(GL_STENCIL_TEST);
            Check.Errors(gl);
        }

        void Attach(uint format, uint place)
        {
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorage(GL_RENDERBUFFER, format, 8, 8);
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, renderbuffer);
        }
    }

    private static void CopyFromOutside(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.ClearColor(1, 1, 1, 1);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, -2, 5, 8, 8, 0);
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
        Check.Equal("0,0,0,0 255,255,255,255 0,0,0,0", $"{Pixel(gl, 1, 0)} {Pixel(gl, 2, 2)} {Pixel(gl, 2, 3)}", "texels beside, inside and above the drawing buffer");
        Check.Errors(gl);
    }

    /// <summary>
    /// 64 MiB and a bit take two steps. The triangle lies across the seam, and the first byte is somewhere in the
    /// middle of the buffer.
    /// </summary>
    private static void PartInSteps(WebGLDevice device)
    {
        const int Step = 64 << 20;
        const int Start = 1 << 20;
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        SetColor(gl, Prepare(gl), 0, 1, 0);
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ARRAY_BUFFER, Start + Step + 100L, GL_STATIC_DRAW);
        var bytes = new byte[Step + 100];
        float[] triangle = [-1, -1, 3, -1, -1, 3];
        MemoryMarshal.AsBytes(triangle.AsSpan()).CopyTo(bytes.AsSpan(Step - 12));
        gl.BufferSubData(GL_ARRAY_BUFFER, Start, new Memory(bytes));
        gl.VertexAttribPointer(0, 2, GL_FLOAT, false, 0, Start + Step - 12);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,255,0,255", Pixel(gl, 0, 7), "pixel of a triangle across the seam");

        // The same from a span: the triangle becomes a point outside of the picture.
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.BufferSubData(GL_ARRAY_BUFFER, Start + Step - 12, MemoryMarshal.AsBytes<float>([9, 9, 9, 9, 9, 9]));
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,0,0", Pixel(gl, 0, 7), "pixel without a triangle");
        Check.Throws<ArgumentNullException>(() => gl.BufferSubData(GL_ARRAY_BUFFER, 0, (IWebGLClientMemory)null!));
        Check.Errors(gl);
    }

    /// <summary>
    /// Without robust access, the core looks for the greatest index in its own copy. If that were not the same as
    /// what the driver has, it would let draws through that it has to refuse.
    /// </summary>
    private static void IndicesInSteps(WebGLDevice real)
    {
        const int Step = 64 << 20;
        const int Start = 1 << 20;
        var driver = new StandInDriver(real.Driver) { RefusesRobustContexts = true };
        Check.That(WebGLDevice.TryCreate(s_options, driver.Open, out WebGLDevice? device, out string diagnostic), diagnostic);
        using (device)
        using (WebGLContext gl = device!.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            Prepare(gl);
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, Start + Step + 100L, GL_STATIC_DRAW);
            var bytes = new byte[Step + 100];
            bytes[0] = bytes[Step - 1] = bytes[Step] = bytes[^1] = 3;
            gl.BufferSubData(GL_ELEMENT_ARRAY_BUFFER, Start, new Memory(bytes));

            // There are three vertices, so the index 3 is one too many.
            foreach ((int offset, bool isGood) in new[] { (0, true), (Start - 1, true), (Start, false), (Start + 1, true), (Start + Step - 2, true), (Start + Step - 1, false), (Start + Step, false), (Start + Step + 1, true), (Start + Step + 99, false) })
            {
                gl.DrawElements(GL_POINTS, 1, GL_UNSIGNED_BYTE, offset);
                Check.Equal(isGood ? 0 : GL_INVALID_OPERATION, gl.GetError(), $"error with the index at {offset}");
            }
        }
    }

    /// <summary>
    /// The driver needs shaders only for as long as it links. Nobody would see it if they stayed, until there is no
    /// memory left.
    /// </summary>
    private static void NoShadersLeft(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            WebGLProgram program = Link(gl);
            Check.Equal($"{program.Linked!.Name}", string.Join(' ', InDriver(device)), "programs and shaders in the driver");

            // Two attributes at one place, and a driver that finds fault with everything
            gl.BindAttribLocation(program, 1000, "position");
            Check.Errors(gl, GL_INVALID_VALUE);
            WebGLProgram another = gl.CreateProgram();
            gl.AttachShader(another, Compile(gl, GL_VERTEX_SHADER, "attribute vec4 a, b; void main() { gl_Position = a + b; }"));
            gl.AttachShader(another, Compile(gl, GL_FRAGMENT_SHADER, Fragment));
            gl.BindAttribLocation(another, 0, "a");
            gl.BindAttribLocation(another, 0, "b");
            gl.LinkProgram(another);
            Check.That(another.Linked is null, "no program with two attributes at one place");
            driver.RefusesPrograms = true;
            gl.BindAttribLocation(another, 1, "b");
            gl.LinkProgram(another);
            Check.That(another.Linked is null, "no program that the driver refuses");
            Check.Equal($"{program.Linked!.Name}", string.Join(' ', InDriver(device)), "programs and shaders after two links that failed");
            driver.RefusesPrograms = false;
            gl.LinkProgram(another);
            Check.That(another.Linked is not null, "another good link");
            Check.Equal(2, InDriver(device).Count(), "programs and shaders after that");
            Check.Errors(gl);
        }

        static IEnumerable<uint> InDriver(WebGLDevice device) =>
            Enumerable.Range(1, 200).Select(name => (uint)name).Where(name => device.Functions.IsShader(name) || device.Functions.IsProgram(name));
    }
}
