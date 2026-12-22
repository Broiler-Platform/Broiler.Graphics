using System.Collections.Generic;
using System.IO;
using System.Text;
using static Broiler.Graphics.Text.FontBinaryReader;

namespace Broiler.Graphics.Text;

/// <summary>
/// Reads what the tables of OpenType layout have in common: <c>GSUB</c>, which substitutes glyphs,
/// <c>GPOS</c>, which places them, and <c>GDEF</c>, which says what kind of glyph each one is.
/// </summary>
/// <param name="data">The font file.</param>
/// <param name="table">Where the table begins in it.</param>
internal sealed class LayoutTableReader(byte[] data, uint table)
{
    /// <summary>
    /// How many values are read before the table counts as damaged. Of 500 real fonts, none needs more than
    /// 180,000. But the lists are nested and can share their parts, so with three wrong counts inside each
    /// other a table of a few KB asks for trillions.
    /// </summary>
    public const int MaxValues = 2_000_000;

    /// <summary>How many values have been read so far.</summary>
    public int ValueCount { get; private set; }

    public uint ReadUInt16(uint offset)
    {
        CountValue();
        return (uint)ReadU16(data, (int)offset);
    }

    public int ReadInt16(uint offset) => (short)ReadUInt16(offset);

    public uint ReadUInt32(uint offset)
    {
        CountValue();
        return ReadU32(data, (int)offset);
    }

    private void CountValue()
    {
        if (++ValueCount > MaxValues)
            throw new InvalidDataException("The table has more values than any font needs.");
    }

    /// <summary>What a 16-bit offset from <paramref name="start"/> points to.</summary>
    public uint Follow(uint start, uint offsetAt) => start + ReadUInt16(offsetAt);

    /// <summary>The lookups behind every feature of a <c>GSUB</c> or <c>GPOS</c> table, by the feature's tag.</summary>
    /// <remarks>
    /// Features are only ever asked for by tag, so those of all scripts are gathered. That is harmless, and
    /// robust across fonts that place Arabic features under 'arab', 'DFLT', or a default langsys.
    /// </remarks>
    public IEnumerable<(string Tag, uint Lookup)> ReadFeatureLookups()
    {
        uint featureList = Follow(table, table + 6);
        uint featureCount = ReadUInt16(featureList);
        foreach (uint index in ReadFeatureIndices())
        {
            if (index >= featureCount)
                continue;

            uint record = featureList + 2 + (index * 6);
            string tag = ReadTag(record);
            uint feature = Follow(featureList, record + 4);
            uint lookupCount = ReadUInt16(feature + 2);
            for (uint i = 0; i < lookupCount; i++)
                yield return (tag, ReadUInt16(feature + 4 + (i * 2)));
        }
    }

    /// <summary>The features any script uses in any language, each once.</summary>
    private HashSet<uint> ReadFeatureIndices()
    {
        var indices = new HashSet<uint>();
        uint scriptList = Follow(table, table + 4);
        uint scriptCount = ReadUInt16(scriptList);
        for (uint s = 0; s < scriptCount; s++)
        {
            uint script = Follow(scriptList, scriptList + 2 + (s * 6) + 4);
            uint defaultLangSys = ReadUInt16(script);
            if (defaultLangSys != 0)
                AddLangSys(script + defaultLangSys);

            uint langSysCount = ReadUInt16(script + 2);
            for (uint l = 0; l < langSysCount; l++)
                AddLangSys(Follow(script, script + 4 + (l * 6) + 4));
        }

        return indices;

        void AddLangSys(uint langSys)
        {
            uint required = ReadUInt16(langSys + 2);
            if (required != 0xFFFF)
                indices.Add(required);

            uint count = ReadUInt16(langSys + 4);
            for (uint i = 0; i < count; i++)
                indices.Add(ReadUInt16(langSys + 6 + (i * 2)));
        }
    }

    /// <summary>The subtables of a lookup and their types.</summary>
    /// <param name="extension">
    /// The type of a subtable that only says where the real one is, by a 32-bit offset, and of what type.
    /// </param>
    public IEnumerable<(uint Type, uint Subtable)> ReadSubtables(uint lookupIndex, uint extension)
    {
        uint lookupList = Follow(table, table + 8);
        if (lookupIndex >= ReadUInt16(lookupList))
            yield break;

        uint lookup = Follow(lookupList, lookupList + 2 + (lookupIndex * 2));
        uint type = ReadUInt16(lookup);
        uint count = ReadUInt16(lookup + 4);
        for (uint i = 0; i < count; i++)
        {
            uint subtable = Follow(lookup, lookup + 6 + (i * 2));
            yield return type == extension
                ? (ReadUInt16(subtable + 2), subtable + ReadUInt32(subtable + 4))
                : (type, subtable);
        }
    }

    /// <summary>The glyphs a subtable is about, in the order it goes on to list what it has to say about them.</summary>
    public List<int> ReadCoverage(uint offset)
    {
        var glyphs = new List<int>();
        uint format = ReadUInt16(offset);
        uint count = format is 1 or 2 ? ReadUInt16(offset + 2) : 0;
        for (uint i = 0; i < count; i++)
        {
            if (format == 1)
                glyphs.Add((int)ReadUInt16(offset + 4 + (i * 2)));
            else
                AddRange(glyphs, offset + 4 + (i * 6));
        }

        return glyphs;
    }

    /// <summary>The glyphs a <c>GDEF</c> table calls marks.</summary>
    public HashSet<int> ReadMarks()
    {
        const uint Mark = 3;
        var glyphs = new List<int>();
        uint classes = Follow(table, table + 4);
        uint format = classes == table ? 0 : ReadUInt16(classes);
        if (format == 1)
        {
            uint first = ReadUInt16(classes + 2);
            uint count = ReadUInt16(classes + 4);
            for (uint i = 0; i < count; i++)
            {
                if (ReadUInt16(classes + 6 + (i * 2)) == Mark)
                    glyphs.Add((int)(first + i));
            }
        }
        else if (format == 2)
        {
            uint count = ReadUInt16(classes + 2);
            for (uint i = 0; i < count; i++)
            {
                uint range = classes + 4 + (i * 6);
                if (ReadUInt16(range + 4) == Mark)
                    AddRange(glyphs, range);
            }
        }

        return [.. glyphs];
    }

    /// <summary>Adds all glyphs from the first one stated at <paramref name="range"/> to the last one after it.</summary>
    private void AddRange(List<int> glyphs, uint range)
    {
        uint last = ReadUInt16(range + 2);
        for (uint glyph = ReadUInt16(range); glyph <= last; glyph++)
        {
            CountValue();
            glyphs.Add((int)glyph);
        }
    }

    private string ReadTag(uint offset) =>
        offset + 4L > data.Length ? string.Empty : Encoding.ASCII.GetString(data, (int)offset, 4);
}
