using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.Text;

/// <summary>
/// The part of a font's <c>GSUB</c> table that Arabic joining and ligatures need: the lookups that replace
/// one glyph by another (type 1) and several by one (type 4).
/// </summary>
/// <remarks>
/// Types 2, 3, 5, 6 and 8 (multiple, alternate, contextual, chaining and reverse) are not needed for the
/// supported shaping.
/// </remarks>
internal sealed class GsubTable
{
    private const uint Single = 1;
    private const uint Ligature = 4;
    private const uint Extension = 7;

    /// <summary>
    /// The most glyphs a ligature is made of, as in HarfBuzz. The names of icons have up to 43 letters. In a
    /// damaged table most ligatures claim to be made of tens of thousands.
    /// </summary>
    private const uint MaxComponents = 64;

    private readonly Dictionary<string, Feature> _features = new(StringComparer.Ordinal);

    public GsubTable(LayoutTableReader reader)
    {
        // Scripts have features of their own by the same tag, which mostly share their lookups.
        foreach ((string tag, uint lookup) in reader.ReadFeatureLookups().Distinct())
        {
            if (!_features.TryGetValue(tag, out Feature? feature))
                _features[tag] = feature = new Feature();

            foreach ((uint type, uint subtable) in reader.ReadSubtables(lookup, Extension))
            {
                if (type == Single)
                    ReadSingles(reader, subtable, feature);
                else if (type == Ligature && reader.ReadUInt16(subtable) == 1)
                    ReadLigatures(reader, subtable, feature);
            }
        }
    }

    /// <summary>The glyph a feature puts in place of another, or the same one when it has none.</summary>
    public int ApplySingle(string tag, int glyph) =>
        _features.TryGetValue(tag, out Feature? feature) && feature.Singles.TryGetValue(glyph, out int substitute) ? substitute : glyph;

    /// <summary>The ligature a feature makes of the glyphs from <paramref name="position"/>, and how many it takes.</summary>
    public bool TryLigate(string tag, IReadOnlyList<int> glyphs, int position, out int ligature, out int count)
    {
        ligature = 0;
        count = 0;
        if (!_features.TryGetValue(tag, out Feature? feature))
            return false;

        // Of all ligatures that fit, the one the font lists first. As a rule that is the longest.
        int best = int.MaxValue;
        int node = 0;
        for (int i = position; i < glyphs.Count && feature.Next.TryGetValue((node, glyphs[i]), out node); i++)
        {
            if (feature.Ligatures.TryGetValue(node, out (int Order, int Glyph) found) && found.Order < best)
            {
                best = found.Order;
                ligature = found.Glyph;
                count = i + 1 - position;
            }
        }

        return count > 0;
    }

    private static void ReadSingles(LayoutTableReader reader, uint subtable, Feature feature)
    {
        uint format = reader.ReadUInt16(subtable);
        List<int> coverage = reader.ReadCoverage(reader.Follow(subtable, subtable + 2));
        if (format == 1)
        {
            int delta = reader.ReadInt16(subtable + 4);
            foreach (int glyph in coverage)
                feature.Singles.TryAdd(glyph, (glyph + delta) & 0xFFFF);
        }
        else if (format == 2)
        {
            int count = Math.Min(coverage.Count, (int)reader.ReadUInt16(subtable + 4));
            for (int i = 0; i < count; i++)
                feature.Singles.TryAdd(coverage[i], (int)reader.ReadUInt16(subtable + 6 + (uint)(i * 2)));
        }
    }

    private static void ReadLigatures(LayoutTableReader reader, uint subtable, Feature feature)
    {
        List<int> coverage = reader.ReadCoverage(reader.Follow(subtable, subtable + 2));
        int setCount = Math.Min(coverage.Count, (int)reader.ReadUInt16(subtable + 4));
        for (int i = 0; i < setCount; i++)
        {
            int first = feature.Follow(0, coverage[i]);
            uint set = reader.Follow(subtable, subtable + 6 + (uint)(i * 2));
            uint count = reader.ReadUInt16(set);
            for (uint j = 0; j < count; j++)
            {
                uint ligature = reader.Follow(set, set + 2 + (j * 2));
                int glyph = (int)reader.ReadUInt16(ligature);
                uint components = reader.ReadUInt16(ligature + 2);
                if (components > MaxComponents)
                    continue;

                int node = first;
                for (uint k = 1; k < components; k++)
                    node = feature.Follow(node, (int)reader.ReadUInt16(ligature + 2 + (k * 2)));

                feature.Ligatures.TryAdd(node, (feature.Ligatures.Count, glyph));
            }
        }
    }

    /// <summary>
    /// What a feature does, with all its lookups together. The first one that has something to say about a
    /// glyph counts.
    /// </summary>
    private sealed class Feature
    {
        public Dictionary<int, int> Singles { get; } = [];

        /// <summary>
        /// The ligatures as a tree: from a node, which stands for the glyphs so far, each glyph leads on to
        /// another. Node 0 is the beginning. Icon fonts have thousands of ligatures, and trying one after
        /// the other at every glyph would take its time.
        /// </summary>
        public Dictionary<(int Node, int Glyph), int> Next { get; } = [];

        /// <summary>The ligatures by the node they end at, and their order in the font.</summary>
        public Dictionary<int, (int Order, int Glyph)> Ligatures { get; } = [];

        public int Follow(int node, int glyph)
        {
            if (!Next.TryGetValue((node, glyph), out int next))
                Next[(node, glyph)] = next = Next.Count + 1;

            return next;
        }
    }
}
