using System;
using System.Collections.Generic;
using System.Threading;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What some contexts may use together. A browser gives each page one, so that no page can take everything. A
/// host that has nothing to divide needs none: the device then has one for all contexts.
/// </summary>
public sealed class WebGLBudget
{
    private readonly Lock _lock = new();
    private readonly List<WeakReference<WebGLContext>> _contexts = [];

    /// <summary>Contexts that had to go for others, and whose pages want them back. The first one waits longest.</summary>
    private readonly List<WeakReference<WebGLContext>> _waiting = [];

    private long _bytesInUse;

    /// <param name="maxBytes">
    /// How much memory of the graphics card there is for buffers, textures, renderbuffers and drawing buffers.
    /// </param>
    /// <param name="maxContexts">
    /// How many contexts there can be. With one more, the one that was not used for the longest time is lost.
    /// </param>
    public WebGLBudget(long maxBytes, int maxContexts)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxContexts);
        MaxBytes = maxBytes;
        MaxContexts = maxContexts;
    }

    /// <summary>How much memory there is.</summary>
    public long MaxBytes { get; }

    /// <summary>How many contexts there can be.</summary>
    public int MaxContexts { get; }

    /// <summary>
    /// How much memory is in use, going by what the pages have asked for. A driver needs more for itself.
    /// </summary>
    public long BytesInUse => Interlocked.Read(ref _bytesInUse);

    /// <summary>Takes memory out of the budget, unless there is not enough left.</summary>
    internal bool TryTake(long bytes)
    {
        lock (_lock)
        {
            if (bytes > MaxBytes - _bytesInUse)
                return false;

            _bytesInUse += bytes;
            return true;
        }
    }

    internal void Return(long bytes) => Interlocked.Add(ref _bytesInUse, -bytes);

    /// <summary>Counts a context. Others may have to go for it.</summary>
    internal void Add(WebGLContext context)
    {
        while (true)
        {
            WebGLContext? oldest = null;
            lock (_lock)
            {
                _waiting.Remove(context.Reference);
                if (_contexts.Count < MaxContexts)
                {
                    _contexts.Add(context.Reference);
                    return;
                }

                foreach (WeakReference<WebGLContext> it in _contexts)
                {
                    if (it.TryGetTarget(out WebGLContext? other) && (oldest is null || other.LastUse < oldest.LastUse))
                        oldest = other;
                }
            }

            // One that a script is using on another thread stays, and there are too many for a while.
            if (oldest is null || !oldest.TryLoseForOthers())
            {
                lock (_lock)
                    _contexts.Add(context.Reference);
                return;
            }
        }
    }

    internal void Remove(WebGLContext context)
    {
        lock (_lock)
        {
            _contexts.Remove(context.Reference);
            _waiting.Remove(context.Reference);
        }
    }

    /// <summary>Whether a lost context can come back at once. If not, it waits for <see cref="OfferRoom"/>.</summary>
    internal bool HasRoomFor(WebGLContext context)
    {
        lock (_lock)
        {
            if (_contexts.Count < MaxContexts)
                return true;
            if (!_waiting.Contains(context.Reference))
                _waiting.Add(context.Reference);
            return false;
        }
    }

    /// <summary>
    /// To be called after a context has gone. If there is room now, the one that waits longest hears of it. That raises
    /// an event, so nothing may be locked.
    /// </summary>
    internal void OfferRoom()
    {
        WeakReference<WebGLContext> next;
        lock (_lock)
        {
            if (_waiting.Count == 0 || _contexts.Count >= MaxContexts)
                return;

            next = _waiting[0];
            _waiting.RemoveAt(0);
        }

        if (next.TryGetTarget(out WebGLContext? context))
            context.RequestRestoring();
    }
}
