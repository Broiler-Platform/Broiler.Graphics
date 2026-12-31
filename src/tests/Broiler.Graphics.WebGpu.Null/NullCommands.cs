using System;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Null;

/// <summary>Carries out copies and clears, and nothing else. What a draw or a dispatch would have written stays as it was.</summary>
internal sealed partial class NullCommands : ICommandTarget
{
    public void CopyBufferToBuffer(IGpuBackendBuffer source, ulong sourceOffset, IGpuBackendBuffer destination, ulong destinationOffset, ulong size) =>
        GetBytes(source, sourceOffset, size).CopyTo(GetBytes(destination, destinationOffset, size));

    public void CopyBufferToTexture(IGpuBackendBuffer source, in TexelLayout sourceLayout, IGpuBackendTexture destination, in TexelRegion destinationRegion)
    {
        foreach ((uint image, uint row, ArraySegment<byte> texels) in ((NullTexture)destination).GetRows(destinationRegion.Range.Aspect, destinationRegion))
            GetRow(source, sourceLayout, image, row, texels.Count).CopyTo(texels);
    }

    public void CopyTextureToBuffer(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendBuffer destination, in TexelLayout destinationLayout)
    {
        foreach ((uint image, uint row, ArraySegment<byte> texels) in ((NullTexture)source).GetRows(sourceRegion.Range.Aspect, sourceRegion))
            texels.AsSpan().CopyTo(GetRow(destination, destinationLayout, image, row, texels.Count));
    }

    public void CopyTextureToTexture(IGpuBackendTexture source, in TexelRegion sourceRegion, IGpuBackendTexture destination, in TexelRegion destinationRegion)
    {
        (var from, var to) = ((NullTexture)source, (NullTexture)destination);
        foreach (GpuTextureAspect part in from.GetParts(sourceRegion.Range.Aspect))
        {
            foreach (((_, _, ArraySegment<byte> texels), (_, _, ArraySegment<byte> place)) in from.GetRows(part, sourceRegion).Zip(to.GetRows(part, destinationRegion)))
                texels.AsSpan().CopyTo(place);
        }
    }

    public void ClearBuffer(IGpuBackendBuffer buffer, ulong offset, ulong size) => GetBytes(buffer, offset, size).Clear();

    public void ClearTexture(IGpuBackendTexture texture, in TextureRange range)
    {
        var cleared = (NullTexture)texture;
        foreach (GpuTextureAspect part in cleared.GetParts(range.Aspect))
        {
            for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
            {
                foreach ((_, _, ArraySegment<byte> texels) in cleared.GetRows(part, cleared.GetAll(range, level)))
                    texels.AsSpan().Clear();
            }
        }
    }

    /// <summary>No query has ever counted anything, and no time has passed. So all answers are 0.</summary>
    public void ResolveQuerySet(IGpuBackendQuerySet querySet, uint firstQuery, uint queryCount, IGpuBackendBuffer destination, ulong destinationOffset) =>
        GetBytes(destination, destinationOffset, 8ul * queryCount).Clear();

    private static Span<byte> GetBytes(IGpuBackendBuffer buffer, ulong offset, ulong size) => ((NullBuffer)buffer).Bytes.AsSpan((int)offset, (int)size);

    /// <summary>Where a row of blocks lies in a buffer.</summary>
    private static Span<byte> GetRow(IGpuBackendBuffer buffer, in TexelLayout layout, uint image, uint row, int length) =>
        GetBytes(buffer, layout.Offset + ((ulong)image * layout.RowsPerImage + row) * layout.BytesPerRow, (ulong)length);
}
