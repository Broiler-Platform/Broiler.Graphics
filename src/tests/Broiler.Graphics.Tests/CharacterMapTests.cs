using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Broiler.Graphics.Tests;

/// <summary>Finding the glyph of a character in every table format fonts state it in.</summary>
internal static class CharacterMapTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("A character map finds what its table says, in every format", FindsWhatTheTableSays));
        tests.Add(("A character map has nothing for what is not a character", RefusesWhatIsNoCharacter));
        tests.Add(("Where two ranges give a character a glyph, the first one counts", FirstRangeCounts));
        tests.Add(("A damaged character map is read as far as it goes", DamagedTablesDoNotThrow));
        tests.Add(("Ranges that repeat each other do not keep the reader busy", RepeatedRangesAreGivenUp));
    }

    private static void FindsWhatTheTableSays()
    {
        var random = new Random(41);
        for (int round = 0; round < 12; round++)
        {
            // Runs of characters with gaps between them: most have consecutive glyphs, the others any.
            var characters = new List<(int Code, int Glyph)>();
            for (int code = random.Next(300); code < 0x21000; code += random.Next(1, round < 6 ? 60 : 4000))
            {
                int glyph = random.Next(1, 60000);
                bool consecutive = random.Next(4) > 0;
                for (int length = random.Next(1, 300); length > 0; length--, code++)
                    characters.Add((code, consecutive ? glyph++ : random.Next(60000)));
            }

            (int Code, int Glyph)[] single = [.. Enumerable.Range(0, 256).Select(code => (code, random.Next(256)))];
            int first = random.Next(0xF000);
            (int Code, int Glyph)[] trimmed = [.. Enumerable.Range(first, random.Next(1, 3000)).Select(code => (code, random.Next(60000)))];

            Check(characters, Groups(characters), 3, 10);
            Check([.. characters.Where(static character => character.Code < 0xFFFF)], Segments(characters), 3, 1);
            Check(trimmed, [6, 0, 0, first, trimmed.Length, .. trimmed.Select(static character => character.Glyph)], 0, 3);
            Check(single, [0, 262, 0, .. single.Chunk(2).Select(static pair => (pair[0].Glyph << 8) | pair[1].Glyph)], 1, 0);
        }

        static void Check(IReadOnlyList<(int Code, int Glyph)> characters, int[] subtable, int platform, int encoding)
        {
            var expected = new int[0x21200];
            foreach ((int code, int glyph) in characters)
                expected[code] = glyph;

            TrueTypeCmap map = Read(subtable, platform, encoding);
            CharacterSet all = map.GetCharacters();
            for (int code = 0; code < expected.Length; code++)
            {
                if (map.Map(code) != expected[code] || all.Contains(code) != (expected[code] > 0))
                    AssertEx.AreEqual((expected[code], expected[code] > 0), (map.Map(code), all.Contains(code)), $"U+{code:X4} in format {subtable[0]}");
            }

            AssertEx.AreEqual(expected.Count(static glyph => glyph > 0), all.Count);
        }
    }

    private static void RefusesWhatIsNoCharacter()
    {
        // The last segment of format 4 is there to end the table, whatever glyph it would give U+FFFF: here 9.
        TrueTypeCmap segments = Read([4, 0, 0, 4, 0, 0, 0, 0xFFFE, 0xFFFF, 0, 0xFFFE, 0xFFFF, 9, 10, 0, 0], 3, 1);
        AssertEx.AreEqual(7, segments.Map(0xFFFE));
        AssertEx.AreEqual(0, segments.Map(0xFFFF));

        TrueTypeCmap groups = Read([12, 0, 0, 0, 0, 0, 0, 1, 0x10, 0xFF00, 0xFFFF, 0xFFFF, 0, 1], 3, 10);
        AssertEx.AreEqual(256, groups.Map(0x10FFFF));
        foreach (int code in new[] { 0x110000, int.MaxValue, -1, int.MinValue })
            AssertEx.AreEqual(0, groups.Map(code), $"{code}");

        AssertEx.AreEqual(0, new TrueTypeCmap(new byte[64], null).Map('A'), "A font without the table has no characters.");
    }

    /// <summary>
    /// Ranges must not overlap, but some fonts have ranges that do. The format says to take the first
    /// range that does not end before the character.
    /// </summary>
    private static void FirstRangeCounts()
    {
        TrueTypeCmap segments = Read(
            [4, 0, 0, 6, 0, 0, 0, 'F', 'H', 0xFFFF, 0, 'A', 'C', 0xFFFF, 10 - 'A', 50 - 'C', 1, 0, 0, 0], 3, 1);
        TrueTypeCmap groups = Read([12, 0, 0, 0, 0, 0, 0, 2, 0, 'A', 0, 'F', 0, 10, 0, 'C', 0, 'H', 0, 50], 3, 10);
        foreach (TrueTypeCmap map in new[] { segments, groups })
        {
            AssertEx.AreEqual(12, map.Map('C'));
            AssertEx.AreEqual(15, map.Map('F'));
            AssertEx.AreEqual(54, map.Map('G'));
        }
    }

    private static void DamagedTablesDoNotThrow()
    {
        var random = new Random(7);
        (int Code, int Glyph)[] letters = [.. Enumerable.Range('A', 26).Select(static code => (code, code * 3 % 90))];
        foreach (int[] subtable in new[] { Segments(letters), Groups(letters), [6, 0, 0, 'A', 26, .. letters.Select(static letter => letter.Glyph)], [0, 262, 0, .. new int[128]] })
        {
            byte[] table = Table(subtable, 3, 1);
            for (int length = 0; length < table.Length; length++)
                Probe(table[..length]);

            for (int round = 0; round < 2000; round++)
            {
                byte[] damaged = [.. table];
                for (int i = random.Next(1, 5); i > 0; i--)
                    damaged[random.Next(Start, damaged.Length)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
                Probe(damaged);
            }
        }

        static void Probe(byte[] table)
        {
            var map = new TrueTypeCmap(table, Start);
            foreach (int code in new[] { 0, 'A', 'Z', 0xFFFF, 0x1F600, 0x10FFFF })
                AssertEx.IsTrue(map.Map(code) is >= 0 and <= 0xFFFF);
        }
    }

    /// <summary>
    /// A table of 32,767 segments that each name every character is 260 KB, and reading them all takes
    /// longer than anyone waits for a web page.
    /// </summary>
    private static void RepeatedRangesAreGivenUp()
    {
        const int Count = 0x7FFF;
        int[] segments =
        [
            4, 0, 0, Count * 2, 0, 0, 0, .. Enumerable.Repeat(0xFFFE, Count), 0, .. new int[Count], .. Enumerable.Repeat(1, Count), .. new int[Count],
        ];
        int[] groups = [12, 0, 0, 0, 0, 0, 0, Count, .. Enumerable.Repeat<int[]>([0, 0, 0x10, 0xFFFF, 0, 1], Count).SelectMany(static group => group)];
        foreach (int[] subtable in new[] { segments, groups })
        {
            var watch = Stopwatch.StartNew();
            AssertEx.AreEqual('A' + 1, Read(subtable, 3, 10).Map('A'));
            AssertEx.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(1), $"Reading format {subtable[0]} took {watch.Elapsed.TotalSeconds:F1} s.");
        }
    }

    /// <summary>Where the tables of these tests begin; 0 would mean that there is none.</summary>
    private const int Start = 4;

    private static TrueTypeCmap Read(int[] subtable, int platform, int encoding) => new(Table(subtable, platform, encoding), Start);

    /// <summary>A <c>cmap</c> table with one subtable, whose 16-bit words are given.</summary>
    private static byte[] Table(int[] subtable, int platform, int encoding) =>
        [.. new[] { 0, 0, 0, 1, platform, encoding, 0, 12 }.Concat(subtable).SelectMany(static word => new[] { (byte)(word >> 8), (byte)word })];

    /// <summary>Format 4, for the characters it can hold. Consecutive glyphs are stated by a delta, others one by one in a list behind the segments.</summary>
    private static int[] Segments(IEnumerable<(int Code, int Glyph)> characters)
    {
        const int ListDelta = 60001; // More than any glyph here: a glyph like it would be 0 in the list, which means none.
        List<(int Code, int Glyph)[]> runs = [.. Runs(characters.Where(static character => character.Code < 0xFFFF), sameDelta: false), [(0xFFFF, 0)]];
        var glyphs = new List<int>();
        var deltas = new List<int>();
        var offsets = new List<int>();
        foreach ((int Code, int Glyph)[] run in runs)
        {
            int delta = run[0].Glyph - run[0].Code;
            bool consecutive = run.All(character => character.Glyph == character.Code + delta);
            deltas.Add(consecutive ? delta : ListDelta);
            offsets.Add(consecutive ? 0 : (runs.Count - offsets.Count + glyphs.Count) * 2);
            if (!consecutive)
                glyphs.AddRange(run.Select(static character => character.Glyph == 0 ? 0 : character.Glyph - ListDelta));
        }

        return
        [
            4, 0, 0, runs.Count * 2, 0, 0, 0,
            .. runs.Select(static run => run[^1].Code), 0, .. runs.Select(static run => run[0].Code), .. deltas, .. offsets, .. glyphs,
        ];
    }

    /// <summary>Format 12, which has nothing but runs of consecutive glyphs.</summary>
    private static int[] Groups(IEnumerable<(int Code, int Glyph)> characters)
    {
        List<(int Code, int Glyph)[]> runs = [.. Runs(characters, sameDelta: true)];
        return
        [
            12, 0, 0, 0, 0, 0, runs.Count >> 16, runs.Count,
            .. runs.SelectMany(static run => new[] { run[0].Code >> 16, run[0].Code, run[^1].Code >> 16, run[^1].Code, 0, run[0].Glyph }),
        ];
    }

    private static IEnumerable<(int Code, int Glyph)[]> Runs(IEnumerable<(int Code, int Glyph)> characters, bool sameDelta)
    {
        var run = new List<(int Code, int Glyph)>();
        foreach ((int Code, int Glyph) character in characters)
        {
            if (run.Count > 0 && (character.Code != run[^1].Code + 1 || (sameDelta && character.Glyph != run[^1].Glyph + 1)))
            {
                yield return [.. run];
                run.Clear();
            }

            run.Add(character);
        }

        if (run.Count > 0)
            yield return [.. run];
    }
}
