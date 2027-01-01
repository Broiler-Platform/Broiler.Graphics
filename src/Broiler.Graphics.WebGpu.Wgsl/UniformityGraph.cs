using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// A value in a function, or the fact that invocations get to a place in it together. It leads to all that it depends on: if each of these is the same for all
/// invocations, so is this one. Whatever depends on nothing has no node, and is null instead. It is the same for all that have begun the function together.
/// </summary>
internal sealed class UniformityNode
{
    /// <summary>The numbers of the ends that stand for something that can differ. The inputs of a function have those behind them.</summary>
    public const int Different = 0, DifferentBetweenSubgroups = 1, FirstInput = 2;

    /// <summary>Something that this depends on. For a decision, it is the way to there.</summary>
    public UniformityNode? First { get; private init; }

    /// <summary>Something else that this depends on. For a decision, it is the value that decides.</summary>
    public UniformityNode? Second { get; private set; }

    /// <summary>What a call gets. Its results depend only on some of this.</summary>
    private UniformityNode?[] Inputs { get; init; } = [];

    /// <summary>The places in <see cref="Inputs"/> of what this depends on.</summary>
    private int[] UsedInputs { get; init; } = [];

    /// <summary>The number of this end, or -1 if this leads to something else.</summary>
    public int End { get; private init; } = -1;

    /// <summary>What this is in the source, as far as a message needs it: that which can differ, or the value that decides.</summary>
    public SyntaxNode? Place { get; private init; }

    /// <summary>Whether a value decides here which way invocations take.</summary>
    public bool IsDecision { get; private init; }

    /// <summary>Whether each invocation can have something else here. Where this is not known yet, it can still turn out at the end of a loop.</summary>
    public bool IsDifferent { get; private init; }

    /// <summary>Makes something that can differ, or returns null if all invocations have the same.</summary>
    public static UniformityNode? MakeSource(Uniformity uniformity, SyntaxNode place) => uniformity == Uniformity.All
        ? null
        : new UniformityNode { End = uniformity == Uniformity.None ? Different : DifferentBetweenSubgroups, IsDifferent = uniformity == Uniformity.None, Place = place };

    /// <summary>Makes something that a function gets from those that call it.</summary>
    public static UniformityNode MakeInput(int number) => new() { End = FirstInput + number };

    /// <summary>Joins two things on which something depends.</summary>
    public static UniformityNode? Join(UniformityNode? one, UniformityNode? other)
    {
        // Once it is known that something differs, it does not matter what else it depends on.
        if (one == other || other is null || one is { IsDifferent: true })
            return one;
        return one is null || other.IsDifferent ? other : new UniformityNode { First = one, Second = other };
    }

    /// <summary>Finds how invocations get to what is behind a condition, or behind anything else that decides about their way.</summary>
    /// <param name="way">How they get to the condition.</param>
    /// <param name="value">What the condition depends on. If this is nothing but the way, there is nothing new behind it.</param>
    public static UniformityNode? Decide(UniformityNode? way, UniformityNode? value, SyntaxNode place) => value == way
        ? way
        : new UniformityNode { First = way, Second = value, Place = place, IsDecision = true, IsDifferent = value is { IsDifferent: true } };

    /// <summary>Makes something that can change with each round of a loop.</summary>
    /// <param name="before">What it is before the first one.</param>
    public static UniformityNode BeginRounds(UniformityNode? before) => new() { First = before, IsDifferent = before is { IsDifferent: true } };

    /// <param name="end">What this is at the end of a round. The next one begins with that.</param>
    public void EndRound(UniformityNode? end) => Second = end;

    /// <summary>Makes what a call gives back.</summary>
    /// <param name="node">What this depends on in any case.</param>
    /// <param name="inputs">Everything that the call gets.</param>
    /// <param name="used">The places in it of what matters.</param>
    public static UniformityNode? MakeResult(UniformityNode? node, UniformityNode?[] inputs, int[] used)
    {
        bool isUsed = false;
        foreach (int input in used)
        {
            if (inputs[input] is { IsDifferent: true })
                return inputs[input];
            isUsed |= inputs[input] is not null;
        }

        return isUsed ? new UniformityNode { First = node, Inputs = inputs, UsedInputs = used, IsDifferent = node is { IsDifferent: true } } : node;
    }

