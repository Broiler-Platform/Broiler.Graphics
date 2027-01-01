using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu;

/// <summary>What the specification says about a vertex format. <see cref="VertexFormats"/> has one of these for each.</summary>
/// <param name="Scalar">What a shader gets for each component. In place of <see cref="ShaderScalar.F32"/>, it can also take <see cref="ShaderScalar.F16"/>.</param>
/// <param name="Bytes">How many bytes an attribute has in a buffer.</param>
internal readonly record struct VertexFormatInfo(ShaderScalar Scalar, uint Bytes)
{
    /// <summary>Whether a shader can take it for an input of this type. How many components the two have does not matter.</summary>
    public bool FitsInto(ShaderScalar scalar) => scalar == Scalar || (scalar == ShaderScalar.F16 && Scalar == ShaderScalar.F32);
}

/// <summary>All vertex formats.</summary>
internal static partial class VertexFormats
{
    public static VertexFormatInfo Get(GpuVertexFormat format) => Table[(int)format];
}
