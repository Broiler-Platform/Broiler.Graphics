using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu;

/// <summary>What there is to say about both kinds of pipelines before they exist.</summary>
public abstract class GpuPipelineDescriptor : GpuObjectDescriptor
{
    /// <summary>
    /// Says which bind groups the pipeline takes. Without this, it takes what its shaders use, which the specification calls <c>"auto"</c>. Then
    /// the layouts for these groups come from <see cref="GpuPipeline.GetBindGroupLayout"/>, and the groups fit no other pipeline.
    /// </summary>
    public GpuPipelineLayout? Layout { get; init; }
}

/// <summary>Says which shader a stage of a pipeline runs.</summary>
public class GpuProgrammableStage
{
    /// <summary>The module that the shader is in.</summary>
    public required GpuShaderModule Module { get; init; }

    /// <summary>The name of the function with which it begins. This can be left out if the module has only one for this stage.</summary>
    public string? EntryPoint { get; init; }

    /// <summary>
    /// Values for what the module declares with <c>override</c>. The keys are the numbers of these constants, and the names of those that have no
    /// number. What a constant cannot hold is an error.
    /// </summary>
    public IReadOnlyDictionary<string, double> Constants { get; init; } = ReadOnlyDictionary<string, double>.Empty;
}

/// <summary>What the GPU does with some shaders, and with all that is around them. This is what both kinds of pipelines have in common.</summary>
public abstract class GpuPipeline : GpuResource
{
    /// <param name="stages">Its shaders.</param>
    /// <param name="layout">This can be null only if the pipeline is invalid.</param>
    /// <param name="backend">Null if it could not be created.</param>
    private protected GpuPipeline(GpuDevice device, string label, IReadOnlyList<PipelineStage> stages, GpuPipelineLayout? layout, IDisposable? backend)
        : base(device, label, backend)
    {
        Layout = layout;
        if (backend is not null)
            Needs = PipelineNeeds.Of(stages, layout!);
    }

    /// <summary>Says which bind groups it takes. Only an invalid pipeline can have none.</summary>
    internal GpuPipelineLayout? Layout { get; }

    /// <summary>What has to be there when its shaders run. Null if it is invalid.</summary>
    internal PipelineNeeds? Needs { get; }

    /// <summary>Gives the layout for one of its bind groups. This is another object each time, and it has no label.</summary>
    /// <param name="index">Which group it is. If the pipeline does not use this one, there is nothing in the layout.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpupipelinebase-getbindgrouplayout</remarks>
    public GpuBindGroupLayout GetBindGroupLayout(uint index)
    {
        uint most = Device.Limits.MaxBindGroups;
        string? problem = FindProblem(Device) ?? (index < most ? null : $"There is no group {index}, because {GpuSupportedLimits.NameOf(GpuLimit.MaxBindGroups)} is {most}.");
        if (problem is null)
            return GpuBindGroupLayout.Share(Device, index < Layout!.Groups.Count ? Layout.Groups[(int)index] : null);

        Device.Report(GpuErrorFilter.Validation, $"The {this} gives no bind group layout. {problem}");
        return GpuBindGroupLayout.CreateInvalid(Device);
    }

    /// <summary>Finds the shaders and the layout of a new pipeline. Both kinds begin with that.</summary>
    internal static PipelineDraft<TPlan> Begin<TPlan>(GpuDevice device, GpuPipelineDescriptor descriptor, params ReadOnlySpan<(GpuShaderStage Stage, GpuProgrammableStage? Descriptor)> shaders)
        where TPlan : class
    {
        var stages = new List<PipelineStage>();
        foreach ((GpuShaderStage stage, GpuProgrammableStage? shader) in shaders)
        {
            if (shader is null)
                continue;
            if (PipelineStage.Find(device, stage, shader, out string? problem) is not { } found)
                return new PipelineDraft<TPlan>(device.ShaderLimits, default, [], null, CreationFailure.Mistake(problem!), null);
            stages.Add(found);
        }

        GpuPipelineLayout? layout = descriptor.Layout;
        CreationFailure? failure = null;
        if (layout is null)
            layout = DefaultLayout.Create(device, stages, out failure);
        else if (layout.FindProblem(device) is { } problem)
            failure = CreationFailure.Mistake(problem);
        return new PipelineDraft<TPlan>(device.ShaderLimits, device.Resources?.HandledRisks ?? default, [.. stages], layout, failure, null);
    }
}

/// <summary>A pipeline could not be created. To a page, this is a <c>GPUPipelineError</c>.</summary>
/// <param name="reason">Whether the application has made a mistake, or something went wrong that is not its fault.</param>
/// <param name="message">What went wrong. This is for whoever develops the application, and not for programs to read.</param>
public sealed class GpuPipelineException(GpuPipelineErrorReason reason, string message) : Exception(message)
{
    /// <summary>Whether the application has made a mistake, or something went wrong that is not its fault.</summary>
    public GpuPipelineErrorReason Reason { get; } = reason;
}

/// <summary>All that the core knows about a pipeline before the backend hears of it. None of it changes any more, so that another thread can go on with it.</summary>
/// <param name="Limits">What the device allows to compute shaders.</param>
/// <param name="HandledRisks">What the backend sees to, so that the shaders need no guards against it.</param>
/// <param name="Stages">Its shaders.</param>
/// <param name="Layout">Its layout. This is null only if there is a failure.</param>
/// <param name="Failure">Why it cannot be created. Null if nothing is wrong so far.</param>
/// <param name="MakePlan">Makes what the backend gets, out of the code of each shader. This is null as long as it is not certain that there is no failure.</param>
internal sealed record PipelineDraft<TPlan>(ShaderLimits Limits, IrRisks HandledRisks, PipelineStage[] Stages, GpuPipelineLayout? Layout, CreationFailure? Failure, Func<IrModule[], TPlan>? MakePlan)
    where TPlan : class
{
    /// <summary>Finishes the plan: it gives the constants of the pipeline to the shaders, and writes these as backends get them. This is the part that takes its time.</summary>
    /// <param name="problem">The first thing that is wrong, if there is something. Then there is no plan.</param>
    public TPlan? Finish(out string? problem)
    {
        var shaders = new IrModule[Stages.Length];
        for (int i = 0; i < shaders.Length; i++)
        {
            if (Stages[i].Build(Limits, HandledRisks, out problem) is not { } code)
                return null;
            shaders[i] = code;
        }

        problem = null;
        return MakePlan!(shaders);
    }
}
