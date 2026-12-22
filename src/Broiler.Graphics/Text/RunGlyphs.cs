using System.Collections.Generic;

namespace Broiler.Graphics.Text;

/// <summary>A glyph of a run, with what it measures in units of the font it is from.</summary>
/// <param name="Font">Null for a character that no font has, and for a line break.</param>
/// <param name="Codepoint">The character, or 0 in shaped text, where a glyph can stand for several.</param>
internal readonly record struct RunGlyph(TrueTypeFont? Font, int Codepoint, ShapedGlyph Glyph);

/// <summary>
/// The glyphs of a run of text in the order they are drawn. Whoever measures or draws text goes by them, so that
/// text is always drawn as wide as it was measured.
/// </summary>
/// <remarks>
/// A character comes from the run's own font or, if that does not have it, from an installed one that does.
/// Cursive and right-to-left text is shaped: joined, and put in visual order.
/// </remarks>
internal ref struct RunGlyphs
{
    private readonly string _text;
    private readonly BFontFace? _face;
    private readonly List<RunGlyph>? _shaped;
    private int _next;

    /// <param name="face">The font of the run; null on a system without fonts.</param>
    public RunGlyphs(string text, BFontFace? face)
    {
        _text = text;
        _face = face;
        if (face is not null && ComplexTextShaper.RequiresShaping(text))
            _shaped = ComplexTextShaper.Shape(text.Replace("\r", "").Replace("\n", ""), face.FindGlyph);
    }

    /// <summary>How wide a run is at a size. Line breaks take no space.</summary>
    /// <param name="missingAdvance">How wide a character is that no font has.</param>
    public static double Measure(string text, BFontFace? face, double size, double missingAdvance)
    {
        double advance = 0;
        double scale = 0;
        TrueTypeFont? scaled = null;
        foreach ((TrueTypeFont? font, int codepoint, ShapedGlyph glyph) in new RunGlyphs(text, face))
        {
            if (font is null)
            {
                advance += BlankCharacters.IsLineBreak(codepoint) ? 0 : missingAdvance;
                continue;
            }

            if (font != scaled)
            {
                scaled = font;
                scale = size / font.UnitsPerEm;
            }

            advance += glyph.Advance * scale;
        }

        return advance;
    }

    public RunGlyph Current { get; private set; }

    public readonly RunGlyphs GetEnumerator() => this;

    public bool MoveNext()
    {
        if (_shaped is not null)
        {
            if (_next == _shaped.Count)
                return false;

            Current = _shaped[_next++];
            return true;
        }

        while (_next < _text.Length)
        {
            int codepoint = UnicodeCodepointReader.ReadCodePoint(_text, _next, out _next);
            if (BlankCharacters.IsInvisible(codepoint))
                continue;

            // Some fonts have a glyph for a line break, which is of no use here.
            int glyph = 0;
            TrueTypeFont? font = BlankCharacters.IsLineBreak(codepoint) ? null : _face?.FindGlyph(codepoint, out glyph);
            Current = new RunGlyph(font, codepoint, new ShapedGlyph(glyph, font?.GetAdvanceWidth(glyph) ?? 0, 0, 0));
            return true;
        }

        return false;
    }
}
