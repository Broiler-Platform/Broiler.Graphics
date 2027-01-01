using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a bind group layout to create.</summary>
public sealed class GpuBindGroupLayoutDescriptor : GpuObjectDescriptor
{
    /// <summary>The bindings, in any order.</summary>
    public required IReadOnlyList<GpuBindGroupLayoutEntry> Entries { get; init; }
}

/// <summary>Says what goes into a bind group, and which stages of a pipeline see it. Layouts with equal entries can stand in for each other.</summary>
public sealed class GpuBindGroupLayout : GpuResource
{
    private const GpuShaderStage AllStages = GpuShaderStage.Vertex | GpuShaderStage.Fragment | GpuShaderStage.Compute;

    /// <param name="entries">In the order of their numbers.</param>
    /// <param name="owner">See <see cref="Owner"/>.</param>
    /// <param name="backend">Null if it could not be created.</param>
    private GpuBindGroupLayout(GpuDevice device, string label, IReadOnlyList<GpuBindGroupLayoutEntry> entries, object? owner, IGpuBackendBindGroupLayout? backend)
        : base(device, label, backend)
    {
        Entries = entries;
        Owner = owner;
        DynamicBindings = [.. entries.Index().Where(static entry => entry.Item.Buffer is { HasDynamicOffset: true }).Select(static entry => entry.Index)];
    }

    private GpuBindGroupLayout(GpuBindGroupLayout original)
        : base(original)
    {
        Entries = original.Entries;
        Owner = original.Owner;
        DynamicBindings = original.DynamicBindings;
    }

    /// <summary>The bindings, in the order of their numbers.</summary>
    internal IReadOnlyList<GpuBindGroupLayoutEntry> Entries { get; }

    /// <summary>What stands for the pipeline that it was made for, if that was left to the shaders. Then it fits no other pipeline. Null if anybody can use it.</summary>
    internal object? Owner { get; }

    /// <summary>Which of the entries take a dynamic offset. The offsets come in the same order.</summary>
    internal int[] DynamicBindings { get; }

    private protected override string Kind => "bind group layout";

    /// <summary>Whether another layout can stand in for this one, and the other way round.</summary>
    internal bool IsEquivalentTo(GpuBindGroupLayout other)
    {
        if (Owner != other.Owner || Entries.Count != other.Entries.Count)
            return false;

        // This runs for draws as well, so it allocates nothing. Often both have the same list.
        if (Entries == other.Entries)
            return true;
        for (int i = 0; i < Entries.Count; i++)
        {
            if (Entries[i] != other.Entries[i])
                return false;
        }

        return true;
    }

    /// <summary>Gives out a layout that a pipeline has. This is another object each time.</summary>
    /// <param name="layout">It, or null if the pipeline has no group there. Then there is nothing in the one that is given out.</param>
    internal static GpuBindGroupLayout Share(GpuDevice device, GpuBindGroupLayout? layout) =>
        layout is null ? new GpuBindGroupLayout(device, "", [], owner: null, new HollowThing()) : new GpuBindGroupLayout(layout);

    /// <summary>Makes one that is invalid.</summary>
    internal static GpuBindGroupLayout CreateInvalid(GpuDevice device) => new(device, "", [], owner: null, backend: null);

    /// <summary>Creates a layout. If that cannot be, the device has an error, and the layout is invalid.</summary>
    /// <param name="owner">What stands for the only pipeline that can use it. Null if anybody can.</param>
    internal static GpuBindGroupLayout Create(GpuDevice device, GpuBindGroupLayoutDescriptor descriptor, object? owner = null)
    {
        foreach (GpuBindGroupLayoutEntry entry in descriptor.Entries)
        {
            if (entry.StorageTexture is { } storage)
                device.RequireFormat(storage.Format);
        }

        GpuBindGroupLayoutEntry[] entries = [.. descriptor.Entries.OrderBy(static entry => entry.Binding)];
        IGpuBackendBindGroupLayout? backend = device.Create(
            "bind group layout",
            descriptor.Label,
            FindProblems(device, entries).FirstOrDefault(),
            new BindGroupLayoutPlan([.. entries.Select(ToBackend)]),
            static (backend, plan, label) => backend.CreateBindGroupLayout(plan, label),
            isHollow: entries.Length == 0);
        return new GpuBindGroupLayout(device, descriptor.Label, entries, owner, backend);
    }

