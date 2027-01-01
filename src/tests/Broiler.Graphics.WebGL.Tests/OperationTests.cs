using Broiler.Graphics.Tests.Shared;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// What a script cannot see of the operations: that wrong calls do not reach the driver, what they say, how
/// memory is copied, and what C# callers get. Every operation with every error is in the scripts of
/// Broiler.Graphics.WebGL.JSeal.Tests, together with Chromium's answers (roadmap M2-5 and M3-15).
/// </summary>
internal static class OperationTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        WebGLDevices.Add(tests, "operation: wrong calls stay away from the driver and say what is wrong", WrongCalls);
        WebGLDevices.Add(tests, "operation: questions about the state never go to the driver", KnowsItsState);
        WebGLDevices.Add(tests, "operation: an error of the driver reaches the page", DriverErrors);
        WebGLDevices.Add(tests, "operation: null is a mistake of the caller and not of the page", NullArguments);
        WebGLDevices.Add(tests, "operation: memory is copied last, and only if all is well", CopiesLast);
        WebGLDevices.Add(tests, "operation: reading into part of an array", ReadsIntoPart);
        WebGLDevices.Add(tests, "operation: a script never sees memory of the application", NoForeignMemory);
        WebGLDevices.Add(tests, "operation: large buffers", LargeBuffers);
        WebGLDevices.Add(tests, "operation: a buffer without memory is empty", NoMemory);
        WebGLDevices.Add(tests, "operation: a program that the driver refuses is not linked", DriverRefusesProgram);
        WebGLDevices.Add(tests, "operation: attributes get places, and matrices several", AttributePlaces);
        WebGLDevices.Add(tests, "operation: a shader without a colour leaves the pixels alone", NoColor);
        WebGLDevices.Add(tests, "operation: points are as large as the shader says", PointSize);
        WebGLDevices.Add(tests, "operation: a new link replaces the program of the driver", Relinking);
    }

    /// <summary>
    /// The core has to say no by itself, whatever the driver would do. So after each wrong call the test asks
    /// the driver behind the context's back whether it has seen anything.
    /// </summary>
    private static void WrongCalls(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(attributes: new WebGLContextAttributes { Stencil = true });
        using WebGLContext other = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        var messages = new List<string>();
        gl.ErrorRecorded += messages.Add;
        WebGLProgram program = Prepare(gl);
        WebGLUniformLocation location = gl.GetUniformLocation(program, "colour")!;
        WebGLUniformLocation another = other.GetUniformLocation(Link(other), "colour")!;
        WebGLBuffer indices = gl.CreateBuffer();
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, indices);
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, null);
        Check.Errors(gl);

        const uint Missing = 0x0404;
        const uint NextAttribute = 1;
        uint tooMany = (uint)device.Limits.VertexAttributes;
        Expect(() => gl.CreateShader(GL_TEXTURE_2D), "INVALID_ENUM: createShader: The type is neither");
        Expect(() => gl.GetShaderParameter(gl.CreateShader(GL_VERTEX_SHADER)!, GL_LINK_STATUS), "INVALID_ENUM: getShaderParameter: Shaders have no such parameter.");
        Expect(() => gl.AttachShader(program, gl.CreateShader(GL_VERTEX_SHADER)!), "INVALID_OPERATION: attachShader: The program already has");
        Expect(() => gl.AttachShader(gl.CreateProgram(), other.CreateShader(GL_VERTEX_SHADER)!), "INVALID_OPERATION: attachShader: The object belongs to another context.");
        Expect(() => gl.GetProgramParameter(program, GL_COMPILE_STATUS), "INVALID_ENUM: getProgramParameter: Programs have no such parameter.");
        Expect(() => gl.UseProgram(gl.CreateProgram()), "INVALID_OPERATION: useProgram: The program is not linked.");
        Expect(() => gl.GetAttribLocation(gl.CreateProgram(), "a"), "INVALID_OPERATION: getAttribLocation: The program is not linked.");
        Expect(() => gl.GetUniformLocation(program, "a$"), "INVALID_VALUE: getUniformLocation: The name has a character");
        Expect(() => gl.GetUniformLocation(program, new string('a', 257)), "INVALID_VALUE: getUniformLocation: The name has more than 256 characters.");
        Expect(() => gl.Uniform4f(another, 1, 1, 1, 1), "INVALID_OPERATION: uniform4f: The location is not one of the program in use");
        Expect(() => gl.BindBuffer(GL_TEXTURE_2D, null), "INVALID_ENUM: bindBuffer: There is no such target");
        Expect(() => gl.BindBuffer(GL_ARRAY_BUFFER, indices), "INVALID_OPERATION: bindBuffer: A buffer with indices cannot hold anything else");
        Expect(() => gl.BufferData(GL_TEXTURE_2D, 4, GL_STATIC_DRAW), "INVALID_ENUM: bufferData: There is no such target");
        Expect(() => gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, 4, GL_STATIC_DRAW), "INVALID_OPERATION: bufferData: No buffer is bound");
        Expect(() => gl.BufferData(GL_ARRAY_BUFFER, 4, GL_FLOAT), "INVALID_ENUM: bufferData: There is no such usage.");
        Expect(() => gl.BufferData(GL_ARRAY_BUFFER, -1, GL_STATIC_DRAW), "INVALID_VALUE: bufferData: The size is negative.");
        Expect(() => gl.BufferData(GL_ARRAY_BUFFER, (IWebGLClientMemory?)null, GL_STATIC_DRAW), "INVALID_VALUE: bufferData: There is no data.");
        Expect(() => gl.EnableVertexAttribArray(tooMany), "INVALID_VALUE: enableVertexAttribArray: There are not that many");
        Expect(() => gl.VertexAttribPointer(tooMany, 4, GL_FLOAT, false, 0, 0), "INVALID_VALUE: vertexAttribPointer: There are not that many");
        Expect(() => gl.Viewport(0, 0, -1, 0), "INVALID_VALUE: viewport: The width or the height");
        Expect(() => gl.Clear(1), "INVALID_VALUE: clear: The mask has a bit");
        Expect(() => gl.DrawArrays(GL_TRIANGLES, 0, -1), "INVALID_VALUE: drawArrays: The first vertex or");
        Expect(() => gl.DrawArrays(7, 0, 3), "INVALID_ENUM: drawArrays: There is no such mode.");
        Expect(() => gl.DrawArrays(GL_TRIANGLES, 1, 3), "INVALID_OPERATION: drawArrays: A buffer does not have that many vertices.");
        Expect(() => gl.DrawArrays(GL_TRIANGLES, int.MaxValue, int.MaxValue), "INVALID_OPERATION: drawArrays: A buffer does not have");
        Expect(() => gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, new byte[3]), "INVALID_OPERATION: readPixels: There is not enough room for the pixels.");
        Expect(() => gl.ReadPixels(0, 0, 1, 1, GL_RGB, GL_UNSIGNED_BYTE, new byte[4]), "INVALID_OPERATION: readPixels: The framebuffer can be read in one usual format");
        Expect(() => gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4, new byte[4]), "INVALID_OPERATION: readPixels: The framebuffer can be read in one usual format");

        // Chromium does not look at these as long as no buffer is bound. The specification says nothing of
        // the kind.
        gl.BindBuffer(GL_ARRAY_BUFFER, null);
        Expect(() => gl.VertexAttribPointer(0, 5, GL_FLOAT, false, 0, 0), "INVALID_VALUE: vertexAttribPointer: The size is not 1, 2, 3 or 4.");
        Expect(() => gl.VertexAttribPointer(0, 4, GL_INT, false, 0, 0), "INVALID_ENUM: vertexAttribPointer: Vertex attributes cannot have this type.");
        Expect(() => gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 256, 0), "INVALID_VALUE: vertexAttribPointer: The stride is negative or");
        Expect(() => gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 6, 0), "INVALID_OPERATION: vertexAttribPointer: The stride and the offset have to be");
        Expect(() => gl.VertexAttribPointer(0, 4, GL_FLOAT, false, 0, 4), "INVALID_OPERATION: vertexAttribPointer: There is an offset, but");

        gl.EnableVertexAttribArray(NextAttribute);
        Expect(() => gl.DrawArrays(GL_TRIANGLES, 0, 3), "INVALID_OPERATION: drawArrays: A vertex attribute is enabled but has no buffer.");
        gl.UseProgram(null);
        Expect(() => gl.DrawArrays(GL_TRIANGLES, 0, 3), "INVALID_OPERATION: drawArrays: No linked program is in use.");
        Expect(() => gl.Uniform4f(location, 1, 1, 1, 1), "INVALID_OPERATION: uniform4f: The location is not one of the program in use");

        // The wrong calls have changed nothing.
        Check.Equal("0,0,0,0", Pixel(gl, 0, 0), "pixel");
        Check.Errors(other);

        void Expect(Action call, string message)
        {
            messages.Clear();
            call();
            Check.That(messages.Count == 1 && messages[0].StartsWith(message, StringComparison.Ordinal), $"\"{message}\", and not \"{string.Join(" | ", messages)}\"");
            Check.Equal(GL_NO_ERROR, device.Functions.GetError(), $"error of the driver after \"{message}\"");
            uint code = message.Split(':')[0] switch
            {
                "INVALID_ENUM" => GL_INVALID_ENUM,
                "INVALID_VALUE" => GL_INVALID_VALUE,
                "INVALID_OPERATION" => GL_INVALID_OPERATION,
                _ => Missing,
            };
            Check.Errors(gl, code);
        }
    }

    /// <summary>
    /// Asking a driver takes much longer, and it may know names that WebGL does not have, or crash with them. So the
    /// test changes everything in the driver behind the context's back, and no answer may change.
    /// </summary>
    private static void KnowsItsState(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(attributes: new WebGLContextAttributes { Stencil = true });
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        WebGLProgram program = Prepare(gl);
        SetColor(gl, program, 0.1f, 0.2f, 0.3f);
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 4, 4, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
        gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 5, 6);
        gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
        gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, (WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject, 0);
        string[] before = [.. Ask()];
        Check.That(before.Length > 120, $"many answers, and not {before.Length}");

        var driver = device.Functions;
        foreach (uint capability in new[] { GL_BLEND, GL_CULL_FACE, GL_DEPTH_TEST, GL_POLYGON_OFFSET_FILL, GL_SAMPLE_ALPHA_TO_COVERAGE, GL_SAMPLE_COVERAGE, GL_SCISSOR_TEST, GL_STENCIL_TEST })
            driver.Enable(capability);
        driver.Disable(GL_DITHER);
        driver.BlendColor(0.5f, 0.5f, 0.5f, 0.5f);
        driver.BlendEquation(GL_FUNC_SUBTRACT);
        driver.BlendFunc(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
        driver.ClearColor(0.5f, 0.5f, 0.5f, 0.5f);
        driver.ClearDepthf(0.5f);
        driver.ClearStencil(5);
        driver.ColorMask(false, true, false, true);
        driver.CullFace(GL_FRONT);
        driver.DepthFunc(GL_ALWAYS);
        driver.DepthMask(false);
        driver.DepthRangef(0.2f, 0.3f);
        driver.FrontFace(GL_CW);
        driver.PixelStorei(GL_PACK_ALIGNMENT, 2);
        driver.PixelStorei(GL_UNPACK_ALIGNMENT, 2);
        driver.PolygonOffset(1, 2);
        driver.SampleCoverage(0.5f, true);
        driver.Scissor(1, 2, 3, 4);
        driver.Viewport(1, 2, 3, 4);
        driver.StencilFunc(GL_LESS, 3, 4);
        driver.StencilMask(5);
        driver.StencilOp(GL_INCR, GL_DECR, GL_INVERT);
        driver.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
        driver.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        driver.BufferData(GL_ARRAY_BUFFER, 77, GL_STREAM_DRAW);
        driver.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 7, 8);
        driver.VertexAttribPointer(0, 1, GL_SHORT, true, 6, 8);
        driver.VertexAttrib4f(1, 5, 6, 7, 8);
        driver.EnableVertexAttribArray(1);
        driver.Uniform4fv(program.Linked!.Uniforms[0].LocationOf(0), [9, 9, 9, 9]);
        driver.BindBuffer(GL_ARRAY_BUFFER, 0);
        driver.BindFramebuffer(GL_FRAMEBUFFER, 0);
        driver.BindRenderbuffer(GL_RENDERBUFFER, 0);
        driver.BindTexture(GL_TEXTURE_2D, 0);
        driver.ActiveTexture(GL_TEXTURE0 + 3);
        driver.UseProgram(0);
        Check.Equal(0u, driver.GetError(), "error of the driver");
        string[] after = [.. Ask()];
        Check.Equal("", string.Join(", ", before.Zip(after).Where(pair => pair.First != pair.Second).Select(pair => $"{pair.Second} and not {pair.First}")), "answers that have changed");

        // Every number that could be a name. The others are errors, and the core gives those too.
        IEnumerable<string> Ask()
        {
            WebGLUniformLocation colour = gl.GetUniformLocation(program, "colour")!;
            yield return $"uniform {Text(gl.GetUniform(program, colour))}";
            yield return $"status {gl.CheckFramebufferStatus(GL_FRAMEBUFFER)}";
            for (uint name = 0; name < 0x9400; name++)
            {
                foreach ((string question, Func<uint, WebGLValue> ask) in new (string, Func<uint, WebGLValue>)[]
                {
                    ("getParameter", gl.GetParameter), ("getTexParameter", name => gl.GetTexParameter(GL_TEXTURE_2D, name)), ("getVertexAttrib 0", name => gl.GetVertexAttrib(0, name)),
                    ("getVertexAttrib 1", name => gl.GetVertexAttrib(1, name)), ("getBufferParameter", name => gl.GetBufferParameter(GL_ARRAY_BUFFER, name)),
                    ("getRenderbufferParameter", name => gl.GetRenderbufferParameter(GL_RENDERBUFFER, name)), ("getProgramParameter", name => gl.GetProgramParameter(program, name)),
                    ("getFramebufferAttachmentParameter", name => gl.GetFramebufferAttachmentParameter(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, name)),
                })
                {
                    WebGLValue answer = ask(name);
                    if (gl.GetError() == 0)
                        yield return $"{question} 0x{name:X} {Text(answer)}";
                }
            }
        }

        static string Text(WebGLValue value) => value.Kind switch
        {
            WebGLValueKind.Integers => string.Join(' ', value.AsIntegers),
            WebGLValueKind.UnsignedIntegers => string.Join(' ', value.AsUnsignedIntegers),
            WebGLValueKind.Floats => string.Join(' ', value.AsFloats),
            WebGLValueKind.Booleans => string.Join(' ', value.AsBooleans),
            WebGLValueKind.Number => value.AsNumber.ToString(),
            WebGLValueKind.Boolean => value.AsBoolean.ToString(),
            WebGLValueKind.String => value.AsString,
            WebGLValueKind.Object => value.AsObject.GetType().Name + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value.AsObject),
            _ => "null",
        };
    }

    /// <summary>The errors stay in the driver until somebody asks, which debug builds do all the time.</summary>
    private static void DriverErrors(WebGLDevice device) => Drawing.AskDriverAlways(false, () =>
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.Clear(0);
        device.Functions.Enable(0xFFFF);
        gl.Clear(1);
        Check.Errors(gl, GL_INVALID_VALUE, GL_INVALID_ENUM);

        // An error that came before is not taken for one of the layer's own work.
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        device.Functions.Enable(0xFFFF);
        gl.BufferData(GL_ARRAY_BUFFER, 4, GL_STATIC_DRAW);
        device.Functions.Enable(0xFFFF);
        gl.BufferData(GL_ARRAY_BUFFER, [1, 2, 3], GL_STATIC_DRAW);
        Check.Equal(3, gl.GetBufferParameter(GL_ARRAY_BUFFER, GL_BUFFER_SIZE).AsNumber, "size of the buffer");
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        device.Functions.Enable(0xFFFF);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        device.Functions.Enable(0xFFFF);
        gl.GenerateMipmap(GL_TEXTURE_2D);
        device.Functions.Enable(0xFFFF);
        gl.Resize(3, 3);
        Check.That(!gl.IsContextLost, "a context that is still there");
        Check.Errors(gl, GL_INVALID_ENUM);
    });

    private static void NullArguments(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLShader shader = gl.CreateShader(GL_VERTEX_SHADER)!;
        WebGLProgram program = Link(gl);
        Check.Throws<ArgumentNullException>(() => gl.ShaderSource(null!, ""));
        Check.Throws<ArgumentNullException>(() => gl.ShaderSource(shader, null!));
        Check.Throws<ArgumentNullException>(() => gl.CompileShader(null!));
        Check.Throws<ArgumentNullException>(() => gl.AttachShader(null!, shader));
        Check.Throws<ArgumentNullException>(() => gl.AttachShader(program, null!));
        Check.Throws<ArgumentNullException>(() => gl.LinkProgram(null!));
        Check.Throws<ArgumentNullException>(() => gl.GetUniformLocation(program, null!));
        Check.Throws<ArgumentNullException>(() => gl.GetAttribLocation(null!, "a"));
        Check.Throws<ArgumentNullException>(() => device.TryCreateContext(null!, 1, 1, out _, out _));
        Check.Throws<InvalidOperationException>(() => gl.GetShaderParameter(shader, GL_COMPILE_STATUS).AsNumber.ToString());
        Check.Throws<InvalidOperationException>(() => gl.GetShaderParameter(shader, GL_SHADER_TYPE).AsBoolean.ToString());
        Check.Errors(gl);
    }

    private static void CopiesLast(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(3, 2);
        using WebGLTurn turn = WebGLTurn.Enter();
        var memory = new ScriptMemory(new byte[24], WebGLElementType.Uint8);

        gl.BufferData(GL_ARRAY_BUFFER, memory, GL_STATIC_DRAW);
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        gl.BufferData(GL_ARRAY_BUFFER, memory, GL_FLOAT);
        gl.ReadPixels(0, 0, 3, 3, GL_RGBA, GL_UNSIGNED_BYTE, memory);
        gl.ReadPixels(0, 0, 0, 7, GL_RGBA, GL_UNSIGNED_BYTE, memory);
        Check.Equal("", memory.Log, "copies for calls that fail or do nothing");
        Check.Errors(gl, GL_INVALID_OPERATION, GL_INVALID_ENUM);

        gl.BufferData(GL_ARRAY_BUFFER, memory, GL_STATIC_DRAW);
        Check.Equal("out 0+24", memory.TakeLog(), "copies for bufferData");
        gl.ReadPixels(1, 0, 2, 2, GL_RGBA, GL_UNSIGNED_BYTE, memory);
        Check.Equal("in 0+16", memory.TakeLog(), "copies for readPixels");

        // Pixels outside of the buffer keep what the script has there.
        gl.ReadPixels(2, 1, 2, 2, GL_RGBA, GL_UNSIGNED_BYTE, memory);
        Check.Equal("out 0+16 in 0+16", memory.TakeLog(), "copies for readPixels across the edge");

        // Only some types go with the bytes of a pixel.
        foreach (WebGLElementType type in Enum.GetValues<WebGLElementType>())
        {
            gl.ReadPixels(0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, new ScriptMemory(new byte[8], type));
            Check.Errors(gl, type is WebGLElementType.Uint8 or WebGLElementType.Uint8Clamped ? [] : [GL_INVALID_OPERATION]);
        }
    }

    private static void ReadsIntoPart(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext(3, 2);
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl);
        for (int i = 0; i < 6; i++)
            Fill(gl, program, i % 3, i / 3, 1, 1, (10 + i) / 255f, 0, 0);

        // Every place of a box around the drawing buffer, with all sizes: what lies inside is copied to its
        // place, and what lies outside stays 99.
        for (int x = -3; x <= 4; x++)
        {
            for (int y = -3; y <= 3; y++)
            {
                for (int width = 0; width <= 5; width++)
                {
                    for (int height = 0; height <= 4; height++)
                    {
                        var pixels = new byte[(width * height * 4) + 4];
                        pixels.AsSpan().Fill(99);
                        gl.ReadPixels(x, y, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
                        for (int i = 0; i < width * height; i++)
                        {
                            (int column, int row) = (x + (i % width), y + (i / width));
                            bool isInside = column is >= 0 and < 3 && row is >= 0 and < 2;
                            int expected = isInside ? 10 + (row * 3) + column : 99;
                            Check.That(pixels[i * 4] == expected && pixels[(i * 4) + 3] == (isInside ? 255 : 99), $"{expected} at {column},{row} of the box {x},{y},{width},{height}");
                        }

                        Check.That(pixels[^4..].All(value => value == 99), "nothing behind the last pixel");
                    }
                }
            }
        }

        Check.Errors(gl);
    }

    /// <summary>
    /// The pixels take a detour through a block that others in the application use, too. If the driver writes
    /// nothing, what they have left there must not reach the script.
    /// </summary>
    private static void NoForeignMemory(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.ClearColor(1, 1, 1, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            var memory = new ScriptMemory(new byte[8 * 8 * 4], WebGLElementType.Uint8);
            foreach (int x in new[] { 0, 3 })
            {
                for (int i = 0; i < 20; i++)
                {
                    byte[] secret = ArrayPool<byte>.Shared.Rent(memory.Bytes.Length);
                    secret.AsSpan().Fill(77);
                    ArrayPool<byte>.Shared.Return(secret);
                    memory.Bytes.AsSpan().Fill(5);
                    driver.ReadsNothing = true;
                    gl.ReadPixels(x, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, memory);
                    driver.ReadsNothing = false;
                    Check.That(!memory.Bytes.Contains((byte)77), "nothing of the application's memory");
                }

                gl.ReadPixels(x, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, memory);
                Check.Equal(255, memory.Bytes[0], "pixel of a driver that reads again");
            }
        }
    }

    private static void LargeBuffers(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl, "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 2.0; }");
        SetColor(gl, program, 0, 1, 0);

        // Three megabytes and a bit take more than one step. All of it is zero, so the last point is in the
        // middle.
        const int Points = (3 << 17) + 5;
        gl.BufferData(GL_ARRAY_BUFFER, Points * 8L, GL_STATIC_DRAW);
        gl.DrawArrays(GL_POINTS, Points - 1, 1);
        Check.Equal("0,255,0,255 0,0,0,0", $"{Pixel(gl, 4, 4)} {Pixel(gl, 0, 0)}", "pixels of the last point");
        gl.DrawArrays(GL_POINTS, Points, 1);
        Check.Errors(gl, GL_INVALID_OPERATION);

        // More than 64 MiB are copied in parts, too. The triangle lies across the seam.
        const int Part = 64 << 20;
        var memory = new ScriptMemory(new byte[Part + 100], WebGLElementType.None);
        float[] triangle = [-1, -1, 3, -1, -1, 3];
        MemoryMarshal.AsBytes(triangle.AsSpan()).CopyTo(memory.Bytes.AsSpan(Part - 12));
        gl.BufferData(GL_ARRAY_BUFFER, memory, GL_STATIC_DRAW);
        Check.Equal($"out 0+{Part} out {Part}+100", memory.TakeLog(), "copies");
        gl.VertexAttribPointer(0, 2, GL_FLOAT, false, 0, Part - 12);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("0,255,0,255", Pixel(gl, 0, 0), "pixel of a triangle across the seam");
        Check.Errors(gl);

        // If a script's memory fails in the middle, the rest of the buffer holds what the driver had there.
        // Nobody may draw with that.
        gl.BindBuffer(GL_ARRAY_BUFFER, gl.CreateBuffer());
        Check.Throws<TimeoutException>(() => gl.BufferData(GL_ARRAY_BUFFER, new ScriptMemory(new byte[Part + 100], WebGLElementType.None) { FailsAt = Part }, GL_STATIC_DRAW));
        gl.VertexAttribPointer(0, 2, GL_FLOAT, false, 0, 0);
        gl.DrawArrays(GL_POINTS, 0, 1);
        Check.Errors(gl, GL_INVALID_OPERATION);
        gl.BufferData(GL_ARRAY_BUFFER, memory, GL_STATIC_DRAW);
        gl.VertexAttribPointer(0, 2, GL_FLOAT, false, 0, Part - 12);

        // The driver is not even asked for this much, and the buffer keeps what it has.
        gl.BufferData(GL_ARRAY_BUFFER, 1L << 40, GL_STATIC_DRAW);
        Check.Errors(gl, GL_OUT_OF_MEMORY);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Errors(gl);
    }

    /// <summary>
    /// If the core counted on memory that the driver does not have, the next draw would read beyond its end.
    /// </summary>
    private static void NoMemory(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            Action[] stores =
            [
                () => gl.BufferData(GL_ARRAY_BUFFER, new byte[24], GL_STATIC_DRAW),
                () => gl.BufferData(GL_ARRAY_BUFFER, 24, GL_STATIC_DRAW),
                () => gl.BufferData(GL_ARRAY_BUFFER, 3 << 20, GL_STATIC_DRAW),
                () => gl.BufferData(GL_ARRAY_BUFFER, new ScriptMemory(new byte[24], WebGLElementType.None), GL_STATIC_DRAW),
                () => gl.BufferData(GL_ARRAY_BUFFER, new ScriptMemory(new byte[(64 << 20) + 4], WebGLElementType.None), GL_STATIC_DRAW),
            ];
            foreach (Action store in stores)
            {
                Prepare(gl);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                Check.Errors(gl);
                long memory = gl.BytesInUse;
                driver.IsOutOfMemory = true;
                store();
                driver.IsOutOfMemory = false;
                Check.Errors(gl, GL_OUT_OF_MEMORY);
                Check.Equal(memory - 24, gl.BytesInUse, "memory without that of the triangle");
                gl.DrawArrays(GL_TRIANGLES, 0, 3);
                Check.Errors(gl, GL_INVALID_OPERATION);
            }
        }
    }

    private static void DriverRefusesProgram(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            WebGLProgram program = Prepare(gl);
            driver.RefusesPrograms = true;
            gl.LinkProgram(program);
            Check.That(!gl.GetProgramParameter(program, GL_LINK_STATUS).AsBoolean, "a program that is not linked");
            Check.Contains("The graphics driver refused the program.", gl.GetProgramInfoLog(program)!);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Errors(gl, GL_INVALID_OPERATION);

            // With the next link, all is well again, and the log is empty.
            driver.RefusesPrograms = false;
            gl.LinkProgram(program);
            Check.Equal("", gl.GetProgramInfoLog(program)!, "log");
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Errors(gl);
        }
    }

    private static void AttributePlaces(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl,
            "attribute vec2 a; attribute mat3 m; attribute float unused; attribute vec2 b; varying vec4 v;" +
            "void main() { gl_Position = vec4(a, 0, 1); v = vec4(m[0].x, m[1].y, m[2].z, b.y); }",
            "precision mediump float; varying vec4 v; void main() { gl_FragColor = v; }");
        Check.Equal("0 1 4 -1", string.Join(' ', new[] { "a", "m", "b", "unused" }.Select(name => gl.GetAttribLocation(program, name))), "places");

        // One value for each column of the matrix, and all three points have the same.
        Supply(gl, 1, [0.2f, 0, 0, 0.2f, 0, 0, 0.2f, 0, 0], 3);
        Supply(gl, 2, [0, 0.4f, 0, 0, 0.4f, 0, 0, 0.4f, 0], 3);
        Supply(gl, 3, [0, 0, 0.6f, 0, 0, 0.6f, 0, 0, 0.6f], 3);
        Supply(gl, 4, [0, 0.8f, 0, 0.8f, 0, 0.8f]);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Equal("51,102,153,204", Pixel(gl, 3, 3), "pixel");

        // A column that is too short counts as well.
        Supply(gl, 2, [0, 0.4f, 0, 0, 0.4f, 0], 3);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Errors(gl, GL_INVALID_OPERATION);
    }

    /// <summary>
    /// Mesa leaves the pixels alone by itself. The standard does not say so, and other drivers may write
    /// anything. So the test also looks at what the driver gets.
    /// </summary>
    private static void NoColor(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            gl.ClearColor(1, 0, 0, 1);
            gl.Clear(GL_COLOR_BUFFER_BIT);
            Prepare(gl, fragment: "void main() { }");
            driver.Commands.Clear();
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("255,0,0,255", Pixel(gl, 4, 4), "pixel under a shader without a colour");
            Check.Equal("mask 0000, draw 3, mask 1111", string.Join(", ", driver.Commands), "commands for a shader without a colour");
            driver.Commands.Clear();

            // The mask of the page comes back, also after a draw with indices.
            gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, gl.CreateBuffer());
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, [0, 1, 2], GL_STATIC_DRAW);
            for (int i = 0; i < 4; i++)
            {
                gl.ColorMask(i == 0, i == 1, i == 2, i == 3);
                gl.DrawElements(GL_TRIANGLES, 3, GL_UNSIGNED_BYTE, 0);
            }

            Check.Equal("mask 1000, mask 0000, draw 3 indices, mask 1000, mask 0100, mask 0000, draw 3 indices, mask 0100, " +
                "mask 0010, mask 0000, draw 3 indices, mask 0010, mask 0001, mask 0000, draw 3 indices, mask 0001", string.Join(", ", driver.Commands), "commands with indices");
            gl.ColorMask(true, true, true, true);
            driver.Commands.Clear();

            // The next one draws again.
            WebGLProgram program = Prepare(gl);
            SetColor(gl, program, 0, 0, 1);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,0,255,255", Pixel(gl, 4, 4), "pixel under a shader with a colour");
            Check.Equal("draw 3", string.Join(", ", driver.Commands), "commands for a shader with a colour");
            Check.Errors(gl);
        }
    }

    private static void PointSize(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl, "attribute vec4 position; void main() { gl_Position = position; gl_PointSize = 4.0; }");
        Supply(gl, 0, [0, 0]);
        SetColor(gl, program, 0, 1, 0);
        gl.DrawArrays(GL_POINTS, 0, 1);
        var pixels = new byte[8 * 8 * 4];
        gl.ReadPixels(0, 0, 8, 8, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
        for (int i = 0; i < 64; i++)
            Check.Equal(i % 8 is >= 2 and < 6 && i / 8 is >= 2 and < 6 ? 255 : 0, pixels[(i * 4) + 1], $"pixel {i % 8},{i / 8}");
    }

    private static void Relinking(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLProgram program = Prepare(gl);
        uint first = program.Linked!.Name;
        Check.That(device.Functions.IsProgram(first), "a program of the driver");
        gl.LinkProgram(program);
        uint second = program.Linked!.Name;
        Check.That(second != first && !device.Functions.IsProgram(first) && device.Functions.IsProgram(second), "another program of the driver");

        // Now the link fails, and nothing is left of the program.
        gl.ShaderSource(program.FragmentShader!, "nonsense");
        gl.CompileShader(program.FragmentShader!);
        gl.LinkProgram(program);
        Check.That(!device.Functions.IsProgram(second), "no program of the driver");
        Check.Contains("the fragment shader has errors of its own", gl.GetProgramInfoLog(program)!);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        Check.Errors(gl, GL_INVALID_OPERATION);
    }

    /// <summary>Memory that writes down what is copied.</summary>
    private sealed class ScriptMemory(byte[] bytes, WebGLElementType type) : IWebGLClientMemory
    {
        private readonly List<string> _log = [];

        public byte[] Bytes => bytes;

        /// <summary>The offset from which nothing can be copied, or -1.</summary>
        public long FailsAt { get; init; } = -1;

        public string Log => string.Join(' ', _log);

        public WebGLElementType ElementType => type;

        public long ByteLength => bytes.Length;

        public void CopyTo(long offset, Span<byte> destination)
        {
            if (offset == FailsAt)
                throw new TimeoutException();
            _log.Add($"out {offset}+{destination.Length}");
            bytes.AsSpan((int)offset, destination.Length).CopyTo(destination);
        }

        public void CopyFrom(long offset, ReadOnlySpan<byte> source)
        {
            _log.Add($"in {offset}+{source.Length}");
            source.CopyTo(bytes.AsSpan((int)offset));
        }

        public string TakeLog()
        {
            string log = Log;
            _log.Clear();
            return log;
        }
    }
}
