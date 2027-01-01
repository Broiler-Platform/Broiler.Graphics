namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Which invocations of a shader have the same value.</summary>
internal enum Uniformity
{
    /// <summary>Each one can have another value.</summary>
    None,

    /// <summary>All invocations of a subgroup have the same.</summary>
    Subgroup,

    /// <summary>All invocations of a workgroup have the same, or all of a draw.</summary>
    All,
}
