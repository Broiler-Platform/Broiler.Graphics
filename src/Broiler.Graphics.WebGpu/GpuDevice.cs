using System;
using System.Linq;
using System.Runtime.CompilerServices;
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

    /// <summary>
    /// The buffers that are mapped, or may be. This does not hold on to them: one that was dropped goes back, whether it is mapped or not.
    /// </summary>
    private readonly ConditionalWeakTable<GpuBuffer, GpuBuffer> _mappedBuffers = new();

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

    /// <summary>The way by which results get to the application.</summary>
    internal ResultQueue Results => _instance.Results;

    /// <summary>Whether it can be used. A device ends when it is destroyed or lost, and takes everything on it along.</summary>
    internal override bool IsValid => Resources is { IsClosed: false };

    private protected override string Kind => "device";

    /// <summary>Creates a buffer.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is to be mapped at creation, and its size is not a multiple of 4.</exception>
    /// <exception cref="OutOfMemoryException">It is to be mapped at creation, and there is not enough memory for that.</exception>
    public GpuBuffer CreateBuffer(GpuBufferDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return GpuBuffer.Create(this, descriptor);
    }

    /// <summary>Creates a texture.</summary>
    /// <exception cref="ArgumentException">The device lacks the feature for one of the formats.</exception>
    public GpuTexture CreateTexture(GpuTextureDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return GpuTexture.Create(this, descriptor);
    }

    /// <summary>Creates a sampler. Without a descriptor, it takes the texel that is nearest, and stays within the edges of a texture.</summary>
    public GpuSampler CreateSampler(GpuSamplerDescriptor? descriptor = null) => GpuSampler.Create(this, descriptor ?? new GpuSamplerDescriptor());

    /// <summary>Creates a bind group layout.</summary>
    /// <exception cref="ArgumentException">The device lacks the feature for the format of a storage texture.</exception>
    public GpuBindGroupLayout CreateBindGroupLayout(GpuBindGroupLayoutDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return GpuBindGroupLayout.Create(this, descriptor);
    }

    /// <summary>Creates a pipeline layout.</summary>
    public GpuPipelineLayout CreatePipelineLayout(GpuPipelineLayoutDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return GpuPipelineLayout.Create(this, descriptor);
    }

    /// <summary>Creates a bind group.</summary>
    public GpuBindGroup CreateBindGroup(GpuBindGroupDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return GpuBindGroup.Create(this, descriptor);
    }

    /// <summary>Creates a query set.</summary>
    /// <exception cref="ArgumentException">It is for timestamps, and the device lacks <see cref="GpuFeatures.TimestampQuery"/>.</exception>
    public GpuQuerySet CreateQuerySet(GpuQuerySetDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return GpuQuerySet.Create(this, descriptor);
    }

    /// <summary>Creates a command encoder, to record commands with.</summary>
    public GpuCommandEncoder CreateCommandEncoder(GpuCommandEncoderDescriptor? descriptor = null) => new(this, descriptor?.Label ?? "");

    /// <summary>Destroys the device and everything on it, and unmaps its buffers. What the GPU still works with goes back when it has finished.</summary>
    public void Destroy()
    {
        foreach (GpuBuffer buffer in _mappedBuffers.Select(static entry => entry.Key).ToArray())
            buffer.EndMapping();
        Lose(GpuDeviceLostReason.Destroyed, "The application destroyed the device.");
    }

    /// <summary>Throws if a format takes a feature that this device does not have. To a page, it is as if there were no such format.</summary>
    internal void RequireFormat(GpuTextureFormat format)
    {
        GpuFeatures required = TextureFormats.Get(format).Feature;
        if (!Features.Has(required))
            throw new ArgumentException($"There is no format {format}{Capabilities.Without(required)}.", nameof(format));
    }

    /// <summary>Notes that a buffer is mapped, or about to be.</summary>
    internal void AddMapped(GpuBuffer buffer) => _mappedBuffers.TryAdd(buffer, buffer);

    internal void RemoveMapped(GpuBuffer buffer) => _mappedBuffers.Remove(buffer);
}
