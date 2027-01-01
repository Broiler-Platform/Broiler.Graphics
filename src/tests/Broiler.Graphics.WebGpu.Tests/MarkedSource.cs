using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>
/// A module with marks in it, which are not a part of it. The place of each problem is between « and ». Places that messages name are between ‹ and ›.
/// </summary>
internal sealed class MarkedSource
{
    private readonly string _marked;
    private readonly List<(int Start, int End)> _problems = [];
    private readonly List<int> _places = [];

    public MarkedSource(string marked)
    {
        _marked = marked;
        var text = new StringBuilder();
        foreach (char character in marked)
        {
            switch (character)
            {
                case '«':
                    _problems.Add((text.Length, text.Length));
                    break;
                case '»':
                    _problems[^1] = (_problems[^1].Start, text.Length);
                    break;
                case '‹':
                    _places.Add(text.Length);
                    break;
                case '›':
                    break;
                default:
                    text.Append(character);
                    break;
            }
        }

        Text = text.ToString();
    }

    /// <summary>The module without the marks.</summary>
    public string Text { get; }

    /// <summary>Checks that the problems are those that are marked, in this order.</summary>
    /// <param name="messages">
    /// What each of them says. In these, {0} stands for the first place that is marked for messages, {1} for the next one, and so on. In front of what is no error, they
    /// have how bad it is: <c>Warning: There is no rule 'a'.</c>
    /// </param>
    public void CheckProblems(IReadOnlyList<Problem> problems, params string[] messages)
    {
        Check.Equal(messages.Length, _problems.Count, $"The places that are marked in \"{_marked}\"");
        object[] places = [.. _places.Select(DescribePlace)];
        IEnumerable<Problem> expected = _problems.Zip(messages, (place, message) =>
        {
            Severity severity = Array.Find([Severity.Info, Severity.Warning], severity => message.StartsWith($"{severity}: ", StringComparison.Ordinal));
            string text = severity == Severity.Off ? message : message[$"{severity}: ".Length..];
            return new Problem(place.Start, place.End - place.Start, places.Length == 0 ? text : string.Format(text, places), severity == Severity.Off ? Severity.Error : severity);
        });
        Check.Equal(string.Join("\n", expected), string.Join("\n", problems), $"What is wrong with \"{_marked}\"");
    }

    private string DescribePlace(int position) => $"line {1 + Text[..position].Count(character => character == '\n')}, column {position - Text.LastIndexOf('\n', position)}";
}
