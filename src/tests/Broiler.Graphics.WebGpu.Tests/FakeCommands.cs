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
        Touch(querySet);
        Watch(_queries.Add(queryIndex), "A query was announced twice.");
    }

    public void CopyBufferToBuffer(IGpuBackendBuffer source, ulong sourceOffset, IGpuBackendBuffer destination, ulong destinationOffset, ulong size)
    {
        CheckOutside(size > 0);
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        _uses.Clear();
        device.CopyLater(source, sourceOffset, destination, destinationOffset, size);
    }

    public void CopyBufferToTexture(IGpuBackendBuffer source, in TexelLayout sourceLayout, IGpuBackendTexture destination, in TexelRegion destinationRegion)
    {
        CheckOutside(!IsEmpty(destinationRegion));
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        _uses.Clear();
    }

    public void CopyTextureToBuffer(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendBuffer destination, in TexelLayout destinationLayout)
    {
        CheckOutside(!IsEmpty(sourceRegion));
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        _uses.Clear();
    }

    public void CopyTextureToTexture(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendTexture destination, in TexelRegion destinationRegion)
    {
        CheckOutside(!IsEmpty(sourceRegion) && !IsEmpty(destinationRegion));
        CheckAnnounced(source, ResourceUses.CopySource);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        _uses.Clear();
    }

    public void ClearBuffer(IGpuBackendBuffer buffer, ulong offset, ulong size)
    {
        CheckOutside(size > 0);
        CheckAnnounced(buffer, ResourceUses.CopyDestination);
        _uses.Clear();
        device.CopyLater(source: null, 0, buffer, offset, size);
    }

    public void ClearTexture(IGpuBackendTexture texture, in TextureRange range)
    {
        CheckOutside(true);
        Touch(texture);
    }

    public void ResolveQuerySet(IGpuBackendQuerySet querySet, uint firstQuery, uint queryCount, IGpuBackendBuffer destination, ulong destinationOffset)
    {
        CheckOutside(queryCount > 0);
        Touch(querySet);
        CheckAnnounced(destination, ResourceUses.CopyDestination);
        _uses.Clear();
    }

    public void WriteTimestamp(IGpuBackendQuerySet querySet, uint queryIndex)
    {
        CheckOutside(true);
        Touch(querySet);
    }

    public void BeginComputePass(string label) => Begin("compute");

    public void EndComputePass() => End("compute");

    public void BeginRenderPass(in RenderPassPlan pass)
    {
        Begin("render");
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
        End("render");
        Watch(_queries.Count == 0, "A query was announced, and then not made.");
        _uses.Clear();
    }

    public void SetComputePipeline(IGpuBackendComputePipeline pipeline) => Set("compute", pipeline);

    public void SetRenderPipeline(IGpuBackendRenderPipeline pipeline) => Set("render", pipeline);

    public void SetBindGroup(uint index, IGpuBackendBindGroup bindGroup, ReadOnlySpan<uint> dynamicOffsets)
    {
        Set(_pass ?? "render", bindGroup);

        // The GPU uses what is in the group as well, so none of that may go back too early either.
        IReadOnlyList<BoundResource> resources = ((FakeDevice.BindGroup)bindGroup).Plan.Resources;
        for (int i = 0; i < resources.Count; i++)
            Touch(((IDisposable?)resources[i].Buffer ?? (IDisposable?)resources[i].Sampler ?? resources[i].TextureView)!);
    }

    public void SetImmediates(uint offset, ReadOnlySpan<byte> data) => CheckInside(_pass ?? "render");

    public void DispatchWorkgroups(uint countX, uint countY, uint countZ)
    {
        CheckInside("compute");
        _uses.Clear();
    }

    public void DispatchWorkgroupsIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
        CheckInside("compute");
        CheckAnnounced(indirectBuffer, ResourceUses.Indirect);
        _uses.Clear();
    }

    public void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth) => CheckInside("render");

    public void SetScissorRect(uint x, uint y, uint width, uint height) => CheckInside("render");

    public void SetBlendConstant(in GpuColor color) => CheckInside("render");

    public void SetStencilReference(uint reference) => CheckInside("render");

    public void SetIndexBuffer(IGpuBackendBuffer buffer, GpuIndexFormat indexFormat, ulong offset, ulong size) => SetBuffer(buffer, ResourceUses.Index);

    public void SetVertexBuffer(uint slot, IGpuBackendBuffer buffer, ulong offset, ulong size) => SetBuffer(buffer, ResourceUses.Vertex);

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) => CheckInside("render");

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) => CheckInside("render");

    public void DrawIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset) => SetBuffer(indirectBuffer, ResourceUses.Indirect);

    public void DrawIndexedIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset) => SetBuffer(indirectBuffer, ResourceUses.Indirect);

    public void BeginOcclusionQuery(uint queryIndex)
    {
        CheckInside("render");
        Watch(_queries.Remove(queryIndex), "A query was not announced before the pass.");
    }

    public void EndOcclusionQuery(uint queryIndex) => CheckInside("render");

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
