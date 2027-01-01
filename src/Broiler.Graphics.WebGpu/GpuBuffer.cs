using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a buffer to create.</summary>
public sealed class GpuBufferDescriptor : GpuObjectDescriptor
{
    /// <summary>How many bytes it has.</summary>
    public required ulong Size { get; init; }

    /// <summary>What it may be used for.</summary>
    public required GpuBufferUsage Usage { get; init; }

    /// <summary>
    /// Whether it is mapped for writing from the beginning, so that it can be given its first contents. That takes no usage, but a size that
    /// is a multiple of 4.
    /// </summary>
    public bool MappedAtCreation { get; init; }
}

/// <summary>A piece of memory for the GPU. While it is mapped, the application can get at it, and the GPU cannot.</summary>
public sealed class GpuBuffer : GpuResource
{
    private static readonly GpuBufferUsage AllUsages = Enum.GetValues<GpuBufferUsage>().Aggregate(static (all, usage) => all | usage);
    private static readonly byte[] Zeros = new byte[64 << 10];

    private readonly WrittenBytes _written = new();
    private BufferMapping? _mapping;
    private PendingMap? _pendingMap;

    /// <param name="backend">Null if it could not be created.</param>
    /// <param name="mapping">Null unless it is mapped from the beginning. Even an invalid one is, if it was asked for that.</param>
    internal GpuBuffer(GpuDevice device, GpuBufferDescriptor descriptor, IGpuBackendBuffer? backend, BufferMapping? mapping)
        : base(device, descriptor.Label, backend, (long)Allocate(descriptor.Size))
    {
        Size = descriptor.Size;
        Usage = descriptor.Usage;
        _mapping = mapping;
        if (mapping is not null)
            device.AddMapped(this);
    }

    /// <summary>How many bytes it has.</summary>
    public ulong Size { get; }

    /// <summary>What it may be used for.</summary>
    public GpuBufferUsage Usage { get; }

    /// <summary>Whether it is mapped.</summary>
    public GpuBufferMapState MapState =>
        _mapping is not null ? GpuBufferMapState.Mapped
        // The end of the instance cancels a map without a word to the buffer.
        : _pendingMap is { Result.Task.IsCompleted: false } ? GpuBufferMapState.Pending
        : GpuBufferMapState.Unmapped;

    /// <summary>What the backend has for it, if it is valid.</summary>
    internal IGpuBackendBuffer Backend => (IGpuBackendBuffer)Entry!.Resource;

    private protected override string Kind => "buffer";

    /// <summary>Creates a buffer. If that cannot be, the device has an error, and the buffer is invalid.</summary>
    internal static GpuBuffer Create(GpuDevice device, GpuBufferDescriptor descriptor)
    {
        BufferMapping? mapping = null;
        if (descriptor.MappedAtCreation)
        {
            if (descriptor.Size % 4 != 0)
                throw new ArgumentOutOfRangeException(nameof(descriptor), $"A buffer that is mapped at creation needs a size that is a multiple of 4, and this is {descriptor.Size}.");
            mapping = new BufferMapping(GpuMapMode.Write, new ByteRange(0, descriptor.Size));
        }

        IGpuBackendBuffer? backend = device.Create(
            "buffer",
            descriptor.Label,
            FindProblem(device, descriptor),
            new BufferPlan(Allocate(descriptor.Size), descriptor.Usage),
            static (backend, plan, label) => backend.CreateBuffer(plan, label));
        return new GpuBuffer(device, descriptor, backend, mapping);
    }

    /// <summary>Maps a part of the buffer, so that <see cref="GetMappedRange"/> gives access to it.</summary>
    /// <param name="mode">Whether to read from the buffer or to write to it. It needs the usage for that.</param>
    /// <param name="offset">Where the part begins, in bytes. This has to be a multiple of 8.</param>
    /// <param name="size">How long it is, in bytes. This has to be a multiple of 4. Without it, the part goes up to the end of the buffer.</param>
    /// <returns>Finishes when the buffer is mapped. The GPU first finishes all that uses it.</returns>
    /// <exception cref="InvalidOperationException">The buffer cannot be mapped like this. The device has an error as well.</exception>
    /// <exception cref="OperationCanceledException">The buffer was unmapped or destroyed before it was mapped, or the device is lost.</exception>
    /// <exception cref="OutOfMemoryException">There is not enough memory to map this much.</exception>
    public Task MapAsync(GpuMapMode mode, ulong offset = 0, ulong? size = null)
    {
        // This is the one result that does not come later. The specification has it so.
        if (MapState != GpuBufferMapState.Unmapped)
            return Task.FromException(RefuseMap("It is mapped already, or about to be."));

        var map = new PendingMap(Device.Results.Begin<bool>(), mode, offset, size ?? GetRest(offset));
        _pendingMap = map;
        Device.AddMapped(this);
        if (FindMapProblem(map) is { } problem)
        {
            map.Refusal = RefuseMap(problem);
            Finish();
        }
        else
        {
            Device.Queue.SubmitUploadsTo(this);
            Device.Resources!.WhenFinished(Entry!.LastUse, Finish);
        }

        return map.Result.Task;

        void Finish() => map.Result.Settle(completion => FinishMap(map, completion));
    }

