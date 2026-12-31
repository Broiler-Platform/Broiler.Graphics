using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a queue.</summary>
public sealed class GpuQueueDescriptor : GpuObjectDescriptor;

/// <summary>Takes work for the GPU. Each device has one.</summary>
/// <remarks>The GPU does everything in the order of the calls: what is written here comes after what was submitted before, and before what is submitted later.</remarks>
public sealed partial class GpuQueue : GpuObject
{
    /// <summary>What goes to the backend next. This is empty between two submissions.</summary>
    private readonly List<CommandStream> _streams = [];

    internal GpuQueue(GpuDevice device, GpuQueueDescriptor descriptor)
        : base(device, descriptor.Label) => MostMemory = device.Limits.MaxBufferSize;

    /// <summary>A queue comes with its device, so there is none that could not be made.</summary>
    internal override bool IsValid => true;

    private protected override string Kind => "queue";

    /// <summary>Has the GPU carry out commands. Each command buffer can be submitted only once.</summary>
    /// <param name="commandBuffers">
    /// They are carried out one after the other. Nothing that they use may be destroyed, or mapped, or about to be. If something is wrong with
    /// one of them, the device has an error, and the GPU carries out none. They are used up all the same.
    /// </param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpuqueue-submit</remarks>
    public void Submit(params ReadOnlySpan<GpuCommandBuffer> commandBuffers)
    {
        foreach (GpuCommandBuffer commands in commandBuffers)
            ArgumentNullException.ThrowIfNull(commands, nameof(commandBuffers));

        string? problem = null;
        foreach (GpuCommandBuffer commands in commandBuffers)
        {
            problem ??= commands.FindSubmitProblem(Device);
            if (commands.Take() is { } stream)
                _streams.Add(stream);
        }

        if (problem is null)
        {
            SubmitAll();
            return;
        }

        _streams.Clear();
        Device.Report(GpuErrorFilter.Validation, $"The commands could not be submitted. {problem}");
    }

    /// <summary>Waits until the GPU has finished everything that it was given up to now.</summary>
    /// <returns>
    /// Finishes then. Before that come all the calls of this that were made earlier, and all maps that were asked for earlier. It also finishes
    /// if the device is lost.
    /// </returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpuqueue-onsubmittedworkdone</remarks>
    public Task OnSubmittedWorkDoneAsync()
    {
        SubmitUploads();
        if (Device.Resources is not { } resources)
            return Device.Results.Return(true);

        PendingResult<bool> result = Device.Results.Begin<bool>();
        resources.WhenFinished(resources.LastSubmission, () => result.Set(true));
        return result.Task;
    }

    /// <summary>Submits what was uploaded since the last submission, and then <see cref="_streams"/>. On a lost device, nothing comes of that.</summary>
    private void SubmitAll()
    {
        if (_uploads is not null)
            _streams.Insert(0, _uploads);
        _uploads = null;
        foreach (CommandStream stream in _streams)
            stream.ClearUnwritten();
        Device.Resources?.Submit(CollectionsMarshal.AsSpan(_streams));
        _streams.Clear();
        ReleaseMemory();
    }
}
