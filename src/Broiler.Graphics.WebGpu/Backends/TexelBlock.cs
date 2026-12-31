namespace Broiler.Graphics.WebGpu.Backends;

/// <summary>The least that can be copied of a texture: a block of texels if the format is compressed, and a single texel otherwise.</summary>
/// <param name="Width">How many texels wide it is.</param>
/// <param name="Height">How many texels high it is.</param>
/// <param name="Bytes">How many bytes it takes up in a buffer. 0 if it has no form there, like the depth of some formats.</param>
public readonly record struct TexelBlock(uint Width, uint Height, uint Bytes)
{
    /// <summary>The block of a format.</summary>
    /// <param name="aspect">
    /// What a <see cref="TextureRange"/> says: depth or stencil, if the format has both and only one is meant. Both together have no form
    /// in a buffer.
    /// </param>
    public static TexelBlock Of(GpuTextureFormat format, GpuTextureAspect aspect)
    {
        TextureFormatInfo info = TextureFormats.Get(format);
        TextureAspectInfo? part = info.HasDepthAndStencil ? info.GetPart(aspect) : info.OnlyPart;
        return new TexelBlock(info.BlockWidth, info.BlockHeight, part?.Bytes ?? 0);
    }
}