    /// <summary>Gives access to a part of what is mapped. No two of these may overlap.</summary>
    /// <param name="offset">Where it begins, in bytes from the beginning of the buffer. This has to be a multiple of 8.</param>
    /// <param name="size">How long it is, in bytes. This has to be a multiple of 4. Without it, it goes up to the end of the buffer.</param>
    /// <returns>
    /// The bytes. When the buffer is unmapped, what was written here goes into the buffer, if it was mapped for that. This is of no use from
    /// then on.
    /// </returns>
    /// <exception cref="InvalidOperationException">The buffer is not mapped, or not there.</exception>
    public Memory<byte> GetMappedRange(ulong offset = 0, ulong? size = null)
    {
        if (_mapping is null)
            throw Refuse("It is not mapped.");

        ulong length = size ?? GetRest(offset);
        if (FindAlignmentProblem(offset, length) is { } problem)
            throw Refuse(problem);

        ByteRange part = _mapping.Part;
        if (offset < part.Start || offset > part.End || length > part.End - offset)
            throw Refuse($"It is mapped from {part.Start} to {part.End}, which does not include {length} bytes from {offset} on.");

        var range = new ByteRange(offset, offset + length);
        if (!_mapping.TryAdd(range))
            throw Refuse($"The {length} bytes from {offset} on overlap a range that was given out before.");

        return _mapping[range];

        InvalidOperationException Refuse(string problem) => new($"The {this} cannot give out a mapped range. {problem}");
    }

    /// <summary>Unmaps the buffer. What was written to it is in the buffer then, and the GPU can use it again. If it is only about to be mapped, that is cancelled.</summary>
    public void Unmap()
    {
        BufferMapping? mapping = _mapping;
        EndMapping();
        if (mapping is { Mode: GpuMapMode.Write } && FindProblem(Device) is null)
            Write(mapping);
    }

    /// <summary>Destroys the buffer, and unmaps it before that.</summary>
    public void Destroy()
    {
        EndMapping();
        DestroyResource();
    }

    internal override string? FindUseProblem() =>
        base.FindUseProblem()
        ?? (_mapping is not null ? $"The {this} is mapped."
            // One that was refused is in nobody's way.
            : _pendingMap is { Refusal: null } ? $"The {this} is about to be mapped."
            : null);

    /// <summary>Unmaps the buffer, without a look at what was written to it.</summary>
    internal void EndMapping()
    {
        _mapping = null;
        PendingMap? map = _pendingMap;
        _pendingMap = null;
        map?.Result.Abort();
        Device.RemoveMapped(this);
    }

    /// <summary>All that the backend has for it. This can be a few bytes more than <see cref="Size"/>.</summary>
    internal ByteRange AllBytes => new(0, Allocate(Size));

    /// <summary>How much there is from an offset up to the end of the buffer.</summary>
    internal ulong GetRest(ulong offset) => offset < Size ? Size - offset : 0;

    /// <summary>Whether it has so many bytes from an offset on.</summary>
    internal bool Includes(ulong offset, ulong size) => offset <= Size && size <= Size - offset;

    /// <summary>Whether all of some bytes were written.</summary>
    internal bool IsWritten(ByteRange range) => _written.Includes(range);

    /// <summary>Those that were not. Something has to clear these before the GPU reads them.</summary>
    internal IEnumerable<ByteRange> FindUnwritten(ByteRange range) => _written.FindUnwritten(range);

    /// <summary>Notes that some bytes are written.</summary>
    internal void AddWritten(ByteRange range) => _written.Add(range);

    /// <summary>Has the CPU clear all that was never written. For a buffer that can be mapped for writing it has to be the CPU, because not every API has memory for that where the GPU can write.</summary>
    /// <remarks>This comes before the GPU uses the buffer for the first time. Later, the CPU would have to wait until the GPU has finished.</remarks>
    internal void ClearUnwritten()
    {
        if (IsWritten(AllBytes))
            return;

        foreach (ByteRange range in FindUnwritten(AllBytes))
        {
            for (ulong start = range.Start; start < range.End; start += (ulong)Zeros.Length)
                Backend.Write(start, Zeros.AsSpan(0, (int)Math.Min(range.End - start, (ulong)Zeros.Length)));
        }

        AddWritten(AllBytes);
    }

    /// <summary>How much the backend is asked for: never nothing, and a multiple of 4. Some APIs have no empty buffers, and clear four bytes at a time.</summary>
    private static ulong Allocate(ulong size) => Math.Max(4, (size + 3) & ~3ul);

