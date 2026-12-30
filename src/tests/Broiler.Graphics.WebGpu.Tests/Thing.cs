using System.Linq;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A kind of object for tests: made from any others, and with something of the backend behind it.</summary>
internal sealed class Thing : GpuResource
{
    private Thing(GpuDevice device, string label, FakeDevice.Resource? backend, long bytes, string? problem)
        : base(device, label, backend, bytes)
    {
        Backend = backend;
        Problem = problem;
    }

    /// <summary>What is behind it, as the backend knows it.</summary>
    public FakeDevice.Resource? Backend { get; }

    /// <summary>Why it could not be made.</summary>
    public string? Problem { get; }

    private protected override string Kind => "thing";

    /// <summary>Makes one as the kinds of WebGPU are to be made: the first part that does not fit decides that it is invalid.</summary>
    public static Thing Make(GpuDevice device, FakeDevice backend, string label = "", long bytes = 0, params GpuObject[] parts)
    {
        string? problem = parts.Select(part => part.FindProblem(device)).FirstOrDefault(static problem => problem is not null)
            ?? device.FindProblem(device);
        return new Thing(device, label, problem is null ? backend.Create(label) : null, bytes, problem);
    }

    public void Destroy() => DestroyResource();
}
