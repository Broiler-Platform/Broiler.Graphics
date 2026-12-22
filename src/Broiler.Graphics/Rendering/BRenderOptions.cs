using Broiler.Graphics.Geometry;
using System;

namespace Broiler.Graphics.Rendering;

/// <summary>Pixel layout of a surface's backing buffer.</summary>
public enum BPixelFormat
{
    /// <summary>32-bit BGRA, 8 bits per channel, straight alpha (Direct2D's default premul maps here).</summary>
    Bgra8 = 0,
    /// <summary>32-bit RGBA, 8 bits per channel, straight alpha.</summary>
    Rgba8 = 1,
}

/// <summary>
/// Immutable description used to create a surface. Kept platform-neutral; backends translate the
/// fields into their own swap-chain / render-target descriptors.
/// </summary>
public readonly record struct BSurfaceDescriptor(BSize Size, double DpiScale, BPixelFormat PixelFormat = BPixelFormat.Bgra8, bool EnableTransparency = false)
{
    public static BSurfaceDescriptor Default(BSize size) => new(size, 1.0);

    /// <summary>The width in pixels. One that is only started counts as a whole one.</summary>
    internal int PixelWidth => ToPixels(Size.Width);

    /// <inheritdoc cref="PixelWidth"/>
    internal int PixelHeight => ToPixels(Size.Height);

    /// <summary>
    /// This descriptor as a surface can use it. One without a positive, finite size is refused. A DPI
    /// scale that is not usable becomes 1, rather than a texture without pixels that fails much later
    /// with an obscure error.
    /// </summary>
    internal BSurfaceDescriptor Validated()
    {
        if (!IsPositiveFinite(Size.Width) || !IsPositiveFinite(Size.Height))
            throw new ArgumentOutOfRangeException(nameof(Size), "Surface size must be positive and finite.");

        return IsPositiveFinite(DpiScale) ? this : this with { DpiScale = 1.0 };
    }

    private int ToPixels(double length)
    {
        double pixels = Math.Ceiling(length * DpiScale);
        if (pixels <= 0 || pixels > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(Size), "Surface pixel dimensions are outside the supported range.");

        return (int)pixels;
    }

    private static bool IsPositiveFinite(double value) => value > 0 && double.IsFinite(value);
}

/// <summary>
/// Renderer-wide options that tune quality vs. performance. Immutable.
/// <para>
/// Note: Due to C# runtime struct rules, zero-initialized struct instances produced by
/// <c>default(BRenderOptions)</c> have all boolean flags set to <c>false</c>.
/// Use <see cref="Default"/> or <c>new BRenderOptions()</c> for default high-quality rendering.
/// For a deliberate low-quality configuration, use <see cref="LowQuality"/>.
/// </para>
/// </summary>
public readonly record struct BRenderOptions(bool Antialias = true, bool VSync = true, bool SubpixelText = true)
{
    /// <summary>
    /// Explicit parameterless constructor ensuring <c>new BRenderOptions()</c> sets high-quality defaults
    /// (<see cref="Antialias"/> = true, <see cref="VSync"/> = true, <see cref="SubpixelText"/> = true).
    /// </summary>
    public BRenderOptions() : this(Antialias: true, VSync: true, SubpixelText: true)
    {
    }

    /// <summary>
    /// High-quality rendering options with Antialias, VSync, and SubpixelText enabled.
    /// </summary>
    public static BRenderOptions Default => new(Antialias: true, VSync: true, SubpixelText: true);

    /// <summary>
    /// Deliberate low-quality rendering options with Antialias, VSync, and SubpixelText disabled.
    /// </summary>
    public static BRenderOptions LowQuality => new(Antialias: false, VSync: false, SubpixelText: false);
}
