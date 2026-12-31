using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a command encoder to create.</summary>
public sealed class GpuCommandEncoderDescriptor : GpuObjectDescriptor;

/// <summary>Records commands for the GPU. Nothing happens before the queue gets the command buffer that <see cref="Finish"/> makes of them.</summary>
/// <remarks>
/// A command that is wrong is no error at once. It makes the encoder invalid, and there is one error when that is finished, for the first
/// of these commands. That something is destroyed is only for the queue to refuse.
/// </remarks>
public sealed class GpuCommandEncoder : GpuObject
{
    /// <summary>Null once the encoder is finished, and as soon as it is invalid, because then nobody needs the commands.</summary>
    private CommandStream? _stream;

    /// <summary>Why the encoder is invalid. Null if it is not.</summary>
    private string? _problem;
    private State _state;
    private int _commands;
    private int _debugGroups;

    internal GpuCommandEncoder(GpuDevice device, string label)
        : base(device, label)
    {
        _problem = device.FindProblem(device);
        if (_problem is null)
            _stream = device.Resources!.Streams.Rent();
    }

    private enum State
    {
        Open,

        /// <summary>A pass is open. Until that ends, only the pass takes commands.</summary>
        Locked,

        Ended,
    }

    internal override bool IsValid => _problem is null;

    private protected override string Kind => "command encoder";

    /// <summary>Copies bytes from the beginning of a buffer to the beginning of another one.</summary>
    /// <param name="source">Needs <see cref="GpuBufferUsage.CopySrc"/>.</param>
    /// <param name="destination">Needs <see cref="GpuBufferUsage.CopyDst"/>.</param>
    /// <param name="size">How many bytes. This has to be a multiple of 4. Without it, it is all of the source.</param>
    public void CopyBufferToBuffer(GpuBuffer source, GpuBuffer destination, ulong? size = null) => CopyBufferToBuffer(source, 0, destination, 0, size);

    /// <summary>Copies bytes from a buffer to another one.</summary>
    /// <param name="source">Needs <see cref="GpuBufferUsage.CopySrc"/>.</param>
    /// <param name="sourceOffset">Where the bytes begin there. This has to be a multiple of 4.</param>
    /// <param name="destination">Needs <see cref="GpuBufferUsage.CopyDst"/>.</param>
    /// <param name="destinationOffset">Where they go. This has to be a multiple of 4.</param>
    /// <param name="size">How many bytes. This has to be a multiple of 4. Without it, it is all of the source from the offset on.</param>
    public void CopyBufferToBuffer(GpuBuffer source, ulong sourceOffset, GpuBuffer destination, ulong destinationOffset, ulong? size = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ulong length = size ?? source.GetRest(sourceOffset);
        string? problem =
            Copies.FindProblem(Device, "source", source, GpuBufferUsage.CopySrc, sourceOffset, length)
            ?? Copies.FindProblem(Device, "destination", destination, GpuBufferUsage.CopyDst, destinationOffset, length)
            ?? (source == destination ? $"The {source} is both the source and the destination." : null);
        if (Accept(problem))
            _stream.CopyBufferToBuffer(source, sourceOffset, destination, destinationOffset, length);
    }

    /// <summary>Copies texels from a buffer to a texture.</summary>
    /// <param name="source">Needs <see cref="GpuBufferUsage.CopySrc"/>.</param>
    /// <param name="destination">Needs <see cref="GpuTextureUsage.CopyDst"/>.</param>
    /// <param name="copySize">How many texels: whole blocks, and all of a mip level if the format is for depth or stencil.</param>
    public void CopyBufferToTexture(in GpuTexelCopyBufferInfo source, in GpuTexelCopyTextureInfo destination, GpuExtent3D copySize)
    {
        ArgumentNullException.ThrowIfNull(source.Buffer);
        ArgumentNullException.ThrowIfNull(destination.Texture);
        if (Accept(Copies.FindProblem(Device, source, destination, copySize, isToBuffer: false)))
            _stream.CopyBufferToTexture(source.Buffer, Copies.GetLayout(source, destination, copySize), destination.Texture, Copies.GetRegion(destination, copySize));
    }

