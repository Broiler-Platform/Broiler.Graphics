using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using static Broiler.Graphics.Tests.FontKit;

namespace Broiler.Graphics.Tests;

/// <summary>What the shaper asks a font's layout tables: which glyph replaces others, and where marks go.</summary>
internal static class LayoutTableTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("Glyphs are replaced as GSUB says, in every form it has", ReplacesGlyphs));
        tests.Add(("Of several entries for a glyph, the first one counts", FirstEntryCounts));
        tests.Add(("The name of an icon is one ligature", FindsLongLigatures));
        tests.Add(("Features count in any script and language that uses them", GathersTheFeaturesOfAllScripts));
        tests.Add(("Marks are known from GDEF and placed as GPOS says", PlacesMarks));
        tests.Add(("A layout table larger than any in use is read to its end", ReadsLargeTables));
        tests.Add(("Layout tables that ask for endless work are left out", GivesUpEndlessTables));
        tests.Add(("Installed fonts stay far below the limits", InstalledFontsStayFarBelowTheLimits));
    }

    private static void ReplacesGlyphs()
    {
        int[] shifted = Table(1, Glyphs(5, 6), 10);
        int[] listed = Table(2, GlyphRanges((20, 21), (30, 30)), 3, 7, 8, 9);
        int[] ligatures = Table(1, Glyphs(5), 1, Table(2, new[] { 50, 3, 6, 7 }, new[] { 51, 2, 6 }));
        TrueTypeFont font = Load(("GSUB", Layout(
            ("sing", Lookup(1, shifted, listed)),
            ("liga", Lookup(4, ligatures)),
            ("exts", Lookup(7, Extension(1, shifted), Extension(1, listed))),
            ("extl", Lookup(7, Extension(4, ligatures))),
            ("cont", Lookup(5, shifted)))));

        foreach (string feature in new[] { "sing", "exts" })
        {
            foreach ((int glyph, int expected) in new[] { (5, 15), (6, 16), (20, 7), (21, 8), (30, 9), (7, 7), (22, 22) })
                AssertEx.AreEqual(expected, font.ApplySingleSubstitution(feature, glyph), $"{feature} of {glyph}");
        }

        foreach (string feature in new[] { "liga", "extl" })
        {
            AssertEx.AreEqual((true, 50, 3), Ligate(feature, 0, 5, 6, 7, 5, 6));
            AssertEx.AreEqual((true, 51, 2), Ligate(feature, 3, 5, 6, 7, 5, 6));
            AssertEx.AreEqual((false, 0, 0), Ligate(feature, 1, 5, 6, 7, 5, 6));
            AssertEx.AreEqual((false, 0, 0), Ligate(feature, 0, 5));
        }

        foreach (string feature in new[] { "liga", "extl", "cont", "none" })
            AssertEx.AreEqual(5, font.ApplySingleSubstitution(feature, 5), feature);

        (bool, int, int) Ligate(string feature, int position, params int[] glyphs) =>
            (font.TryApplyLigature(feature, glyphs, position, out int ligature, out int count), ligature, count);
    }

    /// <summary>
    /// Whether they are in one lookup or in several. FreeMono names alef and lam twice, in an older form after
    /// the one that goes with its other letters, and used to be drawn in that.
    /// </summary>
    private static void FirstEntryCounts()
    {
        TrueTypeFont font = Load(("GSUB", Layout(
            ("test", Lookup(1, Table(1, Glyphs(5), 10), Table(1, Glyphs(5, 6), 20))),
            ("test", Lookup(1, Table(1, Glyphs(6, 7), 30))),
            ("long", Lookup(4, Table(1, Glyphs(5), 1, Table(3, new[] { 50, 3, 6, 7 }, new[] { 51, 2, 6 }, new[] { 52, 2, 6 })))),
            ("shrt", Lookup(4, Table(1, Glyphs(5), 1, Table(2, new[] { 51, 2, 6 }, new[] { 50, 3, 6, 7 })))))));

        AssertEx.AreEqual(15, font.ApplySingleSubstitution("test", 5));
        AssertEx.AreEqual(26, font.ApplySingleSubstitution("test", 6));
        AssertEx.AreEqual(37, font.ApplySingleSubstitution("test", 7));
        foreach ((string feature, int expected) in new[] { ("long", 50), ("shrt", 51) })
        {
            AssertEx.IsTrue(font.TryApplyLigature(feature, [5, 6, 7], 0, out int ligature, out _));
            AssertEx.AreEqual(expected, ligature, feature);
        }

        AssertEx.IsTrue(font.TryApplyLigature("long", [5, 6, 8], 0, out int shorter, out int count));
        AssertEx.AreEqual((51, 2), (shorter, count));
    }

    /// <summary>Icon fonts have ligatures for the names of their icons.</summary>
    private static void FindsLongLigatures()
    {
        const string name = "signal_cellular_connected_no_internet_4_bar";
        int[] icon = [99, name.Length, .. name[1..].Select(static letter => (int)letter)];
        IEnumerable<int[]> others = Enumerable.Range(0, 300).Select(static i => new[] { 1, 3, 'a' + (i % 26), 'a' + (i % 26) });
        TrueTypeFont font = Load(("GSUB", Layout(("liga", Lookup(4, Table(1, Glyphs(name[0]), 1, Table([301, .. others, icon])))))));

        int[] text = [.. name.Select(static letter => (int)letter)];
        AssertEx.IsTrue(font.TryApplyLigature("liga", text, 0, out int ligature, out int count));
        AssertEx.AreEqual((99, name.Length), (ligature, count));
        AssertEx.IsFalse(font.TryApplyLigature("liga", text[..^1], 0, out _, out _));
        AssertEx.IsTrue(font.TryApplyLigature("liga", ['s', 'z', 'z'], 0, out ligature, out count));
        AssertEx.AreEqual((1, 3), (ligature, count));
    }

    private static void GathersTheFeaturesOfAllScripts()
    {
        // Arabic has features for Urdu alone, one of them required. Latin has its own by the same tag.
        int[] arabic = Table([0, 1, .. Tag("URD "), LangSys([1], required: 2)]);
        int[] latin = Table(LangSys([0]), 0);
        TrueTypeFont font = Load(("GSUB", Layout(
            Table([2, .. Tag("arab"), arabic, .. Tag("latn"), latin]),
            ("test", Lookup(1, Table(1, Glyphs(5, 8), 10))),
            ("test", Lookup(1, Table(1, Glyphs(5, 6), 20))),
            ("test", Lookup(1, Table(1, Glyphs(7), 30))),
            ("idle", Lookup(1, Table(1, Glyphs(5), 40))))));

        AssertEx.AreEqual(25, font.ApplySingleSubstitution("test", 5), "The first script's lookup is tried first.");
        AssertEx.AreEqual(26, font.ApplySingleSubstitution("test", 6));
        AssertEx.AreEqual(37, font.ApplySingleSubstitution("test", 7));
        AssertEx.AreEqual(18, font.ApplySingleSubstitution("test", 8));
        AssertEx.AreEqual(5, font.ApplySingleSubstitution("idle", 5), "No script uses it.");
    }

    private static void PlacesMarks()
    {
        // Mark 11 has the class 0 and mark 12 the class 1; glyph 5 has an anchor for each.
        int[] attachment = Table(1, Glyphs(11, 12), Glyphs(5), 2, Table(2, 0, Anchor(100, 200), 1, Anchor(10, 20)), Table(1, Anchor(500, 700), Anchor(300, -100)));
        int[] onMark = Table(1, Glyphs(12), Glyphs(11), 1, Table(1, 0, Anchor(0, 0)), Table(1, Anchor(-5, 900)));
        foreach (int[] classes in new int[][] { [1, 10, 4, 1, 3, 3, 0], [2, 2, 5, 10, 1, 11, 12, 3] })
        {
            foreach (byte[] table in new[]
            {
                Layout(("mark", Lookup(4, attachment)), ("mkmk", Lookup(6, onMark))),
                Layout(("mark", Lookup(9, Extension(4, attachment))), ("mkmk", Lookup(9, Extension(6, onMark)))),
            })
            {
                TrueTypeFont font = Load(("GDEF", Bytes(Table(1, 0, classes, 0, 0, 0))), ("GPOS", table));
                for (int glyph = 0; glyph < 20; glyph++)
                    AssertEx.AreEqual(glyph is 11 or 12, font.IsMarkGlyph(glyph), $"glyph {glyph}");

                AssertEx.IsTrue(font.TryGetMarkToBaseAnchor(5, 11, out int dx, out int dy));
                AssertEx.AreEqual((400, 500), (dx, dy));
                AssertEx.IsTrue(font.TryGetMarkToBaseAnchor(5, 12, out dx, out dy));
                AssertEx.AreEqual((290, -120), (dx, dy));
                AssertEx.IsTrue(font.TryGetMarkToMarkAnchor(11, 12, out dx, out dy));
                AssertEx.AreEqual((-5, 900), (dx, dy));
                AssertEx.IsFalse(font.TryGetMarkToBaseAnchor(6, 11, out _, out _));
                AssertEx.IsFalse(font.TryGetMarkToBaseAnchor(5, 10, out _, out _));
                AssertEx.IsFalse(font.TryGetMarkToMarkAnchor(12, 11, out _, out _));
            }
        }

        static int[] Anchor(int x, int y) => [1, x, y];
    }

    /// <summary>650,000 glyphs in ten lookups. The largest table of 500 real fonts names 180,000.</summary>
    private static void ReadsLargeTables()
    {
        TrueTypeFont font = Load(("GSUB", Layout([.. Enumerable.Range(1, 10).Select(static i =>
            ($"ss{i:00}", Lookup(1, Table(1, GlyphRanges((0, 0xFFFE)), i))))])));

        AssertEx.AreEqual(1001, font.ApplySingleSubstitution("ss01", 1000));
        AssertEx.AreEqual(1010, font.ApplySingleSubstitution("ss10", 1000));
    }

    /// <summary>
    /// Lists inside lists that all claim to be as long as they can, and find their parts in the same place:
    /// a few hundred KB that would keep a reader busy for years, or need more memory than there is. Or
    /// that make every glyph of a text take as long as a page.
    /// </summary>
    private static void GivesUpEndlessTables()
    {
        int[] everything = [.. Enumerable.Repeat(0xFFFF, 200_000)];
        int[] everyGlyph = [2, 1, 0, 0xFFFE, 0];
        int[] markOnItself = Table(1, Glyphs(1), Glyphs(1), 1, Table(1, 0, new[] { 1, 0, 0 }), Table(1, new[] { 1, 0, 0 }));
        int[] everyGlyphAgain = [2, 0xFFFF, .. Enumerable.Repeat<int[]>([0, 0xFFFE, 3], 0xFFFF).SelectMany(static range => range)];
        foreach ((string what, string tag, byte[] table) in new[]
        {
            ("scripts with languages with features", "GSUB", Bytes([1, 0, 10, 10, 10, .. everything, .. everything])),
            ("scripts with languages with features", "GPOS", Bytes([1, 0, 10, 10, 10, .. everything, .. everything])),
            ("ligatures of ligatures", "GSUB", Layout(("test", Lookup(4, [1, 6, 0xFFFF, .. everyGlyph, .. everything])))),
            ("glyphs that repeat", "GSUB", Layout(("test", Lookup(1, [1, 6, 1, .. everyGlyphAgain])))),
            ("anchors for every class", "GPOS", Layout(("mark", Lookup(4, [1, 12, 12, 0xFFFF, 22, 22, .. everyGlyph, .. everything])))),
            ("ways to place a mark", "GPOS", Layout(("mark", [4, 0, 3000, .. Enumerable.Repeat(6006, 3000), .. markOnItself]))),
            ("classes that repeat", "GDEF", Bytes([1, 0, 12, 0, 0, 0, .. everyGlyphAgain])),
        })
        {
            TrueTypeFont font = Load((tag, table));
            AssertEx.FinishesWithin(TimeSpan.FromSeconds(10), $"Reading {what} in {tag}", () =>
            {
                AssertEx.AreEqual(1, font.ApplySingleSubstitution("test", 1));
                AssertEx.IsFalse(font.TryApplyLigature("test", [1, 0xFFFF], 0, out _, out _));
                AssertEx.IsFalse(font.TryGetMarkToBaseAnchor(1, 1, out _, out _));
                AssertEx.IsFalse(font.IsMarkGlyph(1));
                AssertEx.AreEqual(1, font.GetGlyphContours(font.GetGlyphIndex('X')).Count, "The rest of the font is used without it.");
            });
        }
    }

    /// <summary>
    /// A font that ran into a limit would lose its ligatures and marks without a word. So whatever fonts this
    /// machine has, none may need even half of what is allowed.
    /// </summary>
    private static void InstalledFontsStayFarBelowTheLimits()
    {
        int count = 0;
        (int Values, string Name) largest = (0, "none");
        foreach (string file in InstalledFontFiles())
        {
            foreach ((string tag, byte[] table) in ReadLayoutTables(file))
            {
                var reader = new LayoutTableReader(table, 0);
                try
                {
                    _ = tag switch { "GSUB" => new GsubTable(reader), "GPOS" => new GposTable(reader), _ => (object)reader.ReadMarks() };
                }
                catch (InvalidDataException exception)
                {
                    throw new AssertException($"{tag} of {file}: {exception.Message}");
                }

                count++;
                if (reader.ValueCount > largest.Values)
                    largest = (reader.ValueCount, $"{tag} of {Path.GetFileName(file)}");
            }
        }

        Console.WriteLine(FormattableString.Invariant($"         ({count} tables; the largest, {largest.Name}, has {largest.Values:N0} values)"));
        AssertEx.IsTrue(largest.Values < LayoutTableReader.MaxValues / 2, $"{largest.Name} comes close to the limit.");
    }

    private static IEnumerable<string> InstalledFontFiles()
    {
        var files = new HashSet<string>();
        foreach (string family in BSystemFonts.GetFamilies())
        {
            for (int style = 0; style < 4; style++)
            {
                if (BSystemFonts.TryGetFontFile(family, bold: (style & 1) != 0, italic: (style & 2) != 0, out string path))
                    files.Add(path);
            }
        }

        return files;
    }

    /// <summary>
    /// The layout tables of all faces in a file, and nothing else of it: all fonts of a machine together can
    /// have a GB.
    /// </summary>
    private static List<(string Tag, byte[] Table)> ReadLayoutTables(string file)
    {
        var tables = new List<(string Tag, byte[] Table)>();
        try
        {
            using FileStream stream = File.OpenRead(file);
            byte[] start = Read(0, 12);
            bool collection = start.AsSpan(0, 4).SequenceEqual("ttcf"u8);
            byte[] faces = collection ? Read(12, 4 * (int)FontBinaryReader.ReadU32(start, 8)) : new byte[4];

            // The faces of a collection mostly share their tables.
            var seen = new HashSet<uint>();
            for (int face = 0; face < faces.Length; face += 4)
            {
                uint directory = FontBinaryReader.ReadU32(faces, face);
                byte[] records = Read(directory + 12, 16 * FontBinaryReader.ReadU16(Read(directory, 12), 4));
                for (int record = 0; record < records.Length; record += 16)
                {
                    string tag = Encoding.ASCII.GetString(records, record, 4);
                    uint offset = FontBinaryReader.ReadU32(records, record + 8);
                    if (tag is "GSUB" or "GPOS" or "GDEF" && seen.Add(offset))
                        tables.Add((tag, Read(offset, (int)FontBinaryReader.ReadU32(records, record + 12))));
                }
            }

            byte[] Read(long position, int length)
            {
                var bytes = new byte[length];
                stream.Position = position;
                stream.ReadExactly(bytes);
                return bytes;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OverflowException)
        {
            // Not a font that can be read, which is not what this is about.
        }

        return tables;
    }
}
