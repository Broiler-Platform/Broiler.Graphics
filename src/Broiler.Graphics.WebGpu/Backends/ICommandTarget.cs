using System;

namespace Broiler.Graphics.WebGpu.Backends;

/// <summary>What takes the commands of a stream, one method for each kind: a backend, which hands them to its GPU, or a dump.</summary>
/// <remarks>
/// <para>The core has checked the commands, each one and their order. This is what it promises on top of
/// what <see cref="IGpuBackendDevice"/> says:</para>
/// <list type="bullet">
/// <item>What a render pass, a dispatch or a copy uses is announced right before it, through <see cref="UseBuffer"/>,
/// <see cref="UseTexture"/> and <see cref="UseQuery"/>. For a render pass that is everything up to its end. So a backend can place its
/// barriers there, and needs none inside of a render pass.</item>
/// <item>Each buffer and each part of a texture comes up once in such a list. If it is written there, then it is used in no other way.</item>
/// <item>A pass begins with nothing set. A render pass then sets its viewport, scissor rectangle, blend constant and stencil
/// reference, so a backend has no defaults to know.</item>
/// <item>A pipeline is set before what belongs to its layout. When a pipeline with another layout is set, then its bind groups and
/// immediate data are all set again. So a backend can pass each of them on at once.</item>
/// <item>At a draw or a dispatch, everything that the pipeline needs is set.</item>
/// <item>No copy and no clear is empty. All of them stay within their buffers and textures, and the two sides of a copy never overlap. In
/// buffers, offsets and sizes are multiples of 4. For texels, <see cref="TexelLayout"/> and <see cref="TexelRegion"/> say more.</item>
/// <item>There are no render bundles. Their commands come as if they had been recorded in the pass.</item>
/// <item>Passes do not nest. Debug groups end in the pass where they began, or outside if they began there.</item>
/// </list>
/// </remarks>
public interface ICommandTarget
{
    /// <summary>What comes next uses a buffer.</summary>
    void UseBuffer(IGpuBackendBuffer buffer, ResourceUses uses);

    /// <summary>What comes next uses a part of a texture.</summary>
    void UseTexture(IGpuBackendTexture texture, in TextureRange range, ResourceUses uses);

    /// <summary>The render pass that comes next makes an occlusion query. Some GPUs want it reset, and can do that only before the pass.</summary>
    void UseQuery(IGpuBackendQuerySet querySet, uint queryIndex);

    void CopyBufferToBuffer(IGpuBackendBuffer source, ulong sourceOffset, IGpuBackendBuffer destination, ulong destinationOffset, ulong size);

    void CopyBufferToTexture(IGpuBackendBuffer source, in TexelLayout sourceLayout, IGpuBackendTexture destination, in TexelRegion destinationRegion);

    void CopyTextureToBuffer(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendBuffer destination, in TexelLayout destinationLayout);

    /// <summary>Copies texels. Both regions have as many: where one has layers, the other may have depth.</summary>
    /// <remarks>Both textures have as many samples, and formats that differ at most in whether they are sRGB. Of a format with depth and stencil, both are copied.</remarks>
    void CopyTextureToTexture(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendTexture destination, in TexelRegion destinationRegion);

    /// <summary>Sets bytes to zero.</summary>
    void ClearBuffer(IGpuBackendBuffer buffer, ulong offset, ulong size);

    /// <summary>Sets every texel to zero. No page asks for this: it is how the core sees to what was never written.</summary>
    /// <remarks>It comes without a <see cref="UseTexture"/>, because there is more than one way to do it.</remarks>
    void ClearTexture(IGpuBackendTexture texture, in TextureRange range);

    /// <summary>Writes the results of queries into a buffer, 8 bytes for each. A query that was never written gives 0.</summary>
    /// <param name="destinationOffset">In bytes. A multiple of 256.</param>
    void ResolveQuerySet(IGpuBackendQuerySet querySet, uint firstQuery, uint queryCount, IGpuBackendBuffer destination, ulong destinationOffset);

    /// <summary>Writes the time at which the GPU has finished what came before.</summary>
    /// <remarks>It never comes inside of a pass. The times of a pass are written right before it and right after it.</remarks>
    void WriteTimestamp(IGpuBackendQuerySet querySet, uint queryIndex);

    void BeginComputePass(string label);

    void EndComputePass();

    void BeginRenderPass(in RenderPassPlan pass);

    void EndRenderPass();

    void SetComputePipeline(IGpuBackendComputePipeline pipeline);

    void SetRenderPipeline(IGpuBackendRenderPipeline pipeline);

    /// <summary>Sets a bind group for the pipeline that is set.</summary>
    /// <param name="dynamicOffsets">One for each binding that takes one, in the order of the layout.</param>
    void SetBindGroup(uint index, IGpuBackendBindGroup bindGroup, ReadOnlySpan<uint> dynamicOffsets);

    /// <summary>Sets some of the immediate data for the pipeline that is set.</summary>
    /// <param name="offset">In bytes. This and the length are multiples of 4.</param>
    void SetImmediates(uint offset, ReadOnlySpan<byte> data);

    void DispatchWorkgroups(uint countX, uint countY, uint countZ);

