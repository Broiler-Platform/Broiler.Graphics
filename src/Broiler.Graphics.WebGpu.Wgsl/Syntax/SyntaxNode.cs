namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

/// <summary>A part of a module, as the parser has recognized it. The tree of these is what is written, and says nothing yet about what it means.</summary>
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
