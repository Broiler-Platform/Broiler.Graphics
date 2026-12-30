using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>Things that are used over and over, all on one thread.</summary>
internal sealed class Pool<T>(Func<T> create)
    where T : class
{
    private readonly Stack<T> _free = new();
    private int _leastFree;

    public T Rent()
    {
        if (!_free.TryPop(out T? item))
            item = create();
        _leastFree = Math.Min(_leastFree, _free.Count);
        return item;
    }

    public void Return(T item) => _free.Push(item);

    /// <summary>Gives up what nobody has needed since the last time, so that one large frame does not hold its memory forever.</summary>
    public void Trim()
    {
        for (; _leastFree > 0; _leastFree--)
            _free.Pop();
        _leastFree = _free.Count;
    }
}
