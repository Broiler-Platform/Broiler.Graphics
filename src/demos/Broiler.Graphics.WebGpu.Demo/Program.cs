using System;
using System.Threading.Tasks;

namespace Broiler.Graphics.WebGpu.Demo;

/// <summary>An application that uses WebGPU from C#. CI publishes it with NativeAOT.</summary>
internal static class Program
{
    private static async Task Main()
    {
        using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [] });
        GpuAdapter? adapter = await instance.RequestAdapterAsync();
        Console.WriteLine(adapter is null ? "There is no adapter, because there is no backend yet." : "There is an adapter.");
    }
}
