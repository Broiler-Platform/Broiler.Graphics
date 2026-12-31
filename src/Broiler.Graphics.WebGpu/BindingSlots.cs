using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu;

/// <summary>Counts the slots that bindings take. A device has only so many: for some kinds in each stage, and for dynamic offsets in a whole pipeline.</summary>
/// <remarks>https://www.w3.org/TR/webgpu/#exceeds-the-binding-slot-limits</remarks>
internal static class BindingSlots
{
    private static readonly GpuShaderStage[] Stages = [GpuShaderStage.Vertex, GpuShaderStage.Fragment, GpuShaderStage.Compute];

    /// <summary>What there is too much of in some bindings, all taken together.</summary>
    public static IEnumerable<string> FindProblems(IEnumerable<GpuBindGroupLayoutEntry> entries, GpuSupportedLimits limits)
    {
        var used = new Dictionary<(GpuLimit Limit, GpuShaderStage Stage), uint>();
        foreach ((GpuLimit limit, GpuShaderStage stage, uint slots) in entries.SelectMany(GetSlots))
            used[(limit, stage)] = used.GetValueOrDefault((limit, stage)) + slots;

        foreach (((GpuLimit limit, GpuShaderStage stage), uint slots) in used)
        {
            if (slots > limits[limit])
                yield return $"Its bindings take {slots} slots{(stage == GpuShaderStage.None ? "" : $" in the stage {stage}")}, and {GpuSupportedLimits.NameOf(limit)} is {limits[limit]}.";
        }
    }

    /// <summary>What a binding takes: from which limit, in which stage, and how much. What counts for the whole pipeline has no stage.</summary>
    private static IEnumerable<(GpuLimit Limit, GpuShaderStage Stage, uint Slots)> GetSlots(GpuBindGroupLayoutEntry entry)
    {
        // The specification forgets the read-only ones here, but not where it says what this limit is.
        if (entry.Buffer is { HasDynamicOffset: true } dynamic)
            yield return (dynamic.Type == GpuBufferBindingType.Uniform ? GpuLimit.MaxDynamicUniformBuffersPerPipelineLayout : GpuLimit.MaxDynamicStorageBuffersPerPipelineLayout, GpuShaderStage.None, 1);

        foreach (GpuShaderStage stage in Stages.Where(stage => entry.Visibility.HasFlag(stage)))
        {
            if (entry.Buffer is { } buffer)
            {
                yield return (
                    buffer.Type == GpuBufferBindingType.Uniform ? GpuLimit.MaxUniformBuffersPerShaderStage
                    : stage == GpuShaderStage.Vertex ? GpuLimit.MaxStorageBuffersInVertexStage
                    : stage == GpuShaderStage.Fragment ? GpuLimit.MaxStorageBuffersInFragmentStage
                    : GpuLimit.MaxStorageBuffersPerShaderStage,
                    stage, 1);
            }

            if (entry.Sampler is not null)
                yield return (GpuLimit.MaxSamplersPerShaderStage, stage, 1);
            if (entry.Texture is not null)
                yield return (GpuLimit.MaxSampledTexturesPerShaderStage, stage, 1);
            if (entry.StorageTexture is not null)
            {
                yield return (
                    stage == GpuShaderStage.Vertex ? GpuLimit.MaxStorageTexturesInVertexStage
                    : stage == GpuShaderStage.Fragment ? GpuLimit.MaxStorageTexturesInFragmentStage
                    : GpuLimit.MaxStorageTexturesPerShaderStage,
                    stage, 1);
            }

            // A frame of a video may come in three planes, with a table of colors and the way to use it.
            if (entry.ExternalTexture is not null)
            {
                yield return (GpuLimit.MaxSampledTexturesPerShaderStage, stage, 4);
                yield return (GpuLimit.MaxSamplersPerShaderStage, stage, 1);
                yield return (GpuLimit.MaxUniformBuffersPerShaderStage, stage, 1);
            }
        }
    }
}
