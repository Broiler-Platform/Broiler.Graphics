using Broiler.Graphics.Imaging;
using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using static Broiler.Graphics.WebGL.Tests.Drawing;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>Sizes at their limits, and what the layer does with texels itself (roadmap M3-6).</summary>
internal static class TextureTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("texture: sizes never wrap around", Sizes));
        tests.Add(("texture: every texel of two bytes comes back as it was", Packing));
        tests.Add(("texture: colours that are multiplied with alpha", Premultiplying));
        tests.Add(("texture: rows that are turned", Flipping));
        tests.Add(("texture: pixels become texels of every format", Converting));
        tests.Add(("texture: a fourth number behind each three", Widening));
        tests.Add(("texture: four numbers in one for whoever reads pixels", Narrowing));
        WebGLDevices.Add(tests, "texture: the driver has every format", EveryFormat);
        WebGLDevices.Add(tests, "texture: a large image is copied in parts", LargeUpload);
        WebGLDevices.Add(tests, "texture: large layers are copied in parts, and small ones together", LargeLayers);
        WebGLDevices.Add(tests, "texture: the largest images are refused or fit", LargestImages);
        WebGLDevices.Add(tests, "texture: every level that a side can have", Levels);
        WebGLDevices.Add(tests, "texture: a copy without pixels is an image without pixels", EmptyCopy);
        WebGLDevices.Add(tests, "texture: depths are never mixed", DepthFilters);
        WebGLDevices.Add(tests, "texture: a cube map has no seams", NoSeams);
        WebGLDevices.Add(tests, "texture: no memory for one", NoMemory);
        WebGLDevices.Add(tests, "texture: new ones hold nothing of others", NothingOfOthers);
    }

    /// <summary>It is like texImage2D with the same size. Chromium does nothing instead, and the old image stays.</summary>
    private static void EmptyCopy(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        long before = gl.BytesInUse;
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        WebGLFramebuffer framebuffer = gl.CreateFramebuffer();
        foreach ((int width, int height) in new[] { (0, 4), (4, 0), (0, 0) })
        {
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 4, 4, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.CopyTexImage2D(GL_TEXTURE_2D, 0, GL_RGB, 0, 0, width, height, 0);
            Check.Errors(gl);
            Check.Equal(before, gl.BytesInUse, "memory without the old image");

            // Nothing fits, but one texel does not.
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 0, 0, GL_RGB, GL_UNSIGNED_BYTE, []);
            gl.CopyTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 0, 0, 0, 0);
            Check.Errors(gl);
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 1, GL_RGB, GL_UNSIGNED_BYTE, [1, 2, 3]);
            Check.Errors(gl, GL_INVALID_VALUE);

            gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            Check.Equal(GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT, gl.CheckFramebufferStatus(GL_FRAMEBUFFER), $"status with {width}x{height} pixels");
            gl.BindFramebuffer(GL_FRAMEBUFFER, null);
        }
    }

    private static void Sizes()
    {
        const int Most = int.MaxValue;
        Check.Equal(4L * Most * 16, Lay(Most, 4, 16, 1).End, "bytes of four very long rows");
        Check.Equal((Most - 1L) * 8 + 3, Lay(1, Most, 3, 8).End, "bytes of very many short rows");
        Check.Equal(0, Lay(0, Most, 16, 8).End, "bytes of rows without texels");
        Check.Equal(0, Lay(Most, 0, 16, 8).End, "bytes of no rows");
        Check.Equal((9L, 16L, 25L), (Lay(3, 2, 3, 8).RowLength, Lay(3, 2, 3, 8).Stride, Lay(3, 2, 3, 8).End), "rows with a gap");

        ImageFormat rgba = ImageFormat.Find(false, GL_RGBA, GL_RGBA, GL_FLOAT, WebGLExtensions.TextureFloat)!, dxt = ImageFormat.FindCompressed(0x83F3, WebGLExtensions.CompressedTextureS3tc)!;

        // Sides are compared with the limits of the driver first. No driver has a million.
        const int Side = 1 << 20;
        Check.Equal(16L * Side * Side, rgba.SizeOf(Side, Side), "bytes of a larger image than any driver takes");
        Check.Equal(1L * Side * Side, dxt.SizeOf(Side, Side), "bytes of a larger compressed image than any driver takes");
        Check.Equal((0L, 16L, 16L, 32L, 64L), (dxt.SizeOf(0, 4), dxt.SizeOf(1, 1), dxt.SizeOf(4, 4), dxt.SizeOf(5, 4), dxt.SizeOf(8, 5)), "bytes of small compressed images");

        // The texel size that a page's array is measured with is the one of the format, if there is such a format.
        foreach (TexelLayout layout in new[] { false, true }.SelectMany(ImageFormat.All).Where(format => !format.IsCompressed).SelectMany(format => format.Layouts))
            Check.Equal(layout.ByteLength, TexelLayout.SizeOf(layout.Format, layout.Type), $"bytes of a texel with format 0x{layout.Format:X} and type 0x{layout.Type:X}");
    }

    private static TexelRows Lay(int width, int height, int bytesPerTexel, int alignment) => TexelRows.Of(width, height, 1, bytesPerTexel, new PixelStore { Alignment = alignment });

    /// <summary>How texels lie in the memory of a page for WebGL 1.</summary>
    private static TexelLayout Layout(uint format, uint type) =>
        ImageFormat.Find(false, format, format, type, WebGLExtensions.TextureFloat | WebGLExtensions.TextureHalfFloat)!.FindLayout(format, type)!;

    /// <summary>A driver hands out the pixels of a small format as whole bytes, rounded to the closest one.</summary>
    private static void Packing()
    {
        var values = new ushort[65536];
        var rgba = new byte[65536 * 4];
        foreach (uint type in new[] { GL_UNSIGNED_SHORT_5_6_5, GL_UNSIGNED_SHORT_4_4_4_4, GL_UNSIGNED_SHORT_5_5_5_1 })
        {
            for (int value = 0; value < 65536; value++)
            {
                (int red, int green, int blue, int alpha) = Unpack(type, value);
                (rgba[value * 4], rgba[(value * 4) + 1], rgba[(value * 4) + 2], rgba[(value * 4) + 3]) = ((byte)red, (byte)green, (byte)blue, (byte)alpha);
            }

            Texels.Pack(rgba, type, values);
            for (int value = 0; value < 65536; value++)
                Check.Equal((ushort)value, values[value], $"value with type 0x{type:X}");
        }
    }

    private static (int Red, int Green, int Blue, int Alpha) Unpack(uint type, int value)
    {
        return type switch
        {
            GL_UNSIGNED_SHORT_5_6_5 => (Widen(value >> 11, 31), Widen((value >> 5) & 63, 63), Widen(value & 31, 31), 255),
            GL_UNSIGNED_SHORT_4_4_4_4 => (Widen(value >> 12, 15), Widen((value >> 8) & 15, 15), Widen((value >> 4) & 15, 15), Widen(value & 15, 15)),
            _ => (Widen(value >> 11, 31), Widen((value >> 6) & 31, 31), Widen((value >> 1) & 31, 31), (value & 1) * 255),
        };

        static int Widen(int value, int greatest) => (int)Math.Round(value * 255.0 / greatest, MidpointRounding.AwayFromZero);
    }

    private static void Premultiplying()
    {
        // Every colour with every alpha
        TexelLayout bytes = Layout(GL_RGBA, GL_UNSIGNED_BYTE), pairs = Layout(GL_LUMINANCE_ALPHA, GL_UNSIGNED_BYTE);
        var texels = new byte[65536 * 4];
        var two = new byte[65536 * 2];
        for (int i = 0; i < 65536; i++)
        {
            (texels[i * 4], texels[(i * 4) + 1], texels[(i * 4) + 2], texels[(i * 4) + 3]) = ((byte)i, (byte)(255 - i), 7, (byte)(i >> 8));
            (two[i * 2], two[(i * 2) + 1]) = ((byte)i, (byte)(i >> 8));
        }

        Texels.Premultiply(texels, Lay(256, 256, 4, 4), bytes);
        Texels.Premultiply(two, Lay(256, 256, 2, 4), pairs);
        for (int i = 0; i < 65536; i++)
        {
            int colour = i & 255, alpha = i >> 8;
            Check.Equal((colour * alpha / 255, (255 - colour) * alpha / 255, 7 * alpha / 255, alpha), (texels[i * 4], texels[(i * 4) + 1], texels[(i * 4) + 2], texels[(i * 4) + 3]), $"{colour} with alpha {alpha}");
            Check.Equal((colour * alpha / 255, alpha), (two[i * 2], two[(i * 2) + 1]), $"luminance {colour} with alpha {alpha}");
        }

        // Two bytes for a texel
        ushort[] small = [0xFFFF, 0xF840, 0xFFF8, 0x1234];
        Texels.Premultiply(MemoryMarshal.AsBytes(small.AsSpan()), Lay(4, 1, 2, 1), Layout(GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4));
        Check.Equal("FFFF 0000 8888 0004", string.Join(' ', small.Select(value => value.ToString("X4"))), "texels of 4 bits");
        small = [0xFFFF, 0xFFFE, 0x1235, 0x1234];
        Texels.Premultiply(MemoryMarshal.AsBytes(small.AsSpan()), Lay(4, 1, 2, 1), Layout(GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1));
        Check.Equal("FFFF 0000 1235 0000", string.Join(' ', small.Select(value => value.ToString("X4"))), "texels of 5 bits");

        // Floating-point numbers are not cut off.
        float[] floats = [2, -1, 0.5f, 0.5f];
        Texels.Premultiply(MemoryMarshal.AsBytes(floats.AsSpan()), Lay(1, 1, 16, 1), Layout(GL_RGBA, GL_FLOAT));
        Check.That(floats is [1, -0.5f, 0.25f, 0.5f], $"the products, and not {string.Join(' ', floats)}");
        Half[] halves = [(Half)2, (Half)0.5];
        Texels.Premultiply(MemoryMarshal.AsBytes(halves.AsSpan()), Lay(1, 1, 4, 1), Layout(GL_LUMINANCE_ALPHA, TexelLayout.HalfFloatOes));
        Check.Equal(((Half)1, (Half)0.5), (halves[0], halves[1]), "half luminance and alpha");

        // The gap behind a row is none of its business.
        byte[] rows = [100, 100, 100, 51, 9, 9, 9, 9, 200, 200, 200, 51];
        Texels.Premultiply(rows, new TexelRows(0, 4, 8, 2, 0, 1), bytes);
        Check.Equal("20 20 20 51 9 9 9 9 40 40 40 51", string.Join(' ', rows), "rows with a gap");
        byte[] straight = [1, 2, 3];
        Texels.Premultiply(straight, Lay(1, 1, 3, 1), Layout(GL_RGB, GL_UNSIGNED_BYTE));
        Check.Equal("1 2 3", string.Join(' ', straight), "colours without alpha");
    }

    private static void Widening()
    {
        // Two rows of two texels, with a gap in between. What was in the memory before is overwritten.
        byte[] texels = [1, 2, 3, 4, 5, 6, 99, 99, 7, 8, 9, 10, 11, 12];
        byte[] wide = [.. Enumerable.Repeat((byte)77, 17)];
        Texels.Widen(texels, Lay(2, 2, 3, 8), 3, wide);
        Check.Equal("1 2 3 0 4 5 6 0 7 8 9 0 10 11 12 0 77", string.Join(' ', wide), "numbers of one byte");
        wide = [.. Enumerable.Repeat((byte)77, 9)];
        Texels.Widen([1, 2, 3, 4, 5, 6], Lay(1, 1, 6, 1), 6, wide);
        Check.Equal("1 2 3 4 5 6 0 0 77", string.Join(' ', wide), "numbers of two bytes");
        Texels.Widen([], Lay(0, 0, 12, 1), 12, []);
    }

    private static void Narrowing()
    {
        // Two pixels, and a third one that nobody asks for
        uint[] numbers = [1, 2, 3, 1, 1023, 512, 7, 3, 9, 9, 9, 9];
        var packed = new uint[3];
        Texels.Narrow(MemoryMarshal.AsBytes(numbers.AsSpan(0, 8)), GL_UNSIGNED_INT, GL_RGBA_INTEGER, GL_UNSIGNED_INT_2_10_10_10_REV, MemoryMarshal.AsBytes(packed.AsSpan(0, 2)));
        Check.Equal((0x40300801u, 0xC07803FFu, 0u), (packed[0], packed[1], packed[2]), "whole numbers");
        float[] floats = [1, 2, 4, 1, 0.5f, 0, -1, 1, 9, 9, 9, 9];
        packed = new uint[3];
        Texels.Narrow(MemoryMarshal.AsBytes(floats.AsSpan(0, 8)), GL_FLOAT, GL_RGB, GL_UNSIGNED_INT_10F_11F_11F_REV, MemoryMarshal.AsBytes(packed.AsSpan(0, 2)));

        // 15 stands for an exponent of 0, and there are 6, 6 and 5 bits behind it. Nothing below 0 is left.
        Check.Equal(((15u << 6) | (16u << 17) | (17u << 27), 14u << 6, 0u), (packed[0], packed[1], packed[2]), "floating-point numbers");
    }

    private static void Flipping()
    {
        byte[] rows = [1, 2, 0, 3, 4, 0, 5, 6];
        Texels.Flip(rows, new TexelRows(0, 2, 3, 3, 0, 1));
        Check.Equal("5 6 0 3 4 0 1 2", string.Join(' ', rows), "three rows");
        rows = [1, 2, 0, 3, 4];
        Texels.Flip(rows, new TexelRows(0, 2, 3, 2, 0, 1));
        Check.Equal("3 4 0 1 2", string.Join(' ', rows), "two rows");
        Texels.Flip(rows, new TexelRows(0, 5, 5, 1, 0, 1));
        Texels.Flip([], new TexelRows(0, 0, 0, 0, 0, 1));
        Check.Equal("3 4 0 1 2", string.Join(' ', rows), "one row");
    }

    private static void Converting()
    {
        byte[] rgba = [51, 102, 153, 204, 0, 255, 1, 2];
        foreach ((uint format, int[] channels) in new[] { (GL_ALPHA, [3]), (GL_LUMINANCE, [0]), (GL_LUMINANCE_ALPHA, [0, 3]), (GL_RGB, [0, 1, 2]), (GL_RGBA, new[] { 0, 1, 2, 3 }) })
        {
            byte[] expected = [.. channels.Select(channel => rgba[channel]), .. channels.Select(channel => rgba[4 + channel])];
            var bytes = new byte[expected.Length];
            Texels.Convert(rgba, Layout(format, GL_UNSIGNED_BYTE), multiplies: false, bytes);
            Check.Equal(string.Join(' ', expected), string.Join(' ', bytes), $"bytes for format 0x{format:X}");
            var floats = new float[expected.Length];
            Texels.Convert(rgba, Layout(format, GL_FLOAT), multiplies: false, MemoryMarshal.AsBytes(floats.AsSpan()));
            Check.Equal(string.Join(' ', expected.Select(value => value / 255f)), string.Join(' ', floats), $"floats for format 0x{format:X}");
            var halves = new Half[expected.Length];
            Texels.Convert(rgba, Layout(format, TexelLayout.HalfFloatOes), multiplies: false, MemoryMarshal.AsBytes(halves.AsSpan()));
            Check.Equal(string.Join(' ', expected.Select(value => (Half)(value / 255f))), string.Join(' ', halves), $"halves for format 0x{format:X}");
        }
    }

    /// <summary>
    /// The table of formats names a storage, a layout and a type for the driver. It has to take each of them, with
    /// and without texels, and shaders have to get something out of it.
    /// </summary>
    private static void EveryFormat(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach (string name in gl.GetSupportedExtensions()!)
            gl.GetExtension(name);
        SetUpPainter(gl);
        AskDriverAlways(true, () =>
        {
            foreach (ImageFormat format in ImageFormat.All(isWebGL2: false).Where(format => (format.Needs & ~device.Limits.Extensions) == 0))
            {
                uint type = format.Layouts[0].Type;
                string label = $"format 0x{format.Name:X} and type 0x{type:X}";
                WebGLTexture texture = gl.CreateTexture();
                gl.BindTexture(GL_TEXTURE_2D, texture);
                gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
                var texels = new byte[format.SizeOf(4, 4)];
                if (format.IsCompressed)
                    gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, format.Name, 4, 4, 0, texels);
                else
                    gl.TexImage2D(GL_TEXTURE_2D, 0, format.Name, 4, 4, 0, format.Name, type);
                if (!format.IsCompressed && !format.IsDepth)
                    gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 4, 4, format.Name, type, texels);
                Check.Errors(gl);
                Check.Equal(format.SizeOf(4, 4), texture.Charge, $"memory for {label}");
                gl.ClearColor(1, 0, 1, 0);
                gl.Clear(GL_COLOR_BUFFER_BIT);
                gl.DrawArrays(GL_TRIANGLES, 0, 3);

                // Only alpha tells a black texel from none. Depths start at 1. For ASTC, a block full of zeros is a mistake, which
                // is violet. S3TC with one bit for alpha has black as its first colour. In other formats with alpha, it is 0.
                string expected = format.IsDepth ? "255,255,255,255" : format.Needs == WebGLExtensions.CompressedTextureAstc ? "255,0,255,255" :
                    format.Name is GL_LUMINANCE or GL_RGB or 0x83F0 or 0x83F1 or 0x8C4C or 0x8C4D or 0x8E8E or 0x8E8F || format.Needs == WebGLExtensions.CompressedTextureRgtc ? "0,0,0,255" : "0,0,0,0";
                Check.Equal(expected, Pixel(gl, 4, 4), $"pixel with {label}");
                Check.Errors(gl);
            }
        });
    }

    private static void SetUpPainter(WebGLContext gl) =>
        Prepare(gl, Vertex, "precision mediump float; uniform sampler2D image; void main() { gl_FragColor = texture2D(image, vec2(0.5)); }");

    /// <summary>
    /// 4,200 x 4,100 texels take 69 MB, which is more than the layer copies at once. The rows have to be in their
    /// places all the same.
    /// </summary>
    private static void LargeUpload(WebGLDevice device)
    {
        const int Width = 4200;
        const int Height = 4100;
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        WebGLTexture texture = gl.CreateTexture();
        gl.BindTexture(GL_TEXTURE_2D, texture);
        var source = new Rows(Width);
        var rgba = new byte[Width * Height * 4];
        source.CopyTo(0, rgba);
        using var picture = new BBitmap(Width, Height, rgba, takeOwnership: true);
        foreach ((bool isFlipped, bool isPicture) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            source.Copies = 0;
            gl.PixelStorei(0x9240, isFlipped ? 1 : 0);
            if (isPicture)
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, GL_RGBA, GL_UNSIGNED_BYTE, picture);
            else
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, Width, Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, source);
            Check.Errors(gl);
            Check.Equal(isPicture ? 0 : 2, source.Copies, "parts");
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
            foreach (int row in new[] { 0, 1, 104, 105, 2000, 3994, 3995, 3996, 4098, 4099 })
            {
                int from = isFlipped ? Height - 1 - row : row;
                Check.Equal($"{from & 255},{from >> 8},7,255", Pixel(gl, Width - 1, row), $"last pixel of row {row}, {(isFlipped ? "turned" : "not turned")}");
            }
        }
    }

    /// <summary>
    /// 64 MB go at once. That is three of four layers with 2,100 x 2,100 texels, and not quite one with 4,200 x 4,100.
    /// </summary>
    private static void LargeLayers(WebGLDevice device)
    {
        using WebGL2Context gl = device.CreateWebGL2Context();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach ((int width, int height, int depth, int parts) in new[] { (2100, 2100, 4, 2), (4200, 4100, 2, 4) })
        {
            WebGLTexture texture = gl.CreateTexture();
            gl.BindTexture(GL_TEXTURE_2D_ARRAY, texture);
            var source = new Rows(width);
            gl.TexImage3D(GL_TEXTURE_2D_ARRAY, 0, GL_RGBA8, width, height, depth, 0, GL_RGBA, GL_UNSIGNED_BYTE, source);
            Check.Errors(gl);
            Check.Equal(parts, source.Copies, "parts");
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            for (int layer = 0; layer < depth; layer++)
            {
                gl.FramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, texture, 0, layer);
                foreach (int row in new[] { 0, 1, 1999, 2099, height - 105, height - 104, height - 1 })
                {
                    int from = (layer * height) + row;
                    Check.Equal($"{from & 255},{from >> 8},7,255", Pixel(gl, width - 1, row), $"last pixel of row {row} in layer {layer} of {depth}");
                }
            }

            gl.DeleteTexture(texture);
        }
    }

    /// <summary>Memory that would be too large to keep. Every row says which one it is.</summary>
    private sealed class Rows(int width) : IWebGLClientMemory
    {
        public int Copies { get; set; }

        public WebGLElementType ElementType => WebGLElementType.Uint8;

        public long ByteLength => long.MaxValue;

        public void CopyTo(long offset, Span<byte> destination)
        {
            Copies++;
            Span<uint> texels = MemoryMarshal.Cast<byte, uint>(destination);
            for (int start = 0; start < texels.Length; start += width)
                texels.Slice(start, width).Fill(0xFF070000 | (uint)((offset / 4 / width) + (start / width)));
        }

        public void CopyFrom(long offset, ReadOnlySpan<byte> source) => throw new InvalidOperationException("Nobody writes here.");
    }

    private static void LargestImages(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("OES_texture_float");
        gl.GetExtension("WEBGL_compressed_texture_s3tc");
        int side = (int)gl.GetParameter(GL_MAX_TEXTURE_SIZE).AsNumber;
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());

        // 4 GB and more: refused before anybody has to compute with 32 bits.
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, side, side, 0, GL_RGBA, GL_FLOAT);
        Check.Errors(gl, GL_OUT_OF_MEMORY);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, side, side, 0, GL_RGBA, GL_FLOAT, new Rows(side));
        Check.Errors(gl, GL_INVALID_OPERATION);
        gl.CompressedTexImage2D(GL_TEXTURE_2D, 0, 0x83F3, side, side, 0, new byte[16]);
        Check.Errors(gl, GL_INVALID_VALUE);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, int.MaxValue, int.MaxValue, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        Check.Errors(gl, GL_INVALID_VALUE);

        // One row of the greatest length fits.
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, side, 1, 0, GL_RGBA, GL_FLOAT);
        Check.Errors(gl);
        gl.TexSubImage2D(GL_TEXTURE_2D, 0, side - 1, 0, 1, 1, GL_RGBA, GL_FLOAT, MemoryMarshal.AsBytes<float>([1, 0, 0, 1]));
        Check.Errors(gl);
        gl.TexSubImage2D(GL_TEXTURE_2D, 0, int.MaxValue, int.MaxValue, 1, 1, GL_RGBA, GL_FLOAT, new byte[16]);
        Check.Errors(gl, GL_INVALID_VALUE);
        Check.Equal((8 * 8 * 8) + (side * 16L), gl.BytesInUse, "memory");
    }

    private static void Levels(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        foreach ((uint target, uint side, uint limit) in new[] { (GL_TEXTURE_2D, GL_TEXTURE_2D, GL_MAX_TEXTURE_SIZE), (GL_TEXTURE_CUBE_MAP, GL_TEXTURE_CUBE_MAP_NEGATIVE_Z, GL_MAX_CUBE_MAP_TEXTURE_SIZE) })
        {
            int last = int.Log2((int)gl.GetParameter(limit).AsNumber);
            gl.BindTexture(target, gl.CreateTexture());

            // From the smallest level, Mesa concludes how large the first one will be, and may not have that much.
            gl.TexImage2D(side, last, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            gl.TexImage2D(side, last - 1, GL_RGBA, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            Check.That(gl.GetError() is 0 or GL_OUT_OF_MEMORY, "the smallest levels, unless there is no memory for them");
            foreach ((int level, int length) in new[] { (last + 1, 1), (last, 2), (last - 1, 4), (0, (1 << last) + 1) })
            {
                gl.TexImage2D(side, level, GL_RGBA, length, length, 0, GL_RGBA, GL_UNSIGNED_BYTE);
                Check.Errors(gl, GL_INVALID_VALUE);
            }
        }
    }

    /// <summary>
    /// OpenGL ES 3.0 gives black for a depth texture whose texels would have to be mixed. Mesa mixes them all the
    /// same, so the test looks at what the driver has.
    /// </summary>
    private static void DepthFilters(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        gl.GetExtension("WEBGL_depth_texture");
        gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
        Expect("a new texture", GL_LINEAR, GL_NEAREST_MIPMAP_LINEAR);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT, 4, 4, 0, GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT);
        Expect("depths", GL_NEAREST, GL_NEAREST);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        Expect("depths after a change", GL_NEAREST, GL_NEAREST);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 4, 4, 0, GL_RGBA, GL_UNSIGNED_BYTE);
        Expect("colours again", GL_LINEAR, GL_LINEAR);
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_STENCIL, 4, 4, 0, GL_DEPTH_STENCIL, GL_UNSIGNED_INT_24_8);
        Expect("depths and stencil", GL_NEAREST, GL_NEAREST);
        Check.Equal(GL_LINEAR, (uint)gl.GetTexParameter(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER).AsNumber, "what the page is told");
        Check.Errors(gl);

        void Expect(string what, uint mag, uint min)
        {
            Span<int> filter = [0];
            device.Functions.GetTexParameteriv(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, filter);
            Check.Equal(mag, (uint)filter[0], $"filter for large texels of {what}");
            device.Functions.GetTexParameteriv(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, filter);
            Check.Equal(min, (uint)filter[0], $"filter for small texels of {what}");
        }
    }

    /// <summary>
    /// Between two sides, texels of both are mixed. OpenGL ES 3.0 always does that, and desktop OpenGL has a switch
    /// for it.
    /// </summary>
    private static void NoSeams(WebGLDevice device)
    {
        using WebGLContext gl = device.CreateContext();
        using WebGLTurn turn = WebGLTurn.Enter();
        Prepare(gl, Vertex, "precision mediump float; uniform samplerCube sides; void main() { gl_FragColor = textureCube(sides, vec3(1.0, 1.0, 0.01)); }");
        gl.BindTexture(GL_TEXTURE_CUBE_MAP, gl.CreateTexture());
        for (uint side = 0; side < 6; side++)
        {
            // Red on the right, green above, and blue everywhere else
            byte[] texel = [(byte)(side == 0 ? 255 : 0), (byte)(side == 2 ? 255 : 0), (byte)(side is 0 or 2 ? 0 : 255), 255];
            gl.TexImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + side, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, texel);
        }

        gl.TexParameteri(GL_TEXTURE_CUBE_MAP, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        gl.DrawArrays(GL_TRIANGLES, 0, 3);
        int[] pixel = [.. Pixel(gl, 4, 4).Split(',').Select(int.Parse)];
        Check.That(pixel[0] is > 100 and < 155 && pixel[1] is > 100 and < 155, $"half red and half green between two sides, and not {string.Join(',', pixel)}");
        Check.Errors(gl);
    }

    private static void NoMemory(WebGLDevice real)
    {
        StandInDriver driver = StandInDriver.Before(real, out WebGLDevice device);
        using (device)
        using (WebGLContext gl = device.CreateContext())
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            SetUpPainter(gl);
            gl.BindTexture(GL_TEXTURE_2D, gl.CreateTexture());
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, [255, 255, 255, 255]);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("255,255,255,255", Pixel(gl, 1, 1), "pixel with a texture");
            long before = gl.BytesInUse;

            // The driver no longer knows what the texture has, so it counts as empty.
            driver.IsOutOfMemory = true;
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 2, 2, 0, GL_RGBA, GL_UNSIGNED_BYTE);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 2, 2);
            Check.Errors(gl, GL_OUT_OF_MEMORY);
            Check.Equal(0, gl.GetRenderbufferParameter(GL_RENDERBUFFER, GL_RENDERBUFFER_WIDTH).AsNumber, "width without memory");
            driver.IsOutOfMemory = false;
            Check.Equal(before - 4, gl.BytesInUse, "memory");
            gl.BindRenderbuffer(GL_RENDERBUFFER, gl.CreateRenderbuffer());
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_STENCIL, 2, 2);
            gl.RenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_STENCIL, 3, 3);
            Check.Equal(before - 4 + 36, gl.BytesInUse, "memory with a renderbuffer");
            gl.DeleteRenderbuffer((WebGLRenderbuffer)gl.GetParameter(GL_RENDERBUFFER_BINDING).AsObject);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("0,0,0,255", Pixel(gl, 1, 1), "pixel with a texture that has no image");
            gl.TexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, new byte[4]);
            Check.Errors(gl, GL_INVALID_OPERATION);

            // When there is memory again, everything is as before.
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, [255, 255, 255, 255]);
            gl.DrawArrays(GL_TRIANGLES, 0, 3);
            Check.Equal("255,255,255,255", Pixel(gl, 1, 1), "pixel with a texture again");
            Check.Equal(before, gl.BytesInUse, "memory with a texture again");
            gl.DeleteTexture((WebGLTexture)gl.GetParameter(GL_TEXTURE_BINDING_2D).AsObject);
            Check.Equal(before - 4, gl.BytesInUse, "memory in the end");
            Check.Errors(gl);
        }
    }

    /// <summary>Another context fills memory with a pattern and gives it back. None of it may show up again.</summary>
    private static void NothingOfOthers(WebGLDevice device)
    {
        var pattern = new byte[128 * 128 * 4];
        pattern.AsSpan().Fill(0xAB);
        for (int round = 0; round < 3; round++)
        {
            using (WebGLContext other = device.CreateContext(128, 128))
            {
                using WebGLTurn turn = WebGLTurn.Enter();
                other.ClearColor(0.7f, 0.7f, 0.7f, 0.7f);
                other.Clear(GL_COLOR_BUFFER_BIT);
                for (int i = 0; i < 8; i++)
                {
                    other.BindTexture(GL_TEXTURE_2D, other.CreateTexture());
                    other.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 128, 128, 0, GL_RGBA, GL_UNSIGNED_BYTE, pattern);
                }

                other.Finish();
            }

            using WebGLContext gl = device.CreateContext(128, 128);
            using WebGLTurn own = WebGLTurn.Enter();
            Check.That(IsZero(gl, 128), "an empty drawing buffer");
            gl.BindFramebuffer(GL_FRAMEBUFFER, gl.CreateFramebuffer());
            foreach ((uint format, uint type) in new[] { (GL_RGBA, GL_UNSIGNED_BYTE), (GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4), (GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1) })
            {
                WebGLTexture texture = gl.CreateTexture();
                gl.BindTexture(GL_TEXTURE_2D, texture);
                gl.TexImage2D(GL_TEXTURE_2D, 0, format, 128, 128, 0, format, type);
                gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, texture, 0);
                Check.That(IsZero(gl, 128), $"an empty texture of type 0x{type:X}");
                WebGLRenderbuffer renderbuffer = gl.CreateRenderbuffer();
                gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
                gl.RenderbufferStorage(GL_RENDERBUFFER, GL_RGBA4, 128, 128);
                gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, renderbuffer);
                Check.That(IsZero(gl, 128), "an empty renderbuffer");
            }
        }

        static bool IsZero(WebGLContext gl, int side)
        {
            var pixels = new byte[side * side * 4];
            pixels.AsSpan().Fill(1);
            gl.ReadPixels(0, 0, side, side, GL_RGBA, GL_UNSIGNED_BYTE, pixels);
            return !pixels.AsSpan().ContainsAnyExcept((byte)0);
        }
    }
}
