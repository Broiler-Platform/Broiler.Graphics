#nullable disable
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.Text;

public static class UnicodeCodepointReader
{
    public const int ReplacementCodePoint = 0xFFFD;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ReadCodePoint(string text, int index, out int nextIndex)
    {
        char c = text[index];
        nextIndex = index + 1;
        return char.IsSurrogate(c) ? ReadPair(text, index, ref nextIndex) : c;
    }

    private static int ReadPair(string text, int index, ref int nextIndex)
    {
        if (nextIndex >= text.Length || !char.IsSurrogatePair(text[index], text[nextIndex]))
            return ReplacementCodePoint;

        return char.ConvertToUtf32(text[index], text[nextIndex++]);
    }
}
