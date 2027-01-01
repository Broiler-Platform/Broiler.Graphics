using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a bind group to create.</summary>
public sealed class GpuBindGroupDescriptor : GpuObjectDescriptor
{
    /// <summary>Says what goes into the group.</summary>
    public required GpuBindGroupLayout Layout { get; init; }

    /// <summary>One entry for each binding of the layout, in any order.</summary>
    public required IReadOnlyList<GpuBindGroupEntry> Entries { get; init; }
}

/// <summary>What goes into one binding of a bind group.</summary>
/// <param name="Binding">The number of the binding.</param>
/// <param name="Resource">A sampler, a texture or a view of one, a buffer or a part of one.</param>
public readonly record struct GpuBindGroupEntry(uint Binding, GpuBindingResource Resource);

/// <summary>A part of a buffer that goes into a binding.</summary>
/// <param name="Buffer">The buffer.</param>
/// <param name="Offset">Where the part begins, in bytes. A device asks for a multiple of a limit, which depends on what the binding is for.</param>
/// <param name="Size">How many bytes it has. Without this, it goes up to the end of the buffer.</param>
public readonly record struct GpuBufferBinding(GpuBuffer Buffer, ulong Offset = 0, ulong? Size = null);

/// <summary>Anything that goes into a binding. Samplers, textures, views of them, buffers and parts of them all convert to this by themselves.</summary>
public readonly struct GpuBindingResource
{
    private GpuBindingResource(GpuResource thing, ulong offset = 0, ulong? size = null) => (Thing, Offset, Size) = (thing, offset, size);

    /// <summary>The sampler, texture, view or buffer. Null if there is none.</summary>
    internal GpuResource? Thing { get; }

    /// <summary>For a buffer, where the part begins.</summary>
    internal ulong Offset { get; }

    /// <summary>For a buffer, how many bytes are meant. Null for all that follow.</summary>
    internal ulong? Size { get; }

    /// <summary>Puts a sampler into a binding.</summary>
    public static implicit operator GpuBindingResource(GpuSampler sampler) => new(sampler);

    /// <summary>Puts all of a texture into a binding, in the way that a view shows it which leaves everything out.</summary>
    public static implicit operator GpuBindingResource(GpuTexture texture) => new(texture);

    /// <summary>Puts a view of a texture into a binding.</summary>
    public static implicit operator GpuBindingResource(GpuTextureView view) => new(view);

    /// <summary>Puts all of a buffer into a binding.</summary>
    public static implicit operator GpuBindingResource(GpuBuffer buffer) => new(buffer);

    /// <summary>Puts a part of a buffer into a binding.</summary>
    public static implicit operator GpuBindingResource(GpuBufferBinding part) => new(part.Buffer, part.Offset, part.Size);
}

/// <summary>What shaders get at together: buffers, textures and samplers, as a <see cref="GpuBindGroupLayout"/> says.</summary>
/// <remarks>A group holds on to what is in it. So as long as somebody has the group, or the GPU uses it, nothing in it goes back for being dropped.</remarks>
public sealed class GpuBindGroup : GpuResource
{
    /// <param name="backend">Null if it could not be created.</param>
    private GpuBindGroup(GpuBindGroupLayout layout, string label, IReadOnlyList<GroupBinding> bindings, GpuDevice device, IGpuBackendBindGroup? backend)
        : base(device, label, backend)
    {
        Layout = layout;
        Bindings = bindings;
        Uses = [.. bindings.Where(static binding => binding.Uses != ResourceUses.None).Select(static binding => binding.ToUse())];
        WritableBindings = [.. bindings.Index().Where(static binding => binding.Item.Uses is ResourceUses.Storage or UsageScope.WriteOnlyStorage).Select(static binding => binding.Index)];
    }

    internal GpuBindGroupLayout Layout { get; }

    /// <summary>What is in it, in the order of the layout.</summary>
    internal IReadOnlyList<GroupBinding> Bindings { get; }

    /// <summary>The buffers and textures in it, and what shaders do with them. It does not matter which stages see them.</summary>
    internal ResourceUse[] Uses { get; }

    /// <summary>Which of the bindings shaders can write to.</summary>
    internal int[] WritableBindings { get; }

    private protected override string Kind => "bind group";

