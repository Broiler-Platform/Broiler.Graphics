using System;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Where blocks lie in an array.</summary>
/// <param name="Origin">The first of them, counted in blocks and images.</param>
/// <param name="Bytes">How many bytes each of them has.</param>
internal readonly record struct Blocks(uint Offset, uint BytesPerRow, uint RowsPerImage, GpuOrigin3D Origin, uint Bytes)
{
    /// <summary>How long an array has to be for them.</summary>
    public uint GetLength(GpuExtent3D count) => (uint)At(count.Width - 1, count.Height - 1, count.DepthOrArrayLayers - 1) + Bytes;

    /// <summary>Copies them one by one, by the formula of the specification.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-texel-block-byte-offset</remarks>
    public static void Copy(byte[] source, Blocks from, byte[] destination, Blocks to, GpuExtent3D count)
    {
        for (uint z = 0; z < count.DepthOrArrayLayers; z++)
        {
            for (uint y = 0; y < count.Height; y++)
            {
                for (uint x = 0; x < count.Width; x++)
                    source.AsSpan(from.At(x, y, z), (int)from.Bytes).CopyTo(destination.AsSpan(to.At(x, y, z)));
            }
        }
    }

    private int At(uint x, uint y, uint z) => (int)(Offset + ((Origin.Z + z) * RowsPerImage + Origin.Y + y) * BytesPerRow + (Origin.X + x) * Bytes);
}
