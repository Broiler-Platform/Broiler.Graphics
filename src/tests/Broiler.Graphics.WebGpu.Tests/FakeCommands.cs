using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Carries out streams for a <see cref="FakeDevice"/>. That is, it checks that the core keeps what it has promised in <see cref="ICommandTarget"/>.</summary>
internal sealed class FakeCommands(FakeDevice device) : ICommandTarget
{
    private const ResourceUses Writing =
        ResourceUses.CopyDestination | ResourceUses.Storage | ResourceUses.ColorAttachment | ResourceUses.DepthStencilAttachment;

    /// <summary>What was announced: for what comes next, or for the render pass that is open.</summary>
    private readonly List<(object Thing, TextureRange Range, ResourceUses Uses)> _uses = [];
    private readonly HashSet<uint> _queries = [];
    private readonly Stack<string> _groups = new();
    private string? _pass;

    /// <summary>What is set in the pass that is open. Null if there is none, or if the device is not strict.</summary>
    private FakePass? _state;
    private int _groupsOutside;

    /// <summary>The names of the commands that have come so far.</summary>
    public HashSet<string> Kinds { get; } = [];

    public void CarryOut(CommandStream stream)
    {
        stream.Replay(this);
        if (_pass is not null)
            Complain($"A {_pass} pass did not end.");
        Watch(_groups.Count == 0, "A debug group did not end.");
        Watch(_uses.Count == 0, "Something was announced, and then not used.");
    }

    public void UseBuffer(IGpuBackendBuffer buffer, ResourceUses uses) => Announce(buffer, default, uses);

    public void UseTexture(IGpuBackendTexture texture, in TextureRange range, ResourceUses uses) => Announce(texture, range, uses);

    public void UseQuery(IGpuBackendQuerySet querySet, uint queryIndex)
    {
        Note();
        CheckQueries(querySet, queryIndex, 1);
        Watch(_queries.Add(queryIndex), "A query was announced twice.");
    }

    public void CopyBufferToBuffer(IGpuBackendBuffer source, ulong sourceOffset, IGpuBackendBuffer destination, ulong destinationOffset, ulong size)
    {
        CheckOutside(size > 0);
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        _uses.Clear();
        if (HasBytes(source, sourceOffset, size) && HasBytes(destination, destinationOffset, size))
            device.CopyLater(source, sourceOffset, destination, destinationOffset, size);
        device.Contents?.Read((FakeDevice.Buffer)source, sourceOffset, size);
        device.Contents?.Write((FakeDevice.Buffer)destination, destinationOffset, size);
    }

    public void CopyBufferToTexture(IGpuBackendBuffer source, in TexelLayout sourceLayout, IGpuBackendTexture destination, in TexelRegion destinationRegion)
    {
        CheckOutside(!IsEmpty(destinationRegion));
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        CheckTexels(source, sourceLayout, destination, destinationRegion);
        _uses.Clear();
        device.Contents?.Write((FakeDevice.Texture)destination, destinationRegion);
    }

    public void CopyTextureToBuffer(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendBuffer destination, in TexelLayout destinationLayout)
    {
        CheckOutside(!IsEmpty(sourceRegion));
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        CheckTexels(destination, destinationLayout, source, sourceRegion);
        _uses.Clear();
        device.Contents?.Read((FakeDevice.Texture)source, sourceRegion);
        device.Contents?.Write((FakeDevice.Buffer)destination, 0, ((FakeDevice.Buffer)destination).Plan.Size);
    }

    public void CopyTextureToTexture(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendTexture destination, in TexelRegion destinationRegion)
    {
        CheckOutside(!IsEmpty(sourceRegion) && !IsEmpty(destinationRegion));
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        CheckRegion(source, sourceRegion);
        CheckRegion(destination, destinationRegion);
        Watch(
            (sourceRegion.Width, sourceRegion.Height, CountImages(sourceRegion)) == (destinationRegion.Width, destinationRegion.Height, CountImages(destinationRegion)),
            "The two sides of a copy were not of the same size.");
        (TexturePlan from, TexturePlan to) = (((FakeDevice.Texture)source).Plan, ((FakeDevice.Texture)destination).Plan);
        Watch(TextureFormats.Get(from.Format).Linear == TextureFormats.Get(to.Format).Linear && from.SampleCount == to.SampleCount, "The two sides of a copy did not have the same kind of texels.");
        _uses.Clear();
        device.Contents?.Read((FakeDevice.Texture)source, sourceRegion);
        device.Contents?.Write((FakeDevice.Texture)destination, destinationRegion);
    }

