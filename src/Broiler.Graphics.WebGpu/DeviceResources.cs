using System;
using System.Collections.Generic;
using System.Threading;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>The books of a device: everything it has from its backend, and when each thing goes back.</summary>
/// <remarks>
/// <para>These are apart from <see cref="GpuDevice"/> so that the instance can hold them. If it held the device itself, nobody would
/// ever find out that a page has dropped one.</para>
/// <para>All of this happens on the thread that uses the device, but for the two methods that finalizers call.</para>
/// </remarks>
internal sealed class DeviceResources(IGpuBackendDevice backend)
{
    private readonly List<Entry> _entries = [];
    private readonly PriorityQueue<Entry, ulong> _inUse = new();
    private readonly HeldMemory _memory = new();
    private ulong _lastSubmission;
    private bool _isGone;

    // These two are written by finalizers.
    private Entry? _dropped;
    private volatile bool _isDropped;

    /// <summary>Whether the device has ended: it was destroyed, or nobody has it any more.</summary>
    public bool IsClosed { get; private set; }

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

    /// <summary>Notes that a submission uses these. They stay until the GPU has finished it, whatever becomes of their objects.</summary>
    public void Use(ulong serial, ReadOnlySpan<GpuResource> resources)
    {
        _lastSubmission = serial;
        foreach (GpuResource resource in resources)
            resource.Entry!.LastUse = serial;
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
    public void Abandon(Entry entry)
    {
        do
            entry.NextDropped = _dropped;
        while (Interlocked.CompareExchange(ref _dropped, entry, entry.NextDropped) != entry.NextDropped);
    }

    /// <summary>Leaves a note that the device was dropped. Its finalizer calls this.</summary>
    public void AbandonAll() => _isDropped = true;

    /// <summary>Works off the notes, and gives back what the GPU has finished with.</summary>
    /// <returns>Whether nothing is left, and the backend's device has gone back too.</returns>
    public bool Sweep()
    {
        if (_isDropped)
            Close();

        for (Entry? entry = Interlocked.Exchange(ref _dropped, null); entry is not null;)
        {
            Entry? next = entry.NextDropped;
            entry.NextDropped = null;
            Release(entry);
            entry = next;
        }

        if (_inUse.Count > 0)
        {
            ulong finished = backend.FinishedSerial;
            while (_inUse.TryPeek(out Entry? entry, out ulong lastUse) && lastUse <= finished)
            {
                _inUse.Dequeue();
                entry.Resource.Dispose();
            }
        }

        if (IsClosed && !_isGone && _lastSubmission <= backend.FinishedSerial)
        {
            _isGone = true;
            backend.Dispose();
        }

        return _isGone;
    }

    /// <summary>Ends the device. Everything goes back at once, except for what the GPU still works with.</summary>
    public void Close()
    {
        if (IsClosed)
            return;

        IsClosed = true;
        while (_entries.Count > 0)
            Release(_entries[^1]);
        Sweep();
    }

    /// <summary>Ends the device, and returns when everything has gone back.</summary>
    public void CloseAndWait()
    {
        Close();
        while (!Sweep())
            backend.WaitFor(_lastSubmission, Timeout.InfiniteTimeSpan);
    }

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
