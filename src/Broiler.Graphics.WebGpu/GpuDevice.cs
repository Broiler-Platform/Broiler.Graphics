using System;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a device to request.</summary>
public sealed class GpuDeviceDescriptor : GpuObjectDescriptor
{
    /// <summary>The optional features that the device has to have. It gets these, with what they require, and no others.</summary>
    public GpuFeatures RequiredFeatures { get; init; }

    /// <summary>The limits that the device has to have. What is not set stays at its default, and asking for less gives the default as well.</summary>
    public GpuSupportedLimits RequiredLimits { get; init; } = new();

    /// <summary>Describes the queue that comes with the device.</summary>
    public GpuQueueDescriptor DefaultQueue { get; init; } = new();
}

/// <summary>A connection to a GPU, and the owner of everything that is created on it.</summary>
public sealed partial class GpuDevice : GpuObject
{
    private readonly GpuInstance _instance;

    /// <param name="resources">Its books. Null for a device that is lost from the beginning.</param>
    internal GpuDevice(GpuInstance instance, DeviceResources? resources, GpuDeviceDescriptor descriptor, DevicePlan plan, GpuAdapterInfo adapterInfo)
        : base(device: null, descriptor.Label)
    {
        _instance = instance;
        Resources = resources;
        Features = plan.Features;
        Limits = plan.Limits;
        AdapterInfo = adapterInfo;
        Queue = new GpuQueue(this, descriptor.DefaultQueue);
        if (resources is null)
        {
            GC.SuppressFinalize(this);

            // The application learns this before it gets the device.
            const string Message = "The adapter could not give a device.";
            Lost = instance.Results.Return(new GpuDeviceLostInfo(GpuDeviceLostReason.Unknown, Message));
            instance.Log($"The {this} is lost from the beginning. {Message}");
        }
        else
        {
            resources.Owner = this;
            _loss = instance.Results.Begin<GpuDeviceLostInfo>(mayNeverCome: true);
            Lost = _loss.Task;
        }
    }

    /// <summary>
    /// The device was dropped, and everything on it as well, because each object knows its device. This leaves a note, and has the host
    /// call, so that somebody reads it.
    /// </summary>
    ~GpuDevice() => Resources?.AbandonAll();

    /// <summary>The optional features that can be used on this device. The adapter may have more.</summary>
    public GpuFeatures Features { get; }

    /// <summary>How far one can go on this device. The adapter may go further.</summary>
    public GpuSupportedLimits Limits { get; }

    /// <summary>What the adapter told about itself.</summary>
    public GpuAdapterInfo AdapterInfo { get; }

    /// <summary>The queue that takes the work of this device.</summary>
    public GpuQueue Queue { get; }

    internal DeviceResources? Resources { get; }

    /// <summary>Whether it can be used. A device ends when it is destroyed or lost, and takes everything on it along.</summary>
    internal override bool IsValid => Resources is { IsClosed: false };

    private protected override string Kind => "device";

    /// <summary>Destroys the device and everything on it. What the GPU still works with goes back when it has finished.</summary>
    public void Destroy() => Lose(GpuDeviceLostReason.Destroyed, "The application destroyed the device.");
}
