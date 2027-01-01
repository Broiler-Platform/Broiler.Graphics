using System;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a command encoder to create.</summary>
public sealed class GpuCommandEncoderDescriptor : GpuObjectDescriptor;

/// <summary>Records commands for the GPU. Nothing happens before the queue gets the command buffer that <see cref="Finish"/> makes of them.</summary>
public sealed class GpuCommandEncoder : GpuEncoder
{
    /// <summary>Null once the encoder is finished, and as soon as it is invalid, because then nobody needs the commands.</summary>
    private CommandStream? _stream;

    /// <summary>The pass that is open. Until it ends, only this takes commands.</summary>
    private GpuEncoder? _openPass;

    internal GpuCommandEncoder(GpuDevice device, string label)
        : base(device, label)
    {
        if (device.FindProblem(device) is { } problem)
            Invalidate(problem);
        else
            _stream = device.Resources!.Streams.Rent();
    }

    private protected override string Kind => "command encoder";

    private protected override CommandStream? Stream => _stream;

    private protected override string? Obstacle => _openPass is null ? null : "A pass is open, so the encoder takes no commands of its own.";

    /// <summary>Begins a compute pass. Until this ends, the encoder takes no commands of its own.</summary>
    /// <returns>Takes the commands of the pass. If something is wrong with the descriptor, this is invalid, and so is the encoder as soon as the pass ends.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucommandencoder-begincomputepass</remarks>
    public GpuComputePassEncoder BeginComputePass(GpuComputePassDescriptor? descriptor = null)
    {
        descriptor ??= new GpuComputePassDescriptor();
        var pass = new GpuComputePassEncoder(this, descriptor.Label);
        if (Open(pass))
            pass.Begin(descriptor);
        return pass;
    }

