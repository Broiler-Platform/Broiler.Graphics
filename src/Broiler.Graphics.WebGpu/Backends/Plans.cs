using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Backends;

// What a backend is to create. A plan is a descriptor of the specification after the core has checked it: the defaults are in, and the
// objects are those of the backend. Neither a plan nor a list in it changes any more.

/// <summary>A device to create.</summary>
/// <param name="Features">All that it is to have, with what these features require. The core lets nobody use another one.</param>
/// <param name="Limits">How far it is to go. The core lets nobody go further, even if the adapter could.</param>
public sealed record DevicePlan(GpuFeatures Features, GpuSupportedLimits Limits);

/// <summary>A buffer to create.</summary>
/// <param name="Size">In bytes. Never 0, and a multiple of 4, because the core rounds up what a page asks for.</param>
/// <param name="Usage">
/// What the page may do with it. Whatever this says, the core may also clear the buffer and copy into it. Only a buffer with
/// <see cref="GpuBufferUsage.MapWrite"/> is never written by the GPU, because some APIs have no such memory.
/// </param>
public sealed record BufferPlan(ulong Size, GpuBufferUsage Usage);

/// <summary>A texture to create.</summary>
/// <param name="Usage">
/// What the page may do with it. Whatever this says, the core may also clear the texture and copy into it. Only with
/// <see cref="GpuTextureUsage.TransientAttachment"/> does it not. Such a texture lives within single render passes, which clear it first and
/// discard it last, so it needs no memory of its own on GPUs that render tile by tile.
/// </param>
/// <param name="ViewFormats">The other formats that its views may have. They differ from its own only in whether they are sRGB.</param>
public sealed record TexturePlan(
    GpuTextureDimension Dimension,
    GpuExtent3D Size,
    GpuTextureFormat Format,
    uint MipLevelCount,
    uint SampleCount,
    GpuTextureUsage Usage,
    IReadOnlyList<GpuTextureFormat> ViewFormats);

/// <summary>Some levels and layers of a texture.</summary>
/// <param name="Aspect">Depth or stencil, if the format has both and only one is meant. <see cref="GpuTextureAspect.All"/> otherwise.</param>
/// <param name="BaseArrayLayer">0 for a 3D texture, which has one layer.</param>
public readonly record struct TextureRange(GpuTextureAspect Aspect, uint BaseMipLevel, uint MipLevelCount, uint BaseArrayLayer, uint ArrayLayerCount)
{
    /// <summary>Whether this has something in common with another range of the same texture.</summary>
    internal bool Overlaps(in TextureRange other) =>
        (Aspect == other.Aspect || Aspect == GpuTextureAspect.All || other.Aspect == GpuTextureAspect.All)
        && BaseMipLevel < other.BaseMipLevel + other.MipLevelCount && other.BaseMipLevel < BaseMipLevel + MipLevelCount
        && BaseArrayLayer < other.BaseArrayLayer + other.ArrayLayerCount && other.BaseArrayLayer < BaseArrayLayer + ArrayLayerCount;
}

/// <summary>A view to create.</summary>
/// <param name="Format">For a view of only depth or only stencil, the format of that part.</param>
/// <param name="Usage">What the page may do with the view: some or all of what it may do with the texture.</param>
/// <param name="Swizzle">
/// What a shader gets as red, green, blue and alpha: four of the letters <c>rgba01</c>. This is always <c>rgba</c>, unless the device has
/// <see cref="GpuFeatures.TextureComponentSwizzle"/>.
/// </param>
public sealed record TextureViewPlan(
    IGpuBackendTexture Texture,
    GpuTextureViewDimension Dimension,
    GpuTextureFormat Format,
    TextureRange Range,
    GpuTextureUsage Usage,
    string Swizzle);

/// <summary>A sampler to create.</summary>
/// <param name="LodMinClamp">From 0 to 32.</param>
/// <param name="LodMaxClamp">From <paramref name="LodMinClamp"/> to 32.</param>
/// <param name="Compare">For a sampler that compares, how. Null for any other.</param>
/// <param name="MaxAnisotropy">1 or more. If that is more than the GPU can do, the backend takes the most that it can.</param>
public sealed record SamplerPlan(
    GpuAddressMode AddressModeU,
    GpuAddressMode AddressModeV,
    GpuAddressMode AddressModeW,
    GpuFilterMode MagFilter,
    GpuFilterMode MinFilter,
    GpuMipmapFilterMode MipmapFilter,
    float LodMinClamp,
    float LodMaxClamp,
    GpuCompareFunction? Compare,
    ushort MaxAnisotropy);

