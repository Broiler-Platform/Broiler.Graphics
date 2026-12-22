using System;
using static Broiler.Graphics.Text.FontBinaryReader;

namespace Broiler.Graphics.Text;

/// <summary>A font's character map, its <c>cmap</c> table: the glyph of every character it has.</summary>
/// <remarks>
/// The table lists ranges of characters, and a Japanese font can have 10,000 of them. They are laid
/// out here once, as blocks of 256 glyphs, so that finding a character is a matter of nanoseconds in
/// every font, and no caller needs to remember what it found.
/// </remarks>
internal sealed class TrueTypeCmap
{
    private const int LastCodepoint = 0x10FFFF;

    private readonly byte[] _data;

    /// <summary>
    /// Glyphs by plane, by block of 256 characters and by character. A block is null when the font
    /// has none of its characters.
    /// </summary>
    private readonly ushort[]?[]?[] _planes = new ushort[17][][];

    /// <summary>
    /// How many more characters are read. A sound table names each one once at most; ranges that
    /// repeat each other, as a hostile font can have them, would keep the reader busy for minutes.
    /// </summary>
    private int _remaining = LastCodepoint + 1;

    /// <param name="data">The font file, or its <c>cmap</c> table alone.</param>
    /// <param name="table">Where in it the table is; null when there is none, which leaves the map empty.</param>
    public TrueTypeCmap(byte[] data, uint? table)
    {
        _data = data;
        uint subtable = table is { } cmap ? ChooseSubtable(cmap) : 0;
        if (subtable == 0)
            return;

        switch (ReadUInt16(subtable))
        {
            case 0:
                for (uint code = 0; code < 256; code++)
                    Add(code, subtable + 6 + code < _data.Length ? _data[subtable + 6 + code] : 0u);
                break;
            case 4:
                ReadSegments(subtable);
                break;
            case 6:
                uint first = ReadUInt16(subtable + 6);
                uint count = ReadUInt16(subtable + 8);
                for (uint i = 0; i < count; i++)
                    Add(first + i, ReadUInt16(subtable + 10 + (i * 2)));
                break;
            case 12:
                ReadGroups(subtable);
                break;
        }
    }

    /// <summary>The glyph of a character, or 0 when the font has none for it.</summary>
    public int Map(int codepoint) =>
        codepoint is >= 0 and <= LastCodepoint && _planes[codepoint >> 16]?[(codepoint >> 8) & 0xFF] is { } block
            ? block[codepoint & 0xFF]
            : 0;

    /// <summary>All characters the font has.</summary>
    public CharacterSet GetCharacters()
    {
        var characters = new CharacterSet();
        for (int i = 0; i < _planes.Length * 256; i++)
        {
            if (_planes[i >> 8]?[i & 0xFF] is not { } block)
                continue;

            for (int j = 0; j < block.Length; j++)
            {
                if (block[j] != 0)
                    characters.Add((i << 8) | j);
            }
        }

        return characters;
    }

    private uint ChooseSubtable(uint cmap)
    {
        int numTables = (int)ReadUInt16(cmap + 2);
        uint bestOffset = 0;
        int bestScore = -1;
        for (int i = 0; i < numTables; i++)
        {
            uint rec = cmap + 4 + (uint)(i * 8);

            // Prefer full Unicode (3,10) > BMP Unicode (3,1) > Unicode (0,*) > symbol (3,0).
            int score = (ReadUInt16(rec), ReadUInt16(rec + 2)) switch
            {
                (3, 10) => 5,
                (0, 6) => 4,
                (0, 4) => 4,
                (3, 1) => 3,
                (0, _) => 2,
                (3, 0) => 1,
                _ => 0,
            };
            if (score > bestScore)
            {
                bestScore = score;
                bestOffset = cmap + ReadUInt32(rec + 4);
            }
        }

        return bestOffset;
    }

    /// <summary>Format 4: ranges of characters below U+FFFF.</summary>
    private void ReadSegments(uint offset)
    {
        uint segCountX2 = ReadUInt16(offset + 6);
        uint endCodes = offset + 14;
        uint startCodes = endCodes + segCountX2 + 2; // +2 reservedPad
        uint idDeltas = startCodes + segCountX2;
        uint idRangeOffsets = idDeltas + segCountX2;

        for (uint s = 0; s + 1 < segCountX2; s += 2)
        {
            uint start = ReadUInt16(startCodes + s);
            uint end = Math.Min(ReadUInt16(endCodes + s), 0xFFFE); // The last segment ends the table and maps nothing.
            uint idDelta = ReadUInt16(idDeltas + s);
            uint idRangeOffset = ReadUInt16(idRangeOffsets + s);

            for (uint code = start; code <= end && _remaining-- > 0; code++)
            {
                uint glyph = code;
                if (idRangeOffset != 0)
                {
                    glyph = ReadUInt16(idRangeOffsets + s + idRangeOffset + ((code - start) * 2));
                    if (glyph == 0)
                        continue;
                }

                Add(code, (glyph + idDelta) & 0xFFFF);
            }
        }
    }

    /// <summary>Format 12: ranges of any characters.</summary>
    private void ReadGroups(uint offset)
    {
        uint count = ReadUInt32(offset + 12);
        for (uint i = 0; i < count; i++)
        {
            uint group = offset + 16 + (i * 12);
            if (group + 12L > _data.Length)
                break;

            uint start = ReadUInt32(group);
            uint end = Math.Min(ReadUInt32(group + 4), LastCodepoint);
            uint startGlyph = ReadUInt32(group + 8);
            for (uint code = start; code <= end && _remaining-- > 0; code++)
                Add(code, startGlyph + (code - start));
        }
    }

    /// <summary>Notes the glyph of a character, unless an earlier range has given it one.</summary>
    private void Add(uint codepoint, uint glyph)
    {
        if (glyph is 0 or > 0xFFFF)
            return;

        ushort[]?[] plane = _planes[codepoint >> 16] ??= new ushort[256][];
        ushort[] block = plane[(codepoint >> 8) & 0xFF] ??= new ushort[256];
        if (block[codepoint & 0xFF] == 0)
            block[codepoint & 0xFF] = (ushort)glyph;
    }

    private uint ReadUInt16(uint offset) => (uint)ReadU16(_data, (int)offset);
    private uint ReadUInt32(uint offset) => ReadU32(_data, (int)offset);
}
