using static Broiler.Graphics.Text.FontBinaryReader;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace Broiler.Graphics.Text;

/// <summary>
/// Minimal managed TrueType/OpenType font parser.  Reads the tables required
/// to measure and rasterise text: <c>head</c>, <c>maxp</c>, <c>hhea</c>,
/// <c>hmtx</c> and <c>cmap</c>, the outlines, and of <c>GSUB</c>, <c>GPOS</c>
/// and <c>GDEF</c> what <see cref="ComplexTextShaper"/> needs.
/// <para>
/// Outlines come from <c>glyf</c> and <c>loca</c>, or else from <c>CFF </c>
/// (PostScript outlines, see <see cref="CffFont"/>).  A font with neither,
/// such as one of bitmaps, loads but produces no glyph contours.
/// </para>
/// </summary>
public sealed class TrueTypeFont
{
    private readonly byte[] _data;
    private readonly Dictionary<string, uint> _tables;

    /// <summary>
    /// Declared byte length per table, for a read that must not run past the
    /// table it is in. The offsets alone cannot express that: tables sit back
    /// to back, so reading past a short one lands in the next one's bytes and
    /// returns a plausible value from unrelated data.
    /// </summary>
    private readonly Dictionary<string, uint> _tableLengths;
    private readonly uint _glyfOffset;
    private readonly uint _locaOffset;
    private readonly bool _longLoca;        // loca holds 32-bit offsets, or 16-bit ones that are halved
    private readonly int _macStyle;         // bit 0 for bold, bit 1 for italic
    private readonly int _numGlyphs;
    private readonly int _numHMetrics;
    private readonly uint _hmtxOffset;
    // The five optional tables are parsed on first use and never again. Each one
    // is behind a Lazy rather than the "flag, then field" pair this used to be,
    // because that pair is not just torn-prone, it is wrong in a specific and
    // silent way: `_gsubParsed = true` was published BEFORE `_gsub` was assigned,
    // so a second thread arriving in between saw parsed==true and read a null
    // table — and every one of these accessors treats null as "the font does not
    // have this table". The failure is therefore not a crash but a wrong render:
    // no ligatures, no mark positioning, or (for CFF) HasOutlines false and the
    // text drawn with the built-in block glyphs. ExecutionAndPublication keeps
    // the parse once-only, and a null result stays cached instead of being parsed
    // for again on every call.
    private readonly Lazy<TrueTypeCmap> _cmap;
    private readonly Lazy<GsubTable?> _gsub;
    private readonly Lazy<GposTable?> _gpos;
    private readonly Lazy<HashSet<int>?> _marks;
    private readonly Lazy<CffFont?> _cff;

    /// <summary>
    /// Outlines already extracted for this font, by glyph index. Multithreading roadmap item #10 —
    /// the cache the item says to measure before adding threads.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Outlining is pure, and it was being redone per occurrence.</b> Every draw of a glyph
    /// re-walked <c>glyf</c> (or re-ran the CFF charstring interpreter), re-flattened its quadratic
    /// segments, and allocated a fresh contour array — for the <em>same</em> glyph index, thousands
    /// of times on a page of text. The result depends only on the glyph index and the font's
    /// immutable bytes, so it is cacheable by construction.
    /// </para>
    /// <para>
    /// <b>Concurrent, because this instance is shared.</b> A <see cref="TrueTypeFont"/> lives in a
    /// process-wide font cache and is now reached from painting threads (roadmap item #4). A plain
    /// dictionary here would be exactly the hazard item #9 was about, so entries are published
    /// through <see cref="System.Collections.Concurrent.ConcurrentDictionary{TKey,TValue}.GetOrAdd(TKey,TValue)"/>:
    /// two threads racing on one glyph produce equal contours and every caller ends up on whichever
    /// instance was published first.
    /// </para>
    /// <para>
    /// <b>The cached list is shared, so callers must not mutate it.</b> Every caller already
    /// transforms the font-unit points into its own arrays before drawing.
    /// </para>
    /// <para>
    /// <b>Unbounded on purpose.</b> The bound is the font's glyph count and, in practice, the far
    /// smaller number of glyphs a document actually uses. An eviction policy would add a hot-path
    /// decision to save memory that a single page does not spend.
    /// </para>
    /// </remarks>
    private readonly ConcurrentDictionary<int, GlyphOutline> _outlines = new();

