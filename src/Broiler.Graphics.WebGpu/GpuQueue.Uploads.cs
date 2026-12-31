using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

// How bytes of the application get to the GPU: the CPU writes them into memory that both can reach, and the GPU copies them from there. A
// submission costs far more than a small copy, and an application writes many small things for each frame. So the copies are gathered, and
// go along with the next submission.
public sealed partial class GpuQueue
{
    // How much memory small things share. Mostly the least is enough for a frame.
    private const ulong LeastMemory = 64 << 10;
    private const ulong MostSharedMemory = 4 << 20;

    // With so many bytes or copies, nobody waits for the next submission. The GPU can begin, and all of it comes back earlier.
    private const ulong MostGatheredBytes = 64 << 20;
    private const int MostGatheredCopies = 10_000;

    /// <summary>All memory that the copies read from.</summary>
    private readonly List<GpuBuffer> _memory = [];

    /// <summary>The copies. Null if there are none.</summary>
    private CommandStream? _uploads;
    private int _gatheredCopies;
    private ulong _gatheredBytes;

    /// <summary>The memory that still has room, and where that begins.</summary>
    private GpuBuffer? _open;
    private ulong _openFrom;

    /// <summary>The most memory for one copy. Tests set this lower, to see copies that are cut into pieces.</summary>
    internal ulong MostMemory { get; set; }

    /// <summary>Where to record the copies.</summary>
    private CommandStream Uploads => _uploads ??= Device.Resources!.Streams.Rent();

    /// <summary>Writes bytes into a buffer. They are taken at once, so the application can change them after this call.</summary>
    /// <param name="buffer">Needs <see cref="GpuBufferUsage.CopyDst"/>. It must not be destroyed, or mapped, or about to be.</param>
    /// <param name="bufferOffset">Where the bytes go. This has to be a multiple of 4.</param>
    /// <param name="data">The bytes. Their number has to be a multiple of 4.</param>
    /// <exception cref="InvalidOperationException">The number of bytes is not a multiple of 4.</exception>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpuqueue-writebuffer</remarks>
    public void WriteBuffer(GpuBuffer buffer, ulong bufferOffset, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (data.Length % 4 != 0)
            throw new InvalidOperationException($"What is written into a buffer has to be a multiple of 4 bytes, and this is {data.Length}.");

        string? problem = Copies.FindProblem(Device, "destination", buffer, GpuBufferUsage.CopyDst, bufferOffset, (ulong)data.Length) ?? buffer.FindUseProblem();
        if (problem is null)
            Upload(buffer, bufferOffset, data);
        else
            Device.Report(GpuErrorFilter.Validation, $"The data could not be written into the {buffer}. {problem}");
    }

    /// <summary>Writes texels into a texture. They are taken at once, so the application can change them after this call.</summary>
    /// <param name="destination">Needs <see cref="GpuTextureUsage.CopyDst"/>. The texture must not be destroyed.</param>
    /// <param name="data">The memory that has the texels.</param>
    /// <param name="dataLayout">How they lie there.</param>
    /// <param name="size">How many texels: whole blocks, and all of a mip level if the format is for depth or stencil.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpuqueue-writetexture</remarks>
    public void WriteTexture(in GpuTexelCopyTextureInfo destination, ReadOnlySpan<byte> data, in GpuTexelCopyBufferLayout dataLayout, GpuExtent3D size)
    {
        ArgumentNullException.ThrowIfNull(destination.Texture);
        uint bytesPerRow = dataLayout.BytesPerRow ?? 0;
        if (Copies.FindProblem(Device, dataLayout, (ulong)data.Length, destination, size) is not { } problem)
            Upload(destination, data[(int)dataLayout.Offset..], bytesPerRow, (ulong)bytesPerRow * (dataLayout.RowsPerImage ?? 0), size);
        else
            Device.Report(GpuErrorFilter.Validation, $"The data could not be written into the {destination.Texture}. {problem}");
    }

    /// <summary>Has the GPU copy bytes into a buffer, with no more questions about that.</summary>
    /// <returns>Whether it will. If there is not enough memory, the device has an error.</returns>
    internal bool Upload(GpuBuffer destination, ulong offset, ReadOnlySpan<byte> bytes)
    {
        var length = (ulong)bytes.Length;
        if (length == 0)
            return true;
        if (Rent("copy of the data for the buffer", destination.Label, length, alignment: 4) is not var (memory, start))
            return false;

        memory.Backend.Write(start, bytes);
        Uploads.CopyBufferToBuffer(memory, start, destination, offset, length);
        CountUpload(length);
        return true;
    }

    /// <summary>Submits what was uploaded, if there is anything.</summary>
    internal void SubmitUploads()
    {
        if (_uploads is not null)
            SubmitAll();
    }

    /// <summary>The same, but only if something was uploaded into this thing.</summary>
    internal void SubmitUploadsTo(GpuResource destination)
    {
        if (_uploads is not null && _uploads.Names(destination))
            SubmitAll();
    }

