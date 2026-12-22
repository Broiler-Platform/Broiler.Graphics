using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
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
}
