using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>How vertices lie in one of the vertex buffers.</summary>
public sealed record GpuVertexBufferLayout
{
    /// <summary>The bytes from one vertex, or instance, to the next.</summary>
    public required ulong ArrayStride { get; init; }

    public GpuVertexStepMode StepMode { get; init; } = GpuVertexStepMode.Vertex;

    public required IReadOnlyList<GpuVertexAttribute> Attributes { get; init; }
}

/// <summary>One value of a vertex.</summary>
/// <param name="Offset">Where it begins, counted in bytes from the start of the vertex.</param>
/// <param name="ShaderLocation">The number that the vertex shader uses for it.</param>
public readonly record struct GpuVertexAttribute(GpuVertexFormat Format, ulong Offset, uint ShaderLocation);

/// <summary>What the vertices make up, and which triangles are left out.</summary>
public sealed record GpuPrimitiveState
{
    public GpuPrimitiveTopology Topology { get; init; } = GpuPrimitiveTopology.TriangleList;

    /// <summary>For strips that are drawn with indices: the format of the indices, whose highest value starts a new strip.</summary>
    public GpuIndexFormat? StripIndexFormat { get; init; }

    public GpuFrontFace FrontFace { get; init; } = GpuFrontFace.Ccw;

    public GpuCullMode CullMode { get; init; } = GpuCullMode.None;

    /// <summary>Whether depths are clamped to the range of the viewport, and not clipped at its ends.</summary>
    public bool UnclippedDepth { get; init; }
}

/// <summary>What becomes of the stencil value where a triangle covers a sample.</summary>
public sealed record GpuStencilFaceState
{
    public GpuCompareFunction Compare { get; init; } = GpuCompareFunction.Always;

    public GpuStencilOperation FailOp { get; init; } = GpuStencilOperation.Keep;

    public GpuStencilOperation DepthFailOp { get; init; } = GpuStencilOperation.Keep;

    public GpuStencilOperation PassOp { get; init; } = GpuStencilOperation.Keep;
}

/// <summary>How many samples a pixel has, and which are drawn.</summary>
public sealed record GpuMultisampleState
{
    public uint Count { get; init; } = 1;

    public uint Mask { get; init; } = 0xFFFFFFFF;

    /// <summary>Whether alpha decides how many of the samples are drawn.</summary>
    public bool AlphaToCoverageEnabled { get; init; }
}

/// <summary>What is written to one of the color attachments.</summary>
public sealed record GpuColorTargetState
{
    public required GpuTextureFormat Format { get; init; }

    /// <summary>How a color is mixed with what is there. If null, it replaces that.</summary>
    public GpuBlendState? Blend { get; init; }

    public GpuColorWrite WriteMask { get; init; } = GpuColorWrite.All;
}

/// <summary>How a color is mixed with what is there.</summary>
public sealed record GpuBlendState(GpuBlendComponent Color, GpuBlendComponent Alpha);

/// <summary>How one part of a color is mixed. The defaults replace what is there.</summary>
public sealed record GpuBlendComponent
{
    public GpuBlendOperation Operation { get; init; } = GpuBlendOperation.Add;

    public GpuBlendFactor SrcFactor { get; init; } = GpuBlendFactor.One;

    public GpuBlendFactor DstFactor { get; init; } = GpuBlendFactor.Zero;
}
