using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a texture to create.</summary>
public sealed class GpuTextureDescriptor : GpuObjectDescriptor
{
    /// <summary>How large it is, in texels. For a 2D texture, this also says how many layers it has.</summary>
    public required GpuExtent3D Size { get; init; }

    /// <summary>How many mip levels it has. Each of them is half as large as the one before.</summary>
    public uint MipLevelCount { get; init; } = 1;

    /// <summary>How many samples there are of each texel: 1 or 4.</summary>
    public uint SampleCount { get; init; } = 1;

    /// <summary>How many dimensions it has.</summary>
    public GpuTextureDimension Dimension { get; init; } = GpuTextureDimension.D2;

    /// <summary>How its texels are stored.</summary>
    public required GpuTextureFormat Format { get; init; }

    /// <summary>What it may be used for.</summary>
    public required GpuTextureUsage Usage { get; init; }

    /// <summary>The other formats that its views may have. They may differ from its own only in whether they are sRGB.</summary>
    public IReadOnlyList<GpuTextureFormat> ViewFormats { get; init; } = [];
}

/// <summary>An image, or several of them, in memory of the GPU.</summary>
public sealed class GpuTexture : GpuResource
{
    private static readonly GpuTextureUsage AllUsages = Enum.GetValues<GpuTextureUsage>().Aggregate(static (all, usage) => all | usage);

    private readonly WrittenSubresources? _written;

    /// <param name="viewFormats">Those of the descriptor, without repetition and without its own format.</param>
    /// <param name="backend">Null if it could not be created.</param>
    private GpuTexture(GpuDevice device, GpuTextureDescriptor descriptor, IReadOnlyList<GpuTextureFormat> viewFormats, IGpuBackendTexture? backend)
        : base(device, descriptor.Label, backend, backend is null ? 0 : EstimateBytes(descriptor))
    {
        (Width, Height, DepthOrArrayLayers) = descriptor.Size;
        MipLevelCount = descriptor.MipLevelCount;
        SampleCount = descriptor.SampleCount;
        Dimension = descriptor.Dimension;
        Format = descriptor.Format;
        Usage = descriptor.Usage;
        ViewFormats = viewFormats;
        if (backend is not null)
            _written = new WrittenSubresources(Info.HasDepthAndStencil ? 2 : 1, (int)MipLevelCount, (int)ArrayLayerCount);
    }

    /// <summary>How wide it is, in texels.</summary>
    public uint Width { get; }

    /// <summary>How high it is, in texels.</summary>
    public uint Height { get; }

    /// <summary>How deep a 3D texture is. For any other one, how many layers it has.</summary>
    public uint DepthOrArrayLayers { get; }

    /// <summary>How many mip levels it has.</summary>
    public uint MipLevelCount { get; }

    /// <summary>How many samples there are of each texel.</summary>
    public uint SampleCount { get; }

    /// <summary>How many dimensions it has.</summary>
    public GpuTextureDimension Dimension { get; }

    /// <summary>How its texels are stored.</summary>
    public GpuTextureFormat Format { get; }

    /// <summary>What it may be used for.</summary>
    public GpuTextureUsage Usage { get; }

    /// <summary>The other formats that its views may have.</summary>
    internal IReadOnlyList<GpuTextureFormat> ViewFormats { get; }

    /// <summary>How many layers it has. The depth of a 3D texture is something else.</summary>
    internal uint ArrayLayerCount => Dimension == GpuTextureDimension.D2 ? DepthOrArrayLayers : 1;

    /// <summary>What there is to know about its format.</summary>
    internal TextureFormatInfo Info => TextureFormats.Get(Format);

    private protected override string Kind => "texture";

    /// <summary>Creates a view of this texture, or of a part of it.</summary>
    /// <param name="descriptor">Describes the view. Without it, or where it says nothing, the view shows all that there is.</param>
    /// <exception cref="ArgumentException">The device lacks the feature for the format, or the swizzle is not made up of four of the letters <c>rgba01</c>.</exception>
    public GpuTextureView CreateView(GpuTextureViewDescriptor? descriptor = null) => GpuTextureView.Create(this, descriptor ?? new GpuTextureViewDescriptor());

    /// <summary>Destroys the texture. Its views are of no use from then on.</summary>
    public void Destroy() => DestroyResource();

    /// <summary>Creates a texture. If that cannot be, the device has an error, and the texture is invalid.</summary>
    internal static GpuTexture Create(GpuDevice device, GpuTextureDescriptor descriptor)
    {
        device.RequireFormat(descriptor.Format);
        foreach (GpuTextureFormat format in descriptor.ViewFormats)
            device.RequireFormat(format);

        IReadOnlyList<GpuTextureFormat> viewFormats = [.. descriptor.ViewFormats.Distinct().Where(format => format != descriptor.Format)];
        IGpuBackendTexture? backend = device.Create(
            "texture",
            descriptor.Label,
            FindProblems(device, descriptor).FirstOrDefault(),
            new TexturePlan(
                descriptor.Dimension,
                descriptor.Size,
                descriptor.Format,
                descriptor.MipLevelCount,
                descriptor.SampleCount,
                descriptor.Usage,
                viewFormats),
            static (backend, plan, label) => backend.CreateTexture(plan, label));
        return new GpuTexture(device, descriptor, viewFormats, backend);
    }

