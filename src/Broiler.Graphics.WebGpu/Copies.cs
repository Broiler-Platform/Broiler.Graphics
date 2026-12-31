using System;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>The rules on what a copy reads and writes, and what backends get to see of it.</summary>
/// <remarks>
/// Each of the methods that look for problems returns the first one, or null if there is none. Then it has allocated nothing. So flags are
/// compared by hand here, because <see cref="Enum.HasFlag"/> allocates until the code is optimized.
/// </remarks>
internal static class Copies
{
    private const uint RowAlignment = 256;

    /// <summary>What keeps a buffer from being the source or the destination of a command.</summary>
    /// <param name="role">Which of the two it is.</param>
    private static string? FindUseProblem(GpuDevice device, string role, GpuBuffer buffer, GpuBufferUsage usage) =>
        buffer.FindProblem(device) is { } problem ? $"{problem} It is to be the {role}."
        : (buffer.Usage & usage) == 0 ? $"The {role} needs the usage {usage}, and the {buffer} has {buffer.Usage}."
        : null;

    /// <summary>What keeps some bytes of a buffer from being the source or the destination of a command.</summary>
    /// <param name="alignment">The offset has to be a multiple of this.</param>
    public static string? FindProblem(GpuDevice device, string role, GpuBuffer buffer, GpuBufferUsage usage, ulong offset, ulong size, uint alignment = 4) =>
        FindUseProblem(device, role, buffer, usage)
        ?? (offset % alignment != 0 ? $"The {role} begins at byte {offset} of the {buffer}, and that has to be a multiple of {alignment}."
            : size % 4 != 0 ? $"The size is {size}, and it has to be a multiple of 4."
            : !buffer.Includes(offset, size) ? $"The {role} has {size} bytes from {offset} on, and the {buffer} has {buffer.Size}."
            : null);

    /// <summary>What is wrong with a copy between a buffer and a texture.</summary>
    /// <param name="isToBuffer">Whether the buffer is the destination.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-texture-buffer-copy</remarks>
    public static string? FindProblem(GpuDevice device, in GpuTexelCopyBufferInfo buffer, in GpuTexelCopyTextureInfo texture, GpuExtent3D size, bool isToBuffer)
    {
        string? problem = isToBuffer
            ? FindTextureProblem(device, "source", texture, size, GpuTextureUsage.CopySrc) ?? FindUseProblem(device, "destination", buffer.Buffer, GpuBufferUsage.CopyDst)
            : FindUseProblem(device, "source", buffer.Buffer, GpuBufferUsage.CopySrc) ?? FindTextureProblem(device, "destination", texture, size, GpuTextureUsage.CopyDst);
        problem ??= FindPartProblem(texture, isToBuffer);
        if (problem is not null)
            return problem;

        TextureFormatInfo format = texture.Texture.Info;
        uint alignment = format.Color is null ? 4 : GetCopiedPart(format, texture.Aspect).Bytes;
        return buffer.Offset % alignment != 0 ? $"The texels begin at byte {buffer.Offset} of the {buffer.Buffer}, and for the format {format.Format} that has to be a multiple of {alignment}."
            : buffer.BytesPerRow % RowAlignment > 0 ? $"{nameof(buffer.BytesPerRow)} is {buffer.BytesPerRow}, and it has to be a multiple of {RowAlignment}."
            : FindLayoutProblem(buffer.Layout, texture, size, buffer.Buffer.Size, buffer.Buffer);
    }

    /// <summary>What keeps texels from being written into a texture from memory of the application.</summary>
    /// <param name="length">How many bytes there are.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpuqueue-writetexture</remarks>
    public static string? FindProblem(GpuDevice device, in GpuTexelCopyBufferLayout data, ulong length, in GpuTexelCopyTextureInfo texture, GpuExtent3D size) =>
        FindTextureProblem(device, "destination", texture, size, GpuTextureUsage.CopyDst)
        ?? texture.Texture.FindUseProblem()
        ?? FindPartProblem(texture, isToBuffer: false)
        ?? FindLayoutProblem(data, texture, size, length, buffer: null);

    /// <summary>What is wrong with a copy from a texture to a texture.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpucommandencoder-copytexturetotexture</remarks>
    public static string? FindProblem(GpuDevice device, in GpuTexelCopyTextureInfo source, in GpuTexelCopyTextureInfo destination, GpuExtent3D size)
    {
        if ((FindTextureProblem(device, "source", source, size, GpuTextureUsage.CopySrc) ?? FindTextureProblem(device, "destination", destination, size, GpuTextureUsage.CopyDst)) is { } problem)
            return problem;

        (GpuTexture from, GpuTexture to) = (source.Texture, destination.Texture);
        if (from.SampleCount != to.SampleCount)
            return $"The {from} has {from.SampleCount} samples of each texel, and the {to} has {to.SampleCount}.";
        if (from.Info.Linear != to.Info.Linear)
            return $"The {from} has the format {from.Format}, and the {to} has {to.Format}. These may differ only in whether they are sRGB.";
        if (from.Info.HasDepthAndStencil && (source.Aspect != GpuTextureAspect.All || destination.Aspect != GpuTextureAspect.All))
            return $"The format {from.Format} has both depth and stencil, and from texture to texture only both can be copied together.";
        return from == to && source.MipLevel == destination.MipLevel && Overlap(from, source.Origin.Z, destination.Origin.Z, size.DepthOrArrayLayers)
            ? $"The source and the destination overlap, in mip level {source.MipLevel} of the {from}."
            : null;
    }

