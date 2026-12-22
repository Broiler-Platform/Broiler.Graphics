using System;
using System.Buffers;
using System.Drawing;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// Where an outline's points are on the surface. A struct, so that the walk over the points is
/// compiled with it.
/// </summary>
internal interface IPointMap
{
    PointF ToDevice(PointF point);
}

/// <summary>
/// Turns closed polygons into antialiased coverage under the nonzero winding rule: text, triangles
/// and any other outline. Built up once per fill, then read by all of the fill's bands at once.
/// </summary>
/// <remarks>
/// <para>
/// A pixel's coverage is the mean, over four <em>sample lines</em> through its row, of how much of
/// its width the shape covers on that line. Lines are numbered from the top of the surface: line
/// <c>n</c> is at <c>y = (n + 0.5) / 4</c>.
/// </para>
/// <para>
/// A glyph at text size is some hundred edges on some fifty lines, and an edge of it crosses one or
/// two of them or falls between two and crosses none. So an edge is reduced to the lines it crosses
/// as it is added, and dropped if there are none; and a scan starts each edge on its first line and
/// lets go of it after its last, so no line is tested against an edge that does not cross it.
/// </para>
/// </remarks>
internal sealed class BContourFiller
{
    private const int LinesPerRow = 4;

    /// <summary>One side of a polygon, crossing the lines from <c>First</c> up to, not including, <c>End</c>.</summary>
    private readonly record struct Edge(int First, int End, float X, float Y, float DeltaX, float DeltaY, int Winding);

    private Edge[] _edges = [];
    private int _count;
    private float _minX, _minY, _maxX, _maxY;

    public void Begin()
    {
        _count = 0;
        _minX = _minY = float.PositiveInfinity;
        _maxX = _maxY = float.NegativeInfinity;
    }

    /// <summary>Adds one closed polygon.</summary>
    public void Add<TMap>(PointF[] polygon, TMap map) where TMap : struct, IPointMap
    {
        if (polygon.Length == 0)
            return;

        if (_edges.Length < _count + polygon.Length)
            Array.Resize(ref _edges, Math.Max(Math.Max(256, _edges.Length * 2), _count + polygon.Length));

        PointF from = map.ToDevice(polygon[^1]);
        int fromLine = FirstLineFrom(from.Y);
        foreach (PointF point in polygon)
        {
            PointF to = map.ToDevice(point);
            int toLine = FirstLineFrom(to.Y);
            _minX = Math.Min(_minX, to.X);
            _minY = Math.Min(_minY, to.Y);
            _maxX = Math.Max(_maxX, to.X);
            _maxY = Math.Max(_maxY, to.Y);

            if (fromLine < toLine)
                _edges[_count++] = new Edge(fromLine, toLine, from.X, from.Y, to.X - from.X, to.Y - from.Y, 1);
            else if (toLine < fromLine)
                _edges[_count++] = new Edge(toLine, fromLine, from.X, from.Y, to.X - from.X, to.Y - from.Y, -1);

            from = to;
            fromLine = toLine;
        }
    }

    /// <summary>The first line at or below a height. In double, where the arithmetic is exact.</summary>
    private static int FirstLineFrom(float y) => (int)Math.Ceiling((y * (double)LinesPerRow) - 0.5);

    /// <summary>
    /// What a pixel of a box costs to fill from this shape, where blending one costs 1. Following a
    /// side down its lines costs about as much as sixteen blends, which in text is most of the work.
    /// </summary>
    public double PixelCost(BPixelBox box) => 1 + (16.0 * _count / ((double)box.Width * box.Height));

    /// <summary>Holds every pixel the shape covers any of.</summary>
    public BPixelBox Bounds => _count == 0 ? BPixelBox.Empty : BPixelBox.Touching(_minX, _minY, _maxX, _maxY);

    /// <summary>Starts at the top row of a band.</summary>
    public Scanner Scan(BPixelBox band) => new(this, band);

