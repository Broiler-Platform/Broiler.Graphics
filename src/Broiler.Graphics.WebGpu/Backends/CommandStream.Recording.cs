using System;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGpu.Backends;

// The half that the core uses: a method for each command, by the name that it has in ICommandTarget. The encoders have checked everything
// before they call. What belongs to a promise of ICommandTarget and can be kept here is kept here.
public sealed partial class CommandStream
{
    /// <summary>Names an object that no command uses. The queue looks at it all the same.</summary>
    internal void Hold(GpuResource resource) => Name(resource);

    /// <summary>Notes how the open render pass, or the dispatch that comes next, uses a buffer.</summary>
    internal void UseBuffer(GpuResource buffer, ResourceUses uses) =>
        _uses.Add() = new Use(UseKind.Buffer, Name<IGpuBackendBuffer>(buffer), uses, default, 0);

    /// <summary>Notes how the open render pass, or the dispatch that comes next, uses a part of a texture.</summary>
    internal void UseTexture(GpuResource texture, in TextureRange range, ResourceUses uses) =>
        _uses.Add() = new Use(UseKind.Texture, Name<IGpuBackendTexture>(texture), uses, range, 0);

    internal void CopyBufferToBuffer(GpuResource source, ulong sourceOffset, GpuResource destination, ulong destinationOffset, ulong size)
    {
        // An empty copy is not a command. Its buffers are named all the same, because a submission has to look at them.
        int from = Name<IGpuBackendBuffer>(source), to = Name<IGpuBackendBuffer>(destination);
        if (size > 0)
            Add(Kind.CopyBufferToBuffer).BufferCopy = new BufferCopy(from, to, sourceOffset, destinationOffset, size);
    }

    internal void CopyBufferToTexture(GpuResource source, in TexelLayout sourceLayout, GpuResource destination, in TexelRegion destinationRegion) =>
        AddTexelCopy(Kind.CopyBufferToTexture, new TexelCopy(
            Name<IGpuBackendBuffer>(source), Name<IGpuBackendTexture>(destination), sourceLayout, SourceRegion: default, destinationRegion), destinationRegion);

    internal void CopyTextureToBuffer(GpuResource source, in TexelRegion sourceRegion, GpuResource destination, in TexelLayout destinationLayout) =>
        AddTexelCopy(Kind.CopyTextureToBuffer, new TexelCopy(
            Name<IGpuBackendTexture>(source), Name<IGpuBackendBuffer>(destination), destinationLayout, sourceRegion, DestinationRegion: default), sourceRegion);

    internal void CopyTextureToTexture(GpuResource source, in TexelRegion sourceRegion, GpuResource destination, in TexelRegion destinationRegion) =>
        AddTexelCopy(Kind.CopyTextureToTexture, new TexelCopy(
            Name<IGpuBackendTexture>(source), Name<IGpuBackendTexture>(destination), Layout: default, sourceRegion, destinationRegion), sourceRegion);

    internal void ClearBuffer(GpuResource buffer, ulong offset, ulong size)
    {
        int index = Name<IGpuBackendBuffer>(buffer);
        if (size > 0)
            Add(Kind.ClearBuffer).BufferRange = new BufferRange(index, 0, offset, size);
    }

    internal void ClearTexture(GpuResource texture, in TextureRange range) =>
        Add(Kind.ClearTexture).TextureClear = new TextureClear(Name<IGpuBackendTexture>(texture), range);

    internal void ResolveQuerySet(GpuResource querySet, uint firstQuery, uint queryCount, GpuResource destination, ulong destinationOffset)
    {
        int from = Name<IGpuBackendQuerySet>(querySet), to = Name<IGpuBackendBuffer>(destination);
        if (queryCount > 0)
            Add(Kind.ResolveQuerySet).QueryResolve = new QueryResolve(from, firstQuery, queryCount, to, destinationOffset);
    }

    internal void WriteTimestamp(GpuResource querySet, uint queryIndex) =>
        Add(Kind.WriteTimestamp).Query = new Query(Name<IGpuBackendQuerySet>(querySet), queryIndex);

    internal void BeginComputePass(string label) => AddLabel(Kind.BeginComputePass, label);

    internal void EndComputePass() => Add(Kind.EndComputePass);

    /// <summary>Begins a render pass. Its attachments follow, and then its commands.</summary>
    internal void BeginRenderPass(string label, uint width, uint height, GpuResource? occlusionQuerySet)
    {
        Add(Kind.BeginRenderPass).Index = _renderPasses.Count;
        _renderPasses.Add(new RenderPass
        {
            Label = label,
            Width = width,
            Height = height,
            ColorAttachments = new Slice(_colorAttachments.Count, 0),
            Contents = new Slice(_attachmentContents.Count, 0),
            OcclusionQuerySet = occlusionQuerySet is null ? null : Name<IGpuBackendQuerySet>(occlusionQuerySet),
        });

        // Backends know no defaults, so this is what a pass begins with.
        SetViewport(0, 0, width, height, 0, 1);
        SetScissorRect(0, 0, width, height);
        SetBlendConstant(default);
        SetStencilReference(0);
    }

