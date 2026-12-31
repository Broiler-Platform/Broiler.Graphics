namespace Broiler.Graphics.WebGpu;

/// <summary>One binding of a bind group layout. It is for one kind of resource, so one of the last five is set, and the others are null.</summary>
public sealed record GpuBindGroupLayoutEntry
{
    /// <summary>The number that shaders use for it.</summary>
    public required uint Binding { get; init; }

    /// <summary>The stages that see it.</summary>
    public required GpuShaderStage Visibility { get; init; }

    public GpuBufferBindingLayout? Buffer { get; init; }

    public GpuSamplerBindingLayout? Sampler { get; init; }

    public GpuTextureBindingLayout? Texture { get; init; }

    public GpuStorageTextureBindingLayout? StorageTexture { get; init; }

    public GpuExternalTextureBindingLayout? ExternalTexture { get; init; }
}

/// <summary>What a binding for a buffer takes.</summary>
public sealed record GpuBufferBindingLayout
{
    public GpuBufferBindingType Type { get; init; } = GpuBufferBindingType.Uniform;

    /// <summary>Whether an offset is given each time the bind group is set, on top of the one in the group.</summary>
    public bool HasDynamicOffset { get; init; }

    /// <summary>How many bytes a buffer has to bring at least. 0 leaves the check to the draw or dispatch.</summary>
    public ulong MinBindingSize { get; init; }
}

/// <summary>What a binding for a sampler takes.</summary>
public sealed record GpuSamplerBindingLayout
{
    public GpuSamplerBindingType Type { get; init; } = GpuSamplerBindingType.Filtering;
}

/// <summary>What a binding for a sampled texture takes.</summary>
public sealed record GpuTextureBindingLayout
{
    public GpuTextureSampleType SampleType { get; init; } = GpuTextureSampleType.Float;

    public GpuTextureViewDimension ViewDimension { get; init; } = GpuTextureViewDimension.D2;

    public bool Multisampled { get; init; }
}

/// <summary>What a binding for a storage texture takes.</summary>
public sealed record GpuStorageTextureBindingLayout
{
    public GpuStorageTextureAccess Access { get; init; } = GpuStorageTextureAccess.WriteOnly;

    public required GpuTextureFormat Format { get; init; }

    public GpuTextureViewDimension ViewDimension { get; init; } = GpuTextureViewDimension.D2;
}

/// <summary>What a binding for an external texture takes. That is meant for the frames of a video, but there are none yet.</summary>
/// <remarks>
/// It also takes a plain texture, as <see cref="GpuTextureViewDimension.D2"/>, with one mip level, one sample of each texel, and the format
/// <see cref="GpuTextureFormat.Rgba8Unorm"/>, <see cref="GpuTextureFormat.Bgra8Unorm"/> or <see cref="GpuTextureFormat.Rgba16Float"/>.
/// </remarks>
public sealed record GpuExternalTextureBindingLayout;
