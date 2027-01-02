using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu;

/// <summary>The books of a device: everything it has from its backend, and when each thing goes back.</summary>
/// <remarks>
/// <para>These are apart from <see cref="GpuDevice"/> so that the instance can hold them. If it held the device itself, nobody would
/// ever find out that a page has dropped one.</para>
/// <para>All of this happens on the thread that uses the device. Finalizers, the timer, the thread that waits for the GPU and those that
/// create pipelines only ask for a call of the host, and finalizers leave their notes before that.</para>
/// </remarks>
/// <param name="results">The way to the thread of the page. Each time the host calls, <see cref="Look"/> runs first.</param>
internal sealed class DeviceResources(IGpuBackendDevice backend, ResultQueue results, TimeProvider clock)
{
    /// <summary>How long after a submission somebody looks what can go back, if the page itself does not come by any more.</summary>
    private static readonly TimeSpan LookInterval = TimeSpan.FromSeconds(2);

    private readonly List<Entry> _entries = [];
    private readonly PriorityQueue<Entry, ulong> _inUse = new();
    private readonly Queue<(CommandStream Stream, ulong Serial)> _running = new();
    private readonly PriorityQueue<Action, (ulong Serial, long Order)> _waiting = new();
    private readonly List<Creation> _creations = [];
    private readonly GpuWaiter _waiter = new(backend, results.CallBack);
    private readonly HeldMemory _memory = new();
    private readonly WeakReference<GpuDevice?> _owner = new(null);
    private long _order;
    private bool _isGone;

    // These are written by finalizers.
    private Entry? _dropped;
    private volatile bool _isDropped;

    // And this one also by the thread of the timer.
    private volatile bool _isTimerSet;
    private ITimer? _timer;

    /// <summary>The device that these are the books of. They do not hold on to it, so this is null once it was dropped.</summary>
    public GpuDevice? Owner
    {
        get => _owner.TryGetTarget(out GpuDevice? device) ? device : null;
        set => _owner.SetTarget(value);
    }

    /// <summary>Whether the device has ended: it was destroyed or lost, or nobody has it any more.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>The number of the last submission. 0 if there is none.</summary>
    public ulong LastSubmission { get; private set; }

    /// <summary>What can go wrong in a shader without any harm, because the backend sees to that.</summary>
    public IrRisks HandledRisks => backend.HandledRisks;

    /// <summary>Whether a thread waits for the GPU.</summary>
    public bool IsWaiting => _waiter.IsRunning;

    /// <summary>The streams to record commands into.</summary>
    public CommandStreamPool Streams { get; } = new();

    /// <summary>Has the backend create something, for <see cref="Add"/> to enter it.</summary>
    /// <remarks>If there is not enough memory, then what is no longer needed goes back first, and the backend is asked once more.</remarks>
    /// <param name="create">Calls the right method of the backend.</param>
    public Created<T> Create<TPlan, T>(TPlan plan, string label, Func<IGpuBackendDevice, TPlan, string, Created<T>> create)
        where T : class, IDisposable
    {
        Created<T> created = create(backend, plan, label);
        return created.Failure == CreationFailure.OutOfMemory && Reclaim() ? create(backend, plan, label) : created;
    }

    /// <summary>Has the backend create something on another thread. What comes of it arrives in one of the host's calls.</summary>
    /// <remarks>As long as that thread is busy, neither the device goes back nor anything on it that the application still has.</remarks>
    /// <param name="create">Calls the right method of the backend.</param>
    /// <param name="finish">Takes the thing, or the reason why there is none. If the device has ended meanwhile, this gives the thing back.</param>
    /// <param name="fail">Takes what was thrown instead. That only happens if something is wrong with the code here.</param>
    public void CreateAside<TPlan, T>(TPlan plan, string label, Func<IGpuBackendDevice, TPlan, string, Created<T>> create, Action<Created<T>> finish, Action<Exception> fail)
        where T : class, IDisposable
    {
        Begin(isSecondTry: false);

        void Begin(bool isSecondTry)
        {
            Task<Created<T>> task = Task.Run(() => create(backend, plan, label));
            _creations.Add(new Creation(task, Finish, () => task.Result.Thing?.Dispose()));
            task.ContinueWith(_ => results.CallBack(), TaskScheduler.Default);

            void Finish()
            {
                if (task.IsFaulted)
                {
                    fail(task.Exception.InnerException!);
                }
                else if (task.Result.Failure == CreationFailure.OutOfMemory && !isSecondTry && Reclaim())
                {
                    Begin(isSecondTry: true);
                }
                else
                {
                    finish(task.Result);
                }
            }
        }
    }

