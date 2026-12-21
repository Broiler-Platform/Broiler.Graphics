using System;
using System.Threading.Tasks;

namespace Broiler.Graphics.Rendering;

/// <summary>
/// The thread budget <see cref="BCanvas"/> spends on scanline bands, and the partitioner its
/// primitives go through. Multithreading roadmap item #3 — the port of item #4's partitioner to
/// this copy of the rasterizer.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why bands, and why inside the primitive.</b> Every fill in <see cref="BCanvas"/> is one loop
/// over the rows of a rectangle, which write disjoint pixels and read only state that is fixed for
/// the duration of the call — the clip, the transform, the layer stack and the source bitmap are all
/// settled before the loop starts and none of them is touched until it ends. Splitting the rows is
/// therefore the whole change: no locks, no reordering, and no arithmetic that depends on which rows
/// a thread happens to own.
/// </para>
/// <para>
/// <b>Identical output at any thread count is the point.</b> Each row computes its pixels from the
/// input geometry alone, so a row's result does not depend on whether another row has run yet. The
/// exit gate — a single-threaded setting reproducing the parallel image exactly — is checkable by
/// comparing bytes, which is what <c>RasterBandParallelismTests</c> does.
/// </para>
/// <para>
/// <b>The area threshold is not a micro-optimisation, and this copy's callers are why.</b> A page
/// of text is thousands of glyph fills a few hundred pixels each; handing those to the scheduler
/// would cost more than drawing them. Only a fill large enough to amortise the dispatch is split,
/// so the common small primitive takes exactly the code path it took before — the same loop on the
/// same thread. Item #4's measurement is the evidence: on three of five corpus pages *no* fill
/// reached the threshold, so the feature was inert there rather than slow. The consumers of this
/// copy (<see cref="BImageRenderer"/>, and through it Broiler.UI and the Writer) draw widget
/// chrome and text, which is the same shape.
/// </para>
/// <para>
/// <b>Budget, and who else is spending it.</b> The default is one thread per core, overridable
/// with <c>BROILER_RASTER_THREADS</c> — deliberately the same variable item #4's copy reads, so a
/// host dials down "the managed rasterizer" once rather than once per assembly. A host that
/// already runs several renders at once should set it down accordingly; N workers each spawning N
/// raster threads is N² threads competing for N cores, which is slower than either alone.
/// </para>
/// </remarks>
internal static class BRasterParallelism
{
    /// <summary>Environment variable that overrides the default thread budget.</summary>
    internal const string ThreadsEnvironmentVariable = "BROILER_RASTER_THREADS";

    /// <summary>Environment variable overriding <see cref="MinimumParallelArea"/>.</summary>
    internal const string MinimumAreaEnvironmentVariable = "BROILER_RASTER_MIN_AREA";

    /// <summary>Environment variable overriding <see cref="MinimumBandArea"/>.</summary>
    internal const string MinimumBandAreaEnvironmentVariable = "BROILER_RASTER_MIN_BAND";

    /// <summary>
    /// Pixels a fill must blend before it is split at all, and pixels a single band must be worth.
    /// A fill whose pixels cost more or less than a blend is counted as the pixels that would cost
    /// the same.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>What a split costs is the wake-up.</b> Worker threads that have been idle for a millisecond
    /// take 100 to 150 µs to start on their bands, and between two large fills they usually have
    /// been. A split therefore pays once the fill would keep one thread busy for about 250 µs. At 4 ns
    /// a blend (2.1 GHz Xeon, four cores) that is 65,536 of them. Measured fill by fill it is where
    /// splitting starts to win: at 256×256 for a translucent fill, an image or a large outline, at
    /// 128×128 for a gradient, at a line of some 85 characters for text filled as one shape, and at a
    /// million pixels for an opaque fill, which blends nothing.
    /// </para>
    /// <para>
    /// These were 2,048 and 1,024, carried over from item #4's sweep, while a pixel cost 30 to 65 ns.
    /// They stay settable so the sweep can be re-run when the cost of a pixel changes again; see the
    /// raster-scaling mode of <c>Broiler.Graphics.Benchmarks</c>.
    /// </para>
    /// </remarks>
    internal static int MinimumParallelArea { get; set; } = ReadConfiguredArea(MinimumAreaEnvironmentVariable, 64 * 1024);

