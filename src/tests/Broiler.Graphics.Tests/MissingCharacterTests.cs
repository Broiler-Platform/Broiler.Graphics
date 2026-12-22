using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static Broiler.Graphics.Tests.FontKit;
using static Broiler.Graphics.Tests.TextRunTests;

namespace Broiler.Graphics.Tests;

/// <summary>
/// A character that the font of a text does not have is drawn in another installed font, and measured there.
/// </summary>
/// <remarks>
/// It used to be a question mark, whatever the machine had: Chinese text in DejaVu Sans came out as "??" next to
/// an installed Chinese font. The fonts here are made of boxes, whose width and height tell which one was used, and
/// none of the machine's own fonts is asked.
/// </remarks>
internal static class MissingCharacterTests
{
    private const char Middle = '\u4E2D';
    private const char Text = '\u6587';

    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("A character that the font lacks is drawn in an installed font that has it", DrawnInAnotherFont));
        tests.Add(("A run is as wide as its parts, wherever it is cut", WidthsAddUp));
        tests.Add(("Other fonts are looked at only for a missing character", LooksOnlyWhenNeeded));
        tests.Add(("The font that stands in for missing families is asked first", AsksTheDefaultFontFirst));
        tests.Add(("The font that is made for a script comes first", RanksFontsByScript));
        tests.Add(("Chinese characters are drawn as the reader's country writes them", PrefersTheReadersCountry));
        tests.Add(("Bold text goes on in a bold font", BoldStaysBold));
        tests.Add(("Fonts that have nothing to show are passed over", PassesOverEmptyGlyphs));
        tests.Add(("Right-to-left text is joined and ordered across fonts", ShapesAcrossFonts));
        tests.Add(("Ligatures and marks stay within their font", LigaturesStayWithinTheirFont));
        tests.Add(("A web font is completed by installed ones", CompletesCarriedFaces));
        tests.Add(("A host can keep missing characters missing", CanBeTurnedOff));
        tests.Add(("Threads find the same fonts, and load them once", ThreadsFindTheSameFonts));
    }

    private static void DrawnInAnotherFont()
    {
        // The other font counts in smaller units: there are 2000 of them to the em.
        using var fonts = new InstalledFonts(
            Boxes("Text", [('a', 500, 400), ('b', 600, 300)]),
            Boxes("Other", [(Middle, 1800, 1400), (0x20731, 1600, 1200)], unitsPerEm: 2000));

        AssertEx.AreEqual(90.0, Advance($"{Middle}"));
        AssertEx.AreEqual(200.0, Advance($"a{Middle}b"));
        AssertEx.AreEqual("0+40x40 50+80x70 140+50x30", Draw($"a{Middle}b"));
        AssertEx.AreEqual("0+70x60 80+40x40", Draw("\U00020731a"));
    }

    private static void WidthsAddUp()
    {
        using var fonts = new InstalledFonts(
            Boxes("Text", [.. Enumerable.Range('a', 26).Select(static c => (c, 400 + (c * 7 % 300), 400))]),
            Boxes("Chinese", [.. Enumerable.Range(0x4E00, 128).Select(static c => (c, 900 + (c % 90), 800))]),
            Boxes("Korean", [.. Enumerable.Range(0xAC00, 128).Select(static c => (c, 800 + (c % 90), 700))]));

        var random = new Random(5);
        for (int round = 0; round < 200; round++)
        {
            string text = string.Concat(Enumerable.Range(0, 12).Select(_ => (char)(random.Next(4) switch
            {
                0 => 0x4E00 + random.Next(128),
                1 => 0xAC00 + random.Next(128),
                2 => 0xE000 + random.Next(9),
                _ => 'a' + random.Next(26),
            })));
            int cut = random.Next(text.Length);
            AssertEx.IsTrue(Math.Abs(Advance(text) - Advance(text[..cut]) - Advance(text[cut..])) < 0.02, text);
        }
    }

    private static void LooksOnlyWhenNeeded()
    {
        using var file = SystemFontTests.TempFont.Write(Boxes("Text", [('a', 500, 400)]));
        int looked = 0;
        BSystemFontFiles.Use((string? family, bool bold, bool italic, out string path) => (path = file.Path).Length > 0, new InstalledFontCoverage(static _ => null, () =>
        {
            looked++;
            return new InstalledFontScan([]);
        }));
        try
        {
            Advance($"aaa\r\n\t\u200B\uFE0F{Private}");
            using BBitmap drawn = Render("aaa");
            AssertEx.AreEqual(0, looked);
            Advance($"{Middle}{Text}");
            Advance($"{Middle}{Text}");
            AssertEx.AreEqual(1, looked);
        }
        finally
        {
            BSystemFontFiles.Clear();
        }
    }

    private static void AsksTheDefaultFontFirst()
    {
        using var regular = SystemFontTests.TempFont.Write(Boxes("Default", [(Middle, 700, 500), (Text, 600, 300)]));
        using var bold = SystemFontTests.TempFont.Write(Boxes("Default", [(Middle, 750, 550)], bold: true));
        int looked = 0;
        var installed = new InstalledFontCoverage(isBold => FallbackSystemFont.Load(isBold ? bold.Path : regular.Path), () =>
        {
            looked++;
            return new InstalledFontScan([]);
        });

        AssertEx.AreEqual("700 600 750 600", string.Join(' ', Find(Middle, bold: false), Find(Text, bold: false), Find(Middle, bold: true), Find(Text, bold: true)));
        AssertEx.AreEqual(0, looked);
        AssertEx.AreEqual(null, Find('b', bold: false));
        AssertEx.AreEqual(1, looked);

        int? Find(int codepoint, bool bold) =>
            installed.Find(codepoint, bold, italic: false, static _ => null) is { } font ? font.GetAdvanceWidth(font.GetGlyphIndex(codepoint)) : null;
    }

    /// <summary>
    /// Many fonts have some characters of a script, and a few have a crude glyph for everything. The first font
    /// that has a character would mix words from several of them.
    /// </summary>
    private static void RanksFontsByScript()
    {
        IEnumerable<(int Character, int, int)> chinese = Characters(0x4E00, 128);
        using var fonts = new InstalledFonts(
            Boxes("Text", [('a', 500, 400)]),
            Boxes("A few", [.. Characters(0x4E2D, 1), .. Characters(0x0628, 1), .. Characters(0x3042, 1)]),
            Boxes("B Everything", [.. chinese, .. Characters(0x0600, 0x100), .. Characters(0x0B80, 0x80), .. Characters(0x3040, 0xC0)], claimed: (0x10000, 0x19FFF)),
            Boxes("C Japanese", [.. chinese.Where(static box => box.Character % 2 == 1), .. Characters(0x3040, 0xC0)]),
            Boxes("D Chinese", [.. chinese, .. Characters(0x3040, 0xC0)]),
            Boxes("D Mono Sans Chinese", [.. chinese]),
            Boxes("D Chinese Serif", [.. chinese]),
            Boxes("E Sans Chinese", [.. chinese]),
            Boxes("F Arabic", [.. Characters(0x0600, 0x80), .. Characters(0x0680, 0x20)]),
            Boxes("G Tamil", [.. Characters(0x0B80, 0x80).Where(static box => CharUnicodeInfo.GetUnicodeCategory(box.Character) != UnicodeCategory.OtherNotAssigned)]));

        AssertEx.AreEqual("E Sans Chinese, D Chinese, D Chinese Serif, D Mono Sans Chinese, B Everything, C Japanese, A few", fonts.Find(Middle));
        AssertEx.AreEqual("E Sans Chinese, D Chinese, D Chinese Serif, D Mono Sans Chinese, B Everything", fonts.Find('\u4E2E'));
        AssertEx.AreEqual("D Chinese, B Everything, C Japanese, A few", fonts.Find('\u3042'), "Kana go with Chinese characters.");
        AssertEx.AreEqual("F Arabic, B Everything, A few", fonts.Find(Beh[0]));
        AssertEx.AreEqual("F Arabic, B Everything", fonts.Find('\u0698'), "The letters of Persian go with the Arabic ones.");
        AssertEx.AreEqual("B Everything", fonts.Find('\u06D5'));
        AssertEx.AreEqual("G Tamil, B Everything", fonts.Find('\u0B85'), "It has all of the block that there is.");
        AssertEx.AreEqual("", fonts.Find('\u0E01'));
    }

    private static void PrefersTheReadersCountry()
    {
        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            foreach ((string language, string country) in new[] { ("ja-JP", "JP"), ("ko", "KR"), ("zh-CN", "SC"), ("zh-Hans", "SC"), ("zh-TW", "TC"), ("zh-Hant", "TC"), ("zh-HK", "HK"), ("zh-MO", "HK"), ("de-DE", "SC"), ("", "SC") })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                using var fonts = new InstalledFonts([Boxes("Text", [('a', 500, 400)]),
                    .. new[] { "Mono CJK JP", "CJK HK", "CJK JP", "CJK KR", "CJK SC", "CJK TC" }.Select(static name => Boxes($"Noto Sans {name}", Characters(0x4E00, 128)))]);
                AssertEx.AreEqual($"Noto Sans CJK {country}", fonts.Find(Middle).Split(", ")[0], language);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    private static void BoldStaysBold()
    {
        using var fonts = new InstalledFonts(
            Boxes("Text", [('a', 500, 400)], bold: true),
            Boxes("Other", [(Middle, 900, 800), (Text, 800, 700)]),
            Boxes("Other", [(Middle, 950, 600)], bold: true));

        AssertEx.AreEqual(95.0, Advance($"{Middle}"));
        AssertEx.AreEqual(80.0, Advance($"{Text}"), "The bold face does not have this one.");
        AssertEx.AreEqual("0+40x40 50+85x60 145+70x70", Draw($"a{Middle}{Text}"));
    }

    private static void PassesOverEmptyGlyphs()
    {
        using var fonts = new InstalledFonts(
            Boxes("Text", [('a', 500, 400)]),
            Boxes("A Blank", [(Middle, 700, 0), ('\u3000', 1000, 0)]),
            Boxes("B Pictures", [(Middle, 750, 600)], more: [("glyf", null), ("loca", null), ("CBDT", new byte[8])]),
            "not a font"u8.ToArray(),
            Boxes("C Damaged", [(Middle, 720, 600)])[..300],
            Boxes("D Real", [(Middle, 900, 800)]));

        AssertEx.AreEqual(90.0, Advance($"{Middle}"));
        AssertEx.AreEqual(100.0, Advance("\u3000"), "A space has nothing to show.");
        AssertEx.AreEqual("0+40x40 150+80x80", Draw($"a\u3000{Middle}"));
    }

    /// <summary>
    /// The spaces, digits and Latin letters come from the font of the text, and the Arabic ones from another. Without
    /// that font, the run used to be drawn letter by letter from left to right.
    /// </summary>
    private static void ShapesAcrossFonts()
    {
        using var fonts = new InstalledFonts(Boxes("Text", [('a', 500, 400), (' ', 250, 0), ('1', 300, 200)]), Arabic());

        AssertEx.AreEqual(80.0, Advance(Beh));
        AssertEx.AreEqual(130.0, Advance(Beh + Beh));
        AssertEx.AreEqual("0+60x70 70+50x60", Draw(Beh + Beh), "The first letter is on the right, in the form that begins a word.");
        AssertEx.AreEqual("0+40x40 75+60x70 145+50x60 230+20x20", Draw($"a {Beh}{Beh} 1"));
        AssertEx.AreEqual("0+20x20 55+60x70 125+50x60", Draw($"{Beh}{Beh} 1"));
        AssertEx.AreEqual("0+60x70 70+50x60", Draw($"{Beh}\r\n{Beh}"));
        AssertEx.AreEqual(130.0 + 62, Advance($"{Beh}{Beh}{Text}"), "Neither font has the last character.");
    }

    /// <summary>The numbers of glyphs mean something in their own font only.</summary>
    private static void LigaturesStayWithinTheirFont()
    {
        const string Lam = "\u0644", Alef = "\u0627", Mark = "\u064B";

        // In the font of the text, the space is glyph 1. The other font has a ligature of lam, alef and its own glyph 1.
        int[] ligatures = Table(1, Glyphs(2), 1, Table(2, new[] { 4, 3, 3, 1 }, new[] { 5, 2, 3 }));
        using (new InstalledFonts(
            Boxes("Text", [(' ', 250, 0)]),
            Boxes("Arabic", [(Beh[0], 800, 800), (Lam[0], 500, 500), (Alef[0], 400, 400), (-1, 1500, 100), (-1, 700, 700)], more: ("GSUB", Layout(("liga", Lookup(4, ligatures)))))))
        {
            AssertEx.AreEqual(95.0, Advance($"{Lam}{Alef} "));
            AssertEx.AreEqual("25+60x70", Draw($"{Lam}{Alef} "));
        }

        // Both fonts have a letter as glyph 1 and a mark as glyph 2, which goes half an em above the letter.
        (string, byte[]?)[] marks =
        [
            ("GDEF", Bytes(Table(1, 0, Table(1, 2, 1, 3)))),
            ("GPOS", Layout(("mark", Lookup(4, Table(1, Glyphs(2), Glyphs(1), 1, Table(1, 0, Table(1, 0, 0)), Table(1, Table(1, 200, 500))))))),
        ];
        using (new InstalledFonts(Boxes("Text", [('a', 700, 300), (Mark[0], 300, 100)], more: marks), Boxes("Arabic", [(Beh[0], 800, 300)])))
            AssertEx.AreEqual("0+70x30", Draw(Beh + Mark), "The mark is behind the letter of the other font.");
        using (new InstalledFonts(Boxes("Text", [('a', 700, 300)]), Boxes("Arabic", [(Beh[0], 800, 300), (Mark[0], 300, 100)], more: marks)))
            AssertEx.AreEqual("0+20x30 20+20x40 40+30x30", Draw(Beh + Mark), "Both are from the same font.");
    }

    private static void CompletesCarriedFaces()
    {
        using var fonts = new InstalledFonts(Boxes("Text", [('a', 500, 400)]), Boxes("Other", [(Middle, 900, 800)]));
        BFontFace face = Face("a");
        AssertEx.AreEqual(140.0, face.MeasureAdvance($"a{Middle}", 100));
        AssertEx.AreEqual("0+40x40 50+80x80", Draw($"a{Middle}", face));

        // For what no font has, a web font goes on leaving out a part of the line.
        AssertEx.AreEqual(125.0, face.MeasureAdvance($"a{Private}a", 100));
        AssertEx.AreEqual("0+40x40 75+40x40", Draw($"a{Private}a", face));
    }

    private static void CanBeTurnedOff()
    {
        using var fonts = new InstalledFonts(Boxes("Text", [('a', 500, 400)]), Boxes("Other", [(Middle, 900, 800)]));
        try
        {
            AssertEx.AreEqual(90.0, Advance($"{Middle}"));
            BSystemFontFiles.ReplaceMissingCharacters = false;
            AssertEx.AreEqual(62.0, Advance($"{Middle}"));
        }
        finally
        {
            BSystemFontFiles.ReplaceMissingCharacters = true;
        }

        AssertEx.AreEqual(90.0, Advance($"{Middle}"));
    }

    private static void ThreadsFindTheSameFonts()
    {
        for (int round = 0; round < 10; round++)
        {
            using var fonts = new InstalledFonts(Boxes("Text", [('a', 500, 400)]), Boxes("Other", Characters(0x4E00, 128)), Boxes("More", Characters(0xAC00, 128)));
            var found = new TrueTypeFont?[256];
            Parallel.For(0, found.Length, i => found[i] = BSystemFontFiles.GetReplacement((i % 2 == 0 ? 0x4E00 : 0xAC00) + (i / 2), bold: false, italic: false));
            AssertEx.IsTrue(found.All(static font => font is not null) && found.Distinct().Count() == 2);
            AssertEx.IsTrue(found.Contains(FallbackSystemFont.For(fonts.PathOf("Other"), bold: false, italic: false)?.Font), "Nor is a font loaded twice when a text asks for it by name.");
        }
    }

    /// <summary>Characters that follow each other, with the same box for all.</summary>
    private static IEnumerable<(int Character, int Advance, int Height)> Characters(int first, int count) =>
        Enumerable.Range(first, count).Select(static character => (character, 900, 800));

    /// <summary>Makes the first font the one of all text, and the others those that are installed, until disposed.</summary>
    private sealed class InstalledFonts : IDisposable
    {
        private readonly SystemFontTests.TempFont[] _files;
        private readonly InstalledFontCoverage _installed;
        private readonly Dictionary<string, string> _families;

        public InstalledFonts(params byte[][] fonts)
        {
            _files = [.. fonts.Select(SystemFontTests.TempFont.Write)];
            string text = _files[0].Path;
            _families = _files.Skip(1).ToDictionary(static file => file.Path, static file => FontNameTable.Read(file.Path) is [var name, ..] ? name.Family : "");
            _installed = new InstalledFontCoverage(static _ => null, () => new InstalledFontScan(_files.Skip(1).Select(static file => file.Path)));
            BSystemFontFiles.Use((string? family, bool bold, bool italic, out string path) => (path = File.Exists(family) ? family : text).Length > 0, _installed);
        }

        /// <summary>The file of a family, which also works as the name of a family.</summary>
        public string PathOf(string family) => _families.First(pair => pair.Value == family).Key;

        /// <summary>The families that have a character, in the order they are asked.</summary>
        public string Find(int codepoint)
        {
            var asked = new List<string>();
            _installed.Find(codepoint, bold: false, italic: false, face =>
            {
                asked.Add(_families[face.Path]);
                return null;
            });
            return string.Join(", ", asked);
        }

        public void Dispose()
        {
            BSystemFontFiles.Clear();
            foreach (SystemFontTests.TempFont file in _files)
                file.Dispose();
        }
    }
}
