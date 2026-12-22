namespace Broiler.Graphics.Text;

/// <summary>Characters that leave no ink.</summary>
internal static class BlankCharacters
{
    /// <summary>
    /// Whether a character only says how others are drawn: joiners, directional marks, variation selectors. It takes
    /// no space either. A font's glyph for it, where there is one, is a visible placeholder.
    /// </summary>
    public static bool IsInvisible(int codepoint) => codepoint >= 0x034F && codepoint is
        0x034F or 0x061C or (>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E) or (>= 0x2060 and <= 0x206F) or
        (>= 0xFE00 and <= 0xFE0F) or 0xFEFF or (>= 0xE0000 and <= 0xE0FFF);

    public static bool IsLineBreak(int codepoint) => codepoint is '\r' or '\n';

    /// <summary>Whether a character is a space, or one of the others that are empty by nature: Braille without a dot, and what fills up a Korean syllable.</summary>
    public static bool IsSpace(int codepoint) =>
        (codepoint <= char.MaxValue && char.IsWhiteSpace((char)codepoint)) || codepoint is 0x115F or 0x1160 or 0x2800 or 0x3164 or 0xFFA0;
}
