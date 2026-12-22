using Broiler.Graphics.Geometry;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.Text;

/// <summary>
/// A font program that travels with the text drawn in it, for a face a backend cannot find by its
/// family name: a web font loaded from <c>@font-face</c>, or a file a host registered at runtime.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why a name is not enough.</b> A render list used to describe its font only by
/// <see cref="BFontStyle.FamilyName"/>, and every backend resolves that name against the fonts
/// installed on the machine. A web font is installed nowhere, so the backend substituted a face of
/// its own while layout had measured the web font's advances: the words drifted, and a font whose
/// glyphs <em>are</em> the content (Acid3's Ahem-like <c>AcidAhemTest</c>, whose "X" is a full-em
/// square) drew as somebody else's letter. Carrying the program on <see cref="BFontStyle.Face"/>
/// lets every backend draw the very outlines layout measured.
/// </para>
/// <para>
/// <b>One instance per font program.</b> <see cref="For"/> hands back the same face for the same
/// <see cref="TrueTypeFont"/>, so two runs in one web font compare equal as
/// <see cref="BFontStyle"/> values, and a backend's per-font caches (DirectWrite text formats)
/// keep working. Equality is identity: two faces are the same font when they are the same program.
/// </para>
/// <para>
/// <b>How it is laid out.</b> The pen starts at the run's origin, and the baseline sits where the
/// run says (<see cref="BTextRun.Baseline"/>) or else the face's
/// <c>hhea</c> ascender below it; each glyph advances by its <c>hmtx</c>
/// width, and right-to-left or cursive text is shaped through <see cref="ComplexTextShaper"/> first.
/// That is how the managed text measurer of Broiler.HTML places and measures a registered font, so a
/// run drawn here lands in the space its layout reserved for it.
/// </para>
/// <para>
/// <b>Characters it does not have</b> come from an installed font that does, unless
/// <see cref="BSystemFontFiles.ReplaceMissingCharacters"/> says otherwise. They are measured in that font
/// too, so whoever measures the text with <see cref="MeasureAdvance"/> knows how wide it is drawn.
/// </para>
/// </remarks>
public sealed class BFontFace
{
    private static readonly ConditionalWeakTable<TrueTypeFont, BFontFace> Faces = new();

    private BFontFace(TrueTypeFont font)
    {
        Font = font;
        _referenceMetrics = new Lazy<BTextVerticalMetrics>(MeasureReferenceMetrics);
    }

    /// <summary>The parsed font program whose outlines this face draws.</summary>
    public TrueTypeFont Font { get; }

    /// <summary>
    /// The face for <paramref name="font"/>: the same instance for the same program, or
    /// <see langword="null"/> when it has no outlines any backend could fill.
    /// </summary>
    public static BFontFace? For(TrueTypeFont? font)
    {
        if (font is null || !font.HasOutlines)
            return null;

        return Faces.GetValue(font, static key => new BFontFace(key));
    }

    /// <summary>Parses <paramref name="data"/> (TrueType, OpenType or WOFF) into a face, or <see langword="null"/>.</summary>
    public static BFontFace? Load(byte[] data) => For(TrueTypeFont.Load(data));

    private readonly Lazy<BTextVerticalMetrics> _referenceMetrics;

    /// <summary>Ink extents of Hg, used to center UI text without caption-dependent baseline jumps.</summary>
    public BTextVerticalMetrics GetVerticalMetrics(double size)
    {
        var metrics = _referenceMetrics.Value;
        return new(metrics.Ascent * size, metrics.Descent * size);
    }

    private BTextVerticalMetrics MeasureReferenceMetrics()
    {
        double top = 0, bottom = 0;
        foreach (var contour in GetRunOutline("Hg", 1, BPoint.Zero, 0))
            foreach (var point in contour)
            {
                top = Math.Min(top, point.Y);
                bottom = Math.Max(bottom, point.Y);
            }
        return top < bottom ? new BTextVerticalMetrics(-top, bottom) : new(0.8, 0.2);
    }

    /// <summary>
    /// The font that draws a character where text is set in this face, and its glyph there: this font's, or else an
    /// installed one's. Null when none has the character.
    /// </summary>
    internal TrueTypeFont? FindGlyph(int codepoint, out int glyph)
    {
        glyph = Font.GetGlyphIndex(codepoint);
        return glyph > 0 ? Font : FindReplacement(codepoint, out glyph);
    }

    private TrueTypeFont? FindReplacement(int codepoint, out int glyph)
    {
        TrueTypeFont? replacement = BSystemFontFiles.GetReplacement(codepoint, Font.IsBold, Font.IsItalic);
        glyph = replacement?.GetGlyphIndex(codepoint) ?? 0;
        return replacement;
    }

    /// <summary>The pen advance of <paramref name="text"/> at <paramref name="size"/>, in the size's unit.</summary>
    public double MeasureAdvance(string text, double size)
    {
        ArgumentNullException.ThrowIfNull(text);

        return RunGlyphs.Measure(text, this, size, GetMissingAdvance(size));
    }

    /// <summary>
    /// The outlines of <paramref name="text"/> set at <paramref name="size"/> from
    /// <paramref name="origin"/>, with the baseline <paramref name="baseline"/> below it — or, when
    /// that is not given, the face's ascender below it — as closed polygons in the run's own y-down
    /// coordinates.
    /// </summary>
    /// <remarks>
    /// A backend fills them with the nonzero winding rule, after mapping them through whatever
    /// transform it draws the run with. Glyphs with no outline (spaces) contribute nothing but their
    /// advance.
    /// </remarks>
    public List<PointF[]> GetRunOutline(string text, double size, BPoint origin, double? baseline = null) =>
        GetRunOutline(text, size, origin, baseline, missing: [], GetMissingAdvance(size));

    /// <param name="missing">Is given where the pen is at each character that no font has.</param>
    /// <param name="missingAdvance">How far such a character moves it.</param>
    internal List<PointF[]> GetRunOutline(string text, double size, BPoint origin, double? baseline, List<double> missing, double missingAdvance)
    {
        ArgumentNullException.ThrowIfNull(text);

        var outline = new List<PointF[]>();
        double baselineY = origin.Y + (baseline ?? (Font.Ascender * (size / Font.UnitsPerEm)));
        double penX = origin.X;

        foreach ((TrueTypeFont? font, int codepoint, ShapedGlyph glyph) in new RunGlyphs(text, this))
        {
            if (font is not null)
            {
                double scale = size / font.UnitsPerEm;
                double glyphX = penX + (glyph.XOffset * scale);
                double glyphY = baselineY - (glyph.YOffset * scale);
                foreach (PointF[] contour in font.GetGlyphContours(glyph.Glyph))
                {
                    // The cached contour is shared (TrueTypeFont.GetGlyphContours), so it is copied,
                    // and font units are y-up while the run's space is y-down.
                    var points = new PointF[contour.Length];
                    for (int i = 0; i < contour.Length; i++)
                    {
                        points[i] = new PointF(
                            (float)(glyphX + (contour[i].X * scale)),
                            (float)(glyphY - (contour[i].Y * scale)));
                    }

                    outline.Add(points);
                }

                penX += glyph.Advance * scale;
            }
            else if (!BlankCharacters.IsLineBreak(codepoint))
            {
                missing.Add(penX);
                penX += missingAdvance;
            }
        }

        return outline;
    }

    /// <summary>What the font states for characters it does not have.</summary>
    private double GetMissingAdvance(double size) => Font.GetAdvanceWidth(0) * (size / Font.UnitsPerEm);
}
