using System;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>The kinds of memory, and sets of them.</summary>
[Flags]
public enum AddressSpace
{
    None = 0,

    /// <summary>The variables of functions.</summary>
    Function = 1 << 0,

    /// <summary>What each invocation has for itself, in all functions.</summary>
    Private = 1 << 1,

    /// <summary>What the invocations of a workgroup share.</summary>
    Workgroup = 1 << 2,

    /// <summary>Uniform buffers.</summary>
    Uniform = 1 << 3,

    /// <summary>Storage buffers.</summary>
    Storage = 1 << 4,

    /// <summary>The few bytes that come right with the commands.</summary>
    Immediate = 1 << 5,

    /// <summary>Where textures and samplers are. No module can write its name.</summary>
    Handle = 1 << 6,
}
