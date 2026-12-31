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
    private readonly List<WebGLContext> _contexts = [];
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
                if (_contexts.Count < MaxContexts)
                {
                    _contexts.Add(context);
                    return;
                }

                foreach (WebGLContext it in _contexts)
                {
                    if (oldest is null || it.LastUse < oldest.LastUse)
                        oldest = it;
                }
            }

            // One that a script is using on another thread stays, and there are too many for a while.
            if (!oldest!.TryLoseForOthers())
            {
                lock (_lock)
                    _contexts.Add(context);
                return;
            }
        }
    }

    internal void Remove(WebGLContext context)
    {
        lock (_lock)
            _contexts.Remove(context);
    }
}
