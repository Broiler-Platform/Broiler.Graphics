using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// Memory that the driver hands out may still hold what another program had there, and none of that may reach a page
/// (roadmap M3-4, M3-6 and M3-7). Mesa clears most of it by itself, so a driver stands in that does the opposite.
/// </summary>
internal static class MemoryTests
{
    private const string FullVertex = "#version 300 es\nlayout(location = 0) in vec4 position; void main() { gl_Position = position; }";

    private static readonly WebGLDeviceOptions s_options = new() { ShaderTrust = WebGLShaderTrust.HostAuthored };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "memory: a new drawing buffer is empty", device => WithDirt(device, NewDrawingBuffer));
        WebGLDevices.Add(tests, "memory: a new buffer is full of zeros", device => WithDirt(device, NewBuffer));
        WebGLDevices.Add(tests, "memory: a new texture is empty, whatever its format", device => WithDirt(device, NewTexture));
        WebGLDevices.Add(tests, "memory: a large texture is empty everywhere", device => WithDirt(device, LargeTexture));
        WebGLDevices.Add(tests, "memory: and a large one in blocks", LargeCompressedTexture);
        WebGLDevices.Add(tests, "memory: a large depth texture starts with the greatest depth everywhere", device => WithDirt(device, LargeDepthTexture));
        WebGLDevices.Add(tests, "memory: nothing is left of an image whose texels cannot be copied", device => WithDirt(device, BrokenUploads));
        WebGLDevices.Add(tests, "memory: a new renderbuffer is empty", device => WithDirt(device, NewRenderbuffer));
        WebGLDevices.Add(tests, "memory: what a copy leaves out is empty", device => WithDirt(device, CopyFromOutside));
        WebGLDevices.Add(tests, "memory: a new texture of WebGL 2 is empty, whatever its format and its kind", device => WithDirt(device, NewTexturesOfWebGL2));
        WebGLDevices.Add(tests, "memory: every level of a large texture with slices or layers is empty", device => WithDirt(device, LargeVolume));
        WebGLDevices.Add(tests, "memory: new compressed blocks are zeros", device => WithDirt(device, NewBlocks));
        WebGLDevices.Add(tests, "memory: and so are those of a large texture", device => WithDirt(device, ManyBlocks));
        WebGLDevices.Add(tests, "memory: a new renderbuffer of WebGL 2 is empty, with and without samples", device => WithDirt(device, NewRenderbuffersOfWebGL2));
        WebGLDevices.Add(tests, "memory: a new buffer is full of zeros at every target", device => WithDirt(device, NewBuffersOfWebGL2));
        WebGLDevices.Add(tests, "memory: a drawing buffer in another format is empty", device => WithDirt(device, NewDrawingBufferStorage));
        WebGLDevices.Add(tests, "memory: part of a buffer, in several steps", PartInSteps);
        WebGLDevices.Add(tests, "memory: indices of a large buffer, in several steps", IndicesInSteps);
        WebGLDevices.Add(tests, "memory: shaders do not stay in the driver", NoShadersLeft);
        WebGLDevices.Add(tests, "memory: fences do not stay in the driver", NoFencesLeft);
        WebGLDevices.Add(tests, "memory: nor does a buffer that was deleted while it was filled", NoCapturedBufferLeft);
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

    /// <summary>The same for blocks. At the end, a part of them lies outside.</summary>
    private static void LargeCompressedTexture(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("WEBGL_compressed_texture_s3tc");
        Prepare(gl, "#version 300 es\nlayout(location = 0) in vec4 position; void main() { gl_Position = position; }",
            "#version 300 es\nprecision highp float; uniform sampler2D image; out vec4 o; void main() { o = texture(image, vec2(0.999)); }");
        gl.ClearColor(1, 1, 1, 1);
        foreach ((int width, int height) in new[] { (2048, 1028), (2048, 1026) })
        {
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);

            // Blocks of S3TC have to be whole on the first level, so the second size is one for the second level.
            bool isWhole = height % 4 == 0;
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_BASE_LEVEL, isWhole ? 0 : 1);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, isWhole ? 0 : 1);
            gl.TexStorage2D(GL_TEXTURE_2D, isWhole ? 1 : 2, 0x83F3, isWhole ? width : width * 2, isWhole ? height : height * 2);
            Check.Errors(gl);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,0,0,0", Pixel(gl, 4, 4), $"the last texel of {width}x{height} in blocks");
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// A copy of what a page hands over can break off: there may be no memory for it, or the host stops the script. The image has
    /// its memory by then, and nobody may see what is in there.
    /// </summary>
    private static void BrokenUploads(WebGLDevice device)
    {
        foreach (bool isWebGL2 in new[] { false, true })
        {
            using WebGLContext gl = isWebGL2 ? device.CreateWebGL2Context() : device.CreateContext();
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());

            // In WebGL 2, the rows can lie so far from each other that they take two steps, and the second one breaks off.
            foreach (int copies in isWebGL2 ? new[] { 0, 1 } : [0])
            {
                int height = copies == 0 ? 8 : 1100, rowLength = copies == 0 ? 8 : 16384;
                if (isWebGL2)
                    gl.PixelStorei(GL_UNPACK_ROW_LENGTH, rowLength);
                WebGLTexture texture = gl.CreateTexture();
                gl.BindTexture(GL_TEXTURE_2D, texture);
                long before = gl.BytesInUse, length = 4L * rowLength * height;
                Check.Throws<OutOfMemoryException>(() => gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, new BrokenMemory(length, copies)));
                gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
                Check.Equal(GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"the framebuffer after {copies} copies");
                Check.Equal(before, gl.BytesInUse, "bytes in use");
                Check.Errors(gl);

                // The texture is as good as new.
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, height, 0, GL_RGBA, GL_UNSIGNED_BYTE, new BrokenMemory(length, int.MaxValue));
                Check.Equal("1,1,1,1", Pixel(gl, 7, height - 1), "a pixel when it works");
                Check.Errors(gl);
            }

            // Blocks come before everything else. So the image from before stays, and the page pays for that one.
            gl.GetExtension("WEBGL_compressed_texture_s3tc");
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, 0x83F3, 64, 64, 0, new BrokenMemory(4096, 1));
            long withBlocks = gl.BytesInUse;
            Check.Throws<OutOfMemoryException>(() => gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, 0x83F3, 4, 4, 0, new BrokenMemory(16, 0)));
            Check.Throws<OutOfMemoryException>(() => gl.CompressedTexSubImage2D(GL_TEXTURE_2D, 0, 60, 60, 4, 4, 0x83F3, new BrokenMemory(16, 0)));
            Check.Equal(withBlocks, gl.BytesInUse, "bytes in use with blocks");
            Check.Errors(gl);

            // A buffer gets its length at the end.
            gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
            Check.Throws<OutOfMemoryException>(() => gl.BufferData(GL_ARRAY_BUFFER, new BrokenMemory(100_000_000, 1), GL_STATIC_DRAW));
            Check.Equal(0, gl.GetBufferParameter(GL_ARRAY_BUFFER, GL_BUFFER_SIZE).AsNumber, "the length of the buffer");
            Check.Errors(gl);
        }
    }

    /// <summary>Memory of a script, full of ones, that can only be copied a few times.</summary>
    private sealed class BrokenMemory(long length, int copies) : IWebGLClientMemory
    {
        private int _left = copies;

        public WebGLElementType ElementType => WebGLElementType.Uint8;

        public long ByteLength => length;

        public void CopyTo(long offset, Span<byte> destination)
        {
            if (_left-- <= 0)
                throw new OutOfMemoryException();
            destination.Fill(1);
        }

        public void CopyFrom(long offset, ReadOnlySpan<byte> source) => throw new OutOfMemoryException();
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

    // ---- WebGL 2 ---------------------------------------------------------------------------------------------------

    private static void NewTexturesOfWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        int count = 0;
        foreach (IGrouping<NumberKind, ImageFormat> formats in ImageFormat.All(isWebGL2: true).Where(format => !format.IsCompressed).GroupBy(format => format.Kind))
        {
            string prefix = formats.Key switch { NumberKind.Signed => "i", NumberKind.Unsigned => "u", _ => "" };
            foreach ((uint target, string sampler, string place) in new[] { (GL_TEXTURE_2D, "2D", "ivec2(4, 2)"), (GL_TEXTURE_2D_ARRAY, "2DArray", "ivec3(4, 2, 2)"), (GL_TEXTURE_3D, "3D", "ivec3(4, 2, 2)"), (GL_TEXTURE_CUBE_MAP, "Cube", "") })
            {
                string type = $"{prefix}sampler{sampler}";
                string texel = place.Length > 0 ? $"texelFetch(image, {place}, 0)" : "texture(image, vec3(0.9, 0.9, -1))";
                WebGLProgram program = Prepare(gl, FullVertex,
                    $"#version 300 es\nprecision highp float; precision highp int; uniform highp {type} image; uniform vec4 expected; out vec4 color; void main() {{ color = vec4({texel}) == expected ? vec4(0, 1, 0, 1) : vec4(1, 0, 0, 1); }}");
                WebGLUniformLocation expected = gl.GetUniformLocation(program, "expected")!;
                foreach (ImageFormat format in formats.Where(format => !format.IsDepth || target != GL_TEXTURE_3D))
                {
                    TexelLayout layout = format.Layouts[0];
                    gl.Uniform4f(expected, format.IsDepth ? 1 : 0, 0, 0, layout.HasAlpha ? 0 : 1);
                    foreach (bool isFixed in format.IsSized ? new[] { false, true } : [false])
                    {
                        gl.BindTexture(target, gl.CreateTexture());
                        foreach (uint name in new[] { GL_TEXTURE_MIN_FILTER, GL_TEXTURE_MAG_FILTER })
                            gl.TexParameteri(target, name, (int)GL_NEAREST);
                        Create(target, format, layout, isFixed);
                        gl.DrawArrays(GL_TRIANGLES, 0, 3);
                        Check.Equal("0,255,0,255", Pixel(gl, 1, 1), $"whether a texel with format 0x{format.Name:X} and type 0x{layout.Type:X} at 0x{target:X} is empty{(isFixed ? ", with fixed storage" : "")}");
                        Check.Errors(gl);
                        count++;
                    }
                }
            }
        }

        Check.That(count > 400, $"more textures than {count}");

        void Create(uint target, ImageFormat format, TexelLayout layout, bool isFixed)
        {
            bool isVolume = target is GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY;
            if (isFixed && isVolume)
                gl.TexStorage3D(target, 2, format.Name, 5, 3, 3);
            else if (isFixed)
                gl.TexStorage2D(target, 2, format.Name, 5, target == GL_TEXTURE_CUBE_MAP ? 5 : 3);
            else if (isVolume)
                gl.TexImage3D(target, 0, format.Name, 5, 3, 3, 0, layout.Format, layout.Type, (IWebGLClientMemory?)null);
            else if (target == GL_TEXTURE_2D)
                gl.TexImage2D(target, 0, format.Name, 5, 3, 0, layout.Format, layout.Type);
            else
            {
                for (uint i = 0; i < 6; i++)
                    gl.TexImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + i, 0, format.Name, 5, 5, 0, layout.Format, layout.Type);
            }
        }
    }

    /// <summary>The steps of 1 MiB end in the middle of a row, of a slice and of a few small ones.</summary>
    private static void LargeVolume(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        foreach ((uint target, uint format, int levels, int width, int height, int depth) in new[]
        {
            (GL_TEXTURE_3D, GL_RGBA8, 5, 300, 200, 40), (GL_TEXTURE_2D_ARRAY, GL_R8, 3, 1023, 17, 90), (GL_TEXTURE_2D_ARRAY, GL_RGBA8, 1, 1025, 513, 3), (GL_TEXTURE_3D, GL_RGB8, 9, 7, 3, 256),
        })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(target, texture);
            gl.TexStorage3D(target, levels, format, width, height, depth);
            for (int level = 0; level < levels; level++)
            {
                (int w, int h, int d) = (Math.Max(width >> level, 1), Math.Max(height >> level, 1), target == GL_TEXTURE_3D ? Math.Max(depth >> level, 1) : depth);
                var pixels = new byte[w * h * 4];
                for (int layer = 0; layer < d; layer++)
                {
                    gl.FramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, texture, level, layer);
                    pixels.AsSpan().Fill(1);
                    gl.ReadPixels(0, 0, w, h, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
                    bool isEmpty = format == GL_RGBA8 ? !pixels.AsSpan().ContainsAnyExcept((byte)0) : !MemoryMarshal.Cast<byte, uint>(pixels.AsSpan()).ContainsAnyExcept(0xFF000000);
                    Check.That(isEmpty, $"{w}x{h} empty texels in layer {layer} of level {level} with format 0x{format:X}");
                }
            }

            Check.Errors(gl);
            gl.DeleteTexture(texture);
        }
    }

    /// <summary>WebGL 2.0, 6.47. What zeros look like depends on the format, so this compares with a texture that has got some.</summary>
    /// <summary>8 MB for each layer, which takes eight steps. Every row of the picture shows another one.</summary>
    private static void ManyBlocks(WebGLDevice device)
    {
        const uint Dxt5 = 0x83F3;
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        Check.That(gl.GetExtension("WEBGL_compressed_texture_s3tc") is not null, "a format that every driver for PCs has");
        foreach ((uint target, string sampler, string place) in new[] { (GL_TEXTURE_2D, "2D", "at"), (GL_TEXTURE_2D_ARRAY, "2DArray", "vec3(at, 1)") })
        {
            Prepare(gl, FullVertex, $"#version 300 es\nprecision highp float; uniform highp sampler{sampler} image; out vec4 color; void main() {{ vec2 at = gl_FragCoord.xy / 8.0; color = textureLod(image, {place}, 0.0); }}");
            gl.BindTexture(target, gl.CreateTexture());
            if (target == GL_TEXTURE_2D)
                gl.TexStorage2D(target, 1, Dxt5, 2048, 4096);
            else
                gl.TexStorage3D(target, 1, Dxt5, 2048, 4096, 2);
            gl.ClearColor(1, 1, 1, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Errors(gl);
            var pixels = new byte[256];
            gl.ReadPixels(0, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
            Check.That(!pixels.AsSpan().ContainsAnyExcept((byte)0), $"nothing in a texture 0x{target:X}, and not {Convert.ToHexString(pixels)}");
        }
    }

    private static void NewBlocks(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        uint[] names = gl.GetParameter(GL_COMPRESSED_TEXTURE_FORMATS).AsUnsignedIntegers;
        int count = 0;
        foreach ((uint target, string sampler, string place) in new[] { (GL_TEXTURE_2D, "2D", "at"), (GL_TEXTURE_2D_ARRAY, "2DArray", "vec3(at, 1)"), (GL_TEXTURE_3D, "3D", "vec3(at, 0.5)") })
        {
            Prepare(gl, FullVertex, $"#version 300 es\nprecision highp float; uniform highp sampler{sampler} image; out vec4 color; void main() {{ vec2 at = gl_FragCoord.xy / 8.0; color = textureLod(image, {place}, step(0.5, at.x)); }}");
            foreach (ImageFormat format in ImageFormat.All(isWebGL2: true).Where(format => format.IsCompressed && names.Contains(format.Name) && (target != GL_TEXTURE_3D || format.CanBeDeep)))
            {
                // Each level has to consist of whole blocks here, so that a part of one never matters.
                (int width, int height) = (format.BlockWidth * 4, format.BlockHeight * 6);
                string[] pictures = new string[2];
                for (int i = 0; i < 2; i++)
                {
                    gl.BindTexture(target, gl.CreateTexture());
                    gl.TexParameteri(target, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST_MIPMAP_NEAREST);
                    gl.TexParameteri(target, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
                    if (target == GL_TEXTURE_2D)
                        gl.TexStorage2D(target, 2, format.Name, width, height);
                    else
                        gl.TexStorage3D(target, 2, format.Name, width, height, 2);
                    for (int level = 0; i == 1 && level < 2; level++)
                    {
                        (int w, int h, int d) = (width >> level, height >> level, target == GL_TEXTURE_3D ? 2 >> level : 2);
                        if (target == GL_TEXTURE_2D)
                            gl.CompressedTexSubImage2D(target, level, 0, 0, w, h, format.Name, new byte[format.SizeOf(w, h)]);
                        else
                            gl.CompressedTexSubImage3D(target, level, 0, 0, 0, w, h, d, format.Name, new Memory(new byte[format.SizeOf(w, h, d)]), 0);
                    }

                    gl.ClearColor(0.3f, 0.3f, 0.3f, 0.3f);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    gl.DrawArrays(GL_TRIANGLES, 0, 3);
                    Check.Errors(gl);
                    var pixels = new byte[256];
                    gl.ReadPixels(0, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
                    pictures[i] = Convert.ToHexString(pixels);
                }

                Check.Equal(pictures[1], pictures[0], $"picture of new blocks with format 0x{format.Name:X} at 0x{target:X}");
                count++;
            }
        }

        Check.That(count > 20, $"more textures than {count}");
    }

    private static void NewRenderbuffersOfWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("EXT_color_buffer_float");
        gl.Scissor(0, 0, 1, 1);
        gl.ClearColor(1, 1, 1, 1);
        int count = 0;
        foreach (ImageFormat format in ImageFormat.All(isWebGL2: true).Where(format => format.IsSized && !format.IsDepth && !format.IsCompressed && format.Needs == WebGLExtensions.None && gl.CanBeDrawnInto(format)))
        {
            foreach (int samples in format.Kind == NumberKind.Float ? new[] { 0, 4 } : [0])
            {
                // What the page has set is for its own draws, and not for this.
                gl.ColorMask(false, false, false, false);
                gl.Enable(GL_SCISSOR_TEST);
                gl.Enable(GL_RASTERIZER_DISCARD);
                gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
                Attach(format.Name, samples);
                gl.Disable(GL_SCISSOR_TEST);

                // Nothing comes of this, because everything is still discarded.
                gl.ColorMask(true, true, true, true);
                if (format.Kind == NumberKind.Float)
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.Disable(GL_RASTERIZER_DISCARD);
                Check.Equal(GL_FRAMEBUFFER_COMPLETE, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"status with format 0x{format.Name:X}");
                if (samples > 0)
                {
                    gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, gl.CreateFramebuffer());
                    Attach(format.Name, 0);
                    gl.BlitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST);
                    gl.BindFramebuffer(GL_READ_FRAMEBUFFER, gl.GetParameter(GL_DRAW_FRAMEBUFFER_BINDING).AsObject as WebGLFramebuffer);
                }

                (uint layout, uint type) = format.UsualReadFormat;
                var numbers = new byte[8 * 8 * TexelLayout.SizeOf(layout, type)];
                gl.ReadPixels(0, 0, 8, 8, layout, type, numbers);
                Check.Errors(gl);
                bool isEmpty = true;
                for (int i = 0; i < 8 * 8 * 4; i++)
                {
                    int size = numbers.Length / (8 * 8 * 4);
                    isEmpty &= (i % 4 == 3 && format.Bits.Alpha == 0) || !numbers.AsSpan(i * size, size).ContainsAnyExcept((byte)0);
                }

                Check.That(isEmpty, $"nothing in a renderbuffer with format 0x{format.Name:X} and {samples} samples");
                count++;
            }
        }

        Check.That(count > 30, $"more renderbuffers than {count}");

        // Depth 1 and stencil 0 in every sample
        gl.ColorMask(true, true, true, true);
        WebGLProgram program = Prepare(gl);
        gl.StencilFunc(GL_EQUAL, 0, 0xFF);
        gl.DepthRange(0.9f, 0.9f);
        foreach ((uint format, uint place) in new[]
        {
            (GL_DEPTH_COMPONENT16, GL_DEPTH_ATTACHMENT), (GL_DEPTH_COMPONENT24, GL_DEPTH_ATTACHMENT), (GL_DEPTH_COMPONENT32F, GL_DEPTH_ATTACHMENT), (GL_STENCIL_INDEX8, GL_STENCIL_ATTACHMENT),
            (GL_DEPTH24_STENCIL8, GL_DEPTH_STENCIL_ATTACHMENT), (GL_DEPTH32F_STENCIL8, GL_DEPTH_STENCIL_ATTACHMENT),
        })
        {
            foreach (int samples in new[] { 0, 4 })
            {
                gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
                Attach(GL_RGBA8, samples);
                gl.DepthMask(false);
                gl.StencilMask(0);
                gl.Enable(GL_RASTERIZER_DISCARD);
                Attach(format, samples, place);
                gl.Disable(GL_RASTERIZER_DISCARD);
                gl.DepthMask(true);
                gl.StencilMask(uint.MaxValue);
                gl.Enable(GL_DEPTH_TEST);
                gl.Enable(GL_STENCIL_TEST);
                Fill(gl, program, 0, 0, 8, 8, 1, 1, 1);
                gl.Disable(GL_DEPTH_TEST);
                gl.Disable(GL_STENCIL_TEST);
                gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
                gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.BlitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST);
                gl.BindFramebuffer(GL_FRAMEBUFFER, null);
                Check.Equal("255,255,255,255", Pixel(gl, 3, 3), $"what is drawn at depth 0.9 and stencil 0 with format 0x{format:X} and {samples} samples");
                Check.Errors(gl);
            }
        }

        void Attach(uint format, int samples, uint place = GL_COLOR_ATTACHMENT0)
        {
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, samples, format, 8, 8);
            gl.FramebufferRenderbuffer(GL_DRAW_FRAMEBUFFER, place, GL_RENDERBUFFER, renderbuffer);
        }
    }

    private static void NewBuffersOfWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (uint target in new[]
        {
            GL_ARRAY_BUFFER, GL_ELEMENT_ARRAY_BUFFER, GL_COPY_READ_BUFFER, GL_COPY_WRITE_BUFFER, GL_PIXEL_PACK_BUFFER, GL_PIXEL_UNPACK_BUFFER, GL_UNIFORM_BUFFER, GL_TRANSFORM_FEEDBACK_BUFFER,
        })
        {
            gl.BindBuffer(target, gl.CreateBuffer());
            foreach (int size in new[] { 7, (1 << 20) + 3 })
            {
                gl.BufferData(target, size, GL_STATIC_DRAW);
                var bytes = new byte[size];
                bytes.AsSpan().Fill(1);
                gl.GetBufferSubData(target, 0, new Memory(bytes));
                Check.That(!bytes.AsSpan().ContainsAnyExcept((byte)0), $"{size} zeros at 0x{target:X}");
                Check.Errors(gl);
            }

            gl.BindBuffer(target, null);
        }
    }

    private static void NewDrawingBufferStorage(WebGLDevice device)
    {
        foreach (bool isSmooth in new[] { false, true })
        {
            using WebGL2Context gl = device.CreateWebGL2Context(8, 8, new WebGLContextAttributes { Antialias = isSmooth });
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.GetExtension("EXT_color_buffer_float");
            foreach (uint format in new[] { GL_SRGB8_ALPHA8, GL_RGBA16F, GL_RGBA8 })
            {
                gl.DrawingBufferStorage(format, 9, 7);
                Check.Errors(gl);
                var pixels = new byte[9 * 7 * 16];
                pixels.AsSpan().Fill(1);
                if (format == GL_RGBA16F)
                    gl.ReadPixels(0, 0, 9, 7, GL_RGBA, GL_FLOAT, pixels);
                else
                    gl.ReadPixels(0, 0, 9, 7, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
                Check.Errors(gl);
                Check.That(!pixels.AsSpan(0, 9 * 7 * (format == GL_RGBA16F ? 16 : 4)).ContainsAnyExcept((byte)0), $"an empty drawing buffer with format 0x{format:X}");
            }
        }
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
    /// <summary>Mesa does not delete a buffer as long as transform feedback is active, so the core does it afterwards.</summary>
    private static void NoCapturedBufferLeft(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = gl.CreateProgram();
        gl.AttachShader(program, Compile(gl, GL_VERTEX_SHADER, "#version 300 es\nout float a; void main() { a = 1.0; gl_Position = vec4(0); gl_PointSize = 1.0; }"));
        gl.AttachShader(program, Compile(gl, GL_FRAGMENT_SHADER, "#version 300 es\nprecision mediump float; out vec4 o; void main() { o = vec4(1); }"));
        gl.TransformFeedbackVaryings(program, ["a"], GL_INTERLEAVED_ATTRIBS);
        gl.LinkProgram(program);
        gl.UseProgram(program);
        WebGLBuffer buffer = gl.CreateBuffer();
        gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, buffer);
        gl.BufferData(GL_TRANSFORM_FEEDBACK_BUFFER, 16, GL_STATIC_DRAW);
        gl.BeginTransformFeedback(GL_POINTS);
        gl.DrawArrays(GL_POINTS, 0, 1);
        uint name = buffer.Name;
        gl.DeleteBuffer(buffer);
        Check.Errors(gl);
        Check.That(!gl.IsBuffer(buffer) && device.Functions.IsBuffer(name), "a buffer that only the driver still has");
        gl.EndTransformFeedback();
        Check.Errors(gl);
        Check.That(!device.Functions.IsBuffer(name), "no buffer at the end");
    }

    private static void NoFencesLeft(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGL2Context gl = device.CreateWebGL2Context())
        using (WebGLTurn.Enter())
        {
            WebGLSync first = gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)!, second = gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)!;
            Check.Equal(2, driver.Fences, "fences in the driver");
            gl.DeleteSync(first);
            gl.DeleteSync(first);
            Check.Equal(1, driver.Fences, "fences after one was deleted");
            gl.Finish();
            gl.EndTask();
            gl.ClientWaitSync(second, 0, 0);
            gl.DeleteSync(second);
            Check.Equal(0, driver.Fences, "fences after both were deleted");
            Check.Errors(gl);
        }
    }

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

            // The driver has the next one, but nobody has asked yet how it went. So the shaders are still there.
            gl.GetExtension("KHR_parallel_shader_compile");
            WebGLProgram early = gl.CreateProgram();
            gl.AttachShader(early, Compile(gl, GL_VERTEX_SHADER, Vertex));
            gl.AttachShader(early, Compile(gl, GL_FRAGMENT_SHADER, Fragment));
            gl.LinkProgram(early);
            for (int tries = 0; InDriver(device).Count() == 2; tries++)
            {
                Check.That(tries < 1000, "a link that begins");
                gl.GetProgramParameter(early, WebGLContext.CompletionStatus);
                Thread.Sleep(1);
            }

            gl.DeleteProgram(early);
            gl.DeleteProgram(another);
            Check.Equal($"{program.Linked!.Name}", string.Join(' ', InDriver(device)), "programs and shaders after two were deleted");
            Check.Errors(gl);
        }

        static IEnumerable<uint> InDriver(WebGLDevice device) =>
            Enumerable.Range(1, 200).Select(name => (uint)name).Where(name => device.Functions.IsShader(name) || device.Functions.IsProgram(name));
    }
}
