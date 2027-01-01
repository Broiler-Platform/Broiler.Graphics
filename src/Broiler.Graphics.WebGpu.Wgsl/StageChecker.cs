using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Follows the calls from each entry point, and checks what it gets to. Some functions, statements and variables are not for every stage, and no two variables of an
/// entry point can have the same place in a pipeline.
/// </summary>
/// <remarks>It does not matter whether a call or anything else is ever reached while the shader runs. What no entry point gets to can be anything.</remarks>
internal sealed class StageChecker
{
    private readonly ProblemList _problems;

    // Each one is behind all that it calls.
    private readonly FunctionDeclaration[] _functions;

    private readonly HashSet<SyntaxNode> _told = [];

    private StageChecker(FunctionDeclaration[] functions, ProblemList problems)
    {
        _functions = functions;
        _problems = problems;
    }

    /// <param name="order">Everything that the module declares outside of functions, behind all that it needs. The types are known.</param>
    public static void Check(Declaration[] order, ProblemList problems)
    {
        var checker = new StageChecker([.. order.OfType<FunctionDeclaration>()], problems);
        foreach (ShaderStages stage in new[] { ShaderStages.Vertex, ShaderStages.Fragment, ShaderStages.Compute })
            checker.CheckStage(stage);
        checker.CheckPlaces([.. order.OfType<VariableDeclaration>().OrderBy(variable => variable.Start)]);
    }

    /// <summary>Checks everything that the entry points for a stage get to.</summary>
    private void CheckStage(ShaderStages stage)
    {
        // For each function, one of the entry points that get to it.
        var entries = new Dictionary<FunctionDeclaration, FunctionDeclaration>();
        var open = new Queue<FunctionDeclaration>();
        foreach (FunctionDeclaration entry in _functions.Where(function => function.Stage == stage))
            Add(entry, entry);
        while (open.TryDequeue(out FunctionDeclaration? function))
        {
            FunctionDeclaration entry = entries[function];
            foreach ((SyntaxNode place, ShaderStages stages) in function.Limits.Where(limit => (limit.Stages & stage) == 0))
                Tell(place, place is NameExpression name ? ProblemList.Quote(name.Name.Text) : "'discard'", stages);
            foreach ((Declaration needed, NameExpression place) in function.Needs)
            {
                if (needed is FunctionDeclaration called)
                    Add(called, entry);
                else if (needed is VariableDeclaration variable && FindLimit(variable) is { } limit && (limit.Stages & stage) == 0)
                    Tell(place, limit.Name, limit.Stages);
            }

            void Tell(SyntaxNode place, string name, ShaderStages stages)
            {
                if (_problems.IsFull || !_told.Add(place))
                    return;
                string way = function == entry ? $"{Quote(entry)} is a {Describe(stage)} shader" : $"the {Describe(stage)} shader {Quote(entry)} gets to {Quote(function)}";
                _problems.Add(place, $"{name} is only for {Describe(stages)} shaders, and {way}.");
            }
        }

        void Add(FunctionDeclaration function, FunctionDeclaration entry)
        {
            if (entries.TryAdd(function, entry))
                open.Enqueue(function);
        }
    }

    /// <summary>Says for which stages a variable is, or returns null if it is for all of them.</summary>
    private static (string Name, ShaderStages Stages)? FindLimit(VariableDeclaration variable) => variable.ResolvedType switch
    {
        ReferenceType { Space: AddressSpace.Workgroup } => ("Memory in 'workgroup'", ShaderStages.Compute),
        ReferenceType { Space: AddressSpace.Storage, Access: Access.ReadWrite } => ("Memory in 'storage' with 'read_write'", ShaderStages.Fragment | ShaderStages.Compute),
        ReferenceType { Store: TextureType { Access: Access.Write or Access.ReadWrite } texture } => ($"A storage texture with '{TextureType.Describe(texture.Access)}'", ShaderStages.Fragment | ShaderStages.Compute),
        _ => null,
    };

