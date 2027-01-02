using Broiler.Graphics.Rendering;
using System;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// The time that a script, a callback or a job runs on one thread. WebGL needs an open turn: the first call
/// in it takes the context to this thread, and the end of the turn lets go of it.
/// </summary>
/// <remarks>
/// <para>
/// A context can be on one thread at a time, and moving it costs more than most calls. So whoever runs the
/// script opens the turn before it and disposes of it afterwards, when its promise jobs have run as well. A turn is for
/// all contexts, and it costs next to nothing if the script does not use any.
/// </para>
/// <para>
/// Turns can lie inside each other. Only the end of the outer one lets go. A turn ends on the thread on
/// which it began, which is why this type cannot be kept in a field or across an <c>await</c>.
/// </para>
/// </remarks>
public readonly ref struct WebGLTurn : IDisposable
{
    [ThreadStatic]
    private static int s_depth;

    private readonly int _depth;
    private readonly bool _isTask;

    private WebGLTurn(int depth, bool isTask)
    {
        _depth = depth;
        _isTask = isTask;
    }

    /// <summary>Whether this thread has an open turn.</summary>
    public static bool IsOpen => s_depth > 0;

    /// <summary>Opens a turn on this thread.</summary>
    public static WebGLTurn Enter() => new(++s_depth, isTask: true);

    /// <summary>
    /// Opens a turn for a single call, for whoever does not know when the script begins and ends. In WebGL 2, some answers
    /// change only between two scripts. So somebody has to call <see cref="WebGL2Context.EndTask"/> when the script is done.
    /// </summary>
    public static WebGLTurn EnterCall() => new(++s_depth, isTask: false);

    /// <summary>Ends the turn, and with it all that were opened inside it. A second call does nothing.</summary>
    public void Dispose()
    {
        if (_depth == 0 || s_depth < _depth)
            return;

        s_depth = _depth - 1;
        if (s_depth > 0)
            return;

        if (BCurrentContext.Owner is WebGLContext context)
            context.Release(_isTask);
        WebGLContext.DisposeOfLeftOver();
    }
}
