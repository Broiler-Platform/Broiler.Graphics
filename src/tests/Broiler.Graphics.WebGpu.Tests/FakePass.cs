using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What is set in a pass, as a backend has it. At each draw and dispatch, this checks that nothing is missing, and that the numbers fit.</summary>
/// <param name="watch">Takes what is wrong if the condition does not hold.</param>
/// <param name="isAnnounced">Whether something was announced with a use before the pass, or before the dispatch.</param>
internal sealed class FakePass(FakeDevice device, Action<bool, string> watch, Func<object, TextureRange, ResourceUses, bool> isAnnounced)
{
    private readonly Dictionary<uint, (FakeDevice.BindGroup Group, string Offsets)> _groups = [];

    /// <summary>By their place, in units of 4 bytes.</summary>
    private readonly Dictionary<uint, string> _immediates = [];
    private readonly Dictionary<uint, (FakeDevice.Buffer Buffer, ulong Offset, ulong Size)> _vertexBuffers = [];
    private readonly SortedDictionary<string, string> _dynamicState = [];
    private readonly Attachments? _attachments;
    private (FakeDevice.Buffer Buffer, GpuIndexFormat Format, ulong Offset, ulong Size)? _indexBuffer;
    private PipelineLayoutPlan? _layout;
    private IGpuBackendPipelineLayout? _layoutObject;
    private RenderPipelinePlan? _renderPipeline;
    private string _pipeline = "";
    private uint? _query;

    /// <summary>Begins a render pass. Without a plan, it is a compute pass.</summary>
    public FakePass(FakeDevice device, Action<bool, string> watch, Func<object, TextureRange, ResourceUses, bool> isAnnounced, in RenderPassPlan plan)
        : this(device, watch, isAnnounced)
    {
        _attachments = new Attachments(plan.Width, plan.Height, [.. plan.ColorAttachments.ToArray().Select(static color => color.View is null ? null : (FakeDevice.TextureView)color.View)], plan.DepthStencilAttachment);
        watch(plan.ColorAttachments.Length == 0 || plan.ColorAttachments[^1].View is not null, "The colors of a render pass ended with nothing.");
        foreach (ColorAttachment color in plan.ColorAttachments)
            CheckColor(color);
        if (plan.DepthStencilAttachment is { } depthStencil)
            CheckDepthStencil(depthStencil);
    }

    public void SetPipeline(FakeDevice.ComputePipeline pipeline)
    {
        SetLayout(pipeline.Plan.Layout);
        _pipeline = pipeline.Name;
    }

    public void SetPipeline(FakeDevice.RenderPipeline pipeline)
    {
        RenderPipelinePlan plan = pipeline.Plan;
        SetLayout(plan.Layout);
        (_renderPipeline, _pipeline) = (plan, pipeline.Name);
        if (_attachments is null)
            return;

        IEnumerable<FakeDevice.TextureView?> views = _attachments.Colors;
        watch(plan.Targets.Select(static target => target?.Format).SequenceEqual(views.Select(static view => view?.Plan.Format)), "A pipeline was for other colors than the pass has.");
        watch(plan.DepthStencil?.Format == ((FakeDevice.TextureView?)_attachments.DepthStencil?.View)?.Plan.Format, "A pipeline was for another depth or stencil than the pass has.");
        watch(plan.Multisample.Count == _attachments.Samples, "A pipeline was for another number of samples than the pass has.");
        if (plan.DepthStencil is { } state && _attachments.DepthStencil is { } attachment)
        {
            watch(!(state.DepthWriteEnabled && attachment.IsDepthReadOnly), "A pipeline writes depths that are only to be read.");
            bool writesStencil = state.StencilWriteMask != 0
                && ((plan.Primitive.CullMode != GpuCullMode.Front && IsWriting(state.StencilFront)) || (plan.Primitive.CullMode != GpuCullMode.Back && IsWriting(state.StencilBack)));
            watch(!(writesStencil && attachment.IsStencilReadOnly), "A pipeline writes stencil values that are only to be read.");
        }

        static bool IsWriting(GpuStencilFaceState face) => (face.FailOp, face.DepthFailOp, face.PassOp) != (GpuStencilOperation.Keep, GpuStencilOperation.Keep, GpuStencilOperation.Keep);
    }

