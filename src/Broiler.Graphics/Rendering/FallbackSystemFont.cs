using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// A real TrueType/OpenType face from the host, so <see cref="BImageRenderer"/> can rasterize genuine
/// text instead of the built-in 5x7 block font: the one of the family that was asked for, or else a
/// sans-serif face the host is found to have. Discovery is best-effort: when no usable font is found
/// (a truly font-less system) there is none and callers fall back to the block font.
/// </summary>
internal sealed class FallbackSystemFont
{
    private readonly TrueTypeFont _font;

    private FallbackSystemFont(TrueTypeFont font, string filePath)
    {
        _font = font;
        FilePath = filePath;
    }

    public string FilePath { get; }

    private static readonly Lazy<(FallbackSystemFont? Regular, FallbackSystemFont? Bold)> LazyShared = new(Discover);

    /// <summary>The process-wide face for a family the machine does not have, or null when none could be loaded.</summary>
    public static FallbackSystemFont? Shared => LazyShared.Value.Regular;

    /// <summary>
    /// The host's face for <paramref name="family"/>, or <see cref="Shared"/> when the machine has
    /// none — so a run is drawn in the family it was measured in whenever that is possible at all.
    /// </summary>
    /// <remarks>
    /// Measurement and drawing must call this with the same arguments and get the same face, which
    /// is why the result is kept per (family, bold, italic) rather than recomputed: a resolver
    /// that answered differently between the measure and the draw would reintroduce exactly the
    /// drift this exists to remove. Registering another resolver starts afresh.
    /// </remarks>
    public static FallbackSystemFont? For(string? family, bool bold, bool italic)
    {
        if (!string.IsNullOrWhiteSpace(family) && BSystemFontFiles.Current is { } registration &&
            registration.Faces.GetOrAdd((family, bold, italic), static (key, source) => LoadFamily(source, key.Family, key.Bold, key.Italic), registration) is { } face)
        {
            return face;
        }

        return bold ? LazyShared.Value.Bold ?? Shared : Shared;
    }

    private static FallbackSystemFont? LoadFamily(BSystemFontFiles.Registration source, string family, bool bold, bool italic) =>
        source.TryResolve(family, bold, italic, out string path) ? Load(path, InstalledFontScan.FindFace(path, family, bold, italic)) : null;

    /// <summary>A human-readable summary of what was resolved, for diagnostics/logging.</summary>
    public static string Describe()
    {
        (FallbackSystemFont? regular, FallbackSystemFont? bold) = LazyShared.Value;
        if (regular is null)
            return "none found on host; using built-in fallback bitmap font.";

        return regular.FilePath + (bold is null ? " (no bold variant; synthesizing from regular)" : "");
    }

    public bool TryGetGlyph(int codepoint, out GlyphOutline outline, out int advanceWidth, out int unitsPerEm)
    {
        int glyph = _font.GetGlyphIndex(codepoint);
        unitsPerEm = _font.UnitsPerEm;
        advanceWidth = glyph > 0 ? _font.GetAdvanceWidth(glyph) : 0;
        outline = glyph > 0 ? _font.GetOutline(glyph) : GlyphOutline.Empty;
        return glyph > 0;
    }

    /// <summary>
    /// Horizontal advance in pixels for a codepoint, mirroring exactly how
    /// <see cref="BImageRenderer"/> advances the pen so text measurement and
    /// rendering agree (caret/hit-test/selection alignment). Falls back to
    /// <paramref name="blockAdvance"/> for codepoints the font lacks (which are
    /// drawn with the block glyph).
    /// </summary>
    public double GetAdvancePixels(int codepoint, double sizePixels, double blockAdvance)
    {
        int glyph = _font.GetGlyphIndex(codepoint);
        int advance = glyph > 0 ? _font.GetAdvanceWidth(glyph) : 0;
        return advance > 0 ? advance * (sizePixels / _font.UnitsPerEm) : blockAdvance;
    }

    /// <summary>
    /// The face to shape <paramref name="text"/> with, when it is a cursive or right-to-left run
    /// (<see cref="ComplexTextShaper.RequiresShaping(string)"/>) whose every character this face
    /// draws; otherwise null, and the run is drawn a character at a time.
    /// </summary>
    /// <remarks>
    /// Drawn a character at a time, Arabic and Persian letters came out in their isolated forms
    /// and in reading order from the left, so a right-to-left word read backwards (a Persian DOCX,
    /// tdf104649). The shaper joins the letters and puts the run in visual order. A run with a
    /// character the face lacks keeps the per-character path, which draws the block glyph for it.
    /// </remarks>
    public BFontFace? ShapingFace(string text)
    {
        if (!ComplexTextShaper.RequiresShaping(text))
            return null;

        for (int i = 0; i < text.Length;)
        {
            int codepoint = UnicodeCodepointReader.ReadCodePoint(text, i, out int next);
            i = next;
            // Spaces, controls and format characters (a right-to-left mark) draw no ink.
            if (Rune.IsValid(codepoint) && Rune.GetUnicodeCategory(new Rune(codepoint)) is
                    UnicodeCategory.SpaceSeparator or UnicodeCategory.Control or UnicodeCategory.Format)
                continue;
            if (_font.GetGlyphIndex(codepoint) <= 0)
                return null;
        }

        return BFontFace.For(_font);
    }

