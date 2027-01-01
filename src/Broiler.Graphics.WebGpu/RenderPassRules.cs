using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>The rules for what a render pass draws to.</summary>
internal static class RenderPassRules
{
    /// <summary>All that is wrong with a descriptor.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-gpurenderpassdescriptor-valid-usage</remarks>
    public static IEnumerable<string> FindProblems(GpuDevice device, GpuRenderPassDescriptor descriptor)
    {
        (IReadOnlyList<GpuRenderPassColorAttachment?> colors, GpuRenderPassDepthStencilAttachment? depthStencil) = (descriptor.ColorAttachments, descriptor.DepthStencilAttachment);
        uint most = device.Limits.MaxColorAttachments;
        if (colors.Count > most)
            yield return $"It has {colors.Count} color attachments, and {GpuSupportedLimits.NameOf(GpuLimit.MaxColorAttachments)} is {most}.";

        // Nobody can say anything about a view that is invalid, so only the others are compared further down.
        var views = new List<(string Name, GpuTextureView View)>();
        foreach ((int index, GpuRenderPassColorAttachment? color) in colors.Index())
        {
            if (color is null)
                continue;
            string name = $"color attachment {index}";
            (string? viewProblem, string? targetProblem) = (color.View.FindProblem(device), color.ResolveTarget?.FindProblem(device));
            if (viewProblem is not null || targetProblem is not null)
            {
                yield return viewProblem is not null ? $"{viewProblem} It is to be {name}." : $"{targetProblem} It is to be the resolve target of {name}.";
                continue;
            }

            views.Add((name, color.View));
            foreach (string problem in FindColorProblems(device.Features, name, color))
                yield return problem;
        }

        foreach (string problem in FindOverlaps(colors))
            yield return problem;
        if (RenderTargets.FindCostProblem(device.Limits, views.Select(static view => (GpuTextureFormat?)view.View.Shape.Format)) is { } costProblem)
            yield return costProblem;

        if (depthStencil is not null)
        {
            const string name = "the attachment for depth and stencil";
            if (depthStencil.View.FindProblem(device) is { } problem)
            {
                yield return $"{problem} It is to be {name}.";
            }
            else
            {
                views.Add((name, depthStencil.View));
                foreach (string other in FindDepthStencilProblems(depthStencil, name))
                    yield return other;
            }
        }
        else if (colors.All(static color => color is null))
        {
            yield return "It draws to nothing. There has to be a color attachment, or one for depth and stencil.";
        }

        foreach ((string name, GpuTextureView view) in views.Skip(1))
        {
            (string firstName, GpuTextureView first) = views[0];
            if (view.Texture.SampleCount != first.Texture.SampleCount)
                yield return $"All attachments need the same number of samples. {Capitalize(firstName)} has {first.Texture.SampleCount}, and {name} has {view.Texture.SampleCount}.";
            if (GetSize(view) != GetSize(first))
                yield return $"All attachments need the same size. {Capitalize(firstName)} has {Show(first)}, and {name} has {Show(view)}.";
        }

        if (descriptor.OcclusionQuerySet is { } queries)
        {
            if (queries.FindProblem(device) is { } problem)
                yield return problem;
            if (queries.Type != GpuQueryType.Occlusion)
                yield return $"{nameof(descriptor.OcclusionQuerySet)} has to be for {GpuQueryType.Occlusion}, and the {queries} is for {queries.Type}.";
        }

        foreach (string problem in descriptor.TimestampWrites?.FindProblems(device) ?? [])
            yield return problem;
    }

    /// <summary>The width and the height of what a view shows, if that can be drawn to.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-compute-render-extent</remarks>
    public static (uint Width, uint Height) GetSize(GpuTextureView view)
    {
        (uint width, uint height, _) = view.Texture.GetLevelSize(view.Shape.Range.BaseMipLevel);
        return (width, height);
    }

    /// <summary>How many slices the level has that a 3D view shows.</summary>
    public static uint GetDepth(GpuTextureView view) => view.Texture.GetLevelSize(view.Shape.Range.BaseMipLevel).DepthOrArrayLayers;