    public void SetBindGroup(uint index, FakeDevice.BindGroup group, ReadOnlySpan<uint> dynamicOffsets)
    {
        if (_layout is null || index >= _layout.Groups.Count || _layout.Groups[(int)index] is not FakeDevice.BindGroupLayout wanted)
        {
            watch(false, "A bind group was set for a pipeline that has no such group.");
            return;
        }

        IReadOnlyList<GpuBindGroupLayoutEntry> entries = ((FakeDevice.BindGroupLayout)group.Plan.Layout).Plan.Entries;
        watch(entries.SequenceEqual(wanted.Plan.Entries), "A bind group was set for a pipeline that has another layout there.");
        int count = 0;
        foreach ((GpuBindGroupLayoutEntry entry, BoundResource resource) in entries.Zip(group.Plan.Resources))
        {
            if (entry.Buffer is not { HasDynamicOffset: true } layout)
                continue;
            if (count < dynamicOffsets.Length)
            {
                uint offset = dynamicOffsets[count];
                GpuLimit alignment = layout.Type == GpuBufferBindingType.Uniform ? GpuLimit.MinUniformBufferOffsetAlignment : GpuLimit.MinStorageBufferOffsetAlignment;
                watch(offset % device.Plan.Limits[alignment] == 0, "A dynamic offset was not where a buffer can begin.");
                watch(resource.Offset + offset + resource.Size <= ((FakeDevice.Buffer)resource.Buffer!).Plan.Size, "A dynamic offset led beyond the end of a buffer.");
            }

            count++;
        }

        watch(count == dynamicOffsets.Length, $"A bind group came with {dynamicOffsets.Length} dynamic offsets, and it takes {count}.");
        _groups[index] = (group, string.Join(' ', dynamicOffsets.ToArray()));
    }

    public void SetImmediates(uint offset, ReadOnlySpan<byte> data)
    {
        watch(offset % 4 == 0 && data.Length % 4 == 0 && data.Length > 0, "Immediate data did not begin or end at a multiple of 4.");
        watch(_layout is not null && offset + data.Length <= _layout.ImmediateSize, "There was more immediate data than the pipeline has room for.");
        for (int place = 0; place < data.Length; place += 4)
            _immediates[(offset + (uint)place) / 4] = Convert.ToHexString(data.Slice(place, 4));
    }

    public void SetVertexBuffer(uint slot, FakeDevice.Buffer buffer, ulong offset, ulong size)
    {
        watch(slot < device.Plan.Limits.MaxVertexBuffers, "There was a vertex buffer that no device has.");
        watch(offset % 4 == 0 && offset + size <= buffer.Plan.Size, "A vertex buffer was not where one can be.");
        _vertexBuffers[slot] = (buffer, offset, size);
    }

    public void SetIndexBuffer(FakeDevice.Buffer buffer, GpuIndexFormat format, ulong offset, ulong size)
    {
        watch(offset % (format == GpuIndexFormat.Uint16 ? 2ul : 4) == 0 && offset + size <= buffer.Plan.Size, "An index buffer was not where one can be.");
        _indexBuffer = (buffer, format, offset, size);
    }