    /// <summary>Checks that no entry point uses two variables that have the same place in a pipeline.</summary>
    private void CheckPlaces(VariableDeclaration[] variables)
    {
        // Only some of them share their place with another one. All immediate data has the same.
        VariableDeclaration[][] groups = [.. variables.GroupBy(FindPlace).Where(group => group.Key is not null).Select(group => group.ToArray()).Where(group => group.Length > 1)];
        if (groups.Length == 0)
            return;

        // This goes through all functions again and again. So everything has a number here: first the variables of all groups, and then the functions.
        var numbers = new Dictionary<Declaration, int>();
        foreach (VariableDeclaration variable in groups.SelectMany(group => group))
            numbers.Add(variable, numbers.Count);
        int count = numbers.Count;
        foreach (FunctionDeclaration function in _functions)
            numbers.Add(function, numbers.Count);
        int[][] needs = [.. _functions.Select(function => function.Needs.Where(need => numbers.ContainsKey(need.Declaration)).Select(need => numbers[need.Declaration]).ToArray())];

        // Sets of variables are numbers as well. For each binary digit of its place in its group, a variable has one of two bits, by what this digit is. If a set has both
        // bits of a digit, it has two variables. So a few bits are enough for a group of any size, and it takes no time to join sets.
        var sets = new ulong[numbers.Count];
        for (int next = 0, first = 0; next < groups.Length && !_problems.IsFull;)
        {
            var owners = new List<VariableDeclaration[]>();
            int start = first;
            for (; next < groups.Length; next++)
            {
                int digits = BitOperations.Log2((uint)groups[next].Length - 1) + 1;
                if (owners.Count + digits > 32)
                    break;
                for (int i = 0; i < groups[next].Length; i++, first++)
                {
                    for (int digit = 0; digit < digits; digit++)
                        sets[first] |= 1UL << (2 * (owners.Count + digit)) << ((i >> digit) & 1);
                }

                owners.AddRange(Enumerable.Repeat(groups[next], digits));
            }

            for (int i = 0; i < needs.Length; i++)
            {
                ulong set = 0;
                foreach (int need in needs[i])
                    set |= sets[need];
                sets[count + i] = set;
            }

            CheckEntryPoints(sets.AsSpan(count), owners);
            sets.AsSpan(start..first).Clear();
        }
    }

    /// <param name="sets">For each function, what it uses or gets to.</param>
    /// <param name="owners">The group to which each pair of bits belongs.</param>
    private void CheckEntryPoints(ReadOnlySpan<ulong> sets, List<VariableDeclaration[]> owners)
    {
        // One problem for each place is enough, even if many entry points have it.
        var told = new HashSet<VariableDeclaration[]>();
        for (int i = 0; i < sets.Length; i++)
        {
            for (ulong both = sets[i] & (sets[i] >> 1) & 0x5555_5555_5555_5555; both != 0 && _functions[i].Stage != ShaderStages.None; both &= both - 1)
            {
                VariableDeclaration[] group = owners[BitOperations.TrailingZeroCount(both) / 2];
                if (told.Add(group))
                    Report(_functions[i], group);
            }
        }
    }

    private void Report(FunctionDeclaration entry, VariableDeclaration[] group)
    {
        // Somewhere behind this entry point, there are at least two of them.
        var seen = new HashSet<Declaration> { entry };
        var open = new Stack<Declaration>(seen);
        while (open.TryPop(out Declaration? declaration))
        {
            foreach ((Declaration needed, _) in declaration.Needs)
            {
                if (seen.Add(needed))
                    open.Push(needed);
            }
        }

        VariableDeclaration[] both = [.. group.Where(seen.Contains).Take(2)];
        string first = ProblemList.Quote(both[0].Name.Text), second = ProblemList.Quote(both[1].Name.Text);
        _problems.Add(both[1].Name, both[0].ResolvedType is ReferenceType { Space: AddressSpace.Immediate }
            ? $"An entry point can use only one variable in the address space 'immediate', and {Quote(entry)} uses {first} and {second}."
            : $"{second} has the same '@group' and '@binding' as {first}, and the entry point {Quote(entry)} uses both.");
    }

    /// <summary>Finds the place that a variable has in a pipeline.</summary>
    /// <returns>Its group and its number there. Both are null for immediate data. If the variable has no place, all of this is null.</returns>
    private static (long?, long?)? FindPlace(VariableDeclaration variable)
    {
        return variable.ResolvedType switch
        {
            ReferenceType { Space: AddressSpace.Immediate } => (null, null),
            ReferenceType { IsResource: true } when FindNumber(AttributeKind.Group) is { } group && FindNumber(AttributeKind.Binding) is { } number => (group, number),
            _ => null,
        };

        long? FindNumber(AttributeKind kind) => SyntaxAttribute.Find(variable.Attributes, kind)?.GetNumber();
    }

    private static string Quote(FunctionDeclaration function) => ProblemList.Quote(function.Name.Text);

    public static string Describe(ShaderStages stages) => string.Join(" and ", new[] { ShaderStages.Vertex, ShaderStages.Fragment, ShaderStages.Compute }.Where(stage => (stages & stage) != 0).Select(stage => $"{stage}".ToLowerInvariant()));
}
