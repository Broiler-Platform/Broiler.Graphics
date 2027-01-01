using System;
using System.Linq;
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

            GpuDevice device = await adapter.RequestDeviceAsync();
            Console.WriteLine($"Numbers that the GPU has copied: {string.Join(", ", await Samples.CopyNumbersAsync(device, [1, 1, 2, 3, 5, 8]))}");
            Console.WriteLine($"Sums of what it has copied from the same place: {string.Join(", ", await Samples.AddNumbersAsync(device, [1, 1, 2, 3], [5, 8, 13, 21]))}");
            Console.WriteLine("A picture with a smaller one in each corner:");
            uint[] picture = await Samples.TilePictureAsync(device, [1, 2, 3, 4], new(2, 2), new(7, 5));
            foreach (uint[] row in picture.Chunk(7))
                Console.WriteLine($"  {string.Concat(row.Select(static texel => texel == 0 ? "." : $"{texel}"))}");

            string? problem = await Samples.CreateEverythingAsync(device) ?? await Samples.ComputeAndDrawAsync(device);
            Console.WriteLine(problem ?? "Every object can be created, and nothing is wrong with passes that compute and draw.");
            return problem is null ? 0 : 1;
        });
    }
}
