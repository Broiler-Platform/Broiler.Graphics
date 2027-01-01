using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>A place in a function to which several ways lead, such as the end of an <c>if</c>.</summary>
/// <param name="start">The place at which these ways part, as <see cref="VariableHistory.Here"/> has told it. Until then, all of them have the same variables.</param>
internal sealed class Junction(int start)
{
    public int Start { get; } = start;

    /// <summary>How many ways have come here so far.</summary>
    public int Ways { get; set; }

    /// <summary>How many changes these ways have looked at. Only the ones behind them can make a difference for the next way.</summary>
    public int Seen { get; set; } = start;

    /// <summary>What the variables depend on that have changed on one of the ways.</summary>
    public Dictionary<int, UniformityNode?> Values { get; } = [];
}

/// <summary>
/// What each variable of a function depends on, at the place at which the analysis is now. Where ways part, this can go back to what was there before. Where they come
/// together, it joins what the variables depend on after each of them.
/// </summary>
/// <remarks>
/// This keeps a list of changes, and never looks at a variable that has not changed. So a function with many variables and many ways does not take more time than one that
/// has as many assignments in a row.
/// </remarks>
/// <param name="count">How many variables there are. Each of them has a number below that.</param>
internal sealed class VariableHistory(int count)
{
    private readonly UniformityNode?[] _values = new UniformityNode?[count];

    // Which variable has changed, and what it had before.
    private readonly List<(int Variable, UniformityNode? Before)> _changes = [];

    private readonly Stack<Junction> _junctions = [];

    // For each variable, in which search it was seen last.
    private readonly int[] _seen = new int[count];
    private int _search;

    /// <summary>The place at which the analysis is now. It is the number of changes before it.</summary>
    public int Here => _changes.Count;

    public UniformityNode? this[int variable]
    {
        get => _values[variable];
        set
        {
            if (value == _values[variable])
                return;
            _changes.Add((variable, _values[variable]));
            _values[variable] = value;
        }
    }

    /// <summary>Gives a variable its first value. Nothing has used it before, so this is no change.</summary>
    public void Declare(int variable, UniformityNode? value) => _values[variable] = value;

    /// <summary>Begins something with several ways that come together at its end.</summary>
    public Junction Open()
    {
        var junction = new Junction(Here);
        _junctions.Push(junction);
        return junction;
    }

    /// <summary>Goes from here to a junction. What comes behind this in the source is for another way.</summary>
    public void GoTo(Junction junction)
    {
        _search++;
        foreach ((int variable, UniformityNode? before) in CollectionsMarshal.AsSpan(_changes)[junction.Seen..])
        {
            if (!IsNew(variable))
                continue;

            // If this variable comes up for the first time, it has not changed on the ways before this one.
            UniformityNode? value = _values[variable];
            if (junction.Values.TryGetValue(variable, out UniformityNode? others))
                value = UniformityNode.Join(others, value);
            else if (junction.Ways > 0)
                value = UniformityNode.Join(before, value);
            junction.Values[variable] = value;
        }

        junction.Seen = _changes.Count;
        junction.Ways++;
    }

    /// <summary>Goes back to a place, for another way from there.</summary>
    public void GoBack(int place)
    {
        Span<(int Variable, UniformityNode? Before)> changes = CollectionsMarshal.AsSpan(_changes)[place..];
        for (int i = changes.Length - 1; i >= 0; i--)
            _values[changes[i].Variable] = changes[i].Before;

        // For a junction, it is a change as well if a variable has its old value again. So the list keeps one entry for each of them, which is the first one.
        int kept = place;
        _search++;
        foreach ((int Variable, UniformityNode? Before) change in changes)
        {
            if (IsNew(change.Variable))
                _changes[kept++] = change;
        }

        _changes.RemoveRange(kept, _changes.Count - kept);
        foreach (Junction junction in _junctions)
            junction.Seen = Math.Min(junction.Seen, place);
    }

    /// <summary>Goes on behind the junction that was opened last, with what all ways have brought there.</summary>
    /// <param name="isReached">Whether one of these ways comes from here.</param>
    public void Close(bool isReached)
    {
        Junction junction = _junctions.Peek();
        if (isReached && junction.Ways > 0)
            GoTo(junction);
        _junctions.Pop();

        // If this is the only way, everything is as it has to be.
        if (junction.Ways == 0)
            return;
        GoBack(junction.Start);
        foreach ((int variable, UniformityNode? value) in junction.Values)
            _values[variable] = value;
    }

    /// <summary>Whether a variable comes up for the first time in this search.</summary>
    private bool IsNew(int variable)
    {
        bool isNew = _seen[variable] != _search;
        _seen[variable] = _search;
        return isNew;
    }
}
