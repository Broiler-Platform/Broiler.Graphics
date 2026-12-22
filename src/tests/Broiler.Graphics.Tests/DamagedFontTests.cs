using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using static Broiler.Graphics.Tests.FontKit;

namespace Broiler.Graphics.Tests;

/// <summary>
/// A web font comes from outside. Whatever is in its file, using it must neither throw nor keep anyone
/// waiting, and what can be read of it is used.
/// </summary>
internal static class DamagedFontTests
{
    private static readonly RectangleF SquareBox = RectangleF.FromLTRB(0, -200, 1000, 800);

    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("Fonts with random damage neither throw nor keep anyone waiting", RandomDamageIsHarmless));
        tests.Add(("A damaged glyph draws nothing and leaves the others alone", DamagedGlyphsDrawNothing));
        tests.Add(("PostScript glyphs are drawn, by their subroutines too", DrawsPostScriptGlyphs));
        tests.Add(("PostScript glyphs find the subroutines of the font they are from", DrawsGlyphsOfSeveralFonts));
        tests.Add(("PostScript glyphs that never end draw nothing", EndlessPostScriptGlyphsDrawNothing));
        tests.Add(("A PostScript font with endless lists has no glyphs", GivesUpEndlessPostScriptFonts));
        tests.Add(("A web font is the font it was packed from", UnpacksWebFonts));
        tests.Add(("A web font that claims to be huge is refused", RefusesHugeWebFonts));
        tests.Add(("Nothing is read outside a font's file", ReadsNothingOutsideTheFile));
    }

    private static void RandomDamageIsHarmless()
    {
        int[] ligature = Table(1, Glyphs(0), 1, Table(1, new[] { 2, 2, 0 }));
        int[] attachment = Table(1, Glyphs(0, 2), Glyphs(1, 2), 1, Table(2, 0, new[] { 1, 5, 5 }, 0, new[] { 1, 9, 9 }), Table(2, new[] { 1, 500, 800 }, new[] { 1, 0, 90 }));
        byte[] outlines = SquareGlyphFont.Build(longOffsets: true, more:
        [
            .. Outlines([], Square, Composite((1, 0, 0), (1, 500, 0))),
            ("GSUB", Layout(("init", Lookup(1, Table(1, GlyphRanges((0, 2)), 1))), ("liga", Lookup(7, Extension(4, ligature))))),
            ("GPOS", Layout(("mark", Lookup(4, attachment)), ("mkmk", Lookup(9, Extension(6, attachment))))),
            ("GDEF", Bytes(Table(1, 0, new[] { 2, 1, 0, 0, 3 }, 0, 0, 0))),
        ]);
        byte[] postScript = PostScript([[14], [32, 10], [.. SquareCharString]], local: [[32, 29, 11]], global: [SquareCharString]);
        var fonts = new List<(string Name, byte[] File, int Rounds)>
        {
            ("outlines", outlines, 2500), ("PostScript", postScript, 2500), ("web font", Woff(outlines), 1000), ("PostScript web font", Woff(postScript), 1000),
        };
        if (FallbackSystemFont.Shared is { } host)
            fonts.Add(("the host's font", File.ReadAllBytes(host.FilePath), 60));

        using var renderer = new BImageRenderer();
        foreach ((string name, byte[] file, int rounds) in fonts)
        {
            Use(file, renderer);
            int round = 0;
            AssertEx.FinishesWithin(TimeSpan.FromSeconds(60), $"{name}, {rounds} times", () =>
            {
                for (; round < rounds; round++)
                {
                    byte[] damaged = Damage(file, new Random(round));
                    try
                    {
                        Use(damaged, renderer);
                    }
                    catch (Exception exception)
                    {
                        throw new AssertException($"{name}, round {round}: {exception}");
                    }
                }
            }, megabytes: 10_000);
        }
    }

    /// <summary>Changes a few bytes: where tables are, how they begin, or anything.</summary>
    private static byte[] Damage(byte[] file, Random random)
    {
        byte[] damaged = [.. file];
        for (int i = random.Next(1, 5); i > 0; i--)
        {
            // Half of the damage goes to the first KB, where a large font has its directory too.
            int at = random.Next(4, random.Next(2) == 0 ? Math.Min(1024, file.Length) : file.Length);
            damaged[at] = random.Next(3) switch { 0 => 0xFF, 1 => 0x7F, _ => (byte)random.Next(256) };
            if (random.Next(2) == 0 && at + 1 < file.Length)
                damaged[at + 1] = 0xFF;
        }

        return random.Next(20) == 0 ? damaged[..random.Next(damaged.Length)] : damaged;
    }

    /// <summary>Everything that text asks of a font.</summary>
    private static void Use(byte[] file, BImageRenderer renderer)
    {
        if (TrueTypeFont.Load(file) is not { } font)
            return;

        _ = font.EmbeddingRights;
        foreach (int glyph in new[] { 0, 1, 2, font.GetGlyphIndex('X'), 0xFFFF })
        {
            font.GetGlyphContours(glyph);
            font.TryApplyLigature("liga", [glyph, 0], 0, out _, out _);
            font.TryGetMarkToBaseAnchor(1, glyph, out _, out _);
            font.TryGetMarkToMarkAnchor(2, glyph, out _, out _);
        }

        if (BFontFace.For(font) is not { } face)
            return;

        var list = new BRenderList();
        list.DrawText(new BTextRun("X سلام", new BFontStyle("Damaged", 20) { Face = face }, BColor.Black), new BPoint(2, 2));
        renderer.RenderToImage(list, BSurfaceDescriptor.Default(new BSize(60, 30)), new BFrameContext(BColor.White)).Dispose();
    }

    private static void DamagedGlyphsDrawNothing()
    {
        int[] contoursThatGoBack = [101, 0, 0, 0, 0, .. Enumerable.Repeat<int[]>([0xFFFE, 0], 50).SelectMany(static ends => ends), 0xFFFE, 0, .. Enumerable.Repeat(0x39FF, 256)];
        int[] endless = Composite([.. Enumerable.Repeat((4, 0, 0), 300)]);
        int[] tooManyPoints = Composite([.. Enumerable.Repeat((6, 0, 0), 300)]);
        int[] manyPoints = [1, 0, 0, 0, 0, 0x0FFF, 0, .. Enumerable.Repeat(0x39FF, 16), 0x3900];
        int[] endsTooEarly = [1, 0, 0, 0, 0, 0xFFFE, 0];
        TrueTypeFont font = TrueTypeFont.Load(SquareGlyphFont.Build(longOffsets: true, more:
            Outlines([], Square, Composite((1, 0, 0), (1, 1000, 0)), contoursThatGoBack, endless, tooManyPoints, manyPoints, endsTooEarly))) ?? throw new AssertException("No font.");

        AssertEx.FinishesWithin(TimeSpan.FromSeconds(10), "Reading the glyphs", () =>
        {
            foreach (int damaged in new[] { 3, 4, 5, 7 })
                AssertEx.AreEqual(0, font.GetGlyphContours(damaged).Count, $"glyph {damaged}");
        });

        AssertEx.AreEqual(SquareBox, font.GetOutline(1).Bounds);
        AssertEx.AreEqual(2, font.GetGlyphContours(2).Count);
        AssertEx.AreEqual(RectangleF.FromLTRB(0, -200, 2000, 800), font.GetOutline(2).Bounds);
        AssertEx.AreEqual(1, font.GetGlyphContours(6).Count, "4,096 points are many, and allowed.");
    }

    private static void DrawsPostScriptGlyphs()
    {
        byte[] lines = [.. Number(1000), .. Number(1000), .. Number(-1000), 7, 11];
        byte[] byParts = [.. Number(0), .. Number(-200), 21, 32, 10, 33, 29];
        TrueTypeFont font = TrueTypeFont.Load(PostScript([[14], SquareCharString, byParts], local: [lines], global: [[11], [14]])) ?? throw new AssertException("No font.");

        AssertEx.IsTrue(font.HasOutlines);
        AssertEx.AreEqual(0, font.GetGlyphContours(0).Count);
        foreach (int glyph in new[] { 1, 2 })
        {
            AssertEx.AreEqual(1, font.GetGlyphContours(glyph).Count, $"glyph {glyph}");
            AssertEx.AreEqual(SquareBox, font.GetOutline(glyph).Bounds, $"glyph {glyph}");
        }
    }

    private static void DrawsGlyphsOfSeveralFonts()
    {
        // Every glyph calls subroutine 0, which draws a square of another size in each font.
        byte[][] glyphs = [.. Enumerable.Repeat<byte[]>([.. Number(0), .. Number(0), 21, 32, 10, 14], 6)];
        foreach (byte[] select in new byte[][] { [0, 1, 1, 0, 0, 0, 1], [3, 0, 3, 0, 0, 1, 0, 2, 0, 0, 5, 1, 0, 6] })
        {
            TrueTypeFont font = TrueTypeFont.Load(PostScriptOfFonts(glyphs, select, at => Fonts(at, [Box(100)], [Box(900)]))) ?? throw new AssertException("No font.");
            float[] sizes = [.. Enumerable.Range(0, 7).Select(glyph => font.GetOutline(glyph).Bounds.Width)];
            AssertEx.AreEqual("900 900 100 100 100 900 0", string.Join(' ', sizes), $"format {select[0]}");
        }

        // The fonts can say how large their units are. Unifont does, and was drawn at a sixteenth of its size.
        TrueTypeFont scaled = TrueTypeFont.Load(PostScriptOfFonts(glyphs, [0, 0, 0, 0, 0, 0, 0], at => Fonts(at, Matrix(4), [Box(100)]))) ?? throw new AssertException("No font.");
        AssertEx.AreEqual(400f, scaled.GetOutline(0).Bounds.Width);

        static byte[] Box(int size) => [.. Number(size), .. Number(size), .. Number(-size), 7, 11];
    }

    private static void EndlessPostScriptGlyphsDrawNothing()
    {
        // Every subroutine calls the next one 100 times, as deep as they may go: 100 to the power of 10 steps.
        byte[][] calls = [.. Enumerable.Range(1, 10).Select(static next => Enumerable.Repeat<byte[]>([(byte)(32 + next), 10], 100).SelectMany(static call => call).ToArray())];
        calls[^1] = [139, 18, 11];
        TrueTypeFont font = TrueTypeFont.Load(PostScript([[14], SquareCharString, [.. SquareCharString[..^1], 32, 10, 14], [28]], local: calls)) ?? throw new AssertException("No font.");

        AssertEx.FinishesWithin(TimeSpan.FromSeconds(10), "Drawing the glyph", () => AssertEx.AreEqual(0, font.GetGlyphContours(2).Count));
        AssertEx.AreEqual(SquareBox, font.GetOutline(1).Bounds);
    }

    private static void GivesUpEndlessPostScriptFonts()
    {
        // 65,535 fonts, every other one of them 60,000 bytes long and all in the same place: full of zeros,
        // or of the digits of a single number.
        static byte[] Overlapping(params byte[] start) =>
            [0xFF, 0xFF, 2, .. Enumerable.Repeat<byte[]>([0, 1, 0xEA, 0x60], 0x8000).SelectMany(static offsets => offsets), .. start, .. Enumerable.Repeat((byte)0x8B, 60_000 - start.Length)];

        // 65,535 fonts with 65,535 subroutines each, whose offsets have no bytes.
        byte[] ManyLists(int at) => [0xFF, 0xFF, 1, .. Enumerable.Repeat<byte[]>([1, 12], 0x8000).SelectMany(static offsets => offsets), 29, .. Int(4), 29, .. Int(at + 3 + 0x10000 + 11), 18, 28, 0, 4, 19, 0xFF, 0xFF, 0];

        foreach (Func<int, byte[]> fonts in new Func<int, byte[]>[] { _ => Overlapping(), _ => Overlapping(30), ManyLists })
        {
            TrueTypeFont font = TrueTypeFont.Load(PostScriptOfFonts([[14], SquareCharString], [0, 0, 0], fonts)) ?? throw new AssertException("No font.");
            AssertEx.FinishesWithin(TimeSpan.FromSeconds(5), "Reading the lists", () => AssertEx.IsFalse(font.HasOutlines));
        }
    }

    private static void UnpacksWebFonts()
    {
        byte[] font = SquareGlyphFont.Build(advance: 700, family: "Broiler Web", more: ("test", new byte[5000]));
        byte[] packed = Woff(font);
        AssertEx.IsTrue(packed.Length < font.Length, "Some of it is packed.");

        TrueTypeFont unpacked = TrueTypeFont.Load(packed) ?? throw new AssertException("No font.");
        AssertEx.AreEqual(700, unpacked.GetAdvanceWidth(unpacked.GetGlyphIndex('X')));
        AssertEx.AreEqual(SquareBox, unpacked.GetOutline(unpacked.GetGlyphIndex('X')).Bounds);
    }

    private static void RefusesHugeWebFonts()
    {
        // A table that says it unpacks to 2 GB.
        byte[] claim = Woff(SquareGlyphFont.Build());
        Int(0x7FFFFFF0).CopyTo(claim, 44 + 12);

        // A thousand that really unpack to 4 MB each, all from the same 4 KB.
        byte[] bomb = Woff(SquareGlyphFont.Build(more: ("zero", new byte[4 << 20])));
        int record = 44 + (20 * ((bomb[12] << 8) + bomb[13] - 1));
        byte[] directory = [.. Enumerable.Repeat(bomb[record..(record + 20)], 1000).SelectMany(static table => table)];
        int moved = 44 + directory.Length;
        int at = (bomb[record + 6] << 8) | bomb[record + 7];
        for (int i = 0; i < directory.Length; i += 20)
            Int(moved).CopyTo(directory, i + 4);
        bomb = [.. bomb[..12], 1000 >> 8, 1000 & 0xFF, .. bomb[14..44], .. directory, .. bomb[at..]];

        foreach (byte[] font in new[] { claim, bomb })
            AssertEx.FinishesWithin(TimeSpan.FromSeconds(10), "Unpacking", () => AssertEx.IsTrue(WoffDecoder.Decode(font) is null));
    }

    private static void ReadsNothingOutsideTheFile()
    {
        byte[] data = [1, 2, 3, 4, 5];
        AssertEx.AreEqual(0x0405, FontBinaryReader.ReadU16(data, 3));
        AssertEx.AreEqual(0x02030405u, FontBinaryReader.ReadU32(data, 1));
        foreach (int offset in new[] { 4, 5, int.MaxValue - 2, int.MaxValue - 1, int.MaxValue, -1, int.MinValue })
        {
            AssertEx.AreEqual(0, FontBinaryReader.ReadU16(data, offset), $"{offset}");
            AssertEx.AreEqual(0u, FontBinaryReader.ReadU32(data, offset), $"{offset}");
        }

        // The table that says whether a font may be embedded, at the end of 4 GB: that is not known then.
        byte[] font = SquareGlyphFont.Build(more: ("OS/2", new byte[10]));
        AssertEx.IsFalse(TrueTypeFont.Load(font)!.EmbeddingRights == BFontEmbeddingRights.Unknown);
        Int(-6).CopyTo(font, 12 + 8);
        AssertEx.IsTrue(TrueTypeFont.Load(font)!.EmbeddingRights == BFontEmbeddingRights.Unknown);
    }
}