    /// <summary>What keeps a format from being used in some ways on a device.</summary>
    internal static IEnumerable<string> FindFormatProblems(GpuFeatures features, TextureFormatInfo format, GpuTextureUsage usage)
    {
        if (usage.HasFlag(GpuTextureUsage.RenderAttachment) && !features.Has(format.Render))
            yield return $"The format {format.Format} cannot be rendered to{Capabilities.Without(format.Render)}.";

        // Whatever shaders can read from a storage texture, they can write there too.
        if (usage.HasFlag(GpuTextureUsage.StorageBinding) && !features.Has(format.WriteOnly))
            yield return $"The format {format.Format} cannot be that of a storage texture{Capabilities.Without(format.WriteOnly)}.";
    }

    /// <summary>
    /// How large a mip level is in memory. That is a number of whole blocks, so it can be a little more than what one sees. The layers are
    /// those of all levels.
    /// </summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-physical-miplevel-specific-texture-extent</remarks>
    internal GpuExtent3D GetLevelSize(uint level) => GetLevelSize(Dimension, new GpuExtent3D(Width, Height, DepthOrArrayLayers), Info, (int)level);

    /// <summary>Whether a box has all of its layers, or all of its level if that is 3D.</summary>
    internal bool IsWhole(in TexelRegion region)
    {
        (uint width, uint height, uint depth) = GetLevelSize(region.Range.BaseMipLevel);
        return region.Width == width && region.Height == height && (Dimension != GpuTextureDimension.D3 || region.Depth == depth);
    }

    /// <summary>Whether there is something in all of some layers.</summary>
    internal bool IsWritten(in TextureRange range) => _written!.Includes(range);

    /// <summary>Notes that layers were written, or that a pass has discarded what was in them. Those with nothing in them read as zero.</summary>
    internal void SetWritten(in TextureRange range, bool isWritten) => _written!.Set(range, isWritten);

    /// <summary>The layers with nothing in them. Something has to clear these before anything reads them, or writes only a part of them.</summary>
    internal IEnumerable<TextureRange> FindUnwritten(in TextureRange range) => _written!.FindUnwritten(range);

