using System;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// How the rows of an image lie in the memory of a script. A row begins at a multiple of the alignment, so
/// there can be a gap between two of them. Behind the last one there is none.
/// </summary>
internal readonly record struct TexelRows(long RowLength, long Stride, int Count)
{
    /// <summary>How many bytes the rows take. All sizes a page can ask for fit into 64 bits.</summary>
    public long ByteLength => LengthOf(Count);

    public static TexelRows Of(int width, int height, int bytesPerTexel, int alignment)
    {
        long row = (long)width * bytesPerTexel;
        return new TexelRows(row, (row + alignment - 1) / alignment * alignment, height);
    }

    /// <summary>How many bytes some of the rows take.</summary>
    public long LengthOf(int rows) => rows == 0 || RowLength == 0 ? 0 : (Stride * (rows - 1)) + RowLength;
}

/// <summary>What the layer does with texels itself, because drivers cannot, or each does it differently.</summary>
internal static class Texels
{
    /// <summary>Puts the last row first. The gaps between the rows stay where they are.</summary>
    public static void Flip(Span<byte> texels, TexelRows rows)
    {
        for (int top = 0, bottom = rows.Count - 1; top < bottom; top++, bottom--)
        {
            Span<byte> first = texels.Slice((int)(top * rows.Stride), (int)rows.RowLength);
            Span<byte> second = texels.Slice((int)(bottom * rows.Stride), (int)rows.RowLength);
            for (int i = 0; i < first.Length; i++)
                (first[i], second[i]) = (second[i], first[i]);
        }
    }

    /// <summary>
    /// Multiplies the colours with their alpha. What does not fit is cut off and not rounded, as Chromium does.
    /// </summary>
    public static void Premultiply(Span<byte> texels, TexelRows rows, TextureFormat format)
    {
        // Without alpha there is nothing to do, and alpha alone has no colour.
        if (!format.HasAlpha || format.Format == GL_ALPHA)
            return;

        int channels = format.Format == GL_RGBA ? 4 : 2;
        for (int y = 0; y < rows.Count; y++)
        {
            Span<byte> row = texels.Slice((int)(y * rows.Stride), (int)rows.RowLength);
            switch (format.Type)
            {
                case GL_UNSIGNED_BYTE:
                    PremultiplyBytes(row, channels);
                    break;
                case GL_FLOAT:
                    PremultiplyFloats(MemoryMarshal.Cast<byte, float>(row), channels);
                    break;
                case TextureFormat.HalfFloatOes:
                    PremultiplyHalves(MemoryMarshal.Cast<byte, Half>(row), channels);
                    break;
                case GL_UNSIGNED_SHORT_4_4_4_4:
                    Premultiply4444(MemoryMarshal.Cast<byte, ushort>(row));
                    break;
                default:
                    Premultiply5551(MemoryMarshal.Cast<byte, ushort>(row));
                    break;
            }
        }
    }

