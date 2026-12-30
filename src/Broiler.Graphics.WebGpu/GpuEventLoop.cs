using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Broiler.Graphics.WebGpu;

/// <summary>An event loop for applications that have none. What the instance posts waits in here until the application runs it.</summary>
/// <remarks>All but <see cref="Post"/> belongs to one thread, the one that uses the instance. Several instances can share a loop.</remarks>
public sealed class GpuEventLoop : IGpuHost
{
    private readonly object _lock = new();
    private readonly Queue<Action> _actions = new();

    /// <summary>How many results are sure to come.</summary>
    public int ExpectedResults { get; private set; }

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_lock)
        {
            _actions.Enqueue(action);
            Monitor.PulseAll(_lock);
        }
    }

    void IGpuHost.ExpectedResultsChanged(int change) => ExpectedResults += change;

    /// <summary>Runs what is there, and does not wait for more. This is for an application with a loop of its own, once in each round.</summary>
    public void RunDue()
    {
        int count;
        lock (_lock)
            count = _actions.Count;
        for (; count > 0; count--)
        {
            Action? action;
            lock (_lock)
                _actions.TryDequeue(out action);
            action?.Invoke();
        }
    }

    /// <summary>Runs something asynchronous, and returns when it has finished. All of it stays on this thread, whatever it awaits.</summary>
    public void Run(Func<Task> main)
    {
        ArgumentNullException.ThrowIfNull(main);
        SynchronizationContext? outer = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new Context(this));
        try
        {
            Task task = main();
            // It may end on another thread. Then this one has to be woken up.
            task.ContinueWith(_ => WakeUp(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            while (WaitForNext(task) is { } action)
                action();
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(outer);
        }
    }

    /// <summary>Runs something asynchronous, and returns its result.</summary>
    public T Run<T>(Func<Task<T>> main)
    {
        ArgumentNullException.ThrowIfNull(main);
        Task<T>? task = null;
        Run(() => (Task)(task = main()));
        return task!.Result;
    }

    /// <summary>The next action. This waits for one, or until a task has finished. Then there is none.</summary>
    private Action? WaitForNext(Task task)
    {
        lock (_lock)
        {
            while (!task.IsCompleted)
            {
                if (_actions.TryDequeue(out Action? action))
                    return action;
                Monitor.Wait(_lock);
            }

            return null;
        }
    }

    private void WakeUp()
    {
        lock (_lock)
            Monitor.PulseAll(_lock);
    }

    /// <summary>Brings whoever awaits something else back to the loop too.</summary>
    private sealed class Context(GpuEventLoop loop) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => loop.Post(() => callback(state));

        public override void Send(SendOrPostCallback callback, object? state) => throw new NotSupportedException();

        public override SynchronizationContext CreateCopy() => this;
    }
}
