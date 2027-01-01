using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu;

/// <summary>What the specification says about a texture format. <see cref="TextureFormats"/> has one of these for each.</summary>
/// <remarks>
/// Much of it depends on the device. So it is not a yes or no, but the features that it takes: none if it is always so, and
/// <see cref="Never"/> if it is never so. <see cref="Capabilities.Has"/> compares that with the features of a device.
/// </remarks>
internal sealed record TextureFormatInfo
{
    /// <summary>What it takes for something that is always so.</summary>
    public const GpuFeatures Always = GpuFeatures.None;

    /// <summary>What it takes for something that is never so: a feature that does not exist.</summary>
    public const GpuFeatures Never = (GpuFeatures)(1UL << 63);

    public required GpuTextureFormat Format { get; init; }

    /// <summary>The feature that brings the format. Without it, the format is as good as unknown.</summary>
    public GpuFeatures Feature { get; init; }

    /// <summary>The same format without sRGB. Two formats that have this in common can stand in for each other in views and copies.</summary>
    public required GpuTextureFormat Linear { get; init; }

    /// <summary>How many texels a block is wide. 1 for all formats that are not compressed.</summary>
    public uint BlockWidth { get; init; } = 1;

    public uint BlockHeight { get; init; } = 1;

    /// <summary>How many bytes a block takes up in memory, at most. Some depth formats leave that open.</summary>
    public required uint Memory { get; init; }

    /// <summary>How many channels a color has. 0 if the format has none.</summary>
    public uint Components { get; init; }

    public TextureAspectInfo? Color { get; init; }

    public TextureAspectInfo? Depth { get; init; }

    public TextureAspectInfo? Stencil { get; init; }

    /// <summary>Whether it has two parts that a view can show, and a pass can write, one without the other.</summary>
    public bool HasDepthAndStencil => Depth is not null && Stencil is not null;

    /// <summary>The color, depth or stencil, if it has only one of them.</summary>
    public TextureAspectInfo OnlyPart => Color ?? Depth ?? Stencil!;

    /// <summary>The depth or the stencil. Null if it has none, or if all of it is meant.</summary>
    public TextureAspectInfo? GetPart(GpuTextureAspect aspect) => aspect switch
    {
        GpuTextureAspect.DepthOnly => Depth,
        GpuTextureAspect.StencilOnly => Stencil,
        _ => null,
    };

    /// <summary>The aspect as backends get it. Where there is only one part, it is all there is.</summary>
    public GpuTextureAspect Simplify(GpuTextureAspect aspect) => HasDepthAndStencil ? aspect : GpuTextureAspect.All;

    /// <summary>Whether a render pass can draw to it.</summary>
    public GpuFeatures Render { get; init; } = Never;

    /// <summary>Whether what is drawn can be mixed with what is there.</summary>
    public GpuFeatures Blend { get; init; } = Never;

    public GpuFeatures Multisample { get; init; } = Never;

    /// <summary>Whether several samples can be resolved into one.</summary>
    public GpuFeatures Resolve { get; init; } = Never;

    /// <summary>Whether it can be a storage texture that shaders only write.</summary>
    public GpuFeatures WriteOnly { get; init; } = Never;

    /// <summary>Whether it can be a storage texture that shaders only read.</summary>
    public GpuFeatures ReadOnly { get; init; } = Never;

    /// <summary>Whether it can be a storage texture that shaders read and write.</summary>
    public GpuFeatures ReadWrite { get; init; } = Never;

    /// <summary>Whether a 3D texture can have it.</summary>
    public GpuFeatures In3D { get; init; } = Never;

    /// <summary>What a color attachment counts for in <see cref="GpuLimit.MaxColorAttachmentBytesPerSample"/>.</summary>
    public uint RenderCost { get; init; }

    /// <summary>The multiple at which a color attachment begins in that count.</summary>
    public uint RenderAlignment { get; init; }
}

/// <summary>What the specification says about the color, the depth or the stencil of a texture format.</summary>
internal sealed record TextureAspectInfo
{
    /// <summary>The format of this part alone. For a color, that is the format itself.</summary>
    public required GpuTextureFormat Format { get; init; }

    /// <summary>What a shader gets. Of a float it says whether that can be filtered in <see cref="Filterable"/>.</summary>
    public GpuTextureSampleType SampleType { get; init; } = GpuTextureSampleType.UnfilterableFloat;

    /// <summary>Whether a sampler can filter it, so that it counts as <see cref="GpuTextureSampleType.Float"/> as well.</summary>
    public GpuFeatures Filterable { get; init; } = TextureFormatInfo.Never;

    /// <summary>Whether shaders can take it for one of these types on a device with some features.</summary>
    public bool HasSampleType(GpuTextureSampleType type, GpuFeatures features) => type switch
    {
        GpuTextureSampleType.Float => SampleType == GpuTextureSampleType.UnfilterableFloat && features.Has(Filterable),
        GpuTextureSampleType.UnfilterableFloat => SampleType is GpuTextureSampleType.UnfilterableFloat or GpuTextureSampleType.Depth,
        _ => SampleType == type,
    };

    /// <summary>How many bytes a block takes up in a buffer. 0 if there is no copying between the two.</summary>
    public uint Bytes { get; init; }

    /// <summary>Whether it can be copied into a buffer.</summary>
    public bool CanCopyToBuffer { get; init; } = true;

    /// <summary>Whether it can be copied from a buffer, or written by the CPU.</summary>
    public bool CanCopyFromBuffer { get; init; } = true;
}

/// <summary>All texture formats.</summary>
internal static partial class TextureFormats
{
    public static TextureFormatInfo Get(GpuTextureFormat format) => Table[(int)format];

    /// <summary>How many bytes a sample of all color attachments counts for, in <see cref="GpuLimit.MaxColorAttachmentBytesPerSample"/>.</summary>
    /// <param name="formats">The formats of those that there are, in the order of their indices.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-calculating-color-attachment-bytes-per-sample</remarks>
    public static uint GetBytesPerSample(IEnumerable<GpuTextureFormat> formats)
    {
        uint total = 0;
        foreach (TextureFormatInfo format in formats.Select(Get).Where(static format => format.RenderCost > 0))
            total = (total + format.RenderAlignment - 1) / format.RenderAlignment * format.RenderAlignment + format.RenderCost;
        return total;
    }
}
