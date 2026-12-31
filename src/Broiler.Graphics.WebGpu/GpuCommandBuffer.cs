using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a command buffer to create.</summary>
public sealed class GpuCommandBufferDescriptor : GpuObjectDescriptor;

/// <summary>Commands that are ready for the queue. It takes them only once.</summary>
/// <remarks>This holds on to everything that the commands use.</remarks>
public sealed class GpuCommandBuffer : GpuObject
{
    private bool _isTaken;

    /// <param name="commands">Null if they could not be recorded, and then the command buffer is invalid.</param>
    internal GpuCommandBuffer(GpuDevice device, string label, CommandStream? commands)
        : base(device, label) => Commands = commands;

    /// <summary>The commands. Null if there are none to submit, or none any more.</summary>
    internal CommandStream? Commands { get; private set; }

    internal override bool IsValid => Commands is not null;

    private protected override string Kind => "command buffer";

    /// <summary>What keeps the queue of a device from taking the commands. Null if nothing does.</summary>
    internal string? FindSubmitProblem(GpuDevice device)
    {
        if (_isTaken)
            return $"The {this} was submitted before, and that can be done only once.";
        if (FindProblem(device) is { } problem)
            return problem;

        foreach (GpuResource resource in Commands!.Objects)
        {
            if (resource.FindUseProblem() is { } reason)
                return $"{reason} The {this} uses it.";
        }

        return null;
    }

    /// <summary>Gives the commands away, for a submission. After that, the command buffer is invalid.</summary>
    internal CommandStream? Take()
    {
        CommandStream? commands = Commands;
        Commands = null;
        _isTaken = true;
        return commands;
    }
}
