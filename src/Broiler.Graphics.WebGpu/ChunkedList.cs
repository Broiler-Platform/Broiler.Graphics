using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>A list that grows by chunks from a pool. So it copies nothing when it grows, and its memory serves the next list.</summary>
internal sealed class ChunkedList<T>(Pool<T[]> pool)
    where T : unmanaged
{
    private const int ChunkLength = 256;

    private readonly List<T[]> _chunks = [];

    public int Count { get; private set; }

    public ref readonly T this[int index] => ref _chunks[index / ChunkLength][index % ChunkLength];

    public static Pool<T[]> CreatePool() => new(static () => new T[ChunkLength]);

    /// <summary>Adds an item for the caller to fill. It holds whatever was there before.</summary>
    public ref T Add()
    {
        if (Count == _chunks.Count * ChunkLength)
            _chunks.Add(pool.Rent());
        return ref _chunks[^1][Count++ % ChunkLength];
    }

    /// <summary>Adds items that stay in one piece.</summary>
    /// <returns>The index of the first one, for <see cref="GetRange"/>.</returns>
    public int AddRange(ReadOnlySpan<T> items)
    {
        if (items.IsEmpty)
            return Count;

        // What does not fit into the last chunk begins the next one. If it is larger than any chunk, it gets one of its own.
        if (items.Length > _chunks.Count * ChunkLength - Count)
        {
            Count = _chunks.Count * ChunkLength;
            _chunks.Add(items.Length > ChunkLength ? new T[items.Length] : pool.Rent());
        }

        int start = Count;
        items.CopyTo(_chunks[^1].AsSpan(start % ChunkLength));
        Count = Math.Min(start + items.Length, _chunks.Count * ChunkLength);
        return start;
    }

    public ReadOnlySpan<T> GetRange(int start, int count) =>
        count == 0 ? [] : _chunks[start / ChunkLength].AsSpan(start % ChunkLength, count);

    public void Clear()
    {
        foreach (T[] chunk in _chunks)
        {
            if (chunk.Length == ChunkLength)
                pool.Return(chunk);
        }

        _chunks.Clear();
        Count = 0;
    }
}
