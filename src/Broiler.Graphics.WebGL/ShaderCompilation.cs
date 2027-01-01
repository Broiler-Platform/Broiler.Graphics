using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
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
/// take its time as well. All of this happens on the thread of the context.
/// </summary>
/// <param name="capturesSeparately">Whether transform feedback fills a buffer for each variable.</param>
internal sealed class PendingLink(ShaderCompilation vertex, ShaderCompilation fragment, GlslLinkRequest request, bool capturesSeparately)
{
    private LinkedProgram? _linked;
    private string _log = "";
    private bool _isBegun;

    /// <summary>Whether the page has linked the program again in the meantime, or has deleted it.</summary>
    public bool IsAbandoned { get; private set; }

    /// <summary>Gives the program to the driver if both shaders are through the front end.</summary>
    /// <param name="waits">Whether to wait for that.</param>
    /// <returns>Whether the driver has it, or there is nothing for the driver to do.</returns>
    public bool TryBegin(GlesFunctions gl, GlslResources resources, bool waits = false)
    {
        if (_isBegun || IsAbandoned)
            return true;
        if (!waits && !(vertex.IsDone && fragment.IsDone))
            return false;

        _isBegun = true;
        GlslProgram program = GlslFrontEnd.Link(vertex.Result, fragment.Result, resources, request);
        if (program.IsLinked)
            _linked = LinkedProgram.Begin(gl, program, capturesSeparately);
        else
            _log = program.InfoLog;
        return true;
    }

    /// <summary>Whether the result is there. A driver that cannot say so has it at once, or makes others wait for it.</summary>
    /// <param name="driverKnows">Whether the driver answers this question.</param>
    public bool IsDone(GlesFunctions gl, GlslResources resources, bool driverKnows) =>
        TryBegin(gl, resources) && (_linked is null || !driverKnows || _linked.IsDone());

    /// <summary>Waits for the result. It is null if the link has failed, and then the log says why.</summary>
    public LinkedProgram? Finish(GlesFunctions gl, GlslResources resources, out string log)
    {
        TryBegin(gl, resources, waits: true);
        log = _log;
        return _linked is not null && _linked.TryFinish(out log) ? _linked : null;
    }

    /// <summary>Nobody will need the result any more.</summary>
    public void Abandon()
    {
        IsAbandoned = true;
        _linked?.Delete();
    }
}