    internal override string? FindUseProblem()
    {
        foreach (GroupBinding binding in Bindings)
        {
            if ((binding.Buffer?.FindUseProblem() ?? binding.TextureView?.FindUseProblem()) is { } problem)
                return problem;
        }

        return null;
    }

    /// <summary>Creates a group. If that cannot be, the device has an error, and the group is invalid.</summary>
    internal static GpuBindGroup Create(GpuDevice device, GpuBindGroupDescriptor descriptor)
    {
        GroupBinding[] bindings = [];
        string? problem = FindProblems(device, descriptor).FirstOrDefault();
        if (problem is null)
        {
            Dictionary<uint, GpuBindingResource> resources = descriptor.Entries.ToDictionary(static entry => entry.Binding, static entry => entry.Resource);
            bindings = [.. descriptor.Layout.Entries.Select(entry => GroupBinding.Create(entry, resources[entry.Binding]))];

            // A texture gets a view for this, and there may be no memory for that.
            problem = bindings.Select(binding => binding.TextureView?.FindProblem(device)).FirstOrDefault(static problem => problem is not null);
        }

        IGpuBackendBindGroup? backend = device.Create(
            "bind group",
            descriptor.Label,
            problem,
            (descriptor.Layout, Bindings: bindings),
            static (backend, plan, label) => backend.CreateBindGroup(
                new BindGroupPlan((IGpuBackendBindGroupLayout)plan.Layout.Entry!.Resource, [.. plan.Bindings.Select(static binding => binding.ToBackend())]), label),
            isHollow: bindings.Length == 0 || bindings.Any(static binding => binding.IsDestroyed));
        return new GpuBindGroup(descriptor.Layout, descriptor.Label, bindings, device, backend);
    }

    /// <summary>All that is wrong with a descriptor.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createbindgroup</remarks>
    internal static IEnumerable<string> FindProblems(GpuDevice device, GpuBindGroupDescriptor descriptor)
    {
        if (descriptor.Layout.FindProblem(device) is { } layoutProblem)
        {
            // Nobody knows then what is to go into the group.
            yield return layoutProblem;
            yield break;
        }

        Dictionary<uint, GpuBindGroupLayoutEntry> layout = descriptor.Layout.Entries.ToDictionary(static entry => entry.Binding);
        if (descriptor.Entries.Count != layout.Count)
            yield return $"The number of its entries is {descriptor.Entries.Count}, and that of its layout is {layout.Count}.";

        // The specification does not say that one binding cannot have two entries. But then another one would have none.
        var bindings = new HashSet<uint>();
        foreach ((uint binding, GpuBindingResource resource) in descriptor.Entries)
        {
            if (!bindings.Add(binding))
                yield return $"It has more than one entry for binding {binding}.";
            if (!layout.TryGetValue(binding, out GpuBindGroupLayoutEntry? entry))
            {
                yield return $"Its layout has no binding {binding}.";
                continue;
            }

            foreach (string problem in FindProblems(device, entry, resource))
                yield return problem;
        }
    }

    /// <summary>All that is wrong with what is to go into a binding.</summary>
    private static IEnumerable<string> FindProblems(GpuDevice device, GpuBindGroupLayoutEntry entry, GpuBindingResource resource)
    {
        (string kind, bool isRight) =
            entry.Buffer is not null ? ("buffer", resource.Thing is GpuBuffer)
            : entry.Sampler is not null ? ("sampler", resource.Thing is GpuSampler)
            : ("texture", resource.Thing is GpuTexture or GpuTextureView);
        if (!isRight)
            return [$"Binding {entry.Binding} takes a {kind}, and it gets {(resource.Thing is null ? "nothing" : $"the {resource.Thing}")}."];
        if (resource.Thing!.FindProblem(device) is { } problem)
            return [$"{problem} It is to go into binding {entry.Binding}."];

        return resource.Thing switch
        {
            GpuBuffer buffer => FindBufferProblems(device.Limits, entry.Binding, entry.Buffer!, buffer, resource.Offset, GroupBinding.GetSize(buffer, resource)),
            GpuSampler sampler => FindSamplerProblems(entry.Binding, entry.Sampler!.Type, sampler),
            GpuTexture texture => FindTextureProblems(device.Features, entry, texture, texture, GpuTextureView.Complete(texture, new GpuTextureViewDescriptor())),
            GpuTextureView view => FindTextureProblems(device.Features, entry, view, view.Texture, view.Shape),
            _ => [],
        };
    }

