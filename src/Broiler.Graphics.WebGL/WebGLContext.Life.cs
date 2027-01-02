using Broiler.Graphics.Rendering;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Threads, errors, and the ways in which a context ends and begins again.
public partial class WebGLContext
{
    private const uint ContextLostWebGL = 0x9242;

    /// <summary>Contexts that nobody has any more. The next turn that ends disposes of them, whichever thread it is on.</summary>
    private static readonly ConcurrentQueue<WebGLContext> s_leftOver = [];

    private readonly List<uint> _errors = [];

    /// <summary>
    /// Held while the context goes to a thread or leaves it, so that nobody takes it away in between. The
    /// operations themselves need no lock. No event may be raised while it is held.
    /// </summary>
    private readonly object _ownership = new();

    private NativeContext _native;

    /// <summary>The thread on which the context is current, or 0.</summary>
    private int _currentThread;

    /// <summary>
    /// The thread that has the context only for a moment, or 0. It copies the picture, or it restores the context.
    /// A script on another thread can wait for that.
    /// </summary>
    private int _borrower;

    /// <summary>Why the context was lost while somebody had borrowed it. The host hears of it afterwards.</summary>
    private string? _unsaidLoss;

    private int _life = 1;

    /// <summary>The size that the drawing buffer should have. It can change while the context is lost.</summary>
    private (int Width, int Height) _canvasSize;

    private bool _isLostByPage;

    /// <summary>Whether the page wants the context back.</summary>
    private bool _canBeRestored;

    /// <summary>Whether the host has been asked to restore the context, and has not done it yet.</summary>
    private bool _isToBeRestored;

    /// <summary>
    /// Counts the scripts that have used the context. What a page asked the graphics card in one of them, it learns in a
    /// later one (WebGL 2.0, 6.23 and 6.39).
    /// </summary>
    private protected long _task = 1;

    /// <summary>The operation that ran last, for <see cref="AsksDriverAlways"/>.</summary>
    private string _lastOperation = "";

    /// <summary>
    /// Nobody has the context any more. In an open turn, its thread still has it, so it is not current anywhere. But
    /// finalizers have a thread of their own, and on that one not every driver can destroy it.
    /// </summary>
    ~WebGLContext() => s_leftOver.Enqueue(this);

    /// <summary>
    /// Raised when the context is lost. In a browser, the page then gets the event <c>webglcontextlost</c>. If it
    /// prevents the default, the host calls <see cref="AllowRestoring"/>.
    /// </summary>
    public event Action? Lost;

    /// <summary>
    /// Raised when it is time to restore the context. If the page has given it up itself, that is when it calls
    /// <c>restoreContext</c>. Otherwise it is soon after <see cref="AllowRestoring"/>, or later if there are too many
    /// contexts now. The host calls <see cref="TryRestore"/>, though not from here, because that is only allowed once the
    /// script is done.
    /// </summary>
    public event Action? RestoringRequested;

    /// <summary>
    /// <c>isContextLost</c>: whether the driver has taken the context away, or somebody has given it up. From
    /// then on the operations do nothing and answer nothing.
    /// </summary>
    public bool IsContextLost { get; private set; }

    /// <summary>
    /// Whether the driver is asked after every operation if it had to refuse something. It never should. This
    /// costs time, so only debug builds and tests do it.
    /// </summary>
    internal static bool AsksDriverAlways { get; set; }
#if DEBUG
        = true;
#endif

    /// <summary>
    /// How often the context has been restored, plus one. Objects of an earlier life are of no use, and those
    /// that are created while the context is lost have the life 0.
    /// </summary>
    internal int Life => IsContextLost ? 0 : _life;

    /// <summary>A number that grows with every turn of any context. The context with the smallest one is the oldest.</summary>
    internal long LastUse { get; private set; }

    /// <summary>
    /// <c>loseContext</c> of <c>WEBGL_lose_context</c>: gives up the context and everything in it. A page can do
    /// this to free memory, or to see whether it gets along with a loss.
    /// </summary>
    public void LoseContext()
    {
        const string Operation = "loseContext";
        if (IsContextLost)
            Fail(GL_INVALID_OPERATION, Operation, "The context is lost already.");
        else if (Begin() && HasAskedFor(WebGLExtensions.LoseContext, Operation))
            Lose(isByPage: true, "The page has called loseContext.");
    }

