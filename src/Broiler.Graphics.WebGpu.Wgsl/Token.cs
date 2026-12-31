using System;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>The smallest piece of a module that has a meaning: a word, a number or a sign.</summary>
/// <param name="Start">Where it begins in the source. This counts UTF-16 units, as the API does.</param>
/// <param name="Bits">What a number is worth, for <see cref="Integer"/> or <see cref="Float"/>.</param>
internal readonly record struct Token(TokenKind Kind, int Start, int Length, long Bits = 0)
{
    public int End => Start + Length;

    /// <summary>The value of an integer.</summary>
    public long Integer => Bits;

    /// <summary>The value of any other number, already rounded to the type that it has.</summary>
    public double Float => BitConverter.Int64BitsToDouble(Bits);
}
