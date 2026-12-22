using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Broiler.Graphics.Tests;

/// <summary>Puts together the parts of a font that <see cref="SquareGlyphFont"/> does not have.</summary>
internal static class FontKit
{
    public static TrueTypeFont Load(params (string Tag, byte[]? Data)[] tables) =>
        TrueTypeFont.Load(SquareGlyphFont.Build(more: tables)) ?? throw new AssertException("No font.");

    public static byte[] Bytes(IEnumerable<int> words) => [.. words.SelectMany(static word => new[] { (byte)(word >> 8), (byte)word })];

    /// <summary>
    /// A table of 16-bit words. An item can be another table: it follows behind all words, and what is written
    /// in its place is how far away it begins.
    /// </summary>
    public static int[] Table(params object[] items)
    {
        var words = new List<int>();
        var parts = new List<int>();
        foreach (object item in items)
        {
            if (item is int[] part)
            {
                words.Add((items.Length + parts.Count) * 2);
                parts.AddRange(part);
            }
            else
            {
                words.Add((int)item);
            }
        }

        return [.. words, .. parts];
    }

    public static int[] Tag(string tag) => [(tag[0] << 8) | tag[1], (tag[2] << 8) | tag[3]];

    /// <summary>A <c>GSUB</c> or <c>GPOS</c> table for one script, whose features have one lookup each.</summary>
    public static byte[] Layout(params (string Feature, int[] Lookup)[] features) => Layout(
        Table([1, .. Tag("DFLT"), Table(LangSys([.. Enumerable.Range(0, features.Length)]), 0)]), features);

    public static byte[] Layout(int[] scripts, params (string Feature, int[] Lookup)[] features) => Bytes(Table(
        1, 0, scripts,
        Table([features.Length, .. features.SelectMany(static (feature, i) => (object[])[.. Tag(feature.Feature), new[] { 0, 1, i }])]),
        Table([features.Length, .. features.Select(static feature => feature.Lookup)])));

    /// <summary>The features a script uses in one language.</summary>
    public static int[] LangSys(int[] features, int required = 0xFFFF) => [0, required, features.Length, .. features];

    public static int[] Lookup(int type, params int[][] subtables) => Table([type, 0, subtables.Length, .. subtables]);

    /// <summary>A subtable that says of what type the real one is, and where: here, right behind it.</summary>
    public static int[] Extension(int type, int[] subtable) => [1, type, 0, 8, .. subtable];

    public static int[] Glyphs(params int[] glyphs) => [1, glyphs.Length, .. glyphs];

    public static int[] GlyphRanges(params (int First, int Last)[] ranges) =>
        [2, ranges.Length, .. ranges.SelectMany(static range => new[] { range.First, range.Last, 0 })];

    /// <summary>The outlines of a font as <c>glyf</c> has them, for <see cref="SquareGlyphFont.Build"/> with long offsets.</summary>
    public static (string Tag, byte[]? Data)[] Outlines(params int[][] glyphs)
    {
        var offsets = new List<int> { 0, 0 };
        foreach (int[] glyph in glyphs)
        {
            int end = (((offsets[^2] << 16) | offsets[^1]) + (glyph.Length * 2));
            offsets.AddRange([end >> 16, end & 0xFFFF]);
        }

        return [("glyf", Bytes(glyphs.SelectMany(static glyph => glyph))), ("loca", Bytes(offsets)), ("maxp", Bytes([0, 0x5000, glyphs.Length]))];
    }

    /// <summary>The square of <see cref="SquareGlyphFont"/> as a glyph for <see cref="Outlines"/>.</summary>
    public static readonly int[] Square = [1, 0, -200, 1000, 800, 3, 0, 0x0101, 0x0101, 0, 0, 1000, 0, -200, 1000, 0, -1000];

    /// <summary>A glyph made of others, each moved by a distance.</summary>
    public static int[] Composite(params (int Glyph, int X, int Y)[] parts) =>
        [-1, 0, 0, 0, 0, .. parts.SelectMany((part, i) => new[] { i < parts.Length - 1 ? 0x23 : 3, part.Glyph, part.X, part.Y })];

