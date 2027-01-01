namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>What a device allows for the workgroups of compute shaders. The names are those of the API. It begins with what every device allows.</summary>
public sealed record ShaderLimits
{
    public uint MaxComputeWorkgroupSizeX { get; init; } = 256;

    public uint MaxComputeWorkgroupSizeY { get; init; } = 256;

    public uint MaxComputeWorkgroupSizeZ { get; init; } = 64;

    public uint MaxComputeInvocationsPerWorkgroup { get; init; } = 256;

    /// <summary>In bytes.</summary>
    public uint MaxComputeWorkgroupStorageSize { get; init; } = 16384;

    public uint SubgroupMinSize { get; init; } = 4;

    public uint SubgroupMaxSize { get; init; } = 128;
}