    public void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth)
    {
        float most = device.Plan.Limits.MaxTextureDimension2D;
        watch(width >= 0 && width <= most && height >= 0 && height <= most, "A viewport had a size that no GPU has.");
        watch(x >= -2 * most && y >= -2 * most && x + width <= 2 * most - 1 && y + height <= 2 * most - 1, "A viewport was too far away.");
        watch(minDepth >= 0 && minDepth <= maxDepth && maxDepth <= 1, "A viewport had depths that there are not.");
        _dynamicState["viewport"] = $"{x} {y} {width} {height} {minDepth} {maxDepth}";
    }

    public void SetScissorRect(uint x, uint y, uint width, uint height)
    {
        watch(_attachments is null || ((ulong)x + width <= _attachments.Width && (ulong)y + height <= _attachments.Height), "A scissor rectangle went beyond the attachments.");
        _dynamicState["scissor"] = $"{x} {y} {width} {height}";
    }

    public void SetBlendConstant(in GpuColor color) => _dynamicState["blend"] = $"{color.R} {color.G} {color.B} {color.A}";

    public void SetStencilReference(uint reference)
    {
        watch(reference <= 0xFF, "A stencil value had more than 8 bits.");
        _dynamicState["stencil"] = $"{reference}";
    }

    public void Dispatch(uint countX, uint countY, uint countZ)
    {
        uint most = device.Plan.Limits.MaxComputeWorkgroupsPerDimension;
        watch(countX > 0 && countY > 0 && countZ > 0, "A dispatch was empty.");
        watch(countX <= most && countY <= most && countZ <= most, "A dispatch was larger than the device allows.");
        CheckBindings();
        Describe($"Dispatch {countX} {countY} {countZ}");
    }

    public void DispatchIndirect(FakeDevice.Buffer buffer, ulong offset)
    {
        CheckIndirect(buffer, offset, 12);
        CheckBindings();
        Describe($"DispatchIndirect {buffer.Name} {offset}");
    }

    public void Draw(uint vertices, uint instances, uint firstVertex, uint firstInstance)
    {
        watch(vertices > 0 && instances > 0, "A draw was empty.");
        CheckDraw((ulong)firstVertex + vertices, (ulong)firstInstance + instances);
        Describe($"Draw {vertices} {instances} {firstVertex} {firstInstance}");
    }

    public void DrawIndexed(uint indices, uint instances, uint firstIndex, int baseVertex, uint firstInstance)
    {
        watch(indices > 0 && instances > 0, "A draw was empty.");
        CheckIndices((ulong)firstIndex + indices);
        CheckDraw(null, (ulong)firstInstance + instances);
        Describe($"DrawIndexed {indices} {instances} {firstIndex} {baseVertex} {firstInstance}", isIndexed: true);
    }

    public void DrawIndirect(FakeDevice.Buffer buffer, ulong offset, bool isIndexed)
    {
        CheckIndirect(buffer, offset, isIndexed ? 20u : 16);
        if (isIndexed)
            CheckIndices(0);
        CheckDraw(null, null);
        Describe($"Draw{(isIndexed ? "Indexed" : "")}Indirect {buffer.Name} {offset}", isIndexed);
    }

    public void BeginQuery(uint index)
    {
        watch(_query is null, "An occlusion query began in another one.");
        _query = index;
    }

    public void EndQuery(uint index)
    {
        watch(_query == index, "An occlusion query ended that had not begun.");
        _query = null;
    }

    public void End() => watch(_query is null, "An occlusion query did not end.");

    private void SetLayout(IGpuBackendPipelineLayout layout)
    {
        // With another layout, a GPU has nothing of this any more.
        if (_layoutObject != layout)
        {
            _groups.Clear();
            _immediates.Clear();
        }

        _layoutObject = layout;
        _layout = ((FakeDevice.PipelineLayout)layout).Plan;
    }

    private void CheckColor(in ColorAttachment color)
    {
        if (color.View is not FakeDevice.TextureView view)
        {
            watch(color.ResolveTarget is null, "An empty place among the colors had a resolve target.");
            return;
        }

        TextureFormatInfo format = TextureFormats.Get(view.Plan.Format);
        watch(format.Color is not null, "A render pass drew colors to something that has none.");
        CheckView(view, ResourceUses.ColorAttachment);
        (_, _, uint depth) = GetSize(view);
        watch(color.DepthSlice < (view.Plan.Dimension == GpuTextureViewDimension.D3 ? depth : 1), "A render pass drew to a slice that is not there.");
        watch(color.LoadOp == GpuLoadOp.Clear || color.ClearValue == default, "There was a color to clear with, and nothing was to be cleared.");
        if (color.LoadOp == GpuLoadOp.Clear && format.Color?.SampleType is GpuTextureSampleType.Sint or GpuTextureSampleType.Uint)
        {
            bool isSigned = format.Color!.SampleType == GpuTextureSampleType.Sint;
            double least = isSigned ? int.MinValue : 0, most = isSigned ? int.MaxValue : uint.MaxValue;
            watch(
                ((double[])[color.ClearValue.R, color.ClearValue.G, color.ClearValue.B, color.ClearValue.A]).All(value => value == Math.Floor(value) && value >= least && value <= most),
                "A texture of integers was to be cleared to something else.");
        }

        if (color.ResolveTarget is not FakeDevice.TextureView target)
            return;
        CheckView(target, ResourceUses.ColorAttachment);
        watch((((FakeDevice.Texture)view.Plan.Texture).Plan.SampleCount, ((FakeDevice.Texture)target.Plan.Texture).Plan.SampleCount) == (4, 1), "Something was to be resolved that has not several samples, or into something that has.");
        watch(view.Plan.Format == target.Plan.Format, "Something was to be resolved into another format.");
    }

    private void CheckDepthStencil(in DepthStencilAttachment attachment)
    {
        var view = (FakeDevice.TextureView)attachment.View;
        TextureFormatInfo format = TextureFormats.Get(view.Plan.Format);
        foreach ((GpuTextureAspect aspect, bool isThere, bool isReadOnly, GpuLoadOp loadOp, GpuStoreOp storeOp) in ((GpuTextureAspect, bool, bool, GpuLoadOp, GpuStoreOp)[])
        [
            (GpuTextureAspect.DepthOnly, format.Depth is not null, attachment.IsDepthReadOnly, attachment.DepthLoadOp, attachment.DepthStoreOp),
            (GpuTextureAspect.StencilOnly, format.Stencil is not null, attachment.IsStencilReadOnly, attachment.StencilLoadOp, attachment.StencilStoreOp),
        ])
        {
            watch(isThere || isReadOnly, "A render pass was to write something that the format does not have.");
            watch(!isReadOnly || (loadOp, storeOp) == (GpuLoadOp.Load, GpuStoreOp.Store), "Something that is only read was not loaded and stored.");
            if (isThere)
                CheckView(view, isReadOnly ? ResourceUses.DepthStencilRead : ResourceUses.DepthStencilAttachment, format.HasDepthAndStencil ? aspect : GpuTextureAspect.All);
        }

        watch(
            (attachment.DepthLoadOp == GpuLoadOp.Clear || attachment.DepthClearValue == 0) && (attachment.StencilLoadOp == GpuLoadOp.Clear || attachment.StencilClearValue == 0),
            "There was something to clear with, and nothing was to be cleared.");
        watch(attachment.DepthClearValue is >= 0 and <= 1, "Depths were to be cleared to something that is none.");
        watch(attachment.StencilClearValue <= 0xFF, "A stencil value had more than 8 bits.");
    }

    private void CheckView(FakeDevice.TextureView view, ResourceUses use, GpuTextureAspect aspect = GpuTextureAspect.All)
    {
        (uint width, uint height, _) = GetSize(view);
        watch((width, height) == (_attachments!.Width, _attachments.Height), "An attachment had another size than the pass.");
        watch(((FakeDevice.Texture)view.Plan.Texture).Plan.SampleCount == _attachments.Samples || use == ResourceUses.ColorAttachment, "An attachment had another number of samples than the pass.");
        watch(view.Plan is { Range: { MipLevelCount: 1, ArrayLayerCount: 1 }, Swizzle: "rgba" } && view.Plan.Usage.HasFlag(GpuTextureUsage.RenderAttachment), "An attachment was a view that nobody can draw to.");
        watch(isAnnounced(view.Plan.Texture, view.Plan.Range with { Aspect = aspect }, use), $"An attachment was not announced: {use}.");
    }

    private static GpuExtent3D GetSize(FakeDevice.TextureView view)
    {
        TexturePlan texture = ((FakeDevice.Texture)view.Plan.Texture).Plan;
        int level = (int)view.Plan.Range.BaseMipLevel;
        return new GpuExtent3D(Math.Max(1, texture.Size.Width >> level), Math.Max(1, texture.Size.Height >> level), Math.Max(1, texture.Size.DepthOrArrayLayers >> level));
    }

    /// <summary>Checks that all is set that belongs to the layout of the pipeline, and that it was announced.</summary>
    private void CheckBindings()
    {
        if (_layout is null)
        {
            watch(false, "Nothing was set that could run.");
            return;
        }

        foreach ((int index, IGpuBackendBindGroupLayout? layout) in _layout.Groups.Index())
        {
            if (layout is null)
                continue;
            if (!_groups.TryGetValue((uint)index, out (FakeDevice.BindGroup Group, string Offsets) bound))
            {
                watch(false, "A bind group was missing.");
                continue;
            }

            FakeDevice.BindGroup group = bound.Group;

            foreach ((GpuBindGroupLayoutEntry entry, BoundResource resource) in ((FakeDevice.BindGroupLayout)group.Plan.Layout).Plan.Entries.Zip(group.Plan.Resources))
            {
                ResourceUses use = entry switch
                {
                    { Buffer.Type: GpuBufferBindingType.Uniform } => ResourceUses.Uniform,
                    { Buffer.Type: GpuBufferBindingType.Storage } or { StorageTexture.Access: not GpuStorageTextureAccess.ReadOnly } => ResourceUses.Storage,
                    { Texture: not null } => ResourceUses.Sampled,
                    _ => ResourceUses.StorageRead,
                };
                bool isRight = entry.Sampler is not null
                    || (resource.Buffer is { } buffer ? isAnnounced(buffer, default, use) : isAnnounced(((FakeDevice.TextureView)resource.TextureView!).Plan.Texture, ((FakeDevice.TextureView)resource.TextureView).Plan.Range, use));
                watch(isRight, $"Something in a bind group was not announced: {use}.");
            }
        }

        watch(Enumerable.Range(0, (int)_layout.ImmediateSize / 4).All(slot => _immediates.ContainsKey((uint)slot)), "Some immediate data was missing.");
    }

    /// <param name="vertices">How many there have to be. Null if nobody knows.</param>
    private void CheckDraw(ulong? vertices, ulong? instances)
    {
        CheckBindings();
        watch(_dynamicState.Count == 4, "A draw came before everything was set that a render pass has.");
        foreach ((int slot, GpuVertexBufferLayout? layout) in (_renderPipeline?.VertexBuffers ?? []).Index())
        {
            if (layout is null)
                continue;
            if (!_vertexBuffers.TryGetValue((uint)slot, out (FakeDevice.Buffer Buffer, ulong Offset, ulong Size) bound))
            {
                watch(false, "A vertex buffer was missing.");
                continue;
            }

            ulong last = layout.Attributes.Select(static attribute => attribute.Offset + VertexFormats.Get(attribute.Format).Bytes).DefaultIfEmpty().Max();
            ulong count = (layout.StepMode == GpuVertexStepMode.Vertex ? vertices : instances) ?? 0;
            watch(count == 0 || (count - 1) * layout.ArrayStride + last <= bound.Size, "A draw went beyond the end of a vertex buffer.");
        }
    }

    private void CheckIndices(ulong count)
    {
        if (_indexBuffer is not var (_, format, _, size))
        {
            watch(false, "The index buffer was missing.");
            return;
        }

        watch(count * (format == GpuIndexFormat.Uint16 ? 2ul : 4) <= size, "A draw went beyond the end of the index buffer.");
        watch(_renderPipeline is not { Primitive: { Topology: GpuPrimitiveTopology.LineStrip or GpuPrimitiveTopology.TriangleStrip, StripIndexFormat: var wanted } } || wanted == format, "Strips were drawn with indices of another format.");
    }

    /// <summary>Writes down a draw or a dispatch, with all that is set and that the pipeline uses.</summary>
    private void Describe(string command, bool isIndexed = false)
    {
        if (device.Draws is null)
            return;

        var parts = new List<string> { command, _pipeline };
        foreach ((uint index, (FakeDevice.BindGroup group, string offsets)) in _groups.Where(group => _layout!.Groups[(int)group.Key] is not null).OrderBy(static group => group.Key))
            parts.Add($"group {index}: {group.Name} {offsets}");
        if (_layout!.ImmediateSize > 0)
            parts.Add($"immediates: {string.Concat(_immediates.OrderBy(static slot => slot.Key).Select(static slot => slot.Value))}");
        foreach ((uint slot, (FakeDevice.Buffer buffer, ulong offset, ulong size)) in _vertexBuffers.Where(buffer => _renderPipeline!.VertexBuffers.ElementAtOrDefault((int)buffer.Key) is not null).OrderBy(static buffer => buffer.Key))
            parts.Add($"vertices {slot}: {buffer.Name} {offset} {size}");
        if (isIndexed && _indexBuffer is var (indices, format, start, length))
            parts.Add($"indices: {indices.Name} {format} {start} {length}");
        device.Draws.Add(string.Join(", ", parts.Concat(_dynamicState.Select(static state => $"{state.Key}: {state.Value}"))));
    }

    private void CheckIndirect(FakeDevice.Buffer buffer, ulong offset, uint size) =>
        watch(offset % 4 == 0 && offset + size <= buffer.Plan.Size, "The numbers of a draw or dispatch were not where they can be.");

    private sealed record Attachments(uint Width, uint Height, IReadOnlyList<FakeDevice.TextureView?> Colors, DepthStencilAttachment? DepthStencil)
    {
        public uint Samples { get; } = ((FakeDevice.Texture)(Colors.OfType<FakeDevice.TextureView>().FirstOrDefault() ?? (FakeDevice.TextureView)DepthStencil!.Value.View).Plan.Texture).Plan.SampleCount;
    }
}