    /// <summary>
    /// <c>restoreContext</c> of <c>WEBGL_lose_context</c>. The context comes back later, when the host has called
    /// <see cref="TryRestore"/>.
    /// </summary>
    public void RestoreContext()
    {
        const string Operation = "restoreContext";
        if (!IsContextLost)
            Fail(GL_INVALID_OPERATION, Operation, "The context is not lost.");
        else if (!_isLostByPage)
            Fail(GL_INVALID_OPERATION, Operation, "The context was not lost with loseContext.");
        else if (!_canBeRestored)
            Fail(GL_INVALID_OPERATION, Operation, "The page has not prevented the default of webglcontextlost.");
        else if (!_isToBeRestored)
            RequestRestoring();
    }

    /// <summary>
    /// To be called by the host after the page has heard of the loss and wants the context back. In a browser, it
    /// says so by preventing the default of the event.
    /// </summary>
    public void AllowRestoring()
    {
        if (!IsContextLost || _isDisposed)
            return;

        _canBeRestored = true;
        if (!_isLostByPage && _budget.HasRoomFor(this))
            RequestRestoring();
    }

    /// <summary>Disposes of the contexts that nobody has any more.</summary>
    internal static void DisposeOfLeftOver()
    {
        while (s_leftOver.TryDequeue(out WebGLContext? context))
            context.Dispose();
    }

    /// <summary>The page wants the context back, and there is room for it.</summary>
    internal void RequestRestoring()
    {
        // Somebody on another thread can have disposed of it a moment ago.
        if (_isDisposed)
            return;

        _isToBeRestored = true;
        RestoringRequested?.Invoke();
    }

    /// <summary>
    /// Gives a lost context a new life: a new drawing buffer, and all values as at the beginning. Objects from
    /// before stay lost. In a browser, the page then gets the event <c>webglcontextrestored</c>.
    /// </summary>
    /// <param name="diagnostic">Why it did not work, for a log. The host can try again later.</param>
    public bool TryRestore(out string diagnostic)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (!IsContextLost)
            throw new InvalidOperationException("The context is not lost.");
        if (!_device.Driver.TryCreateContext(_device.IsRobust, out NativeContext native, out diagnostic))
            return false;

        lock (_ownership)
        {
            _native = native;
            _life++;
            _errors.Clear();
            LastUse = WebGLDevice.NextUse();
            IsContextLost = false;

            // Nobody else can have it before it is ready, such as somebody who paints.
            _borrower = Environment.CurrentManagedThreadId;
        }

