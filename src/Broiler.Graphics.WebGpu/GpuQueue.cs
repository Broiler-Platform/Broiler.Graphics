using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a queue.</summary>
public sealed class GpuQueueDescriptor : GpuObjectDescriptor;

/// <summary>Takes work for the GPU. Each device has one.</summary>
public sealed class GpuQueue : GpuObject
{
    internal GpuQueue(GpuDevice device, GpuQueueDescriptor descriptor)
        : base(device, descriptor.Label)
    {
    }

    /// <summary>A queue comes with its device, so there is none that could not be made.</summary>
    internal override bool IsValid => true;

    private protected override string Kind => "queue";

    /// <summary>Hands streams to the GPU. All that they name stays until it has finished, even if it is destroyed or dropped before.</summary>
    /// <returns>The number of the submission.</returns>
    internal ulong Submit(params ReadOnlySpan<CommandStream> streams) => Device.Resources!.Submit(streams);

    /// <summary>Has the GPU copy bytes into a buffer that the CPU cannot reach, after everything that was submitted before.</summary>
    /// <returns>Whether that is done. If there is not enough memory, the device has an error.</returns>
    internal bool Upload(GpuBuffer destination, IReadOnlyList<(ulong Offset, ReadOnlyMemory<byte> Bytes)> parts)
    {
        ulong size = (ulong)parts.Sum(static part => (long)part.Bytes.Length);
        if (size == 0)
            return true;

        const GpuBufferUsage Usage = GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc;
        IGpuBackendBuffer? memory = Device.Create(
            "copy of the data for the buffer", destination.Label, problem: null, new BufferPlan(size, Usage), static (backend, plan, label) => backend.CreateBuffer(plan, label));
        if (memory is null)
            return false;

        var source = new GpuBuffer(Device, new GpuBufferDescriptor { Label = destination.Label, Size = size, Usage = Usage }, memory, mapping: null);
        CommandStream stream = Device.Resources!.Streams.Rent();
        ulong position = 0;
        foreach ((ulong offset, ReadOnlyMemory<byte> bytes) in parts)
        {
            memory.Write(position, bytes.Span);
            stream.CopyBufferToBuffer(source, position, destination, offset, (ulong)bytes.Length);
            position += (ulong)bytes.Length;
        }

        Submit(stream);

        // It goes back when the GPU has made the copy.
        source.Destroy();
        return true;
    }
}
