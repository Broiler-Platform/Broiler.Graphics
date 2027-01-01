using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Keeps count of what has something in it. All memory has junk in it at first, and after a pass has discarded it, and nobody may ever read that.</summary>
internal sealed class FakeContents(Action<bool, string> watch)
{
    private readonly Dictionary<FakeDevice.Buffer, WrittenBytes> _buffers = [];

    /// <summary>Each image that has something in it. Here, the slices of a 3D texture count one by one.</summary>
    private readonly HashSet<(FakeDevice.Texture Texture, GpuTextureAspect Aspect, uint Level, uint Image)> _images = [];

    /// <summary>What the pass that is open will leave behind.</summary>
    private readonly List<(FakeDevice.Texture Texture, GpuTextureAspect Aspect, uint Level, uint Image, bool IsStored)> _attachments = [];

    public void Write(FakeDevice.Buffer buffer, ulong offset, ulong size)
    {
        if (!_buffers.TryGetValue(buffer, out WrittenBytes? written))
            _buffers.Add(buffer, written = new WrittenBytes());
        written.Add(new ByteRange(offset, offset + size));
    }

    public void Read(FakeDevice.Buffer buffer, ulong offset, ulong size) =>
        watch(size == 0 || (_buffers.TryGetValue(buffer, out WrittenBytes? written) && written.Includes(new ByteRange(offset, offset + size))), "Something was read from a buffer that nobody has written.");

    public void Write(FakeDevice.Texture texture, in TextureRange range)
    {
        foreach ((GpuTextureAspect aspect, uint level, uint image) in GetImages(texture, range))
            _images.Add((texture, aspect, level, image));
    }

    /// <summary>Clears something. An application cannot do that with a texture, so this is always for what has nothing in it yet.</summary>
    public void Clear(FakeDevice.Texture texture, in TextureRange range)
    {
        watch(!GetImages(texture, range).Any(image => _images.Contains((texture, image.Aspect, image.Level, image.Image))), "A texture was cleared that had something in it.");
        Write(texture, range);
    }

    /// <summary>Writes a box. If that is not all of an image, there has to be something in the rest.</summary>
    public void Write(FakeDevice.Texture texture, in TexelRegion region)
    {
        int level = (int)region.Range.BaseMipLevel;
        bool isWhole = region.Width >= Math.Max(1, texture.Plan.Size.Width >> level) && region.Height >= Math.Max(1, texture.Plan.Size.Height >> level);
        foreach ((GpuTextureAspect aspect, uint image) in GetImages(texture, region))
        {
            watch(isWhole || _images.Contains((texture, aspect, region.Range.BaseMipLevel, image)), "Only a part of something was written that had nothing in it.");
            _images.Add((texture, aspect, region.Range.BaseMipLevel, image));
        }
    }

    public void Read(FakeDevice.Texture texture, in TextureRange range) =>
        watch(GetImages(texture, range).All(image => _images.Contains((texture, image.Aspect, image.Level, image.Image))), "Something was read from a texture that nobody has written.");

    public void Read(FakeDevice.Texture texture, in TexelRegion region)
    {
        uint level = region.Range.BaseMipLevel;
        watch(GetImages(texture, region).All(image => _images.Contains((texture, image.Aspect, level, image.Image))), "Something was read from a texture that nobody has written.");
    }

    /// <summary>What is announced for a pass or a dispatch, apart from what the pass draws to.</summary>
    public void Use(object thing, in TextureRange range, ResourceUses uses)
    {
        if ((uses & (ResourceUses.CopySource | ResourceUses.CopyDestination | ResourceUses.ColorAttachment | ResourceUses.DepthStencilAttachment)) != 0)
            return;
        if (thing is FakeDevice.Buffer buffer)
            Read(buffer, 0, buffer.Plan.Size);
        else
            Read((FakeDevice.Texture)thing, range);
    }

    public void Begin(in RenderPassPlan pass)
    {
        foreach (ColorAttachment color in pass.ColorAttachments)
        {
            Load((FakeDevice.TextureView?)color.View, GpuTextureAspect.All, color.DepthSlice, color.LoadOp, color.StoreOp);
            Load((FakeDevice.TextureView?)color.ResolveTarget, GpuTextureAspect.All, 0, GpuLoadOp.Clear, GpuStoreOp.Store);
        }

        if (pass.DepthStencilAttachment is not { } depthStencil)
            return;
        var view = (FakeDevice.TextureView)depthStencil.View;
        TextureFormatInfo format = TextureFormats.Get(view.Plan.Format);
        if (format.Depth is not null)
            Load(view, GpuTextureAspect.DepthOnly, 0, depthStencil.DepthLoadOp, depthStencil.DepthStoreOp);
        if (format.Stencil is not null)
            Load(view, GpuTextureAspect.StencilOnly, 0, depthStencil.StencilLoadOp, depthStencil.StencilStoreOp);
    }

    public void End()
    {
        foreach ((FakeDevice.Texture texture, GpuTextureAspect aspect, uint level, uint image, bool isStored) in _attachments)
        {
            if (isStored)
                _images.Add((texture, aspect, level, image));
            else
                _images.Remove((texture, aspect, level, image));
        }

        _attachments.Clear();
    }

    private void Load(FakeDevice.TextureView? view, GpuTextureAspect aspect, uint slice, GpuLoadOp loadOp, GpuStoreOp storeOp)
    {
        if (view is null)
            return;

        var texture = (FakeDevice.Texture)view.Plan.Texture;
        TextureRange range = view.Plan.Range;
        GpuTextureAspect part = GetParts(texture, aspect)[0];
        uint image = range.BaseArrayLayer + slice;
        watch(loadOp == GpuLoadOp.Clear || _images.Contains((texture, part, range.BaseMipLevel, image)), "A render pass loaded something that nobody has written.");
        _attachments.Add((texture, part, range.BaseMipLevel, image, storeOp == GpuStoreOp.Store));
    }

    /// <summary>Depth and stencil if a format has both and all is meant, and otherwise one name for the only thing that there is.</summary>
    private static GpuTextureAspect[] GetParts(FakeDevice.Texture texture, GpuTextureAspect aspect) =>
        !TextureFormats.Get(texture.Plan.Format).HasDepthAndStencil ? [GpuTextureAspect.All]
        : aspect == GpuTextureAspect.All ? [GpuTextureAspect.DepthOnly, GpuTextureAspect.StencilOnly]
        : [aspect];

    private static IEnumerable<(GpuTextureAspect Aspect, uint Level, uint Image)> GetImages(FakeDevice.Texture texture, TextureRange range)
    {
        foreach (GpuTextureAspect aspect in GetParts(texture, range.Aspect))
        {
            for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
            {
                uint slices = texture.Plan.Dimension == GpuTextureDimension.D3 ? Math.Max(1, texture.Plan.Size.DepthOrArrayLayers >> (int)level) : range.ArrayLayerCount;
                for (uint image = 0; image < slices; image++)
                    yield return (aspect, level, range.BaseArrayLayer + image);
            }
        }
    }

    private static IEnumerable<(GpuTextureAspect Aspect, uint Image)> GetImages(FakeDevice.Texture texture, TexelRegion region)
    {
        foreach (GpuTextureAspect aspect in GetParts(texture, region.Range.Aspect))
        {
            for (uint image = 0; image < region.Range.ArrayLayerCount * region.Depth; image++)
                yield return (aspect, region.Range.BaseArrayLayer + region.Z + image);
        }
    }
}
