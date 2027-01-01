using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGpu.Backends;

/// <summary>Commands for the GPU, in the order in which they were recorded.</summary>
/// <remarks>
/// A command is a record of a fixed size. What does not fit into one lies in a table beside it, and so do the objects: a record has
/// their index. All of this memory is used again for other streams, once the GPU has finished with this one.
/// </remarks>
public sealed partial class CommandStream
{
    private readonly ChunkedList<Record> _records;
    private readonly ChunkedList<Use> _uses;
    private readonly ChunkedList<uint> _words;
    private readonly List<GpuResource> _objects = [];
    private readonly Dictionary<GpuResource, int> _indices = [];
    private readonly List<string> _labels = [];
    private readonly List<TexelCopy> _texelCopies = [];
    private readonly List<RenderPass> _renderPasses = [];
    private readonly List<ColorAttachment> _colorAttachments = [];
    private readonly List<AttachmentContent> _attachmentContents = [];
    private readonly List<CommandStream> _bundles = [];

    /// <summary>How many of the uses belong to a pass, dispatch or bundle already.</summary>
    private int _assignedUses;

    internal CommandStream(Pool<Record[]> records, Pool<Use[]> uses, Pool<uint[]> words)
    {
        _records = new ChunkedList<Record>(records);
        _uses = new ChunkedList<Use>(uses);
        _words = new ChunkedList<uint>(words);
    }

    /// <summary>Every object that the commands name, each of them once.</summary>
    internal ReadOnlySpan<GpuResource> Objects => CollectionsMarshal.AsSpan(_objects);

    /// <summary>What the open render pass uses, or the next dispatch. In the stream of a render bundle, it is all that the bundle uses.</summary>
    internal UsageScope Scope { get; } = new();

    /// <summary>Whether any of the commands names an object.</summary>
    internal bool Names(GpuResource resource) => _indices.ContainsKey(resource);

    /// <summary>Gives the commands to a target, one by one.</summary>
    public void Replay(ICommandTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        int clear = 0;
        for (int i = 0; i < _records.Count; i++)
        {
            for (; clear < _clears.Count && _clears[clear].Command == i; clear++)
                Replay(_clears[clear].Clear, target);
            Replay(in _records[i], target);
        }
    }

    /// <summary>The commands as text, for people to read: a line for each, just as a target gets them.</summary>
    public string Dump() => new CommandDump(Objects).Write(this);

    /// <summary>Forgets everything, and gives the memory back.</summary>
    internal void Clear()
    {
        _records.Clear();
        _uses.Clear();
        _words.Clear();
        _objects.Clear();
        _indices.Clear();
        _labels.Clear();
        _texelCopies.Clear();
        _renderPasses.Clear();
        _colorAttachments.Clear();
        _attachmentContents.Clear();
        _bundles.Clear();
        _clears.Clear();
        Scope.Clear();
        _assignedUses = 0;
    }

