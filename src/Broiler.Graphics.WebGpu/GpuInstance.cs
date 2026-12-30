using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>What a host decides about WebGPU.</summary>
public sealed class GpuInstanceOptions
{
    /// <summary>The backends to look for adapters in, the preferred one first.</summary>
    public required IReadOnlyList<IGpuBackend> Backends { get; init; }
}

/// <summary>What kind of adapter to look for.</summary>
public sealed class GpuRequestAdapterOptions
{
    /// <summary>Whether only a fallback adapter will do: one that is slower than a GPU, and behaves the same everywhere.</summary>
    public bool ForceFallbackAdapter { get; init; }
}

/// <summary>Where WebGPU begins. A page has one, and so has any other application.</summary>
/// <remarks>
/// <para>An instance and everything that comes from it belong to one thread. That is the thread of the page, if there is a page.</para>
/// <para>Whoever makes an instance disposes it, for example when a page is left. That ends all of its devices.</para>
/// </remarks>
public sealed class GpuInstance : IDisposable
{
    private readonly IGpuBackend[] _backends;
    private readonly List<DeviceResources> _devices = [];
    private bool _isDisposed;

    /// <summary>Begins with the backends of a host. Nothing is loaded before an adapter is requested.</summary>
    public GpuInstance(GpuInstanceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _backends = [.. options.Backends];
    }

    /// <summary>Looks for an adapter. Every request answers with a new one, because each gives a single device.</summary>
    /// <returns>The adapter, or null if there is none of that kind.</returns>
    public Task<GpuAdapter?> RequestAdapterAsync(GpuRequestAdapterOptions? options = null)
    {
        Sweep();
        bool needsFallback = options is { ForceFallbackAdapter: true };
        IGpuBackendAdapter? adapter = _isDisposed
            ? null
            : _backends.SelectMany(static backend => backend.FindAdapters()).FirstOrDefault(adapter => adapter.IsFallback || !needsFallback);
        return Task.FromResult(adapter is null ? null : new GpuAdapter(this, adapter));
    }

    /// <summary>Ends every device, waits for their GPUs to finish, and gives everything back.</summary>
    public void Dispose()
    {
        _isDisposed = true;
        foreach (DeviceResources device in _devices)
            device.CloseAndWait();
        _devices.Clear();
    }

    /// <summary>Opens a device and takes it into the books. Null if the adapter gives none.</summary>
    internal DeviceResources? OpenDevice(IGpuBackendAdapter adapter)
    {
        Sweep();
        if (_isDisposed || adapter.CreateDevice() is not { } device)
            return null;

        var resources = new DeviceResources(device);
        _devices.Add(resources);
        return resources;
    }

    /// <summary>Gives back what was dropped or destroyed, as far as the GPUs have finished with it.</summary>
    internal void Sweep() => _devices.RemoveAll(static device => device.Sweep());
}
