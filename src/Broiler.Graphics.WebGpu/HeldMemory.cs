using System;

namespace Broiler.Graphics.WebGpu;

/// <summary>Keeps count of what a device holds, to know when it is worth looking for objects that were dropped.</summary>
/// <remarks>
/// To the garbage collector a texture is a hundred bytes, however much memory of the graphics card it holds. Left to itself, it may
/// not come by before the card is full. <see cref="GC.AddMemoryPressure"/> is meant for this, but it looks at what is added and not
/// at what stays: a page that destroys every texture in time gets full collections all the same. This looks at growth.
/// </remarks>
internal sealed class HeldMemory
{
    /// <summary>What a resource counts for at least. So this bounds the number of samplers as well, and not only the memory of textures.</summary>
    public const long LeastCost = 16 << 10;

    /// <summary>The growth that is worth a collection, unless a lot is held already. Then it is a quarter of that.</summary>
    public const long Step = 64 << 20;

    private long _held;
    private long _heldAtLeast;

    /// <summary>Counts something that was added.</summary>
    /// <returns>Whether what is held has grown enough since this last said so, or since it was at its lowest after that.</returns>
    public bool Add(long cost)
    {
        _held += cost;
        if (_held - _heldAtLeast <= Math.Max(Step, _held / 4))
            return false;

        _heldAtLeast = _held;
        return true;
    }

    /// <summary>Counts something that went back.</summary>
    public void Remove(long cost)
    {
        _held -= cost;
        _heldAtLeast = Math.Min(_heldAtLeast, _held);
    }
}
