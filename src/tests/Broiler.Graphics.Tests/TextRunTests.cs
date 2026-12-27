using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.Tests.FontKit;

namespace Broiler.Graphics.Tests;

/// <summary>
/// How a run of text is walked, for measuring as for drawing. The fonts are made of boxes, whose width and height
/// tell which character is where.
/// </summary>
internal static class TextRunTests
{
    internal const string Beh = "\u0628";

    /// <summary>A character for private use, for which no other font can stand in.</summary>
    internal const string Private = "\uE001";

    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("A character beyond U+FFFF is one character", PairsAreOneCharacter));
        tests.Add(("Marks, joiners and variation selectors take no space", TakesNoSpace));
        tests.Add(("An accent and its letter are one character where the font has it", ComposesAccents));
        tests.Add(("What no font has is a question mark", QuestionMarkIfNoFontHasIt));
        tests.Add(("A character that no font has does not disturb right-to-left text", ShapesAroundQuestionMarks));
    }

    private static void PairsAreOneCharacter()
    {
        using var font = new TextFont(Boxes("Text", [('a', 500, 400), (0x2070E, 700, 600), (0xFFFD, 300, 200)]));

        AssertEx.AreEqual(70.0, Advance("\U0002070E"));
        AssertEx.AreEqual("0+60x60 70+40x40", Draw("\U0002070Ea"));
        AssertEx.AreEqual(62.0, Advance("\U000F0000"), "One question mark, not two.");
        AssertEx.AreEqual("0+20x20 30+40x40 80+20x20", Draw("\uD83Da\uDE80"), "Half a pair is what the font has for unknown characters.");
    }

    /// <summary>
    /// Marks used to move the pen by 0.62 em. That tore decomposed accents and Thai vowels off the letters behind
    /// them, in fonts that have all of these characters.
    /// </summary>
    private static void TakesNoSpace()
    {
        using var font = new TextFont(Boxes("Text", [('e', 500, 400), (0x301, 0, 0), (0x200B, 700, 700), ('\r', 700, 700)]));

        AssertEx.AreEqual(100.0, Advance("e\u0301e"));
        AssertEx.AreEqual("0+40x40 50+40x40", Draw("e\u0301e"));
        AssertEx.AreEqual(100.0, Advance("e\r\ne"));
        AssertEx.AreEqual(100.0, Face("e").MeasureAdvance("e\r\ne", 100));
        AssertEx.AreEqual("0+40x40 50+40x40", Draw("e\r\ne", Face("e")));
        foreach (string invisible in new[] { "\u200B", "\u200D", "\u200E", "\u2060", "\uFE0F", "\uFEFF", "\U000E0101" })
        {
            AssertEx.AreEqual(100.0, Advance($"e{invisible}e"), $"U+{char.ConvertToUtf32(invisible, 0):X4}");
            AssertEx.AreEqual("0+40x40 50+40x40", Draw($"e{invisible}e"));
            AssertEx.AreEqual(100.0, Face("e").MeasureAdvance($"e{invisible}e", 100));
        }
    }

    /// <summary>
    /// The accent alone was drawn behind the letter: many fonts leave it to whoever draws the text to find the character
    /// that is both.
    /// </summary>
    private static void ComposesAccents()
    {
        using var font = new TextFont(Boxes("Text", [
            ('a', 500, 300), ('e', 500, 400), ('x', 500, 200), (0xE2, 600, 600), (0xE9, 600, 500), (0x301, 200, 100), (0x302, 200, 100), (0x1EA5, 700, 700)]));

        AssertEx.AreEqual("0+50x50 60+40x40", Draw("e\u0301e"));
        AssertEx.AreEqual(110.0, Advance("e\u0301e"));
        AssertEx.AreEqual("0+60x70", Draw("a\u0302\u0301"));

        // The font or Unicode has no such character, or there is no letter.
        AssertEx.AreEqual("0+40x40 50+10x10", Draw("e\u0302"));
        AssertEx.AreEqual("0+40x20 50+10x10", Draw("x\u0301"));
        AssertEx.AreEqual("0+10x10 20+40x40", Draw("\u0301e"));
    }

    private static void QuestionMarkIfNoFontHasIt()
    {
        using var font = new TextFont(Boxes("Text", [('a', 500, 400)]));

        foreach (string missing in new[] { Private, "\u0007" })
        {
            AssertEx.AreEqual(162.0, Advance($"a{missing}a"));
            AssertQuestionMark($"a{missing}a", left: 50);
        }
    }

    private static void AssertQuestionMark(string text, int left)
    {
        // Five by seven cells, 0.54 em wide and one em high.
        string[] expected = ["#####", "#   #", "   # ", "  #  ", " #   ", "     ", "  #  "];
        using BBitmap bitmap = Render(text);
        for (int row = 0; row < 7; row++)
        {
            string drawn = string.Concat(Enumerable.Range(0, 5).Select(cell => bitmap.GetPixel((int)(left + ((cell + 0.5) * 10.8)), (int)((row + 0.5) * 100 / 7)) == BColor.Black ? '#' : ' '));
            AssertEx.IsTrue(drawn == expected[row], $"Row {row} is '{drawn}' instead of '{expected[row]}'.");
        }
    }

    /// <summary>One emoji, which a machine without a fitting font cannot draw, used to break up the whole sentence.</summary>
    private static void ShapesAroundQuestionMarks()
    {
        using var font = new TextFont(Arabic());

        string text = $"{Private}{Beh}{Beh}";
        AssertEx.AreEqual(130.0 + 62, Advance(text));
        AssertEx.IsTrue(Draw(text).StartsWith("0+60x70 70+50x60 ", StringComparison.Ordinal), $"Two letters that are joined, but was {Draw(text)}.");
        AssertQuestionMark(text, left: 130);
    }

    /// <summary>A font with one Arabic letter: 0.8 em wide and high on its own, 0.6 where it begins a word and 0.7 where it ends one.</summary>
    internal static byte[] Arabic() => Boxes("Arabic", [(Beh[0], 800, 800), (-1, 600, 600), (-1, 700, 700)], more: ("GSUB", Layout(
        ("init", Lookup(1, Table(1, Glyphs(1), 1))),
        ("fina", Lookup(1, Table(1, Glyphs(1), 2))))));

    internal static BFontFace Face(string characters) =>
        BFontFace.Load(Boxes("Web", characters.Select(static character => ((int)character, 500, 400)))) ?? throw new AssertException("No font.");

    /// <summary>The advance of a text 100 pixels in size.</summary>
    internal static double Advance(string text) => BTextMeasurer.MeasureAdvance(text, new BFontStyle("Text", 100));

    /// <summary>The boxes a text 100 pixels in size is drawn as, each as "left+width x height".</summary>
    internal static string Draw(string text, BFontFace? face = null)
    {
        using BBitmap bitmap = Render(text, face);
        var boxes = new List<string>();
        int left = 0;
        for (int x = 1; x <= bitmap.Width; x++)
        {
            int height = Height(x - 1);
            if (x < bitmap.Width && Height(x) == height)
                continue;

            if (height > 0)
                boxes.Add($"{left}+{x - left}x{height}");
            left = x;
        }

        return string.Join(' ', boxes);

        int Height(int x) => Enumerable.Range(0, 80).Count(y => bitmap.GetPixel(x, y) == BColor.Black);
    }

    internal static BBitmap Render(string text, BFontFace? face = null)
    {
        var list = new BRenderList();
        list.DrawText(new BTextRun(text, new BFontStyle("Text", 100) { Face = face }, BColor.Black) { Baseline = 80 }, new BPoint(0, 0));
        using var renderer = new BImageRenderer();
        return renderer.RenderToImage(list, BSurfaceDescriptor.Default(new BSize(400, 100)), new BFrameContext(BColor.White));
    }

    /// <summary>Draws all families in one font, until disposed.</summary>
    private sealed class TextFont : IDisposable
    {
        private readonly SystemFontTests.TempFont _file;

        public TextFont(byte[] font)
        {
            _file = SystemFontTests.TempFont.Write(font);
            BSystemFontFiles.Use((string? family, bool bold, bool italic, out string path) => (path = _file.Path).Length > 0);
        }

        public void Dispose()
        {
            BSystemFontFiles.Clear();
            _file.Dispose();
        }
    }
}