    public BTextVerticalMetrics GetVerticalMetrics(double size) => BFontFace.For(_font)!.GetVerticalMetrics(size);

    private static (FallbackSystemFont? Regular, FallbackSystemFont? Bold) Discover()
    {
        foreach ((string regular, string? bold) in EnumerateCandidates())
        {
            if (Load(regular) is { } face)
                return (face, bold is null ? null : Load(bold));
        }

        return default;
    }

    /// <summary>A face of a font file, or null when there is none in it that can be drawn.</summary>
    /// <param name="index">Which face, when the file is a collection.</param>
    private static FallbackSystemFont? Load(string path, int index = 0)
    {
        try
        {
            return TrueTypeFont.LoadFromFile(path, index) is { HasOutlines: true } font ? new FallbackSystemFont(font, path) : null;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static IEnumerable<(string Regular, string? Bold)> EnumerateCandidates()
    {
        // Preferred, well-known sans-serif faces first (regular + matching bold).
        foreach ((string Regular, string? Bold) known in KnownFontPairs)
        {
            if (File.Exists(known.Regular))
                yield return known;
        }

        // Last resort: scan common font roots for any usable .ttf/.otf so a box
        // with an unusual font set still renders real text.
        foreach (string root in FontRoots())
        {
            string? scanned = TryFindAnyFont(root);
            if (scanned is not null)
                yield return (scanned, null);
        }
    }

    private static readonly (string Regular, string? Bold)[] KnownFontPairs =
    [
        // Debian/Ubuntu
        ("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"),
        ("/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf", "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"),
        ("/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf", "/usr/share/fonts/truetype/noto/NotoSans-Bold.ttf"),
        ("/usr/share/fonts/truetype/freefont/FreeSans.ttf", "/usr/share/fonts/truetype/freefont/FreeSansBold.ttf"),
        // Fedora/RHEL
        ("/usr/share/fonts/dejavu-sans-fonts/DejaVuSans.ttf", "/usr/share/fonts/dejavu-sans-fonts/DejaVuSans-Bold.ttf"),
        // Arch
        ("/usr/share/fonts/TTF/DejaVuSans.ttf", "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf"),
        // Windows
        ("C:/Windows/Fonts/segoeui.ttf", "C:/Windows/Fonts/segoeuib.ttf"),
        ("C:/Windows/Fonts/arial.ttf", "C:/Windows/Fonts/arialbd.ttf"),
        ("C:/Windows/Fonts/tahoma.ttf", "C:/Windows/Fonts/tahomabd.ttf"),
        // macOS
        ("/System/Library/Fonts/Supplemental/Arial.ttf", "/System/Library/Fonts/Supplemental/Arial Bold.ttf"),
        ("/Library/Fonts/Arial.ttf", "/Library/Fonts/Arial Bold.ttf"),
        // Android. Roboto is the system face on every device; the Noto entries cover images that
        // ship Noto as the roman default. Without these an Android build finds no font at all,
        // because /system/fonts is not reachable from any of the roots above.
        ("/system/fonts/Roboto-Regular.ttf", "/system/fonts/Roboto-Bold.ttf"),
        ("/system/fonts/NotoSans-Regular.ttf", "/system/fonts/NotoSans-Bold.ttf"),
        ("/system/fonts/DroidSans.ttf", "/system/fonts/DroidSans-Bold.ttf"),
    ];

    private static IEnumerable<string> FontRoots()
    {
        yield return "/usr/share/fonts";
        yield return "/usr/local/share/fonts";

        // Android keeps every system face here and has none of the roots above. The directory does
        // not exist elsewhere, so probing it unconditionally costs nothing on other platforms.
        yield return "/system/fonts";
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            yield return Path.Combine(home, ".fonts");
            yield return Path.Combine(home, ".local", "share", "fonts");
        }
    }

    private static string? TryFindAnyFont(string root)
    {
        if (!Directory.Exists(root))
            return null;

        try
        {
            string? best = null;
            foreach (string path in Directory.EnumerateFiles(root, "*.ttf", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(path);
                // Prefer an upright, non-bold, non-italic sans face.
                if (name.Contains("Sans", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("Italic", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("Oblique", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("Bold", StringComparison.OrdinalIgnoreCase))
                {
                    return path;
                }

                best ??= path;
            }

            return best;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
