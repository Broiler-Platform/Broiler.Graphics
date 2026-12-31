using System.Collections;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Keeps count of which layers of which mip levels have something in them. All others are to read as zero, whatever is in the memory there.</summary>
/// <param name="aspects">2 if the format has both depth and stencil, because each of them may be written alone. 1 otherwise.</param>
internal sealed class WrittenSubresources(int aspects, int levels, int layers)
{
    private readonly BitArray _isWritten = new(aspects * levels * layers);

    public void Set(in TextureRange range, bool isWritten)
    {
        for (int aspect = FirstAspect(range); aspect <= LastAspect(range); aspect++)
        {
            for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
            {
                for (uint layer = range.BaseArrayLayer; layer < range.BaseArrayLayer + range.ArrayLayerCount; layer++)
                    _isWritten[Index(aspect, level, layer)] = isWritten;
            }
        }
    }

    /// <summary>Whether all of them have something in them.</summary>
    public bool Includes(in TextureRange range)
    {
        for (int aspect = FirstAspect(range); aspect <= LastAspect(range); aspect++)
        {
            for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
            {
                for (uint layer = range.BaseArrayLayer; layer < range.BaseArrayLayer + range.ArrayLayerCount; layer++)
                {
                    if (!_isWritten[Index(aspect, level, layer)])
                        return false;
                }
            }
        }

        return true;
    }

    /// <summary>What has nothing in it. Layers of the same level that come one after the other are in one range.</summary>
    public IEnumerable<TextureRange> FindUnwritten(TextureRange range)
    {
        uint end = range.BaseArrayLayer + range.ArrayLayerCount;
        for (int aspect = FirstAspect(range); aspect <= LastAspect(range); aspect++)
        {
            GpuTextureAspect name = aspects == 1 ? GpuTextureAspect.All : aspect == 0 ? GpuTextureAspect.DepthOnly : GpuTextureAspect.StencilOnly;
            for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
            {
                uint first = range.BaseArrayLayer;
                for (uint layer = first; layer <= end; layer++)
                {
                    if (layer < end && !_isWritten[Index(aspect, level, layer)])
                        continue;
                    if (layer > first)
                        yield return new TextureRange(name, level, 1, first, layer - first);
                    first = layer + 1;
                }
            }
        }
    }

    // The depth is the first aspect, and the stencil the second. If there is only one, it is the first, whatever a range calls it.
    private int FirstAspect(in TextureRange range) => aspects > 1 && range.Aspect == GpuTextureAspect.StencilOnly ? 1 : 0;

    private int LastAspect(in TextureRange range) => aspects > 1 && range.Aspect != GpuTextureAspect.DepthOnly ? 1 : 0;

    private int Index(int aspect, uint level, uint layer) => (aspect * levels + (int)level) * layers + (int)layer;
}
