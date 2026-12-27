namespace Broiler.Graphics.Text;

/// <summary>What a font says about the height of its lines, in its own units (<see cref="TrueTypeFont.UnitsPerEm"/>).</summary>
/// <param name="Ascent">How far its glyphs reach above the baseline.</param>
/// <param name="Descent">How far they reach below it.</param>
/// <param name="LineGap">The space it wants between the glyphs of one line and those of the next.</param>
public readonly record struct BFontLineMetrics(int Ascent, int Descent, int LineGap)
{
    /// <summary>The height of the area that the glyphs are in.</summary>
    public int Height => Ascent + Descent;
}
