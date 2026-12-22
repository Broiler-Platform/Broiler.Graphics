using Broiler.Graphics.Rendering;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.Text;

/// <summary>Which characters the installed fonts have, to find one for a character that the font of a text lacks.</summary>
/// <remarks>
/// <para>
/// The first font that has a character is a bad choice. A Syriac font has thirty Arabic letters, a Japanese
/// one half of the Chinese characters, and some fonts have a crude glyph for everything: words would be mixed
/// from several fonts. So fonts are ranked for a block of characters as a whole.
/// </para>
/// <para>
/// The choice depends on the character alone and not on the text around it. A text is then as wide as its
/// parts, wherever it is cut, which is what carets and line breaks count on.
/// </para>
/// </remarks>
internal sealed class InstalledFontCoverage
{
    private const int BlockSize = 128;

    private readonly Func<bool, FallbackSystemFont?> _standIn;
    private readonly Lazy<Font[]> _fonts;
    private readonly ConcurrentDictionary<int, Font[]> _ranked = new();

    /// <param name="standIn">
    /// The font for families the machine does not have, bold or not. It is asked first: it has most symbols, and is loaded already.
    /// </param>
    /// <param name="installed">All fonts. They are looked into when that one does not have a character for the first time.</param>
    public InstalledFontCoverage(Func<bool, FallbackSystemFont?> standIn, Func<InstalledFontScan> installed)
    {
        _standIn = standIn;
        _fonts = new Lazy<Font[]>(() => ReadFonts(installed()));
    }

    /// <summary>The fonts of this machine.</summary>
    public static InstalledFontCoverage Shared { get; } = new(
        static bold => FallbackSystemFont.For(family: null, bold, italic: false), static () => InstalledFontScan.Shared);

    /// <summary>The font that draws a character best, or null when none has it.</summary>
    /// <param name="load">Loads a face, or gives null when it cannot be used.</param>
    public TrueTypeFont? Find(int codepoint, bool bold, bool italic, Func<InstalledFontScan.FaceLocation, FallbackSystemFont?> load)
    {
        // What a private character looks like is up to the font it was chosen from, and that is not known here.
        if (CharUnicodeInfo.GetUnicodeCategory(codepoint) is UnicodeCategory.Control or UnicodeCategory.PrivateUse)
            return null;

        FallbackSystemFont?[] standIns = bold ? [_standIn(true), _standIn(false)] : [_standIn(false)];
        return standIns.Concat(FindFaces(codepoint, bold, italic).Select(load))
            .FirstOrDefault(font => font is not null && font.Font.CanDraw(codepoint))?.Font;
    }

    /// <summary>The faces that have a character, those first that suit it best.</summary>
    private IEnumerable<InstalledFontScan.FaceLocation> FindFaces(int codepoint, bool bold, bool italic)
    {
        foreach (Font font in _ranked.GetOrAdd(BlockOf(codepoint), Rank))
        {
            if (!font.Characters.Contains(codepoint))
                continue;

            // A bold face can have fewer characters than the regular one, which is the one that has been looked into.
            if (font.Faces.Pick(bold, italic) is { } styled && styled != font.Regular)
                yield return styled;

            yield return font.Regular;
        }
    }

    /// <summary>The block by which fonts are judged for a character: as a rule the one it is in.</summary>
    private static int BlockOf(int codepoint) => codepoint switch
    {
        // Arabic letters stand next to those that other languages have added, in the same words.
        (>= 0x0600 and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0x0870 and <= 0x08FF) or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF) => 0x0600,

        // So do Chinese characters, kana, their punctuation and wide letters. Any 128 Chinese characters tell a font that has them all.
        (>= 0x2E80 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F) or (>= 0xFF00 and <= 0xFFEF) or (>= 0x20000 and <= 0x3FFFF) => 0x4E00,

        _ => codepoint / BlockSize * BlockSize,
    };

    private Font[] Rank(int block)
    {
        int[] characters = [.. Enumerable.Range(block, BlockSize).Where(static c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.OtherNotAssigned)];
        string country = CountryOfReader();

        // Fonts that suit a block equally well stay in the order of their names, so "Noto Sans" comes before "Noto Sans Display".
        return [.. _fonts.Value
            .OrderByDescending(font => Suitability(font, characters))
            .ThenBy(static font => font.IsSerifOrMono ? 2 : font.IsSans ? 0 : 1)
            .ThenByDescending(font => font.Family.EndsWith(country, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// How well a font suits a block: how much of it the font has, less what else is in the font. What is made
    /// for everything is made for nothing. Rounded, because a few characters more or less make no difference.
    /// </summary>
    private static double Suitability(Font font, int[] characters) => Math.Round(
        ((double)characters.Count(font.Characters.Contains) / Math.Max(1, characters.Length)) - ((double)font.Characters.Count / 0x10000 / 2), 1);

    /// <summary>
    /// The ending of the family to prefer among those that differ only in the country they are for. Chinese
    /// characters are written a little differently in each, and Noto Sans CJK comes in a family for each. A
    /// language that does not say gets the ones of mainland China, where most of their readers live.
    /// </summary>
    private static string CountryOfReader()
    {
        string language = CultureInfo.CurrentUICulture.Name;
        return language.StartsWith("ja", StringComparison.Ordinal) ? " JP"
            : language.StartsWith("ko", StringComparison.Ordinal) ? " KR"
            : language.EndsWith("HK", StringComparison.Ordinal) || language.EndsWith("MO", StringComparison.Ordinal) ? " HK"
            : language.EndsWith("TW", StringComparison.Ordinal) || language.Contains("Hant", StringComparison.Ordinal) ? " TC"
            : " SC";
    }

    private static Font[] ReadFonts(InstalledFontScan installed)
    {
        var fonts = new List<Font>();
        foreach (string family in installed.Families)
        {
            InstalledFontScan.FaceFiles faces = installed.GetFaces(family);
            if (faces.Pick(bold: false, italic: false) is { } regular && ReadCharacters(regular) is { } characters)
                fonts.Add(new Font(family, faces, regular, characters));
        }

        return [.. fonts];
    }

    /// <summary>The characters a font can draw, or null when that is none. An emoji font has pictures, but no outlines.</summary>
    private static CharacterSet? ReadCharacters(InstalledFontScan.FaceLocation face)
    {
        using FontFileTables? file = FontFileTables.Open(face.Path);
        return file is not null && (file.Has(face.Index, "glyf"u8) || file.Has(face.Index, "CFF "u8)) && file.Read(face.Index, "cmap"u8, maxLength: 1 << 23) is { } table
            ? new TrueTypeCmap(table, 0).GetCharacters()
            : null;
    }

    private sealed record Font(string Family, InstalledFontScan.FaceFiles Faces, InstalledFontScan.FaceLocation Regular, CharacterSet Characters)
    {
        // By the name, since few fonts say so anywhere else. The font for missing families is without serifs, too.
        public bool IsSans { get; } = Family.Contains("Sans", StringComparison.OrdinalIgnoreCase);

        public bool IsSerifOrMono { get; } = Family.Contains("Serif", StringComparison.OrdinalIgnoreCase) || Family.Contains("Mono", StringComparison.OrdinalIgnoreCase);
    }
}