    /// <summary>Adds the next color attachment to the open render pass, or an empty place if there is no view.</summary>
    internal void AddColorAttachment(GpuResource? view, uint depthSlice, GpuResource? resolveTarget, GpuLoadOp loadOp, GpuStoreOp storeOp, in GpuColor clearValue)
    {
        _colorAttachments.Add(new ColorAttachment(GetView(view), depthSlice, GetView(resolveTarget), loadOp, storeOp, clearValue));
        ref RenderPass pass = ref OpenRenderPass;
        pass.ColorAttachments = pass.ColorAttachments with { Count = pass.ColorAttachments.Count + 1 };

        IGpuBackendTextureView? GetView(GpuResource? resource) =>
            resource is null ? null : Get<IGpuBackendTextureView>(Name<IGpuBackendTextureView>(resource));
    }

    /// <summary>Gives the open render pass its attachment for depth and stencil.</summary>
    internal void SetDepthStencilAttachment(
        GpuResource view,
        GpuLoadOp depthLoadOp,
        GpuStoreOp depthStoreOp,
        float depthClearValue,
        bool isDepthReadOnly,
        GpuLoadOp stencilLoadOp,
        GpuStoreOp stencilStoreOp,
        uint stencilClearValue,
        bool isStencilReadOnly) =>
        OpenRenderPass.DepthStencilAttachment = new DepthStencilAttachment(
            Get<IGpuBackendTextureView>(Name<IGpuBackendTextureView>(view)),
            depthLoadOp, depthStoreOp, depthClearValue, isDepthReadOnly,
            stencilLoadOp, stencilStoreOp, stencilClearValue, isStencilReadOnly);

    /// <summary>Notes for the open render pass what becomes of a texture that it draws to, or of a part of it.</summary>
    /// <param name="isLoaded">Whether the pass needs what was there. If nobody has written it, it has to be zero then.</param>
    /// <param name="isStored">Whether something is there when the pass has ended.</param>
    internal void NoteContent(GpuTexture texture, in TextureRange range, bool isLoaded, bool isStored)
    {
        _attachmentContents.Add(new AttachmentContent(Name<IGpuBackendTexture>(texture), range, isLoaded, isStored));
        ref RenderPass pass = ref OpenRenderPass;
        pass.Contents = pass.Contents with { Count = pass.Contents.Count + 1 };
    }

    internal void EndRenderPass()
    {
        Add(Kind.EndRenderPass);
        OpenRenderPass.Uses = AssignUses();
    }

    /// <summary>Has the commands of a render bundle carried out here. The bundle keeps its stream, and this one keeps what it names.</summary>
    internal void ExecuteBundle(CommandStream bundle)
    {
        foreach (GpuResource resource in bundle.Objects)
            Name(resource);
        Add(Kind.ExecuteBundle).Index = _bundles.Count;
        _bundles.Add(bundle);
    }

    internal void SetComputePipeline(GpuResource pipeline) => Add(Kind.SetComputePipeline).Index = Name<IGpuBackendComputePipeline>(pipeline);

    internal void SetRenderPipeline(GpuResource pipeline) => Add(Kind.SetRenderPipeline).Index = Name<IGpuBackendRenderPipeline>(pipeline);

    internal void SetBindGroup(uint index, GpuResource bindGroup, ReadOnlySpan<uint> dynamicOffsets) =>
        Add(Kind.SetBindGroup).BindGroup = new BindGroup(index, Name<IGpuBackendBindGroup>(bindGroup), new Slice(_words.AddRange(dynamicOffsets), dynamicOffsets.Length));

    internal void SetImmediates(uint offset, ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<uint> words = MemoryMarshal.Cast<byte, uint>(data);
        if (words.Length > 0)
            Add(Kind.SetImmediates).Immediates = new Immediates(offset, new Slice(_words.AddRange(words), words.Length));
    }

    internal void DispatchWorkgroups(uint countX, uint countY, uint countZ) =>
        Add(Kind.DispatchWorkgroups).Dispatch = new Dispatch(countX, countY, countZ, AssignUses());

    internal void DispatchWorkgroupsIndirect(GpuResource indirectBuffer, ulong indirectOffset) =>
        Add(Kind.DispatchWorkgroupsIndirect).Indirect = new Indirect(Name<IGpuBackendBuffer>(indirectBuffer), AssignUses(), indirectOffset);