    /// <summary>
    /// A font of boxes, which stand on the baseline and leave a tenth of an em free to the next one. A box can
    /// have no character, for a layout table to put in place of others, or no height, which leaves the glyph empty.
    /// </summary>
    /// <param name="family">The family it goes by, in the style that <paramref name="bold"/> says.</param>
    /// <param name="claimed">Characters that the font says it has, without a glyph to show for them.</param>
    public static byte[] Boxes(string family, IEnumerable<(int Character, int Advance, int Height)> boxes,
        bool bold = false, int unitsPerEm = 1000, (int First, int Last)? claimed = null, params (string Tag, byte[]? Data)[] more)
    {
        (int Character, int Advance, int Height)[] all = [(-1, NoGlyphAdvance * unitsPerEm / 1000, 0), .. boxes];
        List<int[]> groups = [.. all.Index().Where(static box => box.Item.Character >= 0).Select(static box => Group(box.Item.Character, box.Item.Character, box.Index))];
        if (claimed is { } range)
            groups.Add(Group(range.First, range.Last, all.Length));

        int[] head = new int[27];
        (head[9], head[22], head[25]) = (unitsPerEm, bold ? 1 : 0, 1);
        int[] hhea = new int[18];
        (hhea[2], hhea[3], hhea[17]) = (unitsPerEm * 4 / 5, -unitsPerEm / 5, all.Length);
        (string Tag, byte[]? Data)[] tables =
        [
            ("head", Bytes(head)),
            ("hhea", Bytes(hhea)),
            ("hmtx", Bytes(all.SelectMany(static box => new[] { box.Advance, 0 }))),
            ("cmap", Bytes([0, 1, 3, 10, 0, 12, 12, 0, 0, 16 + (groups.Count * 12), 0, 0, groups.Count >> 16, groups.Count & 0xFFFF, .. groups.SelectMany(static group => group)])),
            .. Outlines([.. all.Select(box => box.Height == 0 ? [] : Box(box.Advance - (unitsPerEm / 10), box.Height))]),
        ];
        return SquareGlyphFont.Build(family: family, subfamily: bold ? "Bold" : "Regular",
            more: [.. tables.Where(table => more.All(other => other.Tag != table.Tag)), .. more]);

        static int[] Group(int first, int last, int glyph) => [first >> 16, first & 0xFFFF, last >> 16, last & 0xFFFF, 0, glyph];

        static int[] Box(int width, int height) => [1, 0, 0, width, height, 3, 0, 0x0101, 0x0101, 0, 0, width, 0, 0, height, 0, -height];
    }

    /// <summary>How wide a character is that a font of <see cref="Boxes"/> does not have, in thousandths of an em.</summary>
    public const int NoGlyphAdvance = 250;

    /// <summary>
    /// A font whose outlines are PostScript charstrings. Subroutine n is called by the byte 32 + n, then 10
    /// for a local one or 29 for a global one.
    /// </summary>
    public static byte[] PostScript(byte[][] glyphs, byte[][]? local = null, byte[][]? global = null)
    {
        byte[] name = Index(["A"u8.ToArray()]);
        byte[] globals = Index(global ?? []);
        byte[] charStrings = Index(glyphs);

        // The top dictionary is 17 bytes, in an index of 7 more; behind it there are no strings, in 2.
        int charStringsAt = 4 + name.Length + 24 + 2 + globals.Length;
        byte[] top = [.. Long(charStringsAt), 17, .. Long(4), .. Long(charStringsAt + charStrings.Length), 18];
        byte[] cff = [1, 0, 4, 2, .. name, .. Index([top]), 0, 0, .. globals, .. charStrings, 28, 0, 4, 19, .. Index(local ?? [])];
        return SquareGlyphFont.Build(more: [("CFF ", cff), ("glyf", null), ("loca", null)]);
    }

