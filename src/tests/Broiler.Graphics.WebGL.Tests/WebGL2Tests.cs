using Broiler.Graphics.Imaging;
using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// The operations of WebGL 2 where this layer gives another answer than Chromium, and has a reason for that. All others are
/// recorded cases in Scripts/cases of Broiler.Graphics.WebGL.JSeal.Tests (roadmap M8-12).
/// </summary>
internal static class WebGL2Tests
{
    private const uint ContextLost = 0x9242;

    private const string Head = "#version 300 es\nprecision highp float; precision highp int; precision highp sampler2DShadow; precision highp isampler2D; precision highp usampler2D; ";
    private const string FullVertex = "#version 300 es\nlayout(location = 0) in vec4 position; void main() { gl_Position = position; }";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "webgl 2: a binding that is refused leaves no trace", RefusedBindings);
        WebGLDevices.Add(tests, "webgl 2: reading beyond the end of a buffer changes nothing", ReadBeyondBuffer);
        WebGLDevices.Add(tests, "webgl 2: questions about a program that is not linked are errors", UnlinkedPrograms);
        WebGLDevices.Add(tests, "webgl 2: the colours that are drawn into stay the same", DrawBuffersStay);
        WebGLDevices.Add(tests, "webgl 2: what is not drawn into does not matter", UnusedColors);
        WebGLDevices.Add(tests, "webgl 2: questions about framebuffers", FramebufferQuestions);
        WebGLDevices.Add(tests, "webgl 2: textures that are not complete", IncompleteTextures);
        WebGLDevices.Add(tests, "webgl 2: pictures in formats of their own", Pictures);
        WebGLDevices.Add(tests, "webgl 2: whole numbers that are multiplied with alpha", MultipliedIntegers);
        WebGLDevices.Add(tests, "webgl 2: pixels for a buffer, in several steps", LargeReads);
        WebGLDevices.Add(tests, "webgl 2: whether a page waits for an answer", Answers);
        WebGLDevices.Add(tests, "webgl 2: answers stay the same for a whole script", AnswersStay);
        WebGLDevices.Add(tests, "webgl 2: the driver is asked about the right framebuffer", RightFramebuffer);
        WebGLDevices.Add(tests, "webgl 2: arguments count without a buffer, too", AttributeArguments);
        WebGLDevices.Add(tests, "webgl 2: framebuffers keep to the levels that a texture has", LevelsInFramebuffers);
        WebGLDevices.Add(tests, "webgl 2: a drawing buffer in sRGB", EncodedDrawingBuffer);
        WebGLDevices.Add(tests, "webgl 2: numbers have all their bits, whatever a shader calls them", Precision);
        WebGLDevices.Add(tests, "webgl 2: a page gets as many uniforms as it can count on", FewUniforms);
        WebGLDevices.Add(tests, "webgl 2: nothing comes of a lost context", Lost);
        WebGLDevices.Add(tests, "webgl 2: rows and images that are longer than anybody can count", EndlessRows);
        tests.Add(("webgl 2: which pixels of a blit come from the source", BlitRanges));
        tests.Add(("webgl 2: where the rows of an image are, whatever the page says", RowsOfImages));
    }

    /// <summary>
    /// The front end keeps some for itself. But 256 and 224 vectors are promised to every page, and some phones have no more.
    /// </summary>
    private static void FewUniforms(WebGLDevice real)
    {
        foreach ((int has, int vertex, int fragment) in new[] { (4096, 1024, 1024), (1024, 1021, 1023), (259, 256, 258), (258, 256, 257), (256, 256, 255), (225, 225, 224), (224, 224, 224) })
        {
            var driver = new StandInDriver(real.Driver) { UniformVectors = has };
            Check.That(WebGLDevice.TryCreate(new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored }, driver.Open, out WebGLDevice? device, out string diagnostic), diagnostic);
            using (device)
            using (WebGL2Context gl = device!.CreateWebGL2Context())
            using (WebGLTurn.Enter())
            {
                Check.Equal((double)vertex, gl.GetParameter(GL_MAX_VERTEX_UNIFORM_VECTORS).AsNumber, $"vectors of a vertex shader if the driver has {has}");
                Check.Equal(vertex * 4.0, gl.GetParameter(GL_MAX_VERTEX_UNIFORM_COMPONENTS).AsNumber, "numbers of a vertex shader");
                Check.Equal((double)fragment, gl.GetParameter(GL_MAX_FRAGMENT_UNIFORM_VECTORS).AsNumber, $"vectors of a fragment shader if the driver has {has}");
                Check.Equal(fragment * 4.0, gl.GetParameter(GL_MAX_FRAGMENT_UNIFORM_COMPONENTS).AsNumber, "numbers of a fragment shader");

                // What goes from one shader to the other is counted in numbers, and no driver has room for many more than 128.
                foreach (uint name in new[] { GL_MAX_VERTEX_OUTPUT_COMPONENTS, GL_MAX_FRAGMENT_INPUT_COMPONENTS, GL_MAX_VARYING_COMPONENTS })
                    Check.That(gl.GetParameter(name).AsNumber is >= 60 and <= 256, $"{gl.GetParameter(name).AsNumber} numbers for 0x{name:X}");

                // With those of all the blocks that it can have
                double block = gl.GetParameter(GL_MAX_UNIFORM_BLOCK_SIZE).AsNumber / sizeof(float);
                Check.Equal((vertex * 4) + (gl.GetParameter(GL_MAX_VERTEX_UNIFORM_BLOCKS).AsNumber * block), gl.GetParameter(GL_MAX_COMBINED_VERTEX_UNIFORM_COMPONENTS).AsNumber, "numbers of a vertex shader with blocks");
                Check.Equal((fragment * 4) + (gl.GetParameter(GL_MAX_FRAGMENT_UNIFORM_BLOCKS).AsNumber * block), gl.GetParameter(GL_MAX_COMBINED_FRAGMENT_UNIFORM_COMPONENTS).AsNumber, "numbers of a fragment shader with blocks");
            }
        }
    }

    /// <summary>Chromium remembers the buffer, its place and its kind, and only asks the driver afterwards.</summary>
    private static void RefusedBindings(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLBuffer first = gl.CreateBuffer();
        gl.BindBufferBase(GL_UNIFORM_BUFFER, 1, first);
        gl.BindBufferBase(GL_TRANSFORM_FEEDBACK_BUFFER, 1, gl.CreateBuffer());
        foreach ((uint target, uint place, long offset, long size) in new (uint, uint, long, long)[]
        {
            (GL_UNIFORM_BUFFER, 1, 0, 0), (GL_UNIFORM_BUFFER, 1, 3, 16), (GL_UNIFORM_BUFFER, uint.MaxValue, 0, 16), (GL_TRANSFORM_FEEDBACK_BUFFER, 1, 0, 3), (GL_TRANSFORM_FEEDBACK_BUFFER, 1, 2, 4),
        })
        {
            WebGLBuffer refused = gl.CreateBuffer();
            gl.BindBufferRange(target, place, refused, offset, size);
            Check.Errors(gl, GL_INVALID_VALUE);
            Check.That(gl.GetIndexedParameter(GL_UNIFORM_BUFFER_BINDING, 1).AsObject == first && gl.GetParameter(GL_UNIFORM_BUFFER_BINDING).AsObject == first, "the buffer from before");
            Check.That(gl.GetIndexedParameter(GL_TRANSFORM_FEEDBACK_BUFFER_BINDING, 1).AsObject != refused, "another buffer for transform feedback");
            Check.That(!gl.IsBuffer(refused), "a name that was never bound");

            // So it can still become one for indices.
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, refused);
            Check.Errors(gl);
        }

        Check.Equal(WebGLValue.Null, gl.GetIndexedParameter(GL_UNIFORM_BUFFER_BINDING, uint.MaxValue), "a place that does not exist");
        Check.Errors(gl, GL_INVALID_VALUE);
    }

    private static void ReadBeyondBuffer(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindBuffer(GL_COPY_READ_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_COPY_READ_BUFFER, [1, 2, 3, 4, 5, 6, 7, 8], GL_STATIC_DRAW);
        byte[] bytes = [9, 9, 9, 9];
        foreach ((long offset, uint error) in new[] { (5L, GL_INVALID_VALUE), (8, GL_INVALID_VALUE), (1L << 32, GL_INVALID_OPERATION), (long.MaxValue, GL_INVALID_OPERATION) })
        {
            gl.GetBufferSubData(GL_COPY_READ_BUFFER, offset, new Memory(bytes));
            Check.Errors(gl, error);
            Check.That(bytes.All(value => value == 9), "the same bytes as before");
        }

        gl.GetBufferSubData(GL_COPY_READ_BUFFER, 4, new Memory(bytes));
        Check.That(bytes is [5, 6, 7, 8], "the last four bytes");
        Check.Errors(gl);
    }

    /// <summary>WebGL 2.0, 6.20. Chromium answers the first three of them.</summary>
    private static void UnlinkedPrograms(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram failed = Link(gl);
        gl.AttachShader(gl.CreateProgram(), Compile(gl, GL_VERTEX_SHADER, Vertex));
        foreach (WebGLShader shader in gl.GetAttachedShaders(failed)!)
            gl.DetachShader(failed, shader);
        gl.LinkProgram(failed);
        Check.Errors(gl);
        foreach (WebGLProgram program in new[] { gl.CreateProgram(), failed })
        {
            Check.Equal(uint.MaxValue, gl.GetUniformBlockIndex(program, "x"), "no block");
            Check.Errors(gl, GL_INVALID_OPERATION);
            Check.That(gl.GetUniformIndices(program, ["x"]) is null, "no numbers");
            Check.Errors(gl, GL_INVALID_OPERATION);
            Check.Equal(WebGLValue.Null, gl.GetActiveUniforms(program, [0], GL_UNIFORM_TYPE), "types of uniforms");
            Check.Errors(gl, GL_INVALID_OPERATION);
            Check.Equal(-1, gl.GetFragDataLocation(program, "x"), "no output");
            Check.Errors(gl, GL_INVALID_OPERATION);
            Check.That(gl.GetActiveUniformBlockName(program, 0) is null && gl.GetTransformFeedbackVarying(program, 0) is null, "no names");
            Check.Errors(gl, GL_INVALID_OPERATION);

            // Table 6.15 of OpenGL ES 3.0 says what this is at the beginning.
            Check.Equal((double)GL_INTERLEAVED_ATTRIBS, gl.GetProgramParameter(program, GL_TRANSFORM_FEEDBACK_BUFFER_MODE).AsNumber, "how captures lie in buffers");
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// Only drawBuffers changes which colours are drawn into. Chromium forgets that they are none as soon as something else
    /// about the framebuffer changes, and it forgets an empty list at once.
    /// </summary>
    private static void DrawBuffersStay(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl);
        SetColor(gl, program, 0, 1, 0);
        WebGLFramebuffer other = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, other);
        Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA8);
        WebGLFramebuffer own = gl.CreateFramebuffer();
        gl.BindFramebuffer(GL_FRAMEBUFFER, own);
        WebGLRenderbuffer color = Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA8);
        foreach (uint[] list in new uint[][] { [], [GL_NONE], [GL_NONE, GL_NONE] })
        {
            gl.DrawBuffers([GL_COLOR_ATTACHMENT0]);
            gl.ClearColor(1, 0, 0, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            gl.DrawBuffers(list);
            Check.Equal(0.0, gl.GetParameter(GL_DRAW_BUFFER0).AsNumber, "the first draw buffer");
            foreach ((string what, Action change) in new (string, Action)[]
            {
                ("nothing else", () => { }),
                ("the same attachment again", () => gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, color)),
                ("something for depths", () => Attach(gl, GL_DEPTH_ATTACHMENT, GL_DEPTH_COMPONENT16)),
                ("an extension", () => gl.GetExtension("EXT_color_buffer_float")),
                ("another framebuffer to read from", () =>
                {
                    gl.BindFramebuffer(GL_READ_FRAMEBUFFER, other);
                    gl.FramebufferRenderbuffer(GL_READ_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, null);
                    Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA8, GL_READ_FRAMEBUFFER);
                    gl.BindFramebuffer(GL_FRAMEBUFFER, own);
                }),
            })
            {
                change();
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                gl.ClearBufferuiv(GL_COLOR, 0, [0, 0, 0, 0]);
                Check.Equal("255,0,0,255", Pixel(gl, 1, 1), $"the colour after {what}");
                Check.Errors(gl);
            }
        }

        // The same for the drawing buffer
        gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        gl.ClearColor(1, 0, 0, 1);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.DrawBuffers([GL_NONE]);
        gl.GetExtension("EXT_float_blend");
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        gl.ClearBufferuiv(GL_COLOR, 0, [0, 0, 0, 0]);
        Check.Equal("255,0,0,255", Pixel(gl, 1, 1), "the colour of the drawing buffer");
        gl.DrawBuffers([GL_BACK]);
        Check.Equal(string.Join(',', [GL_BACK, 0, 0]), string.Join(',', ((uint[])[GL_DRAW_BUFFER0, GL_DRAW_BUFFER0 + 1, GL_DRAW_BUFFER0 + 3]).Select(name => gl.GetParameter(name).AsNumber)), "the draw buffers of the drawing buffer");
        Check.Errors(gl);
    }

    /// <summary>A framebuffer draws into its first colour only, until drawBuffers says something else.</summary>
    private static void UnusedColors(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA8);
        Attach(gl, GL_COLOR_ATTACHMENT0 + 1, GL_RGBA8I);
        gl.ClearColor(1, 0, 0, 1);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        gl.ClearBufferfv(GL_COLOR, 1, [0, 0, 0, 0]);
        gl.ClearBufferuiv(GL_COLOR, 1, [0, 0, 0, 0]);
        Check.Errors(gl);
        Check.Equal("255,0,0,255", Pixel(gl, 1, 1), "the colour");

        // There is an answer for the number of bits as long as the colours that are drawn into have the same format (4.7.2).
        Attach(gl, GL_COLOR_ATTACHMENT0 + 1, GL_RGB565);
        Check.Equal(8.0, gl.GetParameter(GL_RED_BITS).AsNumber, "the bits of the only colour that is drawn into");
        Check.Errors(gl);
        gl.DrawBuffers([GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT0 + 1]);
        Check.Equal(0.0, gl.GetParameter(GL_RED_BITS).AsNumber, "the bits of different colours");
        Check.Errors(gl, GL_INVALID_OPERATION);
    }

    private static void FramebufferQuestions(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());

        // Only images with two dimensions. The others have an operation of their own, and take a layer there. Chromium
        // attaches them all the same.
        foreach ((uint target, uint error) in new[] { (GL_TEXTURE_3D, GL_INVALID_OPERATION), (GL_TEXTURE_2D_ARRAY, GL_INVALID_OPERATION), (GL_TEXTURE_CUBE_MAP, GL_INVALID_ENUM) })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(target, texture);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, target, texture, 0);
            Check.Errors(gl, error);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, 0, texture, 0);
            Check.Errors(gl, GL_INVALID_OPERATION);
            Check.Equal(0.0, gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE).AsNumber, "what is attached");
        }

        // Table 3.14 of OpenGL ES 3.0: a stencil holds whole numbers.
        Attach(gl, GL_STENCIL_ATTACHMENT, GL_STENCIL_INDEX8);
        Check.Equal((double)GL_UNSIGNED_INT, gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_STENCIL_ATTACHMENT, GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE).AsNumber, "the kind of numbers in a stencil");
        Check.Errors(gl);

        Check.Equal(WebGLValue.Null, gl.GetInternalformatParameter(GL_RENDERBUFFER, GL_RGBA8, GL_RENDERBUFFER_SAMPLES), "a question that nobody knows");
        Check.Errors(gl, GL_INVALID_ENUM);

        // Halves cannot become whole numbers. With only this extension, Chromium has no error for that.
        gl.GetExtension("EXT_color_buffer_half_float");
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA16F);
        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, gl.CreateFramebuffer());
        foreach ((uint format, uint error) in new[] { (GL_RGBA16F, 0u), (GL_RGBA8I, GL_INVALID_OPERATION), (GL_RGBA8UI, GL_INVALID_OPERATION) })
        {
            Attach(gl, GL_COLOR_ATTACHMENT0, format);
            gl.BlitFramebuffer(0, 0, 1, 1, 0, 0, 1, 1, GL_COLOR_BUFFER_BIT, GL_NEAREST);
            Check.Equal(error, gl.GetError(), $"error for a blit into 0x{format:X}");
        }
    }

    /// <summary>
    /// A shader gets black with an alpha of 1 (OpenGL ES 3.0, 3.8.13). In Chromium, whole numbers have another alpha, and a
    /// comparison passes. From a level that does not exist, a texel comes as zeros (6.12).
    /// </summary>
    private static void IncompleteTextures(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach ((string sampler, string expression, string expected) in new[]
        {
            ("sampler2D", "texture(image, vec2(0.5))", "0,0,0,255"), ("isampler2D", "vec4(texture(image, vec2(0.5)))", "0,0,0,255"), ("usampler2D", "vec4(texture(image, vec2(0.5)))", "0,0,0,255"),
            ("isampler2D", "vec4(texelFetch(image, ivec2(0), 0))", "0,0,0,255"), ("sampler2DShadow", "vec4(texture(image, vec3(0.5)), 1, 1, 1)", "0,255,255,255"),
        })
        {
            Prepare(gl, FullVertex, $"{Head}uniform {sampler} image; out vec4 color; void main() {{ color = {expression}; }}");
            foreach (bool isBound in new[] { false, true })
            {
                gl.BindTexture(GL_TEXTURE_2D, isBound ? gl.CreateTexture() : null);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                Check.Equal(expected, Pixel(gl, 1, 1), $"{expression} of a {sampler} {(isBound ? "without an image" : "without a texture")}");
                Check.Errors(gl);
            }
        }

        // Here the texture is complete, and only the level is missing.
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.TexStorage2D(GL_TEXTURE_2D, 1, GL_RGBA8, 1, 1);
        gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, [255, 255, 255, 255]);
        foreach ((string place, string expected) in new[] { ("ivec2(0), 0", "255,255,255,255"), ("ivec2(0), 1", "0,0,0,0"), ("ivec2(0), -1", "0,0,0,0"), ("ivec2(1, 0), 0", "0,0,0,0") })
        {
            Prepare(gl, FullVertex, $"{Head}uniform sampler2D image; out vec4 color; void main() {{ color = texelFetch(image, {place}); }}");
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal(expected, Pixel(gl, 1, 1), $"the texel at {place}");
            Check.Errors(gl);
        }
    }

    /// <summary>
    /// What an image element can become (WebGL 2.0, 4.7.6, and the table of texImage2D in 5.14.8). Some of these calls end
    /// Chromium's process.
    /// </summary>
    private static void Pictures(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        using var picture = new BBitmap(2, 2);
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());

        // The border and the size are wrong, whatever the picture is like.
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 2, 2, 1, GL_RGBA, GL_UNSIGNED_BYTE, picture);
        Check.Errors(gl, GL_INVALID_VALUE);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, -1, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, picture);
        Check.Errors(gl, GL_INVALID_VALUE);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 3, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, picture);
        Check.Errors(gl, GL_INVALID_OPERATION);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 0, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, picture);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, picture);
        Check.Errors(gl);

        // These take whole numbers, or packed floats for a format with more bits.
        foreach ((uint format, uint layout, uint type) in new[]
        {
            (GL_RGB10_A2UI, GL_RGBA_INTEGER, GL_UNSIGNED_INT_2_10_10_10_REV), (GL_RGBA8I, GL_RGBA_INTEGER, GL_BYTE), (GL_R16F, GL_RED, GL_UNSIGNED_INT_10F_11F_11F_REV), (GL_RGBA8_SNORM, GL_RGBA, GL_BYTE),
        })
        {
            gl.TexImage2D(GL_TEXTURE_2D, 0, format, layout, type, picture);
            Check.That(gl.GetError() != 0, $"an error for 0x{format:X}");
        }

        // While a buffer is bound, texels come from there.
        gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_PIXEL_UNPACK_BUFFER, new byte[64], GL_STATIC_DRAW);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, picture);
        Check.Errors(gl, GL_INVALID_OPERATION);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, -4L);
        Check.Errors(gl, GL_INVALID_VALUE);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA8, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE, 0L);
        Check.Errors(gl);
    }

    /// <summary>
    /// For some of these types, Chromium ends its process. Nobody says what it means to multiply whole numbers with alpha.
    /// Here the greatest number of the type counts as 1, as it does for bytes, and nothing goes beyond the ends.
    /// </summary>
    private static void MultipliedIntegers(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.PixelStorei(0x9241, 1);
        gl.PixelStorei(GL_UNPACK_ALIGNMENT, 1);
        Play<sbyte>(GL_RGBA8I, GL_BYTE, WebGLElementType.Int8, [127, -128, 100, 127, 127, -127, 50, 63, 1, -128, 3, -1], "127 -128 100 127 63 -63 24 63 0 1 0 -1");
        Play<short>(GL_RGBA16I, GL_SHORT, WebGLElementType.Int16, [32767, -32768, 1000, 16384, 5, -5, 0, 32767, 3, 3, 3, 0], "16384 -16384 500 16384 5 -5 0 32767 0 0 0 0");
        Play<int>(GL_RGBA32I, GL_INT, WebGLElementType.Int32, [int.MaxValue, int.MinValue, 1_000_000_000, 1 << 30, 7, -7, 9, int.MaxValue, 1, 1, 1, int.MinValue],
            "1073741824 -1073741824 500000000 1073741824 7 -7 9 2147483647 -1 -1 -1 -2147483648");
        Play<ushort>(GL_RGBA16UI, GL_UNSIGNED_SHORT, WebGLElementType.Uint16, [65535, 1000, 1, 32768, 9, 10, 11, 65535, 9, 10, 11, 0], "32768 500 0 32768 9 10 11 65535 0 0 0 0");
        Play<uint>(GL_RGBA32UI, GL_UNSIGNED_INT, WebGLElementType.Uint32, [uint.MaxValue, 3_000_000_000, 1, 1u << 31, 7, 8, 9, uint.MaxValue, 7, 8, 9, 0], "2147483648 1500000000 0 2147483648 7 8 9 4294967295 0 0 0 0");

        void Play<T>(uint format, uint type, WebGLElementType elements, T[] texels, string expected) where T : unmanaged
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, texture);
            gl.TexImage2D(GL_TEXTURE_2D, 0, format, 3, 1, 0, GL_RGBA_INTEGER, type, new Memory(MemoryMarshal.AsBytes(texels.AsSpan()).ToArray(), elements));
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            bool isSigned = type is GL_BYTE or GL_SHORT or GL_INT;
            var pixels = new byte[3 * 16];
            gl.ReadPixels(0, 0, 3, 1, GL_RGBA_INTEGER, isSigned ? GL_INT : GL_UNSIGNED_INT, new Memory(pixels, isSigned ? WebGLElementType.Int32 : WebGLElementType.Uint32));
            Check.Errors(gl);
            Check.Equal(expected, isSigned ? string.Join(' ', MemoryMarshal.Cast<byte, int>(pixels).ToArray()) : string.Join(' ', MemoryMarshal.Cast<byte, uint>(pixels).ToArray()), $"texels of type 0x{type:X}");
        }
    }

    /// <summary>
    /// 4,200 x 4,100 pixels take 69 MB, which is more than the layer copies at once. Packed pixels go through memory on their
    /// way into a buffer, because not every driver has them, and <c>getBufferSubData</c> takes several steps as well.
    /// </summary>
    /// <summary>
    /// <c>pixelStorei</c> takes six numbers, and some of their products do not fit into 64 bits. If they wrapped around, the
    /// driver would look for texels far outside of the array or the buffer.
    /// </summary>
    private static void EndlessRows(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGL2Context gl = device.CreateWebGL2Context())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.GetExtension("EXT_color_buffer_float");
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexStorage2D(GL_TEXTURE_2D, 1, GL_RGBA32F, 2, 2);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, (WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject!, 0);
            gl.BindTexture(GL_TEXTURE_3D, gl.CreateTexture());
            var floats = new Memory([.. Enumerable.Range(1, 12).SelectMany(i => BitConverter.GetBytes((float)i))], WebGLElementType.Float32);
            WebGLBuffer buffer = gl.CreateBuffer();
            gl.BindBuffer(GL_COPY_WRITE_BUFFER, buffer);
            gl.BufferData(GL_COPY_WRITE_BUFFER, floats, GL_STATIC_DRAW);
            driver.GreatestLength = 0;

            // An image of 2^64 bytes, several of them, two of 2^63, and so on. A texel has 16 bytes.
            const int Most = int.MaxValue;
            foreach ((int rowLength, int imageHeight, int skipImages, int skipRows, int depth) in new[]
            {
                (1 << 30, 1 << 30, 0, 0, 2), (1 << 30, 1 << 30, 1, 0, 1), (1 << 30, 1 << 30, 4, 0, 1), (1 << 30, 1 << 29, 1, 0, 1), (1 << 30, 1 << 29, 1, 0, 2),
                (Most, Most, 0, 0, 2), (Most, Most, Most, 0, 1), (Most, Most, Most, Most - 1, 2), (0, Most, Most, 0, 1), (1 << 30, 0, 0, 1 << 30, 1),
            })
            {
                gl.PixelStorei(GL_UNPACK_ROW_LENGTH, rowLength);
                gl.PixelStorei(GL_UNPACK_IMAGE_HEIGHT, imageHeight);
                gl.PixelStorei(GL_UNPACK_SKIP_IMAGES, skipImages);
                gl.PixelStorei(GL_UNPACK_SKIP_ROWS, skipRows);
                gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA32F, 1, 1, depth, 0, GL_RGBA, GL_FLOAT, floats);
                Check.Errors(gl, GL_INVALID_OPERATION);
                gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, buffer);
                gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA32F, 1, 1, depth, 0, GL_RGBA, GL_FLOAT, 0L);
                Check.Errors(gl, GL_INVALID_OPERATION);
                gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, null);
            }

            // An image in memory has another end.
            gl.PixelStorei(GL_UNPACK_SKIP_ROWS, 0);
            gl.PixelStorei(GL_UNPACK_IMAGE_HEIGHT, 0);
            gl.PixelStorei(GL_UNPACK_SKIP_IMAGES, Most);
            gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA32F, 1, 1, 1, 0, GL_RGBA, GL_FLOAT, new BBitmap(1, 1, [1, 2, 3, 4]));
            Check.Errors(gl, GL_INVALID_OPERATION);
            foreach ((int rowLength, int skipRows) in new[] { (1 << 30, 1 << 29), (1 << 30, 1 << 30), (Most, Most), (0, Most) })
            {
                gl.PixelStorei(GL_PACK_ROW_LENGTH, rowLength);
                gl.PixelStorei(GL_PACK_SKIP_ROWS, skipRows);
                gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_FLOAT, floats);
                Check.Errors(gl, GL_INVALID_OPERATION);
                gl.BindBuffer(GL_PIXEL_PACK_BUFFER, buffer);
                gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_FLOAT, 0L);
                Check.Errors(gl, GL_INVALID_OPERATION);
                gl.BindBuffer(GL_PIXEL_PACK_BUFFER, null);
            }

            Check.Equal(0, driver.GreatestLength, "what the driver was told");

            // If there is only one row, its length does not matter. Then the driver does not hear of it either.
            gl.PixelStorei(GL_PACK_SKIP_ROWS, 0);
            gl.PixelStorei(GL_UNPACK_SKIP_IMAGES, 0);
            gl.PixelStorei(GL_UNPACK_IMAGE_HEIGHT, Most);
            foreach (int rowLength in new[] { (1 << 27) + 1, (1 << 29) + 1, Most })
            {
                gl.PixelStorei(GL_UNPACK_ROW_LENGTH, rowLength);
                gl.PixelStorei(GL_PACK_ROW_LENGTH, rowLength);
                gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 2, 1, GL_RGBA, GL_FLOAT, floats);
                gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, buffer);
                gl.TexSubImage2D(GL_TEXTURE_2D, 0, 1, 0, 1, 1, GL_RGBA, GL_FLOAT, 0L);
                gl.TexImage3D(GL_TEXTURE_3D, 0, GL_RGBA32F, 2, 1, 1, 0, GL_RGBA, GL_FLOAT, 0L);
                gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, null);
                var read = new float[8];
                gl.ReadPixels(0, 0, 2, 1, GL_RGBA, GL_FLOAT, MemoryMarshal.AsBytes(read.AsSpan()));
                Check.Equal("1 2 3 4 1 2 3 4", string.Join(' ', read), "two texels");
                gl.BindBuffer(GL_PIXEL_PACK_BUFFER, gl.CreateBuffer());
                gl.BufferData(GL_PIXEL_PACK_BUFFER, 32, GL_STREAM_READ);
                gl.ReadPixels(0, 0, 2, 1, GL_RGBA, GL_FLOAT, 0L);
                var bytes = new byte[32];
                gl.GetBufferSubData(GL_PIXEL_PACK_BUFFER, 0, new Memory(bytes));
                gl.BindBuffer(GL_PIXEL_PACK_BUFFER, null);
                Check.Equal("1 2 3 4 1 2 3 4", string.Join(' ', MemoryMarshal.Cast<byte, float>(bytes).ToArray()), "the same in a buffer");
                Check.Errors(gl);
            }

            Check.Equal(0, driver.GreatestLength, "what the driver was told about single rows");

            // For two of them, it has to.
            gl.PixelStorei(GL_UNPACK_ROW_LENGTH, 2);
            gl.PixelStorei(GL_UNPACK_IMAGE_HEIGHT, 0);
            gl.PixelStorei(GL_PACK_ROW_LENGTH, 3);
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 2, GL_RGBA, GL_FLOAT, floats);
            Check.Equal(2, driver.GreatestLength, "the length of two rows");
            var texels = new float[16];
            gl.ReadPixels(0, 0, 1, 2, GL_RGBA, GL_FLOAT, MemoryMarshal.AsBytes(texels.AsSpan()));
            Check.Equal("1 2 3 4 0 0 0 0 0 0 0 0 9 10 11 12", string.Join(' ', texels), "the first texel of two rows");
            Check.Errors(gl);
        }
    }

    /// <summary>The same numbers again with integers that have no end.</summary>
    private static void RowsOfImages()
    {
        var random = new Random(8);
        int[] numbers = [0, 1, 2, 3, 5, 255, 256, 1 << 16, (1 << 29) - 1, 1 << 29, (1 << 29) + 1, 1 << 30, int.MaxValue - 1, int.MaxValue];
        int[] sizes = [1, 2, 3, 4, 6, 8, 12, 16];
        int tooLarge = 0;
        for (int i = 0; i < 50_000; i++)
        {
            var store = new PixelStore { Alignment = 1 << random.Next(4), RowLength = Pick(), ImageHeight = Pick(), SkipPixels = Pick(), SkipRows = Pick(), SkipImages = Pick() };
            (int width, int height, int depth, int size) = (random.Next(5), random.Next(5), random.Next(5), sizes[random.Next(sizes.Length)]);
            BigInteger stride = ((new BigInteger(store.RowLength == 0 ? width : store.RowLength) * size) + store.Alignment - 1) / store.Alignment * store.Alignment;
            BigInteger imageStride = stride * (store.ImageHeight == 0 ? height : store.ImageHeight);
            BigInteger start = (store.SkipImages * imageStride) + (store.SkipRows * stride) + (new BigInteger(store.SkipPixels) * size);
            BigInteger end = width * height * depth == 0 ? 0 : start + ((depth - 1) * imageStride) + ((height - 1) * stride) + (width * size);
            TexelRows rows = TexelRows.Of(width, height, depth, size, store);
            Check.Equal((Limit(start), Limit(imageStride), Limit(stride), Limit(end)), (rows.Start, rows.ImageStride, rows.Stride, rows.End), $"{width}x{height}x{depth} texels of {size} bytes with {store}");
            if (end > long.MaxValue)
                tooLarge++;
        }

        Check.That(tooLarge > 5_000, $"more than {tooLarge} images without an end");

        int Pick() => numbers[random.Next(numbers.Length)];
        static long Limit(BigInteger number) => (long)BigInteger.Min(number, long.MaxValue);
    }

    private static void LargeReads(WebGLDevice device)
    {
        const int Width = 4200;
        const int Height = 4100;
        int[] marked = [0, 1, 1999, 3994, 3995, 3996, 4099];
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("EXT_color_buffer_float");
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());

        // Drivers hand out the first of these themselves.
        Play(GL_RGB10_A2, GL_RGBA, GL_UNSIGNED_INT_2_10_10_10_REV, i => i / 1023f, i => 0xC0000000 | (uint)i);
        Play(GL_R11F_G11F_B10F, GL_RGB, GL_UNSIGNED_INT_10F_11F_11F_REV, i => i, i => (uint)BitConverter.HalfToUInt16Bits((Half)i) >> 4);

        void Play(uint storage, uint format, uint type, Func<int, float> redOf, Func<int, uint> pixelOf)
        {
            WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
            gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
            gl.RenderbufferStorage(GL_RENDERBUFFER, storage, Width, Height);
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, renderbuffer);
            gl.Enable(GL_SCISSOR_TEST);
            for (int i = 0; i < marked.Length; i++)
            {
                gl.Scissor(0, marked[i], Width, 1);
                gl.ClearColor(redOf(i + 1), 0, 0, 1);
                gl.Clear(GL_COLOR_BUFFER_BIT);
            }

            foreach (int gap in new[] { 0, 4 })
            {
                long stride = (Width + gap) * 4L;
                gl.PixelStorei(GL_PACK_ROW_LENGTH, gap == 0 ? 0 : Width + gap);
                gl.BindBuffer(GL_PIXEL_PACK_BUFFER, gl.CreateBuffer());
                gl.BufferData(GL_PIXEL_PACK_BUFFER, 8 + (stride * Height), GL_STREAM_READ);
                gl.ReadPixels(0, 0, Width, Height, format, type, 8L);
                Check.Errors(gl);
                var bytes = new byte[stride * Height];
                gl.GetBufferSubData(GL_PIXEL_PACK_BUFFER, 8, new Memory(bytes));
                Check.Errors(gl);
                gl.DeleteBuffer((WebGLBuffer)gl.GetParameter(GL_PIXEL_PACK_BUFFER_BINDING).AsObject!);
                ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(bytes);
                for (int row = 0; row < Height; row++)
                {
                    int start = (int)(row * stride / 4);
                    uint expected = Array.IndexOf(marked, row) is >= 0 and int i ? pixelOf(i + 1) : 0;
                    Check.Equal((expected, expected), (pixels[start], pixels[start + Width - 1]), $"first and last pixel of row {row} of 0x{storage:X} with a gap of {gap}");
                    if (gap > 0 && row < Height - 1)
                        Check.Equal(0u, pixels[start + Width], $"the gap behind row {row} of 0x{storage:X}");
                }
            }

            gl.DeleteRenderbuffer(renderbuffer);
        }
    }

    /// <summary>The host gives the script another turn as long as it waits for something.</summary>
    private static void Answers(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        Waits(false, "a new context");
        WebGLQuery query = gl.CreateQuery(), other = gl.CreateQuery();
        WebGLSync first = gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)!, second = gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)!;
        Waits(true, "two fences");
        gl.DeleteSync(first);
        gl.DeleteSync(first);
        Waits(true, "one fence");
        EndTask();
        Check.Equal(GL_CONDITION_SATISFIED, gl.ClientWaitSync(second, 0, 0), "the fence in a later script");
        Waits(false, "a fence that is signaled");
        Check.Equal(GL_ALREADY_SIGNALED, gl.ClientWaitSync(second, 0, 0), "the same fence again");
        gl.DeleteSync(second);
        Waits(false, "no fence any more");

        gl.BeginQuery(GL_ANY_SAMPLES_PASSED, query);
        gl.EndQuery(GL_ANY_SAMPLES_PASSED);
        gl.BeginQuery(GL_ANY_SAMPLES_PASSED, other);
        gl.EndQuery(GL_ANY_SAMPLES_PASSED);
        Waits(true, "two queries");
        EndTask();
        Check.Equal(0d, gl.GetQueryParameter(query, GL_QUERY_RESULT).AsNumber, "no samples");
        Waits(true, "the second query");

        // The first one starts again, and the second one goes before there is an answer.
        gl.BeginQuery(GL_ANY_SAMPLES_PASSED, query);
        gl.EndQuery(GL_ANY_SAMPLES_PASSED);
        gl.DeleteQuery(other);
        Waits(true, "the first query again");
        EndTask();
        Check.That(gl.GetQueryParameter(query, GL_QUERY_RESULT_AVAILABLE).AsBoolean, "an answer");
        Waits(false, "no query");

        // What ends now has no answer before the next script, no matter when it began.
        gl.BeginQuery(GL_ANY_SAMPLES_PASSED, query);
        EndTask();
        gl.EndQuery(GL_ANY_SAMPLES_PASSED);
        gl.Finish();
        Check.That(!gl.GetQueryParameter(query, GL_QUERY_RESULT_AVAILABLE).AsBoolean, "no answer in the same script");
        EndTask();
        Check.That(gl.GetQueryParameter(query, GL_QUERY_RESULT_AVAILABLE).AsBoolean, "an answer in the next one");

        // Nobody gets an answer from a lost context.
        gl.GetExtension("WEBGL_lose_context");
        gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
        Waits(true, "a last fence");
        gl.LoseContext();
        Waits(false, "a lost context");
        Check.Errors(gl, ContextLost);

        void Waits(bool expected, string what) => Check.Equal(expected, gl.AwaitsAnswer, $"whether the page waits with {what}");

        void EndTask()
        {
            gl.Finish();
            gl.EndTask();
        }
    }

    /// <summary>A page must not see something change while its script runs (WebGL 2.0, 4.7.14), even if the graphics card is done by then.</summary>
    private static void AnswersStay(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGL2Context gl = device.CreateWebGL2Context())
        using (WebGLTurn.Enter())
        {
            WebGLSync fence = gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0)!;
            gl.EndTask();
            driver.Waits.Enqueue(GL_TIMEOUT_EXPIRED);
            driver.Waits.Enqueue(GL_CONDITION_SATISFIED);
            for (int i = 0; i < 2; i++)
            {
                Check.Equal(GL_TIMEOUT_EXPIRED, gl.ClientWaitSync(fence, 0, 0), "a fence that is not signaled yet");
                Check.Equal((double)GL_UNSIGNALED, gl.GetSyncParameter(fence, GL_SYNC_STATUS).AsNumber, "its state");
            }

            gl.EndTask();
            Check.Equal((double)GL_SIGNALED, gl.GetSyncParameter(fence, GL_SYNC_STATUS).AsNumber, "its state in the next script");
            Check.Equal(GL_ALREADY_SIGNALED, gl.ClientWaitSync(fence, 0, 0), "a fence that is signaled");

            // Only OpenGL ES can say that something has disturbed the clock.
            const uint GpuDisjoint = 0x8FBB;
            if (gl.GetExtension("EXT_disjoint_timer_query_webgl2") is not null)
            {
                driver.IsDisturbed = true;
                Check.Equal(device.Later.TellsDisturbances, gl.GetParameter(GpuDisjoint).AsBoolean, "whether something has disturbed the clock");
            }

            Check.Errors(gl);
        }
    }

    /// <summary>A driver can find fault with a framebuffer that is fine for everybody else.</summary>
    private static void RightFramebuffer(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGL2Context gl = device.CreateWebGL2Context())
        using (WebGLTurn.Enter())
        {
            WebGLFramebuffer read = gl.CreateFramebuffer();
            gl.BindFramebuffer(GL_FRAMEBUFFER, read);
            Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA8);
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            Attach(gl, GL_COLOR_ATTACHMENT0, GL_RGBA8);
            gl.BindFramebuffer(GL_READ_FRAMEBUFFER, read);
            driver.Checked.Clear();
            gl.CheckFramebufferStatus(GL_READ_FRAMEBUFFER);
            gl.CheckFramebufferStatus(GL_DRAW_FRAMEBUFFER);
            Check.Equal($"{GL_READ_FRAMEBUFFER} {GL_DRAW_FRAMEBUFFER}", string.Join(' ', driver.Checked), "what the driver was asked about");
            Check.Errors(gl);
        }
    }

    private static void AttributeArguments(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach ((int size, uint type, int stride, uint expected) in new[] { (5, GL_FLOAT, 0, GL_INVALID_VALUE), (2, 77u, 0, GL_INVALID_ENUM), (2, GL_FLOAT, 300, GL_INVALID_VALUE), (2, GL_FLOAT, 3, GL_INVALID_OPERATION) })
        {
            gl.VertexAttribPointer(0, size, type, false, stride, 0);
            Check.Errors(gl, expected);
        }

        gl.VertexAttribIPointer(0, 5, GL_INT, 0, 0);
        gl.VertexAttribIPointer(0, 2, GL_FLOAT, 0, 0);
        Check.Errors(gl, GL_INVALID_VALUE, GL_INVALID_ENUM);

        gl.VertexAttribDivisor(0, uint.MaxValue);
        Check.Equal((double)uint.MaxValue, gl.GetVertexAttrib(0, GL_VERTEX_ATTRIB_ARRAY_DIVISOR).AsNumber, "a divisor with all bits");
        Check.Errors(gl);
    }

    /// <summary>
    /// A level can be part of a framebuffer if it lies between the first and the last one (OpenGL ES 3.0, 4.4.4.1). Chromium also
    /// takes the first one if it lies beyond the last, and fails a page of Khronos for that
    /// (immutable-tex-render-feedback.html). With fixed storage, neither of the two counts.
    /// </summary>
    private static void LevelsInFramebuffers(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        foreach (bool isFixed in new[] { false, true })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D, texture);
            if (isFixed)
                gl.TexStorage2D(GL_TEXTURE_2D, 3, GL_RGBA8, 4, 4);
            for (int level = 0; level < 3 && !isFixed; level++)
                gl.TexImage2D(GL_TEXTURE_2D, level, (int)GL_RGBA8, 4 >> level, 4 >> level, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            foreach ((int first, int last, string levels) in new[] { (0, 1000, "012"), (1, 1000, "12"), (0, 1, "01"), (1, 1, "1"), (1, 0, ""), (2, 0, ""), (2, 1, "") })
            {
                gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_BASE_LEVEL, first);
                gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, last);
                string found = "";
                for (int level = 0; level < 3; level++)
                {
                    gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, level);
                    found += gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE ? level : "";
                }

                Check.Equal(isFixed ? "012" : levels, found, $"levels from {first} to {last} that can be drawn into");
            }

            Check.Errors(gl);
        }
    }

    /// <summary>What is drawn is encoded, as in every other framebuffer with such a format.</summary>
    private static void EncodedDrawingBuffer(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.DrawingBufferStorage(GL_SRGB8_ALPHA8, 4, 4);
        gl.ClearColor(0.5f, 0.25f, 1, 0.5f);
        gl.Clear(GL_COLOR_BUFFER_BIT);
        Check.Errors(gl);
        Check.Equal("188,137,255,128", Pixel(gl, 1, 1), "the colour");
        Check.Equal((double)GL_SRGB, gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_BACK, GL_FRAMEBUFFER_ATTACHMENT_COLOR_ENCODING).AsNumber, "the encoding");
        Check.Errors(gl);
    }

    /// <summary>
    /// Chromium passes on what the graphics card promises for <c>mediump</c>. With Mesa, that is 16 bits. Here, no shader
    /// on a PC gets fewer than 32, so the answers are the same for all.
    /// </summary>
    private static void Precision(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (uint shader in new[] { GL_VERTEX_SHADER, GL_FRAGMENT_SHADER })
        {
            foreach (uint type in new[] { GL_LOW_FLOAT, GL_MEDIUM_FLOAT, GL_HIGH_FLOAT })
                Check.Equal(new WebGLShaderPrecisionFormat(127, 127, 23), gl.GetShaderPrecisionFormat(shader, type), $"precision 0x{type:X}");
            foreach (uint type in new[] { GL_LOW_INT, GL_MEDIUM_INT, GL_HIGH_INT })
                Check.Equal(new WebGLShaderPrecisionFormat(31, 30, 0), gl.GetShaderPrecisionFormat(shader, type), $"precision 0x{type:X}");
        }

        Check.Errors(gl);
    }

    private static void Lost(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("WEBGL_lose_context");
        gl.LoseContext();
        Check.Errors(gl, ContextLost);
        Check.That(gl.FenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0) is null, "no fence");
        Check.Equal(WebGLValue.Null, gl.GetIndexedParameter(GL_UNIFORM_BUFFER_BINDING, 0), "no buffer");
        Check.Equal(WebGLValue.Null, gl.GetInternalformatParameter(GL_RENDERBUFFER, GL_RGBA8, GL_SAMPLES), "no numbers of samples");
        gl.TexStorage3D(GL_TEXTURE_3D, 1, GL_RGBA8, 1, 1, 1);
        gl.BlitFramebuffer(0, 0, 1, 1, 0, 0, 1, 1, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        gl.BeginTransformFeedback(GL_POINTS);
        Check.Errors(gl);
    }

    /// <summary>Compares with the definition, pixel by pixel (OpenGL ES 3.0, 4.3.3, and WebGL 2.0, 4.7.4).</summary>
    private static void BlitRanges()
    {
        var chance = new Random(1);
        int count = 0;
        for (int i = 0; i < 200_000; i++)
        {
            int[] numbers = [.. Enumerable.Range(0, 4).Select(_ => chance.Next(-9, 20))];
            (int source0, int source1, int target0, int target1) = (numbers[0], numbers[1], numbers[2], numbers[3]);
            (int sourceSize, int targetSize) = (chance.Next(1, 12), chance.Next(1, 12));
            PixelRange range = PixelRange.OfBlit(source0, source1, sourceSize, target0, target1, targetSize);
            for (int pixel = -1; pixel <= targetSize; pixel++)
            {
                bool isInRange = pixel >= range.First && pixel < range.First + range.Length;
                count += isInRange ? 1 : 0;
                if (isInRange != IsFromSource(pixel))
                    Check.That(false, $"pixel {pixel} {(isInRange ? "out of" : "in")} the range for {source0}..{source1} of {sourceSize} into {target0}..{target1} of {targetSize}");
            }

            bool IsFromSource(int pixel)
            {
                if (pixel < 0 || pixel >= targetSize || pixel < Math.Min(target0, target1) || pixel >= Math.Max(target0, target1) || source0 == source1)
                    return false;

                // Twice the centre, times the width of the target
                int whole = target1 - target0;
                int from = (2 * source0 * whole) + (((2 * pixel) + 1 - (2 * target0)) * (source1 - source0));
                return whole > 0 ? from >= 0 && from < 2 * sourceSize * whole : from <= 0 && from > 2 * sourceSize * whole;
            }
        }

        Check.That(count > 100_000, $"more pixels than {count}");

        // The greatest numbers that the operation takes
        Check.Equal(new PixelRange(0, 8), PixelRange.OfBlit(0, int.MaxValue, int.MaxValue, 0, int.MaxValue, 8), "a range as long as possible");
        Check.Equal(new PixelRange(7, 1), PixelRange.OfBlit(int.MinValue, -1, 8, int.MinValue + 8, 7, 8) is { Length: 0 } ? new PixelRange(7, 1) : default, "a range that lies before the source");
        Check.Equal(default, PixelRange.OfBlit(5, 5, 8, 0, 8, 8), "a range of no pixels");
        Check.Equal(new PixelRange(2, 3), new PixelRange(0, 8).Intersect(2, 5), "a part of a range");
        Check.Equal(default, new PixelRange(0, 2).Intersect(long.MinValue, -1), "no part of a range");
    }

    // ---- help ------------------------------------------------------------------------------------------------------

    /// <summary>Attaches a new renderbuffer with 4 x 4 pixels to what is bound.</summary>
    private static WebGLRenderbuffer Attach(WebGL2Context gl, uint place, uint format, uint target = GL_FRAMEBUFFER)
    {
        WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
        gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
        gl.RenderbufferStorage(GL_RENDERBUFFER, format, 4, 4);
        gl.FramebufferRenderbuffer(target, place, GL_RENDERBUFFER, renderbuffer);
        return renderbuffer;
    }
}
