using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a render pipeline to create.</summary>
public sealed class GpuRenderPipelineDescriptor : GpuPipelineDescriptor
{
    /// <summary>The shader for the vertices, and where it gets them from.</summary>
    public required GpuVertexState Vertex { get; init; }

    /// <summary>What the vertices make up.</summary>
    public GpuPrimitiveState Primitive { get; init; } = new();

    /// <summary>What is done with depth and stencil. Null if the pipeline is for passes without such an attachment.</summary>
    public GpuDepthStencilState? DepthStencil { get; init; }

    /// <summary>How many samples a pixel has.</summary>
    public GpuMultisampleState Multisample { get; init; } = new();

    /// <summary>The shader for the fragments, and what becomes of its colors. Without this, there are no colors.</summary>
    public GpuFragmentState? Fragment { get; init; }
}

/// <summary>Shaders that draw, and everything that is set around them, ready for the GPU.</summary>
public sealed partial class GpuRenderPipeline : GpuPipeline
{
    private const string KindName = "render pipeline";

    private GpuRenderPipeline(GpuDevice device, string label, PipelineDraft<RenderPipelinePlan> draft, DrawNeeds? needs, IGpuBackendRenderPipeline? backend)
        : base(device, label, draft.Stages, draft.Layout, backend) => DrawNeeds = needs;

    /// <summary>What it needs of a pass, and of the buffers there. This is null only if it is invalid.</summary>
    internal DrawNeeds? DrawNeeds { get; }

    private protected override string Kind => KindName;

    /// <summary>Creates a pipeline. If that cannot be, the device has an error, and the pipeline is invalid.</summary>
    internal static GpuRenderPipeline Create(GpuDevice device, GpuRenderPipelineDescriptor descriptor)
    {
        RequireFeatures(device, descriptor);
        PipelineDraft<RenderPipelinePlan> draft = Prepare(device, descriptor, out DrawNeeds? needs);
        return new GpuRenderPipeline(device, descriptor.Label, draft, needs, device.Create(KindName, descriptor.Label, draft.Failure, draft, Make));
    }

    /// <summary>Creates a pipeline without making the page wait for the compiler. If that cannot be, the task fails.</summary>
    internal static Task<GpuRenderPipeline> CreateAsync(GpuDevice device, GpuRenderPipelineDescriptor descriptor)
    {
        try
        {
            RequireFeatures(device, descriptor);
        }
        catch (ArgumentException exception)
        {
            return device.Results.Fail<GpuRenderPipeline>(exception);
        }

        PipelineDraft<RenderPipelinePlan> draft = Prepare(device, descriptor, out DrawNeeds? needs);
        string label = descriptor.Label;
        return device.CreatePipelineAsync<PipelineDraft<RenderPipelinePlan>, IGpuBackendRenderPipeline, GpuRenderPipeline>(
            KindName, label, draft.Failure, draft, Make, backend => new GpuRenderPipeline(device, label, draft, needs, backend));
    }

    /// <summary>Throws if a descriptor uses something that there is not without a feature of the device. Everything else that is wrong with it becomes an error of the device.</summary>
    private static void RequireFeatures(GpuDevice device, GpuRenderPipelineDescriptor descriptor)
    {
        foreach (GpuColorTargetState target in (descriptor.Fragment?.Targets ?? []).OfType<GpuColorTargetState>())
        {
            device.RequireFormat(target.Format);
            if (UsesSecondColor(target.Blend) && !device.Features.Has(GpuFeatures.DualSourceBlending))
                throw new ArgumentException($"There is no second color to blend with{Capabilities.Without(GpuFeatures.DualSourceBlending)}.", nameof(descriptor));
        }

        if (descriptor.DepthStencil is { Format: var format })
            device.RequireFormat(format);
    }

    /// <summary>Checks a descriptor, and makes a plan out of it.</summary>
    /// <param name="needs">What a draw with the pipeline will need. This comes now as well, because the application can change its lists. Null if something is wrong.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createrenderpipeline</remarks>
    private static PipelineDraft<RenderPipelinePlan> Prepare(GpuDevice device, GpuRenderPipelineDescriptor descriptor, out DrawNeeds? needs)
    {
        needs = null;
        PipelineDraft<RenderPipelinePlan> draft = Begin(device, descriptor);
        if (draft.Failure is not null)
            return draft;
        if (FindProblems(device, descriptor, draft).FirstOrDefault() is { } problem)
            return draft with { Failure = CreationFailure.Mistake(problem) };

        needs = DrawNeeds.Of(descriptor);
        return draft with { MakePlan = BeginPlan(descriptor, (IGpuBackendPipelineLayout)draft.Layout!.Entry!.Resource) };
    }

    /// <summary>Finds the shaders and the layout.</summary>
    internal static PipelineDraft<RenderPipelinePlan> Begin(GpuDevice device, GpuRenderPipelineDescriptor descriptor) =>
        Begin<RenderPipelinePlan>(device, descriptor, (GpuShaderStage.Vertex, descriptor.Vertex), (GpuShaderStage.Fragment, descriptor.Fragment));

    private static Created<IGpuBackendRenderPipeline> Make(IGpuBackendDevice backend, PipelineDraft<RenderPipelinePlan> draft, string label) =>
        draft.Finish(out string? problem) is { } plan ? backend.CreateRenderPipeline(plan, label) : CreationFailure.Mistake(problem!);

    /// <summary>Puts in what a descriptor leaves out. Lists are copied now, because the application can change its own before there are shaders.</summary>
    private static Func<IrModule[], RenderPipelinePlan> BeginPlan(GpuRenderPipelineDescriptor descriptor, IGpuBackendPipelineLayout layout)
    {
        GpuVertexBufferLayout?[] buffers = [.. descriptor.Vertex.Buffers.Take(CountUsed(descriptor.Vertex.Buffers)).Select(static buffer => buffer is null ? null : buffer with { Attributes = [.. buffer.Attributes] })];
        GpuColorTargetState?[] targets = descriptor.Fragment is { Targets: var all } ? [.. all.Take(CountUsed(all))] : [];
        (GpuPrimitiveState primitive, GpuMultisampleState multisample) = (descriptor.Primitive, descriptor.Multisample);
        DepthStencilPlan? depthStencil = descriptor.DepthStencil is not { } state
            ? null
            : new DepthStencilPlan(
                state.Format,
                state.DepthWriteEnabled ?? false,
                state.DepthCompare ?? GpuCompareFunction.Always,
                state.StencilFront,
                state.StencilBack,
                state.StencilReadMask,
                state.StencilWriteMask,
                state.DepthBias,
                state.DepthBiasSlopeScale,
                state.DepthBiasClamp);
        return shaders => new RenderPipelinePlan(layout, shaders[0], shaders.ElementAtOrDefault(1), buffers, primitive, depthStencil, multisample, targets);
    }

    /// <summary>How long a list is without the empty places at its end.</summary>
    private static int CountUsed<T>(IReadOnlyList<T?> list)
        where T : class
    {
        int count = list.Count;
        while (count > 0 && list[count - 1] is null)
            count--;
        return count;
    }
}
