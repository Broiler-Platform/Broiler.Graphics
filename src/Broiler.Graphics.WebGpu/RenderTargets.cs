using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu;

/// <summary>The formats that a render pass, a render bundle or a render pipeline draws to, and how many samples a pixel has. Two of these go together only if they have the same.</summary>
/// <remarks>https://www.w3.org/TR/webgpu/#gpurenderpasslayout</remarks>
internal sealed class RenderTargets
{
    private const int None = -1;

    /// <summary>The formats of the colors, and <see cref="None"/> for an empty place. At the end there is no such place, because it makes no difference.</summary>
    private readonly int[] _colors;
    private readonly GpuTextureFormat? _depthStencil;
    private readonly uint _sampleCount;

    public RenderTargets(IEnumerable<GpuTextureFormat?> colors, GpuTextureFormat? depthStencil, uint sampleCount)
    {
        int[] all = [.. colors.Select(static color => (int?)color ?? None)];
        _colors = all[..(Array.FindLastIndex(all, static color => color != None) + 1)];
        _depthStencil = depthStencil;
        _sampleCount = sampleCount;
    }

    public bool Matches(RenderTargets other) => _sampleCount == other._sampleCount && _depthStencil == other._depthStencil && _colors.AsSpan().SequenceEqual(other._colors);

    public override string ToString()
    {
        IEnumerable<string> formats = _colors.Select(static color => color == None ? "nothing" : $"{(GpuTextureFormat)color}").Concat(_depthStencil is null ? [] : [$"{_depthStencil}"]);
        return $"{string.Join(", ", formats)} with {_sampleCount} sample{(_sampleCount == 1 ? "" : "s")}";
    }

    /// <summary>All that keeps a device from having such a render pass.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createrenderbundleencoder</remarks>
    public static IEnumerable<string> FindProblems(GpuDevice device, IReadOnlyList<GpuTextureFormat?> colors, GpuTextureFormat? depthStencil)
    {
        (GpuFeatures features, GpuSupportedLimits limits) = (device.Features, device.Limits);
        if (colors.Count > limits.MaxColorAttachments)
            yield return $"It has {colors.Count} color formats, and {GpuSupportedLimits.NameOf(GpuLimit.MaxColorAttachments)} is {limits.MaxColorAttachments}.";
        foreach ((int index, GpuTextureFormat? color) in colors.Index())
        {
            if (color is not null && TextureFormats.Get(color.Value) is var format && (format.Color is null || !features.Has(format.Render)))
                yield return $"Its color {index} has the format {color}, and no color can be drawn to that{(format.Color is null ? "" : Capabilities.Without(format.Render))}.";
        }

        if (FindCostProblem(limits, colors) is { } problem)
            yield return problem;
        if (depthStencil is not null && TextureFormats.Get(depthStencil.Value) is { Depth: null, Stencil: null })
            yield return $"Its format for depth and stencil is {depthStencil}, which has neither.";
        if (colors.All(static color => color is null) && depthStencil is null)
            yield return "It draws to nothing. There has to be a color, or depth or stencil.";
    }

    /// <summary>Finds out whether a sample of all colors is too much for a device.</summary>
    public static string? FindCostProblem(GpuSupportedLimits limits, IEnumerable<GpuTextureFormat?> colors)
    {
        uint bytes = TextureFormats.GetBytesPerSample(colors.OfType<GpuTextureFormat>()), most = limits.MaxColorAttachmentBytesPerSample;
        return bytes > most ? $"A sample of all its colors counts for {bytes} bytes, and {GpuSupportedLimits.NameOf(GpuLimit.MaxColorAttachmentBytesPerSample)} is {most}." : null;
    }
}