    /// <summary>All that is wrong with a single color attachment.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-gpurenderpasscolorattachment-gpurenderpasscolorattachment-valid-usage</remarks>
    private static IEnumerable<string> FindColorProblems(GpuFeatures features, string name, GpuRenderPassColorAttachment color)
    {
        (string title, GpuTextureView view) = (Capitalize(name), color.View);
        TextureFormatInfo format = TextureFormats.Get(view.Shape.Format);
        if (format.Color is null || !features.Has(format.Render))
            yield return $"{title} has the format {format.Format}, and no color can be drawn to that{(format.Color is null ? "" : Capabilities.Without(format.Render))}.";
        foreach (string problem in FindViewProblems(title, view))
            yield return problem;

        bool is3D = view.Shape.Dimension == GpuTextureViewDimension.D3;
        if (is3D && color.DepthSlice is null)
            yield return $"{title} is 3D, so it needs a {nameof(color.DepthSlice)}.";
        else if (is3D && color.DepthSlice >= GetDepth(view))
            yield return $"{title} is to be slice {color.DepthSlice} of the {view}, which has {GetDepth(view)} in this mip level.";
        else if (!is3D && color.DepthSlice is not null)
            yield return $"{title} is {view.Shape.Dimension}, so it cannot have a {nameof(color.DepthSlice)}.";

        if (view.Shape.Usage.HasFlag(GpuTextureUsage.TransientAttachment) && (color.LoadOp, color.StoreOp) != (GpuLoadOp.Clear, GpuStoreOp.Discard))
            yield return DescribeTransient(title, $"{color.LoadOp} and {color.StoreOp}");
        if (color.LoadOp == GpuLoadOp.Clear && format.Color is { SampleType: var type } && !IsColor(type, color.ClearValue))
            yield return $"{title} has the format {format.Format}, and the color {Show(color.ClearValue)} cannot be that of a texel there.";

        if (color.ResolveTarget is not { } target)
            yield break;

        string targetTitle = $"The resolve target of {name}";
        if (view.Texture.SampleCount == 1)
            yield return $"{title} has one sample for each pixel, so there is nothing to resolve.";
        if (target.Texture.SampleCount != 1)
            yield return $"{targetTitle} has {target.Texture.SampleCount} samples for each pixel, and it can only have one.";
        foreach (string problem in FindViewProblems(targetTitle, target))
            yield return problem;
        if (target.Shape.Dimension == GpuTextureViewDimension.D3)
            yield return $"{targetTitle} is 3D, and it has to be {GpuTextureViewDimension.D2}.";
        if (GetSize(target) != GetSize(view))
            yield return $"{targetTitle} has {Show(target)}, and {name} has {Show(view)}.";

        // The views can have the same format, and the textures not.
        foreach ((string what, GpuTextureFormat needed, GpuTextureFormat given) in
            ((string, GpuTextureFormat, GpuTextureFormat)[])[("", view.Shape.Format, target.Shape.Format), (" of its texture", view.Texture.Format, target.Texture.Format)])
        {
            if (given != needed)
                yield return $"{targetTitle} needs the same format as {name}. The format{what} is {given}, and not {needed}.";
        }

        if (!features.Has(format.Resolve))
            yield return $"{title} has the format {format.Format}, and several samples of that cannot be resolved into one{Capabilities.Without(format.Resolve)}.";
        if (target.Shape.Usage.HasFlag(GpuTextureUsage.TransientAttachment))
            yield return $"{targetTitle} has the usage {GpuTextureUsage.TransientAttachment}, so nothing can stay in it.";
    }

    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-gpurenderpassdepthstencilattachment-gpurenderpassdepthstencilattachment-valid-usage</remarks>
    private static IEnumerable<string> FindDepthStencilProblems(GpuRenderPassDepthStencilAttachment attachment, string name)
    {
        (string title, TextureFormatInfo format) = (Capitalize(name), TextureFormats.Get(attachment.View.Shape.Format));
        if (format.Depth is null && format.Stencil is null)
        {
            // Nothing else can be right then.
            yield return $"{title} has the format {format.Format}, which has neither.";
            yield break;
        }

        foreach (string problem in FindViewProblems(title, attachment.View))
            yield return problem;

        // This is written so that something that is not a number is wrong as well.
        if (attachment.DepthLoadOp == GpuLoadOp.Clear && attachment.DepthClearValue is not (>= 0 and <= 1))
            yield return $"{nameof(attachment.DepthClearValue)} has to be from 0 to 1, and it is {attachment.DepthClearValue?.ToString(CultureInfo.InvariantCulture) ?? "not set"}.";

        bool isTransient = attachment.View.Shape.Usage.HasFlag(GpuTextureUsage.TransientAttachment);
        foreach ((string part, bool isThere, bool isReadOnly, GpuLoadOp? loadOp, GpuStoreOp? storeOp) in ((string, bool, bool, GpuLoadOp?, GpuStoreOp?)[])
        [
            ("Depth", format.Depth is not null, attachment.DepthReadOnly, attachment.DepthLoadOp, attachment.DepthStoreOp),
            ("Stencil", format.Stencil is not null, attachment.StencilReadOnly, attachment.StencilLoadOp, attachment.StencilStoreOp),
        ])
        {
            bool isNeeded = isThere && !isReadOnly;
            string reason = !isThere ? $"The format {format.Format} has no {part.ToLowerInvariant()}" : $"{part}ReadOnly is {(isReadOnly ? "set" : "not set")}";
            if (loadOp is not null != isNeeded)
                yield return $"{reason}, so {part}LoadOp has to be {(isNeeded ? "set" : "left out")}.";
            if (storeOp is not null != isNeeded)
                yield return $"{reason}, so {part}StoreOp has to be {(isNeeded ? "set" : "left out")}.";
            if (isTransient && isThere && (loadOp, storeOp) != (GpuLoadOp.Clear, GpuStoreOp.Discard))
                yield return DescribeTransient(title, $"{loadOp?.ToString() ?? "nothing"} and {storeOp?.ToString() ?? "nothing"} for {part.ToLowerInvariant()}");
        }
    }