    /// <summary>Picks from red, green, blue and alpha what a texture keeps, and gives it the right type.</summary>
    /// <remarks>Types with few bits lose the lowest ones. Chromium does not round either.</remarks>
    public static void Convert(ReadOnlySpan<byte> rgba, TextureFormat format, Span<byte> texels)
    {
        if (format.Type is not (GL_UNSIGNED_BYTE or GL_FLOAT or TextureFormat.HalfFloatOes))
        {
            Cut(rgba, format.Type, MemoryMarshal.Cast<byte, ushort>(texels));
            return;
        }

        ReadOnlySpan<byte> channels = format.Format switch
        {
            GL_ALPHA => [3],
            GL_LUMINANCE => [0],
            GL_LUMINANCE_ALPHA => [0, 3],
            GL_RGB => [0, 1, 2],
            _ => [0, 1, 2, 3],
        };
        Span<float> floats = format.Type == GL_FLOAT ? MemoryMarshal.Cast<byte, float>(texels) : [];
        Span<Half> halves = format.Type == TextureFormat.HalfFloatOes ? MemoryMarshal.Cast<byte, Half>(texels) : [];
        int next = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            foreach (byte channel in channels)
            {
                byte value = rgba[i + channel];
                if (format.Type == GL_FLOAT)
                    floats[next++] = value / 255f;
                else if (format.Type == TextureFormat.HalfFloatOes)
                    halves[next++] = (Half)(value / 255f);
                else
                    texels[next++] = value;
            }
        }
    }

    /// <summary>Puts a zero behind each three numbers, and leaves out the gaps between the rows.</summary>
    /// <param name="bytesPerTexel">How many bytes the three numbers take.</param>
    public static void Widen(ReadOnlySpan<byte> texels, TexelRows rows, int bytesPerTexel, Span<byte> wide)
    {
        int next = 0;
        for (int y = 0; y < rows.Count; y++)
        {
            ReadOnlySpan<byte> row = texels.Slice((int)(y * rows.Stride), (int)rows.RowLength);
            for (int i = 0; i < row.Length; i += bytesPerTexel)
            {
                row.Slice(i, bytesPerTexel).CopyTo(wide[next..]);
                wide.Slice(next + bytesPerTexel, bytesPerTexel / 3).Clear();
                next += bytesPerTexel / 3 * 4;
            }
        }
    }

    /// <summary>
    /// Packs red, green, blue and alpha into two bytes. A framebuffer that keeps its pixels like that hands
    /// them out as whole bytes, and this gets back what it had.
    /// </summary>
    public static void Pack(ReadOnlySpan<byte> rgba, uint type, Span<ushort> pixels)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            ReadOnlySpan<byte> pixel = rgba.Slice(i * 4, 4);
            pixels[i] = (ushort)(type switch
            {
                GL_UNSIGNED_SHORT_5_6_5 => (Scale(pixel[0], 31) << 11) | (Scale(pixel[1], 63) << 5) | Scale(pixel[2], 31),
                GL_UNSIGNED_SHORT_4_4_4_4 => (Scale(pixel[0], 15) << 12) | (Scale(pixel[1], 15) << 8) | (Scale(pixel[2], 15) << 4) | Scale(pixel[3], 15),
                _ => (Scale(pixel[0], 31) << 11) | (Scale(pixel[1], 31) << 6) | (Scale(pixel[2], 31) << 1) | Scale(pixel[3], 1),
            });
        }

        static int Scale(byte value, int greatest) => ((value * greatest) + 127) / 255;
    }

    private static void Cut(ReadOnlySpan<byte> rgba, uint type, Span<ushort> texels)
    {
        for (int i = 0; i < texels.Length; i++)
        {
            ReadOnlySpan<byte> pixel = rgba.Slice(i * 4, 4);
            texels[i] = (ushort)(type switch
            {
                GL_UNSIGNED_SHORT_5_6_5 => (pixel[0] >> 3 << 11) | (pixel[1] >> 2 << 5) | (pixel[2] >> 3),
                GL_UNSIGNED_SHORT_4_4_4_4 => (pixel[0] >> 4 << 12) | (pixel[1] >> 4 << 8) | (pixel[2] >> 4 << 4) | (pixel[3] >> 4),
                _ => (pixel[0] >> 3 << 11) | (pixel[1] >> 3 << 6) | (pixel[2] >> 3 << 1) | (pixel[3] >> 7),
            });
        }
    }

    /// <summary>Multiplies colours with their alpha. Here Chromium does round.</summary>
    public static void MultiplyByAlpha(Span<byte> rgba)
    {
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int alpha = rgba[i + 3];
            for (int channel = i; alpha != byte.MaxValue && channel < i + 3; channel++)
                rgba[channel] = (byte)(((rgba[channel] * alpha) + 127) / 255);
        }
    }

    /// <summary>
    /// Turns premultiplied colours into straight ones. A colour that is brighter than its alpha allows becomes
    /// the brightest one.
    /// </summary>
    public static void DivideByAlpha(Span<byte> rgba)
    {
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int alpha = rgba[i + 3];
            if (alpha == byte.MaxValue)
                continue;
            for (int channel = i; channel < i + 3; channel++)
                rgba[channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(((rgba[channel] * byte.MaxValue) + (alpha / 2)) / alpha, byte.MaxValue);
        }
    }

    private static void PremultiplyBytes(Span<byte> values, int channels)
    {
        for (int i = 0; i < values.Length; i += channels)
        {
            int alpha = values[i + channels - 1];
            for (int channel = i; channel < i + channels - 1; channel++)
                values[channel] = Multiply(values[channel], alpha);
        }
    }

    private static void PremultiplyFloats(Span<float> values, int channels)
    {
        for (int i = 0; i < values.Length; i += channels)
        {
            float alpha = values[i + channels - 1];
            for (int channel = i; channel < i + channels - 1; channel++)
                values[channel] *= alpha;
        }
    }

    private static void PremultiplyHalves(Span<Half> values, int channels)
    {
        for (int i = 0; i < values.Length; i += channels)
        {
            float alpha = (float)values[i + channels - 1];
            for (int channel = i; channel < i + channels - 1; channel++)
                values[channel] = (Half)((float)values[channel] * alpha);
        }
    }

    private static void Premultiply4444(Span<ushort> texels)
    {
        foreach (ref ushort texel in texels)
        {
            int alpha = (texel & 0xF) * 0x11;
            int red = Multiply((texel >> 12) * 0x11, alpha) >> 4;
            int green = Multiply(((texel >> 8) & 0xF) * 0x11, alpha) >> 4;
            int blue = Multiply(((texel >> 4) & 0xF) * 0x11, alpha) >> 4;
            texel = (ushort)((red << 12) | (green << 8) | (blue << 4) | (texel & 0xF));
        }
    }

    /// <summary>With one bit of alpha, a colour stays or goes.</summary>
    private static void Premultiply5551(Span<ushort> texels)
    {
        foreach (ref ushort texel in texels)
        {
            if ((texel & 1) == 0)
                texel = 0;
        }
    }

    private static byte Multiply(int value, int alpha) => (byte)(value * alpha / 255);
}