    public void ClearBuffer(IGpuBackendBuffer buffer, ulong offset, ulong size)
    {
        CheckOutside(size > 0);
        CheckAnnounced(buffer, ResourceUses.CopyDestination);
        _uses.Clear();
        if (HasBytes(buffer, offset, size))
            device.CopyLater(source: null, 0, buffer, offset, size);
        device.Contents?.Write((FakeDevice.Buffer)buffer, offset, size);
    }

    public void ClearTexture(IGpuBackendTexture texture, in TextureRange range)
    {
        CheckOutside(true);
        Touch(texture);
        device.Contents?.Clear((FakeDevice.Texture)texture, range);
    }

    public void ResolveQuerySet(IGpuBackendQuerySet querySet, uint firstQuery, uint queryCount, IGpuBackendBuffer destination, ulong destinationOffset)
    {
        CheckOutside(queryCount > 0);
        CheckQueries(querySet, firstQuery, queryCount);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        HasBytes(destination, destinationOffset, 8ul * queryCount);
        Watch(destinationOffset % 256 == 0, "Answers to queries did not begin at a place for that.");
        _uses.Clear();
        device.Contents?.Write((FakeDevice.Buffer)destination, destinationOffset, 8ul * queryCount);
    }

    public void WriteTimestamp(IGpuBackendQuerySet querySet, uint queryIndex)
    {
        CheckOutside(true);
        CheckQueries(querySet, queryIndex, 1);
    }

    public void BeginComputePass(string label)
    {
        Begin("compute");
        _state = device.Contents is null ? null : new FakePass(device, Watch, IsAnnounced);
    }

    public void EndComputePass() => End("compute");

    public void BeginRenderPass(in RenderPassPlan pass)
    {
        Begin("render");
        _state = device.Contents is null ? null : new FakePass(device, Watch, IsAnnounced, pass);
        device.Contents?.Begin(pass);
        foreach (ColorAttachment color in pass.ColorAttachments)
        {
            CheckAttachment(color.View, ResourceUses.ColorAttachment);
            CheckAttachment(color.ResolveTarget, ResourceUses.ColorAttachment);
        }

        CheckAttachment(pass.DepthStencilAttachment?.View, ResourceUses.DepthStencilAttachment | ResourceUses.DepthStencilRead);
        if (pass.OcclusionQuerySet is not null)
            Touch(pass.OcclusionQuerySet);
    }

    public void EndRenderPass()
    {
        _state?.End();
        device.Contents?.End();
        End("render");
        Watch(_queries.Count == 0, "A query was announced, and then not made.");
        _uses.Clear();
    }

    public void SetComputePipeline(IGpuBackendComputePipeline pipeline)
    {
        Set("compute", pipeline);
        _state?.SetPipeline((FakeDevice.ComputePipeline)pipeline);
    }

    public void SetRenderPipeline(IGpuBackendRenderPipeline pipeline)
    {
        Set("render", pipeline);
        _state?.SetPipeline((FakeDevice.RenderPipeline)pipeline);
    }

    public void SetBindGroup(uint index, IGpuBackendBindGroup bindGroup, ReadOnlySpan<uint> dynamicOffsets)
    {
        Set(_pass ?? "render", bindGroup);

        // The GPU uses what is in the group as well, so none of that may go back too early either.
        IReadOnlyList<BoundResource> resources = ((FakeDevice.BindGroup)bindGroup).Plan.Resources;
        for (int i = 0; i < resources.Count; i++)
            Touch(((IDisposable?)resources[i].Buffer ?? (IDisposable?)resources[i].Sampler ?? resources[i].TextureView)!);
        _state?.SetBindGroup(index, (FakeDevice.BindGroup)bindGroup, dynamicOffsets);
    }

    public void SetImmediates(uint offset, ReadOnlySpan<byte> data)
    {
        CheckInside(_pass ?? "render");
        _state?.SetImmediates(offset, data);
    }

    public void DispatchWorkgroups(uint countX, uint countY, uint countZ)
    {
        CheckInside("compute");
        _state?.Dispatch(countX, countY, countZ);
        _uses.Clear();
    }