    internal void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth) =>
        Add(Kind.SetViewport).Viewport = new Viewport(x, y, width, height, minDepth, maxDepth);

    internal void SetScissorRect(uint x, uint y, uint width, uint height) =>
        Add(Kind.SetScissorRect).ScissorRect = new Rectangle(x, y, width, height);

    internal void SetBlendConstant(in GpuColor color) => Add(Kind.SetBlendConstant).BlendConstant = color;

    internal void SetStencilReference(uint reference) => Add(Kind.SetStencilReference).StencilReference = reference;

    internal void SetIndexBuffer(GpuResource buffer, GpuIndexFormat indexFormat, ulong offset, ulong size) =>
        Add(Kind.SetIndexBuffer).BufferRange = new BufferRange(Name<IGpuBackendBuffer>(buffer), (uint)indexFormat, offset, size);

    internal void SetVertexBuffer(uint slot, GpuResource buffer, ulong offset, ulong size) =>
        Add(Kind.SetVertexBuffer).BufferRange = new BufferRange(Name<IGpuBackendBuffer>(buffer), slot, offset, size);

    internal void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) =>
        Add(Kind.Draw).Draw = new PlainDraw(vertexCount, instanceCount, firstVertex, firstInstance);

    internal void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) =>
        Add(Kind.DrawIndexed).IndexedDraw = new IndexedDraw(indexCount, instanceCount, firstIndex, baseVertex, firstInstance);

    internal void DrawIndirect(GpuResource indirectBuffer, ulong indirectOffset) =>
        Add(Kind.DrawIndirect).Indirect = new Indirect(Name<IGpuBackendBuffer>(indirectBuffer), default, indirectOffset);

    internal void DrawIndexedIndirect(GpuResource indirectBuffer, ulong indirectOffset) =>
        Add(Kind.DrawIndexedIndirect).Indirect = new Indirect(Name<IGpuBackendBuffer>(indirectBuffer), default, indirectOffset);

    /// <summary>Begins an occlusion query, and notes for the open render pass that it makes this one.</summary>
    internal void BeginOcclusionQuery(uint queryIndex)
    {
        _uses.Add() = new Use(UseKind.Query, OpenRenderPass.OcclusionQuerySet!.Value, ResourceUses.None, default, queryIndex);
        Add(Kind.BeginOcclusionQuery).Query = new Query(0, queryIndex);
    }

    internal void EndOcclusionQuery(uint queryIndex) => Add(Kind.EndOcclusionQuery).Query = new Query(0, queryIndex);

    internal void PushDebugGroup(string groupLabel) => AddLabel(Kind.PushDebugGroup, groupLabel);

    internal void PopDebugGroup() => Add(Kind.PopDebugGroup);

    internal void InsertDebugMarker(string markerLabel) => AddLabel(Kind.InsertDebugMarker, markerLabel);

    private ref RenderPass OpenRenderPass => ref CollectionsMarshal.AsSpan(_renderPasses)[^1];

    private ref Record Add(Kind kind)
    {
        ref Record record = ref _records.Add();
        record.Kind = kind;
        return ref record;
    }

    private void AddLabel(Kind kind, string label)
    {
        Add(kind).Index = _labels.Count;
        _labels.Add(label);
    }

    private void AddTexelCopy(Kind kind, in TexelCopy copy, in TexelRegion region)
    {
        if (region.Width == 0 || region.Height == 0 || region.Depth == 0 || region.Range.ArrayLayerCount == 0)
            return;

        Add(kind).Index = _texelCopies.Count;
        _texelCopies.Add(copy);
    }

    /// <summary>The uses that were noted since this was last called.</summary>
    private Slice AssignUses()
    {
        var uses = new Slice(_assignedUses, _uses.Count - _assignedUses);
        _assignedUses = _uses.Count;
        return uses;
    }

    /// <summary>Enters an object into the table, unless it is there already.</summary>
    /// <returns>Its index.</returns>
    private int Name<T>(GpuResource resource)
        where T : class, IDisposable
    {
        // An object of the wrong kind is a mistake of the core. It shows here, where the mistake is, and not at the backend.
        _ = (T)resource.Entry!.Resource;
        return Name(resource);
    }

    private int Name(GpuResource resource)
    {
        ref int index = ref CollectionsMarshal.GetValueRefOrAddDefault(_indices, resource, out bool isKnown);
        if (!isKnown)
        {
            index = _objects.Count;
            _objects.Add(resource);
        }

        return index;
    }

    internal enum Kind : byte
    {
        CopyBufferToBuffer,
        CopyBufferToTexture,
        CopyTextureToBuffer,
        CopyTextureToTexture,
        ClearBuffer,
        ClearTexture,
        ResolveQuerySet,
        WriteTimestamp,
        BeginComputePass,
        EndComputePass,
        BeginRenderPass,
        EndRenderPass,
        ExecuteBundle,
        SetComputePipeline,
        SetRenderPipeline,
        SetBindGroup,
        SetImmediates,
        DispatchWorkgroups,
        DispatchWorkgroupsIndirect,
        SetViewport,
        SetScissorRect,
        SetBlendConstant,
        SetStencilReference,
        SetIndexBuffer,
        SetVertexBuffer,
        Draw,
        DrawIndexed,
        DrawIndirect,
        DrawIndexedIndirect,
        BeginOcclusionQuery,
        EndOcclusionQuery,
        PushDebugGroup,
        PopDebugGroup,
        InsertDebugMarker,
    }

    internal enum UseKind : byte
    {
        Buffer,
        Texture,
        Query,
    }

    /// <summary>A command as it lies in the stream. All of them are 40 bytes long, and the kind says which of the fields means anything.</summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct Record
    {
        [FieldOffset(0)]
        public Kind Kind;

        /// <summary>The place in a table: an object, a label, a render pass, a bundle or a copy of texels.</summary>
        [FieldOffset(8)]
        public int Index;

        [FieldOffset(8)]
        public BufferCopy BufferCopy;

        [FieldOffset(8)]
        public BufferRange BufferRange;

        [FieldOffset(8)]
        public TextureClear TextureClear;

        [FieldOffset(8)]
        public QueryResolve QueryResolve;

        [FieldOffset(8)]
        public Query Query;

        [FieldOffset(8)]
        public BindGroup BindGroup;

        [FieldOffset(8)]
        public Immediates Immediates;

        [FieldOffset(8)]
        public Dispatch Dispatch;

        [FieldOffset(8)]
        public Indirect Indirect;

        [FieldOffset(8)]
        public Viewport Viewport;

        [FieldOffset(8)]
        public Rectangle ScissorRect;

        [FieldOffset(8)]
        public GpuColor BlendConstant;

        [FieldOffset(8)]
        public uint StencilReference;

        [FieldOffset(8)]
        public PlainDraw Draw;

        [FieldOffset(8)]
        public IndexedDraw IndexedDraw;
    }

    // Objects appear in these as their index in the table.

    /// <summary>Some items of a table that follow each other.</summary>
    internal readonly record struct Slice(int Start, int Count);

    internal readonly record struct BufferCopy(int Source, int Destination, ulong SourceOffset, ulong DestinationOffset, ulong Size);

    /// <param name="Number">The slot of a vertex buffer, or the format of an index buffer.</param>
    internal readonly record struct BufferRange(int Buffer, uint Number, ulong Offset, ulong Size);

    internal readonly record struct TextureClear(int Texture, TextureRange Range);

    internal readonly record struct QueryResolve(int QuerySet, uint FirstQuery, uint QueryCount, int Destination, ulong DestinationOffset);

    internal readonly record struct Query(int QuerySet, uint Index);

    internal readonly record struct BindGroup(uint Index, int Group, Slice DynamicOffsets);

    internal readonly record struct Immediates(uint Offset, Slice Data);

    internal readonly record struct Dispatch(uint CountX, uint CountY, uint CountZ, Slice Uses);

    internal readonly record struct Indirect(int Buffer, Slice Uses, ulong Offset);

    internal readonly record struct Viewport(float X, float Y, float Width, float Height, float MinDepth, float MaxDepth);

    internal readonly record struct Rectangle(uint X, uint Y, uint Width, uint Height);

    internal readonly record struct PlainDraw(uint VertexCount, uint InstanceCount, uint FirstVertex, uint FirstInstance);

    internal readonly record struct IndexedDraw(uint IndexCount, uint InstanceCount, uint FirstIndex, int BaseVertex, uint FirstInstance);

    /// <summary>How something is used by a render pass or a dispatch.</summary>
    internal readonly record struct Use(UseKind Kind, int Object, ResourceUses Uses, TextureRange Range, uint QueryIndex);

    /// <summary>A copy to or from a texture. A buffer has a layout and no region.</summary>
    private readonly record struct TexelCopy(int Source, int Destination, TexelLayout Layout, TexelRegion SourceRegion, TexelRegion DestinationRegion);

    /// <summary>What becomes of a part of a texture that a render pass draws to.</summary>
    private readonly record struct AttachmentContent(int Texture, TextureRange Range, bool IsLoaded, bool IsStored);

    private struct RenderPass
    {
        public required string Label;
        public required uint Width;
        public required uint Height;
        public required Slice ColorAttachments;
        public required Slice Contents;
        public required int? OcclusionQuerySet;
        public DepthStencilAttachment? DepthStencilAttachment;
        public Slice Uses;
    }
}
