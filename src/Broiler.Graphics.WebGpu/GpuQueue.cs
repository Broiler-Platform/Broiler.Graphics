using System;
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
}
