using System;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a query set to create.</summary>
public sealed class GpuQuerySetDescriptor : GpuObjectDescriptor
{
    /// <summary>What its queries ask.</summary>
    public required GpuQueryType Type { get; init; }

    /// <summary>How many queries it has.</summary>
    public required uint Count { get; init; }
}

/// <summary>Questions to the GPU, and room for the answers. Each of these is a number of 64 bits, and 0 at first.</summary>
public sealed class GpuQuerySet : GpuResource
{
    /// <summary>The specification has this as a number, and not as a limit that an adapter could raise.</summary>
    private const uint MostQueries = 4096;

    /// <param name="backend">Null if it could not be created.</param>
    private GpuQuerySet(GpuDevice device, GpuQuerySetDescriptor descriptor, IGpuBackendQuerySet? backend)
        : base(device, descriptor.Label, backend)
    {
        Type = descriptor.Type;
        Count = descriptor.Count;
    }

    /// <summary>What its queries ask.</summary>
    public GpuQueryType Type { get; }

    /// <summary>How many queries it has.</summary>
    public uint Count { get; }

    private protected override string Kind => "query set";

    /// <summary>Destroys the query set.</summary>
    public void Destroy() => DestroyResource();

    /// <summary>Creates a query set. If that cannot be, the device has an error, and the query set is invalid.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createqueryset</remarks>
    internal static GpuQuerySet Create(GpuDevice device, GpuQuerySetDescriptor descriptor)
    {
        if (descriptor.Type == GpuQueryType.Timestamp && !device.Features.Has(GpuFeatures.TimestampQuery))
            throw new ArgumentException($"There are no queries for a {descriptor.Type}{Capabilities.Without(GpuFeatures.TimestampQuery)}.", nameof(descriptor));

        IGpuBackendQuerySet? backend = device.Create(
            "query set",
            descriptor.Label,
            descriptor.Count > MostQueries ? $"It has {descriptor.Count} queries, and there can be no more than {MostQueries}." : null,
            new QuerySetPlan(descriptor.Type, descriptor.Count),
            static (backend, plan, label) => backend.CreateQuerySet(plan, label),
            isHollow: descriptor.Count == 0);
        return new GpuQuerySet(device, descriptor, backend);
    }
}
