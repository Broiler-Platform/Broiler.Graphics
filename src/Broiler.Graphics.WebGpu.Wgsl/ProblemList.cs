using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Something that is wrong with a module, and where. The place counts UTF-16 units, as the API does.</summary>
internal readonly record struct Problem(int Start, int Length, string Message);

/// <summary>What is wrong with a module, in the order in which it was found.</summary>
internal sealed class ProblemList
{
    /// <summary>There is no use in more than that, and a file that is no WGSL at all could have millions.</summary>
    public const int Most = 100;

    private readonly List<Problem> _problems = [];

    public IReadOnlyList<Problem> Problems => _problems;

    /// <summary>Whether nothing more is taken. If it takes time to put a message together, one can save it then.</summary>
    public bool IsFull => _problems.Count == Most;

    public void Add(int start, int length, string message)
    {
        if (!IsFull)
            _problems.Add(new Problem(start, length, message));
    }

    public void Add(SyntaxNode place, string message) => Add(place.Start, place.End - place.Start, message);

    public void Add(Name place, string message) => Add(place.Start, place.Text.Length, message);

    /// <summary>Shows a part of a module in a message, or the beginning of it if it is long.</summary>
    public static string Quote(ReadOnlySpan<char> text)
    {
        const int most = 40;
        if (text.Length <= most)
            return $"'{text}'";
        // Some characters have two units, which belong together.
        return $"'{text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)]}…'";
    }
}
