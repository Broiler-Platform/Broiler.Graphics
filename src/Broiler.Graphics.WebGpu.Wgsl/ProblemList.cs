using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>How bad a finding is. The worst comes last.</summary>
public enum Severity
{
    /// <summary>It is not told.</summary>
    Off,
    Info,
    Warning,

    /// <summary>The module cannot be used, or the pipeline cannot be created.</summary>
    Error,
}

/// <summary>Something that is wrong with a shader module, or with what a pipeline wants to do with it.</summary>
/// <param name="Start">Where it is in the source of the module, in UTF-16 units. It is 0 if it is in no certain place.</param>
/// <param name="Length">How long this place is. It is 0 if there is none.</param>
/// <param name="Severity">How bad it is. Only an error makes the module or the pipeline invalid.</param>
public readonly record struct Problem(int Start, int Length, string Message, Severity Severity = Severity.Error);

/// <summary>What is wrong with a module, in the order in which it was found.</summary>
/// <param name="explain">Says more about some parts of the module in a sentence that is added to a message. This can be null, or return an empty text.</param>
internal sealed class ProblemList(Func<SyntaxNode[], string>? explain = null)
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

    /// <param name="about">What the problem comes from, if that is more than what is in this place.</param>
    public void Add(SyntaxNode place, string message, Severity severity = Severity.Error, SyntaxNode[]? about = null) => Add(place.Start, place.End, message, severity, about ?? [place]);

    /// <param name="about">What the problem comes from, if that is more than this name.</param>
    public void Add(Name place, string message, Severity severity = Severity.Error, SyntaxNode[]? about = null) => Add(place.Start, place.End, message, severity, about ?? []);

    private void Add(int start, int end, string message, Severity severity, SyntaxNode[] about)
    {
        if (CanTake(severity))
            Add(start, end - start, message + explain?.Invoke(about), severity);
    }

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
