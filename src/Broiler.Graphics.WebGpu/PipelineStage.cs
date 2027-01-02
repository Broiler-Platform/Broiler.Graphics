using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu;

/// <summary>The shader that runs in one stage of a pipeline.</summary>
/// <param name="EntryPoint">The function with which it begins.</param>
/// <param name="Constants">What the pipeline sets in the module. Nobody changes this any more.</param>
internal sealed record PipelineStage(GpuShaderStage Stage, GpuShaderModule Module, ShaderEntryPoint EntryPoint, IReadOnlyDictionary<string, double> Constants)
{
    /// <summary>Finds the shader that a descriptor means.</summary>
    /// <param name="problem">What is wrong, if it means none.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-get-the-entry-point</remarks>
    public static PipelineStage? Find(GpuDevice device, GpuShaderStage stage, GpuProgrammableStage descriptor, out string? problem)
    {
        GpuShaderModule module = descriptor.Module;
        problem = module.FindProblem(device);
        if (problem is not null)
            return null;

        // The compiler numbers the stages as the API does.
        ShaderEntryPoint[] all = [.. module.EntryPoints.Where(entry => entry.Stage == (ShaderStages)stage)];
        if (descriptor.EntryPoint is { } name)
        {
            all = [.. all.Where(entry => entry.Name == name)];
            if (all.Length == 0)
                problem = $"The {module} has no entry point '{name}' for the stage {stage}.";
        }
        else if (all.Length != 1)
        {
            problem = $"The {module} has {all.Length} entry points for the stage {stage}{(all.Length == 0 ? "" : ", so the pipeline has to name one of them")}.";
        }

        return problem is null ? new PipelineStage(stage, module, all[0], new Dictionary<string, double>(descriptor.Constants)) : null;
    }

    /// <summary>All that the shader needs from a layout and does not find there.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gpuprogrammablestage</remarks>
    public IEnumerable<string> FindProblems(GpuPipelineLayout layout)
    {
        foreach (ShaderResource resource in EntryPoint.Resources)
        {
            if (Find(layout, resource) is not { Entry: var entry })
            {
                yield return $"The shader has '{resource.Name}' in binding {resource.Binding} of group {resource.Group}, and the layout of the pipeline has nothing there.";
                continue;
            }

            // The specification says nothing about this, but the official suite does.
            if (!entry.Visibility.HasFlag(Stage))
                yield return $"The shader has '{resource.Name}' in binding {resource.Binding} of group {resource.Group}, and the layout does not let the stage {Stage} see that.";
            foreach (string problem in FindProblems(resource, entry))
                yield return problem;
        }

        foreach ((ShaderResource texture, ShaderSampler sampler) in EntryPoint.SamplerUses)
        {
            if (Find(layout, texture) is { Entry.Texture: { SampleType: not GpuTextureSampleType.Float } found } && Find(layout, sampler) is { Entry.Sampler.Type: GpuSamplerBindingType.Filtering })
            {
                yield return $"The shader reads '{texture.Name}' with the sampler '{sampler.Name}', which the layout lets filter. That takes a texture with the sample type {GpuTextureSampleType.Float}, "
                    + $"or a sampler of the type {GpuSamplerBindingType.NonFiltering}, and the sample type is {found.SampleType}.";
            }
        }

        if (EntryPoint.ImmediateSize > layout.ImmediateSize)
            yield return $"The shader for the stage {Stage} has {EntryPoint.ImmediateSize} bytes of immediate data, and the layout of the pipeline {layout.ImmediateSize}.";
    }

    /// <summary>The buffers of the shader whose size a layout leaves open, so that each draw or dispatch has to look at it.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#minimum-buffer-binding-size</remarks>
    public IEnumerable<BufferNeed> FindOpenBuffers(GpuPipelineLayout layout)
    {
        foreach (ShaderBuffer buffer in EntryPoint.Resources.OfType<ShaderBuffer>())
        {
            if (Find(layout, buffer) is { Entry.Buffer.MinBindingSize: 0, Index: var index })
                yield return new BufferNeed((int)buffer.Group, index, buffer.MinBindingSize);
        }
    }

    /// <summary>Finds what a layout has in the place of something that the shader uses.</summary>
    /// <returns>It, and where it is among the bindings of its group. Null if there is nothing.</returns>
    private static (int Index, GpuBindGroupLayoutEntry Entry)? Find(GpuPipelineLayout layout, ShaderResource resource)
    {
        if (resource.Group >= layout.Groups.Count || layout.Groups[(int)resource.Group] is not { } group)
            return null;
        foreach ((int index, GpuBindGroupLayoutEntry entry) in group.Entries.Index())
        {
            if (entry.Binding == resource.Binding)
                return (index, entry);
        }

        return null;
    }

    /// <summary>Gives the constants their values, and writes the shader as backends get it. It can take as long as reading the module did, and any thread may do it.</summary>
    /// <param name="handled">What the backend sees to, so that the shader needs no guards against it.</param>
    /// <param name="problem">The first thing that is wrong, if there is something.</param>
    public IrModule? Build(ShaderLimits limits, IrRisks handled, out string? problem)
    {
        ShaderProgram program = EntryPoint.Build(Constants, limits);
        problem = program.Problems switch
        {
            [] => null,

            // What has no length is in no certain place.
            [{ Length: 0, Message: var message }, ..] => message,
            [var first, ..] => $"{first.Message} This is in {Module.DescribePlace(first.Start)}.",
        };
        return program.WriteSafeCode(handled);
    }