    /// <summary>Enters something that the backend has created.</summary>
    public Entry Add(IDisposable resource, long bytes)
    {
        Sweep();
        var entry = new Entry(resource, Math.Max(bytes, HeldMemory.LeastCost)) { Index = _entries.Count };
        _entries.Add(entry);
        if (_memory.Add(entry.Cost))
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false);
        return entry;
    }

    /// <summary>Hands streams to the GPU. What they name stays until it has finished, whatever becomes of the objects.</summary>
    /// <returns>The number of the submission. If the device has ended, or does so now, this is of no use any more.</returns>
    public ulong Submit(ReadOnlySpan<CommandStream> streams)
    {
        Sweep();
        if (IsClosed)
        {
            foreach (CommandStream stream in streams)
                Streams.Return(stream);
            return LastSubmission;
        }

        LastSubmission = backend.Submit(streams);
        foreach (CommandStream stream in streams)
        {
            foreach (GpuResource resource in stream.Objects)
                resource.Entry!.LastUse = LastSubmission;
            _running.Enqueue((stream, LastSubmission));
        }

        LookLater();
        EndIfLost();
        return LastSubmission;
    }

    /// <summary>Asks the backend whether the GPU is lost. If so, the device hears of it, and ends.</summary>
    /// <returns>Whether the device has ended, now or before.</returns>
    public bool EndIfLost()
    {
        if (!IsClosed && backend.Loss is { } message)
            Owner?.Lose(GpuDeviceLostReason.Unknown, message);
        return IsClosed;
    }

    /// <summary>Has something done when the GPU has finished a submission, on the thread of the page and in one of the host's calls.</summary>
    /// <remarks>
    /// What waits for the same submission is done in the order in which it was asked for, and what waits for an earlier one comes before
    /// that. None of it may run code of the page. That is what a <see cref="ResultQueue"/> is for.
    /// </remarks>
    public void WhenFinished(ulong serial, Action action)
    {
        if (IsClosed)
        {
            // Nobody waits for a GPU that is lost.
            results.Add(action);
            return;
        }

        _waiting.Enqueue(action, (serial, _order++));
        if (serial <= backend.FinishedSerial)
            results.CallBack();
        else
            _waiter.Await(serial);
    }

    /// <summary>What a call of the host does for this device: whatever waited for the GPU is done, and what nobody needs goes back.</summary>
    /// <returns>Whether nothing is left, as with <see cref="Sweep"/>.</returns>
    public bool Look()
    {
        EndIfLost();
        Owner?.Queue.SubmitUploads();
        FinishCreations();
        if (_waiting.Count > 0)
        {
            ulong finished = backend.FinishedSerial;
            while (_waiting.TryPeek(out Action? action, out (ulong Serial, long Order) place) && place.Serial <= finished)
            {
                _waiting.Dequeue();
                action();
            }
        }

        bool isGone = Sweep();
        if (_running.Count > 0 || _inUse.Count > 0)
            LookLater();
        return isGone;
    }

    /// <summary>Gives something back: now, or when the GPU has finished the last submission that uses it.</summary>
    public void Release(Entry entry)
    {
        if (entry.IsReleased)
            return;

        entry.IsReleased = true;
        _memory.Remove(entry.Cost);

        // The last entry takes the free place, so that the others can stay in theirs.
        Entry last = _entries[^1];
        last.Index = entry.Index;
        _entries[entry.Index] = last;
        _entries.RemoveAt(_entries.Count - 1);

        if (entry.LastUse == 0 || entry.LastUse <= backend.FinishedSerial)
            entry.Resource.Dispose();
        else
            _inUse.Enqueue(entry, entry.LastUse);
    }

    /// <summary>Leaves a note that the object behind an entry was dropped. Finalizers call this, so it waits for nobody.</summary>
    /// <remarks>The page may never come by again to read it. So the host is asked to, once for all the notes that there are by then.</remarks>
    public void Abandon(Entry entry)
    {
        do
            entry.NextDropped = _dropped;
        while (Interlocked.CompareExchange(ref _dropped, entry, entry.NextDropped) != entry.NextDropped);
        results.CallBack();
    }

    /// <summary>Leaves a note that the device was dropped. Its finalizer calls this.</summary>
    public void AbandonAll()
    {
        _isDropped = true;
        results.CallBack();
    }

    /// <summary>Works off the notes, and gives back what the GPU has finished with.</summary>
    /// <returns>Whether nothing is left, and the backend's device has gone back too.</returns>
    public bool Sweep()
    {
        if (_isDropped)
            Close(isLost: false);

        for (Entry? entry = Interlocked.Exchange(ref _dropped, null); entry is not null;)
        {
            Entry? next = entry.NextDropped;
            entry.NextDropped = null;
            Release(entry);
            entry = next;
        }

        if (_isGone || (!IsClosed && _running.Count == 0 && _inUse.Count == 0))
            return _isGone;

        // The GPU goes on in the meantime. So there is one question for everything below, or else the device could go before the last things
        // on it do.
        ulong finished = backend.FinishedSerial;
        while (_running.TryPeek(out (CommandStream Stream, ulong Serial) next) && next.Serial <= finished)
            Streams.Return(_running.Dequeue().Stream);
        while (_inUse.TryPeek(out Entry? entry, out ulong lastUse) && lastUse <= finished)
        {
            _inUse.Dequeue();
            entry.Resource.Dispose();
        }

        if (IsClosed && _waiting.Count == 0 && _creations.Count == 0 && LastSubmission <= finished)
        {
            _isGone = true;
            _timer?.Dispose();
            _waiter.Stop();
            backend.Dispose();
        }

        return _isGone;
    }

    /// <summary>Ends the device. Everything goes back: now, or when the GPU has finished its last submission.</summary>
    /// <param name="isLost">
    /// Whether the device was destroyed or lost. Then nobody waits for the GPU any longer. If the device was only dropped, somebody may still
    /// want to know when the GPU has finished.
    /// </param>
    public void Close(bool isLost)
    {
        if (IsClosed)
            return;

        IsClosed = true;
        while (isLost && _waiting.TryDequeue(out Action? action, out _))
            action();
        ReleaseAll();
    }

    /// <summary>Gives back everything on a device that has ended.</summary>
    private void ReleaseAll()
    {
        // Another thread may still make something out of what is here. Then this happens when it has finished.
        if (_creations.Count > 0)
            return;

        // The GPU may use a thing through another one, as it does a sampler through its bind group. Only the group has a note of that. As long
        // as the page has the group, it has the sampler as well. But here all of them go at the same time, so all of them wait.
        foreach (Entry entry in _entries)
            entry.LastUse = LastSubmission;
        while (_entries.Count > 0)
            Release(_entries[^1]);
        if (!Sweep())
            _waiter.Await(LastSubmission);
    }

    /// <summary>Takes what other threads have created by now, in the order in which they were asked for it.</summary>
    private void FinishCreations()
    {
        if (_creations.Count == 0)
            return;

        foreach (Creation creation in _creations.FindAll(static creation => creation.Task.IsCompleted))
        {
            _creations.Remove(creation);
            creation.Finish();
        }

        if (IsClosed)
            ReleaseAll();
    }

    /// <summary>Ends the device, and returns when everything has gone back. What still waits for the GPU, or for another thread, is forgotten.</summary>
    public void CloseAndWait()
    {
        foreach (Creation creation in _creations)
        {
            creation.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
            if (creation.Task.IsCompletedSuccessfully)
                creation.Discard();
        }

        _creations.Clear();
        IsClosed = true;
        _waiting.Clear();
        ReleaseAll();
        while (!Sweep())
            backend.WaitFor(LastSubmission, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Gets back whatever is no longer needed. This waits for the GPU, and for the garbage collector.</summary>
    /// <returns>Whether the device is still there. With something to submit, the core may find out that the GPU is lost.</returns>
    private bool Reclaim()
    {
        // First the GPU, because the streams that it works on hold on to every object that they name. So does what is still to be submitted.
        Owner?.Queue.SubmitUploads();
        if (IsClosed)
            return false;

        while (LastSubmission > backend.FinishedSerial)
            backend.WaitFor(LastSubmission, Timeout.InfiniteTimeSpan);
        Sweep();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Sweep();
        return true;
    }

    /// <summary>Has the host call back in a while, unless that is about to happen anyway.</summary>
    /// <remarks>
    /// A submission holds on to its objects until somebody notices that it has finished, and uploads hold on to theirs until they are
    /// submitted. While a page draws, its own calls do that. This is for a page that has stopped.
    /// </remarks>
    public void LookLater()
    {
        if (_isTimerSet)
            return;

        _isTimerSet = true;
        _timer ??= clock.CreateTimer(static resources => ((DeviceResources)resources!).LookNow(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _timer.Change(LookInterval, Timeout.InfiniteTimeSpan);
    }

    private void LookNow()
    {
        _isTimerSet = false;
        results.CallBack();
    }

    /// <summary>Something that another thread has the backend create.</summary>
    /// <param name="Finish">Takes what has come of it, once the task has ended.</param>
    /// <param name="Discard">Gives it back instead.</param>
    private sealed record Creation(Task Task, Action Finish, Action Discard);

    /// <summary>One thing that the backend has created.</summary>
    internal sealed class Entry(IDisposable resource, long cost)
    {
        public IDisposable Resource { get; } = resource;

        /// <summary>What it counts for in <see cref="HeldMemory"/>.</summary>
        public long Cost { get; } = cost;

        /// <summary>Its place among the entries.</summary>
        public int Index { get; set; }

        /// <summary>The last submission that uses it. 0 if none does.</summary>
        public ulong LastUse { get; set; }

        public bool IsReleased { get; set; }

        /// <summary>The next one of those whose objects were dropped.</summary>
        public Entry? NextDropped { get; set; }
    }
}
