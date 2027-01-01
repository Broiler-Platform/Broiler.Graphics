using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl.Types;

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
