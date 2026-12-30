using System;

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

    /// <summary>Notes what a submission uses. All of it stays until the GPU has finished, even if it is destroyed or dropped before.</summary>
    internal void Keep(ulong serial, params ReadOnlySpan<GpuResource> resources) => Device.Resources!.Use(serial, resources);
}
