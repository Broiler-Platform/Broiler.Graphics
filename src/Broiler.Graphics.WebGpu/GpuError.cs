using System;

namespace Broiler.Graphics.WebGpu;

/// <summary>Something that went wrong on a device. The call that caused it has returned as if nothing had happened.</summary>
/// <param name="Kind">What kind of error it is. A scope with this filter takes it.</param>
/// <param name="Message">What went wrong. This is for whoever develops the application, and not for programs to read.</param>
public sealed record GpuError(GpuErrorFilter Kind, string Message);

/// <summary>An error that no scope took.</summary>
public sealed class GpuUncapturedErrorEventArgs(GpuError error) : EventArgs
{
    public GpuError Error { get; } = error;

    /// <summary>Whether somebody has taken care of it. If not, it goes to <see cref="GpuInstanceOptions.Log"/>.</summary>
    public bool Handled { get; set; }
}

/// <summary>How a device came to its end.</summary>
/// <param name="Reason">Whether the application destroyed the device, or it was lost in another way.</param>
/// <param name="Message">What happened. This is for whoever develops the application, and not for programs to read.</param>
public sealed record GpuDeviceLostInfo(GpuDeviceLostReason Reason, string Message);