    public void DispatchWorkgroupsIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
        CheckInside("compute");
        CheckAnnounced(indirectBuffer, ResourceUses.Indirect);
        _state?.DispatchIndirect((FakeDevice.Buffer)indirectBuffer, indirectOffset);
        _uses.Clear();
    }

    public void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth)
    {
        CheckInside("render");
        _state?.SetViewport(x, y, width, height, minDepth, maxDepth);
    }

    public void SetScissorRect(uint x, uint y, uint width, uint height)
    {
        CheckInside("render");
        _state?.SetScissorRect(x, y, width, height);
    }

    public void SetBlendConstant(in GpuColor color)
    {
        CheckInside("render");
        _state?.SetBlendConstant(color);
    }

    public void SetStencilReference(uint reference)
    {
        CheckInside("render");
        _state?.SetStencilReference(reference);
    }

    public void SetIndexBuffer(IGpuBackendBuffer buffer, GpuIndexFormat indexFormat, ulong offset, ulong size)
    {
        SetBuffer(buffer, ResourceUses.Index);
        _state?.SetIndexBuffer((FakeDevice.Buffer)buffer, indexFormat, offset, size);
    }

    public void SetVertexBuffer(uint slot, IGpuBackendBuffer buffer, ulong offset, ulong size)
    {
        SetBuffer(buffer, ResourceUses.Vertex);
        _state?.SetVertexBuffer(slot, (FakeDevice.Buffer)buffer, offset, size);
    }

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance)
    {
        CheckInside("render");
        _state?.Draw(vertexCount, instanceCount, firstVertex, firstInstance);
    }

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance)
    {
        CheckInside("render");
        _state?.DrawIndexed(indexCount, instanceCount, firstIndex, baseVertex, firstInstance);
    }

    public void DrawIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
        SetBuffer(indirectBuffer, ResourceUses.Indirect);
        _state?.DrawIndirect((FakeDevice.Buffer)indirectBuffer, indirectOffset, isIndexed: false);
    }

    public void DrawIndexedIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
        SetBuffer(indirectBuffer, ResourceUses.Indirect);
        _state?.DrawIndirect((FakeDevice.Buffer)indirectBuffer, indirectOffset, isIndexed: true);
    }

    public void BeginOcclusionQuery(uint queryIndex)
    {
        CheckInside("render");
        Watch(_queries.Remove(queryIndex), "A query was not announced before the pass.");
        _state?.BeginQuery(queryIndex);
    }

    public void EndOcclusionQuery(uint queryIndex)
    {
        CheckInside("render");
        _state?.EndQuery(queryIndex);
    }

    public void PushDebugGroup(string groupLabel)
    {
        Note();
        _groups.Push(groupLabel);
    }

    public void PopDebugGroup()
    {
        Note();
        Watch(_groups.TryPop(out _), "A debug group ended that never began.");
        Watch(_groups.Count >= _groupsOutside, "A debug group ended in a pass that began outside.");
    }

    public void InsertDebugMarker(string markerLabel) => Note();

    private static bool IsEmpty(in TexelRegion region) =>
        region.Width == 0 || region.Height == 0 || region.Depth == 0 || region.Range.MipLevelCount != 1 || region.Range.ArrayLayerCount == 0;

    /// <summary>Checks that queries are there.</summary>
    private void CheckQueries(IGpuBackendQuerySet querySet, uint first, uint count)
    {
        Touch(querySet);
        Watch((ulong)first + count <= ((FakeDevice.QuerySet)querySet).Plan.Count, "Something was to be done with queries that are not there.");
    }

    /// <summary>Whether bytes of a buffer are there, and where any API can take them.</summary>
    private bool HasBytes(IGpuBackendBuffer buffer, ulong offset, ulong size)
    {
        bool isThere = buffer is FakeDevice.Buffer { Plan.Size: var end } && offset <= end && size <= end - offset;
        Watch(isThere, "Something was to be done with bytes that are not there.");
        Watch(offset % 4 == 0 && size % 4 == 0, "Bytes did not begin or end at a multiple of 4.");
        return isThere;
    }

    /// <summary>How many images a box has. These are its layers or its slices, and never both.</summary>
    private static uint CountImages(in TexelRegion region) => region.Range.ArrayLayerCount * region.Depth;

    /// <summary>Checks that a box of texels is made up of blocks that are there.</summary>
    private void CheckRegion(IGpuBackendTexture texture, in TexelRegion region)
    {
        TexturePlan plan = ((FakeDevice.Texture)texture).Plan;
        TextureFormatInfo format = TextureFormats.Get(plan.Format);
        TextureRange range = region.Range;
        bool isDeep = plan.Dimension == GpuTextureDimension.D3;
        Watch(range.Aspect == GpuTextureAspect.All || (format.Depth is not null && format.Stencil is not null), "A copy had only a part of something that has no parts.");
        Watch(range.BaseMipLevel < plan.MipLevelCount, "A copy was in a mip level that is not there.");
        Watch((ulong)range.BaseArrayLayer + range.ArrayLayerCount <= (plan.Dimension == GpuTextureDimension.D2 ? plan.Size.DepthOrArrayLayers : 1), "A copy was in layers that are not there.");
        Watch(isDeep || (region.Z == 0 && region.Depth == 1), "A copy was deep in a texture that is flat.");
        Watch(
            region.X % format.BlockWidth == 0 && region.Width % format.BlockWidth == 0 && region.Y % format.BlockHeight == 0 && region.Height % format.BlockHeight == 0,
            "A copy cut through a block.");

        // The last blocks may hang over the edge.
        Watch(
            region.X + region.Width < GetEdge(plan.Size.Width) + format.BlockWidth && region.Y + region.Height < GetEdge(plan.Size.Height) + format.BlockHeight
                && (!isDeep || region.Z + region.Depth <= GetEdge(plan.Size.DepthOrArrayLayers)),
            "A copy went over the edge of a mip level.");
        Watch(
            (format.Color is not null && plan.SampleCount == 1) || (region.Width == GetEdge(plan.Size.Width) && region.Height == GetEdge(plan.Size.Height)),
            "A copy had only a part of something that can only be copied as a whole.");

        uint GetEdge(uint length) => Math.Max(1, length >> (int)range.BaseMipLevel);
    }

    /// <summary>Checks a box of texels, and that all of them have a place in the buffer.</summary>
    private void CheckTexels(IGpuBackendBuffer buffer, in TexelLayout layout, IGpuBackendTexture texture, in TexelRegion region)
    {
        CheckRegion(texture, region);
        TextureFormatInfo format = TextureFormats.Get(((FakeDevice.Texture)texture).Plan.Format);
        uint bytes = (region.Range.Aspect switch
        {
            GpuTextureAspect.DepthOnly => format.Depth,
            GpuTextureAspect.StencilOnly => format.Stencil,
            _ => format.Color ?? (format.Depth is null ? format.Stencil : format.Stencil is null ? format.Depth : null),
        })?.Bytes ?? 0;
        if (bytes == 0)
        {
            Complain("Something was copied that has no form in a buffer.");
            return;
        }

        (uint columns, uint rows) = ((region.Width + format.BlockWidth - 1) / format.BlockWidth, (region.Height + format.BlockHeight - 1) / format.BlockHeight);
        ulong last = ((CountImages(region) - 1ul) * layout.RowsPerImage + rows - 1) * layout.BytesPerRow + (columns - 1ul) * bytes;
        Watch(layout.Offset % (format.Color is null ? 4 : bytes) == 0, "Texels did not begin at a place for that.");
        Watch(layout.BytesPerRow % 256 == 0 && layout.BytesPerRow >= columns * bytes, "A row of texels was not where it has to be.");
        Watch(layout.RowsPerImage >= rows, "The rows of two images were not apart.");
        Watch(layout.Offset + last + bytes <= ((FakeDevice.Buffer)buffer).Plan.Size, "Texels were beyond the end of the buffer.");
    }

    private void Announce(object thing, in TextureRange range, ResourceUses uses, [CallerMemberName] string kind = "")
    {
        Note(kind);
        Touch(thing);
        Watch(_pass != "render", "Something was announced inside of a render pass.");
        if (uses == 0 || ((uses & Writing) != 0 && (uses & (uses - 1)) != 0))
            Complain($"Something is used in ways that do not go together: {uses}.");
        foreach ((object other, TextureRange otherRange, _) in _uses)
            Watch(other != thing || !Overlap(range, otherRange), "Something was announced twice.");
        _uses.Add((thing, range, uses));
        device.Contents?.Use(thing, range, uses);
    }

    /// <summary>Whether all of something was announced with a use, whatever the pieces are.</summary>
    private bool IsAnnounced(object thing, TextureRange range, ResourceUses use)
    {
        if (thing is not FakeDevice.Texture)
            return _uses.Exists(announced => announced.Thing == thing && announced.Uses.HasFlag(use));

        for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
        {
            for (uint layer = range.BaseArrayLayer; layer < range.BaseArrayLayer + range.ArrayLayerCount; layer++)
            {
                foreach (GpuTextureAspect aspect in range.Aspect == GpuTextureAspect.All ? (GpuTextureAspect[])[GpuTextureAspect.DepthOnly, GpuTextureAspect.StencilOnly] : [range.Aspect])
                {
                    var one = new TextureRange(aspect, level, 1, layer, 1);
                    if (!_uses.Exists(announced => announced.Thing == thing && announced.Uses.HasFlag(use) && Overlap(one, announced.Range)))
                        return false;
                }
            }
        }

        return true;
    }

    private static bool Overlap(in TextureRange a, in TextureRange b) =>
        // A buffer has no range.
        a == b
        || (a.BaseMipLevel < b.BaseMipLevel + b.MipLevelCount && b.BaseMipLevel < a.BaseMipLevel + a.MipLevelCount
            && a.BaseArrayLayer < b.BaseArrayLayer + b.ArrayLayerCount && b.BaseArrayLayer < a.BaseArrayLayer + a.ArrayLayerCount
            && (a.Aspect == b.Aspect || a.Aspect == GpuTextureAspect.All || b.Aspect == GpuTextureAspect.All));

    private void CheckAnnounced(object thing, ResourceUses use)
    {
        Touch(thing);
        bool isAnnounced = false;
        foreach ((object other, _, ResourceUses uses) in _uses)
            isAnnounced |= other == thing && (uses & use) != 0;
        if (!isAnnounced)
            Complain($"Something was not announced: {use}.");
    }

    private void CheckAttachment(IGpuBackendTextureView? view, ResourceUses use)
    {
        if (view is null)
            return;

        Touch(view);
        CheckAnnounced(((FakeDevice.TextureView)view).Plan.Texture, use);
    }

    private void Begin(string pass, [CallerMemberName] string kind = "")
    {
        Note(kind);
        if (_pass is not null)
            Complain($"A {pass} pass began in a {_pass} pass.");
        _pass = pass;
        _groupsOutside = _groups.Count;
    }

    private void End(string pass, [CallerMemberName] string kind = "")
    {
        CheckInside(pass, kind);
        Watch(_groups.Count == _groupsOutside, "A debug group did not end in its pass.");
        _pass = null;
        _state = null;
        _groupsOutside = 0;
    }

    private void Set(string pass, object thing, [CallerMemberName] string kind = "")
    {
        CheckInside(pass, kind);
        Touch(thing);
    }

    private void SetBuffer(IGpuBackendBuffer buffer, ResourceUses use, [CallerMemberName] string kind = "")
    {
        CheckInside("render", kind);
        CheckAnnounced(buffer, use);
    }

    private void CheckInside(string pass, [CallerMemberName] string kind = "")
    {
        Note(kind);
        if (_pass != pass)
            Complain($"{kind} came outside of a {pass} pass.");
    }

    private void CheckOutside(bool isWorthIt, [CallerMemberName] string kind = "")
    {
        Note(kind);
        if (_pass is not null)
            Complain($"{kind} came inside of a {_pass} pass.");
        if (!isWorthIt)
            Complain($"{kind} had nothing to do.");
    }

    private void Note([CallerMemberName] string kind = "") => Kinds.Add(kind);

    private void Touch(object thing)
    {
        if (thing is not FakeDevice.Resource resource || resource.Device != device)
        {
            Complain("Something of another device was used.");
            return;
        }

        if (resource.IsDisposed)
            Complain($"{resource.Name} was used after it had gone back.");
        resource.UsedUntil = device.Submitted;
    }

    private void Watch(bool isRight, string complaint) => device.Watch(isRight, complaint);

    private void Complain(string complaint) => device.Watch(false, complaint);
}