    public int UnitsPerEm { get; }
    public int Ascender { get; }
    public int Descender { get; }       // typically negative

    /// <summary>
    /// How far the glyphs of the font reach above and below the baseline, and the gap it wants between lines, as browsers
    /// read them.
    /// </summary>
    /// <param name="installedOnWindows">
    /// Whether the font is one that Windows has installed. Windows then reads what <c>OS/2</c> has for it, where other
    /// systems, and browsers for a font of a page, read <c>hhea</c>. Most fonts say the same in both.
    /// </param>
    public BFontLineMetrics GetLineMetrics(bool installedOnWindows = false)
    {
        var horizontal = new BFontLineMetrics(Ascender, -Descender, Math.Max(0, _lineGap));

        // sTypoAscender, sTypoDescender, sTypoLineGap, usWinAscent and usWinDescent, from offset 68 on.
        const uint WinDescentEnd = 78;
        uint os2 = _tables.GetValueOrDefault("OS/2");
        if (os2 == 0 || os2 > (uint)_data.Length - WinDescentEnd || _tableLengths.GetValueOrDefault("OS/2") < WinDescentEnd)
            return horizontal;

        var typographic = new BFontLineMetrics(ReadInt16(os2 + 68), -ReadInt16(os2 + 70), Math.Max(0, (int)ReadInt16(os2 + 72)));
        var windows = new BFontLineMetrics(ReadUInt16(os2 + 74), ReadUInt16(os2 + 76), 0);

        // fsSelection, USE_TYPO_METRICS.
        if ((ReadUInt16(os2 + 62) & 0x80) != 0 && typographic.Height > 0)
            return typographic;

        // The gap is what of hhea's line is left over the larger glyph area.
        if (installedOnWindows && windows.Height > 0)
            return windows with { LineGap = Math.Max(0, horizontal.Height + horizontal.LineGap - windows.Height) };

        return horizontal.Height > 0 ? horizontal : typographic.Height > 0 ? typographic : windows;
    }

    internal bool IsBold => (_macStyle & 1) != 0;

    internal bool IsItalic => (_macStyle & 2) != 0;

    /// <summary>True when the font has rasterisable outlines (glyf or CFF).</summary>
    public bool HasOutlines => HasGlyf || GetCff() != null;

    private bool HasGlyf => _glyfOffset != 0 && _locaOffset != 0 && _numGlyphs > 0;

    /// <summary>
    /// What this font's <c>OS/2</c> table declares about embedding it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read, never enforced here. This parser inspects a font; deciding what may
    /// be done with one belongs to whoever holds the licence, and
    /// <see cref="BFontEmbeddingRights"/> says why the two are not the same
    /// question.
    /// </para>
    /// <para>
    /// A font with no <c>OS/2</c> table, or one too short to hold the field,
    /// reports <see cref="BFontEmbeddingRights.Unknown"/> rather than a default.
    /// The field sits at a fixed offset in every version of the table, so no
    /// version check is needed to reach it — but the length check is, because a
    /// truncated table is a thing that exists.
    /// </para>
    /// </remarks>
    public BFontEmbeddingRights EmbeddingRights
    {
        get
        {
            uint os2 = _tables.GetValueOrDefault("OS/2");

            // version (2) + xAvgCharWidth (2) + usWeightClass (2) + usWidthClass
            // (2) puts fsType at offset 8, and the field is two bytes.
            const uint FsTypeEnd = 10;

            // Bounded by the table's own declared length as well as the file's.
            // Tables sit back to back, so a read past a truncated OS/2 lands in
            // whatever follows and returns a permission from unrelated bytes —
            // which for this field is worse than returning nothing.
            if (os2 == 0 || os2 > (uint)_data.Length - FsTypeEnd || _tableLengths.GetValueOrDefault("OS/2") < FsTypeEnd)
                return BFontEmbeddingRights.Unknown;

            return BFontEmbeddingRights.FromFsType((ushort)ReadUInt16(os2 + 8));
        }
    }

