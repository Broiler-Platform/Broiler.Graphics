using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Broiler.Graphics.Tests;

/// <summary>
/// Coverage for the installed-font list a font picker is built from.
/// </summary>
/// <remarks>
/// The host's own font set cannot be asserted against — a CI container and a developer's box have
/// different fonts, and asserting "at least one" would pass on a machine whose scan silently
/// returned garbage. So the file reader is driven with fonts synthesized here, where the expected
/// name is known exactly, and the registration surface is tested against a stub enumerator.
/// </remarks>
internal static class SystemFontTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("Font name table yields the family and its face", ReadsFamilyAndSubfamily));
        tests.Add(("An English Windows name beats the other records", PrefersEnglishWindowsName));
        tests.Add(("A collection yields every font it holds", ReadsCollection));
        tests.Add(("A file that is not a font yields no names", RejectsNonFont));
        tests.Add(("Registered enumerator replaces the directory scan", EnumeratorWins));
        tests.Add(("Family list is sorted, deduplicated and blank-free", NormalizesFamilies));
        tests.Add(("An enumerator that throws yields an empty list", SwallowsEnumeratorFailure));
        tests.Add(("UseIfUnset yields to an enumerator already registered", UseIfUnsetYields));
        tests.Add(("A family in a collection is measured and drawn in its own face", FamilyInCollectionUsesItsFace));
        tests.Add(("A collection known by another name still answers with the style asked for", AliasedCollectionKeepsTheStyle));
        tests.Add(("A new font file resolver replaces the faces of the one before", NewResolverTakesEffect));
        tests.Add(("Registering the same resolver again keeps the faces it has loaded", SameResolverKeepsItsFaces));
        tests.Add(("Styles and families that come from one file share it", FontFilesAreLoadedOnce));
        tests.Add(("Threads that ask for a font at the same time get the same one", ThreadsShareFontFiles));
        tests.Add(("A font file that cannot be drawn is looked at once", UnusableFontFilesAreLookedAtOnce));
    }

    private static void ReadsFamilyAndSubfamily()
    {
        using TempFont font = TempFont.Write(BuildFont(
            (Platform: 3, Encoding: 1, Language: 0x0409, NameId: 1, Value: "Broiler Sans"),
            (3, 1, 0x0409, 2, "Bold Italic")));

        FontNameTable.FaceName[] faces = FontNameTable.Read(font.Path);

        AssertEx.AreEqual(1, faces.Length);
        AssertEx.AreEqual("Broiler Sans", faces[0].Family);
        AssertEx.AreEqual("Bold Italic", faces[0].Subfamily);
    }

    /// <summary>
    /// Records are in no useful order, so the reader scores them. A font whose first record is a
    /// Japanese name must still be listed under the name this platform shows.
    /// </summary>
    private static void PrefersEnglishWindowsName()
    {
        using TempFont font = TempFont.Write(BuildFont(
            (Platform: 3, Encoding: 1, Language: 0x0411, NameId: 1, Value: "ブロイラー"),
            (1, 0, 0, 1, "Broiler Mac"),
            (3, 1, 0x0409, 1, "Broiler Sans")));

        FontNameTable.FaceName[] faces = FontNameTable.Read(font.Path);

        AssertEx.AreEqual(1, faces.Length);
        AssertEx.AreEqual("Broiler Sans", faces[0].Family);
    }

    private static void ReadsCollection()
    {
        using TempFont font = TempFont.Write(BuildCollection(
            [(3, 1, 0x0409, 1, "Broiler Sans"), (3, 1, 0x0409, 2, "Regular")],
            [(3, 1, 0x0409, 1, "Broiler Serif"), (3, 1, 0x0409, 2, "Bold")]));

        FontNameTable.FaceName[] faces = FontNameTable.Read(font.Path);

        AssertEx.AreEqual(2, faces.Length);
        AssertEx.AreEqual("Broiler Sans", faces[0].Family);
        AssertEx.AreEqual("Broiler Serif", faces[1].Family);
        AssertEx.AreEqual("Bold", faces[1].Subfamily);
    }

    private static void RejectsNonFont()
    {
        using TempFont font = TempFont.Write(Encoding.ASCII.GetBytes("This is not a font, it only ends in .ttf."));

        AssertEx.AreEqual(0, FontNameTable.Read(font.Path).Length);
    }

    private static void EnumeratorWins()
    {
        using SystemFontRegistration registration = SystemFontRegistration.Of(() => ["Zeta", "Alpha"]);

        IReadOnlyList<string> families = BSystemFonts.GetFamilies();

        AssertEx.IsTrue(BSystemFonts.HasEnumerator, "an enumerator was registered");
        AssertEx.AreEqual(2, families.Count);
        AssertEx.AreEqual("Alpha", families[0]);
        AssertEx.AreEqual("Zeta", families[1]);
    }

    private static void NormalizesFamilies()
    {
        using SystemFontRegistration registration = SystemFontRegistration.Of(
            () => ["  Beta  ", "alpha", "", "  ", "Alpha", "Beta"]);

        IReadOnlyList<string> families = BSystemFonts.GetFamilies();

        AssertEx.AreEqual(2, families.Count);
        AssertEx.AreEqual("alpha", families[0]);
        AssertEx.AreEqual("Beta", families[1]);
    }

    private static void SwallowsEnumeratorFailure()
    {
        using SystemFontRegistration registration =
            SystemFontRegistration.Of(() => throw new InvalidOperationException("no font service"));

        AssertEx.AreEqual(0, BSystemFonts.GetFamilies().Count);
    }

    private static void UseIfUnsetYields()
    {
        using SystemFontRegistration registration = SystemFontRegistration.Of(() => ["Alpha"]);

        bool took = BSystemFonts.UseIfUnset(() => ["Beta"]);

        AssertEx.IsTrue(!took, "the second enumerator was refused");
        AssertEx.AreEqual("Alpha", BSystemFonts.GetFamilies()[0]);
    }

    // ── Font files behind a resolver ─────────────────────────────────────────

    /// <summary>
    /// A resolver names a file and no more, and a host may keep several families in one: MS Gothic
    /// and MS PGothic, which is not monospaced, are both in <c>msgothic.ttc</c>. Whichever was asked
    /// for, the first face in the file used to be drawn.
    /// </summary>
    private static void FamilyInCollectionUsesItsFace()
    {
        using TempFont file = TempFont.Write(SquareGlyphFont.BuildCollection(
            (1000, "Broiler Sans", "Regular"),
            (1100, "Broiler Sans", "Bold"),
            (600, "Broiler Mono", "Regular"),
            (700, "Broiler Mono", "Bold Oblique")));
        using FontFileRegistration registration = FontFileRegistration.Of(file.Path);

        AssertEx.AreEqual(1000.0, Advance("Broiler Sans"));
        AssertEx.AreEqual(1100.0, Advance("Broiler Sans", BFontWeight.Bold));
        AssertEx.AreEqual(600.0, Advance("Broiler Mono"));
        AssertEx.AreEqual(600.0, Advance("broiler mono "), "Family names are matched as the font list matches them.");
        AssertEx.AreEqual(700.0, Advance("Broiler Mono", BFontWeight.Bold, BFontSlant.Italic));
        AssertEx.AreEqual(600.0, Advance("Broiler Mono", BFontWeight.Bold), "Without a bold face, the regular one is next.");

        // Drawn as it was measured: the second square starts where the first one's advance ends.
        var list = new BRenderList();
        list.DrawText(new BTextRun("XX", new BFontStyle("Broiler Mono", 10), BColor.Black), new BPoint(0, 0));
        using var renderer = new BImageRenderer();
        using BBitmap bitmap = renderer.RenderToImage(list, BSurfaceDescriptor.Default(new BSize(24, 10)), new BFrameContext(BColor.White));
        AssertEx.AreEqual(BColor.Black, bitmap.GetPixel(15, 5));
        AssertEx.AreEqual(BColor.White, bitmap.GetPixel(16, 5));
    }

    /// <summary>
    /// A host may send a family it does not have ("sans-serif") to a file that has never heard of
    /// it. The file's own family then stands in, in the style that was asked for.
    /// </summary>
    private static void AliasedCollectionKeepsTheStyle()
    {
        using TempFont file = TempFont.Write(SquareGlyphFont.BuildCollection(
            (1000, "Broiler Sans", "Regular"), (600, "Broiler Mono", "Bold"), (1100, "Broiler Sans", "Bold")));
        using FontFileRegistration registration = FontFileRegistration.Of(file.Path);

        AssertEx.AreEqual(1000.0, Advance("sans-serif"));
        AssertEx.AreEqual(1100.0, Advance("sans-serif", BFontWeight.Bold));
    }

    private static void NewResolverTakesEffect()
    {
        using TempFont first = TempFont.Write(SquareGlyphFont.Build(advance: 900));
        using TempFont second = TempFont.Write(SquareGlyphFont.Build(advance: 500));

        using (FontFileRegistration.Of(first.Path))
            AssertEx.AreEqual(900.0, Advance("Broiler Swap"));

        using (FontFileRegistration.Of(second.Path))
            AssertEx.AreEqual(500.0, Advance("Broiler Swap"));

        // Replaced outright, as BSystemFontFiles.Use promises, and not only after a Clear.
        using (FontFileRegistration.Of(second.Path))
        {
            BSystemFontFiles.Use((string? family, bool bold, bool italic, out string path) => (path = first.Path).Length > 0);
            AssertEx.AreEqual(900.0, Advance("Broiler Swap"));
        }
    }

    private static void SameResolverKeepsItsFaces()
    {
        using TempFont file = TempFont.Write(SquareGlyphFont.Build());
        BFontFileResolver resolver = (string? family, bool bold, bool italic, out string path) => (path = file.Path).Length > 0;
        using FontFileRegistration registration = FontFileRegistration.Of(resolver);
        FallbackSystemFont? loaded = FallbackSystemFont.For("Broiler Sans", false, false);
        BSystemFontFiles.Use(resolver);

        AssertEx.IsTrue(loaded is not null && ReferenceEquals(loaded, FallbackSystemFont.For("Broiler Sans", false, false)));
    }

    /// <summary>
    /// A family rarely has a file for each style, and a collection holds several families. The file
    /// used to be loaded for each of them, which made 190 MB of a Chinese font of 16 MB.
    /// </summary>
    private static void FontFilesAreLoadedOnce()
    {
        using TempFont file = TempFont.Write(SquareGlyphFont.BuildCollection(
            (1000, "Broiler Sans", "Regular"), (1100, "Broiler Sans", "Bold"), (600, "Broiler Mono", "Regular")));
        using FontFileRegistration registration = FontFileRegistration.Of(file.Path);

        FallbackSystemFont? regular = FallbackSystemFont.For("Broiler Sans", bold: false, italic: false);
        AssertEx.IsTrue(regular is not null && ReferenceEquals(regular, FallbackSystemFont.For("Broiler Sans", bold: false, italic: true)),
            "Without an italic face, italic text is drawn in the regular one, not in a copy of it.");
        AssertEx.IsTrue(ReferenceEquals(regular, FallbackSystemFont.For("broiler sans ", bold: false, italic: false)), "However the family is spelled.");

        // The faces that are asked for later come from what was read then, not from the file as it is now.
        File.WriteAllBytes(file.Path, SquareGlyphFont.BuildCollection(
            (1, "Broiler Sans", "Regular"), (2, "Broiler Sans", "Bold"), (3, "Broiler Mono", "Regular")));
        AssertEx.AreEqual(1100.0, Advance("Broiler Sans", BFontWeight.Bold));
        AssertEx.AreEqual(600.0, Advance("Broiler Mono"));
        AssertEx.AreEqual(600.0, Advance("Broiler Mono", BFontWeight.Bold, BFontSlant.Italic));
    }

    private static void ThreadsShareFontFiles()
    {
        using TempFont file = TempFont.Write(SquareGlyphFont.Build());
        for (int round = 0; round < 20; round++)
        {
            // Another registration, so that the font is new to all threads.
            using FontFileRegistration registration = FontFileRegistration.Of(file.Path);
            var faces = new FallbackSystemFont?[64];
            Parallel.For(0, faces.Length, i => faces[i] = FallbackSystemFont.For($"Broiler {i}", bold: i % 2 == 0, italic: i % 3 == 0));
            AssertEx.AreEqual(1, faces.Distinct().Count());
        }
    }

    /// <summary>An emoji font has pictures and no outlines, and can be 10 MB. It used to be read for each style.</summary>
    private static void UnusableFontFilesAreLookedAtOnce()
    {
        byte[] font = SquareGlyphFont.Build();
        font.AsSpan(12, font.Length - 12).Replace((byte)'g', (byte)'x'); // No glyf table, so nothing to draw.
        using TempFont file = TempFont.Write(font);
        int asked = 0;
        using FontFileRegistration registration = FontFileRegistration.Of((string? family, bool bold, bool italic, out string path) => { asked++; path = file.Path; return true; });

        FallbackSystemFont? found = FallbackSystemFont.For("Broiler Pictures", bold: false, italic: false);
        File.WriteAllBytes(file.Path, SquareGlyphFont.Build());
        AssertEx.IsTrue(ReferenceEquals(FallbackSystemFont.Shared, found), "The host's own font stands in.");
        AssertEx.IsTrue(ReferenceEquals(found, FallbackSystemFont.For("Broiler Pictures", bold: false, italic: true)), "The file is not read for another style.");
        AssertEx.AreEqual(2, asked, "One question for each style.");
    }

    /// <summary>The advance of the square glyph, in thousandths of an em.</summary>
    private static double Advance(string family, BFontWeight weight = BFontWeight.Normal, BFontSlant slant = BFontSlant.Normal) =>
        BTextMeasurer.MeasureAdvance("X", new BFontStyle(family, 1000, weight, slant));

    /// <summary>Has every family resolve to one file, until disposed. The registration is process-wide.</summary>
    private sealed class FontFileRegistration : IDisposable
    {
        internal static FontFileRegistration Of(string file) =>
            Of((string? family, bool bold, bool italic, out string path) => (path = file).Length > 0);

        internal static FontFileRegistration Of(BFontFileResolver resolver)
        {
            BSystemFontFiles.Use(resolver);
            return new FontFileRegistration();
        }

        public void Dispose() => BSystemFontFiles.Clear();
    }

    private static byte[] BuildFont(params (int Platform, int Encoding, int Language, int NameId, string Value)[] records) =>
        BuildFont(0, records);

    /// <summary>
    /// A minimal sfnt carrying nothing but a <c>name</c> table. Every other table is optional as
    /// far as this reader is concerned, and leaving them out keeps the expected bytes readable.
    /// </summary>
    /// <remarks>
    /// A table directory entry holds an offset from the start of the <i>file</i>, not from the
    /// start of the font — which only shows once a font sits inside a collection, and is exactly
    /// what <paramref name="baseOffset"/> accounts for.
    /// </remarks>
    private static byte[] BuildFont(int baseOffset, (int Platform, int Encoding, int Language, int NameId, string Value)[] records)
    {
        var strings = new List<byte[]>();
        foreach ((int platform, int encoding, _, _, string value) in records)
        {
            strings.Add(platform == 1 && encoding == 0
                ? Encoding.Latin1.GetBytes(value)
                : Encoding.BigEndianUnicode.GetBytes(value));
        }

        int storageOffset = 6 + (records.Length * 12);
        var name = new List<byte>();
        WriteUInt16(name, 0);
        WriteUInt16(name, records.Length);
        WriteUInt16(name, storageOffset);

        int running = 0;
        for (int index = 0; index < records.Length; index++)
        {
            (int platform, int encoding, int language, int nameId, _) = records[index];
            WriteUInt16(name, platform);
            WriteUInt16(name, encoding);
            WriteUInt16(name, language);
            WriteUInt16(name, nameId);
            WriteUInt16(name, strings[index].Length);
            WriteUInt16(name, running);
            running += strings[index].Length;
        }

        foreach (byte[] value in strings)
            name.AddRange(value);

        var font = new List<byte>();
        WriteUInt32(font, 0x00010000);
        WriteUInt16(font, 1);   // table count
        WriteUInt16(font, 16);  // search range
        WriteUInt16(font, 0);   // entry selector
        WriteUInt16(font, 0);   // range shift
        WriteUInt32(font, 0x6E616D65);
        WriteUInt32(font, 0);   // checksum, unread
        WriteUInt32(font, (uint)(baseOffset + 28));  // the name table follows the 16-byte directory entry
        WriteUInt32(font, (uint)name.Count);
        font.AddRange(name);
        return [.. font];
    }

    private static byte[] BuildCollection(params (int Platform, int Encoding, int Language, int NameId, string Value)[][] fonts)
    {
        // Two passes: the fonts' lengths decide where each one starts, and where it starts decides
        // the offsets written inside it.
        int offset = 12 + (fonts.Length * 4);
        var offsets = new int[fonts.Length];
        for (int index = 0; index < fonts.Length; index++)
        {
            offsets[index] = offset;
            offset += BuildFont(0, fonts[index]).Length;
        }

        var collection = new List<byte>();
        WriteUInt32(collection, 0x74746366);   // 'ttcf'
        WriteUInt32(collection, 0x00010000);
        WriteUInt32(collection, (uint)fonts.Length);
        foreach (int fontOffset in offsets)
            WriteUInt32(collection, (uint)fontOffset);

        for (int index = 0; index < fonts.Length; index++)
            collection.AddRange(BuildFont(offsets[index], fonts[index]));

        return [.. collection];
    }

    private static void WriteUInt16(List<byte> target, int value)
    {
        target.Add((byte)(value >> 8));
        target.Add((byte)value);
    }

    private static void WriteUInt32(List<byte> target, uint value)
    {
        target.Add((byte)(value >> 24));
        target.Add((byte)(value >> 16));
        target.Add((byte)(value >> 8));
        target.Add((byte)value);
    }

    /// <summary>A font file that deletes itself, so a failing assertion leaves no litter behind.</summary>
    internal sealed class TempFont : IDisposable
    {
        private TempFont(string path) => Path = path;

        internal string Path { get; }

        internal static TempFont Write(byte[] bytes)
        {
            string path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "broiler-font-" + Guid.NewGuid().ToString("N") + ".ttf");
            File.WriteAllBytes(path, bytes);
            return new TempFont(path);
        }

        public void Dispose()
        {
            try
            {
                File.Delete(Path);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Registers an enumerator for one test and clears it afterwards. The registration is
    /// process-wide, so a test that left one installed would decide the next test's answer.
    /// </summary>
    private sealed class SystemFontRegistration : IDisposable
    {
        private SystemFontRegistration()
        {
        }

        internal static SystemFontRegistration Of(BFontFamilyEnumerator enumerator)
        {
            BSystemFonts.Use(enumerator);
            return new SystemFontRegistration();
        }

        public void Dispose() => BSystemFonts.Clear();
    }
}