    /// <summary>The bytes of a buffer from the first texel of a copy to the last one, and whether the copy leaves out some of them.</summary>
    /// <remarks>Both ends are at multiples of 4, because nothing smaller than that can be cleared.</remarks>
    public static (ByteRange Bytes, bool HasGaps) GetBytes(in TexelLayout layout, GpuTextureFormat format, in TexelRegion region)
    {
        (uint width, uint height, uint size) = TexelBlock.Of(format, region.Range.Aspect);
        ulong rowBytes = region.Width / width * size, rows = region.Height / height, images = region.Range.ArrayLayerCount * region.Depth;
        ulong end = layout.Offset + ((images - 1) * layout.RowsPerImage + rows - 1) * layout.BytesPerRow + rowBytes;
        var bytes = new ByteRange(layout.Offset & ~3ul, (end + 3) & ~3ul);
        return (bytes, bytes.Length > images * rows * rowBytes);
    }

    /// <summary>What a backend gets to see of a box of texels.</summary>
    public static TexelRegion GetRegion(in GpuTexelCopyTextureInfo place, GpuExtent3D size)
    {
        (GpuTexture texture, uint level, (uint x, uint y, uint z), GpuTextureAspect aspect) = place;
        bool hasLayers = texture.Dimension == GpuTextureDimension.D2;
        var range = new TextureRange(texture.Info.Simplify(aspect), level, 1, hasLayers ? z : 0, hasLayers ? size.DepthOrArrayLayers : 1);
        return new TexelRegion(range, x, y, hasLayers ? 0 : z, size.Width, size.Height, hasLayers ? 1 : size.DepthOrArrayLayers);
    }

    /// <summary>What a backend gets to see of the texels in a buffer.</summary>
    /// <remarks>
    /// With a single row or a single image, nothing depends on the way to the next one, so a page can leave that out or say any number.
    /// A backend may have to pass it on all the same. So it always gets the least that fits.
    /// </remarks>
    public static TexelLayout GetLayout(in GpuTexelCopyBufferInfo buffer, in GpuTexelCopyTextureInfo texture, GpuExtent3D size)
    {
        TexelBlock block = TexelBlock.Of(texture.Texture.Format, texture.Aspect);
        uint rows = size.Height / block.Height, rowBytes = size.Width / block.Width * block.Bytes;
        return new TexelLayout(
            buffer.Offset,
            rows > 1 || size.DepthOrArrayLayers > 1 ? buffer.BytesPerRow!.Value : AlignRow(rowBytes),
            size.DepthOrArrayLayers > 1 ? buffer.RowsPerImage!.Value : rows);
    }

    /// <summary>The least that there can be from one row of blocks in a buffer to the next.</summary>
    public static uint AlignRow(uint rowBytes) => (rowBytes + RowAlignment - 1) / RowAlignment * RowAlignment;

    /// <summary>What keeps a box of texels from being the source or the destination of a copy.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gputexelcopytextureinfo</remarks>
    private static string? FindTextureProblem(GpuDevice device, string role, in GpuTexelCopyTextureInfo place, GpuExtent3D size, GpuTextureUsage usage)
    {
        (GpuTexture texture, uint level, (uint x, uint y, uint z), GpuTextureAspect aspect) = place;
        (uint width, uint height, uint depth) = size;
        if (texture.FindProblem(device) is { } problem)
            return $"{problem} It is to be the {role}.";
        if ((texture.Usage & usage) == 0)
            return $"The {role} needs the usage {usage}, and the {texture} has {texture.Usage}.";
        if (level >= texture.MipLevelCount)
            return $"The {role} is in mip level {level}, and the {texture} has only {texture.MipLevelCount}, counted from 0.";

        TextureFormatInfo format = texture.Info;
        if (aspect != GpuTextureAspect.All && format.GetPart(aspect) is null)
            return $"The {role} is {aspect}, which the format {format.Format} does not have.";
        if (x % format.BlockWidth != 0 || y % format.BlockHeight != 0)
            return $"The {role} begins at ({x}, {y}) in the {texture}, and that has to be a multiple of {format.BlockWidth}x{format.BlockHeight}, which is a block of the format {format.Format}.";
        if (width % format.BlockWidth != 0 || height % format.BlockHeight != 0)
            return $"The size is {width}x{height}, and that has to be a multiple of {format.BlockWidth}x{format.BlockHeight}, which is a block of the format {format.Format}.";

        GpuExtent3D whole = texture.GetLevelSize(level);
        if ((ulong)x + width > whole.Width || (ulong)y + height > whole.Height || (ulong)z + depth > whole.DepthOrArrayLayers)
            return $"The {role} has {width}x{height}x{depth} texels from ({x}, {y}, {z}) on, and mip level {level} of the {texture} has {whole.Width}x{whole.Height}x{whole.DepthOrArrayLayers}.";

        // By its letter, the specification wants all layers as well. But the suite copies some of them.
        if ((format.Color is null || texture.SampleCount > 1) && (width != whole.Width || height != whole.Height))
        {
            string reason = format.Color is null ? $"the format {format.Format}" : $"{texture.SampleCount} samples of each texel";
            return $"The size is {width}x{height}, and mip level {level} of the {texture} has {whole.Width}x{whole.Height}. With {reason}, only all of this can be copied.";
        }

        return null;
    }

