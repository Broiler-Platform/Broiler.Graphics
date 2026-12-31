using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Broiler.Graphics.WebGpu;

/// <summary>Takes results back to the thread of the page, through its host.</summary>
/// <remarks>
/// No result is there when a call returns, even if it is known by then. All of them come later, in the order in which they became
/// ready, and the host is called once for all that are. Other threads only ask for that call. What there is to do is found out on the
/// thread of the page, so nothing else in the core has to be safe for more than one thread.
/// </remarks>
/// <param name="look">Looks for results that have become ready, and adds them. This comes first in each call of the host.</param>
internal sealed class ResultQueue(IGpuHost host, Action look)
{
    private readonly HashSet<PendingResult> _expected = [];

    // These are used by all threads.
    private readonly Lock _lock = new();
    private readonly Queue<Action> _ready = new();
    private Action? _run;
    private bool _isPosted;
    private bool _isLooking;
    private bool _isClosed;

    /// <summary>Begins a result that will be there at some time.</summary>
    /// <param name="mayNeverCome">
    /// Whether it may never come, as the loss of a device. The host is not to wait for it then. It is not even remembered in here, because
    /// whoever awaits the loss of a device often holds the device too, and then that could never be collected.
    /// </param>
    public PendingResult<T> Begin<T>(bool mayNeverCome = false)
    {
        var result = new PendingResult<T>(this);
        if (_isClosed)
        {
            result.Cancel();
        }
        else if (!mayNeverCome)
        {
            Expect(result);
        }

        return result;
    }

    /// <summary>Has the host wait for a result. For one that might never come, this is called when it is certain that it does, and before it is there.</summary>
    public void Expect(PendingResult result)
    {
        _expected.Add(result);
        host.ExpectedResultsChanged(+1);
    }

    /// <summary>A result that is known already. It is there at once only if the host is gone.</summary>
    public Task<T> Return<T>(T value)
    {
        if (_isClosed)
            return Task.FromResult(value);

        PendingResult<T> result = Begin<T>();
        result.Set(value);
        return result.Task;
    }

    /// <summary>A failure that is known already.</summary>
    public Task<T> Fail<T>(Exception exception)
    {
        if (_isClosed)
            return Task.FromException<T>(exception);

        PendingResult<T> result = Begin<T>();
        result.Fail(exception);
        return result.Task;
    }

    /// <summary>Has something done on the thread of the page, after everything that was added before. Any thread may call this.</summary>
    public void Add(Action action)
    {
        lock (_lock)
        {
            if (_isClosed)
                return;

            _ready.Enqueue(action);
            // What is added while this looks for results still comes with the same call.
            if (!_isLooking)
                CallBack();
        }
    }

    /// <summary>Has the host call back, unless it is about to anyway. Any thread may call this, and finalizers do.</summary>
    public void CallBack()
    {
        lock (_lock)
        {
            if (_isClosed || _isPosted)
                return;

            _isPosted = true;
            host.Post(_run ??= Run);
        }
    }

    /// <summary>Hands a result over. Any thread may call this.</summary>
    public void Deliver(PendingResult result, Action settle) => Add(() =>
    {
        if (_expected.Remove(result))
            host.ExpectedResultsChanged(-1);
        settle();
    });

    /// <summary>Lets go of the host. When this returns, no thread is giving it anything to run, and none ever will again. What was ready is dropped.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _isClosed = true;
            _ready.Clear();
        }
    }

    /// <summary>Cancels the results that were sure to come, so that nobody waits for them forever, and neither does the host.</summary>
    public void Cancel()
    {
        if (_expected.Count == 0)
            return;

        PendingResult[] results = [.. _expected];
        _expected.Clear();
        host.ExpectedResultsChanged(-results.Length);
        foreach (PendingResult result in results)
            result.Cancel();
    }

    /// <summary>What the host runs.</summary>
    private void Run()
    {
        lock (_lock)
        {
            _isPosted = false;
            _isLooking = true;
        }

        try
        {
            look();

            int count;
            lock (_lock)
            {
                _isLooking = false;
                count = _ready.Count;
            }

            // What these set off comes with the next call, so that a page cannot keep its thread busy in here.
            for (; count > 0 && TakeNext() is { } action; count--)
                action();
        }
        finally
        {
            // Something is left if one of these has thrown, or has set off something else.
            lock (_lock)
            {
                _isLooking = false;
                if (_ready.Count > 0)
                    CallBack();
            }
        }
    }

    private Action? TakeNext()
    {
        lock (_lock)
            return _ready.TryDequeue(out Action? action) ? action : null;
    }
}

/// <summary>A result that somebody waits for.</summary>
internal abstract class PendingResult
{
    public abstract void Cancel();
}

/// <summary>A result that somebody waits for. Whichever thread has it hands it in here. Only the first outcome counts.</summary>
internal sealed class PendingResult<T>(ResultQueue queue) : PendingResult
{
    // Whoever awaits this goes on right where it is set, and that is on the thread of the page.
    private readonly TaskCompletionSource<T> _completion = new();

    public Task<T> Task => _completion.Task;

    public void Set(T value) => Settle(completion => completion.TrySetResult(value));

    public void Fail(Exception exception) => Settle(completion => completion.TrySetException(exception));

    /// <summary>Hands in that nothing comes of it.</summary>
    public void Abort() => Settle(static completion => completion.TrySetCanceled());

    /// <summary>Hands in a result that is decided only when it arrives.</summary>
    /// <param name="settle">This may find it settled already.</param>
    public void Settle(Action<TaskCompletionSource<T>> settle) => queue.Deliver(this, () => settle(_completion));

    /// <summary>Settles it at once, because the host is gone.</summary>
    public override void Cancel() => _completion.TrySetCanceled();
}
