using System;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A kind of object for tests: made from any others, and with anything of the backend behind it.</summary>
internal sealed class Thing : GpuResource
{
    private Thing(GpuDevice device, string label, IDisposable? backend, long bytes)
        : base(device, label, backend, bytes)
    {
    }

    private protected override string Kind => "thing";

    /// <summary>Makes one with a buffer behind it.</summary>
    public static Thing Make(GpuDevice device, string label = "", long bytes = 0, params GpuObject[] parts) =>
        Make(device, label, new BufferPlan(4, GpuBufferUsage.CopyDst), static (backend, plan, label) => backend.CreateBuffer(plan, label), bytes, parts);

    /// <summary>Makes one as the kinds of WebGPU are to be made: the first part that does not fit decides that it is invalid.</summary>
    public static Thing Make<TPlan, T>(
        GpuDevice device, string label, TPlan plan, Func<IGpuBackendDevice, TPlan, string, Created<T>> create, long bytes = 0, params GpuObject[] parts)
        where T : class, IDisposable
    {
        string? problem = parts.Select(part => part.FindProblem(device)).FirstOrDefault(static problem => problem is not null);
        return new Thing(device, label, device.Create("thing", label, problem, plan, create), bytes);
    }

    public void Destroy() => DestroyResource();
}
