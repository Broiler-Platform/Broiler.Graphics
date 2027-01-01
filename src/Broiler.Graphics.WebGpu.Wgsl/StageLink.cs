using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>A value that a stage of a pipeline gets or gives under a name that WGSL has for it.</summary>
/// <param name="Inputs">The stages that can get it.</param>
/// <param name="Outputs">The stages that can give it.</param>
/// <param name="Extension">What a module has to enable before it can use it.</param>
/// <param name="Uniform">The stages in which all invocations of a workgroup, or of a draw, get the same.</param>
/// <param name="UniformInSubgroup">The stages in which only those of a subgroup get the same.</param>
internal sealed record BuiltInValue(
    string Name, WgslType Type, ShaderStages Inputs = ShaderStages.None, ShaderStages Outputs = ShaderStages.None, Extensions Extension = Extensions.None,
    ShaderStages Uniform = ShaderStages.None, ShaderStages UniformInSubgroup = ShaderStages.None);

/// <summary>How the value of a fragment is made of those of the vertices around it.</summary>
public enum Interpolation
{
    Perspective,

    /// <summary>Without regard to how far away the vertices are.</summary>
    Linear,

    /// <summary>It is the value of one vertex.</summary>
    Flat,
}

/// <summary>Where that value is taken from.</summary>
public enum Sampling
{
    /// <summary>The center of a pixel.</summary>
    Center,

    /// <summary>A place that lies in all samples of a pixel that belong to the fragment.</summary>
    Centroid,

    /// <summary>The place of each sample. So the shader runs for each of them.</summary>
    Sample,

    /// <summary>The first vertex. This one and the next are only for <see cref="Interpolation.Flat"/>.</summary>
    First,

    /// <summary>The first vertex or the last one.</summary>
    Either,
}

/// <summary>What a shader promises about the depth that it gives to a fragment. So hardware can leave out fragments without running it.</summary>
internal enum DepthMode
{
    /// <summary>It promises nothing.</summary>
    Any,

    /// <summary>The fragment does not get further away than it was.</summary>
    Less,

    /// <summary>The fragment does not get nearer than it was.</summary>
    Greater,
}

/// <summary>What links a value of a shader with the stages around it, as its attributes say it.</summary>
/// <param name="Location">The number that the other stage has for it as well.</param>
/// <param name="BuiltIn">What it is, if it has no such number.</param>
/// <param name="BlendSource">Which of the two colors it is that blending takes from one shader, if it is one of these.</param>
/// <param name="IsInvariant">Whether the same calculation has to give the same position in every shader.</param>
internal sealed record StageLink(
    long? Location = null, BuiltInValue? BuiltIn = null, DepthMode DepthMode = DepthMode.Any, Interpolation Interpolation = Interpolation.Perspective,
    Sampling Sampling = Sampling.Center, long? BlendSource = null, bool IsInvariant = false)
{
    /// <summary>That of a value without such attributes.</summary>
    public static readonly StageLink None = new();
}
