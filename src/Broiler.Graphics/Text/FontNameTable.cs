using System;
using System.Collections.Generic;
using System.Text;
using static Broiler.Graphics.Text.FontBinaryReader;

namespace Broiler.Graphics.Text;

/// <summary>
/// Reads the family and face names out of a font file's <c>name</c> table.
/// </summary>
/// <remarks>
/// <para>
/// A font picker has to show the names the host would show, and those live inside the files —
/// <c>arialbd.ttf</c> is "Arial" in the "Bold" face, and a filename parser guesses that at best.
/// Guessing is what <c>Broiler.Documents.Cli</c>'s <c>--font-dir</c> scan does, and its own remarks
/// call it a heuristic; this reads the answer instead.
/// </para>
/// <para>
/// Only the header, the table directory and the <c>name</c> table are read. A
/// TrueType collection (<c>.ttc</c>) carries several fonts behind one header and every one of them
/// is read, because a collection is how a host usually ships a family's CJK faces.
/// </para>
/// </remarks>
internal static class FontNameTable
{
    /// <summary>The family name (name ID 1), which is what a font list shows.</summary>
    private const int NameIdFamily = 1;

    /// <summary>The face within the family (name ID 2): "Regular", "Bold Italic", and so on.</summary>
    private const int NameIdSubfamily = 2;

    /// <summary>A face's names, and its place among the fonts of its file.</summary>
    internal readonly record struct FaceName(string Family, string Subfamily, int Index);

    /// <summary>
    /// Reads every face in <paramref name="path"/>. Returns an empty array for anything that is not
    /// a font this can read, which includes a bitmap-only face, a truncated download and a file
    /// that merely carries a font extension.
    /// </summary>
    internal static FaceName[] Read(string path)
    {
        using FontFileTables? file = FontFileTables.Open(path);
        var names = new List<FaceName>();
        for (int face = 0; face < file?.FaceCount; face++)
        {
            if (file.Read(face, "name"u8, maxLength: 1 << 20) is { } table && TryReadName(table, out FaceName name))
                names.Add(name with { Index = face });
        }

        return [.. names];
    }

    private static bool TryReadName(byte[] table, out FaceName name)
    {
        name = default;

        // 6-byte header (format, count, string offset) plus 12 bytes per record. A table smaller
        // than that carries no records worth reading.
        int records = ReadU16(table, 2);
        int stringOffset = ReadU16(table, 4);
        if (6 + (records * 12) > table.Length)
            return false;

        string? family = null;
        string? subfamily = null;
        int familyRank = int.MinValue;
        int subfamilyRank = int.MinValue;

        for (int index = 0; index < records; index++)
        {
            int record = 6 + (index * 12);
            int nameId = ReadU16(table, record + 6);
            if (nameId != NameIdFamily && nameId != NameIdSubfamily)
                continue;

            int platform = ReadU16(table, record);
            int encoding = ReadU16(table, record + 2);
            int language = ReadU16(table, record + 4);
            int length = ReadU16(table, record + 8);
            int offset = stringOffset + ReadU16(table, record + 10);
            if (length == 0 || offset + length > table.Length)
                continue;

            string? value = Decode(table.AsSpan(offset, length), platform, encoding);
            if (string.IsNullOrWhiteSpace(value))
                continue;

            int rank = Rank(platform, language);
            if (nameId == NameIdFamily)
            {
                if (rank <= familyRank)
                    continue;

                family = value.Trim();
                familyRank = rank;
            }
            else
            {
                if (rank <= subfamilyRank)
                    continue;

                subfamily = value.Trim();
                subfamilyRank = rank;
            }
        }

        if (string.IsNullOrWhiteSpace(family))
            return false;

        name = new FaceName(family, subfamily ?? string.Empty, Index: 0);
        return true;
    }

    /// <summary>
    /// How much a record's name is worth, so an English Windows name beats a Japanese one and any
    /// name beats none. Records are not ordered by usefulness, so every one is scored and the best
    /// kept.
    /// </summary>
    private static int Rank(int platform, int language) => platform switch
    {
        // Windows, English (any region): what a font list on this platform shows.
        3 when (language & 0x3FF) == 0x09 => 40,
        3 => 30,
        // Unicode platform records carry no language of their own.
        0 => 20,
        // Macintosh, English.
        1 when language == 0 => 15,
        _ => 10,
    };

    private static string? Decode(ReadOnlySpan<byte> value, int platform, int encoding)
    {
        // Platform 1 (Macintosh) with encoding 0 is MacRoman; everything else this reads is
        // UTF-16BE. Treating MacRoman as Latin-1 is exact for ASCII and close enough above it —
        // and a font whose only name is a non-ASCII MacRoman string is vanishingly rare next to
        // one carrying a Windows record too, which outranks it anyway.
        if (platform == 1 && encoding == 0)
            return Encoding.Latin1.GetString(value);

        if (value.Length % 2 != 0)
            return null;

        return Encoding.BigEndianUnicode.GetString(value);
    }
}
