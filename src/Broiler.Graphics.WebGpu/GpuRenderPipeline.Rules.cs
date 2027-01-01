using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu;

// The rules for all that is around the shaders of a render pipeline.
public sealed partial class GpuRenderPipeline
{
    /// <summary>The built-in values that take the place of one from the vertex shader, if a fragment shader has them.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#inter-stage-builtins</remarks>
    private static readonly string[] InterStageBuiltIns = ["front_facing", "sample_index", "sample_mask", "primitive_index", "subgroup_invocation_id", "subgroup_size"];

    /// <summary>All that is wrong with a descriptor, if it has shaders and a layout. What the constants change in the shaders is not among that.</summary>
    /// <param name="draft">What has been found out about these two.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpurenderpipelinedescriptor</remarks>
    internal static IEnumerable<string> FindProblems(GpuDevice device, GpuRenderPipelineDescriptor descriptor, PipelineDraft<RenderPipelinePlan> draft)
    {
        (GpuFeatures features, GpuSupportedLimits limits, GpuPrimitiveTopology topology) = (device.Features, device.Limits, descriptor.Primitive.Topology);
        ShaderEntryPoint vertex = draft.Stages[0].EntryPoint;
        ShaderEntryPoint? fragment = descriptor.Fragment is null ? null : draft.Stages[1].EntryPoint;
        IReadOnlyList<GpuColorTargetState?> targets = descriptor.Fragment?.Targets ?? [];
        return draft.Stages.SelectMany(stage => stage.FindProblems(draft.Layout!))
            .Concat(FindVertexProblems(limits, descriptor.Vertex.Buffers, vertex))
            .Concat(fragment is null ? [] : FindColorProblems(features, limits, targets, fragment))
            .Concat(FindPrimitiveProblems(features, descriptor.Primitive))
            .Concat(descriptor.DepthStencil is { } state ? FindDepthStencilProblems(state, topology) : [])
            .Concat(FindMultisampleProblems(features, descriptor.Multisample, targets.FirstOrDefault(), fragment))
            .Concat(FindLinkProblems(limits, topology, vertex, fragment))
            .Concat(FindRemainingProblems());

        IEnumerable<string> FindRemainingProblems()
        {
            if (Writes(fragment, "frag_depth") && (descriptor.DepthStencil is not { Format: var format } || TextureFormats.Get(format).Depth is null))
                yield return $"The fragment shader writes 'frag_depth', and {nameof(descriptor.DepthStencil)} has no format with depth.";
            if (targets.All(static target => target is null) && descriptor.DepthStencil is null)
                yield return $"It draws to nothing. There has to be a color target, or {nameof(descriptor.DepthStencil)}.";

            (int groups, int buffers) = (draft.Layout!.Groups.Count, CountUsed(descriptor.Vertex.Buffers));
            uint most = limits.MaxBindGroupsPlusVertexBuffers;
            if (groups + buffers > most)
                yield return $"It has {groups} bind groups and {buffers} vertex buffers. Together, that is more than {GpuSupportedLimits.NameOf(GpuLimit.MaxBindGroupsPlusVertexBuffers)}, which is {most}.";
        }
    }

    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpuvertexstate</remarks>
    private static IEnumerable<string> FindVertexProblems(GpuSupportedLimits limits, IReadOnlyList<GpuVertexBufferLayout?> buffers, ShaderEntryPoint shader)
    {
        if (buffers.Count > limits.MaxVertexBuffers)
            yield return $"It has {buffers.Count} vertex buffers, and {GpuSupportedLimits.NameOf(GpuLimit.MaxVertexBuffers)} is {limits.MaxVertexBuffers}.";

        // The specification also counts the attributes. But each has a location of its own below the same limit, so there cannot be too many.
        uint most = limits.MaxVertexBufferArrayStride;
        var formats = new Dictionary<uint, GpuVertexFormat>();
        foreach ((int slot, GpuVertexBufferLayout? buffer) in buffers.Index())
        {
            if (buffer is null)
                continue;

            ulong stride = buffer.ArrayStride, room = stride == 0 ? most : stride;
            if (stride > most)
                yield return $"Vertex buffer {slot} has a vertex every {stride} bytes, and {GpuSupportedLimits.NameOf(GpuLimit.MaxVertexBufferArrayStride)} is {most}.";
            if (stride % 4 != 0)
                yield return $"Vertex buffer {slot} has a vertex every {stride} bytes, and that has to be a multiple of 4.";
            foreach ((GpuVertexFormat format, ulong offset, uint location) in buffer.Attributes)
            {
                uint bytes = VertexFormats.Get(format).Bytes, alignment = Math.Min(4, bytes);
                if (offset > room || bytes > room - offset)
                    yield return $"The attribute at location {location} has {bytes} bytes from {offset} on, and a vertex in buffer {slot} can have {room}.";
                if (offset % alignment != 0)
                    yield return $"The attribute at location {location} begins at {offset}. With the format {format}, that has to be a multiple of {alignment}.";
                if (location >= limits.MaxVertexAttributes)
                    yield return $"There is an attribute at location {location}, and that has to be less than {GpuSupportedLimits.NameOf(GpuLimit.MaxVertexAttributes)}, which is {limits.MaxVertexAttributes}.";
                if (!formats.TryAdd(location, format))
                    yield return $"There is more than one attribute at location {location}.";
            }
        }

        foreach (ShaderValue input in shader.Inputs.Where(static input => input.Location is not null))
        {
            if (!formats.TryGetValue(input.Location!.Value, out GpuVertexFormat format))
                yield return $"The vertex shader takes '{input.Name}' from location {input.Location}, and there is no attribute.";
            else if (!VertexFormats.Get(format).FitsInto(input.Scalar))
                yield return $"The vertex shader takes '{input.Name}' from location {input.Location} as {input.Scalar}, and the attribute has the format {format}.";
        }
    }

    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpufragmentstate</remarks>
    private static IEnumerable<string> FindColorProblems(GpuFeatures features, GpuSupportedLimits limits, IReadOnlyList<GpuColorTargetState?> targets, ShaderEntryPoint shader)
    {
        uint most = limits.MaxColorAttachments;
        ShaderValue[] colors = [.. shader.Outputs.Where(static output => output.Location is not null)];
        if (targets.Count > most)
            yield return $"It has {targets.Count} color targets, and {GpuSupportedLimits.NameOf(GpuLimit.MaxColorAttachments)} is {most}.";
        foreach (ShaderValue color in colors.Where(color => color.Location >= most))
            yield return $"The fragment shader writes {NameOutput(color)} to location {color.Location}, and that has to be less than {GpuSupportedLimits.NameOf(GpuLimit.MaxColorAttachments)}, which is {most}.";

        foreach ((int index, GpuColorTargetState? target) in targets.Index())
        {
            if (target is null)
                continue;
            foreach (string problem in FindTargetProblems(features, index, target, [.. colors.Where(color => color.Location == index)]))
                yield return problem;
        }

        if (targets.Any(static target => UsesSecondColor(target?.Blend)))
        {
            if (targets.Count != 1)
                yield return $"It blends with a second color, so there can be only one color target, and there are {targets.Count}.";
            if (!colors.Any(static color => color.BlendSource == 1))
                yield return "It blends with a second color, and the fragment shader has none, which would be an output with '@blend_src(1)'.";
        }

        uint bytes = TextureFormats.GetBytesPerSample(targets.OfType<GpuColorTargetState>().Select(static target => target.Format));
        if (bytes > limits.MaxColorAttachmentBytesPerSample)
            yield return $"A sample of all color targets counts for {bytes} bytes, and {GpuSupportedLimits.NameOf(GpuLimit.MaxColorAttachmentBytesPerSample)} is {limits.MaxColorAttachmentBytesPerSample}.";
    }