    /// <summary>Dispatches as many workgroups as three numbers in a buffer say. If one is beyond the limit, there must be no dispatch at all.</summary>
    void DispatchWorkgroupsIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset);

    void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth);

    void SetScissorRect(uint x, uint y, uint width, uint height);

    void SetBlendConstant(in GpuColor color);

    void SetStencilReference(uint reference);

    void SetIndexBuffer(IGpuBackendBuffer buffer, GpuIndexFormat indexFormat, ulong offset, ulong size);

    void SetVertexBuffer(uint slot, IGpuBackendBuffer buffer, ulong offset, ulong size);

    void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance);

    void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance);

    void DrawIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset);

    void DrawIndexedIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset);

    void BeginOcclusionQuery(uint queryIndex);

    void EndOcclusionQuery(uint queryIndex);

    void PushDebugGroup(string groupLabel);

    void PopDebugGroup();

    void InsertDebugMarker(string markerLabel);
}

/// <summary>How a buffer or a part of a texture is used. More than one is possible if all of them only read.</summary>
[Flags]
public enum ResourceUses
{
    None = 0,

    /// <summary>A copy reads it.</summary>
    CopySource = 1 << 0,

    /// <summary>A copy writes it, or a clear, or the resolving of queries.</summary>
    CopyDestination = 1 << 1,

    /// <summary>Indices are read from it.</summary>
    Index = 1 << 2,

    /// <summary>Vertices are read from it.</summary>
    Vertex = 1 << 3,

    /// <summary>The numbers of a draw or dispatch are read from it.</summary>
    Indirect = 1 << 4,

    /// <summary>Shaders read it as a uniform buffer.</summary>
    Uniform = 1 << 5,

    /// <summary>Shaders sample it, or load texels from it.</summary>
    Sampled = 1 << 6,

    /// <summary>Shaders read it as a storage buffer or storage texture.</summary>
    StorageRead = 1 << 7,

    /// <summary>Shaders write it, and may read it too.</summary>
    Storage = 1 << 8,

    /// <summary>A render pass draws to it, or resolves into it.</summary>
    ColorAttachment = 1 << 9,

    /// <summary>A render pass tests against its depth or stencil, and may write it.</summary>
    DepthStencilAttachment = 1 << 10,

    /// <summary>A render pass tests against its depth or stencil, and leaves it as it is.</summary>
    DepthStencilRead = 1 << 11,
}

/// <summary>How texels lie in a buffer.</summary>
/// <remarks>
/// None of this is ever left out or less than what is copied. With only one row, or only one image, the way to the next one has no
/// meaning. Then it is the least that fits. <see cref="TexelBlock"/> knows how large a block is.
/// </remarks>
/// <param name="Offset">Where the first one is, in bytes. A multiple of what a block takes up, or of 4 for depth and stencil.</param>
/// <param name="BytesPerRow">From one row of blocks to the next. A multiple of 256.</param>
/// <param name="RowsPerImage">How many rows of blocks there are from one image to the next.</param>
public readonly record struct TexelLayout(ulong Offset, uint BytesPerRow, uint RowsPerImage);

/// <summary>A box of texels in one level of a texture.</summary>
/// <param name="Range">The level, and the layers that have the box. Depth is 1 if there is more than one.</param>
/// <param name="Width">
/// Of a compressed format, whole blocks. So the box may reach beyond the edge, if the size of the level is no multiple of a block.
/// </param>
public readonly record struct TexelRegion(TextureRange Range, uint X, uint Y, uint Z, uint Width, uint Height, uint Depth);

/// <summary>A render pass that begins.</summary>
public readonly ref struct RenderPassPlan
{
    public required string Label { get; init; }

    /// <summary>The width of every attachment.</summary>
    public required uint Width { get; init; }

    /// <summary>The height of every attachment.</summary>
    public required uint Height { get; init; }

    /// <summary>By their index. One without a view stands for an empty place.</summary>
    public required ReadOnlySpan<ColorAttachment> ColorAttachments { get; init; }

    /// <summary>Null if the pass has none.</summary>
    public required DepthStencilAttachment? DepthStencilAttachment { get; init; }

    /// <summary>Where occlusion queries write. Null if the pass has no place for them.</summary>
    public required IGpuBackendQuerySet? OcclusionQuerySet { get; init; }
}

/// <summary>A texture that a render pass draws colors to.</summary>
/// <param name="DepthSlice">Which slice, if the view is 3D. 0 otherwise.</param>
/// <param name="ResolveTarget">Where each pixel goes as one sample when the pass ends, if that is wanted.</param>
/// <param name="ClearValue">What it holds at first if <paramref name="LoadOp"/> says so.</param>
public readonly record struct ColorAttachment(
    IGpuBackendTextureView? View,
    uint DepthSlice,
    IGpuBackendTextureView? ResolveTarget,
    GpuLoadOp LoadOp,
    GpuStoreOp StoreOp,
    GpuColor ClearValue);

/// <summary>A texture that a render pass uses for depth and stencil.</summary>
/// <remarks>A part that is only read, or that the format does not have, is loaded and stored.</remarks>
public readonly record struct DepthStencilAttachment(
    IGpuBackendTextureView View,
    GpuLoadOp DepthLoadOp,
    GpuStoreOp DepthStoreOp,
    float DepthClearValue,
    bool IsDepthReadOnly,
    GpuLoadOp StencilLoadOp,
    GpuStoreOp StencilStoreOp,
    uint StencilClearValue,
    bool IsStencilReadOnly);
