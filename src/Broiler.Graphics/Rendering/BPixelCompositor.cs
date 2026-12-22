using Broiler.Graphics.Imaging;
using System;
using System.Runtime.CompilerServices;
using BlendMode = Broiler.Graphics.Rendering.BCanvas.BlendMode;

namespace Broiler.Graphics.Rendering;

/// <summary>Straight-alpha pixel compositing used by the raster canvas.</summary>
internal static class BPixelCompositor
{
    internal static BRgba ApplyOpacity(BRgba color, float opacity)
    {
        opacity = Math.Clamp(opacity, 0f, 1f);
        return color.WithAlpha((byte)Math.Clamp((int)Math.Round(color.A * opacity), 0, 255));
    }

    /// <summary>Composites <paramref name="source"/> over <paramref name="destination"/>.</summary>
    /// <remarks>
    /// Only a translucent source on a translucent backdrop needs the general formula. In the other
    /// cases one of the alphas is 0 or 1 and the formula comes down to a copy or to integer
    /// arithmetic — with the same result, not a similar one: <c>RasterReferenceTests</c> compares
    /// them for every combination of source, backdrop and alpha there is.
    /// <para>
    /// Inlining is asked for here and in the few other steps taken for every pixel, outline point or
    /// sample line. The JIT inlines them by itself only when it has a run-time profile to go by, and
    /// text took half as long again without; an ahead-of-time build never has one.
    /// </para>
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Blend(ref BRgba destination, BRgba source)
    {
        uint alpha = source.A;
        if (alpha == 255)
            destination = source;
        else if (alpha != 0)
            destination = destination.A switch
            {
                255 => Mix(source, destination, alpha),
                0 => source,
                _ => CompositeSourceOver(source, destination),
            };
    }

    internal static void Blend(ref BRgba destination, BRgba source, BlendMode blendMode)
    {
        if (source.A != 0)
            Blend(ref destination, ApplyBlendMode(source, destination, blendMode));
    }

    /// <summary>
    /// <c>(s·a + d·(255 − a) + 127) / 255</c> in all four channels of an opaque backdrop, two
    /// channels to a word so that each has sixteen bits to multiply in.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static BRgba Mix(BRgba source, BRgba destination, uint alpha)
    {
        const uint channels = 0x00FF00FF;
        uint s = source.WithAlpha(255).Word;
        uint d = destination.Word;
        uint even = ((s & channels) * alpha) + ((d & channels) * (255 - alpha));
        uint odd = (((s >> 8) & channels) * alpha) + (((d >> 8) & channels) * (255 - alpha));
        return new BRgba(DivideBy255(even) | (DivideBy255(odd) << 8));
    }

    /// <summary>Divides both halves of a word by 255, to the nearest.</summary>
    private static uint DivideBy255(uint halves)
    {
        // floor(v / 255) is (v + 1 + (v >> 8)) >> 8 for every v below 65535; a mix reaches 65152.
        halves += 0x007F007F;
        return ((halves + 0x00010001 + ((halves >> 8) & 0x00FF00FF)) >> 8) & 0x00FF00FF;
    }

    private static BRgba ApplyBlendMode(BRgba source, BRgba destination, BlendMode blendMode)
    {
        return blendMode switch
        {
            BlendMode.multiply => new BRgba(
                                        (byte)((source.R * destination.R + 127) / 255),
                                        (byte)((source.G * destination.G + 127) / 255),
                                        (byte)((source.B * destination.B + 127) / 255),
                                        source.A),
            BlendMode.screen => new BRgba(
                                        (byte)(255 - ((255 - source.R) * (255 - destination.R) + 127) / 255),
                                        (byte)(255 - ((255 - source.G) * (255 - destination.G) + 127) / 255),
                                        (byte)(255 - ((255 - source.B) * (255 - destination.B) + 127) / 255),
                                        source.A),
            BlendMode.darken => new BRgba(Math.Min(source.R, destination.R), Math.Min(source.G, destination.G), Math.Min(source.B, destination.B), source.A),
            BlendMode.lighten => new BRgba(Math.Max(source.R, destination.R), Math.Max(source.G, destination.G), Math.Max(source.B, destination.B), source.A),
            BlendMode.overlay => new BRgba(OverlayChannel(source.R, destination.R), OverlayChannel(source.G, destination.G), OverlayChannel(source.B, destination.B), source.A),
            BlendMode.difference => new BRgba((byte)Math.Abs(source.R - destination.R), (byte)Math.Abs(source.G - destination.G), (byte)Math.Abs(source.B - destination.B), source.A),
            BlendMode.plus_lighter => new BRgba(AdditiveClampChannel(source.R, destination.R), AdditiveClampChannel(source.G, destination.G), AdditiveClampChannel(source.B, destination.B), source.A),
            _ => source,
        };
    }

    private static BRgba CompositeSourceOver(BRgba source, BRgba destination)
    {
        float srcA = source.A / 255f;
        float dstA = destination.A / 255f;
        float outA = srcA + (dstA * (1f - srcA));

        byte r = CompositeChannel(source.R, destination.R, srcA, dstA, outA);
        byte g = CompositeChannel(source.G, destination.G, srcA, dstA, outA);
        byte b = CompositeChannel(source.B, destination.B, srcA, dstA, outA);
        byte a = (byte)Math.Clamp((int)Math.Round(outA * 255f), 0, 255);

        return new BRgba(r, g, b, a);
    }

    private static byte CompositeChannel(byte source, byte destination, float srcA, float dstA, float outA)
    {
        float value = ((source * srcA) + (destination * dstA * (1f - srcA))) / outA;
        return (byte)Math.Clamp((int)Math.Round(value), 0, 255);
    }

    private static byte OverlayChannel(byte source, byte destination)
    {
        if (destination < 128)
            return (byte)Math.Clamp((2 * source * destination + 127) / 255, 0, 255);

        return (byte)Math.Clamp(255 - ((2 * (255 - source) * (255 - destination) + 127) / 255), 0, 255);
    }

    private static byte AdditiveClampChannel(byte source, byte destination) =>
        (byte)Math.Min(255, source + destination);
}