    /// <summary>Goes through all that this depends on.</summary>
    /// <param name="index">How many have been there before.</param>
    /// <param name="next">The next one. It can be null, as everywhere.</param>
    /// <returns>Whether there is one more.</returns>
    public bool TryGetNext(int index, out UniformityNode? next)
    {
        next = index switch { 0 => First, 1 => Second, _ => index - 2 < UsedInputs.Length ? Inputs[UsedInputs[index - 2]] : null };
        return index - 2 < UsedInputs.Length;
    }

    // What follows is for the graph only.

    /// <summary>The order in which the graph has found the nodes, beginning with 1. It is 0 for those that it has not found yet.</summary>
    internal int Number { get; set; }

    /// <summary>The smallest number to which this leads among nodes whose group is not known yet.</summary>
    internal int LeastNumber { get; set; }

    /// <summary>How many of the nodes to which this leads the graph has followed.</summary>
    internal int Followed { get; set; }

    /// <summary>The number of a group of nodes that lead to each other, beginning with 1. Most groups have one node. It is 0 as long as it is not known.</summary>
    internal int Group { get; set; }
}

/// <summary>Finds the ends to which nodes lead.</summary>
internal sealed class UniformityGraph
{
    // Each node is behind all to which it leads, except for those in its own group.
    private readonly List<UniformityNode> _nodes = [];
    private int _groups;

    // For each group, a bit for each end to which it leads. This takes some numbers for each group, one behind the other.
    private readonly ulong[] _ends;
    private readonly int _size;

    // For each kind of end that can differ, why the nodes lead to it, by their numbers. This is only there if a message has needed it.
    private readonly (SyntaxNode? Value, SyntaxNode? Source)[]?[] _reasons = new (SyntaxNode?, SyntaxNode?)[]?[UniformityNode.FirstInput];

    /// <param name="starts">The nodes that one wants to know something about.</param>
    /// <param name="ends">How many ends there are.</param>
    public UniformityGraph(IEnumerable<UniformityNode?> starts, int ends)
    {
        FindGroups(starts);
        _size = (ends + 63) / 64;
        _ends = new ulong[_groups * _size];
        foreach (UniformityNode node in _nodes)
        {
            Span<ulong> own = _ends.AsSpan((node.Group - 1) * _size, _size);
            if (node.End >= 0)
                own[node.End / 64] |= 1UL << (node.End % 64);
            for (int i = 0; node.TryGetNext(i, out UniformityNode? next); i++)
            {
                if (next is null || next.Group == node.Group)
                    continue;
                ReadOnlySpan<ulong> others = GetEnds(next);
                for (int part = 0; part < own.Length; part++)
                    own[part] |= others[part];
            }
        }
    }

    /// <summary>Finds all nodes, and which of them lead to each other. This does not call itself, because a way through them can have any length.</summary>
    /// <remarks>This is the algorithm of Tarjan for strongly connected components. It looks at each connection once.</remarks>
    private void FindGroups(IEnumerable<UniformityNode?> starts)
    {
        var way = new Stack<UniformityNode>();
        var open = new Stack<UniformityNode>();
        int count = 0;
        foreach (UniformityNode? start in starts)
        {
            Enter(start);
            while (way.TryPeek(out UniformityNode? node))
            {
                if (node.TryGetNext(node.Followed++, out UniformityNode? next))
                {
                    if (next is { Number: > 0, Group: 0 })
                        node.LeastNumber = Math.Min(node.LeastNumber, next.LeastNumber);
                    Enter(next);
                    continue;
                }

                // If nothing leads from here to a node that was there before, all that are still open since this one are a group.
                if (node.LeastNumber == node.Number)
                {
                    _groups++;
                    UniformityNode member;
                    do
                    {
                        member = open.Pop();
                        member.Group = _groups;
                        _nodes.Add(member);
                    }
                    while (member != node);
                }

                way.Pop();
                if (way.TryPeek(out UniformityNode? before))
                    before.LeastNumber = Math.Min(before.LeastNumber, node.LeastNumber);
            }
        }

        void Enter(UniformityNode? node)
        {
            if (node is null or { Number: > 0 })
                return;
            node.Number = node.LeastNumber = ++count;
            open.Push(node);
            way.Push(node);
        }
    }