    /// <summary>Begins a render pass. Until this ends, the encoder takes no commands of its own.</summary>
    /// <returns>Takes the commands of the pass. If something is wrong with the descriptor, this is invalid, and so is the encoder as soon as the pass ends.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucommandencoder-beginrenderpass</remarks>
    public GpuRenderPassEncoder BeginRenderPass(GpuRenderPassDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var pass = new GpuRenderPassEncoder(this, descriptor.Label);
        if (Open(pass))
            pass.Begin(descriptor);
        return pass;
    }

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
        Accept(problem)?.CopyBufferToBuffer(source, sourceOffset, destination, destinationOffset, length);
    }

    /// <summary>Copies texels from a buffer to a texture.</summary>
    /// <param name="source">Needs <see cref="GpuBufferUsage.CopySrc"/>.</param>
    /// <param name="destination">Needs <see cref="GpuTextureUsage.CopyDst"/>.</param>
    /// <param name="copySize">How many texels: whole blocks, and all of a mip level if the format is for depth or stencil.</param>
    public void CopyBufferToTexture(in GpuTexelCopyBufferInfo source, in GpuTexelCopyTextureInfo destination, GpuExtent3D copySize)
    {
        ArgumentNullException.ThrowIfNull(source.Buffer);
        ArgumentNullException.ThrowIfNull(destination.Texture);
        Accept(Copies.FindProblem(Device, source, destination, copySize, isToBuffer: false))
            ?.CopyBufferToTexture(source.Buffer, Copies.GetLayout(source, destination, copySize), destination.Texture, Copies.GetRegion(destination, copySize));
    }

    /// <summary>Copies texels from a texture to a buffer.</summary>
    /// <param name="source">Needs <see cref="GpuTextureUsage.CopySrc"/>.</param>
    /// <param name="destination">Needs <see cref="GpuBufferUsage.CopyDst"/>.</param>
    /// <param name="copySize">How many texels: whole blocks, and all of a mip level if the format is for depth or stencil.</param>
    public void CopyTextureToBuffer(in GpuTexelCopyTextureInfo source, in GpuTexelCopyBufferInfo destination, GpuExtent3D copySize)
    {
        ArgumentNullException.ThrowIfNull(source.Texture);
        ArgumentNullException.ThrowIfNull(destination.Buffer);
        Accept(Copies.FindProblem(Device, destination, source, copySize, isToBuffer: true))
            ?.CopyTextureToBuffer(source.Texture, Copies.GetRegion(source, copySize), destination.Buffer, Copies.GetLayout(destination, source, copySize));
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
        Accept(Copies.FindProblem(Device, source, destination, copySize))
            ?.CopyTextureToTexture(source.Texture, Copies.GetRegion(source, copySize), destination.Texture, Copies.GetRegion(destination, copySize));
    }

    /// <summary>Sets bytes of a buffer to zero.</summary>
    /// <param name="buffer">Needs <see cref="GpuBufferUsage.CopyDst"/>.</param>
    /// <param name="offset">Where the bytes begin. This has to be a multiple of 4.</param>
    /// <param name="size">How many bytes. This has to be a multiple of 4. Without it, they go up to the end of the buffer.</param>
    public void ClearBuffer(GpuBuffer buffer, ulong offset = 0, ulong? size = null)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ulong length = size ?? buffer.GetRest(offset);
        Accept(Copies.FindProblem(Device, "destination", buffer, GpuBufferUsage.CopyDst, offset, length))?.ClearBuffer(buffer, offset, length);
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
        Accept(problem)?.ResolveQuerySet(querySet, firstQuery, queryCount, destination, destinationOffset);
    }

    /// <summary>Makes a command buffer of the commands. After that, the encoder takes no more of them.</summary>
    /// <returns>The command buffer. It is invalid, and the device has an error, if a command was wrong, or if a pass or a debug group is still open.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucommandencoder-finish</remarks>
    public GpuCommandBuffer Finish(GpuCommandBufferDescriptor? descriptor = null)
    {
        string label = descriptor?.Label ?? "";
        string? problem =
            IsFinished ? $"The {this} was finished before."
            : IsValid && _openPass is not null ? $"A pass of the {this} is still open."
            : FindEndProblem();
        IsFinished = true;
        _openPass = null;
        if (problem is not null)
        {
            Device.Report(GpuErrorFilter.Validation, $"The {Describe("command buffer", label)} could not be created. {problem}");
            DropStream();
        }

        CommandStream? commands = _stream;
        _stream = null;
        return new GpuCommandBuffer(Device, label, commands);
    }

    /// <summary>Where a pass records its commands. Null if it is not the one that is open, or if nobody needs the commands.</summary>
    internal CommandStream? GetStream(GpuEncoder pass) => pass == _openPass ? _stream : null;

    /// <summary>Whether a pass can end now. If it is not the one that is open, the device has an error.</summary>
    internal bool CanEnd(GpuEncoder pass)
    {
        if (pass == _openPass)
            return true;

        string reason = pass.IsFinished ? "It has ended before." : IsFinished ? $"The {this} was finished in the meantime." : "It began while another pass was open.";
        Device.Report(GpuErrorFilter.Validation, $"The {pass} cannot end. {reason}");
        return false;
    }

    /// <summary>Takes commands again, because the pass that was open has ended.</summary>
    /// <param name="problem">What was wrong in the pass. Null if nothing was.</param>
    internal void EndPass(string? problem)
    {
        _openPass = null;
        if (problem is not null)
            Invalidate(problem);
    }

    private protected override void DropStream()
    {
        if (_stream is not null)
            Device.Resources!.Streams.Return(_stream);
        _stream = null;
    }

    /// <summary>Lets a pass begin, which is a command as well. Until it ends, any other command makes the encoder invalid.</summary>
    /// <param name="command">What the application has called.</param>
    /// <returns>Whether the pass is open now. That does not depend on whether the encoder is still valid.</returns>
    private bool Open(GpuEncoder pass, [CallerMemberName] string command = "")
    {
        bool isOpen = !IsFinished && _openPass is null;
        Accept(problem: null, command);
        if (isOpen)
            _openPass = pass;
        else
            pass.Invalidate("It never began.");
        return isOpen;
    }
}
