using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>The shader for the vertices, and where it gets them from.</summary>
public sealed class GpuVertexState : GpuProgrammableStage
{
    /// <summary>How the vertices lie in the vertex buffers, by the slot of each. Where this is null, the pipeline uses none.</summary>
    public IReadOnlyList<GpuVertexBufferLayout?> Buffers { get; init; } = [];
}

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

/// <summary>How a pipeline uses the attachment for depth and stencil.</summary>
public sealed record GpuDepthStencilState
{
    /// <summary>The format of the attachment. It decides which of the two there is.</summary>
    public required GpuTextureFormat Format { get; init; }

    /// <summary>Whether depths are written. This has to be set if the format has depth.</summary>
    public bool? DepthWriteEnabled { get; init; }

    /// <summary>When a depth is passed. This has to be set if depths are written, or if the stencil depends on them. If it is not, every depth is passed.</summary>
    public GpuCompareFunction? DepthCompare { get; init; }

    /// <summary>What becomes of the stencil value behind the front of a triangle, and behind points and lines.</summary>
    public GpuStencilFaceState StencilFront { get; init; } = new();

    /// <summary>The same for the back of a triangle.</summary>
    public GpuStencilFaceState StencilBack { get; init; } = new();

    /// <summary>The bits of a stencil value that are compared.</summary>
    public uint StencilReadMask { get; init; } = 0xFFFFFFFF;

    /// <summary>The bits of a stencil value that are written.</summary>
    public uint StencilWriteMask { get; init; } = 0xFFFFFFFF;

    /// <summary>What is added to the depths of a triangle, in steps of the format.</summary>
    public int DepthBias { get; init; }

    /// <summary>What is added on top of that, for each step by which the depth of the triangle changes from one pixel to the next.</summary>
    public float DepthBiasSlopeScale { get; init; }

    /// <summary>The most that is added. If it is less than 0, it is the least. With 0, there is no such limit.</summary>
    public float DepthBiasClamp { get; init; }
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

/// <summary>The shader for the fragments, and what becomes of its colors.</summary>
public sealed class GpuFragmentState : GpuProgrammableStage
{
    /// <summary>What is written to the color attachments, by the index of each. Where this is null, the pipeline writes nothing.</summary>
    public required IReadOnlyList<GpuColorTargetState?> Targets { get; init; }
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
