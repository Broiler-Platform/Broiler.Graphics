using Broiler.Graphics.Imaging;
using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// The extensions that the cases in Scripts/cases leave out: the software driver of Chromium does not have them, or the
/// layer gives another answer, and has a reason for that (roadmap M8-11).
/// </summary>
internal static class ExtensionTests
{
    private const uint QueryCounterBits = 0x8864;
    private const uint TimeElapsed = 0x88BF;
    private const uint Timestamp = 0x8E28;
    private const uint GpuDisjoint = 0x8FBB;
    private const uint HalfFloatOes = 0x8D61;
    private const uint R16 = 0x822A;
    private const uint Rgb16 = 0x8054;
    private const uint Rgba16 = 0x805B;
    private const uint R16Snorm = 0x8F98;

    private const string Painter = "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, vec2(0.5)); }";

    /// <summary>The names of the eight formats with 16 bits, and what each of them has.</summary>
    private static readonly (uint Name, uint Layout, int Numbers, bool IsSigned)[] s_longFractions =
    [
        (R16, GL_RED, 1, false), (0x822C, GL_RG, 2, false), (Rgb16, GL_RGB, 3, false), (Rgba16, GL_RGBA, 4, false),
        (R16Snorm, GL_RED, 1, true), (0x8F99, GL_RG, 2, true), (0x8F9A, GL_RGB, 3, true), (0x8F9B, GL_RGBA, 4, true),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "extension: fractions with 16 bits in textures", LongFractions);
        WebGLDevices.Add(tests, "extension: fractions with 16 bits in framebuffers", LongColors);
        WebGLDevices.Add(tests, "extension: the clock of the graphics card", Clock);
        WebGLDevices.Add(tests, "extension: the name of the graphics card, if the host wants pages to know it", GraphicsCard);
        WebGLDevices.Add(tests, "extension: floating-point colours where Chromium differs", FloatColors);
        WebGLDevices.Add(tests, "extension: a driver that cannot mix colours with 32 bits", UnmixedColors);
        WebGLDevices.Add(tests, "extension: many draws where Chromium differs", ManyDraws);
        WebGLDevices.Add(tests, "extension: nothing happens after the context was lost", Lost);
        if (!OperatingSystem.IsWindows())
            tests.Add(("extension: the blocks of phones", PhoneBlocks));
    }

    private static void LongFractions(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        Prepare(gl, Vertex, Painter);
        BindNewTexture(gl);
        gl.TexImage2D(GL_TEXTURE_2D, 0, R16, 1, 1, 0, GL_RED, GL_UNSIGNED_SHORT, new byte[2]);
        Check.Errors(gl, GL_INVALID_VALUE);
        gl.TexStorage2D(GL_TEXTURE_2D, 1, R16, 1, 1);
        Check.Errors(gl, GL_INVALID_ENUM);
        Check.That(gl.GetExtension("EXT_texture_norm16") is not null, "the extension");

        foreach ((uint name, uint layout, int numbers, bool isSigned) in s_longFractions)
        {
            // A quarter, a half, three quarters and one
            ushort[] texel = [.. ((ushort[])(isSigned ? [0x2000, 0x4000, 0x6000, 0x7FFF] : [0x4000, 0x8000, 0xC000, 0xFFFF]))[..numbers]];
            uint type = isSigned ? GL_SHORT : GL_UNSIGNED_SHORT;
            string expected = string.Join(',', ((string[])["64", "128", "191", "255"])[..numbers].Concat(((string[])["0", "0", "0", "255"])[numbers..]));
            BindNewTexture(gl);
            gl.TexImage2D(GL_TEXTURE_2D, 0, name, 1, 1, 0, layout, type, MemoryMarshal.AsBytes(texel.AsSpan()));
            Check.Errors(gl);
            Check.Equal(expected, Draw(gl), $"an image of 0x{name:X}");

            BindNewTexture(gl);
            gl.TexStorage2D(GL_TEXTURE_2D, 2, name, 2, 2);
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 2, 2, layout, type, MemoryMarshal.AsBytes(((ushort[])[.. texel, .. texel, .. texel, .. texel]).AsSpan()));
            Check.Errors(gl);
            Check.Equal(expected, Draw(gl), $"fixed storage of 0x{name:X}");

            // Bytes are something else, and so are pictures.
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 1, layout, GL_UNSIGNED_BYTE, new byte[4]);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 1, layout, isSigned ? GL_UNSIGNED_SHORT : GL_SHORT, new byte[8]);
            Check.Errors(gl, GL_INVALID_OPERATION);
            using var picture = new BBitmap(1, 1);
            BindNewTexture(gl);
            gl.TexImage2D(GL_TEXTURE_2D, 0, name, layout, type, picture);
            Check.Errors(gl, GL_INVALID_VALUE);
        }
    }

    private static void LongColors(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.RenderbufferStorage(GL_RENDERBUFFER, Rgba16, 4, 4);
        gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
        gl.RenderbufferStorage(GL_RENDERBUFFER, Rgba16, 4, 4);
        Check.Errors(gl, GL_INVALID_OPERATION, GL_INVALID_ENUM);
        gl.GetExtension("EXT_texture_norm16");
        WebGLFramebuffer framebuffer = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        foreach ((uint name, uint layout, int numbers, bool isSigned) in s_longFractions)
        {
            // Three numbers, or numbers with a sign, are not for drawing.
            bool isColor = !isSigned && numbers != 3;
            string label = $"with 0x{name:X}";
            WebGLTexture texture = BindNewTexture(gl);
            gl.TexStorage2D(GL_TEXTURE_2D, 3, name, 4, 4);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            Check.Equal(isColor ? GL_FRAMEBUFFER_COMPLETE : GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"status {label}");
            gl.GenerateMipmap(GL_TEXTURE_2D);
            gl.RenderbufferStorage(GL_RENDERBUFFER, name, 4, 4);
            Check.Errors(gl, isColor ? [] : [GL_INVALID_OPERATION, GL_INVALID_ENUM]);
            if (!isColor)
                continue;

            gl.ClearColor(0.25f, 0.5f, 0.75f, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            int[] expected = [16384, 32768, 49151, 65535];
            Span<ushort> pixel = new ushort[4], own = new ushort[numbers];
            gl.ReadPixels(1, 1, 1, 1, GL_RGBA, GL_UNSIGNED_SHORT, MemoryMarshal.AsBytes(pixel));
            gl.ReadPixels(1, 1, 1, 1, layout, GL_UNSIGNED_SHORT, MemoryMarshal.AsBytes(own));
            for (int i = 0; i < 4; i++)
            {
                int wanted = i < numbers ? expected[i] : i == 3 ? 65535 : 0;
                Check.That(Math.Abs(pixel[i] - wanted) <= 1, $"{wanted} for number {i} {label}, and not {pixel[i]}");
                Check.That(i >= numbers || own[i] == pixel[i], $"the same number {i} in the format's own layout {label}");
            }

            Check.Equal(string.Join(',', ((string[])["64", "128", "191", "255"])[..numbers].Concat(((string[])["0", "0", "0", "255"])[numbers..])), Pixel(gl, 1, 1), $"bytes {label}");
            Check.Equal((layout, GL_UNSIGNED_SHORT), ((uint)gl.GetParameter(GL_IMPLEMENTATION_COLOR_READ_FORMAT).AsNumber, (uint)gl.GetParameter(GL_IMPLEMENTATION_COLOR_READ_TYPE).AsNumber), $"reading {label}");
            Check.Equal((16.0, (double)GL_UNSIGNED_NORMALIZED),
                (gl.GetParameter(GL_RED_BITS).AsNumber, gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE).AsNumber), $"bits and kind {label}");
            Check.Errors(gl);
            gl.ReadPixels(1, 1, 1, 1, GL_RGBA, GL_FLOAT, new byte[16]);
            Check.Errors(gl, GL_INVALID_OPERATION);
        }

        // Of copies, the numbers have to be there, with as many bits and of the same kind.
        gl.GetExtension("EXT_color_buffer_float");
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, NewColors(gl, Rgba16), 0);
        foreach ((uint name, uint error) in new[] { (R16, 0u), (Rgb16, 0u), (Rgba16, 0u), (R16Snorm, GL_INVALID_ENUM), (GL_RGBA8, GL_INVALID_OPERATION), (GL_RGBA16F, GL_INVALID_OPERATION), (GL_RGBA, GL_INVALID_OPERATION) })
        {
            BindNewTexture(gl);
            gl.CopyTexImage2D(GL_TEXTURE_2D, 0, name, 0, 0, 4, 4, 0);
            Check.Errors(gl, error == 0 ? [] : [error]);
        }

        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, NewColors(gl, GL_RGBA16F), 0);
        BindNewTexture(gl);
        gl.CopyTexImage2D(GL_TEXTURE_2D, 0, Rgba16, 0, 0, 4, 4, 0);
        Check.Errors(gl, GL_INVALID_OPERATION);
    }

    private static void GraphicsCard(WebGLDevice device)
    {
        const uint UnmaskedVendor = 0x9245, UnmaskedRenderer = 0x9246;
        foreach (bool isWebGL2 in new[] { false, true })
        {
            using WebGLContext gl = isWebGL2 ? device.CreateWebGL2Context() : device.CreateContext();
            using WebGLTurn turn = WebGLTurn.Enter();
            foreach (uint name in new[] { UnmaskedVendor, UnmaskedRenderer })
            {
                Check.That(gl.GetParameter(name).Kind == WebGLValueKind.Null, "nothing for a page that has not asked for the extension");
                Check.Equal(GL_INVALID_ENUM, gl.GetError(), "error");
            }

            // No other answer gives it away.
            foreach (uint name in new[] { GL_VENDOR, GL_RENDERER, GL_VERSION, GL_SHADING_LANGUAGE_VERSION })
                Check.That(!gl.GetParameter(name).AsString!.Contains(device.Model.Split(' ')[0], StringComparison.OrdinalIgnoreCase), $"no name in 0x{name:X}");

            Check.That(gl.GetExtension("WEBGL_debug_renderer_info") is not null, "the extension");
            Check.Equal(device.Maker, gl.GetParameter(UnmaskedVendor).AsString, "maker");
            Check.Equal(device.Model, gl.GetParameter(UnmaskedRenderer).AsString, "model");
            Check.That(device.Model.Length > 0 && device.Description.Contains(device.Model, StringComparison.Ordinal), "a name");
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// Times are there in a later turn, and never in the same one. How long something takes is up to the computer, but what
    /// comes later has a later time.
    /// </summary>
    private static void Clock(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context(64, 64);
        WebGLQuery duration, first, second;
        double start;
        using (WebGLTurn.Enter())
        {
            duration = gl.CreateQuery();
            (first, second) = (gl.CreateQuery(), gl.CreateQuery());
            gl.BeginQuery(TimeElapsed, duration);
            gl.GetParameter(Timestamp);
            gl.GetQuery(TimeElapsed, GL_CURRENT_QUERY);
            gl.QueryCounter(first, Timestamp);
            Check.Errors(gl, GL_INVALID_ENUM, GL_INVALID_OPERATION);
            Check.That(gl.GetExtension("EXT_disjoint_timer_query_webgl2") is not null, "the extension");

            Check.That(gl.GetQuery(TimeElapsed, QueryCounterBits).AsNumber >= 30, "enough bits for a duration");
            Check.That(gl.GetQuery(Timestamp, QueryCounterBits).AsNumber is 0 or >= 30, "enough bits for a time, or none");
            Check.Equal((WebGLValueKind.Null, WebGLValueKind.Null), (gl.GetQuery(TimeElapsed, GL_CURRENT_QUERY).Kind, gl.GetQuery(Timestamp, GL_CURRENT_QUERY).Kind), "active queries");
            Check.Equal(WebGLValueKind.Boolean, gl.GetParameter(GpuDisjoint).Kind, "whether something has disturbed the clock");
            start = gl.GetParameter(Timestamp).AsNumber;

            gl.QueryCounter(first, Timestamp);
            gl.BeginQuery(TimeElapsed, duration);
            Check.That(gl.GetQuery(TimeElapsed, GL_CURRENT_QUERY).AsObject == duration, "the query that measures");

            // One can look at the samples at the same time.
            WebGLQuery samples = gl.CreateQuery();
            gl.BeginQuery(GL_ANY_SAMPLES_PASSED, samples);
            Prepare(gl);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            gl.EndQuery(GL_ANY_SAMPLES_PASSED);
            Check.Errors(gl);
            gl.BeginQuery(TimeElapsed, second);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.BeginQuery(Timestamp, second);
            Check.Errors(gl, GL_INVALID_ENUM);
            gl.QueryCounter(duration, Timestamp);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.QueryCounter(second, TimeElapsed);
            Check.Errors(gl, GL_INVALID_ENUM);
            gl.EndQuery(TimeElapsed);
            gl.QueryCounter(second, Timestamp);
            gl.Finish();
            Check.That(gl.AwaitsAnswer && !IsReady(duration) && !IsReady(second), "no answer in the same turn");
            gl.BeginQuery(TimeElapsed, second);
            Check.Errors(gl, GL_INVALID_OPERATION);
            gl.QueryCounter(duration, Timestamp);
            Check.Errors(gl, GL_INVALID_OPERATION);
        }

        for (int tries = 0; tries < 100; tries++)
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.Finish();
            if (!IsReady(duration) || !IsReady(first) || !IsReady(second))
                continue;

            (double elapsed, double from, double to) = (ResultOf(duration), ResultOf(first), ResultOf(second));
            double now = gl.GetParameter(Timestamp).AsNumber;
            Check.That(elapsed > 0 && start <= from && from < to && to <= now, $"times in their order, and not {start}, {from}, {to}, {now}");
            Check.That(elapsed <= to - from, $"a duration of at most {to - from}, and not {elapsed}");

            // More than 32 bits of nanoseconds are only four seconds.
            Check.That(now <= 1L << 53 && now == Math.Truncate(now), "a whole number that scripts can have");
            Check.Errors(gl);
            return;
        }

        Check.That(false, "an answer after so many turns");

        bool IsReady(WebGLQuery query) => gl.GetQueryParameter(query, GL_QUERY_RESULT_AVAILABLE).AsBoolean;

        double ResultOf(WebGLQuery query) => gl.GetQueryParameter(query, GL_QUERY_RESULT).AsNumber;
    }

    private static void FloatColors(WebGLDevice device)
    {
        using (WebGLContext gl = device.CreateContext())
        using (WebGLTurn.Enter())
        {
            // Not every driver can draw into three floating-point numbers, so no page is to rely on it.
            gl.GetExtension("OES_texture_float");
            gl.GetExtension("OES_texture_half_float");
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            foreach (uint type in new[] { GL_FLOAT, HalfFloatOes })
            {
                WebGLTexture texture = BindNewTexture(gl);
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 2, 2, 0, GL_RGB, type);
                gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
                Check.Equal(GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"status with three numbers of type 0x{type:X}");
            }

            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGB16F, 2, 2);
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, renderbuffer);
            Check.Equal((double)GL_RGB16F, gl.GetRenderbufferParameter(GL_RENDERBUFFER, GL_RENDERBUFFER_INTERNAL_FORMAT).AsNumber, "the name of the format");
            Check.Equal(GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), "status with three halves in a renderbuffer");
            Check.Errors(gl);
        }

        // Renderbuffers are possible with the extension for them alone, and so is reading them.
        foreach ((string extension, uint format) in new[] { ("EXT_color_buffer_half_float", GL_RGBA16F), ("WEBGL_color_buffer_float", GL_RGBA32F) })
        {
            using WebGLContext gl = device.CreateContext();
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.GetExtension(extension);
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorage(GL_RENDERBUFFER, format, 2, 2);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, renderbuffer);
            gl.ClearColor(-4, 0.5f, 3, 2);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            var pixel = new float[4];
            gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_FLOAT, MemoryMarshal.AsBytes(pixel.AsSpan()));
            Check.Errors(gl);
            Check.Equal("-4 0.5 3 2", string.Join(' ', pixel.Select(it => it.ToString(System.Globalization.CultureInfo.InvariantCulture))), $"a pixel with {extension}");
        }

        using WebGL2Context other = device.CreateWebGL2Context();
        using (WebGLTurn.Enter())
        {
            other.GetExtension("EXT_color_buffer_half_float");
            Check.Equal((double)GL_UNSIGNED_NORMALIZED, other.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_BACK, GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE).AsNumber, "the kind of bytes");
            other.DrawingBufferStorage(GL_RGBA16F, 4, 4);
            Check.Equal((double)GL_FLOAT, other.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_BACK, GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE).AsNumber, "the kind of halves");
            Check.Errors(other);
        }
    }

    /// <summary>
    /// Some phones have no <c>EXT_float_blend</c>. Then a draw is an error if it would mix a colour that has 32 bits for each
    /// number. Every desktop OpenGL can do it, so there is nothing to hide.
    /// </summary>
    private static void UnmixedColors(WebGLDevice real)
    {
        StandInDriver.Before(real, out WebGLDevice device, hides: ["GL_EXT_float_blend"]);
        using (device)
        using (WebGL2Context gl = device.CreateWebGL2Context())
        using (WebGLTurn.Enter())
        {
            bool canMix = device.IsDesktop;
            Check.Equal(canMix, gl.GetExtension("EXT_float_blend") is not null, "whether there is the extension");
            gl.GetExtension("EXT_color_buffer_float");
            gl.GetExtension("OES_draw_buffers_indexed");
            Prepare(gl, "#version 300 es\nlayout(location = 0) in vec4 position; void main() { gl_Position = position; }",
                "#version 300 es\nprecision highp float; layout(location = 0) out vec4 a; layout(location = 1) out vec4 b; void main() { a = b = vec4(1); }");
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            foreach ((uint place, uint format) in new[] { (GL_COLOR_ATTACHMENT0, GL_RGBA16F), (GL_COLOR_ATTACHMENT1, GL_R32F) })
            {
                WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
                gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
                gl.RenderbufferStorage(GL_RENDERBUFFER, format, 4, 4);
                gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, renderbuffer);
            }

            gl.DrawBuffers([GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT1]);
            Draws(true, "no blending");
            gl.Enable(GL_BLEND);
            Draws(canMix, "blending");
            gl.DrawBuffers([GL_COLOR_ATTACHMENT0]);
            Draws(true, "blending of halves alone");
            gl.DrawBuffers([GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT1]);
            gl.Disablei(GL_BLEND, 1);
            Draws(true, "blending for the halves");
            gl.Disablei(GL_BLEND, 0);
            gl.Enablei(GL_BLEND, 1);
            Draws(canMix, "blending for the 32 bits");

            void Draws(bool isFine, string what)
            {
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                Check.Equal(isFine ? 0u : GL_INVALID_OPERATION, gl.GetError(), $"error with {what}");
            }
        }
    }

    private static void ManyDraws(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("WEBGL_multi_draw");
        WebGLProgram program = Prepare(gl, "#extension GL_ANGLE_multi_draw : require\nattribute vec4 position; void main() { gl_Position = position + float(gl_DrawID); }", Fragment);

        // The number of the draw is no uniform that a page could find or set.
        Check.Equal(1.0, gl.GetProgramParameter(program, GL_ACTIVE_UNIFORMS).AsNumber, "active uniforms");
        Check.Equal("colour", gl.GetActiveUniform(program, 0)!.Name, "the name of the only one");
        Check.That(gl.GetUniformLocation(program, "gl_DrawID") is null && gl.GetUniformLocation(program, "draw") is null, "no place for the number of the draw");
        Check.Errors(gl);

        // A list has no end that a large offset could wrap around.
        gl.MultiDrawArrays(GL_TRIANGLES, [0], 1UL << 32, [3], 0, 1);
        gl.MultiDrawArrays(GL_TRIANGLES, [0], 0, [3], ulong.MaxValue, 1);
        Check.Errors(gl, GL_INVALID_OPERATION);

        // An offset below 0 is a wrong value, as it is for drawElements.
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
        gl.MultiDrawElements(GL_TRIANGLES, [3, 3], 0, GL_UNSIGNED_BYTE, [0, -3], 0, 2);
        Check.Errors(gl, GL_INVALID_VALUE);

        // A page needs the extension, even if it can get at the method through another context.
        using WebGLContext without = device.CreateContext();
        without.MultiDrawArrays(GL_TRIANGLES, [0], 0, [3], 0, 1);
        Check.Errors(without, GL_INVALID_OPERATION);
    }

    private static void Lost(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        Prepare(gl);
        WebGLQuery query = gl.CreateQuery();
        Check.Equal("ldr", gl.GetSupportedProfiles()[0], "the profile that every driver has");
        gl.LoseContext();
        Check.Equal(0, gl.GetSupportedProfiles().Count, "profiles of a lost context");
        gl.MultiDrawArrays(GL_TRIANGLES, [], 0, [], 0, -1);
        gl.MultiDrawElements(GL_TRIANGLES, [], 0, 0, [], 0, -1);
        gl.MultiDrawArraysInstanced(GL_TRIANGLES, [], 0, [], 0, [], 0, -1);
        gl.MultiDrawElementsInstanced(GL_TRIANGLES, [], 0, 0, [], 0, [], 0, -1);
        gl.Enablei(0, uint.MaxValue);
        gl.Disablei(0, uint.MaxValue);
        gl.BlendEquationi(uint.MaxValue, 0);
        gl.BlendEquationSeparatei(uint.MaxValue, 0, 0);
        gl.BlendFunci(uint.MaxValue, 0, 7);
        gl.BlendFuncSeparatei(uint.MaxValue, 0, 7, 0, 7);
        gl.ColorMaski(uint.MaxValue, true, true, true, true);
        gl.QueryCounter(query, 0);
        Check.Equal(WebGLValueKind.Null, gl.GetQuery(TimeElapsed, QueryCounterBits).Kind, "an answer of a lost context");
        Check.Errors(gl, 0x9242);
    }

    /// <summary>
    /// The driver here unpacks these blocks itself, as those of PCs do. If it hides the formats of PCs, the layer takes it for
    /// one of a phone, and offers them.
    /// </summary>
    private static void PhoneBlocks()
    {
        if (WebGLDevices.Get(WebGLNativeApi.OpenGLES) is not { } real)
            return;

        // One colour for all texels: the brightest red, with 2 added to each number. As sRGB, the two others are nearly nothing.
        byte[] red = [0xF8, 0, 0, 2, 0, 0, 0, 0], half = [0x83, 0x10, 0, 0, 0, 0, 0, 0], eleven = [0x80, 0, 0, 0, 0, 0, 0, 0], signed = [0x40, 0, 0, 0, 0, 0, 0, 0];
        (uint Format, byte[] Block, string Color)[] blocks =
        [
            (GL_COMPRESSED_R11_EAC, eleven, "128,0,0,255"), (GL_COMPRESSED_SIGNED_R11_EAC, signed, "127,0,0,255"),
            (GL_COMPRESSED_RG11_EAC, [.. eleven, .. eleven], "128,128,0,255"), (GL_COMPRESSED_SIGNED_RG11_EAC, [.. signed, .. signed], "127,127,0,255"),
            (GL_COMPRESSED_RGB8_ETC2, red, "255,2,2,255"), (GL_COMPRESSED_SRGB8_ETC2, red, "255,0,0,255"),
            (GL_COMPRESSED_RGB8_PUNCHTHROUGH_ALPHA1_ETC2, red, "255,2,2,255"), (GL_COMPRESSED_SRGB8_PUNCHTHROUGH_ALPHA1_ETC2, red, "255,0,0,255"),
            (GL_COMPRESSED_RGBA8_ETC2_EAC, [.. half, .. red], "255,2,2,128"), (GL_COMPRESSED_SRGB8_ALPHA8_ETC2_EAC, [.. half, .. red], "255,0,0,128"),
        ];
        StandInDriver.Before(real, out WebGLDevice device, hides: ["GL_EXT_texture_compression_s3tc", "GL_EXT_texture_compression_dxt1", "GL_EXT_texture_compression_s3tc_srgb", "GL_KHR_texture_compression_astc_ldr"]);
        using (device)
        {
            foreach (bool isWebGL2 in new[] { false, true })
            {
                using WebGLContext gl = isWebGL2 ? device.CreateWebGL2Context() : device.CreateContext();
                using WebGLTurn turn = WebGLTurn.Enter();
                Prepare(gl, Vertex, Painter);
                BindNewTexture(gl);
                gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, GL_COMPRESSED_RGB8_ETC2, 4, 4, 0, red);
                Check.Errors(gl, GL_INVALID_ENUM);
                Check.That(gl.GetExtension("WEBGL_compressed_texture_s3tc") is null && gl.GetExtension("WEBGL_compressed_texture_etc") is not null, "only the formats of phones");
                Check.That(gl.GetExtension("WEBGL_compressed_texture_astc") is null, "nothing that the driver does not have");
                foreach ((uint format, byte[] block, string color) in blocks)
                {
                    BindNewTexture(gl);
                    gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, format, 4, 4, 0, block);
                    Check.Errors(gl);
                    Check.Equal(color, Draw(gl), $"a block of 0x{format:X}");

                    // These formats take any size, and fill up the last blocks. Parts begin at a block, and end at one or at the edge.
                    gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, format, 5, 3, 0, (byte[])[.. block, .. block]);
                    gl.CompressedTexSubImage2D(GL_TEXTURE_2D, 0, 4, 0, 1, 3, format, block);
                    Check.Errors(gl);
                    gl.CompressedTexSubImage2D(GL_TEXTURE_2D, 0, 4, 0, 1, 2, format, block);
                    gl.CompressedTexSubImage2D(GL_TEXTURE_2D, 0, 1, 0, 4, 3, format, block);
                    Check.Errors(gl, GL_INVALID_OPERATION);
                    Check.Equal(color, Draw(gl), $"blocks of 0x{format:X} with an edge");
                }

                if (gl is not WebGL2Context gl2)
                    continue;

                // Layers can have them, but no third dimension.
                var bytes = new Memory(new byte[16]);
                foreach ((uint target, uint[] errors) in new[] { (GL_TEXTURE_2D_ARRAY, []), (GL_TEXTURE_3D, new[] { GL_INVALID_OPERATION }) })
                {
                    gl2.BindTexture(target, gl2.CreateTexture());
                    gl2.CompressedTexImage3D(target, 0, GL_COMPRESSED_RGB8_ETC2, 4, 4, 2, 0, bytes, 0);
                    Check.Errors(gl2, errors);
                }
            }
        }
    }

    private static WebGLTexture BindNewTexture(WebGLContext gl)
    {
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        return texture;
    }

    private static WebGLTexture NewColors(WebGL2Context gl, uint format)
    {
        WebGLTexture texture = BindNewTexture(gl);
        gl.TexStorage2D(GL_TEXTURE_2D, 1, format, 4, 4);
        return texture;
    }

    /// <summary>What the painter makes of the texture that is bound. Without one, the middle would stay violet.</summary>
    private static string Draw(WebGLContext gl)
    {
        gl.ClearColor(1, 0, 1, 0);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        return Pixel(gl, 4, 4);
    }
}
