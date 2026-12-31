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

    /// <summary>The event loop of the application. All results come through it.</summary>
    public required IGpuHost Host { get; init; }

    /// <summary>
    /// Takes notes for whoever develops the host, for example why an adapter is not offered, how a device was lost, or which errors nobody
    /// has handled. They may say something about the machine, so they are not for pages.
    /// </summary>
    /// <remarks>This is called in the middle of other things, so it uses nothing of the instance.</remarks>
    public Action<string>? Log { get; init; }

    /// <summary>A clock that tests can turn.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;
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
/// <para>What takes a while is a <see cref="Task"/>. It never finishes before the call returns, even if the result is known by then. It
/// finishes on the same thread, while the host runs what it was given, and whoever awaits it goes on right there. There is one exception:
/// <see cref="GpuBuffer.MapAsync"/> refuses a buffer at once that is mapped already.</para>
/// <para>Whoever makes an instance disposes it, for example when a page is left. That ends all of its devices, and cancels the results
/// that have not come yet.</para>
/// </remarks>
public sealed class GpuInstance : IDisposable
{
    private readonly IGpuBackend[] _backends;
    private readonly Action<string>? _log;
    private readonly TimeProvider _clock;
    private readonly List<DeviceResources> _devices = [];
    private bool _isDisposed;

    /// <summary>Begins with the backends of a host. Nothing is loaded before an adapter is requested.</summary>
    public GpuInstance(GpuInstanceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _backends = [.. options.Backends];
        _log = options.Log;
        _clock = options.Clock;
        Results = new ResultQueue(options.Host, () => _devices.RemoveAll(static device => device.Look()));
    }

    /// <summary>The way back to the thread of the page.</summary>
    internal ResultQueue Results { get; }

    /// <summary>Looks for an adapter. Every request answers with a new one, because each gives a single device.</summary>
    /// <returns>The adapter, or null if there is none of that kind.</returns>
    public Task<GpuAdapter?> RequestAdapterAsync(GpuRequestAdapterOptions? options = null)
    {
        Sweep();
        bool needsFallback = options is { ForceFallbackAdapter: true };
        IGpuBackendAdapter? adapter = _isDisposed
            ? null
            : _backends.SelectMany(static backend => backend.FindAdapters())
                .FirstOrDefault(adapter => (adapter.IsFallback || !needsFallback) && KeepsGuarantees(adapter));
        return Results.Return(adapter is null ? null : new GpuAdapter(this, adapter));
    }

    /// <summary>
    /// Ends every device, waits for their GPUs to finish, and gives everything back. After that, neither the host nor the log is called again.
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        Results.Close();
        GpuDevice?[] owners = [.. _devices.Select(static device => device.Owner)];
        foreach (DeviceResources device in _devices)
            device.CloseAndWait();
        _devices.Clear();

        // This runs code of the application, so everything else is done by now.
        Results.Cancel();
        foreach (GpuDevice? owner in owners)
            owner?.CancelLost();
    }

    /// <summary>Takes a note for whoever develops the host.</summary>
    internal void Log(string note)
    {
        if (!_isDisposed)
            _log?.Invoke(note);
    }

    /// <summary>Opens a device and takes it into the books. Null if the adapter gives none.</summary>
    internal DeviceResources? OpenDevice(IGpuBackendAdapter adapter, DevicePlan plan, string label)
    {
        Sweep();
        if (_isDisposed || adapter.CreateDevice(plan, label) is not { } device)
            return null;

        var resources = new DeviceResources(device, Results, _clock);
        _devices.Add(resources);
        return resources;
    }

    /// <summary>Gives back what was dropped or destroyed, as far as the GPUs have finished with it.</summary>
    internal void Sweep() => _devices.RemoveAll(static device => device.Sweep());

    /// <summary>Whether an adapter is what the specification lets pages rely on. If not, the log says why.</summary>
    private bool KeepsGuarantees(IGpuBackendAdapter adapter)
    {
        string[] broken = [.. Capabilities.FindBrokenGuarantees(adapter.Features, adapter.Limits)];
        if (broken.Length > 0)
            Log($"The adapter {adapter.Name} is not offered. {string.Join(' ', broken)}");
        return broken.Length == 0;
    }
}
