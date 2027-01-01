namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>The type of a single number, or of a truth value.</summary>
public enum ShaderScalar
{
    Bool,
    I32,
    U32,
    F32,
    F16,
}

/// <summary>A value that a shader gets from the stage before, or gives to the next one.</summary>
public sealed record ShaderValue
{
    /// <summary>The name of the parameter or of the member of a structure. It is null if the function returns just this value.</summary>
    public string? Name { get; init; }

    public required ShaderScalar Scalar { get; init; }

    /// <summary>How many numbers it has: one, or the components of a vector, or the elements of <c>clip_distances</c>.</summary>
    public required int Count { get; init; }

    /// <summary>The number by which a vertex attribute, another stage or a color attachment finds it. It is null if this is a built-in value.</summary>
    public uint? Location { get; init; }

    /// <summary>What it is if it has no such number, by the name that WGSL has for it, such as <c>position</c>.</summary>
    public string? BuiltIn { get; init; }

    /// <summary>How the value of a fragment is made of those of the vertices. This matters only between these two stages.</summary>
    public Interpolation Interpolation { get; init; }

    /// <summary>Where that value is taken from.</summary>
    public Sampling Sampling { get; init; }

    /// <summary>Which of the two colors for blending it is, 0 or 1. It is null if this is no such color.</summary>
    public uint? BlendSource { get; init; }

    /// <summary>What the shader promises about it if it is the depth of a fragment.</summary>
    public DepthMode DepthMode { get; init; }

    /// <summary>Whether the same calculation has to give the same position in every shader.</summary>
    public bool IsInvariant { get; init; }
}
