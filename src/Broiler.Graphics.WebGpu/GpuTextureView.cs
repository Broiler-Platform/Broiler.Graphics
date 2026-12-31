using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a view of a texture. What is left out follows from the texture.</summary>
public sealed class GpuTextureViewDescriptor : GpuObjectDescriptor
{
    /// <summary>As what format it shows the texels: that of the texture, or one of its view formats. For only depth or only stencil, the format of that part.</summary>
    public GpuTextureFormat? Format { get; init; }

    /// <summary>As what it shows the texture. Without this, a 2D texture with several layers is shown as an array.</summary>
    public GpuTextureViewDimension? Dimension { get; init; }

    /// <summary>What it may be used for: some or all of what the texture may be used for. Without any, it is all.</summary>
    public GpuTextureUsage Usage { get; init; }

    /// <summary>Which part it shows of a texture that holds both depth and stencil.</summary>
    public GpuTextureAspect Aspect { get; init; } = GpuTextureAspect.All;

    /// <summary>The first mip level that it shows.</summary>
    public uint BaseMipLevel { get; init; }

    /// <summary>How many mip levels it shows. Without this, all the others.</summary>
    public uint? MipLevelCount { get; init; }

    /// <summary>The first layer that it shows.</summary>
    public uint BaseArrayLayer { get; init; }

    /// <summary>How many layers it shows. Without this, as many as its dimension asks for, or all the others.</summary>
    public uint? ArrayLayerCount { get; init; }

    /// <summary>
    /// What a shader gets as red, green, blue and alpha: four of the letters <c>rgba</c> for these channels of the texture, and <c>0</c> and
    /// <c>1</c> for the numbers. Anything but <c>rgba</c> takes the feature <see cref="GpuFeatures.TextureComponentSwizzle"/>.
    /// </summary>
    public string Swizzle { get; init; } = "rgba";
}

/// <summary>A texture, or a part of it, in the way that a shader or a render pass sees it.</summary>
public sealed class GpuTextureView : GpuResource
{
    private GpuTextureView(GpuTexture texture, string label, in ViewShape shape, IGpuBackendTextureView? backend)
        : base(texture.Device, label, backend)
    {
        Texture = texture;
        Shape = shape;
    }

    internal GpuTexture Texture { get; }

    /// <summary>What it shows, with everything that the descriptor left out.</summary>
    internal ViewShape Shape { get; }

    private protected override string Kind => "texture view";

    /// <summary>Creates a view. If that cannot be, the device has an error, and the view is invalid.</summary>
    internal static GpuTextureView Create(GpuTexture texture, GpuTextureViewDescriptor descriptor)
    {
        GpuDevice device = texture.Device;
        if (descriptor.Format is { } format)
            device.RequireFormat(format);
        if (descriptor.Swizzle.Length != 4 || descriptor.Swizzle.AsSpan().ContainsAnyExcept("rgba01"))
            throw new ArgumentException($"A swizzle has four of the letters rgba01, and this is \"{descriptor.Swizzle}\".", nameof(descriptor));

        ViewShape shape = Complete(texture, descriptor);
        string? problem = texture.FindProblem(device) ?? FindProblems(texture, shape, descriptor.Aspect).FirstOrDefault();

        // The specification lets it have a view all the same. But the backend may not have the texture any more.
        IGpuBackendTextureView? backend = problem is null && texture.IsDestroyed
            ? new HollowThing()
            : device.Create(
                "texture view",
                descriptor.Label,
                problem,
                (Texture: texture.Entry?.Resource as IGpuBackendTexture, Shape: shape),
                static (backend, plan, label) => backend.CreateTextureView(
                    new TextureViewPlan(plan.Texture!, plan.Shape.Dimension, plan.Shape.Format, plan.Shape.Range, plan.Shape.Usage, plan.Shape.Swizzle), label));
        return new GpuTextureView(texture, descriptor.Label, shape, backend);
    }

    /// <summary>Puts in what a descriptor leaves out.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-resolving-gputextureviewdescriptor-defaults</remarks>
    internal static ViewShape Complete(GpuTexture texture, GpuTextureViewDescriptor descriptor)
    {
        TextureFormatInfo info = texture.Info;
        GpuTextureViewDimension dimension = descriptor.Dimension ?? texture.Dimension switch
        {
            GpuTextureDimension.D1 => GpuTextureViewDimension.D1,
            GpuTextureDimension.D3 => GpuTextureViewDimension.D3,
            _ => texture.ArrayLayerCount == 1 ? GpuTextureViewDimension.D2 : GpuTextureViewDimension.D2Array,
        };
        uint layers = descriptor.ArrayLayerCount ?? dimension switch
        {
            GpuTextureViewDimension.Cube => 6,
            GpuTextureViewDimension.D2Array or GpuTextureViewDimension.CubeArray => GetRest(texture.ArrayLayerCount, descriptor.BaseArrayLayer),
            _ => 1,
        };
        return new ViewShape(
            dimension,
            descriptor.Format ?? GetPart(info, descriptor.Aspect)?.Format ?? texture.Format,
            new TextureRange(
                // Where there is only one part, it is all there is.
                info.HasDepthAndStencil ? descriptor.Aspect : GpuTextureAspect.All,
                descriptor.BaseMipLevel,
                descriptor.MipLevelCount ?? GetRest(texture.MipLevelCount, descriptor.BaseMipLevel),
                descriptor.BaseArrayLayer,
                layers),
            descriptor.Usage == GpuTextureUsage.None ? texture.Usage : descriptor.Usage,
            descriptor.Swizzle);

        static uint GetRest(uint all, uint first) => first < all ? all - first : 0;
    }

