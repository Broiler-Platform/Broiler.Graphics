namespace Broiler.Graphics.WebGpu;

/// <summary>The side of a copy that is a buffer, with texels in it.</summary>
/// <remarks>
/// Texels lie in blocks, blocks in rows, and rows in images. A block is a single texel, unless the format is compressed. An image is a
/// layer of a 2D texture, or a slice of a 3D one.
/// </remarks>
/// <param name="Buffer">The buffer.</param>
/// <param name="Offset">Where the texels begin, in bytes. This has to be a multiple of what a block takes up, or of 4 for depth and stencil.</param>
/// <param name="BytesPerRow">From one row of blocks to the next. This has to be a multiple of 256, and may be left out if there is only one row.</param>
/// <param name="RowsPerImage">How many rows of blocks there are from one image to the next. This may be left out if there is only one image.</param>
public readonly record struct GpuTexelCopyBufferInfo(GpuBuffer Buffer, ulong Offset = 0, uint? BytesPerRow = null, uint? RowsPerImage = null)
{
    internal GpuTexelCopyBufferLayout Layout => new(Offset, BytesPerRow, RowsPerImage);
}

/// <summary>How texels lie in memory of the application. Unlike in a buffer, they may begin anywhere there, and their rows may have any length.</summary>
/// <param name="Offset">Where the texels begin, in bytes.</param>
/// <param name="BytesPerRow">From one row of blocks to the next. This may be left out if there is only one row.</param>
/// <param name="RowsPerImage">How many rows of blocks there are from one image to the next. This may be left out if there is only one image.</param>
public readonly record struct GpuTexelCopyBufferLayout(ulong Offset = 0, uint? BytesPerRow = null, uint? RowsPerImage = null);

/// <summary>The side of a copy that is a texture.</summary>
/// <param name="Texture">The texture.</param>
/// <param name="MipLevel">Which mip level of it.</param>
/// <param name="Origin">Where the copy begins in that. For a compressed format, this has to be at the corner of a block.</param>
/// <param name="Aspect">Which part of a format that has both depth and stencil. Between textures it is always both, and in a buffer never.</param>
public readonly record struct GpuTexelCopyTextureInfo(GpuTexture Texture, uint MipLevel = 0, GpuOrigin3D Origin = default, GpuTextureAspect Aspect = GpuTextureAspect.All);