    /// <summary>All that is wrong with a single color target.</summary>
    /// <param name="colors">What the fragment shader writes to it. For blending, there can be two.</param>
    private static IEnumerable<string> FindTargetProblems(GpuFeatures features, int index, GpuColorTargetState target, ShaderValue[] colors)
    {
        TextureFormatInfo format = TextureFormats.Get(target.Format);
        if (format.Color is null || !features.Has(format.Render))
        {
            // Nothing else can be right then.
            yield return $"Color target {index} has the format {target.Format}, and no color can be drawn to that{(format.Color is null ? "" : Capabilities.Without(format.Render))}.";
            yield break;
        }

        if ((target.WriteMask & ~GpuColorWrite.All) != 0)
            yield return $"The write mask of color target {index} has bits that stand for nothing: 0x{(uint)(target.WriteMask & ~GpuColorWrite.All):x}.";
        if (target.Blend is { } blend)
        {
            if (!features.Has(format.Blend))
                yield return $"Color target {index} has the format {target.Format}, which cannot be blended{Capabilities.Without(format.Blend)}.";
            foreach (GpuBlendComponent part in (GpuBlendComponent[])[blend.Color, blend.Alpha])
            {
                if (part.Operation is GpuBlendOperation.Min or GpuBlendOperation.Max && part is not { SrcFactor: GpuBlendFactor.One, DstFactor: GpuBlendFactor.One })
                    yield return $"Color target {index} is blended with {part.Operation}, so both factors have to be {GpuBlendFactor.One}, and they are {part.SrcFactor} and {part.DstFactor}.";
            }
        }

        foreach (ShaderValue color in colors)
        {
            string what = $"The fragment shader writes {NameOutput(color)} to color target {index}";
            bool isRight = format.Color.SampleType switch
            {
                GpuTextureSampleType.Sint => color.Scalar == ShaderScalar.I32,
                GpuTextureSampleType.Uint => color.Scalar == ShaderScalar.U32,
                _ => color.Scalar is ShaderScalar.F32 or ShaderScalar.F16,
            };
            if (!isRight)
                yield return $"{what} as {color.Scalar}, and the format there is {target.Format}.";
            if (color.Count < format.Components)
                yield return $"{what} with {Count(color.Count, "component")}, and the format {target.Format} has {format.Components}.";
            if (color.Count < 4 && target.Blend is { Color: var part } && (UsesSourceAlpha(part.SrcFactor) || UsesSourceAlpha(part.DstFactor)))
                yield return $"{what} with {Count(color.Count, "component")}. To be blended with {part.SrcFactor} and {part.DstFactor}, it needs alpha as well, which is the fourth.";
        }

        if (target.WriteMask != GpuColorWrite.None && colors.Length == 0)
            yield return $"The fragment shader writes nothing to color target {index}. So the write mask has to be {GpuColorWrite.None}, and it is {target.WriteMask}.";
    }

    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpuprimitivestate</remarks>
    private static IEnumerable<string> FindPrimitiveProblems(GpuFeatures features, GpuPrimitiveState state)
    {
        if (state.StripIndexFormat is not null && state.Topology is not (GpuPrimitiveTopology.LineStrip or GpuPrimitiveTopology.TriangleStrip))
            yield return $"Only strips have a {nameof(state.StripIndexFormat)}, and not {state.Topology}.";
        if (state.UnclippedDepth && !features.Has(GpuFeatures.DepthClipControl))
            yield return $"There is no {nameof(state.UnclippedDepth)}{Capabilities.Without(GpuFeatures.DepthClipControl)}.";
    }

    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpudepthstencilstate</remarks>
    private static IEnumerable<string> FindDepthStencilProblems(GpuDepthStencilState state, GpuPrimitiveTopology topology)
    {
        TextureFormatInfo format = TextureFormats.Get(state.Format);
        bool isWritten = state.DepthWriteEnabled == true;
        if (format.Depth is null && format.Stencil is null)
        {
            // Nothing else can be right then.
            yield return $"{nameof(GpuRenderPipelineDescriptor.DepthStencil)} has the format {state.Format}, which has neither depth nor stencil.";
            yield break;
        }

        if (format.Depth is null && (isWritten || state.DepthCompare is not (null or GpuCompareFunction.Always)))
            yield return $"The format {state.Format} has no depth that could be written or compared.";
        if (format.Stencil is null && (state.StencilFront != new GpuStencilFaceState() || state.StencilBack != new GpuStencilFaceState()))
            yield return $"The format {state.Format} has no stencil, so {nameof(state.StencilFront)} and {nameof(state.StencilBack)} have to stay as they are by default.";
        if (format.Depth is not null && state.DepthWriteEnabled is null)
            yield return $"The format {state.Format} has depth, so {nameof(state.DepthWriteEnabled)} has to be set.";
        bool isNeeded = isWritten || state.StencilFront.DepthFailOp != GpuStencilOperation.Keep || state.StencilBack.DepthFailOp != GpuStencilOperation.Keep;
        if (format.Depth is not null && state.DepthCompare is null && isNeeded)
            yield return $"{nameof(state.DepthCompare)} has to be set, because {(isWritten ? "depths are written" : "the stencil depends on it")}.";

        // This is written so that something that is not a number is wrong as well.
        if (topology is not (GpuPrimitiveTopology.TriangleList or GpuPrimitiveTopology.TriangleStrip) && state is not { DepthBias: 0, DepthBiasSlopeScale: 0, DepthBiasClamp: 0 })
            yield return $"Only triangles have a {nameof(state.DepthBias)}, a {nameof(state.DepthBiasSlopeScale)} and a {nameof(state.DepthBiasClamp)}. With {topology}, these have to be 0.";
    }

