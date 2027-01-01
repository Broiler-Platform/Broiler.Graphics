using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Finds functions that invocations have to call together, in places to which only some of them may get. Barriers, derivatives and subgroup operations are such
/// functions: each invocation needs something from the others there.
/// </summary>
/// <remarks>
/// What values are does not matter here. If a condition depends on something that can be different in each invocation, then they are taken to go different ways. Behind the
/// condition they are together again, unless some of them may have left the loop or the function.
/// </remarks>
internal sealed class UniformityChecker
{
    private readonly string _source;
    private readonly ProblemList _problems;
    private readonly Dictionary<string, StructDeclaration> _structures;

    // The functions so far, each one behind all that it calls.
    private readonly Dictionary<FunctionDeclaration, FunctionUniformity> _functions = [];

    // The values that make a difference in the problems so far. One problem for each of them is enough.
    private readonly HashSet<SyntaxNode> _told = [];

    // The stage for which the current function is an entry point, if it is one.
    private ShaderStages _stage;

    private UniformityChecker(Module module, string source, ProblemList problems)
    {
        _source = source;
        _problems = problems;
        _structures = module.Declarations.OfType<StructDeclaration>().ToDictionary(structure => structure.Name.Text);
    }

    /// <param name="module">A module that has been through all other checks. If it has errors, this does nothing.</param>
    /// <param name="order">Everything that it declares outside of functions, behind all that it needs.</param>
    /// <param name="source">The source of the module.</param>
    public static void Check(Module module, Declaration[] order, string source, ProblemList problems)
    {
        if (problems.HasErrors)
            return;
        var checker = new UniformityChecker(module, source, problems);
        var severities = new Severity[Enum.GetValues<TriggeringRule>().Length];
        Array.Fill(severities, Severity.Error);
        foreach ((string rule, Severity severity) in module.Severities)
            severities = FunctionAnalysis.Change(severities, rule, severity);
        foreach (FunctionDeclaration function in order.OfType<FunctionDeclaration>())
            checker.Visit(function, severities);
    }

    private void Visit(FunctionDeclaration function, Severity[] severities)
    {
        _stage = function.Stage;
        var analysis = new FunctionAnalysis(function, _functions, function.IsEntryPoint ? [.. function.Parameters.Select(FindUniformity)] : null, severities);
        var graph = new UniformityGraph([.. analysis.Requirements.Select(requirement => requirement.Node), analysis.Result, .. analysis.Contents], UniformityNode.FirstInput + analysis.InputCount);

        // The worst come first. So no warning can take the place of an error, here or in what those that call this function have to know.
        UniformityRequirement[] requirements = [.. analysis.Requirements.OrderByDescending(requirement => requirement.Need.Severity).Where(requirement => Check(graph, requirement))];
        var needs = new List<(int? Input, UniformityNeed Need)>();
        foreach (IGrouping<bool, UniformityRequirement> group in requirements.GroupBy(requirement => requirement.Need.IsForSubgroups))
        {
            // Nothing in the function can be together if the function does not begin together.
            needs.Add((null, group.First().Need));
            ulong[] known = graph.MakeSet();
            foreach (UniformityRequirement requirement in group)
            {
                foreach (int input in graph.FindInputs(requirement.Node, known))
                    needs.Add((input, requirement.Need));
            }
        }

        _functions.Add(function, new FunctionUniformity([.. needs], MakeResult(analysis.Result), [.. analysis.Contents.Select(MakeResult)]));

        UniformityResult MakeResult(UniformityNode? node) => new(graph.FindUniformity(node), [.. graph.FindInputs(node, graph.MakeSet())]);
    }

    /// <summary>Finds out which invocations get the same for a parameter of an entry point.</summary>
    private Uniformity FindUniformity(Parameter parameter) => GetLinks(parameter).Min(link => FindUniformity(link.Link));

    private Uniformity FindUniformity(StageLink link) => link.BuiltIn switch
    {
        { } value when (value.Uniform & _stage) != 0 => Uniformity.All,
        { } value when (value.UniformInSubgroup & _stage) != 0 => Uniformity.Subgroup,
        _ => Uniformity.None,
    };

    /// <summary>Finds what links a parameter with the stage before, or what does that for each member if it is a structure.</summary>
    private IEnumerable<(StageLink Link, string? Member)> GetLinks(Parameter parameter) => parameter.ResolvedType is StructType structure
        ? _structures[structure.Name].Members.Select(member => (member.Link!, (string?)member.Name.Text))
        : [(parameter.Link!, null)];

    /// <summary>Checks something that has to be the same for all invocations.</summary>
    /// <returns>Whether it is, as far as the function itself decides about it. What the function gets from those that call it can still make a difference.</returns>
    private bool Check(UniformityGraph graph, UniformityRequirement requirement)
    {
        (Uniformity least, int end) = requirement.Need.IsForSubgroups ? (Uniformity.Subgroup, UniformityNode.Different) : (Uniformity.All, UniformityNode.DifferentBetweenSubgroups);
        if (graph.FindUniformity(requirement.Node) >= least)
            return true;

        // If not all of them get to the call, this is a problem by itself, and nothing can be said about what they have there.
        if (_problems.CanTake(requirement.Need.Severity) && (requirement.Argument is null || graph.FindUniformity(requirement.Way) >= least))
            Report(requirement, graph.FindReason(requirement.Node!, end));
        return false;
    }

    /// <param name="reason">The value that decides about the way to a call, and what can differ.</param>
    private void Report(UniformityRequirement requirement, (SyntaxNode? Value, SyntaxNode Source) reason)
    {
        // If this is not about the way to a call, it is an argument that decides.
        UniformityNeed need = requirement.Need;
        SyntaxNode value = requirement.Argument ?? reason.Value!;
        if (!_told.Add(value))
            return;

        string name = ProblemList.Quote(need.Call.Callee.Name.Text);
        string all = need.Rule switch { TriggeringRule.Synchronization => "a workgroup", TriggeringRule.DerivativeUniformity => "a draw", _ => "a subgroup" };
        string rule = need.Argument is null ? $"All invocations of {all} have to call {name} together."
            : $"{name} needs the same {(need.Argument.TargetType is PointerType ? "pointer" : "value")} here in all invocations of {all}.";
        string decision = value == need.Argument ? "It depends" : $"The value in {SourceLines.Describe(_source, value.Start)} decides about this, and it depends";
        string hint = Array.Find(TriggeringRuleTable.All, known => known.Rule == need.Rule).Name is { } known ? $" The rule for this is '{known}'." : "";
        _problems.Add(need.Argument ?? need.Call, $"{rule} {decision} on {Describe(reason.Source)}, which can be different in each of them.{hint}", need.Severity);
    }

    /// <summary>Describes something that can differ.</summary>
    private string Describe(SyntaxNode place)
    {
        switch (place)
        {
            case Parameter parameter:
                string? member = GetLinks(parameter).MinBy(link => FindUniformity(link.Link)).Member;
                return member is null ? ProblemList.Quote(parameter.Name.Text) : $"{ProblemList.Quote(parameter.Name.Text)} with its member {ProblemList.Quote(member)}";
            case CallExpression { Callee.Name.Text: var name, Type: not PointerType }:
                return $"what {ProblemList.Quote(name)} gives back";
            default:
                // This is a place in memory. Its name is at the very beginning of the expression.
                var expression = (Expression)place;
                while (expression is not NameExpression)
                    expression = expression.GetParts()[0];
                return ProblemList.Quote(((NameExpression)expression).Name.Text);
        }
    }
}