    /// <summary>A PostScript font whose glyphs come from several fonts, as in Chinese and Japanese ones.</summary>
    /// <param name="select">Says which font each glyph is from.</param>
    /// <param name="fonts">The list of the fonts and whatever belongs to it, given where it begins.</param>
    public static byte[] PostScriptOfFonts(byte[][] glyphs, byte[] select, Func<int, byte[]> fonts)
    {
        byte[] name = Index(["A"u8.ToArray()]);
        byte[] charStrings = Index(glyphs);

        // The top dictionary is 37 bytes, in an index of 7 more; behind it there are no strings and no subroutines.
        int charStringsAt = 4 + name.Length + 44 + 4;
        int selectAt = charStringsAt + charStrings.Length;
        int fontsAt = selectAt + select.Length;
        byte[] top = [.. Long(0), .. Long(0), .. Long(0), 12, 30, .. Long(charStringsAt), 17, .. Long(fontsAt), 12, 36, .. Long(selectAt), 12, 37];
        byte[] cff = [1, 0, 4, 2, .. name, .. Index([top]), 0, 0, 0, 0, .. charStrings, .. select, .. fonts(fontsAt)];
        return SquareGlyphFont.Build(more: [("CFF ", cff), ("glyf", null), ("loca", null)]);
    }

    /// <summary>The fonts for <see cref="PostScriptOfFonts"/>, each with subroutines of its own.</summary>
    public static byte[] Fonts(int at, params byte[][][] local) => Fonts(at, matrix: [], local);

    /// <param name="matrix">What <see cref="Matrix"/> gives, to be stated by each of the fonts.</param>
    public static byte[] Fonts(int at, byte[] matrix, params byte[][][] local)
    {
        // Each font is a dictionary that says where the one with its subroutines is, in 11 bytes.
        int next = at + 3 + (2 * (local.Length + 1)) + ((11 + matrix.Length) * local.Length);
        var fonts = new List<byte[]>();
        var subroutines = new List<byte>();
        foreach (byte[][] own in local)
        {
            fonts.Add([.. matrix, .. Long(4), .. Long(next + subroutines.Count), 18]);
            subroutines.AddRange([28, 0, 4, 19, .. Index(own)]);
        }

        return [.. Index([.. fonts]), .. subroutines];
    }

    /// <summary>What a dictionary says of the size of a unit, in thousandths of an em from 1 to 9.</summary>
    public static byte[] Matrix(int thousandths)
    {
        // As decimals, ".00n" and an end.
        byte[] size = [30, 0xA0, (byte)thousandths, 0xFF];
        return [.. size, 139, 139, .. size, 139, 139, 12, 7];
    }

    /// <summary>A 32-bit number in a dictionary.</summary>
    private static byte[] Long(int value) => [29, .. Int(value)];

    /// <summary>A list of byte strings as PostScript fonts have it, with offsets of 2 bytes.</summary>
    private static byte[] Index(byte[][] items)
    {
        if (items.Length == 0)
            return [0, 0];

        var offsets = new List<int> { 1 };
        foreach (byte[] item in items)
            offsets.Add(offsets[^1] + item.Length);

        return [.. Bytes([items.Length]), 2, .. Bytes(offsets), .. items.SelectMany(static item => item)];
    }

    /// <summary>A 16-bit number in a charstring.</summary>
    public static byte[] Number(int value) => [28, (byte)(value >> 8), (byte)value];

    /// <summary>The square as a charstring: move, then lines up, right and down.</summary>
    public static readonly byte[] SquareCharString =
        [.. Number(0), .. Number(-200), 21, .. Number(1000), .. Number(1000), .. Number(-1000), 7, 14];

    /// <summary>A font packed as a web font (WOFF 1.0), each table on its own.</summary>
    public static byte[] Woff(byte[] font)
    {
        int count = (font[4] << 8) | font[5];
        var directory = new List<byte>();
        var tables = new List<byte>();
        for (int i = 0; i < count; i++)
        {
            Span<byte> record = font.AsSpan(12 + (i * 16), 16);
            byte[] table = font[ReadInt(record[8..])..][..ReadInt(record[12..])];
            using var packed = new MemoryStream();
            using (var deflate = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(table);

            byte[] stored = packed.Length < table.Length ? packed.ToArray() : table;
            directory.AddRange([.. record[..4], .. Int(44 + (count * 20) + tables.Count), .. Int(stored.Length), .. Int(table.Length), .. record[4..8]]);
            tables.AddRange(stored);
        }

        return [.. "wOFF"u8, .. font[..4], .. Int(44 + directory.Count + tables.Count), .. font[4..6], 0, 0, .. new byte[28], .. directory, .. tables];
    }

    public static byte[] Int(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static int ReadInt(ReadOnlySpan<byte> bytes) => (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
}
