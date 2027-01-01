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
        WebGLDevices.Add(tests, "webgl 2: arguments count without a buffer, too", AttributeArguments);
        WebGLDevices.Add(tests, "webgl 2: a drawing buffer in sRGB", EncodedDrawingBuffer);
        WebGLDevices.Add(tests, "webgl 2: nothing comes of a lost context", Lost);
        tests.Add(("webgl 2: which pixels of a blit come from the source", BlitRanges));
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
            Check.Equal(0.0, gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE).AsNumber, "what is attached");
        }

        // Table 3.14 of OpenGL ES 3.0: a stencil holds whole numbers.
        Attach(gl, GL_STENCIL_ATTACHMENT, GL_STENCIL_INDEX8);
        Check.Equal((double)GL_UNSIGNED_INT, gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_STENCIL_ATTACHMENT, GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE).AsNumber, "the kind of numbers in a stencil");
        Check.Errors(gl);

        Check.Equal(WebGLValue.Null, gl.GetInternalformatParameter(GL_RENDERBUFFER, GL_RGBA8, GL_RENDERBUFFER_SAMPLES), "a question that nobody knows");
        Check.Errors(gl, GL_INVALID_ENUM);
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
    /// What an image element can become (WebGL 2.0, 3.7.6, and the table of texImage2D in 5.14.8). Some of these calls end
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
            BlitRange range = BlitRange.Of(source0, source1, sourceSize, target0, target1, targetSize);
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
        Check.Equal(new BlitRange(0, 8), BlitRange.Of(0, int.MaxValue, int.MaxValue, 0, int.MaxValue, 8), "a range as long as possible");
        Check.Equal(new BlitRange(7, 1), BlitRange.Of(int.MinValue, -1, 8, int.MinValue + 8, 7, 8) is { Length: 0 } ? new BlitRange(7, 1) : default, "a range that lies before the source");
        Check.Equal(default, BlitRange.Of(5, 5, 8, 0, 8, 8), "a range of no pixels");
        Check.Equal(new BlitRange(2, 3), new BlitRange(0, 8).Intersect(2, 5), "a part of a range");
        Check.Equal(default, new BlitRange(0, 2).Intersect(long.MinValue, -1), "no part of a range");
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
