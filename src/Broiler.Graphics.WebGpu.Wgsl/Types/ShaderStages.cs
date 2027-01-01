using System;

namespace Broiler.Graphics.WebGpu.Wgsl.Types;

/// <summary>The parts of a pipeline that run a shader, and sets of them. The numbers are those of the API.</summary>
[Flags]
internal enum ShaderStages
{
    None = 0,
    Vertex = 1 << 0,
    Fragment = 1 << 1,
    Compute = 1 << 2,
    All = Vertex | Fragment | Compute,
}