    /// <param name="target">The first color target. Null if there is none.</param>
    /// <param name="fragment">Null if there is no fragment shader.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpumultisamplestate</remarks>
    private static IEnumerable<string> FindMultisampleProblems(GpuFeatures features, GpuMultisampleState state, GpuColorTargetState? target, ShaderEntryPoint? fragment)
    {
        if (state.Count is not (1 or 4))
            yield return $"A pixel has 1 sample or 4, and not {state.Count}.";
        if (!state.AlphaToCoverageEnabled)
            yield break;

        const string name = nameof(state.AlphaToCoverageEnabled);
        if (state.Count <= 1)
            yield return $"{name} takes several samples for each pixel, and there is {state.Count}.";
        if (target is null)
            yield return $"{name} takes the alpha of color target 0, and there is no such target.";
        else if (TextureFormats.Get(target.Format) is var format && (!features.Has(format.Blend) || format.Components < 4))
            yield return $"{name} takes the alpha of color target 0, and its format {target.Format} {(format.Components < 4 ? "has none" : $"cannot be blended{Capabilities.Without(format.Blend)}")}.";
        if (Writes(fragment, "sample_mask"))
            yield return $"{name} decides which samples are drawn, so the fragment shader cannot write 'sample_mask'.";
    }

    /// <param name="fragment">Null if there is no fragment shader.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-inter-stage-interfaces</remarks>
    private static IEnumerable<string> FindLinkProblems(GpuSupportedLimits limits, GpuPrimitiveTopology topology, ShaderEntryPoint vertex, ShaderEntryPoint? fragment)
    {
        string name = GpuSupportedLimits.NameOf(GpuLimit.MaxInterStageShaderVariables);
        int most = (int)limits.MaxInterStageShaderVariables;
        int distances = vertex.Outputs.FirstOrDefault(static output => output.BuiltIn == "clip_distances")?.Count ?? 0;
        int clipping = (distances + 3) / 4, points = topology == GpuPrimitiveTopology.PointList ? 1 : 0;
        ShaderValue[] outputs = [.. vertex.Outputs.Where(static output => output.Location is not null)];
        foreach (ShaderValue output in outputs.Where(output => output.Location >= most - clipping))
        {
            string reason = clipping > 0 ? $", and 'clip_distances' takes {clipping} of them" : "";
            yield return $"The vertex shader writes '{output.Name}' to location {output.Location}, and that has to be less than {most - clipping}. {name} is {most}{reason}.";
        }

        if (outputs.Length > most - clipping - points)
            yield return $"The vertex shader has {outputs.Length} outputs with a location, and there is room for {most - clipping - points}. {name} is {most}, and points and 'clip_distances' take some of them.";

        if (fragment is null)
            yield break;

        ShaderValue[] inputs = [.. fragment.Inputs.Where(static input => input.Location is not null)];
        int others = fragment.Inputs.Count(static input => InterStageBuiltIns.Contains(input.BuiltIn));
        if (inputs.Length > most - others)
            yield return $"The fragment shader has {inputs.Length} inputs with a location, and there is room for {most - others}. {name} is {most}, and some built-in values take one of them each.";
        foreach (ShaderValue input in inputs)
        {
            string what = $"The fragment shader takes '{input.Name}' from location {input.Location}";
            if (Array.Find(outputs, output => output.Location == input.Location) is not { } output)
            {
                yield return $"{what}, and the vertex shader writes nothing there.";
                continue;
            }

            if ((input.Scalar, input.Count) != (output.Scalar, output.Count))
                yield return $"{what} as {Describe(input)}, and the vertex shader writes {Describe(output)} there.";
            if ((input.Interpolation, input.Sampling) != (output.Interpolation, output.Sampling))
                yield return $"{what} with the interpolation {input.Interpolation} and {input.Sampling}, and the vertex shader has {output.Interpolation} and {output.Sampling} there.";
        }

        static string Describe(ShaderValue value) => value.Count == 1 ? $"{value.Scalar}" : $"{value.Count} components of {value.Scalar}";
    }