    private ReadOnlySpan<ulong> GetEnds(UniformityNode? node) => node is null ? [] : _ends.AsSpan((node.Group - 1) * _size, _size);

    /// <summary>Finds out which invocations have the same value, if all inputs of the function are the same for all of them.</summary>
    public Uniformity FindUniformity(UniformityNode? node) => GetEnds(node) switch
    {
        [var ends, ..] when (ends & (1 << UniformityNode.Different)) != 0 => Uniformity.None,
        [var ends, ..] when (ends & (1 << UniformityNode.DifferentBetweenSubgroups)) != 0 => Uniformity.Subgroup,
        _ => Uniformity.All,
    };

    /// <summary>Makes an empty set of ends, with a bit for each.</summary>
    public ulong[] MakeSet() => new ulong[_size];

    /// <summary>Finds the numbers of the inputs to which a node leads.</summary>
    /// <param name="known">A set of ends that do not matter any more. This adds all that it finds.</param>
    public List<int> FindInputs(UniformityNode? node, ulong[] known)
    {
        var inputs = new List<int>();
        ReadOnlySpan<ulong> ends = GetEnds(node);
        for (int part = 0; part < ends.Length; part++)
        {
            for (ulong rest = ends[part] & ~known[part]; rest != 0; rest &= rest - 1)
            {
                int end = part * 64 + BitOperations.TrailingZeroCount(rest);
                if (end >= UniformityNode.FirstInput)
                    inputs.Add(end - UniformityNode.FirstInput);
            }

            known[part] |= ends[part];
        }

        return inputs;
    }

    /// <summary>Finds out why something can be different in each invocation.</summary>
    /// <param name="last">The last end that counts as different: <see cref="UniformityNode.DifferentBetweenSubgroups"/> is for both kinds.</param>
    /// <returns>
    /// The value that decides about this, and something on which it depends and that can differ. If this is no way of invocations, but only a value itself, there can be
    /// nothing that decides about it.
    /// </returns>
    public (SyntaxNode? Value, SyntaxNode Source) FindReason(UniformityNode node, int last)
    {
        (SyntaxNode? value, SyntaxNode? source) = (_reasons[last] ??= FindReasons(last))[node.Number];
        return (value, source!);
    }

    /// <summary>Finds the reason for each node, along its shortest way to something that can differ.</summary>
    private (SyntaxNode? Value, SyntaxNode? Source)[] FindReasons(int last)
    {
        // This goes from the ends to the beginning. So it needs the nodes that lead to each one: first how many there are, and then these themselves.
        var starts = new int[_nodes.Count + 2];
        foreach ((_, UniformityNode to) in GetConnections())
            starts[to.Number + 1]++;
        for (int i = 1; i < starts.Length; i++)
            starts[i] += starts[i - 1];
        var before = new UniformityNode[starts[^1]];
        int[] places = [.. starts];
        foreach ((UniformityNode from, UniformityNode to) in GetConnections())
            before[places[to.Number]++] = from;

        var reasons = new (SyntaxNode? Value, SyntaxNode? Source)[_nodes.Count + 1];
        var open = new Queue<UniformityNode>(_nodes.Where(node => node.End >= 0 && node.End <= last));
        foreach (UniformityNode end in open)
            reasons[end.Number].Source = end.Place;
        while (open.TryDequeue(out UniformityNode? node))
        {
            foreach (UniformityNode from in before.AsSpan(starts[node.Number]..starts[node.Number + 1]))
            {
                if (reasons[from.Number].Source is not null)
                    continue;

                // Either it is the value that makes the difference here, or something that has decided before about the way to here.
                reasons[from.Number] = reasons[node.Number];
                if (from.IsDecision && from.Second == node)
                    reasons[from.Number].Value = from.Place;
                open.Enqueue(from);
            }
        }

        return reasons;
    }

    private IEnumerable<(UniformityNode From, UniformityNode To)> GetConnections()
    {
        foreach (UniformityNode node in _nodes)
        {
            for (int i = 0; node.TryGetNext(i, out UniformityNode? next); i++)
            {
                if (next is not null)
                    yield return (node, next);
            }
        }
    }
}
