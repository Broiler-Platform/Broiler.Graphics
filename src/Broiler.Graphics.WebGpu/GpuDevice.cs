using System;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a device to request.</summary>
public sealed class GpuDeviceDescriptor : GpuObjectDescriptor
{
    /// <summary>Describes the queue that comes with the device.</summary>
    public GpuQueueDescriptor DefaultQueue { get; init; } = new();
}

/// <summary>A connection to a GPU, and the owner of everything that is created on it.</summary>
public sealed class GpuDevice : GpuObject
{
    /// <param name="resources">Its books. Null for a device that was lost from the beginning.</param>
    internal GpuDevice(DeviceResources? resources, GpuDeviceDescriptor descriptor)
        : base(device: null, descriptor.Label)
    {
        Resources = resources;
        Queue = new GpuQueue(this, descriptor.DefaultQueue);
        if (resources is null)
            GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The device was dropped, and everything on it as well, because each object knows its device. The instance finds the note when it
    /// is used next.
    /// </summary>
    ~GpuDevice() => Resources?.AbandonAll();

    /// <summary>The queue that takes the work of this device.</summary>
    public GpuQueue Queue { get; }

    internal DeviceResources? Resources { get; }

    /// <summary>Whether it can be used. A device ends when it is destroyed or lost, and takes everything on it along.</summary>
    internal override bool IsValid => Resources is { IsClosed: false };

    private protected override string Kind => "device";

    /// <summary>Destroys the device and everything on it. What the GPU still works with goes back when it has finished.</summary>
    public void Destroy()
    {
        GC.SuppressFinalize(this);
        Resources?.Close();
    }
}
