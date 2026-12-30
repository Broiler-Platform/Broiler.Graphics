using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Writes down what a target gets from a stream, with the labels of the objects.</summary>
internal sealed class CommandDump : ICommandTarget
{
    private readonly Dictionary<object, string> _names = new(ReferenceEqualityComparer.Instance);
    private readonly StringBuilder _text = new();
    private int _depth;

    /// <param name="objects">The objects of the stream. One without a label, or with the label of another one, is told by its number.</param>
    public CommandDump(ReadOnlySpan<GpuResource> objects)
    {
        var labels = new HashSet<string> { "" };
        for (int i = 0; i < objects.Length; i++)
        {
            string label = objects[i].Label;
            _names[objects[i].Entry!.Resource] = labels.Add(label) ? $"\"{label}\"" : label.Length > 0 ? $"\"{label}\" #{i}" : $"#{i}";
        }
    }

    public string Write(CommandStream stream)
    {
        stream.Replay(this);
        return _text.ToString();
    }

    public void UseBuffer(IGpuBackendBuffer buffer, ResourceUses uses) => Line($"UseBuffer({_names[buffer]}, {uses})");

    public void UseTexture(IGpuBackendTexture texture, in TextureRange range, ResourceUses uses) =>
        Line($"UseTexture({_names[texture]}, {Show(range)}, {uses})");

    public void UseQuery(IGpuBackendQuerySet querySet, uint queryIndex) => Line($"UseQuery({_names[querySet]}, {queryIndex})");

    public void CopyBufferToBuffer(IGpuBackendBuffer source, ulong sourceOffset, IGpuBackendBuffer destination, ulong destinationOffset, ulong size) =>
        Line($"CopyBufferToBuffer({_names[source]}, {sourceOffset}, {_names[destination]}, {destinationOffset}, {size})");

    public void CopyBufferToTexture(IGpuBackendBuffer source, in TexelLayout sourceLayout, IGpuBackendTexture destination, in TexelRegion destinationRegion) =>
        Line($"CopyBufferToTexture({_names[source]}, {Show(sourceLayout)}, {_names[destination]}, {Show(destinationRegion)})");

    public void CopyTextureToBuffer(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendBuffer destination, in TexelLayout destinationLayout) =>
        Line($"CopyTextureToBuffer({_names[source]}, {Show(sourceRegion)}, {_names[destination]}, {Show(destinationLayout)})");

    public void CopyTextureToTexture(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendTexture destination, in TexelRegion destinationRegion) =>
        Line($"CopyTextureToTexture({_names[source]}, {Show(sourceRegion)}, {_names[destination]}, {Show(destinationRegion)})");

    public void ClearBuffer(IGpuBackendBuffer buffer, ulong offset, ulong size) => Line($"ClearBuffer({_names[buffer]}, {offset}, {size})");

    public void ClearTexture(IGpuBackendTexture texture, in TextureRange range) => Line($"ClearTexture({_names[texture]}, {Show(range)})");

    public void ResolveQuerySet(IGpuBackendQuerySet querySet, uint firstQuery, uint queryCount, IGpuBackendBuffer destination, ulong destinationOffset) =>
        Line($"ResolveQuerySet({_names[querySet]}, {firstQuery}, {queryCount}, {_names[destination]}, {destinationOffset})");

    public void WriteTimestamp(IGpuBackendQuerySet querySet, uint queryIndex) => Line($"WriteTimestamp({_names[querySet]}, {queryIndex})");

    public void BeginComputePass(string label) => Begin($"BeginComputePass(\"{label}\")");

    public void EndComputePass() => End($"EndComputePass()");

    public void BeginRenderPass(in RenderPassPlan pass)
    {
        Begin($"BeginRenderPass(\"{pass.Label}\", {pass.Width} x {pass.Height})");
        for (int i = 0; i < pass.ColorAttachments.Length; i++)
        {
            ColorAttachment color = pass.ColorAttachments[i];
            if (color.View is null)
                continue;

            string slice = color.DepthSlice > 0 ? $", slice {color.DepthSlice}" : "", resolve = color.ResolveTarget is null ? "" : $", resolve to {_names[color.ResolveTarget]}";
            Line($"color {i}: {_names[color.View]}{slice}, {Show(color.LoadOp, Show(color.ClearValue))}, {color.StoreOp}{resolve}");
        }

        if (pass.DepthStencilAttachment is { } depth)
        {
            Line($"depth: {_names[depth.View]}, {(depth.IsDepthReadOnly ? "read-only" : $"{Show(depth.DepthLoadOp, Show(depth.DepthClearValue))}, {depth.DepthStoreOp}")}");
            Line($"stencil: {_names[depth.View]}, {(depth.IsStencilReadOnly ? "read-only" : $"{Show(depth.StencilLoadOp, Show(depth.StencilClearValue))}, {depth.StencilStoreOp}")}");
        }

        if (pass.OcclusionQuerySet is not null)
            Line($"occlusion queries: {_names[pass.OcclusionQuerySet]}");
    }

