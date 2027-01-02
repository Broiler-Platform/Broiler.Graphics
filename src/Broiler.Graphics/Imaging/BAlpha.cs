using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.Imaging;

/// <summary>
/// Turns colours that are multiplied with their alpha into straight ones, and back. All of them are red, green, blue and
/// alpha with one byte each.
/// </summary>
internal static class BAlpha
{
    /// <summary>Multiplies colours with their alpha, to the nearest.</summary>
    public static void Multiply(Span<byte> rgba)
    {
        for (int i = 0; i < rgba.Length; i += BPixelBuffer.BytesPerPixel)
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
    public static void Divide(Span<byte> rgba)
    {
        for (int i = 0; i < rgba.Length; i += BPixelBuffer.BytesPerPixel)
        {
            int alpha = rgba[i + 3];
            if (alpha == byte.MaxValue)
                continue;
            for (int channel = i; channel < i + 3; channel++)
                rgba[channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(((rgba[channel] * byte.MaxValue) + (alpha / 2)) / alpha, byte.MaxValue);
        }
    }

    /// <summary>Lets nothing shine through, whatever the alpha was.</summary>
    public static void MakeOpaque(Span<byte> rgba)
    {
        Span<uint> words = MemoryMarshal.Cast<byte, uint>(rgba);
        uint alpha = OnlyAlpha;
        for (; words.Length >= Vector<uint>.Count; words = words[Vector<uint>.Count..])
            (new Vector<uint>(words) | new Vector<uint>(alpha)).CopyTo(words);
        foreach (ref uint word in words)
            word |= alpha;
    }

    /// <summary>Whether nothing shines through any of the pixels.</summary>
    public static bool IsOpaque(ReadOnlySpan<BRgba> pixels)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<BRgba, uint>(pixels);
        uint common = uint.MaxValue;
        if (words.Length >= Vector<uint>.Count)
        {
            Vector<uint> all = Vector<uint>.AllBitsSet;
            for (; words.Length >= Vector<uint>.Count; words = words[Vector<uint>.Count..])
                all &= new Vector<uint>(words);
            for (int i = 0; i < Vector<uint>.Count; i++)
                common &= all[i];
        }

        foreach (uint word in words)
            common &= word;
        return (common & OnlyAlpha) == OnlyAlpha;
    }

    private static uint OnlyAlpha => new BRgba(0, 0, 0, byte.MaxValue).Word;
}
