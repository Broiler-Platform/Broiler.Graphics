using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu;

/// <summary>What the shaders of a pipeline need at a draw or dispatch, beyond what its layout says.</summary>
/// <param name="Buffers">The buffers whose size the layout leaves open.</param>
/// <param name="Immediates">The immediate data that has to be set. No two of these touch.</param>
internal sealed record PipelineNeeds(IReadOnlyList<BufferNeed> Buffers, IReadOnlyList<ByteRange> Immediates)
{
    /// <summary>Finds what the shaders need.</summary>
    /// <param name="layout">A layout that fits them.</param>
    public static PipelineNeeds Of(IReadOnlyList<PipelineStage> stages, GpuPipelineLayout layout)
    {
        var immediates = new WrittenBytes();
        foreach (PipelineStage stage in stages)
        {
            for (uint slot = 0; slot < stage.EntryPoint.ImmediateSize / 4; slot++)
            {
                if (stage.EntryPoint.UsesImmediate(slot))
                    immediates.Add(new ByteRange(4 * slot, 4 * slot + 4));
            }
        }

        return new PipelineNeeds([.. stages.SelectMany(stage => stage.FindOpenBuffers(layout))], [.. immediates.FindWritten(new ByteRange(0, layout.ImmediateSize))]);
    }
}

/// <summary>A buffer whose size the layout leaves open.</summary>
/// <param name="Binding">Which of the bindings in the layout of the group it is. This is not its number.</param>
/// <param name="Bytes">How many bytes a shader needs there at least.</param>
internal readonly record struct BufferNeed(int Group, int Binding, ulong Bytes);

/// <summary>What a render pipeline needs of the pass that it draws in, and of the buffers that are set there.</summary>
/// <param name="StripIndexFormat">The only format of indices that it takes for strips. Null if it draws these without indices.</param>
/// <param name="VertexBuffers">By their slot. Null where it uses none.</param>
internal sealed record DrawNeeds(
    RenderTargets Targets, bool WritesDepth, bool WritesStencil, bool DrawsStrips, GpuIndexFormat? StripIndexFormat, IReadOnlyList<VertexBufferNeed?> VertexBuffers)
{
    /// <summary>Finds what a pipeline needs, if nothing is wrong with its descriptor.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createrenderpipeline</remarks>
    public static DrawNeeds Of(GpuRenderPipelineDescriptor descriptor)
    {
        (GpuPrimitiveState primitive, GpuDepthStencilState? depthStencil) = (descriptor.Primitive, descriptor.DepthStencil);
        return new DrawNeeds(
            new RenderTargets(descriptor.Fragment?.Targets.Select(static target => target?.Format) ?? [], depthStencil?.Format, descriptor.Multisample.Count),
            WritesDepth: depthStencil?.DepthWriteEnabled == true,
            WritesStencil: depthStencil is { StencilWriteMask: not 0 }
                && ((primitive.CullMode != GpuCullMode.Front && Writes(depthStencil.StencilFront)) || (primitive.CullMode != GpuCullMode.Back && Writes(depthStencil.StencilBack))),
            DrawsStrips: primitive.Topology is GpuPrimitiveTopology.LineStrip or GpuPrimitiveTopology.TriangleStrip,
            primitive.StripIndexFormat,
            [.. descriptor.Vertex.Buffers.Select(static buffer => buffer is null ? null : VertexBufferNeed.Of(buffer))]);

        static bool Writes(GpuStencilFaceState face) => face is not { PassOp: GpuStencilOperation.Keep, DepthFailOp: GpuStencilOperation.Keep, FailOp: GpuStencilOperation.Keep };
    }
}

/// <summary>How much a vertex buffer has to bring.</summary>
/// <param name="IsPerInstance">Whether it has something for each instance, and not for each vertex.</param>
/// <param name="Stride">How many bytes there are from one of these to the next.</param>
/// <param name="LastStride">How many bytes the last one needs.</param>
internal sealed record VertexBufferNeed(bool IsPerInstance, ulong Stride, ulong LastStride)
{
    public static VertexBufferNeed Of(GpuVertexBufferLayout layout) => new(
        layout.StepMode == GpuVertexStepMode.Instance,
        layout.ArrayStride,
        layout.Attributes.Select(static attribute => attribute.Offset + VertexFormats.Get(attribute.Format).Bytes).DefaultIfEmpty().Max());
}