    /// <summary>All that is wrong with a view.</summary>
    /// <param name="shape">What <see cref="Complete"/> has made of the descriptor.</param>
    /// <param name="aspect">The aspect that the descriptor asks for.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gputexture-createview</remarks>
    internal static IEnumerable<string> FindProblems(GpuTexture texture, ViewShape shape, GpuTextureAspect aspect)
    {
        (GpuTextureViewDimension dimension, GpuTextureFormat format, TextureRange range, GpuTextureUsage usage, string swizzle) = shape;
        GpuFeatures features = texture.Device.Features;
        if (aspect != GpuTextureAspect.All)
        {
            if (GetPart(texture.Info, aspect) is not { } part)
                yield return $"It is to show {aspect}, which the format {texture.Format} does not have.";
            else if (format != part.Format)
                yield return $"It is to show {aspect} of the format {texture.Format}, so its format has to be {part.Format}, and it is {format}.";
        }
        else if (format != texture.Format && !texture.ViewFormats.Contains(format))
        {
            yield return $"Its format is {format}, which is neither that of the texture, {texture.Format}, nor one of its view formats.";
        }

        if (swizzle != "rgba" && !features.Has(GpuFeatures.TextureComponentSwizzle))
            yield return $"Its swizzle is {swizzle}, and there is only rgba{Capabilities.Without(GpuFeatures.TextureComponentSwizzle)}.";
        if ((usage & ~texture.Usage) != 0)
            yield return $"It is to be used for {usage}, and the texture only for {texture.Usage}.";
        if (texture.Usage.HasFlag(GpuTextureUsage.TransientAttachment) && usage != texture.Usage)
            yield return $"It is to be used for {usage}, but it needs all usages of the texture, because {GpuTextureUsage.TransientAttachment} is one of them.";
        foreach (string problem in GpuTexture.FindFormatProblems(features, TextureFormats.Get(format), usage))
            yield return problem;

        if (IsOutside(range.BaseMipLevel, range.MipLevelCount, texture.MipLevelCount))
            yield return $"It is to show {range.MipLevelCount} mip levels from {range.BaseMipLevel} on, and the texture has {texture.MipLevelCount}.";
        if (IsOutside(range.BaseArrayLayer, range.ArrayLayerCount, texture.ArrayLayerCount))
            yield return $"It is to show {range.ArrayLayerCount} layers from {range.BaseArrayLayer} on, and the texture has {texture.ArrayLayerCount}.";

        if (texture.SampleCount > 1 && dimension != GpuTextureViewDimension.D2)
            yield return $"The texture has {texture.SampleCount} samples of each texel, so it can only be shown as {GpuTextureViewDimension.D2}, and not as {dimension}.";
        GpuTextureDimension needed = dimension switch
        {
            GpuTextureViewDimension.D1 => GpuTextureDimension.D1,
            GpuTextureViewDimension.D3 => GpuTextureDimension.D3,
            _ => GpuTextureDimension.D2,
        };
        if (texture.Dimension != needed)
            yield return $"It is to show the texture as {dimension}, so that has to be {needed}, and it is {texture.Dimension}.";
        bool isRight = dimension switch
        {
            GpuTextureViewDimension.D2Array => true,
            GpuTextureViewDimension.Cube => range.ArrayLayerCount == 6,
            GpuTextureViewDimension.CubeArray => range.ArrayLayerCount % 6 == 0,
            _ => range.ArrayLayerCount == 1,
        };
        if (!isRight)
            yield return $"It is to show {range.ArrayLayerCount} layers as {dimension}, which takes {(dimension == GpuTextureViewDimension.Cube ? "6" : dimension == GpuTextureViewDimension.CubeArray ? "a multiple of 6" : "1")}.";
        if (dimension is GpuTextureViewDimension.Cube or GpuTextureViewDimension.CubeArray && texture.Width != texture.Height)
            yield return $"It is to show the texture as {dimension}, so that has to be as wide as it is high, and it is {texture.Width}x{texture.Height}.";

        static bool IsOutside(uint first, uint count, uint all) => count == 0 || first > all || count > all - first;
    }

    /// <summary>The depth or the stencil of a format. Null if it has none, or if all of it is meant.</summary>
    private static TextureAspectInfo? GetPart(TextureFormatInfo format, GpuTextureAspect aspect) => aspect switch
    {
        GpuTextureAspect.DepthOnly => format.Depth,
        GpuTextureAspect.StencilOnly => format.Stencil,
        _ => null,
    };
}

/// <summary>What a view shows.</summary>
/// <param name="Format">For a view of only depth or only stencil, the format of that part.</param>
internal readonly record struct ViewShape(GpuTextureViewDimension Dimension, GpuTextureFormat Format, TextureRange Range, GpuTextureUsage Usage, string Swizzle);
