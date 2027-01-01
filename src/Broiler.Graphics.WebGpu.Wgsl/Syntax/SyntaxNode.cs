namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

/// <summary>
/// A part of a module, as the parser has recognized it. The tree of these is what is written. Of what it means, it has the declaration that each name stands for,
/// the types of values and declarations, and where each statement can lead to. These come later.
/// </summary>
/// <param name="start">Where it begins in the source. This counts UTF-16 units, as the API does.</param>
/// <param name="end">Where it has ended.</param>
internal abstract class SyntaxNode(int start, int end)
{
    public int Start { get; } = start;

    public int End { get; } = end;
}

/// <summary>A name with its place.</summary>
internal readonly record struct Name(string Text, int Start)
{
    public int End => Start + Text.Length;
}