    private static string? FindProblem(GpuDevice device, GpuBufferDescriptor descriptor)
    {
        const GpuBufferUsage Read = GpuBufferUsage.MapRead, Write = GpuBufferUsage.MapWrite;
        GpuBufferUsage usage = descriptor.Usage;
        ulong limit = device.Limits.MaxBufferSize;
        return usage == GpuBufferUsage.None ? "It has no usage."
            : (usage & ~AllUsages) != 0 ? $"Its usage has bits that stand for nothing: 0x{(uint)(usage & ~AllUsages):x}."
            : usage.HasFlag(Read) && (usage & ~(Read | GpuBufferUsage.CopyDst)) != 0 ? $"With {Read}, it may have no other usage than {GpuBufferUsage.CopyDst}. It has {usage}."
            : usage.HasFlag(Write) && (usage & ~(Write | GpuBufferUsage.CopySrc)) != 0 ? $"With {Write}, it may have no other usage than {GpuBufferUsage.CopySrc}. It has {usage}."
            : descriptor.Size > limit ? $"Its size is {descriptor.Size}, and {GpuSupportedLimits.NameOf(GpuLimit.MaxBufferSize)} is {limit}."
            : null;
    }

    private static string? FindAlignmentProblem(ulong offset, ulong size) =>
        offset % 8 != 0 ? $"The offset has to be a multiple of 8, and it is {offset}."
        : size % 4 != 0 ? $"The size has to be a multiple of 4, and it is {size}."
        : null;

    private string? FindMapProblem(PendingMap map) =>
        FindProblem(Device)
        ?? (IsDestroyed ? "It was destroyed."
            : map.Mode is not (GpuMapMode.Read or GpuMapMode.Write) ? $"It has to be mapped either for {GpuMapMode.Read} or for {GpuMapMode.Write}, and not for {map.Mode}."
            : map.Mode == GpuMapMode.Read && !Usage.HasFlag(GpuBufferUsage.MapRead) ? $"It has no {GpuBufferUsage.MapRead} among its usages."
            : map.Mode == GpuMapMode.Write && !Usage.HasFlag(GpuBufferUsage.MapWrite) ? $"It has no {GpuBufferUsage.MapWrite} among its usages."
            : FindAlignmentProblem(map.Offset, map.Size) is { } misalignment ? misalignment
            : !Includes(map.Offset, map.Size) ? $"It has {Size} bytes, which does not include {map.Size} from {map.Offset} on."
            : null);

    private InvalidOperationException RefuseMap(string problem)
    {
        string message = $"The {this} could not be mapped. {problem}";
        Device.Report(GpuErrorFilter.Validation, message);
        return new InvalidOperationException(message);
    }

    /// <summary>Maps the buffer when all is ready for that, or lets the application know why not.</summary>
    private void FinishMap(PendingMap map, TaskCompletionSource<bool> completion)
    {
        // What has happened in the meantime comes before anything that was wrong with the call.
        if (_pendingMap != map || !Device.IsValid)
        {
            if (_pendingMap == map)
                _pendingMap = null;
            completion.TrySetCanceled();
            return;
        }

        _pendingMap = null;
        if (map.Refusal is not null)
        {
            completion.TrySetException(map.Refusal);
            return;
        }

        try
        {
            _mapping = Read(map);
        }
        catch (OutOfMemoryException exception)
        {
            completion.TrySetException(exception);
            return;
        }

        completion.TrySetResult(true);
    }

    /// <summary>Copies a part of the buffer to where the application can get at it.</summary>
    private BufferMapping Read(PendingMap map)
    {
        var mapping = new BufferMapping(map.Mode, new ByteRange(map.Offset, map.Offset + map.Size));
        foreach (ByteRange written in _written.FindWritten(mapping.Part))
            Backend.Read(written.Start, mapping[written].Span);
        return mapping;
    }

    /// <summary>Copies back what the application may have changed.</summary>
    private void Write(BufferMapping mapping)
    {
        bool canReach = (Usage & (GpuBufferUsage.MapRead | GpuBufferUsage.MapWrite)) != 0;
        foreach (ByteRange range in mapping.Ranges)
        {
            if (canReach)
            {
                Backend.Write(range.Start, mapping[range].Span);
                AddWritten(range);
            }
            else if (!Device.Queue.Upload(this, range.Start, mapping[range].Span))
            {
                return;
            }
        }
    }

    /// <summary>A map that was asked for, and has not come yet.</summary>
    private sealed class PendingMap(PendingResult<bool> result, GpuMapMode mode, ulong offset, ulong size)
    {
        public PendingResult<bool> Result { get; } = result;

        public GpuMapMode Mode { get; } = mode;

        public ulong Offset { get; } = offset;

        public ulong Size { get; } = size;

        /// <summary>What was wrong with the call, or with the device. Null if the buffer will be mapped.</summary>
        public InvalidOperationException? Refusal { get; set; }
    }
}
