using System;

namespace Broiler.Graphics.WebGpu.Demo;

/// <summary>An application that uses WebGPU from C#. CI publishes it with NativeAOT.</summary>
internal static class Program
{
    private static void Main()
    {
        var loop = new GpuEventLoop();
        using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [], Host = loop, Log = Console.Error.WriteLine });
        loop.Run(async () =>
        {
            GpuAdapter? adapter = await instance.RequestAdapterAsync();
            Console.WriteLine(adapter is null ? "There is no adapter, because there is no backend yet." : "There is an adapter.");
        });
    }
}