    private static IEnumerable<string> FindBufferProblems(GpuSupportedLimits limits, uint binding, GpuBufferBindingLayout layout, GpuBuffer buffer, ulong offset, ulong size)
    {
        bool isUniform = layout.Type == GpuBufferBindingType.Uniform;
        GpuBufferUsage usage = isUniform ? GpuBufferUsage.Uniform : GpuBufferUsage.Storage;
        GpuLimit most = isUniform ? GpuLimit.MaxUniformBufferBindingSize : GpuLimit.MaxStorageBufferBindingSize;
        GpuLimit alignment = isUniform ? GpuLimit.MinUniformBufferOffsetAlignment : GpuLimit.MinStorageBufferOffsetAlignment;
        if (!buffer.Usage.HasFlag(usage))
            yield return $"Binding {binding} takes a buffer with the usage {usage}, and the {buffer} has {buffer.Usage}.";
        if (size == 0)
            yield return $"Binding {binding} gets nothing of the {buffer}, which has {buffer.Size} bytes, from {offset} on.";
        else if (!buffer.Includes(offset, size))
            yield return $"Binding {binding} gets {size} bytes from {offset} on, and the {buffer} has {buffer.Size}.";
        if (size < layout.MinBindingSize)
            yield return $"Binding {binding} takes {layout.MinBindingSize} bytes at least, and it gets {size}.";
        if (size > limits[most])
            yield return $"Binding {binding} gets {size} bytes, and {GpuSupportedLimits.NameOf(most)} is {limits[most]}.";
        if (offset % limits[alignment] != 0)
            yield return $"Binding {binding} gets the {buffer} from {offset} on, and that has to be a multiple of {GpuSupportedLimits.NameOf(alignment)}, which is {limits[alignment]}.";
        if (!isUniform && size % 4 != 0)
            yield return $"Binding {binding} is for a storage buffer, so it gets a multiple of 4 bytes, and not {size}.";
    }

    private static IEnumerable<string> FindSamplerProblems(uint binding, GpuSamplerBindingType type, GpuSampler sampler)
    {
        if (type == GpuSamplerBindingType.Comparison && !sampler.IsComparison)
            yield return $"Binding {binding} takes a sampler that compares, and the {sampler} does not.";
        if (type != GpuSamplerBindingType.Comparison && sampler.IsComparison)
            yield return $"Binding {binding} takes a sampler that does not compare, and the {sampler} does.";
        if (type == GpuSamplerBindingType.NonFiltering && sampler.IsFiltering)
            yield return $"Binding {binding} takes a sampler that does not filter, and the {sampler} does.";
    }

    /// <param name="thing">What is to go into the binding: the texture or a view of it.</param>
    /// <param name="shape">How the texture is shown there.</param>
    private static IEnumerable<string> FindTextureProblems(GpuFeatures features, GpuBindGroupLayoutEntry entry, GpuResource thing, GpuTexture texture, ViewShape shape)
    {
        uint binding = entry.Binding;
        GpuTextureUsage usage = entry.StorageTexture is null ? GpuTextureUsage.TextureBinding : GpuTextureUsage.StorageBinding;
        GpuTextureViewDimension dimension = entry.Texture?.ViewDimension ?? entry.StorageTexture?.ViewDimension ?? GpuTextureViewDimension.D2;
        if (!shape.Usage.HasFlag(usage))
            yield return $"Binding {binding} takes a texture with the usage {usage}, and the {thing} has {shape.Usage}.";
        if (shape.Dimension != dimension)
            yield return $"Binding {binding} takes a texture as {dimension}, and the {thing} is one as {shape.Dimension}.";

        // Storage textures never have more than one sample.
        bool isMultisampled = entry.Texture is { Multisampled: true };
        if (entry.StorageTexture is null && isMultisampled != texture.SampleCount > 1)
            yield return $"Binding {binding} takes a texture with {(isMultisampled ? "several samples" : "one sample")} of each texel, and the {thing} has {texture.SampleCount}.";

        TextureFormatInfo format = TextureFormats.Get(shape.Format);
        if (entry.Texture is { } sampled)
        {
            if (format.HasDepthAndStencil)
                yield return $"Binding {binding} takes either depth or stencil, and the {thing} shows both.";
            else if (!format.OnlyPart.HasSampleType(sampled.SampleType, features))
                yield return $"Binding {binding} takes the sample type {sampled.SampleType}, which the format {shape.Format} does not have{(sampled.SampleType == GpuTextureSampleType.Float ? Capabilities.Without(format.OnlyPart.Filterable) : "")}.";
        }
        else
        {
            // This is for storage textures, and for plain ones in the place of a frame of a video.
            GpuTextureFormat[] formats = entry.StorageTexture is { } storage ? [storage.Format] : [GpuTextureFormat.Rgba8Unorm, GpuTextureFormat.Bgra8Unorm, GpuTextureFormat.Rgba16Float];
            if (!formats.Contains(shape.Format))
                yield return $"Binding {binding} takes the format {string.Join(" or ", formats)}, and the {thing} has {shape.Format}.";
            if (shape.Range.MipLevelCount != 1)
                yield return $"Binding {binding} takes one mip level, and the {thing} shows {shape.Range.MipLevelCount}.";
            if (entry.StorageTexture is not null && shape.Swizzle != "rgba")
                yield return $"Binding {binding} is for a storage texture, so the swizzle has to be rgba, and that of the {thing} is {shape.Swizzle}.";
        }
    }
}

