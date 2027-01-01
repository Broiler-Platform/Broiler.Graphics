using System;

namespace Broiler.Graphics.WebGpu;

/// <summary>An object that has something of the backend behind it, such as memory, a view or a pipeline.</summary>
/// <remarks>
/// What is behind it goes back as soon as nobody needs it: when the object is destroyed, or once the garbage collector has found
/// that it was dropped. In either case the GPU first finishes the submissions that use it.
/// </remarks>
public abstract class GpuResource : GpuObject
{
    // As long as somebody has this object, the one that gives the thing back stays too.
    private readonly GpuResource? _original;

    /// <param name="backend">What is behind the object. Null if it could not be made, and then the object is invalid.</param>
    /// <param name="bytes">How much memory that holds, if it is worth counting.</param>
    private protected GpuResource(GpuDevice device, string label, IDisposable? backend, long bytes = 0)
        : base(device, label)
    {
        if (backend is not null)
            Entry = device.Resources!.Add(backend, bytes);
        else
            GC.SuppressFinalize(this);
    }

    /// <summary>Makes another object for what is behind a valid one. It has a label of its own.</summary>
    private protected GpuResource(GpuResource original)
        : base(original.Device, label: "")
    {
        _original = original;
        Entry = original.Entry;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The object was dropped. This runs on a thread of the garbage collector, where nothing of the backend may be touched, so it only
    /// leaves a note for the device.
    /// </summary>
    ~GpuResource()
    {
        if (Entry is not null)
            Device.Resources!.Abandon(Entry);
    }

    /// <summary>What is behind the object, in the books of the device. Null if the object is invalid.</summary>
    internal DeviceResources.Entry? Entry { get; }

    internal sealed override bool IsValid => Entry is not null;

    /// <summary>Whether it was destroyed, which is something else than being invalid: such an object was usable once.</summary>
    internal bool IsDestroyed { get; private set; }

    /// <summary>What keeps the queue from working with it at this moment. Null if nothing does. To record a command that uses it is right in any case.</summary>
    internal virtual string? FindUseProblem() => IsDestroyed ? $"The {this} was destroyed." : null;

    /// <summary>Destroys it. Once is enough, and on an invalid object it has no effect either.</summary>
    private protected void DestroyResource()
    {
        IsDestroyed = true;
        if (Entry is null)
            return;

        GC.SuppressFinalize(this);

        // From here on, only what is submitted keeps it from going back.
        Device.Queue.SubmitUploadsTo(this);
        Device.Resources!.Release(Entry);
    }
}
