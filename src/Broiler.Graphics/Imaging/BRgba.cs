using Broiler.Graphics.Color;
using System;

namespace Broiler.Graphics.Imaging;

/// <summary>One pixel exactly as <see cref="BBitmap"/> stores it: four straight-alpha bytes, red first.</summary>
/// <remarks>
/// One word rather than four fields, so that a pixel is read, blended and written in a register. A
/// bitmap's bytes are reinterpreted as these, so which bits hold which byte follows the machine.
/// </remarks>
internal readonly record struct BRgba(uint Word)
{
    public BRgba(byte r, byte g, byte b, byte a)
        : this(((uint)r << RedShift) | ((uint)g << GreenShift) | ((uint)b << BlueShift) | ((uint)a << AlphaShift)) { }

    private static int RedShift => BitConverter.IsLittleEndian ? 0 : 24;
    private static int GreenShift => BitConverter.IsLittleEndian ? 8 : 16;
    private static int BlueShift => BitConverter.IsLittleEndian ? 16 : 8;
    private static int AlphaShift => BitConverter.IsLittleEndian ? 24 : 0;

    public byte R => (byte)(Word >> RedShift);
    public byte G => (byte)(Word >> GreenShift);
    public byte B => (byte)(Word >> BlueShift);
    public byte A => (byte)(Word >> AlphaShift);

    public BRgba WithAlpha(byte alpha) => new((Word & ~(0xFFu << AlphaShift)) | ((uint)alpha << AlphaShift));

    public static implicit operator BRgba(BColor color) => new(color.R, color.G, color.B, color.A);
}
