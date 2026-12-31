using System;
using System.Runtime.InteropServices;
using Broiler.Graphics.WebGpu.Null;

namespace Broiler.Graphics.WebGpu.Demo;

/// <summary>An application that uses WebGPU from C#. CI publishes it with NativeAOT.</summary>
/// <remarks>There is no backend for a GPU yet. So this runs on the null adapter, which has memory and can copy, but computes nothing.</remarks>
internal static class Program
{
    private static int Main()
    {
        var loop = new GpuEventLoop();
        using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [new NullBackend()], Host = loop, Log = Console.Error.WriteLine });
        return loop.Run(async () =>
        {
            if (await instance.RequestAdapterAsync() is not { } adapter)
            {
                Console.WriteLine("There is no adapter.");
                return 1;
            }

            // Numbers go into memory of the GPU, and come back from there.
            GpuDevice device = await adapter.RequestDeviceAsync();
            GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Size = 16, Usage = GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst, MappedAtCreation = true });
            ((ReadOnlySpan<int>)[1, 1, 2, 3]).CopyTo(MemoryMarshal.Cast<byte, int>(buffer.GetMappedRange().Span));
            buffer.Unmap();
            await buffer.MapAsync(GpuMapMode.Read);
            Console.WriteLine($"The buffer has {string.Join(", ", MemoryMarshal.Cast<byte, int>(buffer.GetMappedRange().Span).ToArray())}.");
            return 0;
        });
    }
}