    private void Replay(in Record record, ICommandTarget target)
    {
        switch (record.Kind)
        {
            case Kind.CopyBufferToBuffer:
                {
                    ref readonly BufferCopy copy = ref record.BufferCopy;
                    var source = Get<IGpuBackendBuffer>(copy.Source);
                    var destination = Get<IGpuBackendBuffer>(copy.Destination);
                    target.UseBuffer(source, ResourceUses.CopySource);
                    target.UseBuffer(destination, ResourceUses.CopyDestination);
                    target.CopyBufferToBuffer(source, copy.SourceOffset, destination, copy.DestinationOffset, copy.Size);
                    break;
                }

            case Kind.CopyBufferToTexture:
                {
                    TexelCopy copy = _texelCopies[record.Index];
                    var source = Get<IGpuBackendBuffer>(copy.Source);
                    var destination = Get<IGpuBackendTexture>(copy.Destination);
                    target.UseBuffer(source, ResourceUses.CopySource);
                    target.UseTexture(destination, copy.DestinationRegion.Range, ResourceUses.CopyDestination);
                    target.CopyBufferToTexture(source, copy.Layout, destination, copy.DestinationRegion);
                    break;
                }

            case Kind.CopyTextureToBuffer:
                {
                    TexelCopy copy = _texelCopies[record.Index];
                    var source = Get<IGpuBackendTexture>(copy.Source);
                    var destination = Get<IGpuBackendBuffer>(copy.Destination);
                    target.UseTexture(source, copy.SourceRegion.Range, ResourceUses.CopySource);
                    target.UseBuffer(destination, ResourceUses.CopyDestination);
                    target.CopyTextureToBuffer(source, copy.SourceRegion, destination, copy.Layout);
                    break;
                }

            case Kind.CopyTextureToTexture:
                {
                    TexelCopy copy = _texelCopies[record.Index];
                    var source = Get<IGpuBackendTexture>(copy.Source);
                    var destination = Get<IGpuBackendTexture>(copy.Destination);
                    target.UseTexture(source, copy.SourceRegion.Range, ResourceUses.CopySource);
                    target.UseTexture(destination, copy.DestinationRegion.Range, ResourceUses.CopyDestination);
                    target.CopyTextureToTexture(source, copy.SourceRegion, destination, copy.DestinationRegion);
                    break;
                }

            case Kind.ClearBuffer:
                {
                    var buffer = Get<IGpuBackendBuffer>(record.BufferRange.Buffer);
                    target.UseBuffer(buffer, ResourceUses.CopyDestination);
                    target.ClearBuffer(buffer, record.BufferRange.Offset, record.BufferRange.Size);
                    break;
                }

            case Kind.ClearTexture:
                target.ClearTexture(Get<IGpuBackendTexture>(record.TextureClear.Texture), record.TextureClear.Range);
                break;

            case Kind.ResolveQuerySet:
                {
                    ref readonly QueryResolve resolve = ref record.QueryResolve;
                    var destination = Get<IGpuBackendBuffer>(resolve.Destination);
                    target.UseBuffer(destination, ResourceUses.CopyDestination);
                    target.ResolveQuerySet(Get<IGpuBackendQuerySet>(resolve.QuerySet), resolve.FirstQuery, resolve.QueryCount, destination, resolve.DestinationOffset);
                    break;
                }

            case Kind.WriteTimestamp:
                target.WriteTimestamp(Get<IGpuBackendQuerySet>(record.Query.QuerySet), record.Query.Index);
                break;

            case Kind.BeginComputePass:
                target.BeginComputePass(_labels[record.Index]);
                break;

            case Kind.EndComputePass:
                target.EndComputePass();
                break;

            case Kind.BeginRenderPass:
                {
                    RenderPass pass = _renderPasses[record.Index];
                    ReplayUses(pass.Uses, target);
                    target.BeginRenderPass(new RenderPassPlan
                    {
                        Label = pass.Label,
                        Width = pass.Width,
                        Height = pass.Height,
                        ColorAttachments = CollectionsMarshal.AsSpan(_colorAttachments).Slice(pass.ColorAttachments.Start, pass.ColorAttachments.Count),
                        DepthStencilAttachment = pass.DepthStencilAttachment,
                        OcclusionQuerySet = pass.OcclusionQuerySet is { } querySet ? Get<IGpuBackendQuerySet>(querySet) : null,
                    });
                    break;
                }

            case Kind.EndRenderPass:
                target.EndRenderPass();
                break;

            case Kind.ExecuteBundle:
                _bundles[record.Index].Replay(target);
                break;

            case Kind.SetComputePipeline:
                target.SetComputePipeline(Get<IGpuBackendComputePipeline>(record.Index));
                break;

            case Kind.SetRenderPipeline:
                target.SetRenderPipeline(Get<IGpuBackendRenderPipeline>(record.Index));
                break;

            case Kind.SetBindGroup:
                {
                    ref readonly BindGroup group = ref record.BindGroup;
                    target.SetBindGroup(group.Index, Get<IGpuBackendBindGroup>(group.Group), _words.GetRange(group.DynamicOffsets.Start, group.DynamicOffsets.Count));
                    break;
                }

            case Kind.SetImmediates:
                {
                    ref readonly Immediates immediates = ref record.Immediates;
                    target.SetImmediates(immediates.Offset, MemoryMarshal.AsBytes(_words.GetRange(immediates.Data.Start, immediates.Data.Count)));
                    break;
                }

            case Kind.DispatchWorkgroups:
                ReplayUses(record.Dispatch.Uses, target);
                target.DispatchWorkgroups(record.Dispatch.CountX, record.Dispatch.CountY, record.Dispatch.CountZ);
                break;

            case Kind.DispatchWorkgroupsIndirect:
                ReplayUses(record.Indirect.Uses, target);
                target.DispatchWorkgroupsIndirect(Get<IGpuBackendBuffer>(record.Indirect.Buffer), record.Indirect.Offset);
                break;

            case Kind.SetViewport:
                {
                    ref readonly Viewport viewport = ref record.Viewport;
                    target.SetViewport(viewport.X, viewport.Y, viewport.Width, viewport.Height, viewport.MinDepth, viewport.MaxDepth);
                    break;
                }

            case Kind.SetScissorRect:
                target.SetScissorRect(record.ScissorRect.X, record.ScissorRect.Y, record.ScissorRect.Width, record.ScissorRect.Height);
                break;

            case Kind.SetBlendConstant:
                target.SetBlendConstant(record.BlendConstant);
                break;

            case Kind.SetStencilReference:
                target.SetStencilReference(record.StencilReference);
                break;

            case Kind.SetIndexBuffer:
                {
                    ref readonly BufferRange range = ref record.BufferRange;
                    target.SetIndexBuffer(Get<IGpuBackendBuffer>(range.Buffer), (GpuIndexFormat)range.Number, range.Offset, range.Size);
                    break;
                }

            case Kind.SetVertexBuffer:
                {
                    ref readonly BufferRange range = ref record.BufferRange;
                    target.SetVertexBuffer(range.Number, Get<IGpuBackendBuffer>(range.Buffer), range.Offset, range.Size);
                    break;
                }

            case Kind.Draw:
                target.Draw(record.Draw.VertexCount, record.Draw.InstanceCount, record.Draw.FirstVertex, record.Draw.FirstInstance);
                break;

            case Kind.DrawIndexed:
                {
                    ref readonly IndexedDraw draw = ref record.IndexedDraw;
                    target.DrawIndexed(draw.IndexCount, draw.InstanceCount, draw.FirstIndex, draw.BaseVertex, draw.FirstInstance);
                    break;
                }

            case Kind.DrawIndirect:
                target.DrawIndirect(Get<IGpuBackendBuffer>(record.Indirect.Buffer), record.Indirect.Offset);
                break;

            case Kind.DrawIndexedIndirect:
                target.DrawIndexedIndirect(Get<IGpuBackendBuffer>(record.Indirect.Buffer), record.Indirect.Offset);
                break;

            case Kind.BeginOcclusionQuery:
                target.BeginOcclusionQuery(record.Query.Index);
                break;

            case Kind.EndOcclusionQuery:
                target.EndOcclusionQuery(record.Query.Index);
                break;

            case Kind.PushDebugGroup:
                target.PushDebugGroup(_labels[record.Index]);
                break;

            case Kind.PopDebugGroup:
                target.PopDebugGroup();
                break;

            case Kind.InsertDebugMarker:
                target.InsertDebugMarker(_labels[record.Index]);
                break;

            default:
                throw new UnreachableException();
        }
    }

    private void ReplayUses(Slice uses, ICommandTarget target)
    {
        for (int i = uses.Start; i < uses.Start + uses.Count; i++)
        {
            ref readonly Use use = ref _uses[i];
            switch (use.Kind)
            {
                case UseKind.Buffer:
                    target.UseBuffer(Get<IGpuBackendBuffer>(use.Object), use.Uses);
                    break;

                case UseKind.Texture:
                    target.UseTexture(Get<IGpuBackendTexture>(use.Object), use.Range, use.Uses);
                    break;

                case UseKind.Query:
                    target.UseQuery(Get<IGpuBackendQuerySet>(use.Object), use.QueryIndex);
                    break;
            }
        }
    }

    /// <summary>What the backend has behind an object.</summary>
    private T Get<T>(int index)
        where T : class, IDisposable => (T)_objects[index].Entry!.Resource;
}