    /// <summary>Says what a layout needs to have for something that the shader uses.</summary>
    public GpuBindGroupLayoutEntry Describe(ShaderResource resource)
    {
        var entry = new GpuBindGroupLayoutEntry { Binding = resource.Binding, Visibility = Stage };
        return resource switch
        {
            ShaderBuffer buffer => entry with
            {
                Buffer = new GpuBufferBindingLayout
                {
                    Type = buffer.IsUniform ? GpuBufferBindingType.Uniform : buffer.CanWrite ? GpuBufferBindingType.Storage : GpuBufferBindingType.ReadOnlyStorage,
                    MinBindingSize = buffer.MinBindingSize,
                },
            },
            ShaderSampler sampler => entry with { Sampler = new GpuSamplerBindingLayout { Type = sampler.IsComparison ? GpuSamplerBindingType.Comparison : GpuSamplerBindingType.Filtering } },
            ShaderTexture texture => entry with
            {
                Texture = new GpuTextureBindingLayout
                {
                    SampleType = texture switch
                    {
                        { IsDepth: true } => GpuTextureSampleType.Depth,
                        { Scalar: ShaderScalar.I32 } => GpuTextureSampleType.Sint,
                        { Scalar: ShaderScalar.U32 } => GpuTextureSampleType.Uint,
                        _ => GpuTextureSampleType.UnfilterableFloat,
                    },
                    ViewDimension = ToDimension(texture.Dimension),
                    Multisampled = texture.IsMultisampled,
                },
            },
            ShaderStorageTexture texture => entry with
            {
                StorageTexture = new GpuStorageTextureBindingLayout
                {
                    // None of these formats has a dash in its name, so there is no other difference than the capital letters.
                    Format = Enum.Parse<GpuTextureFormat>(texture.Format, ignoreCase: true),
                    Access = texture.Access switch
                    {
                        Access.Read => GpuStorageTextureAccess.ReadOnly,
                        Access.Write => GpuStorageTextureAccess.WriteOnly,
                        _ => GpuStorageTextureAccess.ReadWrite,
                    },
                    ViewDimension = ToDimension(texture.Dimension),
                },
            },
            _ => entry with { ExternalTexture = new GpuExternalTextureBindingLayout() },
        };

        // Both have them in the same order.
        static GpuTextureViewDimension ToDimension(TextureDimension dimension) => (GpuTextureViewDimension)dimension;
    }

    /// <summary>All that keeps a binding from being what the shader has in its place.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-shader-binding</remarks>
    public IEnumerable<string> FindProblems(ShaderResource resource, GpuBindGroupLayoutEntry entry)
    {
        string place = $"binding {resource.Binding} of group {resource.Group}";
        GpuBindGroupLayoutEntry needed = Describe(resource);
        switch (needed, entry)
        {
            case ({ Buffer: { } buffer }, { Buffer: { } given }):
                if (given.Type != buffer.Type)
                    yield return Compare("is a buffer of the type", buffer.Type, given.Type);
                if (given.MinBindingSize != 0 && given.MinBindingSize < buffer.MinBindingSize)
                    yield return $"'{resource.Name}' needs {buffer.MinBindingSize} bytes, and {place} takes buffers with {given.MinBindingSize}.";
                break;

            case ({ Sampler: { } sampler }, { Sampler: { } given }):
                // Whether a sampler filters makes no difference to a shader.
                if ((given.Type == GpuSamplerBindingType.Comparison) != (sampler.Type == GpuSamplerBindingType.Comparison))
                    yield return $"'{resource.Name}' is a sampler that {(sampler.Type == GpuSamplerBindingType.Comparison ? "compares" : "does not compare")}, and {place} takes the type {given.Type}.";
                break;

            case ({ Texture: { } texture }, { Texture: { } given }):
                if (given.ViewDimension != texture.ViewDimension)
                    yield return Compare("is a texture of the dimension", texture.ViewDimension, given.ViewDimension);
                if (given.Multisampled != texture.Multisampled)
                    yield return $"'{resource.Name}' is a texture with {(texture.Multisampled ? "several samples" : "one sample")} of each texel, and {place} takes one with {(given.Multisampled ? "several" : "one")}.";

                // By the specification, a shader could take depths for floats here. The official suite does not let it, and a layout for floats takes them anyway.
                if (given.SampleType != texture.SampleType && (given.SampleType, texture.SampleType) != (GpuTextureSampleType.Float, GpuTextureSampleType.UnfilterableFloat))
                {
                    string more = texture.SampleType == GpuTextureSampleType.UnfilterableFloat ? $"{GpuTextureSampleType.Float} or " : "";
                    yield return Compare("is a texture with the sample type", $"{more}{texture.SampleType}", given.SampleType);
                }

                break;

            case ({ StorageTexture: { } texture }, { StorageTexture: { } given }):
                if (given.ViewDimension != texture.ViewDimension)
                    yield return Compare("is a storage texture of the dimension", texture.ViewDimension, given.ViewDimension);
                if (given.Format != texture.Format)
                    yield return Compare("is a storage texture with the format", texture.Format, given.Format);
                if (given.Access != texture.Access && (given.Access, texture.Access) != (GpuStorageTextureAccess.ReadWrite, GpuStorageTextureAccess.WriteOnly))
                    yield return Compare("is a storage texture with the access", texture.Access, given.Access);
                break;

            case ({ ExternalTexture: not null }, { ExternalTexture: not null }):
                break;

            default:
                yield return $"'{resource.Name}' is {NameKind(needed)}, and {place} takes {NameKind(entry)}.";
                break;
        }

        string Compare(string what, object shader, object layout) => $"'{resource.Name}' {what} {shader}, and {place} takes {layout}.";
    }

    private static string NameKind(GpuBindGroupLayoutEntry entry) =>
        entry.Buffer is not null ? "a buffer"
        : entry.Sampler is not null ? "a sampler"
        : entry.Texture is not null ? "a texture"
        : entry.StorageTexture is not null ? "a storage texture"
        : "an external texture";
}