    /// <summary>All that is wrong with a descriptor.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-validating-gputexturedescriptor</remarks>
    internal static IEnumerable<string> FindProblems(GpuDevice device, GpuTextureDescriptor descriptor)
    {
        (uint width, uint height, uint depth) = descriptor.Size;
        (uint levels, uint samples, GpuTextureUsage usage, GpuTextureDimension dimension) = (descriptor.MipLevelCount, descriptor.SampleCount, descriptor.Usage, descriptor.Dimension);
        TextureFormatInfo format = TextureFormats.Get(descriptor.Format);
        GpuFeatures features = device.Features;

        if (usage == GpuTextureUsage.None)
            yield return "It has no usage.";
        if ((usage & ~AllUsages) != 0)
            yield return $"Its usage has bits that stand for nothing: 0x{(uint)(usage & ~AllUsages):x}.";
        if (width == 0 || height == 0 || depth == 0)
            yield return $"Its size is {width}x{height}x{depth}, and none of these may be 0.";
        if (levels == 0)
            yield return "It has no mip levels.";
        if (samples is not (1 or 4))
            yield return $"It can have 1 sample or 4 of each texel, and not {samples}.";

        (string Name, uint Value, GpuLimit Limit)[] sizes = dimension switch
        {
            GpuTextureDimension.D1 => [("width", width, GpuLimit.MaxTextureDimension1D)],
            GpuTextureDimension.D2 =>
            [
                ("width", width, GpuLimit.MaxTextureDimension2D),
                ("height", height, GpuLimit.MaxTextureDimension2D),
                ("number of layers", depth, GpuLimit.MaxTextureArrayLayers),
            ],
            _ =>
            [
                ("width", width, GpuLimit.MaxTextureDimension3D),
                ("height", height, GpuLimit.MaxTextureDimension3D),
                ("depth", depth, GpuLimit.MaxTextureDimension3D),
            ],
        };
        foreach ((string name, uint value, GpuLimit limit) in sizes)
        {
            if (value > device.Limits[limit])
                yield return $"Its {name} is {value}, and {GpuSupportedLimits.NameOf(limit)} is {device.Limits[limit]}.";
        }

        if (dimension == GpuTextureDimension.D1 && (height != 1 || depth != 1))
            yield return $"It is 1D, so its height and its number of layers have to be 1, and they are {height} and {depth}.";
        if (dimension != GpuTextureDimension.D2 && samples != 1)
            yield return "Only a 2D texture can have more than one sample of each texel.";
        if (dimension == GpuTextureDimension.D1 && (format.Color is null || format.BlockWidth != 1))
            yield return $"It is 1D, so it cannot have the format {format.Format}, which is compressed, or for depth or stencil.";
        if (dimension == GpuTextureDimension.D3 && !features.Has(format.In3D))
            yield return $"It is 3D, so it cannot have the format {format.Format}{Capabilities.Without(format.In3D)}.";
        if ((width % format.BlockWidth != 0 || height % format.BlockHeight != 0) && !features.Has(GpuFeatures.TextureCompressionUnaligned))
            yield return $"Its size is {width}x{height}, and that has to be a multiple of {format.BlockWidth}x{format.BlockHeight}, which is a block of the format {format.Format}.";

        if (samples > 1)
        {
            if (levels != 1)
                yield return $"With {samples} samples, it can only have one mip level, and it has {levels}.";
            if (depth != 1)
                yield return $"With {samples} samples, it can only have one layer, and it has {depth}.";
            if (usage.HasFlag(GpuTextureUsage.StorageBinding))
                yield return $"With {samples} samples, it cannot be a storage texture.";
            if (!usage.HasFlag(GpuTextureUsage.RenderAttachment))
                yield return $"With {samples} samples, it needs the usage {GpuTextureUsage.RenderAttachment}. It has {usage}.";
            if (!features.Has(format.Multisample))
                yield return $"The format {format.Format} cannot have {samples} samples{Capabilities.Without(format.Multisample)}.";
        }

        uint most = CountLevels(dimension, descriptor.Size);
        if (levels > most)
            yield return $"It has {levels} mip levels, and a {dimension} texture of {width}x{height}x{depth} can have no more than {most}.";

        foreach (string problem in FindFormatProblems(features, format, usage))
            yield return problem;
        if (usage.HasFlag(GpuTextureUsage.RenderAttachment) && dimension == GpuTextureDimension.D1)
            yield return "It is 1D, so it cannot be rendered to.";

        if (usage.HasFlag(GpuTextureUsage.TransientAttachment))
        {
            const GpuTextureUsage Transient = GpuTextureUsage.TransientAttachment | GpuTextureUsage.RenderAttachment;
            if (usage != Transient)
                yield return $"With {GpuTextureUsage.TransientAttachment}, it needs {GpuTextureUsage.RenderAttachment}, and no other usage. It has {usage}.";
            if (descriptor.ViewFormats.Count > 0)
                yield return $"With {GpuTextureUsage.TransientAttachment}, it cannot have view formats.";
            if (dimension != GpuTextureDimension.D2)
                yield return $"With {GpuTextureUsage.TransientAttachment}, it has to be 2D.";
            if (levels != 1 || depth != 1)
                yield return $"With {GpuTextureUsage.TransientAttachment}, it can only have one mip level and one layer, and it has {levels} and {depth}.";
        }

        foreach (GpuTextureFormat view in descriptor.ViewFormats)
        {
            if (TextureFormats.Get(view).Linear != format.Linear)
                yield return $"Its views cannot have the format {view}, because that differs from {format.Format} in more than whether it is sRGB.";
        }
    }

    /// <summary>How many mip levels a texture can have, until the last one has a single texel. Layers do not get fewer from level to level.</summary>
    private static uint CountLevels(GpuTextureDimension dimension, GpuExtent3D size) => dimension switch
    {
        GpuTextureDimension.D1 => 1,
        GpuTextureDimension.D2 => (uint)BitOperations.Log2(Math.Max(size.Width, size.Height)) + 1,
        _ => (uint)BitOperations.Log2(Math.Max(Math.Max(size.Width, size.Height), size.DepthOrArrayLayers)) + 1,
    };

    private static GpuExtent3D GetLevelSize(GpuTextureDimension dimension, GpuExtent3D size, TextureFormatInfo format, int level)
    {
        return new GpuExtent3D(
            Halve(size.Width, format.BlockWidth),
            Halve(size.Height, format.BlockHeight),
            dimension == GpuTextureDimension.D3 ? Halve(size.DepthOrArrayLayers, 1) : size.DepthOrArrayLayers);

        uint Halve(uint length, uint block) => (Math.Max(1, length >> level) + block - 1) / block * block;
    }

    /// <summary>About how much memory it takes up.</summary>
    private static long EstimateBytes(GpuTextureDescriptor descriptor)
    {
        TextureFormatInfo format = TextureFormats.Get(descriptor.Format);
        long bytes = 0;
        for (int level = 0; level < descriptor.MipLevelCount; level++)
        {
            (uint width, uint height, uint depth) = GetLevelSize(descriptor.Dimension, descriptor.Size, format, level);
            bytes += (long)(width / format.BlockWidth) * (height / format.BlockHeight) * depth * format.Memory;
        }

        return bytes * descriptor.SampleCount;
    }
}
