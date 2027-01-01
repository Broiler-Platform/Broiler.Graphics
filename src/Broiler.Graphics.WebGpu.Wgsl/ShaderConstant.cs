using System.Globalization;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>A constant that a pipeline can set. A module declares it with <c>override</c>.</summary>
/// <param name="Number">The number that it has from <c>@id</c>, if it has one.</param>
/// <param name="HasDefault">Whether it has a value if the pipeline does not set it.</param>
public sealed record ShaderConstant(string Name, uint? Number, ShaderScalar Scalar, bool HasDefault)
{
    /// <summary>What a pipeline calls it: its number if it has one, and only otherwise its name.</summary>
    public string Key => Number?.ToString(CultureInfo.InvariantCulture) ?? Name;
}
