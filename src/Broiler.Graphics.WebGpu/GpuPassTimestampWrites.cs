using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Where a pass writes the times at which the GPU begins with it, and has finished it. They are in nanoseconds, and only the difference of two of them means anything.</summary>
/// <remarks>The specification has a name of its own for this for each kind of pass, but they are the same.</remarks>
public sealed record GpuPassTimestampWrites
{
    /// <summary>Has to be for <see cref="GpuQueryType.Timestamp"/>.</summary>
    public required GpuQuerySet QuerySet { get; init; }

    /// <summary>Which query gets the time at which the pass begins. Null if none does.</summary>
    public uint? BeginningOfPassWriteIndex { get; init; }

    /// <summary>Which query gets the time at which the pass ends. Null if none does.</summary>
    public uint? EndOfPassWriteIndex { get; init; }

    /// <summary>All that is wrong with it. That the device lacks the feature is not among this, because then it has no such query set either.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validate-timestampwrites</remarks>
    internal IEnumerable<string> FindProblems(GpuDevice device)
    {
        if (QuerySet.FindProblem(device) is { } problem)
            yield return problem;
        if (QuerySet.Type != GpuQueryType.Timestamp)
            yield return $"Times need a query set for {GpuQueryType.Timestamp}, and the {QuerySet} is for {QuerySet.Type}.";
        if (BeginningOfPassWriteIndex is null && EndOfPassWriteIndex is null)
            yield return $"{nameof(GpuRenderPassDescriptor.TimestampWrites)} has neither {nameof(BeginningOfPassWriteIndex)} nor {nameof(EndOfPassWriteIndex)}.";
        else if (BeginningOfPassWriteIndex == EndOfPassWriteIndex)
            yield return $"Both times are to go into query {EndOfPassWriteIndex} of the {QuerySet}.";
        foreach (uint? index in (uint?[])[BeginningOfPassWriteIndex, EndOfPassWriteIndex])
        {
            if (index >= QuerySet.Count)
                yield return $"There is no query {index} in the {QuerySet}, which has {QuerySet.Count}.";
        }
    }

    /// <summary>Has one of the times written, if somebody wants it.</summary>
    internal void Record(CommandStream stream, bool isEnd)
    {
        if ((isEnd ? EndOfPassWriteIndex : BeginningOfPassWriteIndex) is { } index)
            stream.WriteTimestamp(QuerySet, index);
    }
}