    /// <summary>All that keeps a render pass from drawing to what a view shows.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-renderable-texture-view</remarks>
    private static IEnumerable<string> FindViewProblems(string title, GpuTextureView view)
    {
        (GpuTextureViewDimension dimension, _, TextureRange range, GpuTextureUsage usage, string swizzle) = view.Shape;
        if (!usage.HasFlag(GpuTextureUsage.RenderAttachment))
            yield return $"{title} needs the usage {GpuTextureUsage.RenderAttachment}, and the {view} has {usage}.";
        if (dimension is not (GpuTextureViewDimension.D2 or GpuTextureViewDimension.D2Array or GpuTextureViewDimension.D3))
            yield return $"{title} cannot be a view that is {dimension}.";
        if (range.MipLevelCount != 1)
            yield return $"{title} has to be one mip level, and the {view} shows {range.MipLevelCount}.";
        if (range.ArrayLayerCount != 1)
            yield return $"{title} has to be one layer, and the {view} shows {range.ArrayLayerCount}.";
        if (range.Aspect != GpuTextureAspect.All)
            yield return $"{title} has to be all that the format {view.Texture.Format} has, and the {view} shows {range.Aspect}.";
        if (swizzle != "rgba")
            yield return $"{title} needs the swizzle rgba, and that of the {view} is {swizzle}.";
    }

    /// <summary>Finds two attachments that are the same part of a texture.</summary>
    private static IEnumerable<string> FindOverlaps(IReadOnlyList<GpuRenderPassColorAttachment?> colors)
    {
        var seen = new List<(string Name, GpuTextureView View, uint? Slice)>();
        foreach ((int index, GpuRenderPassColorAttachment? color) in colors.Index())
        {
            if (color is null)
                continue;
            foreach ((string name, GpuTextureView? view, uint? slice) in
                ((string, GpuTextureView?, uint?)[])[($"color attachment {index}", color.View, color.DepthSlice), ($"the resolve target of color attachment {index}", color.ResolveTarget, null)])
            {
                if (view is not { IsValid: true })
                    continue;
                foreach ((string otherName, GpuTextureView other, uint? otherSlice) in seen)
                {
                    if (view.Texture == other.Texture && slice == otherSlice && view.Shape.Range.Overlaps(other.Shape.Range))
                        yield return $"{Capitalize(otherName)} and {name} are the same part of the {view.Texture}.";
                }

                seen.Add((name, view, slice));
            }
        }
    }

    /// <summary>Whether a color can be converted to what a texel of a format is made of. It may still be out of the range of the format itself.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-to-a-texel-value-of-texture-format</remarks>
    private static bool IsColor(GpuTextureSampleType type, in GpuColor color)
    {
        return IsNumber(color.R) && IsNumber(color.G) && IsNumber(color.B) && IsNumber(color.A);

        // What comes behind the point of an integer does not count.
        bool IsNumber(double value) => type switch
        {
            GpuTextureSampleType.Sint => Math.Truncate(value) is >= int.MinValue and <= int.MaxValue,
            GpuTextureSampleType.Uint => Math.Truncate(value) is >= 0 and <= uint.MaxValue,
            _ => float.IsFinite((float)value),
        };
    }

    private static string DescribeTransient(string title, string operations) =>
        $"{title} has the usage {GpuTextureUsage.TransientAttachment}, so it has to be cleared first and discarded last, and it has {operations}.";

    private static string Show(in GpuColor color) => string.Create(CultureInfo.InvariantCulture, $"({color.R}, {color.G}, {color.B}, {color.A})");

    private static string Show(GpuTextureView view) => $"{GetSize(view).Width}x{GetSize(view).Height}";

    private static string Capitalize(string name) => char.ToUpperInvariant(name[0]) + name[1..];
}
