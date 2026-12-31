using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Null;

/// <summary>A backend without a GPU. It creates everything and carries out copies and clears, but it ignores draws and dispatches.</summary>
/// <remarks>This is for tests and samples, and is never published.</remarks>
public sealed class NullBackend : IGpuBackend
{
    private readonly List<NullDevice> _devices = [];

    /// <summary>
    /// Whether every submission finishes as soon as it is made. If not, it waits until somebody calls <see cref="NullDevice.Finish"/>. So a
    /// test is in control of time.
    /// </summary>
    public bool FinishesAtOnce { get; init; } = true;

    /// <summary>The optional features of its adapter. Without this, it has all of them.</summary>
    public GpuFeatures Features { get; init; } = Enum.GetValues<GpuFeatures>().Aggregate(static (all, feature) => all | feature);

    /// <summary>How far its adapter goes. Without this, that is as far as every adapter does.</summary>
    public GpuSupportedLimits Limits { get; init; } = new();

    /// <summary>The devices that are open, in the order in which they were opened.</summary>
    public IReadOnlyList<NullDevice> Devices => _devices;

    public IReadOnlyList<IGpuBackendAdapter> FindAdapters() => [new Adapter(this)];

    private sealed class Adapter(NullBackend backend) : IGpuBackendAdapter
    {
        public string Name => "Null";

        /// <summary>Whoever asks for a fallback adapter wants to see something in the end, and here is nothing to see.</summary>
        public bool IsFallback => false;

        public GpuFeatures Features => backend.Features;

        public GpuSupportedLimits Limits => backend.Limits;

        public IGpuBackendDevice CreateDevice(DevicePlan plan, string label)
        {
            var device = new NullDevice(backend.FinishesAtOnce, backend._devices);
            backend._devices.Add(device);
            return device;
        }
    }
}
