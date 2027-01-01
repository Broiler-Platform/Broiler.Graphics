using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The way to a device, and other steps that many tests have in common.</summary>
internal static class Setup
{
    /// <summary>The event loop of all tests that do not bring one of their own.</summary>
    public static GpuEventLoop Loop { get; } = new();

    /// <summary>A shader that does nothing, for plans that a test makes by itself.</summary>
    public static IrModule ComputeCode { get; } = IrModule.Read("compute @main workgroup 1, 1, 1\nfn @main() {\n  return\n}\n");

    /// <summary>One that has all vertices in the same place.</summary>
    public static IrModule VertexCode { get; } = IrModule.Read("vertex @main\noutput : vec4<f32> builtin position\nfn @main() {\n  return zero<vec4<f32>>\n}\n");

    public static GpuInstance Open(params IGpuBackend[] backends) => new(new GpuInstanceOptions { Backends = backends, Host = Loop });

    /// <summary>One whose host does what the test tells it, on a clock that stands still unless the test turns it.</summary>
    public static GpuInstance Open(ManualHost host, TimeProvider? clock = null, FakeBackend? backend = null, Action<string>? log = null) =>
        new(new GpuInstanceOptions { Backends = [backend ?? new FakeBackend()], Host = host, Clock = clock ?? new ManualClock(), Log = log });

    public static GpuDevice RunDevice(ManualHost host, GpuInstance instance)
    {
        Task<GpuAdapter?> adapter = instance.RequestAdapterAsync();
        host.Run();
        return RunDevice(host, adapter.Result!);
    }

    public static GpuDevice RunDevice(ManualHost host, GpuAdapter adapter, GpuDeviceDescriptor? descriptor = null)
    {
        Task<GpuDevice> device = adapter.RequestDeviceAsync(descriptor);
        host.Run();
        return device.Result;
    }

    /// <param name="features">What the device has beyond the features that every device has.</param>
    /// <param name="limits">How far it goes. Without this, it has the defaults.</param>
    public static (GpuInstance Instance, GpuDevice Device, FakeDevice Backend) OpenDevice(GpuFeatures features = GpuFeatures.None, GpuSupportedLimits? limits = null)
    {
        limits ??= new GpuSupportedLimits();
        var backend = new FakeBackend { Features = Capabilities.WithRequired(features | GpuFeatures.TextureCompressionBc), Limits = limits };
        GpuInstance instance = Open(backend);
        GpuDevice device = Device(Request(instance), new GpuDeviceDescriptor { RequiredFeatures = features, RequiredLimits = limits });
        return (instance, device, backend.Devices[0]);
    }

    public static GpuAdapter? Request(GpuInstance instance, GpuRequestAdapterOptions? options = null) =>
        Loop.Run(() => instance.RequestAdapterAsync(options));

    public static GpuDevice Device(GpuAdapter? adapter, GpuDeviceDescriptor? descriptor = null) => Loop.Run(() =>
    {
        Task<GpuDevice> device = adapter!.RequestDeviceAsync(descriptor);
        Check.True(!device.IsCompleted, "The answer comes later, whatever it is.");
        return device;
    });

    /// <summary>Has the GPU work with these.</summary>
    /// <returns>The number of the submission.</returns>
    public static ulong Submit(GpuDevice device, params Thing[] things)
    {
        CommandStream stream = device.Resources!.Streams.Rent();
        foreach (Thing thing in things)
            stream.ClearBuffer(thing, 0, 4);
        return SubmitAsIs(device, stream);
    }

    /// <summary>Hands streams to the backend. The queue neither looks at them, nor has anything cleared for them.</summary>
    /// <returns>The number of the submission.</returns>
    public static ulong SubmitAsIs(GpuDevice device, params ReadOnlySpan<CommandStream> streams) => device.Resources!.Submit(streams);

    /// <summary>Whether the queue would take commands that use a buffer.</summary>
    public static bool IsAvailable(GpuBuffer buffer) => (buffer.FindProblem(buffer.Device) ?? buffer.FindUseProblem()) is null;

    /// <summary>What goes wrong when something is done, in the words of the device. Null if nothing does.</summary>
    public static string? ErrorOf(GpuDevice device, Action action, GpuErrorFilter filter = GpuErrorFilter.Validation)
    {
        device.PushErrorScope(filter);
        action();
        return Loop.Run(device.PopErrorScopeAsync)?.Message;
    }

    public static void CollectGarbage()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    /// <summary>Waits for something that another thread does.</summary>
    public static void WaitUntil(Func<bool> isSo, string expectation)
    {
        long start = Stopwatch.GetTimestamp();
        while (!isSo())
        {
            Check.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20), expectation);
            Thread.Sleep(1);
        }
    }

    /// <summary>Whether a backend got everything back, and was treated as promised.</summary>
    public static void AssertClean(FakeDevice backend)
    {
        Check.Equal("", string.Join(' ', backend.Complaints.Distinct()), "Complaints of the backend");
        Check.Equal((0, true), (backend.Alive, backend.IsDisposed), "Things left with the backend, and whether the device has gone back");
    }
}