    public void EndRenderPass() => End($"EndRenderPass()");

    public void SetComputePipeline(IGpuBackendComputePipeline pipeline) => Line($"SetComputePipeline({_names[pipeline]})");

    public void SetRenderPipeline(IGpuBackendRenderPipeline pipeline) => Line($"SetRenderPipeline({_names[pipeline]})");

    public void SetBindGroup(uint index, IGpuBackendBindGroup bindGroup, ReadOnlySpan<uint> dynamicOffsets) =>
        Line($"SetBindGroup({index}, {_names[bindGroup]}, [{string.Join(", ", dynamicOffsets.ToArray())}])");

    public void SetImmediates(uint offset, ReadOnlySpan<byte> data) => Line($"SetImmediates({offset}, {Convert.ToHexString(data)})");

    public void DispatchWorkgroups(uint countX, uint countY, uint countZ) => Line($"DispatchWorkgroups({countX}, {countY}, {countZ})");

    public void DispatchWorkgroupsIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset) =>
        Line($"DispatchWorkgroupsIndirect({_names[indirectBuffer]}, {indirectOffset})");

    public void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth) =>
        Line($"SetViewport({x}, {y}, {width}, {height}, {minDepth}, {maxDepth})");

    public void SetScissorRect(uint x, uint y, uint width, uint height) => Line($"SetScissorRect({x}, {y}, {width}, {height})");

    public void SetBlendConstant(in GpuColor color) => Line($"SetBlendConstant({Show(color)})");

    public void SetStencilReference(uint reference) => Line($"SetStencilReference({reference})");

    public void SetIndexBuffer(IGpuBackendBuffer buffer, GpuIndexFormat indexFormat, ulong offset, ulong size) =>
        Line($"SetIndexBuffer({_names[buffer]}, {indexFormat}, {offset}, {size})");

    public void SetVertexBuffer(uint slot, IGpuBackendBuffer buffer, ulong offset, ulong size) =>
        Line($"SetVertexBuffer({slot}, {_names[buffer]}, {offset}, {size})");

    public void Draw(uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) =>
        Line($"Draw({vertexCount}, {instanceCount}, {firstVertex}, {firstInstance})");

    public void DrawIndexed(uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) =>
        Line($"DrawIndexed({indexCount}, {instanceCount}, {firstIndex}, {baseVertex}, {firstInstance})");

    public void DrawIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset) => Line($"DrawIndirect({_names[indirectBuffer]}, {indirectOffset})");

    public void DrawIndexedIndirect(IGpuBackendBuffer indirectBuffer, ulong indirectOffset) =>
        Line($"DrawIndexedIndirect({_names[indirectBuffer]}, {indirectOffset})");

    public void BeginOcclusionQuery(uint queryIndex) => Line($"BeginOcclusionQuery({queryIndex})");

    public void EndOcclusionQuery(uint queryIndex) => Line($"EndOcclusionQuery({queryIndex})");

    public void PushDebugGroup(string groupLabel) => Begin($"PushDebugGroup(\"{groupLabel}\")");

    public void PopDebugGroup() => End($"PopDebugGroup()");

    public void InsertDebugMarker(string markerLabel) => Line($"InsertDebugMarker(\"{markerLabel}\")");

    private static string Show(in TexelLayout layout) => Invariant($"at {layout.Offset}, {layout.BytesPerRow} a row, {layout.RowsPerImage} rows an image");

    private static string Show(in TexelRegion region) =>
        Invariant($"{Show(region.Range)}, ({region.X}, {region.Y}, {region.Z}), {region.Width} x {region.Height} x {region.Depth}");

    private static string Show(in TextureRange range)
    {
        string aspect = range.Aspect == GpuTextureAspect.All ? "" : $", {range.Aspect}";
        return $"{Some("level", range.BaseMipLevel, range.MipLevelCount)}, {Some("layer", range.BaseArrayLayer, range.ArrayLayerCount)}{aspect}";

        static string Some(string what, uint first, uint count) =>
            Invariant(count == 1 ? $"{what} {first}" : (FormattableString)$"{what}s {first} to {first + count - 1}");
    }

    private static string Show(GpuLoadOp loadOp, string clearValue) => loadOp == GpuLoadOp.Clear ? $"{loadOp} to {clearValue}" : $"{loadOp}";

    private static string Show(in GpuColor color) => Invariant($"({color.R}, {color.G}, {color.B}, {color.A})");

    private static string Show(IFormattable number) => number.ToString(null, CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private void Begin(FormattableString text)
    {
        Line(text);
        _depth++;
    }

    private void End(FormattableString text)
    {
        _depth--;
        Line(text);
    }

    private void Line(FormattableString text) => _text.Append(' ', 4 * _depth).Append(Invariant(text)).Append('\n');
}
