using System.Collections.Generic;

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

    public void Add(int start, int length, string message)
    {
        if (_problems.Count < Most)
            _problems.Add(new Problem(start, length, message));
    }
}
