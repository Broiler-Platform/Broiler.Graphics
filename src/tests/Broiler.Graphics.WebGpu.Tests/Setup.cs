using System;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The way to a device, and other steps that many tests have in common.</summary>
internal static class Setup
{
    public static GpuInstance Open(params FakeBackend[] backends) => new(new GpuInstanceOptions { Backends = backends });

    public static (GpuInstance Instance, GpuDevice Device, FakeDevice Backend) OpenDevice()
    {
        var backend = new FakeBackend();
        GpuInstance instance = Open(backend);
        GpuDevice device = Device(Request(instance));
        return (instance, device, backend.Devices[0]);
    }

    public static GpuAdapter? Request(GpuInstance instance, GpuRequestAdapterOptions? options = null) =>
        instance.RequestAdapterAsync(options).GetAwaiter().GetResult();

    public static GpuDevice Device(GpuAdapter? adapter, GpuDeviceDescriptor? descriptor = null) =>
        adapter!.RequestDeviceAsync(descriptor).GetAwaiter().GetResult();

    /// <summary>Has the GPU work with these.</summary>
    /// <returns>The number of the submission.</returns>
    public static ulong Submit(GpuDevice device, params Thing[] things)
    {
        CommandStream stream = device.Resources!.Streams.Rent();
        foreach (Thing thing in things)
            stream.ClearBuffer(thing, 0, 4);
        return device.Queue.Submit(stream);
    }

    public static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>Whether a backend got everything back, and was treated as promised.</summary>
    public static void AssertClean(FakeDevice backend)
    {
        Check.Equal("", string.Join(' ', backend.Complaints.Distinct()), "Complaints of the backend");
        Check.Equal((0, true), (backend.Alive, backend.IsDisposed), "Things left with the backend, and whether the device has gone back");
    }
}
