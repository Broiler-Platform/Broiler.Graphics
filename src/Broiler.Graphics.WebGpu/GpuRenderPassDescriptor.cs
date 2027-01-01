using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a render pass.</summary>
public sealed class GpuRenderPassDescriptor : GpuObjectDescriptor
{
    /// <summary>What colors are drawn to, by the index that fragment shaders use. Where this is null, there is nothing.</summary>
    public required IReadOnlyList<GpuRenderPassColorAttachment?> ColorAttachments { get; init; }

    /// <summary>What depth and stencil are taken from and drawn to. Null if the pass has neither.</summary>
    public GpuRenderPassDepthStencilAttachment? DepthStencilAttachment { get; init; }

    /// <summary>Where the answers of occlusion queries go. Null if the pass makes none.</summary>
    public GpuQuerySet? OcclusionQuerySet { get; init; }

    /// <summary>Where to write the times at which the pass begins and ends. Null if nobody wants to know them.</summary>
    public GpuPassTimestampWrites? TimestampWrites { get; init; }

    /// <summary>How many draws there may be at most, those in render bundles included.</summary>
    public ulong MaxDrawCount { get; init; } = 50_000_000;
}

/// <summary>A texture that a render pass draws colors to.</summary>
public sealed record GpuRenderPassColorAttachment
{
    /// <summary>Shows one mip level, and one layer of it. It needs <see cref="GpuTextureUsage.RenderAttachment"/>.</summary>
    public required GpuTextureView View { get; init; }

    /// <summary>Which slice it is, if the view is 3D. For any other view, this has to be left out.</summary>
    public uint? DepthSlice { get; init; }

    /// <summary>Gets one sample for each pixel when the pass ends, if the view has several. Null if nothing does.</summary>
    public GpuTextureView? ResolveTarget { get; init; }

    /// <summary>What the texture holds at first if <see cref="LoadOp"/> is <see cref="GpuLoadOp.Clear"/>.</summary>
    public GpuColor ClearValue { get; init; }

    /// <summary>What the texture holds when the pass begins.</summary>
    public required GpuLoadOp LoadOp { get; init; }

    /// <summary>What becomes of it when the pass ends. What is discarded reads as zero from then on.</summary>
    public required GpuStoreOp StoreOp { get; init; }
}

/// <summary>A texture that a render pass uses for depth and stencil.</summary>
/// <remarks>A part that the format has needs both operations, unless it is only read. Any other part must not have them.</remarks>
public sealed record GpuRenderPassDepthStencilAttachment
{
    /// <summary>Shows one mip level, and one layer of it, with everything that the format has. It needs <see cref="GpuTextureUsage.RenderAttachment"/>.</summary>
    public required GpuTextureView View { get; init; }

    /// <summary>The depth of each pixel at first, from 0 to 1. This has to be there if <see cref="DepthLoadOp"/> is <see cref="GpuLoadOp.Clear"/>.</summary>
    public float? DepthClearValue { get; init; }

    /// <summary>What the depth of each pixel is when the pass begins.</summary>
    public GpuLoadOp? DepthLoadOp { get; init; }

    /// <summary>What becomes of the depths when the pass ends.</summary>
    public GpuStoreOp? DepthStoreOp { get; init; }

    /// <summary>Whether no pipeline may write depths. Then shaders can read them in the same pass.</summary>
    public bool DepthReadOnly { get; init; }

    /// <summary>The stencil value of each pixel at first, if <see cref="StencilLoadOp"/> is <see cref="GpuLoadOp.Clear"/>. Only the lowest 8 bits count.</summary>
    public uint StencilClearValue { get; init; }

    /// <summary>What the stencil value of each pixel is when the pass begins.</summary>
    public GpuLoadOp? StencilLoadOp { get; init; }

    /// <summary>What becomes of the stencil values when the pass ends.</summary>
    public GpuStoreOp? StencilStoreOp { get; init; }

    /// <summary>Whether no pipeline may write stencil values. Then shaders can read them in the same pass.</summary>
    public bool StencilReadOnly { get; init; }
}
