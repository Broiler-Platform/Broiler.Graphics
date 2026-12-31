using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Null;

/// <summary>A texture with memory of its own.</summary>
internal sealed class NullTexture(TexturePlan plan) : IGpuBackendTexture
{
    /// <summary>An array for each layer or slice of each mip level, with depth and stencil apart. It is there only once somebody needs it.</summary>
    private readonly Dictionary<(GpuTextureAspect Part, uint Level, uint Image), byte[]> _images = [];

    /// <summary>Whether an image of it does not fit into an array.</summary>
    public bool IsTooLarge => GetParts(GpuTextureAspect.All).Any(part =>
    {
        TexelRegion largest = GetAll(new TextureRange(part, 0, 1, 0, 1), level: 0);
        (uint width, uint height, uint bytes) = GetBlock(part);
        return (ulong)(largest.Width / width) * (largest.Height / height) * bytes > (ulong)Array.MaxLength;
    });

    /// <summary>The parts that an aspect stands for: depth and stencil, if the format has both and all of it is meant.</summary>
    public GpuTextureAspect[] GetParts(GpuTextureAspect aspect) =>
        aspect == GpuTextureAspect.All && plan.Format is GpuTextureFormat.Depth24PlusStencil8 or GpuTextureFormat.Depth32FloatStencil8
            ? [GpuTextureAspect.DepthOnly, GpuTextureAspect.StencilOnly]
            : [aspect];

    /// <summary>All that some layers have in a mip level, or that a 3D texture has there.</summary>
    public TexelRegion GetAll(in TextureRange layers, uint level)
    {
        TexelBlock block = TexelBlock.Of(plan.Format, layers.Aspect);
        return new TexelRegion(
            layers with { BaseMipLevel = level, MipLevelCount = 1 }, 0, 0, 0,
            Halve(plan.Size.Width, block.Width), Halve(plan.Size.Height, block.Height), plan.Dimension == GpuTextureDimension.D3 ? Halve(plan.Size.DepthOrArrayLayers, 1) : 1);

        // Blocks are always whole, so a small level can be larger in memory than what one sees of it.
        uint Halve(uint length, uint block) => (Math.Max(1, length >> (int)level) + block - 1) / block * block;
    }

    /// <summary>The rows of blocks in a box, one image after the other.</summary>
    /// <param name="part">One of <see cref="GetParts"/>.</param>
    /// <returns>Where the row is, counted from the beginning of the box, and its bytes.</returns>
    public IEnumerable<(uint Image, uint Row, ArraySegment<byte> Bytes)> GetRows(GpuTextureAspect part, TexelRegion box)
    {
        uint level = box.Range.BaseMipLevel;
        (uint width, uint height, uint bytes) = GetBlock(part);
        TexelRegion all = GetAll(box.Range, level);
        uint pitch = all.Width / width * bytes;

        // Either there are layers or slices, and what there is not begins at 0 and is one.
        for (uint image = 0; image < box.Range.ArrayLayerCount * box.Depth; image++)
        {
            (GpuTextureAspect, uint, uint) place = (part, level, box.Range.BaseArrayLayer + box.Z + image);
            if (!_images.TryGetValue(place, out byte[]? memory))
                _images[place] = memory = NullBuffer.Allocate((int)(pitch * (all.Height / height)));
            for (uint row = 0; row < box.Height / height; row++)
                yield return (image, row, new ArraySegment<byte>(memory, (int)((box.Y / height + row) * pitch + box.X / width * bytes), (int)(box.Width / width * bytes)));
        }
    }

    public void Dispose() => _images.Clear();

    /// <summary>The block of a part, with all of its samples. If it has no form in a buffer, nobody can ever read it, so it takes no memory here.</summary>
    private TexelBlock GetBlock(GpuTextureAspect part)
    {
        TexelBlock block = TexelBlock.Of(plan.Format, part);
        return block with { Bytes = block.Bytes * plan.SampleCount };
    }
}