    /// <summary>Has the GPU copy a box of texels into a texture.</summary>
    /// <param name="data">The texels, from the first one on.</param>
    /// <returns>Whether it will. If there is not enough memory, the device has an error.</returns>
    private bool Upload(in GpuTexelCopyTextureInfo destination, ReadOnlySpan<byte> data, uint bytesPerRow, ulong bytesPerImage, GpuExtent3D size)
    {
        (GpuTexture texture, _, GpuOrigin3D origin, GpuTextureAspect aspect) = destination;
        (uint blockWidth, uint blockHeight, uint blockBytes) = TexelBlock.Of(texture.Format, aspect);
        (uint rowBytes, uint rows, uint images) = (size.Width / blockWidth * blockBytes, size.Height / blockHeight, size.DepthOrArrayLayers);
        uint pitch = Copies.AlignRow(rowBytes);
        ulong length = (ulong)pitch * rows * images;
        if (length == 0)
            return true;

        if (length > MostMemory && (images > 1 || (rows > 1 && texture.Info.Color is not null)))
        {
            // One half of the images goes first, or of the rows if there is only one image. Depth and stencil have to stay whole.
            uint half = (images > 1 ? images : rows) / 2, height = half * blockHeight;
            (GpuExtent3D first, GpuExtent3D second, GpuOrigin3D next, ulong start) = images > 1
                ? (size with { DepthOrArrayLayers = half }, size with { DepthOrArrayLayers = images - half }, origin with { Z = origin.Z + half }, half * bytesPerImage)
                : (size with { Height = height }, size with { Height = size.Height - height }, origin with { Y = origin.Y + height }, (ulong)half * bytesPerRow);
            return Upload(destination, data, bytesPerRow, bytesPerImage, first)
                && Upload(destination with { Origin = next }, data[(int)start..], bytesPerRow, bytesPerImage, second);
        }

        // Not every API can begin at any offset, but all of them can at multiples of 512.
        if (Rent("copy of the data for the texture", texture.Label, length, alignment: 512) is not var (memory, offset))
            return false;

        IGpuBackendBuffer backend = memory.Backend;
        for (uint image = 0; image < images; image++)
        {
            for (uint row = 0; row < rows; row++)
                backend.Write(offset + ((ulong)image * rows + row) * pitch, data.Slice((int)(image * bytesPerImage + (ulong)row * bytesPerRow), (int)rowBytes));
        }

        Uploads.CopyBufferToTexture(memory, new TexelLayout(offset, pitch, rows), texture, Copies.GetRegion(destination, size));
        CountUpload(length);
        return true;
    }

    /// <summary>Finds room for some bytes where the CPU can write them, and the GPU can copy them from.</summary>
    /// <param name="kind">What this is, for the error if there is no room.</param>
    /// <param name="label">That of the thing that the bytes are for.</param>
    /// <param name="alignment">They begin at a multiple of this.</param>
    /// <returns>Null if there is not enough memory. Then the device has an error.</returns>
    private (GpuBuffer Memory, ulong Start)? Rent(string kind, string label, ulong size, uint alignment)
    {
        ulong start = (_openFrom + alignment - 1) / alignment * alignment;
        if (_open is not null && _open.Includes(start, size))
        {
            _openFrom = start + size;
            return (_open, start);
        }

        // Small things share their memory. The more there was up to now, the more will probably come. A large one gets its own.
        const GpuBufferUsage Usage = GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc;
        ulong shared = Math.Min(Math.Clamp(_gatheredBytes, LeastMemory, MostSharedMemory), MostMemory);
        ulong length = size > shared / 2 ? size : shared;
        IGpuBackendBuffer? backend = Device.Create(
            kind,
            label,
            problem: null,
            (Plan: new BufferPlan(length, Usage), IsTooMuch: length > MostMemory),
            static (backend, order, label) => order.IsTooMuch ? CreationFailure.OutOfMemory : backend.CreateBuffer(order.Plan, label));
        if (backend is null)
            return null;

        var memory = new GpuBuffer(Device, new GpuBufferDescriptor { Label = label, Size = length, Usage = Usage }, backend, mapping: null);
        _memory.Add(memory);

        // Nobody ever sees what else is in it.
        memory.AddWritten(new ByteRange(0, length));
        if (length > size)
            (_open, _openFrom) = (memory, size);
        return (memory, 0);
    }

    /// <summary>Counts a copy that was gathered. The next submission takes it along. If there is none, a timer sees to it, or this does once it is enough.</summary>
    private void CountUpload(ulong bytes)
    {
        _gatheredBytes += bytes;
        _gatheredCopies++;
        if (_gatheredBytes >= MostGatheredBytes || _gatheredCopies >= MostGatheredCopies)
            SubmitAll();
        else
            Device.Resources!.LookLater();
    }

    /// <summary>Lets go of the memory that the uploads were in. It goes back when the GPU has made the copies.</summary>
    private void ReleaseMemory()
    {
        foreach (GpuBuffer memory in _memory)
            memory.Destroy();
        _memory.Clear();
        (_open, _openFrom, _gatheredBytes, _gatheredCopies) = (null, 0, 0, 0);
    }
}
