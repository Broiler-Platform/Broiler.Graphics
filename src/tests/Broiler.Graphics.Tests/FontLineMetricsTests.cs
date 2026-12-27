using Broiler.Graphics.Text;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.Tests;

/// <summary>
/// What a font says about the height of its lines, which it can say three times: in <c>hhea</c>, and twice in <c>OS/2</c>.
/// The numbers are those of real fonts, and which ones browsers go by was measured in Chromium on Windows.
/// </summary>
internal static class FontLineMetricsTests
{
    internal static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("Line metrics are those of hhea", static () =>
        {
            // Arial, whose tables say the same.
            TrueTypeFont font = Font((1854, -434, 67), (1491, -431, 307), (1854, 434));
            AssertEx.AreEqual(new BFontLineMetrics(1854, 434, 67), font.GetLineMetrics());
            AssertEx.AreEqual(new BFontLineMetrics(1854, 434, 67), font.GetLineMetrics(installedOnWindows: true));
        }));
        tests.Add(("Line metrics of a font that Windows has are its own", static () =>
        {
            // Calibri: the glyph area of Windows is larger, and leaves nothing of the gap.
            TrueTypeFont font = Font((1536, -512, 452), (1536, -512, 452), (1950, 550));
            AssertEx.AreEqual(new BFontLineMetrics(1536, 512, 452), font.GetLineMetrics());
            AssertEx.AreEqual(new BFontLineMetrics(1950, 550, 0), font.GetLineMetrics(installedOnWindows: true));
        }));
        tests.Add(("Line metrics are the typographic ones if the font wants that", static () =>
        {
            // Vazirmatn, with other numbers in hhea.
            TrueTypeFont font = Font((2000, -1000, 9), (2100, -1100, 0), (2200, 1300), useTypographic: true);
            AssertEx.AreEqual(new BFontLineMetrics(2100, 1100, 0), font.GetLineMetrics());
            AssertEx.AreEqual(new BFontLineMetrics(2100, 1100, 0), font.GetLineMetrics(installedOnWindows: true));
        }));
        tests.Add(("Line metrics come from OS/2 if hhea has none", static () =>
        {
            AssertEx.AreEqual(new BFontLineMetrics(1500, 500, 90), Font((0, 0, 0), (1500, -500, 90), (1900, 600)).GetLineMetrics());
            AssertEx.AreEqual(new BFontLineMetrics(1900, 600, 0), Font((0, 0, 0), (0, 0, 0), (1900, 600)).GetLineMetrics());
        }));
        tests.Add(("Line metrics do without OS/2, or with a damaged one", static () =>
        {
            foreach (byte[]? table in new[] { null, new byte[70] })
            {
                TrueTypeFont font = FontKit.Load(("hhea", Hhea(1854, -434, 67)), ("OS/2", table));
                AssertEx.AreEqual(new BFontLineMetrics(1854, 434, 67), font.GetLineMetrics(installedOnWindows: true));
            }
        }));
        tests.Add(("A line gap less than none is none", static () =>
            AssertEx.AreEqual(new BFontLineMetrics(1854, 434, 0), Font((1854, -434, -67), (1491, -431, -307), (1854, 434)).GetLineMetrics())));
    }

    private static TrueTypeFont Font((int Ascent, int Descent, int Gap) hhea, (int Ascent, int Descent, int Gap) typographic,
        (int Ascent, int Descent) windows, bool useTypographic = false)
    {
        int[] os2 = new int[48];
        os2[31] = useTypographic ? 0x80 : 0;
        (os2[34], os2[35], os2[36]) = typographic;
        (os2[37], os2[38]) = windows;
        return FontKit.Load(("hhea", Hhea(hhea.Ascent, hhea.Descent, hhea.Gap)), ("OS/2", FontKit.Bytes(os2)));
    }

    private static byte[] Hhea(int ascent, int descent, int gap) => FontKit.Bytes([1, 0, ascent, descent, gap, .. Enumerable.Repeat(0, 12), 1]);
}