    private static bool Writes(ShaderEntryPoint? shader, string builtIn) => shader is not null && shader.Outputs.Any(output => output.BuiltIn == builtIn);

    /// <summary>What an output is called in messages. A function can also return a single value, and that has no name.</summary>
    private static string NameOutput(ShaderValue output) => output.Name is { } name ? $"'{name}'" : "its result";

    private static string Count(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";

    /// <summary>Whether it takes what the fragment shader gives as a second color for the same target.</summary>
    private static bool UsesSecondColor(GpuBlendState? blend) => blend is not null
        && ((GpuBlendFactor[])[blend.Color.SrcFactor, blend.Color.DstFactor, blend.Alpha.SrcFactor, blend.Alpha.DstFactor])
            .Any(static factor => factor is GpuBlendFactor.Src1 or GpuBlendFactor.OneMinusSrc1 or GpuBlendFactor.Src1Alpha or GpuBlendFactor.OneMinusSrc1Alpha);

    /// <summary>Whether it takes the alpha of one of the colors that the fragment shader gives.</summary>
    private static bool UsesSourceAlpha(GpuBlendFactor factor) => factor
        is GpuBlendFactor.SrcAlpha or GpuBlendFactor.OneMinusSrcAlpha or GpuBlendFactor.SrcAlphaSaturated or GpuBlendFactor.Src1Alpha or GpuBlendFactor.OneMinusSrc1Alpha;
}
