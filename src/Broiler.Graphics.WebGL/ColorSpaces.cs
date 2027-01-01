using System;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// Turns colours of one space into those of another, by the numbers of CSS Color 4. Everything that Broiler paints is
/// sRGB, so one of the two always is. A colour that the other space does not have becomes the nearest one in each
/// channel, as in browsers.
/// </summary>
internal static class ColorSpaces
{
    /// <summary>The light for each byte. sRGB and Display P3 have the same curve.</summary>
    private static readonly float[] s_light = new float[256];

    /// <summary>From how much light on the next byte is the nearer one.</summary>
    private static readonly float[] s_limits = new float[255];

    /// <summary>A byte for every 4096th part of the light. It is the right one, or a little too small.</summary>
    private static readonly byte[] s_guesses = new byte[4097];

    static ColorSpaces()
    {
        for (int i = 0; i < 256; i++)
            s_light[i] = (float)LightOf(i / 255.0);
        for (int i = 0; i < 255; i++)
            s_limits[i] = (float)LightOf((i + 0.5) / 255.0);
        for (int i = 0, value = 0; i < s_guesses.Length; i++)
        {
            while (value < 255 && i / 4096f >= s_limits[value])
                value++;
            s_guesses[i] = (byte)value;
        }

        static double LightOf(double value) => value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    /// <summary>Changes pixels of four bytes each. Alpha stays as it is, and the colours must not be multiplied with it.</summary>
    public static void Convert(Span<byte> rgba, WebGLColorSpace from, WebGLColorSpace to)
    {
        if (from == to)
            return;

        bool isLinear = from is WebGLColorSpace.SrgbLinear or WebGLColorSpace.DisplayP3Linear;
        bool becomesLinear = to is WebGLColorSpace.SrgbLinear or WebGLColorSpace.DisplayP3Linear;
        bool isWide = from is WebGLColorSpace.DisplayP3 or WebGLColorSpace.DisplayP3Linear;
        bool becomesWide = to is WebGLColorSpace.DisplayP3 or WebGLColorSpace.DisplayP3Linear;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            float red = Decode(rgba[i], isLinear);
            float green = Decode(rgba[i + 1], isLinear);
            float blue = Decode(rgba[i + 2], isLinear);
            if (isWide && !becomesWide)
            {
                (red, green, blue) = (
                    (1.2249401f * red) - (0.2249402f * green),
                    (-0.0420570f * red) + (1.0420571f * green),
                    (-0.0196376f * red) - (0.0786361f * green) + (1.0982736f * blue));
            }
            else if (becomesWide && !isWide)
            {
                (red, green, blue) = (
                    (0.8224620f * red) + (0.1775380f * green),
                    (0.0331942f * red) + (0.9668058f * green),
                    (0.0170826f * red) + (0.0723974f * green) + (0.9105199f * blue));
            }

            rgba[i] = Encode(red, becomesLinear);
            rgba[i + 1] = Encode(green, becomesLinear);
            rgba[i + 2] = Encode(blue, becomesLinear);
        }
    }

    private static float Decode(byte value, bool isLinear) => isLinear ? value / 255f : s_light[value];

    private static byte Encode(float light, bool isLinear)
    {
        light = Math.Clamp(light, 0f, 1f);
        if (isLinear)
            return (byte)((light * 255f) + 0.5f);

        int value = s_guesses[(int)(light * 4096f)];
        while (value < 255 && light >= s_limits[value])
            value++;
        return (byte)value;
    }
}