/// <summary>A query set to create.</summary>
public sealed record QuerySetPlan(GpuQueryType Type, uint Count);

/// <summary>A bind group layout to create.</summary>
/// <remarks>Two layouts with equal entries can stand in for each other: a group that was created with one is also set where the pipeline has the other.</remarks>
/// <param name="Entries">
/// At least one, in the order of their numbers. These may be large and have gaps, so a backend had better count the entries through. None is
/// for an external texture: that arrives as an entry for a texture.
/// </param>
public sealed record BindGroupLayoutPlan(IReadOnlyList<GpuBindGroupLayoutEntry> Entries);

/// <summary>A bind group to create.</summary>
/// <param name="Resources">One for each entry of the layout, in the same order.</param>
public sealed record BindGroupPlan(IGpuBackendBindGroupLayout Layout, IReadOnlyList<BoundResource> Resources);

/// <summary>What a bind group has in one place: some bytes of a buffer, a sampler, or a view of a texture. The other two are null.</summary>
public readonly record struct BoundResource
{
    public BoundResource(IGpuBackendBuffer buffer, ulong offset, ulong size) => (Buffer, Offset, Size) = (buffer, offset, size);

    public BoundResource(IGpuBackendSampler sampler) => Sampler = sampler;

    public BoundResource(IGpuBackendTextureView textureView) => TextureView = textureView;

    public IGpuBackendBuffer? Buffer { get; }

    /// <summary>Where the bytes begin. A dynamic offset comes on top.</summary>
    public ulong Offset { get; }

    public ulong Size { get; }

    public IGpuBackendSampler? Sampler { get; }

    public IGpuBackendTextureView? TextureView { get; }
}

/// <summary>A pipeline layout to create.</summary>
/// <param name="Groups">The layouts of its bind groups, by their index, up to the last one. Null where the pipeline has none. There may be no groups at all.</param>
/// <param name="ImmediateSize">How many bytes of immediate data there are. A multiple of 4.</param>
public sealed record PipelineLayoutPlan(IReadOnlyList<IGpuBackendBindGroupLayout?> Groups, uint ImmediateSize);

/// <summary>A compute pipeline to create.</summary>
/// <param name="Shader">What it does. The values of the constants that the pipeline sets are in it already, and so are the guards that the backend needs.</param>
public sealed record ComputePipelinePlan(IGpuBackendPipelineLayout Layout, IrModule Shader);

/// <summary>A render pipeline to create.</summary>
/// <param name="VertexShader">What it does for each vertex. The values of the constants that the pipeline sets are in it already, and so are the guards that the backend needs.</param>
/// <param name="FragmentShader">The same for each fragment. Null if the pipeline has no such shader.</param>
/// <param name="VertexBuffers">By their slot. Null where a slot is empty.</param>
/// <param name="DepthStencil">Null if the pipeline is for passes without such an attachment.</param>
/// <param name="Targets">By the index of the color attachment. Null where the pipeline writes none.</param>
public sealed record RenderPipelinePlan(
    IGpuBackendPipelineLayout Layout,
    IrModule VertexShader,
    IrModule? FragmentShader,
    IReadOnlyList<GpuVertexBufferLayout?> VertexBuffers,
    GpuPrimitiveState Primitive,
    DepthStencilPlan? DepthStencil,
    GpuMultisampleState Multisample,
    IReadOnlyList<GpuColorTargetState?> Targets);

/// <summary>What a render pipeline does with depth and stencil.</summary>
/// <remarks>For a part that the format does not have, everything is passed and nothing is written.</remarks>
public sealed record DepthStencilPlan(
    GpuTextureFormat Format,
    bool DepthWriteEnabled,
    GpuCompareFunction DepthCompare,
    GpuStencilFaceState StencilFront,
    GpuStencilFaceState StencilBack,
    uint StencilReadMask,
    uint StencilWriteMask,
    int DepthBias,
    float DepthBiasSlopeScale,
    float DepthBiasClamp);
