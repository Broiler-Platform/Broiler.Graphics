using System;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Null;

/// <summary>A buffer with memory of its own.</summary>
internal sealed class NullBuffer(BufferPlan plan) : IGpuBackendBuffer
{
    private byte[]? _bytes;

    /// <summary>The memory. It is there only once somebody looks, because some tests create very large buffers and do nothing with them.</summary>
    public byte[] Bytes => _bytes ??= Allocate((int)plan.Size);

    /// <summary>Memory with junk in it. On a GPU nobody knows what was there before. So a clear that is missing shows here as well.</summary>
    public static byte[] Allocate(int size)
    {
        byte[] bytes = GC.AllocateUninitializedArray<byte>(size);
        Array.Fill(bytes, (byte)0xEE);
        return bytes;
    }

    public void Read(ulong offset, Span<byte> destination) => Bytes.AsSpan((int)offset, destination.Length).CopyTo(destination);

    public void Write(ulong offset, ReadOnlySpan<byte> source) => source.CopyTo(Bytes.AsSpan((int)offset));

    public void Dispose() => _bytes = null;
}
