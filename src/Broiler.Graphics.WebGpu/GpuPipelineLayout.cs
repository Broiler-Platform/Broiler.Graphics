using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a pipeline layout to create.</summary>
public sealed class GpuPipelineLayoutDescriptor : GpuObjectDescriptor
{
    /// <summary>The layouts of the bind groups, by their index. Where one is null, or has no bindings, the pipeline does not use a group.</summary>
    public required IReadOnlyList<GpuBindGroupLayout?> BindGroupLayouts { get; init; }

    /// <summary>How many bytes of immediate data there are, which commands bring along without a buffer. A multiple of 4.</summary>
    public uint ImmediateSize { get; init; }
}

/// <summary>Says which bind groups a pipeline takes. Pipelines that share one can share the groups that are set.</summary>
public sealed class GpuPipelineLayout : GpuResource
{
    /// <param name="groups">Up to the last index that has one. Empty ones are null.</param>
    /// <param name="backend">Null if it could not be created.</param>
    private GpuPipelineLayout(GpuDevice device, GpuPipelineLayoutDescriptor descriptor, IReadOnlyList<GpuBindGroupLayout?> groups, IGpuBackendPipelineLayout? backend)
        : base(device, descriptor.Label, backend)
    {
        Groups = groups;
        ImmediateSize = descriptor.ImmediateSize;
    }

    /// <summary>The layouts of the bind groups, by their index, up to the last one. Null where the pipeline uses none.</summary>
    internal IReadOnlyList<GpuBindGroupLayout?> Groups { get; }

    /// <summary>How many bytes of immediate data there are.</summary>
    internal uint ImmediateSize { get; }

    private protected override string Kind => "pipeline layout";

    /// <summary>Creates a layout. If that cannot be, the device has an error, and the layout is invalid.</summary>
    /// <param name="owner">What stands for the only pipeline that can use it. Null if anybody can.</param>
    internal static GpuPipelineLayout Create(GpuDevice device, GpuPipelineLayoutDescriptor descriptor, object? owner = null)
    {
        string? problem = FindProblems(device, descriptor, owner).FirstOrDefault();
        GpuBindGroupLayout?[] groups = problem is null ? [.. descriptor.BindGroupLayouts.Select(static layout => layout is { Entries.Count: > 0 } ? layout : null)] : [];
        groups = groups[..(Array.FindLastIndex(groups, static layout => layout is not null) + 1)];
        IGpuBackendPipelineLayout? backend = device.Create(
            "pipeline layout",
            descriptor.Label,
            problem,
            new PipelineLayoutPlan([.. groups.Select(static layout => (IGpuBackendBindGroupLayout?)layout?.Entry!.Resource)], descriptor.ImmediateSize),
            static (backend, plan, label) => backend.CreatePipelineLayout(plan, label));
        return new GpuPipelineLayout(device, descriptor, groups, backend);
    }

    /// <summary>All that is wrong with a descriptor.</summary>
    /// <param name="owner">What stands for the only pipeline that can use the layout. Null if anybody can.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createpipelinelayout</remarks>
    internal static IEnumerable<string> FindProblems(GpuDevice device, GpuPipelineLayoutDescriptor descriptor, object? owner = null)
    {
        // The specification does not look at empty layouts here. But the official suite wants them to be of the same device as well.
        foreach (string problem in descriptor.BindGroupLayouts.Select(layout => layout?.FindProblem(device)).OfType<string>())
            yield return problem;
        foreach (GpuBindGroupLayout layout in descriptor.BindGroupLayouts.OfType<GpuBindGroupLayout>().Where(layout => layout.Owner != owner))
            yield return $"The {layout} fits only the pipeline that it came from.";

        IEnumerable<GpuBindGroupLayoutEntry> entries = descriptor.BindGroupLayouts.SelectMany(static layout => layout is { IsValid: true } ? layout.Entries : []);
        foreach (string problem in FindProblems(device.Limits, (ulong)descriptor.BindGroupLayouts.Count, entries, descriptor.ImmediateSize))
            yield return problem;
    }

    /// <summary>All that is too much for a device.</summary>
    /// <param name="groups">How many bind groups there are.</param>
    /// <param name="entries">The bindings of all groups.</param>
    internal static IEnumerable<string> FindProblems(GpuSupportedLimits limits, ulong groups, IEnumerable<GpuBindGroupLayoutEntry> entries, uint immediateSize)
    {
        if (groups > limits.MaxBindGroups)
            yield return $"It has {groups} bind group layouts, and {GpuSupportedLimits.NameOf(GpuLimit.MaxBindGroups)} is {limits.MaxBindGroups}.";

        foreach (string problem in BindingSlots.FindProblems(entries, limits))
            yield return problem;

        if (immediateSize > limits.MaxImmediateSize)
            yield return $"Its immediate data has {immediateSize} bytes, and {GpuSupportedLimits.NameOf(GpuLimit.MaxImmediateSize)} is {limits.MaxImmediateSize}.";
        if (immediateSize % 4 != 0)
            yield return $"The size of its immediate data has to be a multiple of 4, and it is {immediateSize}.";
    }
}
