namespace Broiler.Graphics.WebGpu;

/// <summary>What an adapter tells about itself.</summary>
/// <remarks>The first four are empty. They would help pages to tell users apart, and the specification allows to leave them out.</remarks>
public sealed record GpuAdapterInfo
{
    /// <summary>Who made the GPU.</summary>
    public string Vendor { get; init; } = "";

    /// <summary>The family that the GPU belongs to.</summary>
    public string Architecture { get; init; } = "";

    /// <summary>Which model it is.</summary>
    public string Device { get; init; } = "";

    /// <summary>What the driver says about it.</summary>
    public string Description { get; init; } = "";

    /// <summary>The smallest subgroup in a shader. 4 if there are no subgroups.</summary>
    public uint SubgroupMinSize { get; init; } = 4;

    /// <summary>The largest subgroup in a shader. 128 if there are no subgroups.</summary>
    public uint SubgroupMaxSize { get; init; } = 128;

    /// <summary>Whether it stands in for a GPU: slower than one, and the same everywhere.</summary>
    public bool IsFallbackAdapter { get; init; }
}