    /// <summary>All that is wrong with some bindings.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createbindgrouplayout</remarks>
    internal static IEnumerable<string> FindProblems(GpuDevice device, IReadOnlyList<GpuBindGroupLayoutEntry> entries)
    {
        uint most = device.Limits.MaxBindingsPerBindGroup;
        var bindings = new HashSet<uint>();
        foreach (GpuBindGroupLayoutEntry entry in entries)
        {
            uint binding = entry.Binding;
            if (!bindings.Add(binding))
                yield return $"It has more than one entry for binding {binding}.";
            if (binding >= most)
                yield return $"It has an entry for binding {binding}, and that has to be less than {GpuSupportedLimits.NameOf(GpuLimit.MaxBindingsPerBindGroup)}, which is {most}.";

            int kinds = ((object?[])[entry.Buffer, entry.Sampler, entry.Texture, entry.StorageTexture, entry.ExternalTexture]).Count(static kind => kind is not null);
            if (kinds != 1)
                yield return $"Binding {binding} has to be for one kind of resource, and it is for {kinds}.";
            if ((entry.Visibility & ~AllStages) != 0)
                yield return $"The visibility of binding {binding} has bits that stand for nothing: 0x{(uint)(entry.Visibility & ~AllStages):x}.";

            if (entry.Visibility.HasFlag(GpuShaderStage.Vertex)
                && (entry.Buffer is { Type: GpuBufferBindingType.Storage } || entry.StorageTexture is { Access: not GpuStorageTextureAccess.ReadOnly }))
                yield return $"Shaders can write what is in binding {binding}, so the stage {GpuShaderStage.Vertex} cannot see it.";

            if (entry.Texture is { Multisampled: true } texture)
            {
                if (texture.ViewDimension != GpuTextureViewDimension.D2)
                    yield return $"Binding {binding} is for a multisampled texture, so its dimension has to be {GpuTextureViewDimension.D2}, and it is {texture.ViewDimension}.";
                if (texture.SampleType == GpuTextureSampleType.Float)
                    yield return $"Binding {binding} is for a multisampled texture, which no sampler can filter. So its sample type can be {GpuTextureSampleType.UnfilterableFloat}, but not {GpuTextureSampleType.Float}.";
            }

            if (entry.StorageTexture is { } storage)
            {
                if (storage.ViewDimension is GpuTextureViewDimension.Cube or GpuTextureViewDimension.CubeArray)
                    yield return $"Binding {binding} is for a storage texture, and there is none of the dimension {storage.ViewDimension}.";

                TextureFormatInfo format = TextureFormats.Get(storage.Format);
                GpuFeatures required = storage.Access switch
                {
                    GpuStorageTextureAccess.ReadOnly => format.ReadOnly,
                    GpuStorageTextureAccess.ReadWrite => format.ReadWrite,
                    _ => format.WriteOnly,
                };
                if (!device.Features.Has(required))
                    yield return $"Binding {binding} is for a storage texture with the access {storage.Access}, and that cannot have the format {storage.Format}{Capabilities.Without(required)}.";
            }
        }

        foreach (string problem in BindingSlots.FindProblems(entries, device.Limits))
            yield return problem;
    }

    /// <summary>What a backend gets to see of a binding.</summary>
    private static GpuBindGroupLayoutEntry ToBackend(GpuBindGroupLayoutEntry entry) =>
        // There are no frames of videos yet, only the plain textures that such a binding takes as well.
        entry.ExternalTexture is null ? entry : entry with { ExternalTexture = null, Texture = new GpuTextureBindingLayout() };
}
