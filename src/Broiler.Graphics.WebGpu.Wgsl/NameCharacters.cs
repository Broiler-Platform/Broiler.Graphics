using System;
using System.Text;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Which characters a name can have. This goes by the version of Unicode that WGSL names, whichever .NET has.</summary>
internal static partial class NameCharacters
{
    /// <summary>The length of the word that a text begins with, or 0 if it begins with something else. An underscore alone is no word.</summary>
    public static int MeasureWord(ReadOnlySpan<char> text)
    {
        if (text.StartsWith('_'))
        {
            int rest = MeasureRest(text[1..]);
            return rest > 0 ? 1 + rest : 0;
        }

        Rune.DecodeFromUtf16(text, out Rune first, out int length);
        return Includes(First, first) ? length + MeasureRest(text[length..]) : 0;
    }

    /// <summary>How long a text goes on with characters that a name can have behind its first one.</summary>
    public static int MeasureRest(ReadOnlySpan<char> text)
    {
        int length = 0;
        while (length < text.Length)
        {
            char character = text[length];
            if (char.IsAsciiLetterOrDigit(character) || character == '_')
            {
                length++;
                continue;
            }

            if (char.IsAscii(character))
                break;
            Rune.DecodeFromUtf16(text[length..], out Rune rune, out int size);
            if (!Includes(Others, rune))
                break;
            length += size;
        }

        return length;
    }

    private static bool Includes(ReadOnlySpan<int> table, Rune character)
    {
        int index = table.BinarySearch(character.Value);
        // If it is not one of the borders itself, the last one before it counts.
        return ((index >= 0 ? index : ~index - 1) & 1) == 0;
    }
}
