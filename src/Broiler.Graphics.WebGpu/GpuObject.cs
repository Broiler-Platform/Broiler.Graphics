using System;

namespace Broiler.Graphics.WebGpu;

/// <summary>What there is to say about any object before it exists.</summary>
public abstract class GpuObjectDescriptor
{
    /// <summary>The label that the object starts with.</summary>
    public string Label { get; init; } = "";
}

/// <summary>Anything that belongs to a device, and the device itself.</summary>
/// <remarks>
/// An object that could not be made is an object all the same. It can be given a label and passed on, and whatever is made from it
/// is invalid as well. So a mistake becomes an error of the device, and not an exception at every place where the object is used.
/// </remarks>
public abstract class GpuObject
{
    private string _label = "";

    /// <param name="device">The device it belongs to. Null for a device, which belongs to itself.</param>
    private protected GpuObject(GpuDevice? device, string label)
    {
        Device = device ?? (GpuDevice)this;
        Label = label;
    }

    /// <summary>A name for messages and debuggers. It changes nothing else.</summary>
    public string Label
    {
        get => _label;
        set => _label = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>The device that this belongs to.</summary>
    public GpuDevice Device { get; }

    /// <summary>Whether this could be made. What is invalid once stays invalid.</summary>
    /// <remarks>An object that was destroyed is still valid. It just cannot be used any more.</remarks>
    internal abstract bool IsValid { get; }

    /// <summary>What it is, in a word, for messages.</summary>
    private protected abstract string Kind { get; }

    /// <summary>What it is, and its label.</summary>
    public override string ToString() => Describe(Kind, Label);

    /// <summary>What an object is called in messages, even if there is none yet.</summary>
    internal static string Describe(string kind, string label) => label.Length == 0 ? $"{kind} without a label" : $"{kind} \"{label}\"";

    /// <summary>What keeps this from being used on a device, or null if nothing does.</summary>
    /// <remarks>The specification asks whether an object is "valid to use with" another one. It comes to the same: both have a device.</remarks>
    internal string? FindProblem(GpuDevice device) =>
        Device != device ? $"The {this} belongs to another device."
        : !device.IsValid ? $"The {device} is lost."
        : !IsValid ? $"The {this} is invalid."
        : null;
}