    /// <summary>Copies texels from a texture to a buffer.</summary>
    /// <param name="source">Needs <see cref="GpuTextureUsage.CopySrc"/>.</param>
    /// <param name="destination">Needs <see cref="GpuBufferUsage.CopyDst"/>.</param>
    /// <param name="copySize">How many texels: whole blocks, and all of a mip level if the format is for depth or stencil.</param>
    public void CopyTextureToBuffer(in GpuTexelCopyTextureInfo source, in GpuTexelCopyBufferInfo destination, GpuExtent3D copySize)
    {
        ArgumentNullException.ThrowIfNull(source.Texture);
        ArgumentNullException.ThrowIfNull(destination.Buffer);
        if (Accept(Copies.FindProblem(Device, destination, source, copySize, isToBuffer: true)))
            _stream.CopyTextureToBuffer(source.Texture, Copies.GetRegion(source, copySize), destination.Buffer, Copies.GetLayout(destination, source, copySize));
    }

    /// <summary>Copies texels from a texture to another one, or to other layers or another mip level of the same one.</summary>
    /// <param name="source">Needs <see cref="GpuTextureUsage.CopySrc"/>.</param>
    /// <param name="destination">Needs <see cref="GpuTextureUsage.CopyDst"/>, and a format that differs at most in whether it is sRGB.</param>
    /// <param name="copySize">
    /// How many texels: whole blocks, and all of a mip level if the format is for depth or stencil, or if there are several samples of each
    /// texel.
    /// </param>
    public void CopyTextureToTexture(in GpuTexelCopyTextureInfo source, in GpuTexelCopyTextureInfo destination, GpuExtent3D copySize)
    {
        ArgumentNullException.ThrowIfNull(source.Texture);
        ArgumentNullException.ThrowIfNull(destination.Texture);
        if (Accept(Copies.FindProblem(Device, source, destination, copySize)))
            _stream.CopyTextureToTexture(source.Texture, Copies.GetRegion(source, copySize), destination.Texture, Copies.GetRegion(destination, copySize));
    }

