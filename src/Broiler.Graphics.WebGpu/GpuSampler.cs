using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a sampler to create.</summary>
public sealed class GpuSamplerDescriptor : GpuObjectDescriptor
{
    /// <summary>What it finds beyond the left and the right edge of a texture.</summary>
    public GpuAddressMode AddressModeU { get; init; }

    /// <summary>What it finds beyond the upper and the lower edge.</summary>
    public GpuAddressMode AddressModeV { get; init; }

    /// <summary>What it finds before and behind a 3D texture.</summary>
    public GpuAddressMode AddressModeW { get; init; }

    /// <summary>How it gets to a value where the texture is magnified.</summary>
    public GpuFilterMode MagFilter { get; init; }

    /// <summary>How it gets to a value where the texture is made smaller.</summary>
    public GpuFilterMode MinFilter { get; init; }

    /// <summary>How it gets from two mip levels to a value.</summary>
    public GpuMipmapFilterMode MipmapFilter { get; init; }

    /// <summary>The first mip level that it uses, counted from the one that a view begins with.</summary>
    public float LodMinClamp { get; init; }

    /// <summary>The last mip level that it uses.</summary>
    public float LodMaxClamp { get; init; } = 32;

    /// <summary>If it is to compare depths, instead of getting values: when a comparison is passed.</summary>
    public GpuCompareFunction? Compare { get; init; }

    /// <summary>How many more texels it may use for a surface that is seen from the side. More than 1 only goes with filters that are all linear.</summary>
    public ushort MaxAnisotropy { get; init; } = 1;
}

/// <summary>How a shader gets from the texels of a texture to a value between them.</summary>
public sealed class GpuSampler : GpuResource
{
    private GpuSampler(GpuDevice device, GpuSamplerDescriptor descriptor, IGpuBackendSampler? backend)
        : base(device, descriptor.Label, backend)
    {
        IsComparison = descriptor.Compare is not null;
        IsFiltering = descriptor is not { MinFilter: GpuFilterMode.Nearest, MagFilter: GpuFilterMode.Nearest, MipmapFilter: GpuMipmapFilterMode.Nearest };
    }

    /// <summary>Whether it compares depths.</summary>
    internal bool IsComparison { get; }

    /// <summary>Whether it mixes several texels.</summary>
    internal bool IsFiltering { get; }

    private protected override string Kind => "sampler";

    /// <summary>Creates a sampler. If that cannot be, the device has an error, and the sampler is invalid.</summary>
    internal static GpuSampler Create(GpuDevice device, GpuSamplerDescriptor descriptor)
    {
        // No texture has more mip levels than this, so it makes no difference, and spares backends numbers beyond all bounds.
        const float MostLevels = 32;
        IGpuBackendSampler? backend = device.Create(
            "sampler",
            descriptor.Label,
            FindProblems(descriptor).FirstOrDefault(),
            new SamplerPlan(
                descriptor.AddressModeU,
                descriptor.AddressModeV,
                descriptor.AddressModeW,
                descriptor.MagFilter,
                descriptor.MinFilter,
                descriptor.MipmapFilter,
                Math.Min(descriptor.LodMinClamp, MostLevels),
                Math.Min(descriptor.LodMaxClamp, MostLevels),
                descriptor.Compare,
                descriptor.MaxAnisotropy),
            static (backend, plan, label) => backend.CreateSampler(plan, label));
        return new GpuSampler(device, descriptor, backend);
    }

    /// <summary>All that is wrong with a descriptor.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createsampler</remarks>
    internal static IEnumerable<string> FindProblems(GpuSamplerDescriptor descriptor)
    {
        // These are written so that something that is not a number is wrong as well.
        if (!(descriptor.LodMinClamp >= 0))
            yield return string.Create(CultureInfo.InvariantCulture, $"{nameof(descriptor.LodMinClamp)} has to be 0 or more, and it is {descriptor.LodMinClamp}.");
        if (!(descriptor.LodMaxClamp >= descriptor.LodMinClamp))
            yield return string.Create(CultureInfo.InvariantCulture, $"{nameof(descriptor.LodMaxClamp)} is {descriptor.LodMaxClamp}, and it has to be at least {nameof(descriptor.LodMinClamp)}, which is {descriptor.LodMinClamp}.");
        if (descriptor.MaxAnisotropy == 0)
            yield return $"{nameof(descriptor.MaxAnisotropy)} has to be 1 or more.";
        if (descriptor.MaxAnisotropy > 1 && descriptor is not { MinFilter: GpuFilterMode.Linear, MagFilter: GpuFilterMode.Linear, MipmapFilter: GpuMipmapFilterMode.Linear })
            yield return $"With a {nameof(descriptor.MaxAnisotropy)} of more than 1, all of its filters have to be linear.";
    }
}
