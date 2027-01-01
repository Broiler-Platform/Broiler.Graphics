using System;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a compute pass.</summary>
public sealed class GpuComputePassDescriptor : GpuObjectDescriptor
{
    /// <summary>Where to write the times at which the pass begins and ends. Null if nobody wants to know them.</summary>
    public GpuPassTimestampWrites? TimestampWrites { get; init; }
}

/// <summary>Takes the commands of a compute pass, which has shaders compute something.</summary>
/// <remarks>Each dispatch sees what those before it have written, those in the same pass included.</remarks>
public sealed class GpuComputePassEncoder : GpuBindingEncoder
{
    private readonly GpuCommandEncoder _encoder;
    private GpuPassTimestampWrites? _timestampWrites;

    internal GpuComputePassEncoder(GpuCommandEncoder encoder, string label)
        : base(encoder.Device, label) => _encoder = encoder;

    private protected override string Kind => "compute pass";

    private protected override CommandStream? Stream => IsValid ? _encoder.GetStream(this) : null;

    /// <summary>Only a dispatch uses something, and that is what its own pipeline takes.</summary>
    private protected override bool UsesAllThatIsSet => false;

    /// <summary>Sets the pipeline for the dispatches that follow.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucomputepassencoder-setpipeline</remarks>
    public void SetPipeline(GpuComputePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (Accept(pipeline.FindProblem(Device)) is not null)
            Pipeline = pipeline;
    }

    /// <summary>Runs the shader of the pipeline. These are numbers of workgroups, and the shader says how many invocations each of these has.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucomputepassencoder-dispatchworkgroups</remarks>
    public void DispatchWorkgroups(uint workgroupCountX, uint workgroupCountY = 1, uint workgroupCountZ = 1)
    {
        string? problem = Stream is { } open ? FindProblem(open, null) ?? FindCountProblem(workgroupCountX, workgroupCountY, workgroupCountZ) : null;
        if (Accept(problem) is not { } stream || workgroupCountX == 0 || workgroupCountY == 0 || workgroupCountZ == 0)
            return;

        RecordBindings(stream);
        stream.Scope.Announce(stream);
        stream.DispatchWorkgroups(workgroupCountX, workgroupCountY, workgroupCountZ);
    }

    /// <summary>Runs the shader of the pipeline, and takes the three numbers of workgroups from a buffer.</summary>
    /// <param name="indirectBuffer">Needs <see cref="GpuBufferUsage.Indirect"/>.</param>
    /// <param name="indirectOffset">Where the numbers begin, in bytes. This has to be a multiple of 4. Each of them has 32 bits. If one is beyond the limit of the device, nothing happens.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucomputepassencoder-dispatchworkgroupsindirect</remarks>
    public void DispatchWorkgroupsIndirect(GpuBuffer indirectBuffer, ulong indirectOffset)
    {
        ArgumentNullException.ThrowIfNull(indirectBuffer);
        string? problem = Stream is { } open ? FindIndirectProblem(indirectBuffer, indirectOffset, size: 12) ?? FindProblem(open, indirectBuffer) : null;
        if (Accept(problem) is not { } stream)
            return;

        RecordBindings(stream);
        stream.Scope.Announce(stream);
        stream.DispatchWorkgroupsIndirect(indirectBuffer, indirectOffset);
    }

    /// <summary>Ends the pass. After that, it takes no commands any more, and the command encoder does again.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucomputepassencoder-end</remarks>
    public void End()
    {
        if (!_encoder.CanEnd(this))
            return;

        string? problem = FindEndProblem();
        if (problem is null && Stream is { } stream)
        {
            stream.EndComputePass();
            _timestampWrites?.Record(stream, isEnd: true);
        }

        IsFinished = true;
        ResetBindings();
        _timestampWrites = null;
        _encoder.EndPass(problem);
    }

    /// <summary>Begins the pass, which is open now.</summary>
    internal void Begin(GpuComputePassDescriptor descriptor)
    {
        if (descriptor.TimestampWrites?.FindProblems(Device).FirstOrDefault() is { } problem)
            Invalidate($"The {this} cannot begin. {problem}");
        if (Stream is not { } stream)
            return;

        _timestampWrites = descriptor.TimestampWrites;
        _timestampWrites?.Record(stream, isEnd: false);
        stream.BeginComputePass(Label);
    }

    /// <summary>The command encoder takes care of the commands.</summary>
    private protected override void DropStream()
    {
    }

    /// <summary>What keeps a dispatch from working with what is set. Null if nothing does, and then the stream knows all that it uses.</summary>
    private string? FindProblem(CommandStream stream, GpuBuffer? indirectBuffer)
    {
        if (FindBindingProblem() is { } problem)
            return problem;

        stream.Scope.Clear();
        AddGroupsTo(stream.Scope);
        if (indirectBuffer is not null)
            stream.Scope.Add(indirectBuffer, ResourceUses.Indirect);
        return stream.Scope.Resolve("dispatch");
    }

    /// <summary>What is wrong with the number of workgroups. Null if nothing is.</summary>
    private string? FindCountProblem(uint countX, uint countY, uint countZ)
    {
        uint most = Device.Limits.MaxComputeWorkgroupsPerDimension;
        if (countX > most || countY > most || countZ > most)
            return $"There are {countX} x {countY} x {countZ} workgroups, and {GpuSupportedLimits.NameOf(GpuLimit.MaxComputeWorkgroupsPerDimension)} is {most}.";

        var pipeline = (GpuComputePipeline)Pipeline!;
        UInt128 workgroups = (UInt128)countX * countY * countZ, invocations = workgroups * pipeline.WorkgroupInvocations;
        return pipeline.CountsWorkgroups && workgroups > uint.MaxValue ? $"The shader asks for 'workgroup_index', and 32 bits are not enough to count {workgroups} workgroups."
            : pipeline.CountsInvocations && invocations > uint.MaxValue ? $"The shader asks for 'global_invocation_index', and 32 bits are not enough to count {invocations} invocations."
            : null;
    }
}
