using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Broiler.Graphics.Text;

/// <summary>
/// The part of a font's <c>GPOS</c> table that places marks: on letters (type 4) and on other marks (type 6).
/// </summary>
internal sealed class GposTable
{
    private const uint MarkToBase = 4;
    private const uint MarkToMark = 6;
    private const uint Extension = 9;

    /// <summary>All of them are tried for every mark. The most any of 500 real fonts has is 98.</summary>
    private const int MaxSubtables = 2000;

    private readonly List<Attachment> _toBases = [];
    private readonly List<Attachment> _toMarks = [];

    public GposTable(LayoutTableReader reader)
    {
        ILookup<string, uint> features = reader.ReadFeatureLookups().ToLookup(static feature => feature.Tag, static feature => feature.Lookup);

        // Scripts have features of their own by the same tag, which mostly share their lookups.
        foreach (uint index in features["mark"].Concat(features["mkmk"]).Distinct())
        {
            foreach ((uint type, uint subtable) in reader.ReadSubtables(index, Extension))
            {
                if (type == MarkToBase)
                    _toBases.Add(new Attachment(reader, subtable));
                else if (type == MarkToMark)
                    _toMarks.Add(new Attachment(reader, subtable));

                if (_toBases.Count + _toMarks.Count > MaxSubtables)
                    throw new InvalidDataException("The font has more ways to place marks than any font needs.");
            }
        }
    }

    /// <summary>How far to move a mark so that it sits on a letter.</summary>
    public bool TryMarkBase(int baseGlyph, int markGlyph, out int dx, out int dy) => Try(_toBases, baseGlyph, markGlyph, out dx, out dy);

    /// <summary>How far to move a mark so that it sits on another one.</summary>
    public bool TryMarkMark(int baseMark, int attachingMark, out int dx, out int dy) => Try(_toMarks, baseMark, attachingMark, out dx, out dy);

    private static bool Try(List<Attachment> attachments, int target, int mark, out int dx, out int dy)
    {
        foreach (Attachment attachment in attachments)
        {
            if (attachment.Try(target, mark, out dx, out dy))
                return true;
        }

        dx = dy = 0;
        return false;
    }

    /// <summary>
    /// One subtable. Every mark has a class and an anchor, and every glyph it can sit on has an anchor for each
    /// class. The two are brought together.
    /// </summary>
    private sealed class Attachment
    {
        private readonly Dictionary<int, (int Class, int X, int Y)> _marks = [];
        private readonly Dictionary<int, (int X, int Y)[]> _targets = [];

        public Attachment(LayoutTableReader reader, uint subtable)
        {
            List<int> marks = reader.ReadCoverage(reader.Follow(subtable, subtable + 2));
            List<int> targets = reader.ReadCoverage(reader.Follow(subtable, subtable + 4));
            uint classCount = reader.ReadUInt16(subtable + 6);

            uint markArray = reader.Follow(subtable, subtable + 8);
            int markCount = Math.Min(marks.Count, (int)reader.ReadUInt16(markArray));
            for (int i = 0; i < markCount; i++)
            {
                uint record = markArray + 2 + (uint)(i * 4);
                (int x, int y) = ReadAnchor(reader, markArray, record + 2);
                _marks[marks[i]] = ((int)reader.ReadUInt16(record), x, y);
            }

            uint targetArray = reader.Follow(subtable, subtable + 10);
            int targetCount = Math.Min(targets.Count, (int)reader.ReadUInt16(targetArray));
            for (int i = 0; i < targetCount; i++)
            {
                var anchors = new (int X, int Y)[classCount];
                uint record = targetArray + 2 + ((uint)i * classCount * 2);
                for (uint c = 0; c < classCount; c++)
                    anchors[c] = ReadAnchor(reader, targetArray, record + (c * 2));

                _targets[targets[i]] = anchors;
            }
        }

        public bool Try(int target, int mark, out int dx, out int dy)
        {
            dx = dy = 0;
            if (!_marks.TryGetValue(mark, out (int Class, int X, int Y) at) ||
                !_targets.TryGetValue(target, out (int X, int Y)[]? anchors) || at.Class >= anchors.Length)
            {
                return false;
            }

            dx = anchors[at.Class].X - at.X;
            dy = anchors[at.Class].Y - at.Y;
            return true;
        }

        /// <summary>
        /// All formats begin with the format and the coordinates. The anchor point of format 2 and the
        /// device tables of format 3 are ignored.
        /// </summary>
        private static (int X, int Y) ReadAnchor(LayoutTableReader reader, uint array, uint offsetAt)
        {
            uint offset = reader.ReadUInt16(offsetAt);
            return offset == 0 ? (0, 0) : (reader.ReadInt16(array + offset + 2), reader.ReadInt16(array + offset + 4));
        }
    }
}