    /// <inheritdoc cref="MinimumParallelArea"/>
    internal static int MinimumBandArea { get; set; } = ReadConfiguredArea(MinimumBandAreaEnvironmentVariable, 16 * 1024);

    /// <summary>Environment variable overriding <see cref="MinimumBandCount"/>.</summary>
    internal const string MinimumBandCountEnvironmentVariable = "BROILER_RASTER_MIN_BANDS";

    /// <summary>
    /// Bands a split must be worth before it is taken; a fill that can only be cut this few ways
    /// runs inline instead.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Three, because two is measurably worse than one.</b> On the <c>canvas</c> scene of
    /// <c>--graphics-raster-scaling</c> — thirteen surface-sized fills, 100% of the area splittable,
    /// so the best case band parallelism has — a budget of two threads measured <b>437.7 ms</b>
    /// against <b>362.9 ms</b> for the sequential path, reproducing to a tenth of a millisecond
    /// across separate processes. Three bands measured 297.9 ms and four 270.4 ms, so the loss is
    /// specific to the two-way split and not a general cost of splitting: a fill pays a join at the
    /// end of every band, and cutting one fill in half buys one band's worth of overlap to pay for
    /// it, which on the evidence does not cover the bill.
    /// </para>
    /// <para>
    /// Those figures predate the integer blend. With it, two threads on two cores halve a
    /// full-screen fill, but at a quarter of a million pixels they come out anywhere from 40% faster
    /// to 10% slower than one, so the floor stands.
    /// </para>
    /// <para>
    /// <b>Whose regression this is.</b> On a host with four cores the budget is four and this floor
    /// never fires. It fires on a two-core host, which without it would run <em>slower</em> than
    /// with the parallelism switched off — the one outcome a performance feature must not have. It
    /// is settable so the sweep that chose it can be re-run; <c>1</c> restores the unguarded
    /// behaviour.
    /// </para>
    /// <para>
    /// The sibling partitioner in <c>Broiler.HTML.Image</c> has no such floor and shows the same
    /// inversion where it can be seen (corpus <c>paint</c> page, 660.9 ms at one thread against
    /// 735.7 at two). Fixing it there is a change to a rasterizer whose exit gate is a full WPT run,
    /// so it is recorded as a follow-up rather than folded in here.
    /// </para>
    /// </remarks>
    internal static int MinimumBandCount { get; set; } = ReadConfiguredArea(MinimumBandCountEnvironmentVariable, 3);

    private static int _maxDegreeOfParallelism = ReadConfiguredDegree();

    [ThreadStatic] private static long _inlineFills;
    [ThreadStatic] private static long _splitFills;
    [ThreadStatic] private static long _inlineArea;
    [ThreadStatic] private static long _splitArea;

    /// <summary>
    /// Whether to count what the partitioner decided. Off by default and read once per fill, so the
    /// hot path pays a predictable branch and nothing else.
    /// </summary>
    /// <remarks>
    /// Exists because the interesting question about band parallelism is not how fast a split fill
    /// is — that is arithmetic — but <em>how much of a real render's raster is in fills big enough
    /// to split at all</em>. Without this the answer is a guess, and a scaling table that shows no
    /// speedup cannot distinguish "the threads did not help" from "no fill ever reached the
    /// threshold". Those call for opposite next steps, which is exactly why the counter is here —
    /// and on this copy of the rasterizer it is what turns "the port did nothing" into a claim
    /// about the content rather than about the port.
    /// </remarks>
    internal static bool CollectDiagnostics { get; set; }

    /// <summary>
    /// Fills taken inline, fills split into bands, and the pixel area of each, counted on the
    /// calling thread since the last reset.
    /// </summary>
    /// <remarks>
    /// <b>Per thread, which is also what makes the counters usable.</b> The decision is taken on
    /// the thread that issues the fill — the bands themselves never count — so a thread's totals
    /// describe exactly the renders that thread drove. Process-wide counters would need
    /// interlocked writes on a path that runs thousands of times per render, and would still be
    /// wrong for anyone measuring one render while another test renders alongside it.
    /// </remarks>
    internal static (long InlineFills, long SplitFills, long InlineArea, long SplitArea) Diagnostics =>
        (_inlineFills, _splitFills, _inlineArea, _splitArea);