    /// <summary>What keeps a part of a texture from being copied from or to a buffer, wherever the texels are there.</summary>
    private static string? FindPartProblem(in GpuTexelCopyTextureInfo texture, bool isToBuffer)
    {
        TextureFormatInfo format = texture.Texture.Info;
        if (texture.Texture.SampleCount > 1)
            return $"The {texture.Texture} has {texture.Texture.SampleCount} samples of each texel, and these cannot be copied from or to a buffer.";
        if (texture.Aspect == GpuTextureAspect.All && format.HasDepthAndStencil)
            return $"The format {format.Format} has both depth and stencil, and only one of them can be copied from or to a buffer at a time.";

        TextureAspectInfo part = GetCopiedPart(format, texture.Aspect);
        return (isToBuffer ? part.CanCopyToBuffer : part.CanCopyFromBuffer)
            ? null
            : $"The {(part == format.Stencil ? "stencil" : "depth")} of the format {format.Format} cannot be copied {(isToBuffer ? "to" : "from")} a buffer.";
    }

    /// <summary>What keeps texels from lying as described.</summary>
    /// <param name="length">How many bytes there are for them.</param>
    /// <param name="buffer">Where the bytes are. Null if they are in memory of the application.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-linear-texture-data</remarks>
    private static string? FindLayoutProblem(in GpuTexelCopyBufferLayout layout, in GpuTexelCopyTextureInfo texture, GpuExtent3D size, ulong length, GpuBuffer? buffer)
    {
        TextureFormatInfo format = texture.Texture.Info;
        (ulong offset, uint? bytesPerRow, uint? rowsPerImage) = layout;
        (uint rowBytes, uint rows, uint images) = (size.Width / format.BlockWidth * GetCopiedPart(format, texture.Aspect).Bytes, size.Height / format.BlockHeight, size.DepthOrArrayLayers);
        if (bytesPerRow is null && (rows > 1 || images > 1))
            return $"There is more than one row of blocks, so {nameof(layout.BytesPerRow)} is needed.";
        if (rowsPerImage is null && images > 1)
            return $"There is more than one image, so {nameof(layout.RowsPerImage)} is needed.";
        if (bytesPerRow < rowBytes)
            return $"{nameof(layout.BytesPerRow)} is {bytesPerRow}, and a row of what is copied has {rowBytes} bytes.";
        if (rowsPerImage < rows)
            return $"{nameof(layout.RowsPerImage)} is {rowsPerImage}, and what is copied has {rows} rows of blocks.";

        // The last image and the last row only have to be as long as what is copied of them.
        UInt128 end = offset;
        if (images > 0)
            end += (UInt128)(bytesPerRow ?? 0) * (rowsPerImage ?? 0) * (images - 1);
        if (images > 0 && rows > 0)
            end += (ulong)(bytesPerRow ?? 0) * (rows - 1) + rowBytes;
        return end > length ? $"The texels reach up to byte {end} of the {(buffer is null ? "data" : buffer)}, and that has {length}." : null;
    }

    /// <summary>What is copied from or to a buffer, if the aspect stands for one part.</summary>
    private static TextureAspectInfo GetCopiedPart(TextureFormatInfo format, GpuTextureAspect aspect) => format.GetPart(aspect) ?? format.OnlyPart;

    /// <summary>Whether two parts of a mip level have something in common. All of a 3D texture counts as one there, while the layers of a 2D texture are apart.</summary>
    private static bool Overlap(GpuTexture texture, uint first, uint second, uint layers) =>
        texture.Dimension != GpuTextureDimension.D2 || Math.Max(first, second) - Math.Min(first, second) < layers;
}
