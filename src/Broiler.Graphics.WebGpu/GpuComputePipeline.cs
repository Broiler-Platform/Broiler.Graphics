using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl;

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
    private readonly StrongBox<(uint X, uint Y, uint Z)> _workgroupSize;

    /// <param name="workgroupSize">Whoever makes the plan writes this down there, and that is done before there is a pipeline.</param>
    private GpuComputePipeline(
        GpuDevice device, string label, PipelineDraft<ComputePipelinePlan> draft, StrongBox<(uint X, uint Y, uint Z)> workgroupSize, IGpuBackendComputePipeline? backend)
        : base(device, label, draft.Stages, draft.Layout, backend)
    {
        _workgroupSize = workgroupSize;
        if (backend is null)
            return;

        // No other stage has one of these.
        IReadOnlyList<ShaderValue> inputs = draft.Stages[0].EntryPoint.Inputs;
        CountsInvocations = inputs.Any(static input => input.BuiltIn == "global_invocation_index");
        CountsWorkgroups = inputs.Any(static input => input.BuiltIn == "workgroup_index");
    }

    /// <summary>Whether the shader asks for the number of a workgroup, counted through all that are dispatched. Then 32 bits have to be enough for that.</summary>
    internal bool CountsWorkgroups { get; }

    /// <summary>The same for the number of an invocation.</summary>
    internal bool CountsInvocations { get; }

    /// <summary>How many invocations a workgroup has.</summary>
    internal ulong WorkgroupInvocations => (ulong)_workgroupSize.Value.X * _workgroupSize.Value.Y * _workgroupSize.Value.Z;

    private protected override string Kind => KindName;

    private const string KindName = "compute pipeline";

    /// <summary>Creates a pipeline. If that cannot be, the device has an error, and the pipeline is invalid.</summary>
    internal static GpuComputePipeline Create(GpuDevice device, GpuComputePipelineDescriptor descriptor)
    {
        PipelineDraft<ComputePipelinePlan> draft = Prepare(device, descriptor, out StrongBox<(uint X, uint Y, uint Z)> workgroupSize);
        return new GpuComputePipeline(device, descriptor.Label, draft, workgroupSize, device.Create(KindName, descriptor.Label, draft.Failure, draft, Make));
    }

    /// <summary>Creates a pipeline without making the page wait for the compiler. If that cannot be, the task fails.</summary>
    internal static Task<GpuComputePipeline> CreateAsync(GpuDevice device, GpuComputePipelineDescriptor descriptor)
    {
        PipelineDraft<ComputePipelinePlan> draft = Prepare(device, descriptor, out StrongBox<(uint X, uint Y, uint Z)> workgroupSize);
        string label = descriptor.Label;
        return device.CreatePipelineAsync<PipelineDraft<ComputePipelinePlan>, IGpuBackendComputePipeline, GpuComputePipeline>(
            KindName, label, draft.Failure, draft, Make, backend => new GpuComputePipeline(device, label, draft, workgroupSize, backend));
    }

    /// <summary>Checks a descriptor, and makes a plan out of it.</summary>
    /// <param name="workgroupSize">How many invocations a workgroup will have in each dimension. That can depend on the constants, so it is only known once the plan is finished.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createcomputepipeline</remarks>
    private static PipelineDraft<ComputePipelinePlan> Prepare(GpuDevice device, GpuComputePipelineDescriptor descriptor, out StrongBox<(uint X, uint Y, uint Z)> workgroupSize)
    {
        StrongBox<(uint X, uint Y, uint Z)> size = workgroupSize = new();
        PipelineDraft<ComputePipelinePlan> draft = Begin<ComputePipelinePlan>(device, descriptor, (GpuShaderStage.Compute, descriptor.Compute));
        if (draft.Failure is not null)
            return draft;

        if (draft.Stages[0].FindProblems(draft.Layout!).FirstOrDefault() is { } problem)
            return draft with { Failure = CreationFailure.Mistake(problem) };
        var layout = (IGpuBackendPipelineLayout)draft.Layout!.Entry!.Resource;
        return draft with
        {
            MakePlan = shaders =>
            {
                size.Value = shaders[0].WorkgroupSize;
                return new ComputePipelinePlan(layout, shaders[0]);
            },
        };
    }

    private static Created<IGpuBackendComputePipeline> Make(IGpuBackendDevice backend, PipelineDraft<ComputePipelinePlan> draft, string label) =>
        draft.Finish(out string? problem) is { } plan ? backend.CreateComputePipeline(plan, label) : CreationFailure.Mistake(problem!);
}
