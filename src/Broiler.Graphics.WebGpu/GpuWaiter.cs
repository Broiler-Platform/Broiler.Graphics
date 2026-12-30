using System;
using System.Collections.Generic;
using System.Threading;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Waits for the GPU on a thread of its own, as long as there is something to wait for.</summary>
/// <param name="finished">Called on that thread when the GPU has finished a submission that somebody waits for.</param>
internal sealed class GpuWaiter(IGpuBackendDevice backend, Action finished)
{
    /// <summary>How long the thread stays when there is nothing left to wait for. So an animation does not start one for every frame.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(100);

    private readonly object _lock = new();
    private readonly PriorityQueue<ulong, ulong> _awaited = new();
    private Thread? _thread;
    private bool _isStopped;

    /// <summary>Whether there is a thread now.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return _thread is not null;
        }
    }

    /// <summary>Waits for a submission too.</summary>
    public void Await(ulong serial)
    {
        lock (_lock)
        {
            _awaited.Enqueue(serial, serial);
            if (_thread is not null)
            {
                Monitor.PulseAll(_lock);
                return;
            }

            var thread = new Thread(Run) { IsBackground = true, Name = "WebGPU waits for the GPU" };
            thread.Start();
            _thread = thread;
        }
    }

    /// <summary>Ends the thread, and returns when it no longer touches the backend. If the GPU is still working, that takes until it has finished.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _isStopped = true;
            Monitor.PulseAll(_lock);
            while (_thread is not null)
                Monitor.Wait(_lock);
        }
    }

    private void Run()
    {
        while (GetNext() is { } next)
        {
            ulong done = backend.FinishedSerial;
            if (done < next)
            {
                // Only for the submission that is finished next, because meanwhile somebody may ask for an earlier one than this.
                backend.WaitFor(done + 1, Timeout.InfiniteTimeSpan);
                continue;
            }

            lock (_lock)
            {
                while (_awaited.TryPeek(out ulong serial, out _) && serial <= done)
                    _awaited.Dequeue();
            }

            finished();
        }
    }

    /// <summary>The earliest submission that somebody waits for. Null if the thread is to end.</summary>
    private ulong? GetNext()
    {
        lock (_lock)
        {
            if (_awaited.Count == 0 && !_isStopped)
                Monitor.Wait(_lock, Patience);
            if (_awaited.Count > 0 && !_isStopped)
                return _awaited.Peek();

            _thread = null;
            Monitor.PulseAll(_lock);
            return null;
        }
    }
}
