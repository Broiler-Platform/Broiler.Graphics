using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>How much memory and how many contexts a page can have (roadmap M3-13).</summary>
internal static class BudgetTests
{
    private const int Side = 256;
    private const long Pixels = Side * Side;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "budget: counts what the page has asked for", Counts);
        WebGLDevices.Add(tests, "budget: counts every buffer behind a drawing buffer", CountsDrawingBuffers);
        WebGLDevices.Add(tests, "budget: counts what WebGL 2 adds", CountsWebGL2);
        WebGLDevices.Add(tests, "budget: too much in WebGL 2 is an error, too", TooMuchOfWebGL2);
        WebGLDevices.Add(tests, "budget: exactly enough is enough", ExactlyEnough);
        WebGLDevices.Add(tests, "budget: too much is an error, and nothing changes", TooMuch);
        WebGLDevices.Add(tests, "budget: what is refused takes nothing", Refused);
        WebGLDevices.Add(tests, "budget: a framebuffer keeps the memory of what is deleted", Held);
        WebGLDevices.Add(tests, "budget: so do vertex arrays and transform feedback", HeldBuffers);
        WebGLDevices.Add(tests, "budget: and the driver's framebuffer, while the page's one is wrong", HeldByDriver);
        WebGLDevices.Add(tests, "budget: what is forgotten makes room", MakesRoom);
        WebGLDevices.Add(tests, "budget: and so does a whole context", ContextMakesRoom);
        WebGLDevices.Add(tests, "budget: an operation goes on in its own context after that", GoesOnInOwnContext);
        WebGLDevices.Add(tests, "budget: contexts share it", Shared);
        WebGLDevices.Add(tests, "budget: a drawing buffer becomes smaller", SmallerDrawingBuffer);
        WebGLDevices.Add(tests, "budget: too many contexts", TooManyContexts);
        WebGLDevices.Add(tests, "budget: a lost context waits until there is room", WaitsForRoom);
        WebGLDevices.Add(tests, "budget: a context in use on another thread stays", InUseElsewhere);
        tests.Add(("budget: only sensible numbers", () =>
        {
            Check.Throws<ArgumentOutOfRangeException>(() => new WebGLBudget(0, 1));
            Check.Throws<ArgumentOutOfRangeException>(() => new WebGLBudget(1, 0));
        }));
    }

    private static void Counts(WebGLDevice device)
    {
        // 8 x 8 pixels with four bytes for the colour and four for the depth
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        Check.Equal(8 * 8 * 8, gl.BytesInUse, "memory of the drawing buffer");
        long before = gl.BytesInUse;

        WebGLBuffer buffer = gl.CreateBuffer();
        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        gl.BufferData(GL_ARRAY_BUFFER, 1000, GL_STATIC_DRAW);
        Expect(1000, "a buffer");
        gl.BufferData(GL_ARRAY_BUFFER, new byte[300], GL_STATIC_DRAW);
        Expect(300, "a smaller one in its place");
        gl.BufferSubData(GL_ARRAY_BUFFER, 0, new byte[300]);
        gl.DeleteBuffer(buffer);
        Expect(0, "no buffer");

        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, Side, Side, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        Expect(Pixels * 4, "a texture");
        gl.GenerateMipmap(GL_TEXTURE_2D);
        Expect(((Pixels * 4) - 1) / 3 * 4, "with its smaller versions");
        gl.GenerateMipmap(GL_TEXTURE_2D);
        Expect(((Pixels * 4) - 1) / 3 * 4, "with new smaller versions");
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_LUMINANCE, Side, Side, 0, GL_LUMINANCE, GL_UNSIGNED_BYTE);
        Expect(Pixels + ((Pixels - 1) / 3 * 4), "with less on the first level");
        gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 0, 0, 10, 10, 0);
        Expect(300 + ((Pixels - 1) / 3 * 4), "a copy");
        gl.DeleteTexture(texture);
        Expect(0, "no texture");

        WebGLTexture cube = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_CUBE_MAP, cube);
        for (uint side = 0; side < 6; side++)
            gl.TexImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + side, 0, GL_RGB, 2, 2, 0, GL_RGB, GL_UNSIGNED_SHORT_5_6_5);
        gl.GenerateMipmap(GL_TEXTURE_CUBE_MAP);
        Expect(6 * (4 + 1) * 2, "a cube with its smaller versions");
        gl.GetExtension("WEBGL_compressed_texture_s3tc");
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, 0x83F3, 8, 4, 0, new byte[32]);
        Expect((6 * (4 + 1) * 2) + 32, "a compressed texture");
        for (int i = 0; i < 2; i++)
            gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, 0x83F3, 4, 4, 0, new byte[16]);
        Expect((6 * (4 + 1) * 2) + 16, "a smaller one in its place");
        gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, 0x83F3, 8, 4, 0, new byte[32]);

        WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
        gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 10, 10);
        gl.RenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_STENCIL, 10, 10);
        Expect((6 * (4 + 1) * 2) + 32 + 400, "a renderbuffer");
        gl.DeleteRenderbuffer(renderbuffer);
        Expect((6 * (4 + 1) * 2) + 32, "no renderbuffer");
        Check.Errors(gl);

        void Expect(long bytes, string what) => Check.Equal(before + bytes, gl.BytesInUse, $"memory for {what}");
    }

    private static void CountsDrawingBuffers(WebGLDevice device)
    {
        // Four bytes for the colours, and four for depth and stencil together. Drivers keep the other combinations in as
        // many. With smooth edges, each sample has all of that, and there is one more buffer for the finished picture.
        int samples = device.Limits.Samples;
        foreach ((bool depth, bool stencil, bool isSmooth, int bytes) in new[]
        {
            (false, false, false, 4), (true, false, false, 8), (false, true, false, 8), (true, true, false, 8),
            (false, false, true, (4 * samples) + 4), (true, true, true, (8 * samples) + 4),
        })
        {
            using WebGLContext gl = device.CreateContext(10, 3, new WebGLContextAttributes { Depth = depth, Stencil = stencil, Antialias = isSmooth, Alpha = false });
            Check.Equal(10 * 3 * (long)bytes, gl.BytesInUse, $"memory with depth {depth}, stencil {stencil} and smooth edges {isSmooth}");
        }
    }

    private static void CountsWebGL2(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        long before = gl.BytesInUse;
        gl.GetExtension("WEBGL_compressed_texture_s3tc");
        gl.GetExtension("EXT_color_buffer_float");
        foreach ((string what, uint target, Action make, long bytes) in new (string, uint, Action, long)[]
        {
            ("four levels at once", GL_TEXTURE_2D, () => gl.TexStorage2D(GL_TEXTURE_2D, 4, GL_RGBA8, 8, 8), (64 + 16 + 4 + 1) * 4),
            ("a cube", GL_TEXTURE_CUBE_MAP, () => gl.TexStorage2D(GL_TEXTURE_CUBE_MAP, 2, GL_RG8, 4, 4), 6 * (16 + 4) * 2),
            ("fixed storage in the place of four levels", GL_TEXTURE_2D, () =>
            {
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 8, 8, 0, GL_RGBA, GL_UNSIGNED_BYTE);
                gl.GenerateMipmap(GL_TEXTURE_2D);
                gl.TexStorage2D(GL_TEXTURE_2D, 1, GL_RGBA8, 2, 2);
            }, 2 * 2 * 4),
            ("slices, which become fewer with each level", GL_TEXTURE_3D, () => gl.TexStorage3D(GL_TEXTURE_3D, 3, GL_R8, 4, 4, 4), 64 + 8 + 1),
            ("layers, which do not", GL_TEXTURE_2D_ARRAY, () => gl.TexStorage3D(GL_TEXTURE_2D_ARRAY, 2, GL_R32F, 4, 4, 5), (80 + 20) * 4),
            ("blocks", GL_TEXTURE_2D_ARRAY, () => gl.TexStorage3D(GL_TEXTURE_2D_ARRAY, 4, 0x83F3, 8, 8, 2), 2 * (64 + 16 + 16 + 16)),
            ("an image with slices and its smaller versions", GL_TEXTURE_3D, () =>
            {
                gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA8, 4, 4, 4, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IWebGLClientMemory?)null);
                gl.GenerateMipmap(GL_TEXTURE_3D);
            }, (64 + 8 + 1) * 4),
        })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(target, texture);
            make();
            Expect(bytes, what);
            gl.DeleteTexture(texture);
            Expect(0, $"nothing after {what}");
        }

        gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
        gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, 4, GL_RGBA8, 10, 10);
        Expect(1600, "four samples");
        gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, 0, GL_RGBA16F, 10, 10);
        Expect(800, "no samples, but more bits");
        gl.DeleteRenderbuffer((WebGLRenderbuffer)gl.GetParameter(GL_RENDERBUFFER_BINDING).AsObject);

        // A buffer counts once, in however many places it is.
        WebGLBuffer buffer = gl.CreateBuffer();
        gl.BindBufferBase(GL_UNIFORM_BUFFER, 2, buffer);
        gl.BindBuffer(GL_COPY_READ_BUFFER, buffer);
        gl.BufferData(GL_COPY_READ_BUFFER, 100, GL_STATIC_READ);
        Expect(100, "a buffer");
        gl.DeleteBuffer(buffer);
        Expect(0, "no buffer");
        gl.CreateSampler();
        gl.CreateQuery();
        gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
        Expect(0, "objects without memory");

        // Half of the eight bytes for each pixel are the depth.
        gl.DrawingBufferStorage(GL_RGBA16F, 8, 8);
        Expect(8 * 8 * 4, "a drawing buffer with more bits");
        gl.DrawingBufferStorage(GL_SRGB8_ALPHA8, 8, 8);
        Expect(0, "a drawing buffer in sRGB");
        Check.Errors(gl);

        void Expect(long bytes, string what) => Check.Equal(before + bytes, gl.BytesInUse, $"memory for {what}");
    }

    private static void TooMuchOfWebGL2(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device, new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored, MaxBytesPerContext = 300_000 });
        using (device)
        using (WebGL2Context gl = device.CreateWebGL2Context())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.GetExtension("EXT_color_buffer_float");
            long before = gl.BytesInUse;

            // The budget says no, and then the driver does.
            foreach (bool isDriver in new[] { false, true })
            {
                driver.IsOutOfMemory = isDriver;
                int side = isDriver ? 4 : 64;
                gl.BindTexture(GL_TEXTURE_3D, gl.CreateTexture());
                gl.TexStorage3D(GL_TEXTURE_3D, 1, GL_RGBA8, side, side, side);
                Check.Errors(gl, GL_OUT_OF_MEMORY);
                gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA8, side, side, side, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IWebGLClientMemory?)null);
                Check.Errors(gl, GL_OUT_OF_MEMORY);
                gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
                gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, 4, GL_RGBA8, side * 4, side * 4);
                Check.Errors(gl, GL_OUT_OF_MEMORY);
                gl.BindBuffer(GL_UNIFORM_BUFFER, gl.CreateBuffer());
                gl.BufferData(GL_UNIFORM_BUFFER, isDriver ? 16 : 1_000_000, GL_STATIC_DRAW);
                Check.Errors(gl, GL_OUT_OF_MEMORY);
                Check.Equal(before, gl.BytesInUse, "memory after all of that");

                // The texture can still get storage that fits.
                driver.IsOutOfMemory = false;
                Check.Equal(false, gl.GetTexParameter(GL_TEXTURE_3D, GL_TEXTURE_IMMUTABLE_FORMAT).AsBoolean, "fixed storage");
                gl.TexStorage3D(GL_TEXTURE_3D, 1, GL_RGBA8, 4, 4, 4);
                Check.Errors(gl);
                Check.Equal(before + 256, gl.BytesInUse, "memory of the texture");
                gl.DeleteTexture((WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_3D).AsObject);
            }

            // A drawing buffer becomes smaller instead.
            gl.DrawingBufferStorage(GL_RGBA16F, 200, 200);
            Check.Errors(gl);
            Check.Equal((100, 100, GL_RGBA16F), (gl.DrawingBufferWidth, gl.DrawingBufferHeight, gl.DrawingBufferFormat), "a drawing buffer of half the size");

            // But if there is not even room for one pixel, the old one stays, with its format and its colours.
            gl.DrawingBufferStorage(GL_RGBA8, 1, 1);
            gl.ClearColor(0, 1, 0, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ARRAY_BUFFER, 300_000 - gl.BytesInUse, GL_STATIC_DRAW);
            Check.Errors(gl);
            gl.DrawingBufferStorage(GL_RGBA16F, 1, 1);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            Check.Equal((1, 1, GL_RGBA8), (gl.DrawingBufferWidth, gl.DrawingBufferHeight, gl.DrawingBufferFormat), "the old drawing buffer");
            Check.Equal("0,255,0,255", Pixel(gl, 0, 0), "its pixel");
            Check.Equal(300_000, gl.BytesInUse, "memory in the end");
            Check.Errors(gl);
        }
    }

    private static void ExactlyEnough(WebGLDevice real)
    {
        // A drawing buffer of 512 bytes, and a buffer
        StandInDriver.Before(real, out WebGLDevice device, new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored, MaxBytesPerContext = 1000 });
        using (device)
        using (WebGLContext gl = device.CreateContext())
            Expect(gl, 488);
        var budget = new WebGLBudget(maxBytes: 2000, maxContexts: 1);
        Check.That(real.TryCreateContext(new WebGLContextAttributes { Antialias = false }, 8, 8, out WebGLContext? own, out string diagnostic, budget), diagnostic);
        using (own)
            Expect(own!, 1488);

        static void Expect(WebGLContext gl, int left)
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ARRAY_BUFFER, left + 1, GL_STATIC_DRAW);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            gl.BufferData(GL_ARRAY_BUFFER, left, GL_STATIC_DRAW);
            Check.Errors(gl);
        }
    }

    private static void TooMuch(WebGLDevice real)
    {
        StandInDriver.Before(real, out WebGLDevice device, new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored, MaxBytesPerContext = 300_000 });
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            var messages = new List<string>();
            gl.ErrorRecorded += messages.Add;
            gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ARRAY_BUFFER, 100, GL_DYNAMIC_DRAW);
            gl.BufferData(GL_ARRAY_BUFFER, 1_000_000, GL_STATIC_DRAW);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            Check.Equal("OUT_OF_MEMORY: bufferData: The page has used up its memory.", string.Join(" | ", messages), "messages");
            gl.BufferData(GL_ARRAY_BUFFER, new byte[1_000_000], GL_STATIC_DRAW);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            Check.Equal((100d, (double)GL_DYNAMIC_DRAW), (gl.GetBufferParameter(GL_ARRAY_BUFFER, GL_BUFFER_SIZE).AsNumber, gl.GetBufferParameter(GL_ARRAY_BUFFER, GL_BUFFER_USAGE).AsNumber), "size and usage of the buffer");

            // 512 x 256 pixels would fit. With the smaller versions it is too much.
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, [0, 0, 255, 255]);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 512, 512, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 0, 0, 512, 512, 0);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, (WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject, 0);
            Check.Equal("0,0,255,255", Pixel(gl, 0, 0), "texel of the old image");
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 256, 256, 0, GL_RGB, GL_UNSIGNED_BYTE);
            Check.Errors(gl);
            gl.GenerateMipmap(GL_TEXTURE_2D);
            Check.Errors(gl);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 256, 256, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            Check.Errors(gl, GL_OUT_OF_MEMORY);

            gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 5, 5);
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_STENCIL, 512, 512);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            Check.Equal((5d, (double)GL_RGBA4), (gl.GetRenderbufferParameter(GL_RENDERBUFFER, GL_RENDERBUFFER_WIDTH).AsNumber, gl.GetRenderbufferParameter(GL_RENDERBUFFER, GL_RENDERBUFFER_INTERNAL_FORMAT).AsNumber), "the old renderbuffer");
        }
    }

    private static void Refused(WebGLDevice device)
    {
        // Without alpha, so that nothing with alpha can be copied from it
        using WebGLContext gl = device.CreateContext(8, 8, new WebGLContextAttributes { Antialias = false, Alpha = false });
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        const uint Dxt1 = 0x83F0, Side = GL_TEXTURE_CUBE_MAP_POSITIVE_X, Bytes = GL_UNSIGNED_BYTE, Shorts = GL_UNSIGNED_SHORT, Depth = GL_DEPTH_COMPONENT;
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.BindTexture(GL_TEXTURE_CUBE_MAP, gl.CreateTexture());
        gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
        long before = gl.BytesInUse;
        foreach ((string what, uint error, Action call) in new (string, uint, Action)[]
        {
            ("a buffer with a usage that does not exist", GL_INVALID_ENUM, () => gl.BufferData(GL_ARRAY_BUFFER, 100, 1)),
            ("a texture with a border", GL_INVALID_VALUE, () => gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 4, 4, 1, GL_RGBA, Bytes)),
            ("a texture with too few texels", GL_INVALID_OPERATION, () => gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 4, 4, 0, GL_RGBA, Bytes, [1, 2, 3])),
            ("a side of a cube that is no square", GL_INVALID_VALUE, () => gl.TexImage2D(Side, 0, GL_RGBA, 4, 2, 0, GL_RGBA, Bytes)),
            ("depths on a side of a cube", GL_INVALID_OPERATION, () => gl.TexImage2D(Side, 0, Depth, 4, 4, 0, Depth, Shorts)),
            ("depths on the second level", GL_INVALID_OPERATION, () => gl.TexImage2D(GL_TEXTURE_2D, 1, Depth, 4, 4, 0, Depth, Shorts)),
            ("a compressed image where a plain one belongs", GL_INVALID_OPERATION, () => gl.TexImage2D(GL_TEXTURE_2D, 0, Dxt1, 4, 4, 0, GL_RGB, Bytes)),
            ("a compressed image with too few bytes", GL_INVALID_VALUE, () => gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, Dxt1, 4, 4, 0, [1, 2, 3])),
            ("a compressed image that ends within a block", GL_INVALID_OPERATION, () => gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, Dxt1, 3, 3, 0, new byte[8])),
            ("a copy with alpha, which is not there", GL_INVALID_OPERATION, () => gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 0, 0, 4, 4, 0)),
            ("a renderbuffer in the format of a texture", GL_INVALID_ENUM, () => gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA, 4, 4)),
        })
        {
            call();
            Check.Errors(gl, error);
            Check.Equal(before, gl.BytesInUse, $"memory after {what}");
        }

        // It is not only the errors: each of them would work, if it were right.
        gl.TexImage2D(GL_TEXTURE_2D, 0, Depth, 4, 4, 0, Depth, Shorts);
        gl.TexImage2D(Side, 0, GL_RGBA, 4, 4, 0, GL_RGBA, Bytes);
        Check.Errors(gl);
        Check.That(gl.BytesInUse > before, "memory for what is right");
    }

    private static void Held(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        long before, held;
        using (WebGLTurn.Enter())
        {
            gl.Finish();
            before = gl.BytesInUse;
            WebGLFramebuffer first = gl.CreateFramebuffer(), second = gl.CreateFramebuffer();
            WebGLTexture texture = Attach(gl, first);
            held = gl.BytesInUse - before;
            Check.Equal(64 * 64 * 4, held, "memory of a texture");
            gl.BindFramebuffer(GL_FRAMEBUFFER, second);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            gl.BindFramebuffer(GL_FRAMEBUFFER, null);
            gl.DeleteTexture(texture);
            Check.Equal(before + held, gl.BytesInUse, "memory while two framebuffers have it");
            gl.DeleteFramebuffer(first);
            Check.Equal(before + held, gl.BytesInUse, "memory while one has it");
            gl.BindFramebuffer(GL_FRAMEBUFFER, second);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, null, 0);
            Check.Equal(before, gl.BytesInUse, "memory when none has it");
            gl.BindFramebuffer(GL_FRAMEBUFFER, null);
            ForgetFramebuffer(gl);
            Check.Equal(before + held, gl.BytesInUse, "memory of a texture that only a forgotten framebuffer has");
        }

        ObjectTests.CollectGarbage();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Finish();
        Check.Equal(before, gl.BytesInUse, "memory in the end");
        Check.Errors(gl);
    }

    /// <summary>
    /// If a buffer is deleted, only the objects that are in use lose it. The driver keeps it for all others. Without this, a
    /// page could hold any amount of memory in vertex arrays, and the budget would be empty.
    /// </summary>
    private static void HeldBuffers(WebGLDevice device)
    {
        const int Size = 10_000;
        using WebGL2Context gl = device.CreateWebGL2Context();
        long before;
        using (WebGLTurn.Enter())
        {
            gl.Finish();
            before = gl.BytesInUse;
            WebGLVertexArray first = gl.CreateVertexArray(), second = gl.CreateVertexArray();
            WebGLBuffer values = Create(GL_ARRAY_BUFFER), indices = Create(GL_ELEMENT_ARRAY_BUFFER);
            foreach (WebGLVertexArray array in new[] { first, second })
            {
                gl.BindVertexArray(array);
                gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 0, 0);
                gl.VertexAttribPointer(1, 4, GL_FLOAT, false, 0, 0);
                gl.VertexAttribPointer(1, 4, GL_FLOAT, false, 16, 0);
                gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, indices);
            }

            gl.BindVertexArray(null);
            gl.DeleteBuffer(values);
            gl.DeleteBuffer(indices);
            Expect(2, "while two vertex arrays have them");
            gl.DeleteVertexArray(first);
            Expect(2, "while one has them");
            gl.BindVertexArray(second);
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, null);
            Expect(1, "without the indices");
            gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 0, 0);
            Expect(1, "while the second attribute has the values");
            gl.VertexAttribPointer(1, 4, GL_FLOAT, false, 0, 0);
            Expect(0, "when none has them");

            // What is in use gives it away.
            values = Create(GL_ARRAY_BUFFER);
            gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 0, 0);
            gl.VertexAttribPointer(1, 4, GL_FLOAT, false, 0, 0);
            gl.DeleteBuffer(values);
            Expect(0, "when the vertex array in use had it");
            gl.BindVertexArray(null);

            WebGLTransformFeedback feedback = gl.CreateTransformFeedback(), other = gl.CreateTransformFeedback();
            WebGLBuffer captured = Create(GL_TRANSFORM_FEEDBACK_BUFFER);
            gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, feedback);
            gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, captured);
            gl.BindBufferRange(GL_TRANSFORM_FEEDBACK_BUFFER, 1, captured, 0, 100);
            gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, other);
            gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 2, captured);
            gl.DeleteBuffer(captured);
            Expect(1, "while another object for transform feedback has it");
            gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, feedback);
            gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, null);
            Expect(1, "while it has it in one place");
            gl.BindTransformFeedback(GL_TRANSFORM_FEEDBACK, null);
            gl.DeleteTransformFeedback(feedback);
            Expect(0, "when none has it");

            // While transform feedback runs, the driver has to keep it in any case.
            WebGLProgram program = Link(gl, "#version 300 es\nout vec4 v; void main() { v = vec4(1); gl_Position = vec4(0); }", "#version 300 es\nvoid main() { }");
            gl.TransformFeedbackVaryings(program, ["v"], GL_INTERLEAVED_ATTRIBS);
            gl.LinkProgram(program);
            gl.UseProgram(program);
            captured = Create(GL_TRANSFORM_FEEDBACK_BUFFER);
            gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 0, captured);
            gl.BeginTransformFeedback(GL_POINTS);
            gl.DeleteBuffer(captured);
            Expect(1, "while it is filled");
            gl.EndTransformFeedback();
            Expect(0, "when that is over");
            Check.Errors(gl);
            ForgetVertexArray(gl);
            Expect(1, "while only a forgotten vertex array has it");

            WebGLBuffer Create(uint target)
            {
                WebGLBuffer buffer = gl.CreateBuffer();
                gl.BindBuffer(target, buffer);
                gl.BufferData(target, Size, GL_STATIC_DRAW);
                return buffer;
            }

            void Expect(int buffers, string when) => Check.Equal(before + (buffers * Size), gl.BytesInUse, $"memory {when}");
        }

        ObjectTests.CollectGarbage();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Finish();
        Check.Equal(before, gl.BytesInUse, "memory in the end");
        Check.Errors(gl);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ForgetVertexArray(WebGL2Context gl)
    {
        WebGLBuffer buffer = gl.CreateBuffer();
        gl.BindVertexArray(gl.CreateVertexArray());
        gl.BindBuffer(GL_ARRAY_BUFFER, buffer);
        gl.BufferData(GL_ARRAY_BUFFER, 10_000, GL_STATIC_DRAW);
        gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 0, 0);
        gl.BindVertexArray(null);
        gl.DeleteBuffer(buffer);
    }

    /// <summary>In WebGL 1, depth and stencil have three places, and the driver has two. While too many of them have something, it keeps what it had.</summary>
    private static void HeldByDriver(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Finish();
        long before = gl.BytesInUse;
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        WebGLRenderbuffer first = Attach(GL_DEPTH_STENCIL_ATTACHMENT, GL_DEPTH_STENCIL), depth = Attach(GL_DEPTH_ATTACHMENT, GL_DEPTH_COMPONENT16);
        long both = gl.BytesInUse - before;
        WebGLRenderbuffer second = Attach(GL_DEPTH_STENCIL_ATTACHMENT, GL_DEPTH_STENCIL);
        long one = gl.BytesInUse - before - both;
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.DeleteRenderbuffer(first);
        Check.Equal(before + both + one, gl.BytesInUse, "memory while the driver still has the first one");
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.DeleteRenderbuffer(second);
        gl.DeleteRenderbuffer(depth);
        Check.Equal(before + both + one, gl.BytesInUse, "memory while the framebuffer is not in use");
        Check.Errors(gl);

        WebGLRenderbuffer Attach(uint place, uint format)
        {
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorage(GL_RENDERBUFFER, format, 32, 32);
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, renderbuffer);
            return renderbuffer;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ForgetFramebuffer(WebGLContext gl)
    {
        WebGLTexture texture = Attach(gl, gl.CreateFramebuffer());
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.DeleteTexture(texture);
    }

    private static WebGLTexture Attach(WebGLContext gl, WebGLFramebuffer framebuffer)
    {
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 64, 64, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
        return texture;
    }

    /// <summary>Pages rarely delete anything. Without a look at the garbage, they would run out of memory soon.</summary>
    private static void MakesRoom(WebGLDevice real)
    {
        StandInDriver.Before(real, out WebGLDevice device, new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored, MaxBytesPerContext = 1_000_000 });
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            for (int i = 0; i < 20; i++)
                ForgetTexture(gl);
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// A context that nobody has must not cost somebody else a context or memory, even if no turn has ended since it was
    /// forgotten.
    /// </summary>
    private static void ContextMakesRoom(WebGLDevice device)
    {
        var budget = new WebGLBudget(maxBytes: 1_000_000, maxContexts: 2);
        using WebGLContext kept = Create(device, budget);
        ForgetContext(device, budget);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using (Create(device, budget))
            Check.That(!kept.IsContextLost, "that the older context stays");

        ForgetContext(device, budget);
        using WebGLTurn turn = WebGLTurn.Enter();
        kept.BindBuffer(GL_ARRAY_BUFFER, kept.CreateBuffer());
        kept.BufferData(GL_ARRAY_BUFFER, 900_000, GL_STATIC_DRAW);
        Check.Errors(kept);
    }

    /// <summary>
    /// A context that goes needs the thread for a moment if a query is still open. It can go in the middle of an operation of
    /// another one, which looks for room. That operation has to go on in its own context. Otherwise its commands get lost, and
    /// the core believes that the driver knows things of which it has never heard.
    /// </summary>
    private static void GoesOnInOwnContext(WebGLDevice device)
    {
        const int Large = 320, Bytes = Large * Large * 4;
        byte[] texels = new byte[Bytes];
        texels.AsSpan().Fill(200);
        foreach ((string name, Action<WebGL2Context> operation) in new (string, Action<WebGL2Context>)[]
        {
            ("bufferData with a size", gl => gl.BufferData(GL_ARRAY_BUFFER, 600_000, GL_STATIC_DRAW)),
            ("bufferData with bytes", gl => gl.BufferData(GL_ARRAY_BUFFER, new byte[600_000], GL_STATIC_DRAW)),
            ("texImage2D", gl => gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA32F, 200, 200, 0, GL_RGBA, GL_FLOAT)),
            ("texImage3D", gl => gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA8, 100, 100, 15, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IWebGLClientMemory?)null)),
            ("texStorage2D", gl => gl.TexStorage2D(GL_TEXTURE_2D, 1, GL_RGBA8, 400, 400)),
            ("texStorage3D", gl => gl.TexStorage3D(GL_TEXTURE_3D, 1, GL_RGBA8, 100, 100, 15)),
            ("generateMipmap", gl => { gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, Large, Large, 0, GL_RGBA, GL_UNSIGNED_BYTE, texels); gl.GenerateMipmap(GL_TEXTURE_2D); }),
            ("renderbufferStorage", gl => gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA8, 400, 400)),
            ("renderbufferStorageMultisample", gl => gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, 4, GL_RGBA8, 200, 200)),
            ("drawingBufferStorage", gl => gl.DrawingBufferStorage(GL_RGBA8, 300, 300)),
            ("another size of the canvas", gl => gl.Resize(300, 300)),
        })
        {
            var budget = new WebGLBudget(maxBytes: 1_000_000, maxContexts: 3);
            Check.That(device.TryCreateWebGL2Context(new WebGLContextAttributes { Antialias = false }, 8, 8, out WebGL2Context? gl, out string diagnostic, budget), diagnostic);
            using (gl)
            using (WebGLTurn.Enter())
            {
                ForgetContextWithQuery(device, budget);
                gl!.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
                gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
                gl.BindTexture(GL_TEXTURE_3D, gl.CreateTexture());
                gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
                operation(gl);
                Check.Errors(gl);
                Check.Equal(gl.BytesInUse, budget.BytesInUse, $"what is in use after the other context has gone for {name}");

                // Everything that follows is as if nothing had happened.
                gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
                switch (name)
                {
                    case "bufferData with a size" or "bufferData with bytes":
                        var end = new byte[8];
                        gl.BufferSubData(GL_ARRAY_BUFFER, 599_996, [1, 2, 3, 4]);
                        gl.GetBufferSubData(GL_ARRAY_BUFFER, 599_992, new Memory(end));
                        Check.Equal("0,0,0,0,1,2,3,4", string.Join(',', end), $"what is in the buffer after {name}");
                        continue;
                    case "texImage2D":
                        gl.TexSubImage2D(GL_TEXTURE_2D, 0, 198, 198, 1, 1, GL_RGBA, GL_FLOAT, MemoryMarshal.AsBytes<float>([1, 1, 1, 1]));
                        gl.GetExtension("EXT_color_buffer_float");
                        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject as WebGLTexture, 0);
                        var numbers = new float[4];
                        gl.ReadPixels(198, 198, 1, 1, GL_RGBA, GL_FLOAT, MemoryMarshal.AsBytes(numbers.AsSpan()));
                        Check.Equal("1,1,1,1", string.Join(',', numbers), $"a texel after {name}");
                        break;
                    case "texImage3D" or "texStorage3D":
                        gl.TexSubImage3D(GL_TEXTURE_3D, 0, 98, 98, 14, 1, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, [200, 200, 200, 200]);
                        gl.FramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, gl.GetParameter(GL_TEXTURE_BINDING_3D).AsObject as WebGLTexture, 0, 14);
                        Expect(98, 98);
                        break;
                    case "texStorage2D":
                        gl.TexSubImage2D(GL_TEXTURE_2D, 0, 398, 398, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, [200, 200, 200, 200]);
                        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject as WebGLTexture, 0);
                        Expect(398, 398);
                        break;
                    case "generateMipmap":
                        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject as WebGLTexture, 3);
                        Expect(39, 39);
                        break;
                    case "renderbufferStorage":
                        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, gl.GetParameter(GL_RENDERBUFFER_BINDING).AsObject as WebGLRenderbuffer);
                        ClearAndExpect(398, 398);
                        break;
                    case "renderbufferStorageMultisample":
                        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, gl.GetParameter(GL_RENDERBUFFER_BINDING).AsObject as WebGLRenderbuffer);
                        Check.Equal(GL_FRAMEBUFFER_COMPLETE, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"status after {name}");
                        gl.ClearColor(1, 1, 1, 1);
                        gl.Clear(GL_COLOR_BUFFER_BIT);
                        break;
                    default:
                        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
                        ClearAndExpect(298, 298);
                        break;
                }

                Check.Errors(gl);

                void Expect(int x, int y) => Check.Equal("200,200,200,200", Pixel(gl!, x, y), $"a pixel after {name}");

                void ClearAndExpect(int x, int y)
                {
                    gl!.ClearColor(200 / 255f, 200 / 255f, 200 / 255f, 200 / 255f);
                    gl.Clear(GL_COLOR_BUFFER_BIT);
                    Expect(x, y);
                }
            }
        }

        // The same while a new context gets its drawing buffer
        var small = new WebGLBudget(maxBytes: 600_000, maxContexts: 3);
        ForgetContextWithQuery(device, small);
        Check.That(device.TryCreateWebGL2Context(new WebGLContextAttributes { Antialias = false }, 200, 200, out WebGL2Context? created, out string why, small), why);
        using (created)
        using (WebGLTurn.Enter())
        {
            Check.Equal(200, created!.DrawingBufferWidth, "the width of the drawing buffer");
            created.ClearColor(1, 1, 1, 1);
            created.Clear(GL_COLOR_BUFFER_BIT);
            Check.Equal("255,255,255,255", Pixel(created, 198, 198), "a pixel of a new context");
            Check.Errors(created);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ForgetContextWithQuery(WebGLDevice device, WebGLBudget budget)
    {
        Check.That(device.TryCreateWebGL2Context(new WebGLContextAttributes { Antialias = false }, 8, 8, out WebGL2Context? gl, out string diagnostic, budget), diagnostic);
        using WebGLTurn turn = WebGLTurn.Enter();
        gl!.BeginQuery(GL_ANY_SAMPLES_PASSED, gl.CreateQuery());
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ARRAY_BUFFER, 500_000, GL_STATIC_DRAW);
        Check.Errors(gl);
    }

    private static WebGLContext Create(WebGLDevice device, WebGLBudget budget)
    {
        Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? gl, out string diagnostic, budget), diagnostic);
        return gl!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ForgetContext(WebGLDevice device, WebGLBudget budget)
    {
        WebGLContext gl = Create(device, budget);
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ARRAY_BUFFER, 500_000, GL_STATIC_DRAW);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ForgetTexture(WebGLContext gl)
    {
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, Side, Side, 0, GL_RGBA, GL_UNSIGNED_BYTE);
    }

    private static void Shared(WebGLDevice device)
    {
        var budget = new WebGLBudget(maxBytes: 400_000, maxContexts: 5);
        Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? first, out string diagnostic, budget), diagnostic);
        Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? second, out diagnostic, budget), diagnostic);
        using (first)
        using (second)
        {
            long before = budget.BytesInUse;
            Check.Equal(first!.BytesInUse + second!.BytesInUse, before, "memory in the budget");
            using WebGLTurn turn = WebGLTurn.Enter();
            ForgetTexture(first);
            Check.Errors(first);
            ForgetTexture(second);
            Check.Errors(second, GL_OUT_OF_MEMORY);
            Check.Equal(before + (Pixels * 4), budget.BytesInUse, "memory with the texture of the first");
            first.Dispose();
            ForgetTexture(second);
            Check.Errors(second);
        }

        Check.Equal(0, budget.BytesInUse, "memory in the end");
    }

    private static void SmallerDrawingBuffer(WebGLDevice device)
    {
        var budget = new WebGLBudget(maxBytes: 100_000, maxContexts: 1);
        Check.That(device.TryCreateContext(new WebGLContextAttributes { Antialias = false }, 400, 100, out WebGLContext? gl, out string diagnostic, budget), diagnostic);
        using (gl)
        {
            Check.Equal((200, 50), (gl!.DrawingBufferWidth, gl.DrawingBufferHeight), "half the size");
            gl.Resize(100, 100);
            Check.Equal((100, 100), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "a size that fits");
            Check.Equal(80_000, budget.BytesInUse, "memory");
            gl.Resize(1000, 1000);
            Check.Equal((62, 62), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "a sixteenth of the size");
        }

        Check.Equal(0, budget.BytesInUse, "memory in the end");

        // What the page has forgotten does not make the picture smaller.
        budget = new WebGLBudget(maxBytes: 300_000, maxContexts: 1);
        Check.That(device.TryCreateContext(new WebGLContextAttributes { Antialias = false }, 8, 8, out gl, out diagnostic, budget), diagnostic);
        using (gl)
        {
            using (WebGLTurn.Enter())
            {
                ForgetTexture(gl!);
                gl!.BindTexture(GL_TEXTURE_2D, null);
                gl.DrawingBufferStorage(GL_RGBA8, 150, 150);
                Check.Errors(gl);
                ForgetTexture(gl);
                Check.Errors(gl, GL_OUT_OF_MEMORY);
            }

            gl.Resize(190, 190);
            Check.Equal((190, 190), (gl.DrawingBufferWidth, gl.DrawingBufferHeight), "the whole size");
        }

        budget = new WebGLBudget(maxBytes: 4, maxContexts: 1);
        Check.That(!device.TryCreateContext(new WebGLContextAttributes(), 10, 20, out _, out diagnostic, budget), "no context");
        Check.Equal("The budget does not allow a drawing buffer of 10x20 pixels.", diagnostic, "diagnostic");
        Check.Equal(0, budget.BytesInUse, "memory of no context");
    }

    private static void TooManyContexts(WebGLDevice device)
    {
        var budget = new WebGLBudget(maxBytes: long.MaxValue, maxContexts: 2);
        var lost = new List<string>();
        var messages = new List<string>();
        WebGLContext first = Create("first"), second = Create("second");
        try
        {
            using (WebGLTurn.Enter())
                first.Finish();
            WebGLContext third = Create("third");
            try
            {
                Check.Equal("second", string.Join(", ", lost), "contexts that are lost");
                Check.Equal("CONTEXT_LOST_WEBGL: WebGL: There are too many contexts, and this one was not used for the longest time.", string.Join(" | ", messages), "messages");
                Check.That(second.IsContextLost && !first.IsContextLost && !third.IsContextLost, "only the one that was not used for the longest time");
                using (WebGLTurn.Enter())
                    Check.Errors(second, 0x9242);

                // It can come back, and then another one has to go.
                Check.That(second.TryRestore(out string diagnostic), diagnostic);
                Check.Equal("second, first", string.Join(", ", lost), "contexts that are lost");
            }
            finally
            {
                third.Dispose();
            }
        }
        finally
        {
            first.Dispose();
            second.Dispose();
        }

        WebGLContext Create(string name)
        {
            Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? gl, out string diagnostic, budget), diagnostic);
            gl!.Lost += () => lost.Add(name);
            gl.ErrorRecorded += messages.Add;
            return gl;
        }
    }

    /// <summary>
    /// If each context came back at once, it would take the place of another one, and so on without an end. So it waits
    /// until one goes. Who has waited longest is first.
    /// </summary>
    private static void WaitsForRoom(WebGLDevice device)
    {
        var budget = new WebGLBudget(maxBytes: long.MaxValue, maxContexts: 2);
        var events = new List<string>();
        var contexts = new List<WebGLContext>();
        foreach (string name in new[] { "a", "b", "c", "d", "e", "f" })
        {
            WebGLContext gl = Create(device, budget);
            gl.RestoringRequested += () => events.Add(name);
            contexts.Add(gl);
        }

        // To say it twice changes nothing.
        foreach (int i in new[] { 3, 3, 2, 1, 0 })
            contexts[i].AllowRestoring();
        Expect("", "no room yet");
        contexts[4].Dispose();
        Expect("d", "the first one that said so");

        // "d" was asked, but there is still room, and the next one that goes makes more.
        using (WebGLTurn.Enter())
        {
            contexts[5].GetExtension("WEBGL_lose_context");
            contexts[5].LoseContext();
        }

        Expect("c", "the second one");
        Check.That(contexts[3].TryRestore(out string why) && contexts[2].TryRestore(out why), why);
        Expect("", "two contexts again");

        // One that is gone does not wait any more, and is not in the way of the next one.
        contexts[1].Dispose();
        Expect("", "no room yet");
        contexts[2].Dispose();
        Expect("a", "the last one");
        foreach (WebGLContext gl in contexts)
            gl.Dispose();

        // A host can also restore one without being asked, and then that one does not wait any more either.
        budget = new WebGLBudget(maxBytes: long.MaxValue, maxContexts: 2);
        using WebGLContext first = Create(device, budget), second = Create(device, budget), third = Create(device, budget), fourth = Create(device, budget);
        first.RestoringRequested += () => events.Add("first");
        second.RestoringRequested += () => events.Add("second");
        first.AllowRestoring();
        second.AllowRestoring();
        Check.That(first.TryRestore(out why) && third.IsContextLost, why);
        fourth.Dispose();
        Expect("second", "the one that still waits");

        void Expect(string names, string what)
        {
            Check.Equal(names, string.Join(' ', events), what);
            events.Clear();
        }
    }

    private static void InUseElsewhere(WebGLDevice device)
    {
        var budget = new WebGLBudget(maxBytes: long.MaxValue, maxContexts: 1);
        Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? first, out string diagnostic, budget), diagnostic);
        using var isUsing = new ManualResetEventSlim();
        using var isDone = new ManualResetEventSlim();
        Exception? failure = null;
        var script = new Thread(() =>
        {
            try
            {
                using WebGLTurn turn = WebGLTurn.Enter();
                first!.ClearColor(0, 1, 0, 1);
                first.Clear(GL_COLOR_BUFFER_BIT);
                isUsing.Set();
                isDone.Wait();
                Check.Equal("0,255,0,255", Pixel(first, 1, 1), "pixel of the context in use");
            }
            catch (Exception exception)
            {
                failure = exception;
                isUsing.Set();
            }
        });
        script.Start();
        isUsing.Wait();
        bool isCreated = device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? second, out diagnostic, budget);
        isDone.Set();
        script.Join();
        using (first)
        using (second)
        {
            Check.That(failure is null, $"no failure, and not {failure}");
            Check.That(isCreated && !first!.IsContextLost && !second!.IsContextLost, "two contexts for a while");

            // The next one takes the place of both.
            Check.That(device.TryCreateContext(new WebGLContextAttributes(), 8, 8, out WebGLContext? third, out diagnostic, budget), diagnostic);
            using (third)
                Check.Equal((true, true, false), (first!.IsContextLost, second!.IsContextLost, third!.IsContextLost), "contexts that are lost");
        }
    }
}
