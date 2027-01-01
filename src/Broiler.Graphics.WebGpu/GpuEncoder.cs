using System;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Takes commands for the GPU. This is what all encoders have in common: those for command buffers, for passes and for render bundles.</summary>
/// <remarks>
/// A command that is wrong is no error at once. It makes the encoder invalid, and there is one error when everything is finished, for the first
/// of these commands. That something is destroyed is only for the queue to refuse.
/// </remarks>
public abstract class GpuEncoder : GpuObject
{
    /// <summary>Why the encoder is invalid. Null if it is not.</summary>
    private string? _problem;
    private int _commands;
    private int _debugGroups;

    private protected GpuEncoder(GpuDevice device, string label)
        : base(device, label)
    {
    }

    internal sealed override bool IsValid => _problem is null;

    /// <summary>Whether it has ended, so that it takes no more commands.</summary>
    internal bool IsFinished { get; private protected set; }

    /// <summary>Where the commands go. Null if nobody needs them, because the encoder is invalid or has ended.</summary>
    private protected abstract CommandStream? Stream { get; }

    /// <summary>What keeps it from taking any command just now. Null if nothing does.</summary>
    private protected virtual string? Obstacle => null;

    /// <summary>Begins a group of commands with a name. Debuggers show these. A group may have others in it.</summary>
    public void PushDebugGroup(string groupLabel)
    {
        ArgumentNullException.ThrowIfNull(groupLabel);
        if (Accept(problem: null) is not { } stream)
            return;

        _debugGroups++;
        stream.PushDebugGroup(groupLabel);
    }

    /// <summary>Ends the group of commands that began last.</summary>
    public void PopDebugGroup()
    {
        if (Accept(_debugGroups == 0 ? "No debug group is open." : null) is not { } stream)
            return;

        _debugGroups--;
        stream.PopDebugGroup();
    }

    /// <summary>Leaves a mark between two commands, which debuggers show.</summary>
    public void InsertDebugMarker(string markerLabel)
    {
        ArgumentNullException.ThrowIfNull(markerLabel);
        Accept(problem: null)?.InsertDebugMarker(markerLabel);
    }

    /// <summary>Makes the encoder invalid. The first problem is the one to tell, because the others may only follow from it.</summary>
    internal void Invalidate(string problem)
    {
        _problem ??= problem;
        DropStream();
    }

    /// <summary>Takes a command, if the encoder can take any, and if nothing is wrong with this one or was with an earlier one.</summary>
    /// <param name="problem">What is wrong with this command. Null if nothing is.</param>
    /// <returns>Where to record it. Null if nobody needs it.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validate-the-encoder-state</remarks>
    private protected CommandStream? Accept(string? problem, [CallerMemberName] string command = "")
    {
        if (IsFinished)
        {
            Device.Report(GpuErrorFilter.Validation, $"The {this} was finished before, so it does not take {command} any more.");
            return null;
        }

        _commands++;
        if ((Obstacle ?? problem) is { } reason)
            Invalidate($"Command {_commands} of the {this}, {command}, is wrong. {reason}");
        return Stream;
    }

    /// <summary>What is wrong if the encoder ends now. Null if nothing is.</summary>
    private protected string? FindEndProblem() =>
        _problem ?? (_debugGroups > 0 ? $"The {this} has debug groups that are still open. Their number is {_debugGroups}." : null);

    /// <summary>Gives up the commands that were recorded, because nobody will ever need them.</summary>
    private protected abstract void DropStream();
}
