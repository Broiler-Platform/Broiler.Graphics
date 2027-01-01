namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>A buffer, a texture or a sampler that a shader uses. The bind groups of a pipeline have to bring it.</summary>
/// <param name="Name">The name of its variable.</param>
/// <param name="Group">The number of the bind group in which it is.</param>
/// <param name="Binding">Its number there.</param>
public abstract record ShaderResource(string Name, uint Group, uint Binding);

/// <summary>A buffer, as a shader sees it.</summary>
/// <param name="IsUniform">Whether it is a uniform buffer. Otherwise, it is a storage buffer.</param>
/// <param name="CanWrite">Whether shaders can write to it. This is only possible in storage buffers.</param>
/// <param name="MinBindingSize">
/// How many bytes it has to have at least. If it ends with an array without a size, there has to be room for one element. This is 0 if the shader never looks at the
/// buffer as a type.
/// </param>
public sealed record ShaderBuffer(string Name, uint Group, uint Binding, bool IsUniform, bool CanWrite, ulong MinBindingSize) : ShaderResource(Name, Group, Binding);

/// <summary>What decides how a texture is read between its texels.</summary>
/// <param name="IsComparison">Whether it compares the depths in a texture with another depth.</param>
public sealed record ShaderSampler(string Name, uint Group, uint Binding, bool IsComparison) : ShaderResource(Name, Group, Binding);

/// <summary>A texture that a shader can only read.</summary>
/// <param name="Scalar">What a shader gets for each channel of a texel. For a texture with depths, this is <see cref="ShaderScalar.F32"/>.</param>
public sealed record ShaderTexture(string Name, uint Group, uint Binding, TextureDimension Dimension, ShaderScalar Scalar, bool IsDepth, bool IsMultisampled)
    : ShaderResource(Name, Group, Binding);

/// <summary>A texture that a shader uses like memory, without a sampler.</summary>
/// <param name="Format">The format of its texels, by the name that the API has for it, such as <c>rgba8unorm</c>.</param>
public sealed record ShaderStorageTexture(string Name, uint Group, uint Binding, TextureDimension Dimension, string Format, Access Access) : ShaderResource(Name, Group, Binding);

/// <summary>A frame of a video.</summary>
public sealed record ShaderExternalTexture(string Name, uint Group, uint Binding) : ShaderResource(Name, Group, Binding);

/// <summary>A texture and a sampler with which a shader reads it.</summary>
public readonly record struct SamplerUse(ShaderResource Texture, ShaderSampler Sampler);

/// <summary>How a shader looks at the texels of a texture.</summary>
public enum TextureDimension
{
    D1,
    D2,
    D2Array,
    Cube,
    CubeArray,
    D3,
}
