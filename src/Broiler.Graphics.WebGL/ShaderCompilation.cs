using Broiler.Graphics.WebGL.Glsl;
using System;
using System.Threading;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// A shader on its way through the front end. Another thread does the work, or whoever needs the result before that thread has
/// begun.
/// </summary>
internal sealed class ShaderCompilation
{
    /// <summary>
    /// How many shaders of the whole process other threads have to do at a time. A page can ask for any number, and the
    /// application has other work for its threads. With more of them, the page has to wait, so it cannot ask faster than
    /// somebody works.
    /// </summary>
    private static readonly int s_most = Math.Max(Environment.ProcessorCount - 1, 1);

    private static int s_open;

    private readonly Lazy<GlslTranslation> _result;
    private volatile bool _isDone;

    private ShaderCompilation(GlslStage stage, string source, GlslExtensions extensions, GlslResources resources) => _result = new Lazy<GlslTranslation>(() =>
    {
        try
        {
            return GlslFrontEnd.Translate(stage, source, extensions, resources);
        }
        finally
        {
            _isDone = true;
        }
    });

    /// <summary>Whether nobody has to wait for the result any more.</summary>
    public bool IsDone => _isDone;

    /// <summary>What came of it. This waits until it is done.</summary>
    public GlslTranslation Result => _result.Value;

    public static ShaderCompilation Start(GlslStage stage, string source, GlslExtensions extensions, GlslResources resources)
    {
        var compilation = new ShaderCompilation(stage, source, extensions, resources);
        if (Interlocked.Increment(ref s_open) <= s_most)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static compilation => compilation.DoForOthers(), compilation, preferLocal: false);
            return compilation;
        }

        Interlocked.Decrement(ref s_open);
        _ = compilation.Result;
        return compilation;
    }

    private void DoForOthers()
    {
        try
        {
            _ = Result;
        }
        catch (Exception)
        {
            // Whoever asks for the result gets the same exception, and can do something about it.
        }
        finally
        {
            Interlocked.Decrement(ref s_open);
        }
    }
}

/// <summary>
/// A link whose result nobody has needed yet. When both shaders are through the front end, it is up to the driver, and that may
/// take its time as well.
/// </summary>
/// <param name="request">What the page wanted when it called <c>linkProgram</c>.</param>
internal sealed class PendingLink(ShaderCompilation vertex, ShaderCompilation fragment, GlslLinkRequest request)
{
    /// <summary>Whether transform feedback fills a buffer for each variable.</summary>
    public bool CapturesSeparately => request.CapturesSeparately;

    /// <summary>Whether both shaders are through the front end.</summary>
    public bool IsReady => vertex.IsDone && fragment.IsDone;

    /// <summary>Whether it has left the front end, one way or the other.</summary>
    public bool IsBegun { get; private set; }

    /// <summary>What the driver has of it, or null if the front end has found a mistake.</summary>
    public LinkedProgram? Linked { get; private set; }

    /// <summary>Why it has failed, if that was in the front end.</summary>
    public string Log { get; private set; } = "";

    /// <summary>Puts the shaders together. This waits for them.</summary>
    /// <param name="giveToDriver">What to do if they fit.</param>
    public void Begin(GlslResources resources, Func<GlslProgram, LinkedProgram> giveToDriver)
    {
        if (IsBegun)
            return;

        IsBegun = true;
        GlslProgram program = GlslFrontEnd.Link(vertex.Result, fragment.Result, resources, request);
        if (program.IsLinked)
            Linked = giveToDriver(program);
        else
            Log = program.InfoLog;
    }

    /// <summary>The page has linked the program again or has deleted it, so nobody will need the result any more.</summary>
    public void Abandon()
    {
        IsBegun = true;
        Linked?.Delete();
    }
}
