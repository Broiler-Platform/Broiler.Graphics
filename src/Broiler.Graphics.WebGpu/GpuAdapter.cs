using System;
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

    /// <summary>Requests the device of this adapter.</summary>
    /// <returns>The device. If the adapter cannot give one any more, a device that is lost already.</returns>
    /// <exception cref="InvalidOperationException">The adapter has given its device before.</exception>
    public Task<GpuDevice> RequestDeviceAsync(GpuDeviceDescriptor? descriptor = null)
    {
        if (_state == State.Consumed)
            return Task.FromException<GpuDevice>(new InvalidOperationException("This adapter has given its device already. For another device, request another adapter."));

        DeviceResources? resources = _state == State.Valid ? _instance.OpenDevice(_backend) : null;
        _state = resources is null ? State.Expired : State.Consumed;
        return Task.FromResult(new GpuDevice(resources, descriptor ?? new GpuDeviceDescriptor()));
    }
}
