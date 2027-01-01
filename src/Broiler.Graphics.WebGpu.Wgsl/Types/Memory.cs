using System;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl.Types;

/// <summary>The kinds of memory, and sets of them.</summary>
[Flags]
internal enum AddressSpace
{
    None = 0,
    Function = 1 << 0,
    Private = 1 << 1,
    Workgroup = 1 << 2,
    Uniform = 1 << 3,
    Storage = 1 << 4,
    Immediate = 1 << 5,

    /// <summary>Where textures and samplers are. No module can write its name.</summary>
    Handle = 1 << 6,
}

/// <summary>What can be done with memory, or with the texels of a texture.</summary>
[Flags]
internal enum Access
{
    None = 0,
    Read = 1 << 0,
    Write = 1 << 1,
    ReadWrite = Read | Write,
}

/// <summary>How many elements an array has, or how many bytes a buffer.</summary>
/// <param name="Value">The number. It is 0 if it is known only with a pipeline.</param>
/// <param name="Source">
/// What makes the number then. It is the declaration of an override if it is nothing but its name, or else the expression. Only in the first case can two
/// numbers be the same.
/// </param>
internal readonly record struct Count(long Value, SyntaxNode? Source)
{
    public Phase Phase => Source is null ? Phase.Module : Phase.Pipeline;

    public override string ToString() => Source switch
    {
        null => $"{Value}",
        Declaration declaration => ProblemList.Shorten(declaration.Name.Text),
        _ => "…",
    };
}