    private readonly int _lineGap;

    private TrueTypeFont(byte[] data, Dictionary<string, uint> tables, Dictionary<string, uint>? tableLengths = null)
    {
        _data = data;
        _tables = tables;
        _tableLengths = tableLengths ?? [];

        uint head = tables.GetValueOrDefault("head");
        UnitsPerEm = head != 0 ? ReadUInt16(head + 18) : 1000;
        if (UnitsPerEm <= 0) UnitsPerEm = 1000;
        _longLoca = head != 0 && ReadUInt16(head + 50) != 0;
        _macStyle = head != 0 ? ReadUInt16(head + 44) : 0;

        uint hhea = tables.GetValueOrDefault("hhea");
        Ascender = hhea != 0 ? ReadInt16(hhea + 4) : (int)(UnitsPerEm * 0.8);
        Descender = hhea != 0 ? ReadInt16(hhea + 6) : -(int)(UnitsPerEm * 0.2);
        _lineGap = hhea != 0 ? ReadInt16(hhea + 8) : 0;
        _numHMetrics = hhea != 0 ? ReadUInt16(hhea + 34) : 0;

        uint maxp = tables.GetValueOrDefault("maxp");
        _numGlyphs = maxp != 0 ? ReadUInt16(maxp + 4) : 0;

        _hmtxOffset = tables.GetValueOrDefault("hmtx");
        _glyfOffset = tables.GetValueOrDefault("glyf");

        _locaOffset = tables.GetValueOrDefault("loca");

        // Assigned here rather than in a field initialiser because each factory
        // closes over `this`. The parse routines read only `_data` and `_tables`,
        // both of which are set above and never written again, and none of them
        // re-enters another accessor — so there is no lock-ordering hazard in
        // ExecutionAndPublication.
        _cmap = new Lazy<TrueTypeCmap>(() => new TrueTypeCmap(_data, _tables.GetValueOrDefault("cmap") is > 0 and var table ? table : null), LazyThreadSafetyMode.ExecutionAndPublication);
        _gsub = new Lazy<GsubTable?>(() => ReadLayoutTable("GSUB", static reader => new GsubTable(reader)), LazyThreadSafetyMode.ExecutionAndPublication);
        _gpos = new Lazy<GposTable?>(() => ReadLayoutTable("GPOS", static reader => new GposTable(reader)), LazyThreadSafetyMode.ExecutionAndPublication);
        _marks = new Lazy<HashSet<int>?>(() => ReadLayoutTable("GDEF", static reader => reader.ReadMarks()), LazyThreadSafetyMode.ExecutionAndPublication);
        _cff = new Lazy<CffFont?>(ParseCffSafe, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Parses a font file's bytes; returns <c>null</c> when the data is not a recognised sfnt container.</summary>
    /// <remarks>The first face, when the file is a collection.</remarks>
    public static TrueTypeFont? Load(byte[] data) => Load(data, face: 0);

    /// <param name="face">Which face of a collection to parse, from 0; anything else holds only one.</param>
    internal static TrueTypeFont? Load(byte[] data, int face)
    {
        if (data == null || data.Length < 12)
            return null;

        // WOFF 1.0 container: decode to a raw sfnt first (e.g. @font-face .woff).
        if (WoffDecoder.IsWoff(data))
        {
            data = WoffDecoder.Decode(data);
            if (data == null || data.Length < 12)
                return null;
        }

        uint version = ReadU32(data, 0);
        // 0x00010000 = TrueType, 'true'/'typ1' = legacy Mac, 'OTTO' = CFF-based OpenType.
        // 'ttcf' = font collection: a count, then where each face's table directory begins.
        uint tableDirOffset = 0;
        if (version == 0x74746366u) // 'ttcf'
        {
            int entry = 12 + (face * 4);
            if ((uint)face >= ReadU32(data, 8) || entry + 4 > data.Length) return null;
            tableDirOffset = ReadU32(data, entry);
        }

        int numTables = ReadU16(data, (int)tableDirOffset + 4);
        var tables = new Dictionary<string, uint>(numTables, StringComparer.Ordinal);
        var lengths = new Dictionary<string, uint>(numTables, StringComparer.Ordinal);
        int recordBase = (int)tableDirOffset + 12;
        for (int i = 0; i < numTables; i++)
        {
            int rec = recordBase + i * 16;
            if (rec + 16 > data.Length) break;
            string tag = System.Text.Encoding.ASCII.GetString(data, rec, 4);
            uint offset = ReadU32(data, rec + 8);
            tables[tag] = offset;
            lengths[tag] = ReadU32(data, rec + 12);
        }

        if (!tables.ContainsKey("head") || !tables.ContainsKey("maxp"))
            return null;

        return new TrueTypeFont(data, tables, lengths);
    }

    /// <summary>Maps a Unicode code point to a glyph index (0 = .notdef / missing).</summary>
    public int GetGlyphIndex(int codepoint) => _cmap.Value.Map(codepoint);

    /// <summary>Whether the font has a character, with a glyph that is not empty unless the character is.</summary>
    internal bool CanDraw(int codepoint)
    {
        int glyph = GetGlyphIndex(codepoint);
        return glyph > 0 && (GetOutline(glyph).Contours.Count > 0 || BlankCharacters.IsSpace(codepoint));
    }

    /// <summary>Horizontal advance for a glyph, in font design units.</summary>
    public int GetAdvanceWidth(int glyphIndex)
    {
        if (_hmtxOffset == 0 || _numHMetrics == 0)
            return UnitsPerEm / 2;

        int index = Math.Min(glyphIndex, _numHMetrics - 1);
        return ReadUInt16(_hmtxOffset + (uint)(index * 4));
    }

    /// <summary>
    /// Returns the glyph outline as a list of closed contours in font design
    /// units (y axis points up, per the TrueType convention).  Quadratic
    /// segments are flattened to polylines.  Empty glyphs (e.g. spaces) return
    /// an empty list.
    /// </summary>
    /// <remarks>
    /// The returned list is cached and shared between callers (see <see cref="_outlines"/>);
    /// treat it as read-only and transform into your own arrays before drawing.
    /// </remarks>
    public List<PointF[]> GetGlyphContours(int glyphIndex) => GetOutline(glyphIndex).Contours;

    /// <summary>The same contours with the box around them.</summary>
    internal GlyphOutline GetOutline(int glyphIndex) => _outlines.TryGetValue(glyphIndex, out GlyphOutline? cached)
        ? cached
        : _outlines.GetOrAdd(glyphIndex, new GlyphOutline(ExtractGlyphContours(glyphIndex)));

    private List<PointF[]> ExtractGlyphContours(int glyphIndex)
    {
        // glyf outlines take precedence; otherwise use CFF (PostScript) outlines.
        if (!HasGlyf)
            return GetCff()?.GetGlyphOutline(glyphIndex) ?? [];

        try
        {
            var result = new List<PointF[]>();
            int remaining = MaxGlyphPoints;
            AppendGlyphContours(glyphIndex, result, 0f, 0f, 1f, 0f, 0f, 1f, 0, ref remaining);
            return result;
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or InvalidDataException)
        {
            // Its data ends too early or contradicts itself. A damaged glyph draws nothing.
            return [];
        }
    }

    private CffFont? GetCff() => _cff.Value;

    private CffFont? ParseCffSafe()
    {
        uint cffOffset = _tables.GetValueOrDefault("CFF ");
        if (cffOffset == 0)
            return null;

        try
        {
            var font = new CffFont(_data, (int)cffOffset, UnitsPerEm);
            return font.Ok ? font : null;
        }
        catch { return null; }
    }

    // ── Glyph outline parsing ─────────────────────────────────────────────

    /// <summary>
    /// The most points a glyph can have, with everything it is made of: a font states the number in 16
    /// bits. Of 500 real fonts, the largest glyph has 1,273. Without a limit, a glyph that names itself
    /// a few hundred times is drawn until the memory is full.
    /// </summary>
    private const int MaxGlyphPoints = 0xFFFF;

    /// <param name="remaining">How many points, contours and components the glyph may still have.</param>
    private void AppendGlyphContours(int glyphIndex, List<PointF[]> output,
        float dx, float dy, float a, float b, float c, float d, int depth, ref int remaining)
    {
        if (depth > 8 || glyphIndex < 0 || glyphIndex >= _numGlyphs || _glyfOffset == 0)
            return;

        uint start = GetGlyphDataOffset(glyphIndex);
        uint end = GetGlyphDataOffset(glyphIndex + 1);
        if (end <= start)
            return; // empty glyph

        int numberOfContours = ReadInt16(start);
        uint p = start + 10; // skip numberOfContours(2) + bbox(8)

        if (numberOfContours < 0)
        {
            AppendCompositeGlyph(p, output, dx, dy, a, b, c, d, depth, ref remaining);
            return;
        }

        // Simple glyph.
        var endPts = new int[numberOfContours];
        for (int i = 0; i < numberOfContours; i++)
        {
            endPts[i] = ReadUInt16(p);
            p += 2;
            if (i > 0 && endPts[i] < endPts[i - 1])
                throw new InvalidDataException("A contour ends before it begins.");
        }

        int numPoints = numberOfContours > 0 ? endPts[numberOfContours - 1] + 1 : 0;
        if (numPoints <= 0)
            return;

        remaining -= numberOfContours + numPoints;

        int instructionLength = ReadUInt16(p);
        p += 2 + (uint)instructionLength;

        // Flags (with repeat compression).
        var flags = new byte[numPoints];
        for (int i = 0; i < numPoints;)
        {
            byte flag = _data[p++];
            flags[i++] = flag;
            if ((flag & 0x08) != 0) // REPEAT_FLAG
            {
                int repeat = _data[p++];
                for (int r = 0; r < repeat && i < numPoints; r++)
                    flags[i++] = flag;
            }
        }

        // X coordinates (deltas).
        var xs = new int[numPoints];
        int x = 0;
        for (int i = 0; i < numPoints; i++)
        {
            byte flag = flags[i];
            if ((flag & 0x02) != 0) // X_SHORT_VECTOR
            {
                int delta = _data[p++];
                x += (flag & 0x10) != 0 ? delta : -delta; // POSITIVE_X_SHORT
            }
            else if ((flag & 0x10) == 0) // not SAME → signed 16-bit delta
            {
                x += ReadInt16(p);
                p += 2;
            }
            xs[i] = x;
        }

        // Y coordinates (deltas).
        var ys = new int[numPoints];
        int y = 0;
        for (int i = 0; i < numPoints; i++)
        {
            byte flag = flags[i];
            if ((flag & 0x04) != 0) // Y_SHORT_VECTOR
            {
                int delta = _data[p++];
                y += (flag & 0x20) != 0 ? delta : -delta; // POSITIVE_Y_SHORT
            }
            else if ((flag & 0x20) == 0)
            {
                y += ReadInt16(p);
                p += 2;
            }
            ys[i] = y;
        }

        // Split into contours and flatten.
        int pointStart = 0;
        for (int ci = 0; ci < numberOfContours; ci++)
        {
            int pointEnd = endPts[ci];
            int count = pointEnd - pointStart + 1;
            if (count > 0)
            {
                var pts = new List<(PointF p, bool on)>(count);
                for (int i = pointStart; i <= pointEnd; i++)
                {
                    float tx = a * xs[i] + c * ys[i] + dx;
                    float ty = b * xs[i] + d * ys[i] + dy;
                    pts.Add((new PointF(tx, ty), (flags[i] & 0x01) != 0));
                }

                var flat = FlattenContour(pts);
                if (flat.Length >= 2)
                    output.Add(flat);
            }
            pointStart = pointEnd + 1;
        }
    }

    private void AppendCompositeGlyph(uint p, List<PointF[]> output,
        float pdx, float pdy, float pa, float pb, float pc, float pd, int depth, ref int remaining)
    {
        const int ARG_1_AND_2_ARE_WORDS = 0x0001;
        const int ARGS_ARE_XY_VALUES = 0x0002;
        const int WE_HAVE_A_SCALE = 0x0008;
        const int MORE_COMPONENTS = 0x0020;
        const int WE_HAVE_AN_X_AND_Y_SCALE = 0x0040;
        const int WE_HAVE_A_TWO_BY_TWO = 0x0080;

        while (true)
        {
            if (--remaining < 0)
                throw new InvalidDataException("The glyph has more points than a glyph can have.");

            int flags = ReadUInt16(p); p += 2;
            int componentGlyph = ReadUInt16(p); p += 2;

            float arg1, arg2;
            if ((flags & ARG_1_AND_2_ARE_WORDS) != 0)
            {
                arg1 = ReadInt16(p); p += 2;
                arg2 = ReadInt16(p); p += 2;
            }
            else
            {
                arg1 = (sbyte)_data[p++];
                arg2 = (sbyte)_data[p++];
            }

            float a = 1f, b = 0f, c = 0f, d = 1f;
            if ((flags & WE_HAVE_A_SCALE) != 0)
            {
                a = d = ReadF2Dot14(p); p += 2;
            }
            else if ((flags & WE_HAVE_AN_X_AND_Y_SCALE) != 0)
            {
                a = ReadF2Dot14(p); p += 2;
                d = ReadF2Dot14(p); p += 2;
            }
            else if ((flags & WE_HAVE_A_TWO_BY_TWO) != 0)
            {
                a = ReadF2Dot14(p); p += 2;
                b = ReadF2Dot14(p); p += 2;
                c = ReadF2Dot14(p); p += 2;
                d = ReadF2Dot14(p); p += 2;
            }

            // Offset (only XY-value args are supported; point matching is ignored).
            float dx = 0f, dy = 0f;
            if ((flags & ARGS_ARE_XY_VALUES) != 0)
            {
                dx = arg1;
                dy = arg2;
            }

            // Compose child transform with parent transform.
            float ca = pa * a + pc * b;
            float cb = pb * a + pd * b;
            float cc = pa * c + pc * d;
            float cd = pb * c + pd * d;
            float cdx = pa * dx + pc * dy + pdx;
            float cdy = pb * dx + pd * dy + pdy;

            AppendGlyphContours(componentGlyph, output, cdx, cdy, ca, cb, cc, cd, depth + 1, ref remaining);

            if ((flags & MORE_COMPONENTS) == 0)
                break;
        }
    }

    private static PointF[] FlattenContour(List<(PointF p, bool on)> raw)
    {
        int len = raw.Count;
        if (len == 0)
            return [];

        // Insert implied on-curve points between consecutive off-curve points.
        var norm = new List<(PointF p, bool on)>(len * 2);
        for (int i = 0; i < len; i++)
        {
            var cur = raw[i];
            norm.Add(cur);
            
            var (p, on) = raw[(i + 1) % len];
            if (!cur.on && !on)
                norm.Add((Midpoint(cur.p, p), true));
        }

        int firstOn = norm.FindIndex(q => q.on);
        if (firstOn < 0)
            return []; // degenerate (all off-curve)

        // Rotate so iteration starts on an on-curve point.
        int count = norm.Count;
        var output = new List<PointF>(count * 4);
        PointF startPoint = norm[firstOn].p;
        output.Add(startPoint);

        int idx = 1;
        PointF last = startPoint;
        while (idx <= count)
        {
            var (p, on) = norm[(firstOn + idx) % count];
            if (on)
            {
                output.Add(p);
                last = p;
                idx++;
            }
            else
            {
                PointF control = p;
                PointF endPoint = norm[(firstOn + idx + 1) % count].p;
                FlattenQuadratic(output, last, control, endPoint);
                last = endPoint;
                idx += 2;
            }
        }

        return [.. output];
    }

    private static void FlattenQuadratic(List<PointF> output, PointF p0, PointF c, PointF p1)
    {
        const int segments = 8;
        for (int i = 1; i <= segments; i++)
        {
            float t = i / (float)segments;
            float mt = 1f - t;
            float x = mt * mt * p0.X + 2f * mt * t * c.X + t * t * p1.X;
            float y = mt * mt * p0.Y + 2f * mt * t * c.Y + t * t * p1.Y;
            output.Add(new PointF(x, y));
        }
    }

    private static PointF Midpoint(PointF a, PointF b) => new((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f);

    // ── Low-level readers (big-endian) ────────────────────────────────────

    /// <summary>Where in the file a glyph's outline begins, and the one before it ends.</summary>
    private uint GetGlyphDataOffset(int glyphIndex) => _glyfOffset + (_longLoca
        ? ReadU32(_data, (int)_locaOffset + (glyphIndex * 4))
        : (uint)ReadUInt16(_locaOffset + (uint)(glyphIndex * 2)) * 2);

    private int ReadUInt16(uint offset) => ReadU16(_data, (int)offset);
    private int ReadInt16(uint offset) => (short)ReadU16(_data, (int)offset);
    private float ReadF2Dot14(uint offset) => (short)ReadU16(_data, (int)offset) / 16384f;

    public static TrueTypeFont? LoadFromFile(string path) => LoadFromFile(path, face: 0);

    internal static TrueTypeFont? LoadFromFile(string path, int face)
    {
        try
        {
            return File.Exists(path) ? Load(File.ReadAllBytes(path), face) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Another face of the collection this one is from. The two share the file's bytes.</summary>
    internal TrueTypeFont? LoadSibling(int face) => Load(_data, face);

    // ── Layout tables: glyph substitution and mark positioning ────────────

    /// <summary>
    /// Apply a single-substitution GSUB feature (e.g. <c>"init"</c>, <c>"medi"</c>,
    /// <c>"fina"</c>, <c>"isol"</c>, <c>"liga"</c>) to one glyph, returning the
    /// substituted glyph or the input glyph when the feature does not apply.
    /// </summary>
    public int ApplySingleSubstitution(string featureTag, int glyph) =>
        GetFeature(featureTag) is { } feature && feature.Singles.TryGetValue(glyph, out int substitute) ? substitute : glyph;

    internal GsubTable.Feature? GetFeature(string tag) => _gsub.Value?.GetFeature(tag);

    /// <summary>
    /// Try to substitute a ligature (GSUB type 4) for the glyph sequence starting
    /// at <paramref name="pos"/> under the given feature (e.g. <c>"rlig"</c>,
    /// <c>"liga"</c>).  On success returns the ligature glyph and the number of
    /// input glyphs it consumes.
    /// </summary>
    public bool TryApplyLigature(string featureTag, IReadOnlyList<int> glyphs, int pos, out int ligature, out int componentCount)
    {
        if (GetFeature(featureTag) is { } feature)
            return feature.TryLigate(glyphs, pos, glyphs.Count, out ligature, out componentCount);

        ligature = componentCount = 0;
        return false;
    }

    /// <summary>Whether <paramref name="glyph"/> is a mark per the GDEF glyph-class table.</summary>
    public bool IsMarkGlyph(int glyph) => _marks.Value is { } marks && marks.Contains(glyph);

    /// <summary>
    /// GPOS mark-to-base (type 4): the offset (font units) to add to a mark glyph
    /// so its attachment anchor coincides with the base glyph's anchor.
    /// </summary>
    public bool TryGetMarkToBaseAnchor(int baseGlyph, int markGlyph, out int dx, out int dy)
    {
        if (_gpos.Value is { } gpos)
            return gpos.TryMarkBase(baseGlyph, markGlyph, out dx, out dy);

        dx = dy = 0;
        return false;
    }

    /// <summary>
    /// GPOS mark-to-mark (type 6): the offset (font units) to attach
    /// <paramref name="attachingMark"/> onto an already-placed <paramref name="baseMark"/>.
    /// </summary>
    public bool TryGetMarkToMarkAnchor(int baseMark, int attachingMark, out int dx, out int dy)
    {
        if (_gpos.Value is { } gpos)
            return gpos.TryMarkMark(baseMark, attachingMark, out dx, out dy);

        dx = dy = 0;
        return false;
    }

    /// <summary>
    /// Reads a layout table, or gives null when the font has none or it cannot be read. Text is then
    /// set without it.
    /// </summary>
    private T? ReadLayoutTable<T>(string tag, Func<LayoutTableReader, T> read) where T : class
    {
        uint table = _tables.GetValueOrDefault(tag);
        if (table == 0)
            return null;

        try { return read(new LayoutTableReader(_data, table)); }
        catch { return null; }
    }
}
