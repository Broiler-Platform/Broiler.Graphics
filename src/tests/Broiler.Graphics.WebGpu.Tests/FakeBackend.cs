using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A backend whose GPU finishes work when a test says so.</summary>
/// <param name="adapters">How many adapters it finds.</param>
internal sealed class FakeBackend(int adapters = 1, bool isFallback = false) : IGpuBackend
{
    /// <summary>The devices it has opened, in this order.</summary>
    public List<FakeDevice> Devices { get; } = [];

    /// <summary>Whether its adapters have gone, so that none gives a device any more.</summary>
    public bool IsUnplugged { get; set; }

    public IReadOnlyList<IGpuBackendAdapter> FindAdapters() => [.. Enumerable.Range(0, adapters).Select(_ => new Adapter(this))];

    private sealed class Adapter(FakeBackend backend) : IGpuBackendAdapter
    {
        public bool IsFallback => backend.IsFallback;

        public IGpuBackendDevice? CreateDevice()
        {
            if (backend.IsUnplugged)
                return null;

            var device = new FakeDevice();
            backend.Devices.Add(device);
            return device;
        }
    }

    private bool IsFallback { get; } = isFallback;
}

/// <summary>
/// A device that keeps count of what it gives and what it gets back. It also watches what the core has promised to backends, on its
/// own account: see <see cref="Complaints"/>.
/// </summary>
internal sealed class FakeDevice : IGpuBackendDevice
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private ulong _finished;
    private ulong _submitted;

    /// <summary>What was done to it that a real backend would not survive.</summary>
    public List<string> Complaints { get; } = [];

    /// <summary>What has gone back, by name, in this order.</summary>
    public List<string> Returned { get; } = [];

    public int Alive { get; private set; }

    public int MostAlive { get; private set; }

    public int Waits { get; private set; }

    public bool IsDisposed { get; private set; }

    ulong IGpuBackendDevice.FinishedSerial
    {
        get
        {
            Watch(!IsDisposed, "It was asked for its progress after it had gone back.");
            return _finished;
        }
    }

    public Resource Create(string name)
    {
        Watch(!IsDisposed, $"{name} was created after the device had gone back.");
        MostAlive = Math.Max(MostAlive, ++Alive);
        return new Resource(this, name);
    }

    /// <summary>Gives the GPU something to do with these.</summary>
    /// <returns>The number of the submission.</returns>
    public ulong Submit(params ReadOnlySpan<Resource> resources)
    {
        _submitted++;
        foreach (Resource resource in resources)
            resource.UsedUntil = _submitted;
        return _submitted;
    }

    /// <summary>Lets the GPU finish everything up to a submission.</summary>
    public void Finish(ulong serial) => _finished = serial;

    bool IGpuBackendDevice.WaitFor(ulong serial, TimeSpan timeout)
    {
        Watch(serial <= _submitted, "It was to wait for a submission that there never was.");
        Waits++;
        Finish(serial);
        return true;
    }

    public void Dispose()
    {
        Watch(!IsDisposed, "It went back twice.");
        Watch(Alive == 0, $"It went back before {Alive} of its resources.");
        Watch(_finished >= _submitted, "It went back while its GPU was working.");
        IsDisposed = true;
    }

    private void Watch(bool isRight, string complaint)
    {
        if (!isRight)
            Complaints.Add(complaint);
        if (Environment.CurrentManagedThreadId != _thread)
            Complaints.Add("It was used from another thread.");
    }

    /// <summary>Something that a device has created.</summary>
    public sealed class Resource(FakeDevice device, string name) : IDisposable
    {
        private bool _isDisposed;

        public ulong UsedUntil { get; set; }

        public void Dispose()
        {
            device.Watch(!_isDisposed, $"{name} went back twice.");
            device.Watch(UsedUntil <= device._finished, $"{name} went back while the GPU was using it.");
            _isDisposed = true;
            device.Alive--;
            if (name.Length > 0)
                device.Returned.Add(name);
        }
    }
}
