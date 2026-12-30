using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu.Backends;

/// <summary>One way to reach a GPU, such as Vulkan. The host chooses which ones there are.</summary>
/// <remarks>
/// The core calls a backend from one thread at a time, and only after it has checked everything itself. A backend therefore checks
/// nothing again. It reports what goes wrong by what it returns, and throws nothing.
/// </remarks>
public interface IGpuBackend
{
    /// <summary>The adapters of this machine, the best one first. None if what the backend needs is not installed.</summary>
    IReadOnlyList<IGpuBackendAdapter> FindAdapters();
}

/// <summary>A GPU, or something that stands in for one.</summary>
public interface IGpuBackendAdapter
{
    /// <summary>Whether it stands in for a GPU: slower than one, and available where there is none.</summary>
    bool IsFallback { get; }

    /// <summary>Opens a device of its own. Null if the adapter cannot give one, for example because it is no longer there.</summary>
    IGpuBackendDevice? CreateDevice();
}

/// <summary>A device of a backend.</summary>
/// <remarks>It is disposed last, after everything that was created on it, and only when the GPU has finished every submission.</remarks>
public interface IGpuBackendDevice : IDisposable
{
    /// <summary>
    /// The number of the last submission that the GPU has finished, with all those before it. Submissions are numbered from 1. Once
    /// the GPU is lost, all of them count as finished.
    /// </summary>
    ulong FinishedSerial { get; }

    /// <summary>Waits until the GPU has finished a submission.</summary>
    /// <returns>Whether it has. If not, the time was up.</returns>
    bool WaitFor(ulong serial, TimeSpan timeout);
}
