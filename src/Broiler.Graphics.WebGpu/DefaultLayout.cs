using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu;

/// <summary>Makes the layout of a pipeline that leaves this to its shaders.</summary>
/// <remarks>https://www.w3.org/TR/webgpu/#default-pipeline-layout</remarks>
internal static class DefaultLayout
{
    /// <summary>Creates a layout with all that the shaders use, and nothing else. It fits only this one pipeline.</summary>
    /// <param name="failure">Why there can be none. Null if there is one.</param>
    public static GpuPipelineLayout? Create(GpuDevice device, IReadOnlyList<PipelineStage> stages, out CreationFailure? failure)
    {
        var entries = new Dictionary<(uint Group, uint Binding), GpuBindGroupLayoutEntry>();
        uint immediateSize = stages.Max(static stage => stage.EntryPoint.ImmediateSize);
        string? problem = Merge(stages, entries).Concat(FindProblems(device, entries, immediateSize)).FirstOrDefault();
        if (problem is not null)
        {
            failure = CreationFailure.Mistake(problem);
            return null;
        }

        // With very many textures and samplers, this takes its time. But by now it is certain that there are only as many as the device allows.
        foreach (ShaderResource texture in stages.SelectMany(static stage => stage.EntryPoint.SamplerUses).Select(static use => use.Texture))
        {
            GpuBindGroupLayoutEntry entry = entries[(texture.Group, texture.Binding)];
            if (entry.Texture is { SampleType: GpuTextureSampleType.UnfilterableFloat } read)
                entries[(texture.Group, texture.Binding)] = entry with { Texture = read with { SampleType = GpuTextureSampleType.Float } };
        }

        // What can go wrong from here on has nothing to do with the shaders, and is for the pipeline to tell.
        var owner = new object();
        ILookup<uint, GpuBindGroupLayoutEntry> groups = entries.ToLookup(static entry => entry.Key.Group, static entry => entry.Value);
        GpuPipelineLayout? layout = null;
        GpuError? error = device.Catch(() =>
        {
            GpuBindGroupLayout[] layouts = [.. Enumerable.Range(0, (int)CountGroups(entries)).Select(group => GpuBindGroupLayout.Create(device, new() { Entries = [.. groups[(uint)group]] }, owner))];
            layout = GpuPipelineLayout.Create(device, new() { BindGroupLayouts = layouts, ImmediateSize = immediateSize }, owner);
        });
        failure = error is null ? null : CreationFailure.Because(error);
        return layout;
    }

    /// <summary>Puts together what the stages use. Two of them can use the same binding.</summary>
    /// <returns>What does not go together.</returns>
    private static IEnumerable<string> Merge(IReadOnlyList<PipelineStage> stages, Dictionary<(uint Group, uint Binding), GpuBindGroupLayoutEntry> entries)
    {
        foreach (PipelineStage stage in stages)
        {
            foreach (ShaderResource resource in stage.EntryPoint.Resources)
            {
                GpuBindGroupLayoutEntry entry = stage.Describe(resource);
                if (entries.TryGetValue((resource.Group, resource.Binding), out GpuBindGroupLayoutEntry? other))
                {
                    // The larger buffer is enough for both. Everything else has to be the same.
                    if (other.Buffer is { } buffer && entry.Buffer is { } needed && buffer.MinBindingSize < needed.MinBindingSize)
                        other = other with { Buffer = buffer with { MinBindingSize = needed.MinBindingSize } };
                    foreach (string problem in stage.FindProblems(resource, other))
                        yield return $"Two shaders use the same binding, and not in the same way. For the stage {stage.Stage}, {problem}";
                    entry = other with { Visibility = other.Visibility | entry.Visibility };
                }

                entries[(resource.Group, resource.Binding)] = entry;
            }
        }
    }

    /// <summary>All that keeps the device from having such a layout.</summary>
    private static IEnumerable<string> FindProblems(GpuDevice device, Dictionary<(uint Group, uint Binding), GpuBindGroupLayoutEntry> entries, uint immediateSize)
    {
        const string intro = "The layout that its shaders need is not possible.";
        foreach ((_, GpuBindGroupLayoutEntry entry) in entries)
        {
            if (entry.StorageTexture is { Format: var format } && !device.Features.Has(TextureFormats.Get(format).Feature))
                yield return $"{intro} There is no format {format}{Capabilities.Without(TextureFormats.Get(format).Feature)}.";
        }

        foreach (string problem in GpuPipelineLayout.FindProblems(device.Limits, CountGroups(entries), entries.Values, immediateSize))
            yield return $"{intro} {problem}";
        foreach (IGrouping<uint, GpuBindGroupLayoutEntry> group in entries.GroupBy(static entry => entry.Key.Group, static entry => entry.Value))
        {
            foreach (string problem in GpuBindGroupLayout.FindProblems(device, [.. group]))
                yield return $"{intro} In group {group.Key}, this is wrong: {problem}";
        }
    }

    private static ulong CountGroups(Dictionary<(uint Group, uint Binding), GpuBindGroupLayoutEntry> entries) => entries.Keys.Select(static key => key.Group + 1UL).DefaultIfEmpty().Max();
}
