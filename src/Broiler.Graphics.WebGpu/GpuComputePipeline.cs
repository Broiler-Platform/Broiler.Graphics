using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a compute pipeline to create.</summary>
public sealed class GpuComputePipelineDescriptor : GpuPipelineDescriptor
{
    /// <summary>The shader that it runs.</summary>
    public required GpuProgrammableStage Compute { get; init; }
}

/// <summary>A shader that computes, ready for the GPU.</summary>
public sealed class GpuComputePipeline : GpuPipeline
{
    private GpuComputePipeline(GpuDevice device, string label, GpuPipelineLayout? layout, IGpuBackendComputePipeline? backend)
        : base(device, label, layout, backend)
    {
    }

    private protected override string Kind => KindName;

    private const string KindName = "compute pipeline";

    /// <summary>Creates a pipeline. If that cannot be, the device has an error, and the pipeline is invalid.</summary>
    internal static GpuComputePipeline Create(GpuDevice device, GpuComputePipelineDescriptor descriptor)
    {
        PipelineDraft<ComputePipelinePlan> draft = Prepare(device, descriptor);
        return new GpuComputePipeline(device, descriptor.Label, draft.Layout, device.Create(KindName, descriptor.Label, draft.Failure, draft, Make));
    }

    /// <summary>Creates a pipeline without making the page wait for the compiler. If that cannot be, the task fails.</summary>
    internal static Task<GpuComputePipeline> CreateAsync(GpuDevice device, GpuComputePipelineDescriptor descriptor)
    {
        PipelineDraft<ComputePipelinePlan> draft = Prepare(device, descriptor);
        string label = descriptor.Label;
        return device.CreatePipelineAsync<PipelineDraft<ComputePipelinePlan>, IGpuBackendComputePipeline, GpuComputePipeline>(
            KindName, label, draft.Failure, draft, Make, backend => new GpuComputePipeline(device, label, draft.Layout, backend));
    }

    /// <summary>Checks a descriptor, and makes a plan out of it.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createcomputepipeline</remarks>
    private static PipelineDraft<ComputePipelinePlan> Prepare(GpuDevice device, GpuComputePipelineDescriptor descriptor)
    {
        PipelineDraft<ComputePipelinePlan> draft = Begin<ComputePipelinePlan>(device, descriptor, (GpuShaderStage.Compute, descriptor.Compute));
        if (draft.Failure is not null)
            return draft;

        if (draft.Stages[0].FindProblems(draft.Layout!).FirstOrDefault() is { } problem)
            return draft with { Failure = CreationFailure.Mistake(problem) };
        var layout = (IGpuBackendPipelineLayout)draft.Layout!.Entry!.Resource;
        return draft with { MakePlan = shaders => new ComputePipelinePlan(layout, shaders[0]) };
    }

    private static Created<IGpuBackendComputePipeline> Make(IGpuBackendDevice backend, PipelineDraft<ComputePipelinePlan> draft, string label) =>
        draft.Finish(out string? problem) is { } plan ? backend.CreateComputePipeline(plan, label) : CreationFailure.Mistake(problem!);
}
