using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.Tests.Shared;

/// <summary>
/// An Ahem-like TrueType font assembled byte by byte: 1000 units per em, ascender 800, descender
/// -200, and one glyph, "X", that is a full-em square from the descender to the ascender with a
/// full-em advance.
/// </summary>
/// <remarks>
/// It stands for a web font: a program no machine has installed, so a backend that draws it by
/// family name draws something else, and one that draws its outlines fills the whole em box with no
/// gap — which a pixel test can tell apart from any installed face's "X". No font file is committed
/// and none is read from the machine, for the same reason the other font tests build theirs.
/// </remarks>
internal static class SquareGlyphFont
{
    public const int UnitsPerEm = 1000;

    /// <param name="advance">How far the square moves the pen, for telling one face from another.</param>
    /// <param name="family">The family it goes by in a <c>name</c> table; none, and no table, when null.</param>
    /// <param name="subfamily">Its style within the family, such as "Bold Italic".</param>
    /// <param name="fileOffset">Where in the file the font will start, which is what its tables are found by.</param>
    /// <param name="longOffsets">Whether glyphs are found by 32-bit offsets, as in a large font, or by halved 16-bit ones.</param>
    /// <param name="more">Tables to add, to put in place of the font's own, or to leave out when null.</param>
    public static byte[] Build(int advance = UnitsPerEm, string? family = null, string subfamily = "Regular", int fileOffset = 0, bool longOffsets = false,
        params (string Tag, byte[]? Data)[] more)
    {
        var tables = new List<(string Tag, byte[] Data)>();
        if (family is not null)
            tables.Add(("name", BuildNames(family, subfamily)));

        // head: unitsPerEm at 18, indexToLocFormat (0 = short offsets, 1 = long ones) at 50.
        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(0), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18), UnitsPerEm);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(50), (ushort)(longOffsets ? 1 : 0));
        tables.Add(("head", head));

        // hhea: ascender at 4, descender at 6, numberOfHMetrics at 34.
        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt32BigEndian(hhea.AsSpan(0), 0x00010000);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6), -200);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), 2);
        tables.Add(("hhea", hhea));

        // maxp 0.5: numGlyphs at 4 — .notdef and the square.
        byte[] maxp = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0), 0x00005000);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), 2);
        tables.Add(("maxp", maxp));

        // hmtx: .notdef advances a full em, the square as far as it was told to.
        byte[] hmtx = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(0), UnitsPerEm);
        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(4), (ushort)advance);
        tables.Add(("hmtx", hmtx));

        // cmap: one (3,1) subtable, format 6, mapping 'X' to glyph 1.
        byte[] cmap = new byte[4 + 8 + 12];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12), 6);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(14), 12);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(18), 'X');
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(22), 1);
        tables.Add(("cmap", cmap));

        // glyf: glyph 0 is a header without contours; glyph 1 is one clockwise contour (0,-200) (0,800)
        // (1000,800) (1000,-200), every point on the curve and every coordinate a 16-bit delta.
        const int SquareStart = 12;
        byte[] glyf = new byte[SquareStart + 36];
        Span<byte> square = glyf.AsSpan(SquareStart);
        BinaryPrimitives.WriteInt16BigEndian(square, 1);
        BinaryPrimitives.WriteInt16BigEndian(square[2..], 0);
        BinaryPrimitives.WriteInt16BigEndian(square[4..], -200);
        BinaryPrimitives.WriteInt16BigEndian(square[6..], UnitsPerEm);
        BinaryPrimitives.WriteInt16BigEndian(square[8..], 800);
        BinaryPrimitives.WriteUInt16BigEndian(square[10..], 3);
        BinaryPrimitives.WriteUInt16BigEndian(square[12..], 0);
        for (int i = 0; i < 4; i++)
            square[14 + i] = 0x01;
        short[] deltas = [0, 0, 1000, 0, -200, 1000, 0, -1000];
        for (int i = 0; i < deltas.Length; i++)
            BinaryPrimitives.WriteInt16BigEndian(square[(18 + (i * 2))..], deltas[i]);
        tables.Add(("glyf", glyf));

        // loca: where each glyph begins, and the last one ends.
        byte[] loca = new byte[longOffsets ? 12 : 6];
        int[] starts = [0, SquareStart, glyf.Length];
        for (int i = 0; i < starts.Length; i++)
        {
            if (longOffsets)
                BinaryPrimitives.WriteInt32BigEndian(loca.AsSpan(i * 4), starts[i]);
            else
                BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(i * 2), (ushort)(starts[i] / 2));
        }

        tables.Add(("loca", loca));

        tables.RemoveAll(table => more.Any(other => other.Tag == table.Tag));
        tables.AddRange(more.Where(static table => table.Data is not null).Select(static table => (table.Tag, table.Data!)));
        tables.Sort(static (left, right) => string.CompareOrdinal(left.Tag, right.Tag));

        int directory = 12 + (tables.Count * 16);
        int total = directory;
        foreach ((_, byte[] data) in tables)
            total += (data.Length + 3) & ~3;

        byte[] sfnt = new byte[total];
        BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(0), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(sfnt.AsSpan(4), (ushort)tables.Count);

        int record = 12;
        int offset = directory;
        foreach ((string tag, byte[] data) in tables)
        {
            for (int i = 0; i < 4; i++)
                sfnt[record + i] = (byte)tag[i];
            BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(record + 8), (uint)(fileOffset + offset));
            BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(record + 12), (uint)data.Length);
            data.CopyTo(sfnt.AsSpan(offset));

            record += 16;
            offset += (data.Length + 3) & ~3;
        }

        return sfnt;
    }

    /// <summary>A font collection (<c>.ttc</c>): several faces in one file, behind a list of where each begins.</summary>
    public static byte[] BuildCollection(params (int Advance, string Family, string Subfamily)[] faces)
    {
        int offset = 12 + (faces.Length * 4);
        var file = new List<byte>();
        var header = new byte[offset];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0), 0x74746366); // 'ttcf'
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), (uint)faces.Length);
        for (int i = 0; i < faces.Length; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12 + (i * 4)), (uint)(offset + file.Count));
            file.AddRange(Build(faces[i].Advance, faces[i].Family, faces[i].Subfamily, offset + file.Count));
        }

        return [.. header, .. file];
    }

    /// <summary>A <c>name</c> table with the family (ID 1) and subfamily (ID 2), as Windows English records.</summary>
    private static byte[] BuildNames(params string[] names)
    {
        byte[] table = new byte[6 + (names.Length * 12)];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), (ushort)names.Length);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), (ushort)table.Length);
        byte[][] values = [.. names.Select(Encoding.BigEndianUnicode.GetBytes)];
        for (int i = 0; i < names.Length; i++)
        {
            Span<byte> record = table.AsSpan(6 + (i * 12));
            BinaryPrimitives.WriteUInt16BigEndian(record, 3);
            BinaryPrimitives.WriteUInt16BigEndian(record[2..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x0409);
            BinaryPrimitives.WriteUInt16BigEndian(record[6..], (ushort)(i + 1));
            BinaryPrimitives.WriteUInt16BigEndian(record[8..], (ushort)values[i].Length);
            BinaryPrimitives.WriteUInt16BigEndian(record[10..], (ushort)values.Take(i).Sum(value => value.Length));
        }

        return [.. table, .. values.SelectMany(value => value)];
    }
}
