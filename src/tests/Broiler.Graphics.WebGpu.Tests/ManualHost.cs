using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A host that does what a test tells it, and remembers how it was called.</summary>
internal sealed class ManualHost : IGpuHost
{
    private readonly object _lock = new();
    private readonly Queue<Action> _posted = new();
    private int _calls;

    /// <summary>How often it was given something to run.</summary>
    public int Calls
    {
        get
        {
            lock (_lock)
                return _calls;
        }
    }

    /// <summary>How many results were sure to come after each change.</summary>
    public List<int> Expected { get; } = [];

    public void Post(Action action)
    {
        lock (_lock)
        {
            _calls++;
            _posted.Enqueue(action);
            Monitor.PulseAll(_lock);
        }
    }

    public void ExpectedResultsChanged(int change) => Expected.Add(change + (Expected.Count > 0 ? Expected[^1] : 0));

    /// <summary>Runs what it was given up to now. What that brings has to wait for the next time.</summary>
    public void Run()
    {
        Action[] actions;
        lock (_lock)
        {
            actions = [.. _posted];
            _posted.Clear();
        }

        Array.ForEach(actions, static action => action());
    }

    /// <summary>Waits until another thread has given it something, and runs that.</summary>
    public void RunNext()
    {
        lock (_lock)
        {
            while (_posted.Count == 0)
                Check.True(Monitor.Wait(_lock, TimeSpan.FromSeconds(20)), "The host is called.");
        }

        Run();
    }
}

/// <summary>A clock that a test turns.</summary>
internal sealed class ManualClock : TimeProvider
{
    private readonly List<Timer> _timers = [];
    private TimeSpan _now;

    public void Advance(TimeSpan time)
    {
        _now += time;
        foreach (Timer timer in _timers.Where(timer => timer.Due <= _now).ToArray())
            timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, callback, state);
        timer.Change(dueTime, period);
        _timers.Add(timer);
        return timer;
    }

    private sealed class Timer(ManualClock clock, TimerCallback callback, object? state) : ITimer
    {
        public TimeSpan Due { get; private set; } = TimeSpan.MaxValue;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime == Timeout.InfiniteTimeSpan ? TimeSpan.MaxValue : clock._now + dueTime;
            return true;
        }

        public void Fire()
        {
            Due = TimeSpan.MaxValue;
            callback(state);
        }

        public void Dispose() => clock._timers.Remove(this);

        public System.Threading.Tasks.ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}
