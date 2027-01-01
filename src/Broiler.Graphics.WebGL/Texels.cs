using System;
using System.Numerics;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>What the layer does with texels itself, because drivers cannot, or each does it differently.</summary>
internal static class Texels
{
    /// <summary>Puts the last row of an image first. The gaps between the rows stay where they are.</summary>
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

    /// <summary>Makes every depth 1, and every stencil value 0.</summary>
    public static void FillWithOnes(Span<byte> texels, uint type)
    {
        switch (type)
        {
            case GL_UNSIGNED_INT_24_8:
                MemoryMarshal.Cast<byte, uint>(texels).Fill(0xFFFFFF00);
                break;
            case GL_FLOAT:
                MemoryMarshal.Cast<byte, float>(texels).Fill(1);
                break;
            case GL_FLOAT_32_UNSIGNED_INT_24_8_REV:
                MemoryMarshal.Cast<byte, ulong>(texels).Fill(BitConverter.SingleToUInt32Bits(1));
                break;
            default:
                texels.Fill(byte.MaxValue);
                break;
        }
    }

    /// <summary>
    /// Multiplies the colours with their alpha. What does not fit is cut off and not rounded, as Chromium does. For whole
    /// numbers, the greatest alpha stands for 1.
    /// </summary>
    public static void Premultiply(Span<byte> texels, TexelRows rows, TexelLayout layout)
    {
        // Without alpha there is nothing to do, and alpha alone has no colour.
        if (!layout.HasAlpha || layout.Format == GL_ALPHA)
            return;

        int channels = layout.Format == GL_LUMINANCE_ALPHA ? 2 : 4;
        for (int image = 0; image < rows.Images; image++)
        {
            for (int y = 0; y < rows.Count; y++)
                Premultiply(texels.Slice((int)((image * rows.ImageStride) + (y * rows.Stride)), (int)rows.RowLength), layout.DriverType, channels);
        }
    }