    /// <summary>Zeroes the calling thread's counters.</summary>
    internal static void ResetDiagnostics()
    {
        _inlineFills = 0;
        _splitFills = 0;
        _inlineArea = 0;
        _splitArea = 0;
    }

    /// <summary>
    /// Maximum threads a single fill may use. <c>1</c> is the sequential rasterizer — not an
    /// approximation of it, the same loop with one band.
    /// </summary>
    internal static int MaxDegreeOfParallelism
    {
        get => _maxDegreeOfParallelism;
        set => _maxDegreeOfParallelism = Math.Max(1, value);
    }

    private static int ReadConfiguredArea(string variable, int fallback)
    {
        string? configured = Environment.GetEnvironmentVariable(variable);
        return !string.IsNullOrWhiteSpace(configured) && int.TryParse(configured, out int area) && area > 0
            ? area
            : fallback;
    }

    private static int ReadConfiguredDegree()
    {
        string? configured = Environment.GetEnvironmentVariable(ThreadsEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured) && int.TryParse(configured, out int threads) && threads > 0)
            return threads;

        if (OperatingSystem.IsBrowser())
            return 1;

        return Environment.ProcessorCount;
    }

    /// <summary>
    /// Runs <paramref name="work"/> over contiguous, inclusive row bands covering
    /// <paramref name="box"/> — in parallel when the fill is large enough and the target tolerates
    /// concurrent pixel writes, inline on the calling thread otherwise.
    /// </summary>
    /// <param name="box">
    /// The pixels to paint. Callers pass the clipped box, not the primitive's nominal one, so a wide
    /// rectangle that is mostly off-surface or clipped away is judged on what it will actually draw.
    /// </param>
    /// <param name="pixelCost">What a pixel of this fill costs, where blending one costs 1.</param>
    /// <param name="concurrentWritesAllowed">
    /// Whether the destination can take pixel writes from several threads. False forces the inline
    /// path.
    /// </param>
    internal static void ForEachBand<TWork>(BPixelBox box, double pixelCost, bool concurrentWritesAllowed, TWork work)
        where TWork : struct, IBandWork
    {
        if (box.IsEmpty)
            return;

        long area = (long)box.Width * box.Height;
        int threads = BandCount(box.Height, area * pixelCost, concurrentWritesAllowed);
        if (CollectDiagnostics)
        {
            if (threads <= 1)
            {
                _inlineFills++;
                _inlineArea += area;
            }
            else
            {
                _splitFills++;
                _splitArea += area;
            }
        }

        if (threads <= 1)
            work.Paint(box.MinY, box.MaxY);
        else
            Split(box, threads, work);
    }

    /// <summary>Apart from its caller so that a fill which is not split does not pay for a closure.</summary>
    private static void Split<TWork>(BPixelBox box, int threads, TWork work) where TWork : struct, IBandWork
    {
        int rowsPerBand = (box.Height + threads - 1) / threads;
        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
            {
                int from = box.MinY + (i * rowsPerBand);
                int to = Math.Min(from + rowsPerBand - 1, box.MaxY);
                if (from <= to)
                    work.Paint(from, to);
            });
    }

    /// <summary>How many bands this fill is worth, which is <c>1</c> whenever it should stay inline.</summary>
    /// <param name="blends">What the whole fill costs, in pixels blended.</param>
    private static int BandCount(int rows, double blends, bool concurrentWritesAllowed)
    {
        if (!concurrentWritesAllowed || _maxDegreeOfParallelism <= 1 || blends < MinimumParallelArea)
            return 1;

        double affordable = blends / Math.Max(1, MinimumBandArea);
        int bands = (int)Math.Min(Math.Min(_maxDegreeOfParallelism, rows), affordable);
        return bands < MinimumBandCount ? 1 : bands;
    }
}

/// <summary>
/// A fill that can be painted a band of rows at a time, several bands at once. It holds what the
/// fill settled before it began and changes none of it. A struct, so that starting a fill allocates
/// nothing: a page of text is thousands of them.
/// </summary>
internal interface IBandWork
{
    /// <summary>Paints the rows from <paramref name="fromY"/> to <paramref name="toY"/>, inclusive.</summary>
    void Paint(int fromY, int toY);
}