        try
        {
            _budget.Add(this);
            if (TryInitialize(_canvasSize.Width, _canvasSize.Height, out diagnostic))
                return true;

            lock (_ownership)
                GiveUp(isByPage: false);
            return false;
        }
        finally
        {
            EndBorrowing();
        }
    }

    /// <summary>Loses the context to make room for others, unless a script is using it on another thread.</summary>
    internal bool TryLoseForOthers()
    {
        lock (_ownership)
        {
            if (_currentThread != 0 && _currentThread != Environment.CurrentManagedThreadId)
                return false;
            if (IsContextLost)
                return true;

            GiveUp(isByPage: false);
        }

        SayLost("There are too many contexts, and this one was not used for the longest time.");
        return true;
    }

    // ---- threads -----------------------------------------------------------------------------------

    /// <summary>
    /// Every operation starts here. If the answer is true, the context is current on this thread. If it is
    /// false, the context is lost, and the operation has to do nothing.
    /// </summary>
    private protected bool Begin([CallerMemberName] string operation = "")
    {
        if (_currentThread != Environment.CurrentManagedThreadId && !TryMakeCurrent())
            return false;
        if (AsksDriverAlways)
            AskDriver(operation);
        return true;
    }

    private bool TryMakeCurrent()
    {
        if (IsContextLost)
            return false;

        string diagnostic;
        lock (_ownership)
        {
            WaitForBorrower();
            if (_currentThread != 0)
                throw InUseElsewhere();
            if (!WebGLTurn.IsOpen)
                throw new InvalidOperationException("WebGL needs an open turn on this thread. Call WebGLTurn.Enter() before the script or the calls, and dispose of it afterwards.");
            if (IsContextLost)
                return false;
            if (_device.Driver.TryMakeCurrent(_native, out diagnostic))
            {
                TookThread();
                DeleteAbandoned();
                BeginLinks();
                return true;
            }
        }

        Lose(isByPage: false, diagnostic);
        return false;
    }

    /// <summary>
    /// To be called if something else has run on this thread in the middle of an operation. Should that have made another
    /// context current, or none, then this takes the thread back. Otherwise the rest of the operation would go to the wrong
    /// place, or nowhere, and from then on the core would be wrong about what the driver knows: a page could make it read
    /// memory that is none of the page's business. If the answer is false, the context is lost.
    /// </summary>
    private bool TryGoOn()
    {
        if (_currentThread == Environment.CurrentManagedThreadId)
            return true;
        if (IsContextLost)
            return false;

        string diagnostic;
        lock (_ownership)
        {
            WaitForBorrower();
            if (_currentThread != 0)
                throw InUseElsewhere();
            if (IsContextLost)
                return false;
            if (_device.Driver.TryMakeCurrent(_native, out diagnostic))
            {
                TookThread();
                return true;
            }
        }

        Lose(isByPage: false, diagnostic);
        return false;
    }

    private void TookThread()
    {
        BCurrentContext.Changed(this);
        _currentThread = Environment.CurrentManagedThreadId;
        LastUse = WebGLDevice.NextUse();
    }

    /// <summary>Lets go of the thread. The next operation takes one again.</summary>
    /// <param name="endsTask">Whether the script is done that had the context.</param>
    internal void Release(bool endsTask)
    {
        if (endsTask)
            _task++;
        if (AsksDriverAlways)
            AskDriver("");

        // Now is the time to find out whether something has made the graphics card start anew.
        bool wasReset = _device.IsRobust && _gl.GetGraphicsResetStatus() != GL_NO_ERROR;
        lock (_ownership)
            LetGo();
        if (wasReset)
            Lose(isByPage: false, "The graphics card was reset.");
    }

    private void LetGo()
    {
        _device.Driver.ReleaseCurrent();
        BCurrentContext.Changed(null);
    }

    /// <summary>
    /// Takes the context for a moment. A script that has it on another thread goes first, and then the answer is
    /// false. One that wants it after this waits until <see cref="EndBorrowing"/>.
    /// </summary>
    private bool TryBorrow(out bool wasCurrent)
    {
        lock (_ownership)
        {
            int thread = Environment.CurrentManagedThreadId;
            wasCurrent = _currentThread == thread;
            if (IsContextLost || _borrower != 0 || (_currentThread != 0 && !wasCurrent))
                return false;

            _borrower = thread;
            return true;
        }
    }

    private void EndBorrowing()
    {
        string? loss = _unsaidLoss;
        _unsaidLoss = null;
        lock (_ownership)
        {
            _borrower = 0;
            Monitor.PulseAll(_ownership);
        }

        if (loss is null)
            return;

        SayLost(loss);
        _budget.OfferRoom();
    }

    /// <summary>Waits until nobody on another thread has borrowed the context. The lock is held, except for that time.</summary>
    private void WaitForBorrower()
    {
        while (_borrower != 0 && _borrower != Environment.CurrentManagedThreadId)
            Monitor.Wait(_ownership);
    }

    /// <summary>
    /// Somebody else on this thread, such as a presenter, has made another context current, or this one was
    /// released. The next operation notices.
    /// </summary>
    void IBCurrentContextOwner.CurrentContextLost() => _currentThread = 0;

    private static InvalidOperationException InUseElsewhere() =>
        new("A turn on another thread is using this WebGL context. That turn has to end first.");

    // ---- losing ------------------------------------------------------------------------------------

    private void Lose(bool isByPage, string diagnostic)
    {
        // Whoever cannot go on for that reason has nothing new to say.
        if (IsContextLost)
            return;

        lock (_ownership)
            GiveUp(isByPage);

        // Whoever hears of this may do something with the context. Others may do so at the same time, and they
        // would wait forever if it were still borrowed.
        if (_borrower == Environment.CurrentManagedThreadId)
            _unsaidLoss = diagnostic;
        else
        {
            SayLost(diagnostic);
            _budget.OfferRoom();
        }
    }

    private void SayLost(string diagnostic)
    {
        Say(ContextLostWebGL, "WebGL", diagnostic);
        Lost?.Invoke();
    }

    /// <summary>
    /// From now on nothing works, and a script that asks for the error learns why. The driver's context goes at
    /// once, and with it all memory.
    /// </summary>
    private void GiveUp(bool isByPage)
    {
        if (IsContextLost)
            return;

        IsContextLost = true;
        _isLostByPage = isByPage;
        _canBeRestored = _isToBeRestored = false;
        _errors.Clear();
        _errors.Add(ContextLostWebGL);

        // The page has to ask for extensions again, except for the one with which it can restore the context.
        _extensions = (_extensions & WebGLExtensions.LoseContext) | WebGLExtension.PartOf(IsWebGL2);
        foreach (WebGLExtensions flag in _extensionObjects.Keys)
        {
            if (flag != WebGLExtensions.LoseContext)
                _extensionObjects.Remove(flag);
        }

        // If the thread has another context, its next operation takes the thread back.
        if (HasOpenQueries && (_currentThread != 0 || _device.Driver.TryMakeCurrent(_native, out _)))
        {
            BCurrentContext.Changed(this);
            EndOpenQueries();
            LetGo();
        }
        else if (_currentThread != 0)
            LetGo();
        _device.Driver.DestroyContext(_native);
        _native = default;
        _budget.Remove(this);
        _budget.Return(_bytesInUse);
        _bytesInUse = 0;
        _drawingBufferCharge = 0;
        _abandoned.Clear();
        _waitingLinks.Clear();
        ForgetOwnObjects();
        _ownFramebuffer = 0;
        _blackTextures.Clear();
        _driverUnpack = new PixelStore();
        _wasPresented = false;
        ThereIsAnotherPicture();
    }

    /// <summary>What a context for WebGL 2 has made for itself is gone with the driver's context.</summary>
    private protected virtual void ForgetOwnObjects()
    {
    }

    /// <summary>
    /// Whether the driver waits for the end of a query. Mesa's software driver frees such a query together with its context,
    /// but its threads may still be drawing, and then they write into memory that belongs to somebody else by now.
    /// </summary>
    private protected virtual bool HasOpenQueries => false;

    private protected virtual void EndOpenQueries()
    {
    }

    // ---- errors ------------------------------------------------------------------------------------

    private protected void Fail(uint error, string operation, string reason)
    {
        if (!_errors.Contains(error))
            _errors.Add(error);
        Say(error, operation, reason);
    }

    private void Say(uint error, string operation, string reason) =>
        ErrorRecorded?.Invoke($"{NameOf(error)}: {operation}: {reason}");

    /// <summary>
    /// Takes over the errors that the driver has. Whoever wants to know how its own commands went has to do
    /// this first, so that an error of the page does not get lost.
    /// </summary>
    private protected void KeepDriverErrors()
    {
        // A driver that has lost its context may answer with an error forever.
        for (int i = 0; i < 8 && _gl.GetError() is var error and not GL_NO_ERROR; i++)
            Fail(error, "WebGL", DriverReport);
    }

    /// <summary>Asks whether the operation before this one has made the driver refuse something.</summary>
    private void AskDriver(string next)
    {
        string last = _lastOperation;
        _lastOperation = next;
        uint error = _gl.GetError();
        if (error == GL_NO_ERROR)
            return;

        // To run out of memory is no mistake.
        Fail(error, last, DriverReport);
        Debug.Assert(error == GL_OUT_OF_MEMORY, $"{last} made the driver refuse something: {NameOf(error)}.");
    }

    private static string NameOf(uint error) => error switch
    {
        GL_INVALID_ENUM => "INVALID_ENUM",
        GL_INVALID_VALUE => "INVALID_VALUE",
        GL_INVALID_OPERATION => "INVALID_OPERATION",
        GL_INVALID_FRAMEBUFFER_OPERATION => "INVALID_FRAMEBUFFER_OPERATION",
        GL_OUT_OF_MEMORY => "OUT_OF_MEMORY",
        ContextLostWebGL => "CONTEXT_LOST_WEBGL",
        _ => $"0x{error:X}",
    };
}