    private static void Premultiply(Span<byte> row, uint type, int channels)
    {
        switch (type)
        {
            case GL_UNSIGNED_BYTE:
                PremultiplyBytes(row, channels);
                break;
            case GL_BYTE:
                PremultiplyIntegers(MemoryMarshal.Cast<byte, sbyte>(row));
                break;
            case GL_UNSIGNED_SHORT:
                PremultiplyIntegers(MemoryMarshal.Cast<byte, ushort>(row));
                break;
            case GL_SHORT:
                PremultiplyIntegers(MemoryMarshal.Cast<byte, short>(row));
                break;
            case GL_UNSIGNED_INT:
                PremultiplyIntegers(MemoryMarshal.Cast<byte, uint>(row));
                break;
            case GL_INT:
                PremultiplyIntegers(MemoryMarshal.Cast<byte, int>(row));
                break;
            case GL_FLOAT:
                PremultiplyFloats(MemoryMarshal.Cast<byte, float>(row), channels);
                break;
            case GL_HALF_FLOAT:
                PremultiplyHalves(MemoryMarshal.Cast<byte, Half>(row), channels);
                break;
            case GL_UNSIGNED_SHORT_4_4_4_4:
                Premultiply4444(MemoryMarshal.Cast<byte, ushort>(row));
                break;
            case GL_UNSIGNED_SHORT_5_5_5_1:
                Premultiply5551(MemoryMarshal.Cast<byte, ushort>(row));
                break;
            case GL_UNSIGNED_INT_2_10_10_10_REV:
                Premultiply2101010(MemoryMarshal.Cast<byte, uint>(row));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, null);
        }
    }

    /// <summary>Picks from red, green, blue and alpha what a texture keeps, and gives it the right type.</summary>
    /// <remarks>Types with few bits lose the lowest ones. Chromium does not round either.</remarks>
    /// <param name="multiplies">Whether to multiply the colours with their alpha first. That can change the source.</param>
    public static void Convert(Span<byte> rgba, TexelLayout layout, bool multiplies, Span<byte> texels)
    {
        // Floating-point numbers keep what bytes would lose.
        if (multiplies && layout.DriverType is not (GL_FLOAT or GL_HALF_FLOAT))
            MultiplyByAlpha(rgba);
        switch (layout.Type)
        {
            case GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or GL_UNSIGNED_SHORT_5_5_5_1:
                Cut(rgba, layout.Type, MemoryMarshal.Cast<byte, ushort>(texels));
                return;
            case GL_UNSIGNED_INT_2_10_10_10_REV:
                Span<uint> tens = MemoryMarshal.Cast<byte, uint>(texels);
                for (int i = 0; i < tens.Length; i++)
                    tens[i] = Widen(rgba[i * 4], 1023) | (Widen(rgba[(i * 4) + 1], 1023) << 10) | (Widen(rgba[(i * 4) + 2], 1023) << 20) | (Widen(rgba[(i * 4) + 3], 3) << 30);
                return;
            case GL_UNSIGNED_INT_10F_11F_11F_REV:
                Span<uint> floats = MemoryMarshal.Cast<byte, uint>(texels);
                for (int i = 0; i < floats.Length; i++)
                    floats[i] = Shorten(rgba[i * 4] / 255f, 6) | (Shorten(rgba[(i * 4) + 1] / 255f, 6) << 11) | (Shorten(rgba[(i * 4) + 2] / 255f, 5) << 22);
                return;
        }

        ReadOnlySpan<byte> channels = ChannelsOf(layout.Format);
        if (layout.Type == GL_UNSIGNED_BYTE)
            Pick(rgba, channels, texels);
        else if (layout.Type == GL_FLOAT)
            PickFractions(rgba, channels, multiplies, MemoryMarshal.Cast<byte, float>(texels));
        else
            PickFractions(rgba, channels, multiplies, MemoryMarshal.Cast<byte, Half>(texels));

        static uint Widen(byte value, uint greatest) => value * greatest / byte.MaxValue;
    }

    /// <summary>The same for colours that are floating-point numbers. They can lie outside of 0 to 1.</summary>
    /// <param name="rgba">Four <c>float</c> for each texel. This can change them.</param>
    public static void ConvertFloats(Span<byte> rgba, TexelLayout layout, Span<byte> texels)
    {
        ReadOnlySpan<float> numbers = MemoryMarshal.Cast<byte, float>(rgba);
        switch (layout.DriverType)
        {
            case GL_FLOAT:
                PickFloats(numbers, ChannelsOf(layout.Format), MemoryMarshal.Cast<byte, float>(texels));
                break;
            case GL_HALF_FLOAT:
                PickFloats(numbers, ChannelsOf(layout.Format), MemoryMarshal.Cast<byte, Half>(texels));
                break;
            default:
                // The bytes take the place of the numbers. They are shorter, so none gets lost before its turn.
                Span<byte> bytes = rgba[..numbers.Length];
                ToBytes(numbers, bytes);
                Convert(bytes, layout, multiplies: false, texels);
                break;
        }
    }

    /// <summary>Which of red, green, blue and alpha a texel has.</summary>
    private static ReadOnlySpan<byte> ChannelsOf(uint format) => format switch
    {
        GL_ALPHA => [3],
        GL_LUMINANCE or GL_RED or GL_RED_INTEGER => [0],
        GL_LUMINANCE_ALPHA => [0, 3],
        GL_RG or GL_RG_INTEGER => [0, 1],
        GL_RGB or GL_RGB_INTEGER => [0, 1, 2],
        _ => [0, 1, 2, 3],
    };

    private static void PickFloats<T>(ReadOnlySpan<float> rgba, ReadOnlySpan<byte> channels, Span<T> texels) where T : unmanaged, IFloatingPoint<T>
    {
        int next = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            foreach (byte channel in channels)
                texels[next++] = T.CreateTruncating(rgba[i + channel]);
        }
    }

    private static void Pick(ReadOnlySpan<byte> rgba, ReadOnlySpan<byte> channels, Span<byte> texels)
    {
        int next = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            foreach (byte channel in channels)
                texels[next++] = rgba[i + channel];
        }
    }

    private static void PickFractions<T>(ReadOnlySpan<byte> rgba, ReadOnlySpan<byte> channels, bool multiplies, Span<T> texels) where T : unmanaged, IFloatingPoint<T>
    {
        int next = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            float alpha = multiplies ? rgba[i + 3] / 255f : 1;
            foreach (byte channel in channels)
                texels[next++] = T.CreateTruncating(rgba[i + channel] / 255f * (channel == 3 ? 1 : alpha));
        }
    }

    /// <summary>A number from 0 to 1 with five bits for its exponent and a few for the rest, without a sign.</summary>
    /// <param name="bits">How many bits there are for the rest.</param>
    private static uint Shorten(float value, int bits)
    {
        // Numbers below this one have no leading 1.
        const float Least = 1f / (1 << 14);
        if (value < Least)
            return (uint)MathF.Round(value * (1 << (14 + bits)));

        uint shifted = BitConverter.SingleToUInt32Bits(value) - ((127 - 15) << 23);
        return (shifted + (1u << (22 - bits))) >> (23 - bits);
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
    /// Makes of four numbers for each pixel, as every driver hands them out, what a page wants: fewer of them, or with fewer
    /// bits. The framebuffer has no more bits than that, so nothing gets lost.
    /// </summary>
    /// <param name="pixels">Bytes, or whole numbers of 32 bits if the format is one for integers.</param>
    public static void Narrow(ReadOnlySpan<byte> pixels, uint usualType, uint format, uint type, Span<byte> narrow)
    {
        int count = TexelLayout.NumbersOf(format);
        switch (type)
        {
            case GL_UNSIGNED_SHORT when usualType == GL_UNSIGNED_SHORT:
                Pick(MemoryMarshal.Cast<byte, ushort>(pixels), count, MemoryMarshal.Cast<byte, ushort>(narrow));
                break;
            case GL_HALF_FLOAT or TexelLayout.HalfFloatOes:
                PickHalves(MemoryMarshal.Cast<byte, float>(pixels), count, MemoryMarshal.Cast<byte, Half>(narrow));
                break;
            case GL_UNSIGNED_INT_10F_11F_11F_REV:
                // A half float has the same exponent, and more bits after it. None of these numbers has a sign.
                ReadOnlySpan<float> wide = MemoryMarshal.Cast<byte, float>(pixels);
                Span<uint> floats = MemoryMarshal.Cast<byte, uint>(narrow);
                for (int i = 0; i < floats.Length; i++)
                    floats[i] = (BitsOf(wide[i * 4]) >> 4) | (BitsOf(wide[(i * 4) + 1]) >> 4 << 11) | (BitsOf(wide[(i * 4) + 2]) >> 5 << 22);
                break;
            case GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or GL_UNSIGNED_SHORT_5_5_5_1:
                Pack(pixels, type, MemoryMarshal.Cast<byte, ushort>(narrow));
                break;
            case GL_UNSIGNED_INT_2_10_10_10_REV:
                ReadOnlySpan<uint> numbers = MemoryMarshal.Cast<byte, uint>(pixels);
                Span<uint> packed = MemoryMarshal.Cast<byte, uint>(narrow);
                for (int i = 0; i < packed.Length; i++)
                    packed[i] = numbers[i * 4] | (numbers[(i * 4) + 1] << 10) | (numbers[(i * 4) + 2] << 20) | (numbers[(i * 4) + 3] << 30);
                break;
            case GL_UNSIGNED_BYTE when format is GL_RED or GL_RG:
                Pick(pixels, count, narrow);
                break;
            case GL_BYTE or GL_UNSIGNED_BYTE:
                Pick(MemoryMarshal.Cast<byte, uint>(pixels), count, narrow);
                break;
            case GL_SHORT or GL_UNSIGNED_SHORT:
                Pick(MemoryMarshal.Cast<byte, uint>(pixels), count, MemoryMarshal.Cast<byte, ushort>(narrow));
                break;
            default:
                Pick(MemoryMarshal.Cast<byte, uint>(pixels), count, MemoryMarshal.Cast<byte, uint>(narrow));
                break;
        }
    }

    private static uint BitsOf(float value) => BitConverter.HalfToUInt16Bits((Half)MathF.Max(value, 0));

    private static void PickHalves(ReadOnlySpan<float> numbers, int count, Span<Half> picked)
    {
        int next = 0;
        for (int i = 0; i < numbers.Length; i += 4)
        {
            for (int j = i; j < i + count; j++)
                picked[next++] = (Half)numbers[j];
        }
    }

    /// <summary>Makes bytes of floating-point numbers, for a screen. Everything above 1 is as bright as it gets.</summary>
    public static void ToBytes(ReadOnlySpan<float> numbers, Span<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            // What is no number counts as 0.
            float number = numbers[i];
            bytes[i] = number > 0 ? (byte)((MathF.Min(number, 1) * byte.MaxValue) + 0.5f) : (byte)0;
        }
    }

    /// <summary>Takes the first numbers of each four. The bits that do not fit are only copies of the sign.</summary>
    private static void Pick<TFrom, TTo>(ReadOnlySpan<TFrom> numbers, int count, Span<TTo> picked) where TFrom : unmanaged, IBinaryInteger<TFrom> where TTo : unmanaged, IBinaryInteger<TTo>
    {
        int next = 0;
        for (int i = 0; i < numbers.Length; i += 4)
        {
            for (int j = i; j < i + count; j++)
                picked[next++] = TTo.CreateTruncating(numbers[j]);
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

    private static void PremultiplyIntegers<T>(Span<T> values) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        Int128 one = Int128.CreateTruncating(T.MaxValue);
        for (int i = 0; i < values.Length; i += 4)
        {
            Int128 alpha = Int128.CreateTruncating(values[i + 3]);
            for (int channel = i; channel < i + 3; channel++)
                values[channel] = T.CreateSaturating(Int128.CreateTruncating(values[channel]) * alpha / one);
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

    private static void Premultiply2101010(Span<uint> texels)
    {
        foreach (ref uint texel in texels)
        {
            uint alpha = texel >> 30;
            texel = ((texel & 1023) * alpha / 3) | (((texel >> 10) & 1023) * alpha / 3 << 10) | (((texel >> 20) & 1023) * alpha / 3 << 20) | (alpha << 30);
        }
    }

    private static byte Multiply(int value, int alpha) => (byte)(value * alpha / 255);
}
