using System;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Null;

// All that has no effect here: what is announced, passes and what is set in them, draws and dispatches, queries, and notes for debuggers.
internal sealed partial class NullCommands
{
    public void UseBuffer(IGpuBackendBuffer buffer, ResourceUses uses)
    {
    }

    public void UseTexture(IGpuBackendTexture texture, in TextureRange range, ResourceUses uses)
    {
    }

    public void UseQuery(IGpuBackendQuerySet querySet, uint queryIndex)
    {
    }

    public void WriteTimestamp(IGpuBackendQuerySet querySet, uint queryIndex)
    {
    }

    public void BeginComputePass(string label)
    {
    }

    public void EndComputePass()
    {
    }

    public void BeginRenderPass(in RenderPassPlan pass)
    {
    }

    public void EndRenderPass()
    {
    }

    public void SetComputePipeline(IGpuBackendComputePipeline pipeline)
    {
    }

    public void SetRenderPipeline(IGpuBackendRenderPipeline pipeline)
    {
    }

    public void SetBindGroup(uint index, IGpuBackendBindGroup bindGroup, ReadOnlySpan<uint> dynamicOffsets)
    {
    }

    public void SetImmediates(uint offset, ReadOnlySpan<byte> data)
    {
    }

    public void DispatchWorkgroups(uint countX, uint countY, uint countZ)
    {
    }

    public void DispatchWorkgroupsIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
    }

    public void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth)
    {
    }

    public void SetScissorRect(uint x, uint y, uint width, uint height)
    {
    }

    public void SetBlendConstant(in GpuColor color)
    {
    }

    public void SetStencilReference(uint reference)
    {
    }

    public void SetIndexBuffer(IGpuBackendBuffer buffer, GpuIndexFormat indexFormat, ulong offset, ulong size)
    {
    }

    public void SetVertexBuffer(uint slot, IGpuBackendBuffer buffer, ulong offset, ulong size)
    {
    }

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance)
    {
    }

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance)
    {
    }

    public void DrawIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
    }

    public void DrawIndexedIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset)
    {
    }

    public void BeginOcclusionQuery(uint queryIndex)
    {
    }

    public void EndOcclusionQuery(uint queryIndex)
    {
    }

    public void PushDebugGroup(string groupLabel)
    {
    }

    public void PopDebugGroup()
    {
    }

    public void InsertDebugMarker(string markerLabel)
    {
    }
}
