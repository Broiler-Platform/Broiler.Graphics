using System;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>A GPU that a device can be requested from, once.</summary>
public sealed class GpuAdapter
{
    private readonly GpuInstance _instance;
    private readonly IGpuBackendAdapter _backend;
    private State _state;

    internal GpuAdapter(GpuInstance instance, IGpuBackendAdapter backend)
    {
        _instance = instance;
        _backend = backend;
        Features = backend.Features | GpuFeatures.CoreFeaturesAndLimits;
        Limits = backend.Limits.WithEqualStages();
        Info = new GpuAdapterInfo { IsFallbackAdapter = backend.IsFallback };
    }

    private enum State
    {
        /// <summary>It can give a device.</summary>
        Valid,

        /// <summary>It has given one.</summary>
        Consumed,

        /// <summary>It could not give one, and never will.</summary>
        Expired,
    }

    /// <summary>The features that its device can have.</summary>
    public GpuFeatures Features { get; }

    /// <summary>The best limits that its device can have.</summary>
    public GpuSupportedLimits Limits { get; }

    /// <summary>What it tells about itself.</summary>
    public GpuAdapterInfo Info { get; }

    /// <summary>Requests the device of this adapter.</summary>
    /// <returns>The device. If the adapter cannot give one any more, a device that is lost already.</returns>
    /// <exception cref="ArgumentException">The adapter lacks a feature that is required.</exception>
    /// <exception cref="InvalidOperationException">A limit that is required goes beyond the adapter, or the adapter has given its device before.</exception>
    public Task<GpuDevice> RequestDeviceAsync(GpuDeviceDescriptor? descriptor = null)
    {
        descriptor ??= new GpuDeviceDescriptor();

        // The specification has a TypeError for the first and an OperationError for the others.
        GpuFeatures missing = descriptor.RequiredFeatures & ~Features;
        if (missing != GpuFeatures.None)
            return _instance.Results.Fail<GpuDevice>(new ArgumentException($"This adapter lacks a feature that is required: {Capabilities.NamesOf(missing)}."));
        if (_state == State.Consumed)
            return _instance.Results.Fail<GpuDevice>(new InvalidOperationException("This adapter has given its device already. For another device, request another adapter."));
        if (Enum.GetValues<GpuLimit>().Select(limit => FindProblem(limit, descriptor.RequiredLimits[limit])).FirstOrDefault(static problem => problem is not null) is { } problem)
            return _instance.Results.Fail<GpuDevice>(new InvalidOperationException(problem));

        var plan = new DevicePlan(
            Capabilities.WithRequired(descriptor.RequiredFeatures | GpuFeatures.CoreFeaturesAndLimits),
            descriptor.RequiredLimits.ForDevice());
        DeviceResources? resources = _state == State.Valid ? _instance.OpenDevice(_backend, plan, descriptor.Label) : null;
        _state = resources is null ? State.Expired : State.Consumed;
        return _instance.Results.Return(new GpuDevice(_instance, resources, descriptor, plan, Info));
    }

    /// <summary>What keeps this adapter from giving a device with a limit, or null if nothing does.</summary>
    private string? FindProblem(GpuLimit limit, ulong value)
    {
        if (GpuSupportedLimits.IsAlignment(limit) && (!ulong.IsPow2(value) || value > uint.MaxValue))
            return $"{GpuSupportedLimits.NameOf(limit)} has to be a power of 2 that fits into 32 bits, and {value} is required.";
        return GpuSupportedLimits.IsBetter(limit, value, Limits[limit])
            ? $"{GpuSupportedLimits.NameOf(limit)} is {Limits[limit]} at best on this adapter, and {value} is required."
            : null;
    }
}