    /// <summary>Walks down the rows of a band. Each band has its own, and only reads the shape.</summary>
    public ref struct Scanner
    {
        private readonly record struct Crossing(float X, int Winding, int Edge);

        private readonly ReadOnlySpan<Edge> _edges;
        private readonly int _left;
        private readonly int _width;
        private readonly int _firstLine;
        private int _line;

        private readonly float[] _coverage;
        private readonly int[] _links;
        private readonly Crossing[] _crossings;

        // The edges that start on each line of the band, as chains: a line's first edge, and after
        // each edge the next one.
        private readonly Span<int> _starting;
        private readonly Span<int> _following;

        // The edges crossing the current line, from left to right.
        private readonly Span<Crossing> _crossing;
        private readonly Span<Crossing> _joining;
        private int _count;

        /// <summary>
        /// How many crossings may still move to let others in before the line is sorted instead. A line of
        /// text needs a few hundred moves, and one of 2,000 Chinese characters 24,000. A shape with ten
        /// thousand edges in no order would need millions, on every line.
        /// </summary>
        private int _moves;

        private const int MaxMoves = 100_000;

        public Scanner(BContourFiller shape, BPixelBox band)
        {
            ReadOnlySpan<Edge> edges = shape._edges.AsSpan(0, shape._count);
            _edges = edges;
            _left = band.MinX;
            _width = band.Width;
            _firstLine = _line = band.MinY * LinesPerRow;

            int lines = band.Height * LinesPerRow;
            _coverage = ArrayPool<float>.Shared.Rent(_width);
            _links = ArrayPool<int>.Shared.Rent(lines + edges.Length);
            _starting = _links.AsSpan(0, lines);
            _following = _links.AsSpan(lines, edges.Length);
            _crossings = ArrayPool<Crossing>.Shared.Rent(edges.Length * 2);
            _crossing = _crossings.AsSpan(0, edges.Length);
            _joining = _crossings.AsSpan(edges.Length, edges.Length);

            // Last edge first, so that a chain runs in the order the edges were added, which for a
            // line of text is nearly the order they are wanted in.
            _starting.Fill(-1);
            for (int i = edges.Length - 1; i >= 0; i--)
            {
                int line = Math.Max(edges[i].First, _firstLine) - _firstLine;
                if (line < lines && edges[i].End > _firstLine)
                {
                    _following[i] = _starting[line];
                    _starting[line] = i;
                }
            }
        }

        public readonly void Dispose()
        {
            ArrayPool<float>.Shared.Return(_coverage);
            ArrayPool<int>.Shared.Return(_links);
            ArrayPool<Crossing>.Shared.Return(_crossings);
        }

        /// <summary>
        /// The coverage of the next row's pixels, from the band's first column on. Adding up spans
        /// can take it a hair past 1.
        /// </summary>
        public ReadOnlySpan<float> NextRow()
        {
            Span<float> coverage = _coverage.AsSpan(0, _width);
            coverage.Clear();
            float row = _line / LinesPerRow;
            for (int i = 0; i < LinesPerRow; i++, _line++)
            {
                MoveToLine(row + ((i + 0.5f) / LinesPerRow));

                int winding = 0;
                for (int crossing = 0; crossing < _count - 1; crossing++)
                {
                    winding += _crossing[crossing].Winding;
                    if (winding != 0)
                        Cover(coverage, _left, _crossing[crossing].X, _crossing[crossing + 1].X);
                }
            }

            return coverage;
        }

        /// <summary>Finds the crossings of the current line, in order, from those of the line above.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void MoveToLine(float y)
        {
            // Edges seldom change places from one line to the next, so those that go on are nearly in
            // order already. So are those that start here, which come in the order of the text.
            int staying = 0;
            _moves = MaxMoves;
            for (int i = 0; i < _count; i++)
            {
                int edge = _crossing[i].Edge;
                if (_edges[edge].End > _line)
                    Insert(_crossing, staying++, edge, y);
            }

            if (_moves < 0)
                Sort(_crossing[..staying]);

            int joining = 0;
            _moves = MaxMoves;
            for (int edge = _starting[_line - _firstLine]; edge >= 0; edge = _following[edge])
                Insert(_joining, joining++, edge, y);

            if (_moves < 0)
                Sort(_joining[..joining]);

            // The two are put together in one pass, from the right. Moving each newcomer into place on
            // its own would shift half a line of text for every edge.
            _count = staying + joining;
            for (int i = _count - 1; joining > 0; i--)
            {
                _crossing[i] = staying > 0 && _crossing[staying - 1].X > _joining[joining - 1].X
                    ? _crossing[--staying]
                    : _joining[--joining];
            }
        }

        /// <summary>
        /// Puts an edge's crossing in its place among the first <paramref name="count"/>, which are in order.
        /// Not after too many moves: then it stays where it gets to.
        /// </summary>
        private void Insert(Span<Crossing> crossings, int count, int index, float y)
        {
            ref readonly Edge edge = ref _edges[index];
            float x = edge.X + ((y - edge.Y) / edge.DeltaY * edge.DeltaX);
            for (; count > 0 && crossings[count - 1].X > x && --_moves >= 0; count--)
                crossings[count] = crossings[count - 1];
            crossings[count] = new Crossing(x, edge.Winding, index);
        }

        private static void Sort(Span<Crossing> crossings) =>
            crossings.Sort(static (left, right) => left.X.CompareTo(right.X));

        /// <summary>Adds one line's share of the pixels between two crossings.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Cover(Span<float> coverage, int left, float from, float to)
        {
            const float whole = 1f / LinesPerRow;

            // Confined to the band's columns, which are never negative: a cast rounds down.
            from = Math.Max(from, left);
            to = Math.Min(to, left + coverage.Length);
            if (!(from < to))
                return;

            int first = (int)from;
            int last = (int)Math.Ceiling(to) - 1;
            if (first == last)
            {
                coverage[first - left] += (to - from) * whole;
                return;
            }

            coverage[first - left] += (first + 1 - from) * whole;
            foreach (ref float pixel in coverage[(first + 1 - left)..(last - left)])
                pixel += whole;
            coverage[last - left] += (to - last) * whole;
        }
    }
}