/// <summary>What a bind group has in one place.</summary>
/// <param name="Entry">What the layout says of it.</param>
/// <param name="Buffer">The buffer, if the place is for one. Otherwise it has a sampler or a view.</param>
/// <param name="Offset">Where the part of the buffer begins.</param>
/// <param name="Size">How many bytes that has. Never 0 for a buffer.</param>
internal readonly record struct GroupBinding(GpuBindGroupLayoutEntry Entry, GpuBuffer? Buffer, ulong Offset, ulong Size, GpuSampler? Sampler, GpuTextureView? TextureView)
{
    /// <summary>Whether something is destroyed that the GPU would need.</summary>
    public bool IsDestroyed => Buffer is { IsDestroyed: true } || TextureView is { Texture.IsDestroyed: true };

    /// <summary>What shaders do with it. A sampler counts for nothing here.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#binding-usage</remarks>
    public ResourceUses Uses => Entry switch
    {
        { Buffer.Type: GpuBufferBindingType.Uniform } => ResourceUses.Uniform,
        { Buffer.Type: GpuBufferBindingType.Storage } or { StorageTexture.Access: GpuStorageTextureAccess.ReadWrite } => ResourceUses.Storage,
        { Buffer: not null } or { StorageTexture.Access: GpuStorageTextureAccess.ReadOnly } => ResourceUses.StorageRead,
        { StorageTexture: not null } => UsageScope.WriteOnlyStorage,
        { Sampler: null } => ResourceUses.Sampled,
        _ => ResourceUses.None,
    };

    public static GroupBinding Create(GpuBindGroupLayoutEntry entry, GpuBindingResource resource) => resource.Thing switch
    {
        GpuBuffer buffer => new GroupBinding(entry, buffer, resource.Offset, GetSize(buffer, resource), null, null),
        GpuSampler sampler => new GroupBinding(entry, null, 0, 0, sampler, null),
        GpuTexture texture => new GroupBinding(entry, null, 0, 0, null, texture.CreateView()),
        var view => new GroupBinding(entry, null, 0, 0, null, (GpuTextureView)view!),
    };

    /// <summary>How many bytes of a buffer are meant.</summary>
    public static ulong GetSize(GpuBuffer buffer, GpuBindingResource resource) => resource.Size ?? buffer.GetRest(resource.Offset);

    /// <summary>The same for a whole buffer, or for all that the view shows of a texture.</summary>
    public ResourceUse ToUse() => Buffer is not null ? new ResourceUse(Buffer, default, Uses) : new ResourceUse(TextureView!.Texture, TextureView.Shape.Range, Uses);

    public BoundResource ToBackend() =>
        Buffer is not null ? new BoundResource((IGpuBackendBuffer)Buffer.Entry!.Resource, Offset, Size)
        : Sampler is not null ? new BoundResource((IGpuBackendSampler)Sampler.Entry!.Resource)
        : new BoundResource((IGpuBackendTextureView)TextureView!.Entry!.Resource);
}
