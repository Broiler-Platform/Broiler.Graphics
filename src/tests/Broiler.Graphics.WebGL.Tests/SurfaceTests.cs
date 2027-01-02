using Broiler.Graphics.Rendering;
using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>How a picture gets to whoever paints the page, and what the drawing buffer has then (roadmap M3-10).</summary>
internal static class SurfaceTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "surface: a picture, the top row first", TopRowFirst);
        WebGLDevices.Add(tests, "surface: a new version for each picture", Versions);
        WebGLDevices.Add(tests, "surface: a new version for whatever draws in WebGL 2", VersionsOfWebGL2);
        WebGLDevices.Add(tests, "surface: the drawing buffer is empty after the picture was shown", EmptyAfterwards);
        WebGLDevices.Add(tests, "surface: or not, if the page wants to keep it", KeptAfterwards);
        WebGLDevices.Add(tests, "surface: whatever the page has bound and set", WhateverIsBound);
        WebGLDevices.Add(tests, "surface: emptied for a page that only reads from it", EmptyForReading);
        WebGLDevices.Add(tests, "surface: what is on the screen stays there while the page reads from the empty buffer", StaysOnTheScreen);
        WebGLDevices.Add(tests, "surface: a frame that ends without a painter", FrameWithoutPainter);
        WebGLDevices.Add(tests, "surface: formats of WebGL 2", OtherFormats);
        WebGLDevices.Add(tests, "surface: smooth edges", SmoothEdges);
        WebGLDevices.Add(tests, "surface: on another thread", AnotherThread);
        WebGLDevices.Add(tests, "surface: a script waits for the painter", ScriptWaits);
        WebGLDevices.Add(tests, "surface: whoever disposes of it waits, too", DisposeWaits);
        WebGLDevices.Add(tests, "surface: a context that comes back is for others when it is ready", ComesBack);
        WebGLDevices.Add(tests, "surface: what alpha means", Alpha);
        WebGLDevices.Add(tests, "surface: the colours are sRGB, whatever the page has chosen", OtherColorSpaces);
        WebGLDevices.Add(tests, "surface: a drawing buffer that is too large", TooLarge);
        WebGLDevices.Add(tests, "surface: another size, asked for by the page", ByPage);
        tests.Add(("surface: every one has a number of its own", () => Check.Equal(100, Enumerable.Range(0, 100).Select(_ => ILiveSurface.NewId()).Distinct().Count(), "numbers")));
    }

    private static void TopRowFirst(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(3, 2);
        using (WebGLTurn.Enter())
            FillCorner(gl);

        ILiveSurface surface = gl.Surface;
        Check.Equal((3, 2), (surface.PixelWidth, surface.PixelHeight), "size");
        var picture = new byte[24];
        Check.That(surface.TryCopyFrame(3, 2, picture, 12), "a picture");
        Check.Equal("0 0 0 0 0 0 0 0 0 0 0 0 255 0 0 255 0 0 0 0 0 0 0 0", string.Join(' ', picture), "picture");

        // The rows of the painter can be longer. What lies behind them stays as it is.
        picture = [.. Enumerable.Repeat((byte)9, 28)];
        Check.That(surface.TryCopyFrame(3, 2, picture, 16), "a picture with gaps");
        Check.Equal("0 0 0 0 0 0 0 0 0 0 0 0 9 9 9 9 255 0 0 255 0 0 0 0 0 0 0 0", string.Join(' ', picture), "picture with gaps");
        foreach ((int length, int stride) in new[] { (24, 8), (24, 13), (27, 16), (23, 12), (0, 12) })
            Check.Contains("2 rows of 3 pixels do not fit.", Check.Throws<ArgumentException>(() => surface.TryCopyFrame(3, 2, new byte[length], stride)).Message);
        Check.Throws<ArgumentOutOfRangeException>(() => surface.TryCopyFrame(-1, 2, new byte[24], 12));
        Check.Throws<ArgumentOutOfRangeException>(() => surface.TryCopyFrame(3, -1, new byte[24], 12));

        // The size can change after the painter has asked for it.
        foreach ((int width, int height) in new[] { (2, 2), (3, 1), (4, 2), (0, 0) })
            Check.That(!surface.TryCopyFrame(width, height, new byte[256], 32), $"no picture of {width}x{height} pixels");
        Check.That(!WebGLTurn.IsOpen, "no turn that is left open");
    }

    /// <summary>One red pixel at the bottom left.</summary>
    private static void FillCorner(WebGLContext gl)
    {
        gl.Enable(GL_SCISSOR_TEST);
        gl.Scissor(0, 0, 1, 1);
        gl.ClearColor(1, 0, 0, 1);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.Disable(GL_SCISSOR_TEST);
    }

    /// <summary>
    /// The numbers come from the definitions in CSS Color 4. With an alpha of 0.6, the page has written colours that are
    /// multiplied with it, and the painter gets such colours, too.
    /// </summary>
    private static void OtherColorSpaces(WebGLDevice device)
    {
        foreach ((WebGLColorSpace space, string full, string multiplied) in new[]
        {
            (WebGLColorSpace.Srgb, "51,102,153,255 153,128,51,255", "51,102,153,153 153,128,51,153"),
            (WebGLColorSpace.DisplayP3, "27,104,157,255 158,127,30,255", "24,103,153,153 153,127,28,153"),
            (WebGLColorSpace.SrgbLinear, "124,170,203,255 203,188,124,255", "94,128,153,153 153,142,94,153"),
            (WebGLColorSpace.DisplayP3Linear, "110,171,207,255 207,187,114,255", "83,129,153,153 153,141,86,153"),
        })
        {
            string straight = string.Join(' ', full.Split(' ').Select(colour => colour[..^3] + "153"));
            foreach ((float alpha, bool isMultiplied, string expected) in new[] { (1, true, full), (0.6f, true, multiplied), (0.6f, false, straight) })
            {
                using WebGLContext gl = device.CreateContext(2, 1, new WebGLContextAttributes { PremultipliedAlpha = isMultiplied });
                using (WebGLTurn.Enter())
                {
                    FillCorner(gl);
                    gl.DrawingBufferColorSpace = space;
                    Check.Equal(space == WebGLColorSpace.Srgb ? "255,0,0,255" : "0,0,0,0", Pixel(gl, 0, 0), "pixel after the change");
                    gl.Enable(GL_SCISSOR_TEST);
                    for (int x = 0; x < 2; x++)
                    {
                        gl.Scissor(x, 0, 1, 1);
                        gl.ClearColor(x == 0 ? 0.2f : 0.6f, x == 0 ? 0.4f : 0.5f, x == 0 ? 0.6f : 0.2f, alpha);
                        gl.Clear(GL_COLOR_BUFFER_BIT);
                    }

                    Check.Equal($"51,102,153,{(alpha == 1 ? 255 : 153)}", Pixel(gl, 0, 0), "what the page reads");
                }

                byte[] picture = [.. Enumerable.Repeat((byte)9, 12)];
                Check.That(gl.Surface.TryCopyFrame(2, 1, picture, 12), "a picture");
                string[] pixels = [.. picture.Chunk(4).Select(pixel => string.Join(',', pixel))];
                Check.Equal($"{expected} 9,9,9,9", string.Join(' ', pixels), $"picture in {space} with an alpha of {alpha}");
            }
        }
    }

    private static void Versions(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        ILiveSurface surface = gl.Surface;
        var picture = new byte[256];
        Check.That(surface == gl.Surface, "one surface");
        Check.That(surface.TryCopyFrame(8, 8, picture, 32), "the first picture");
        long version = surface.ContentVersion;
        using (WebGLTurn.Enter())
        {
            gl.ClearColor(0, 1, 0, 1);
            gl.Finish();
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, 8, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, (WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject, 0);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.Clear(1);
            Check.Equal(version, surface.ContentVersion, "version without anything to see");
            gl.BindFramebuffer(GL_FRAMEBUFFER, null);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            Check.Equal(version + 1, surface.ContentVersion, "version with a new picture");
            gl.Clear(GL_COLOR_BUFFER_BIT);
            Check.Equal(version + 1, surface.ContentVersion, "version before anybody has seen it");
        }

        surface.TryCopyFrame(8, 8, picture, 32);
        surface.TryCopyFrame(8, 8, picture, 32);
        Check.Equal(version + 1, surface.ContentVersion, "version after it was shown");
        using (WebGLTurn.Enter())
        {
            gl.GetExtension("ANGLE_instanced_arrays");
            Prepare(gl);
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
        }

        foreach (Action draw in new Action[]
        {
            () => gl.DrawArrays(GL_TRIANGLES, 0, 3), () => gl.DrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0),
            () => gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 1), () => gl.DrawElementsInstanced(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0, 1),
        })
        {
            version = surface.ContentVersion;
            using (WebGLTurn.Enter())
                draw();
            Check.Equal(version + 1, surface.ContentVersion, "version after a draw");
            surface.TryCopyFrame(8, 8, picture, 32);
        }

        gl.Resize(4, 4);
        Check.Equal(version + 2, surface.ContentVersion, "version after a new size");
        Check.Equal((4, 4), (surface.PixelWidth, surface.PixelHeight), "size");
        surface.TryCopyFrame(4, 4, picture, 16);
        gl.Dispose();
        Check.Equal((version + 3, 0, 0), (surface.ContentVersion, surface.PixelWidth, surface.PixelHeight), "version and size without a context");
        Check.That(!surface.TryCopyFrame(8, 8, picture, 32), "no picture without a context");
    }

    private static void VersionsOfWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context(8, 8, new WebGLContextAttributes { Antialias = false, Stencil = true });
        WebGLFramebuffer own;
        using (WebGLTurn.Enter())
        {
            gl.GetExtension("WEBGL_multi_draw");
            Prepare(gl);
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
            own = gl.CreateFramebuffer();
            gl.BindFramebuffer(GL_FRAMEBUFFER, own);
            gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, 8, 8);
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, (WebGLRenderbuffer)gl.GetParameter(GL_RENDERBUFFER_BINDING).AsObject);
            gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
        }

        var picture = new byte[256];
        foreach ((string name, Action draw) in new (string, Action)[]
        {
            ("drawArrays", () => gl.DrawArrays(GL_TRIANGLES, 0, 3)), ("drawRangeElements", () => gl.DrawRangeElements(GL_TRIANGLES, 0, 2, 3, GL_UNSIGNED_BYTE, 0)),
            ("drawArraysInstanced", () => gl.DrawArraysInstanced(GL_TRIANGLES, 0, 3, 2)), ("drawElementsInstanced", () => gl.DrawElementsInstanced(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0, 2)),
            ("multiDrawArrays", () => gl.MultiDrawArrays(GL_TRIANGLES, [0], 0, [3], 0, 1)), ("multiDrawElements", () => gl.MultiDrawElements(GL_TRIANGLES, [3], 0, GL_UNSIGNED_BYTE, [0], 0, 1)),
            ("multiDrawArraysInstanced", () => gl.MultiDrawArraysInstanced(GL_TRIANGLES, [0], 0, [3], 0, [1], 0, 1)),
            ("multiDrawElementsInstanced", () => gl.MultiDrawElementsInstanced(GL_TRIANGLES, [3], 0, GL_UNSIGNED_BYTE, [0], 0, [1], 0, 1)),
            ("clearBufferfv", () => gl.ClearBufferfv(GL_COLOR, 0, [0, 1, 0, 1])), ("clearBufferiv", () => gl.ClearBufferiv(GL_STENCIL, 0, [1])),
            ("clearBufferfi", () => gl.ClearBufferfi(GL_DEPTH_STENCIL, 0, 1, 1)), ("blitFramebuffer", () => gl.BlitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST)),
        })
        {
            foreach (bool isSeen in new[] { true, false })
            {
                gl.Surface.TryCopyFrame(8, 8, picture, 32);
                long version = gl.Surface.ContentVersion;
                using (WebGLTurn.Enter())
                {
                    // What goes into a framebuffer of the page is not to be seen yet.
                    if (!isSeen)
                    {
                        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, own);
                        gl.BindFramebuffer(GL_READ_FRAMEBUFFER, null);
                    }

                    draw();
                    Check.Errors(gl);
                    gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, null);
                    gl.BindFramebuffer(GL_READ_FRAMEBUFFER, own);
                }

                Check.Equal(version + (isSeen ? 1 : 0), gl.Surface.ContentVersion, $"version after {name} into {(isSeen ? "the drawing buffer" : "a framebuffer of the page")}");
            }
        }
    }

    private static void EmptyAfterwards(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, Stencil = true });
        var picture = new byte[256];
        using (WebGLTurn.Enter())
            Draw(gl);

        // It can be painted again as long as the page does not draw.
        for (int i = 0; i < 2; i++)
        {
            Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a picture");
            Check.Equal("255,0,0,255", $"{picture[0]},{picture[1]},{picture[2]},{picture[3]}", "first pixel");
        }

        using WebGLTurn turn = WebGLTurn.Enter();
        gl.DrawArrays(GL_TRIANGLES, 0, 0);
        Check.Equal("0,0,0,0", Pixel(gl, 1, 1), "pixel after the picture was shown");

        // Depth is 1 and stencil 0 again, whatever the page has set.
        gl.Enable(GL_DEPTH_TEST);
        gl.Enable(GL_STENCIL_TEST);
        gl.StencilFunc(GL_EQUAL, 0, 0xFF);
        gl.DepthRange(0.9f, 0.9f);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("255,0,0,255", Pixel(gl, 1, 1), "pixel at depth 0.9 and stencil 0");
        Check.Errors(gl);
    }

    /// <summary>Red everywhere, depth 0.5 and stencil 1</summary>
    private static void Draw(WebGLContext gl)
    {
        SetColor(gl, Prepare(gl), 1, 0, 0);
        gl.ClearDepth(0.5f);
        gl.ClearStencil(1);
        gl.Clear(GL_DEPTH_BUFFER_BIT | GL_STENCIL_BUFFER_BIT);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        gl.ClearColor(0, 0, 1, 1);
    }

    private static void KeptAfterwards(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, PreserveDrawingBuffer = true });
        using WebGLTurn turn = WebGLTurn.Enter();
        Draw(gl);
        Check.That(gl.Surface.TryCopyFrame(8, 8, new byte[256], 32), "a picture");
        gl.DrawArrays(GL_TRIANGLES, 0, 0);
        Check.Equal("255,0,0,255", Pixel(gl, 1, 1), "pixel after the picture was shown");
    }

    private static void WhateverIsBound(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        var picture = new byte[256];
        using (WebGLTurn.Enter())
        {
            gl.GetExtension("WEBGL_draw_buffers");
            Draw(gl);
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, texture);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.DrawBuffers([GL_NONE]);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            gl.ClearColor(0, 1, 0, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.Enable(GL_SCISSOR_TEST);
            gl.Scissor(0, 0, 1, 1);
            gl.ColorMask(false, false, false, false);
            gl.DepthMask(false);
            gl.PixelStorei(GL_PACK_ALIGNMENT, 8);
        }

        Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a picture");
        Check.That(!picture.AsSpan(0, 256).ContainsAnyExcept((byte)255, (byte)0) && picture[252] == 255 && picture[253] == 0, "red everywhere");
        using WebGLTurn turn = WebGLTurn.Enter();
        Check.Equal("0,255,0,255", Pixel(gl, 1, 1), "pixel of the page's framebuffer");
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.DrawArrays(GL_TRIANGLES, 0, 0);
        Check.Equal("0,0,0,0", Pixel(gl, 7, 7), "pixel of the drawing buffer, which is empty in spite of masks and boxes");
        Check.Equal((double)GL_NONE, gl.GetParameter(GL_DRAW_BUFFER0).AsNumber, "the draw buffer of the page");
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,0,0", Pixel(gl, 0, 0), "pixel that the page does not draw");
        gl.ColorMask(true, true, true, true);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,0,0,0", Pixel(gl, 0, 0), "pixel without a draw buffer");
        gl.DrawBuffers([GL_BACK]);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("255,0,0,255 0,0,0,0", $"{Pixel(gl, 0, 0)} {Pixel(gl, 1, 0)}", "pixels with a draw buffer, inside and outside of the box");
        Check.Errors(gl);
    }

    /// <summary>In WebGL 2, a page can read from the drawing buffer while it draws into a framebuffer of its own, and that one stays as it is.</summary>
    private static void EmptyForReading(WebGLDevice device)
    {
        foreach (bool isSmooth in new[] { false, true })
        {
            using WebGL2Context gl = device.CreateWebGL2Context(8, 8, new WebGLContextAttributes { Antialias = isSmooth });
            WebGLFramebuffer own;
            using (WebGLTurn.Enter())
            {
                own = gl.CreateFramebuffer();
                gl.BindFramebuffer(GL_FRAMEBUFFER, own);
                gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
                gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, 8, 8);
                gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, (WebGLRenderbuffer)gl.GetParameter(GL_RENDERBUFFER_BINDING).AsObject);
            }

            foreach ((string what, Action<WebGL2Context> read, string expected) in new (string, Action<WebGL2Context>, string)[]
            {
                ("readPixels", gl => Check.Equal("0,0,0,0", Pixel(gl, 1, 1), "pixel of the drawing buffer"), "0,255,0,255"),
                ("copyTexImage2D", gl =>
                {
                    gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
                    gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 0, 0, 8, 8, 0);
                }, "0,255,0,255"),
                ("blitFramebuffer", gl => gl.BlitFramebuffer(0, 0, 8, 8, 0, 0, 8, 8, GL_COLOR_BUFFER_BIT, GL_NEAREST), "0,0,0,0"),
            })
            {
                using (WebGLTurn.Enter())
                {
                    gl.BindFramebuffer(GL_FRAMEBUFFER, own);
                    gl.ClearColor(0, 1, 0, 1);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    gl.BindFramebuffer(GL_FRAMEBUFFER, null);
                    gl.ClearColor(1, 0, 0, 1);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, own);
                }

                var picture = new byte[256];
                Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32) && picture is [255, 0, 0, 255, ..], "a red picture");
                using WebGLTurn turn = WebGLTurn.Enter();
                read(gl);
                gl.BindFramebuffer(GL_READ_FRAMEBUFFER, own);
                Check.Equal(expected, Pixel(gl, 1, 1), $"pixel of the page's framebuffer after {what}");
                Check.Errors(gl);
            }
        }
    }

    /// <summary>
    /// A page can read from its canvas after the picture was shown, and finds nothing there. In Chromium, the picture stays on the
    /// screen all the same, also if the page around the canvas is painted again.
    /// </summary>
    private static void StaysOnTheScreen(WebGLDevice device)
    {
        foreach (bool isKept in new[] { false, true })
        {
            using WebGL2Context gl = device.CreateWebGL2Context(8, 8, new WebGLContextAttributes { Antialias = false, PreserveDrawingBuffer = isKept });
            using (WebGLTurn.Enter())
                gl.DrawingBufferColorSpace = WebGLColorSpace.DisplayP3;
            string found = isKept ? "0,51,102,255" : "0,0,0,0";
            foreach ((string what, Action read) in new (string, Action)[]
            {
                ("readPixels", () => Check.Equal(found, Pixel(gl, 1, 1), "pixel that the page reads")),
                ("toDataURL", () =>
                {
                    using Imaging.BBitmap picture = gl.CopyDrawingBuffer();
                    Check.Equal(isKept, picture.GetPixel(1, 1).A == 255, "a picture that the page gets");
                }),
                ("copyTexImage2D", () => gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 0, 0, 8, 8, 0)),
                ("two of them", () =>
                {
                    gl.CopyDrawingBuffer().Dispose();
                    Check.Equal(found, Pixel(gl, 1, 1), "pixel that the page reads after that");
                }),
                ("draws that fail", () =>
                {
                    gl.DrawArrays(GL_TRIANGLES, 0, 3);
                    Check.Equal(GL_INVALID_OPERATION, gl.GetError(), "error without a program");
                    Prepare(gl);
                    gl.DrawArrays(7, 0, 3);
                    Check.Equal(GL_INVALID_ENUM, gl.GetError(), "error for a mode that does not exist");
                    gl.DrawArrays(GL_TRIANGLES, 100_000, 3);
                    Check.Equal(GL_INVALID_OPERATION, gl.GetError(), "error for vertices that do not exist");
                    gl.DrawArrays(GL_TRIANGLES, 0, 0);
                    gl.UseProgram(null);
                }),
            })
            {
                using (WebGLTurn.Enter())
                {
                    gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
                    gl.Disable(GL_SCISSOR_TEST);
                    gl.ClearColor(0, 0.2f, 0.4f, 1);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                }

                var picture = new byte[256];
                Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a picture");
                byte[] first = [.. picture];
                long version = gl.Surface.ContentVersion;
                using (WebGLTurn.Enter())
                    read();
                Check.Equal(version, gl.Surface.ContentVersion, $"version after {what}");

                // Rows can be further apart this time.
                var other = new byte[7 * 40 + 32];
                for (int i = 0; i < 2; i++)
                {
                    Check.That(gl.Surface.TryCopyFrame(8, 8, other, 40), $"the picture after {what}");
                    for (int y = 0; y < 8; y++)
                        Check.That(other.AsSpan(y * 40, 32).SequenceEqual(first.AsSpan(y * 32, 32)), $"the same row {y} after {what}");
                }

                // The next picture begins with an empty buffer all the same.
                using (WebGLTurn.Enter())
                {
                    gl.Enable(GL_SCISSOR_TEST);
                    gl.Scissor(0, 0, 1, 1);
                    gl.ClearColor(1, 1, 1, 1);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                }

                Check.Equal(version + 1, gl.Surface.ContentVersion, $"version of the next picture after {what}");
                Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "the next picture");
                Check.Equal(255, picture[28 * 8], "pixel at the bottom left");
                Check.That(picture.AsSpan(0, 4).SequenceEqual(isKept ? first.AsSpan(0, 4) : [0, 0, 0, 0]), $"the rest of the next picture after {what}");
                using (WebGLTurn.Enter())
                    Check.Errors(gl);
            }

            gl.Resize(4, 4);
            var empty = new byte[64];
            Check.That(gl.Surface.TryCopyFrame(4, 4, empty, 16) && !empty.AsSpan().ContainsAnyExcept((byte)0), "an empty picture of another size");
        }
    }

    private static void FrameWithoutPainter(WebGLDevice device)
    {
        foreach (bool isKept in new[] { false, true })
        {
            using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, PreserveDrawingBuffer = isKept });
            long version = gl.Surface.ContentVersion;
            using (WebGLTurn.Enter())
            {
                gl.ClearColor(1, 0, 0, 1);
                gl.Clear(GL_COLOR_BUFFER_BIT);
            }

            gl.EndFrame();
            gl.EndFrame();
            using (WebGLTurn.Enter())
                Check.Equal(isKept ? "255,0,0,255" : "0,0,0,0", Pixel(gl, 1, 1), "pixel in the next frame");

            // A painter that comes late still gets the picture.
            var picture = new byte[256];
            Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32) && picture is [255, 0, 0, 255, ..], "a red picture");
            Check.Equal(version, gl.Surface.ContentVersion, "version, for nobody has seen another picture");
        }
    }

    /// <summary>
    /// A page writes linear numbers into a drawing buffer with sRGB, and the encoded ones are shown. Floating-point numbers are
    /// shown as they are, as far as a screen can.
    /// </summary>
    private static void OtherFormats(WebGLDevice device)
    {
        foreach (bool isSmooth in new[] { false, true })
        {
            using WebGL2Context gl = device.CreateWebGL2Context(8, 8, new WebGLContextAttributes { Antialias = isSmooth });
            foreach ((uint format, float[] color, string expected) in new (uint, float[], string)[]
            {
                (GL_RGBA8, [0.5f, 0.25f, 0, 1], "128 64 0 255"), (GL_SRGB8_ALPHA8, [0.5f, 0.25f, 0, 1], "188 137 0 255"), (GL_SRGB8_ALPHA8, [0.25f, 0, 0.25f, 0.5f], "137 0 137 128"),
                (GL_RGBA16F, [0.5f, 0.25f, 0, 1], "128 64 0 255"), (GL_RGBA16F, [7, -3, 1, 2], "255 0 255 255"), (GL_RGBA8, [1, 0, 0, 1], "255 0 0 255"),
            })
            {
                using (WebGLTurn.Enter())
                {
                    gl.GetExtension("EXT_color_buffer_float");
                    gl.DrawingBufferStorage(format, 3, 2);
                    gl.ClearColor(color[0], color[1], color[2], color[3]);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    Check.Errors(gl);
                }

                var picture = new byte[24];
                Check.Equal((3, 2), (gl.Surface.PixelWidth, gl.Surface.PixelHeight), "size");
                Check.That(gl.Surface.TryCopyFrame(3, 2, picture, 12), "a picture");
                Check.That(picture.Chunk(4).All(pixel => pixel.AsSpan().SequenceEqual(picture.AsSpan(0, 4))), "the same colour everywhere");
                Check.Equal(expected, string.Join(' ', picture[..4]), $"picture of [{string.Join(", ", color)}] with format 0x{format:X}{(isSmooth ? " and smooth edges" : "")}");
            }
        }
    }

    private static void SmoothEdges(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes());
        Check.That(gl.Attributes.Antialias, "smooth edges by default");
        var picture = new byte[256];
        using (WebGLTurn.Enter())
        {
            SetColor(gl, Prepare(gl), 1, 1, 1);
            Supply(gl, 0, [-1, -1, 1, -1, -1, 1]);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
        }

        Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a picture");
        Check.Equal(255, picture[28 * 8], "pixel at the bottom left");
        Check.That(Enumerable.Range(0, 64).Count(i => picture[i * 4] is > 0 and < 255) >= 7, "seven pixels or more that are covered in part");
        gl.CopyDrawingBuffer();

        // A page can choose how many of the samples it draws.
        using (WebGLTurn.Enter())
        {
            Prepare(gl);
            SetColor(gl, (WebGLProgram)gl.GetParameter(GL_CURRENT_PROGRAM).AsObject, 1, 1, 1);
            gl.Enable(GL_SAMPLE_COVERAGE);
            foreach ((float value, bool isInverted, int least, int most) in new[] { (1f, false, 255, 255), (0.5f, false, 100, 155), (0.5f, true, 100, 155), (0f, false, 0, 0), (0f, true, 255, 255) })
            {
                gl.SampleCoverage(value, isInverted);
                gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                int red = int.Parse(Pixel(gl, 4, 4).Split(',')[0]);
                Check.That(red >= least && red <= most, $"red from {least} to {most} with a coverage of {value}, inverted {isInverted}, and not {red}");
            }

            Check.Errors(gl);
        }

        gl.Resize(5, 7);
        Check.That(gl.Surface.TryCopyFrame(5, 7, picture, 32) && !picture.AsSpan(0, 20).ContainsAnyExcept((byte)0), "an empty picture of another size");
    }

    private static void AnotherThread(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using var hasDrawn = new ManualResetEventSlim();
        using var canEnd = new ManualResetEventSlim();
        var script = new Thread(() =>
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.ClearColor(1, 1, 1, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            hasDrawn.Set();
            canEnd.Wait();
        });
        script.Start();
        hasDrawn.Wait();
        var picture = new byte[256];
        bool isReady = gl.Surface.TryCopyFrame(8, 8, picture, 32);
        canEnd.Set();
        script.Join();
        Check.That(!isReady && picture[0] == 0, "no picture while the script is still drawing");
        Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32) && picture[0] == 255, "a picture afterwards");
    }

    /// <summary>A script must not notice that somebody copies its picture just now. It waits for the moment that takes.</summary>
    private static void ScriptWaits(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using var isReading = new ManualResetEventSlim();
            using var canEnd = new ManualResetEventSlim();
            var picture = new byte[256];
            bool isCopied = false;
            long version = gl.Surface.ContentVersion;
            using (WebGLTurn.Enter())
            {
                gl.ClearColor(1, 1, 1, 1);
                gl.Clear(GL_COLOR_BUFFER_BIT);
            }

            driver.WhileReading = () =>
            {
                driver.WhileReading = null;
                isReading.Set();

                // Long enough for the other thread to come here, and to fail if it does not wait.
                Thread.Sleep(100);
            };
            var painter = new Thread(() =>
            {
                // The painter may have a turn of its own that goes on.
                using WebGLTurn turn = WebGLTurn.Enter();
                isCopied = gl.Surface.TryCopyFrame(8, 8, picture, 32);
                canEnd.Wait();
            });
            painter.Start();
            isReading.Wait();
            using (WebGLTurn.Enter())
            {
                gl.ClearColor(0, 0, 1, 1);
                gl.Clear(GL_COLOR_BUFFER_BIT);
                Check.Equal("0,0,255,255", Pixel(gl, 1, 1), "pixel of the next picture");
                Check.Errors(gl);
            }

            canEnd.Set();
            painter.Join();
            Check.That(isCopied && picture[0] == 255, "the picture before");
            Check.Equal(version + 1, gl.Surface.ContentVersion, "version, because there is a new picture");
        }
    }

    private static void DisposeWaits(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        {
            WebGLContext gl = device.CreateContext();
            using var isReading = new ManualResetEventSlim();
            bool isCopied = false;
            driver.WhileReading = () =>
            {
                driver.WhileReading = null;
                isReading.Set();
                Thread.Sleep(100);
            };
            var painter = new Thread(() => isCopied = gl.Surface.TryCopyFrame(8, 8, new byte[256], 32));
            painter.Start();
            isReading.Wait();
            gl.Dispose();
            painter.Join();
            Check.That(isCopied, "a last picture");
        }

        Check.Equal(0, driver.Contexts, "contexts in the end");
    }

    /// <summary>
    /// In between, there is a context, but nothing in it that anybody could use. A painter never waits, because a
    /// window has other things to do.
    /// </summary>
    private static void ComesBack(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, Alpha = false }))
        {
            byte[] picture = [.. Enumerable.Repeat((byte)9, 256)];
            string script = "nothing";
            var scripts = new Thread(() =>
            {
                try
                {
                    using WebGLTurn turn = WebGLTurn.Enter();
                    gl.ClearColor(1, 1, 1, 1);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    script = $"error {gl.GetError()}";
                }
                catch (InvalidOperationException exception)
                {
                    script = exception.Message;
                }
            });
            using (WebGLTurn.Enter())
            {
                gl.GetExtension("WEBGL_lose_context");
                gl.LoseContext();
            }

            bool isCopied = true;
            driver.WhileStoring = () =>
            {
                driver.WhileStoring = null;
                var painter = new Thread(() => isCopied = gl.Surface.TryCopyFrame(8, 8, picture, 32));
                painter.Start();
                painter.Join();

                // Long enough for the other thread to come to the context, and to fail if it does not wait.
                scripts.Start();
                Thread.Sleep(100);
            };
            Check.That(gl.TryRestore(out string diagnostic), diagnostic);
            scripts.Join();
            Check.That(!isCopied && !picture.AsSpan().ContainsAnyExcept((byte)9), "no picture in between");
            Check.Equal("error 0", script, "what the script has seen");
            Check.That(gl.Surface.TryCopyFrame(8, 8, picture, 32), "a picture in the end");
            Check.Equal("255 255 255 255", string.Join(' ', picture[..4]), "a pixel that the script has drawn");
        }
    }

    private static void Alpha(WebGLDevice device)
    {
        foreach ((WebGLContextAttributes attributes, BSurfaceAlpha expected, string pixel) in new[]
        {
            (new WebGLContextAttributes { Antialias = false }, BSurfaceAlpha.Premultiplied, "102 51 0 102"),
            (new WebGLContextAttributes { Antialias = false, PremultipliedAlpha = false }, BSurfaceAlpha.Straight, "102 51 0 102"),
            (new WebGLContextAttributes { Antialias = false, Alpha = false }, BSurfaceAlpha.Opaque, "102 51 0 255"),
            (new WebGLContextAttributes { Antialias = false, Alpha = false, PremultipliedAlpha = false }, BSurfaceAlpha.Opaque, "102 51 0 255"),
        })
        {
            using WebGLContext gl = device.CreateContext(1, 1, attributes);
            using (WebGLTurn.Enter())
            {
                gl.ClearColor(0.4f, 0.2f, 0, 0.4f);
                gl.Clear(GL_COLOR_BUFFER_BIT);
            }

            var picture = new byte[4];
            gl.Surface.TryCopyFrame(1, 1, picture, 4);
            Check.Equal((expected, pixel), (gl.Surface.Alpha, string.Join(' ', picture)), $"alpha for {attributes}");
        }
    }

    /// <summary>What a driver cannot give becomes smaller, until it can (WebGL 1.0, 2.2).</summary>
    private static void TooLarge(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        {
            driver.MostPixels = 10_000;
            using WebGLContext gl = device.CreateContext(300, 200);
            Check.Equal((75, 50), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "a quarter of the size");
            using (WebGLTurn.Enter())
            {
                Check.Equal("0 0 75 50", string.Join(' ', gl.GetParameter(GL_VIEWPORT).AsIntegers), "viewport");
                Draw(gl);
                Check.Equal("255,0,0,255", Pixel(gl, 74, 49), "last pixel");
                Check.Errors(gl);
            }

            gl.Resize(100, 100);
            Check.Equal((100, 100), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "a size that fits");
        }
    }

    /// <summary>A page that asks with drawingBufferStorage gets a smaller one, too (2.2).</summary>
    private static void ByPage(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device, new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored, MaxBytesPerContext = 200_000 });
        using (device)
        using (WebGLContext gl = device.CreateContext(20, 10))
        {
            using (WebGLTurn.Enter())
            {
                Draw(gl);
                gl.DrawingBufferStorage(GL_RGBA8, 200, 300);
                Check.Errors(gl);
                Check.Equal((100, 150, "0,0,0,0"), (gl.DrawingBufferWidth, gl.DrawingBufferHeight, Pixel(gl, 19, 9)), "size and pixel if the budget is too small");

                driver.MostPixels = 1000;
                gl.DrawingBufferStorage(GL_RGBA8, 90, 100);
                Check.Errors(gl);
                Check.Equal((22, 25, "0,0,0,0"), (gl.DrawingBufferWidth, gl.DrawingBufferHeight, Pixel(gl, 19, 9)), "size and pixel if the driver has no memory");
                Check.Equal(22 * 25 * 8, gl.BytesInUse - 24, "memory, without that of the triangle");
                driver.MostPixels = long.MaxValue;
                gl.DrawingBufferStorage(GL_RGBA8, 30, 40);
                Check.Errors(gl);
                Check.Equal((30, 40), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "the size of the page");
            }

            // The canvas still has its size. Only another one changes the drawing buffer, or a new life.
            gl.Resize(20, 10);
            Check.Equal((30, 40), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size after the canvas got the size that it has");
            using (WebGLTurn.Enter())
            {
                gl.GetExtension("WEBGL_lose_context");
                gl.LoseContext();
            }

            Check.That(gl.TryRestore(out string diagnostic), diagnostic);
            Check.Equal((20, 10), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "size after a loss");

            // The driver has given up the old memory before it can say that there is not even some for one pixel.
            driver.MostPixels = 0;
            using (WebGLTurn.Enter())
            {
                gl.DrawingBufferStorage(GL_RGBA8, 2, 2);
                Check.That(gl.IsContextLost, "a lost context");
                Check.Errors(gl, 0x9242);
            }
        }

        Check.Equal(0, driver.Contexts, "contexts in the end");
    }
}
