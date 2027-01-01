using System;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>What a shader can do with memory, or with the texels of a texture.</summary>
[Flags]
public enum Access
{
    None = 0,
    Read = 1 << 0,
    Write = 1 << 1,
    ReadWrite = Read | Write,
}