    /// <summary>Sets bytes of a buffer to zero.</summary>
    /// <param name="buffer">Needs <see cref="GpuBufferUsage.CopyDst"/>.</param>
    /// <param name="offset">Where the bytes begin. This has to be a multiple of 4.</param>
    /// <param name="size">How many bytes. This has to be a multiple of 4. Without it, they go up to the end of the buffer.</param>
    public void ClearBuffer(GpuBuffer buffer, ulong offset = 0, ulong? size = null)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ulong length = size ?? buffer.GetRest(offset);
        if (Accept(Copies.FindProblem(Device, "destination", buffer, GpuBufferUsage.CopyDst, offset, length)))
            _stream.ClearBuffer(buffer, offset, length);
    }

    /// <summary>Writes the answers to queries into a buffer, 8 bytes for each.</summary>
    /// <param name="querySet">The query set that has the answers.</param>
    /// <param name="firstQuery">The first query.</param>
    /// <param name="queryCount">How many queries.</param>
    /// <param name="destination">Needs <see cref="GpuBufferUsage.QueryResolve"/>.</param>
    /// <param name="destinationOffset">Where the answers go, in bytes. This has to be a multiple of 256.</param>
    public void ResolveQuerySet(GpuQuerySet querySet, uint firstQuery, uint queryCount, GpuBuffer destination, ulong destinationOffset)
    {
        ArgumentNullException.ThrowIfNull(querySet);
        ArgumentNullException.ThrowIfNull(destination);
        string? problem =
            querySet.FindProblem(Device)
            ?? (firstQuery >= querySet.Count ? $"There is no query {firstQuery} in the {querySet}, which has {querySet.Count}."
                : queryCount > querySet.Count - firstQuery ? $"There are not {queryCount} queries from {firstQuery} on in the {querySet}, which has {querySet.Count}."
                : null)
            ?? Copies.FindProblem(Device, "destination", destination, GpuBufferUsage.QueryResolve, destinationOffset, 8ul * queryCount, alignment: 256);
        if (Accept(problem))
            _stream.ResolveQuerySet(querySet, firstQuery, queryCount, destination, destinationOffset);
    }

    /// <summary>Begins a group of commands with a name. Debuggers show these. A group may have others in it.</summary>
    public void PushDebugGroup(string groupLabel)
    {
        ArgumentNullException.ThrowIfNull(groupLabel);
        if (!Accept(problem: null))
            return;

        _debugGroups++;
        _stream.PushDebugGroup(groupLabel);
    }

    /// <summary>Ends the group of commands that began last.</summary>
    public void PopDebugGroup()
    {
        if (!Accept(_debugGroups == 0 ? "No debug group is open." : null))
            return;

        _debugGroups--;
        _stream.PopDebugGroup();
    }

    /// <summary>Leaves a mark between two commands, which debuggers show.</summary>
    public void InsertDebugMarker(string markerLabel)
    {
        ArgumentNullException.ThrowIfNull(markerLabel);
        if (Accept(problem: null))
            _stream.InsertDebugMarker(markerLabel);
    }

    /// <summary>Makes a command buffer of the commands. After that, the encoder takes no more of them.</summary>
    /// <returns>The command buffer. It is invalid, and the device has an error, if a command was wrong, or if a pass or a debug group is still open.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucommandencoder-finish</remarks>
    public GpuCommandBuffer Finish(GpuCommandBufferDescriptor? descriptor = null)
    {
        string label = descriptor?.Label ?? "";
        string? problem =
            _state == State.Ended ? $"The {this} was finished before."
            : _problem
            ?? (_state == State.Locked ? $"A pass of the {this} is still open."
                : _debugGroups > 0 ? $"The {this} has debug groups that are still open. Their number is {_debugGroups}."
                : null);
        _state = State.Ended;
        if (problem is not null)
        {
            Device.Report(GpuErrorFilter.Validation, $"The {Describe("command buffer", label)} could not be created. {problem}");
            DropCommands();
        }

        CommandStream? commands = _stream;
        _stream = null;
        return new GpuCommandBuffer(Device, label, commands);
    }

    /// <summary>Lets a pass begin, which is a command as well. Until it ends, any other command makes the encoder invalid.</summary>
    /// <param name="command">What the application has called.</param>
    /// <returns>Whether the pass can begin. That does not depend on whether the encoder is still valid.</returns>
    internal bool BeginPass([CallerMemberName] string command = "")
    {
        bool isOpen = _state == State.Open;
        Accept(problem: null, command);
        if (isOpen)
            _state = State.Locked;
        return isOpen;
    }

    /// <summary>Has the encoder take commands again, because its pass has ended.</summary>
    /// <param name="problem">What was wrong in the pass. Null if nothing was.</param>
    /// <returns>Whether a pass was open. It is not if the encoder was finished in the meantime, and then this does nothing.</returns>
    internal bool EndPass(string? problem)
    {
        if (_state != State.Locked)
            return false;

        _state = State.Open;
        if (problem is not null)
            Invalidate(problem);
        return true;
    }

    /// <summary>Takes a command, if the encoder can take any, and if nothing is wrong with this one or was with an earlier one.</summary>
    /// <param name="problem">What is wrong with this command. Null if nothing is.</param>
    /// <returns>Whether to record it.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validate-the-encoder-state</remarks>
    [MemberNotNullWhen(true, nameof(_stream))]
    private bool Accept(string? problem, [CallerMemberName] string command = "")
    {
        if (_state == State.Ended)
        {
            Device.Report(GpuErrorFilter.Validation, $"The {this} was finished before, so it does not take {command} any more.");
            return false;
        }

        _commands++;
        if (_state == State.Locked)
            problem = "A pass is open, so the encoder takes no commands of its own.";
        if (problem is not null)
            Invalidate($"Command {_commands} of the {this}, {command}, is wrong. {problem}");
        return _stream is not null;
    }

    /// <summary>Makes the encoder invalid. The first problem is the one to tell, because the others may only follow from it.</summary>
    private void Invalidate(string problem)
    {
        _problem ??= problem;
        DropCommands();
    }

    private void DropCommands()
    {
        if (_stream is not null)
            Device.Resources!.Streams.Return(_stream);
        _stream = null;
    }
}
