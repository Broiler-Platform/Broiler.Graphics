using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Something that is wrong with a module, and where. The place counts UTF-16 units, as the API does.</summary>
/// <param name="Severity">How bad it is. Only an error makes the module invalid.</param>
internal readonly record struct Problem(int Start, int Length, string Message, Severity Severity = Severity.Error);

/// <summary>What is wrong with a module, in the order in which it was found.</summary>
internal sealed class ProblemList
{
    /// <summary>
    /// How many errors are taken, and how many others. There is no use in more than that, and a file that is no WGSL at all could have millions. Both are counted
    /// by themselves, so that no warning can take the place of an error.
    /// </summary>
    public const int Most = 100;

    private readonly List<Problem> _problems = [];
    private int _errors;

    public IReadOnlyList<Problem> Problems => _problems;

    /// <summary>Whether the module is invalid. It can have other problems without that.</summary>
    public bool HasErrors => _errors > 0;

    /// <summary>Whether no more errors are taken. If it takes time to put a message together, one can save it then.</summary>
    public bool IsFull => !CanTake(Severity.Error);

    public bool CanTake(Severity severity) => (severity == Severity.Error ? _errors : _problems.Count - _errors) < Most;

    public void Add(int start, int length, string message, Severity severity = Severity.Error)
    {
        if (!CanTake(severity))
            return;
        _errors += severity == Severity.Error ? 1 : 0;
        _problems.Add(new Problem(start, length, message, severity));
    }

    public void Add(SyntaxNode place, string message, Severity severity = Severity.Error) => Add(place.Start, place.End - place.Start, message, severity);

    public void Add(Name place, string message, Severity severity = Severity.Error) => Add(place.Start, place.Text.Length, message, severity);

    /// <summary>Shows a part of a module in a message, or the beginning of it if it is long.</summary>
    public static string Quote(ReadOnlySpan<char> text, int most = 40) => $"'{Shorten(text, most)}'";

    /// <summary>A text, or its beginning if it is longer than that.</summary>
    public static string Shorten(ReadOnlySpan<char> text, int most = 40)
    {
        if (text.Length <= most)
            return text.ToString();
        // Some characters have two units, which belong together.
        return $"{text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)]}…";
    }
}
