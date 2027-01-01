using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Checks the entry points of a module, and what they get from the stages around them and give to them.</summary>
/// <remarks>Where the link of a value is null, something is wrong with it, and a problem has told that already.</remarks>
internal sealed class InterfaceChecker
{
    /// <summary>How many inputs or outputs an entry point can have. The specification asks for structures with so many members, and no pipeline can have nearly as many values.</summary>
    private const int MostValues = 1023;

    /// <summary>The names for <c>@interpolate</c>, and what can be behind each of them.</summary>
    private static readonly Dictionary<string, (Interpolation Interpolation, Sampling[] Samplings)> Interpolations = new()
    {
        ["perspective"] = (Interpolation.Perspective, [Sampling.Center, Sampling.Centroid, Sampling.Sample]),
        ["linear"] = (Interpolation.Linear, [Sampling.Center, Sampling.Centroid, Sampling.Sample]),
        ["flat"] = (Interpolation.Flat, [Sampling.First, Sampling.Either]),
    };

    private readonly Extensions _extensions;
    private readonly ProblemList _problems;

    // The structures so far, by their names.
    private readonly Dictionary<string, StructDeclaration> _structures = [];

    // Several entry points can have the same structure. One problem for each place in it is enough.
    private readonly HashSet<SyntaxNode> _told = [];

    // The locations and built-in values of the inputs or outputs that this is about now. These sets can become large, and are used again for the next ones.
    private readonly HashSet<long> _locations = [];
    private readonly HashSet<string> _builtIns = [];

    private InterfaceChecker(Extensions extensions, ProblemList problems)
    {
        _extensions = extensions;
        _problems = problems;
    }

    /// <param name="module">A module whose types are known.</param>
    public static void Check(Module module, ProblemList problems)
    {
        var checker = new InterfaceChecker(module.Extensions, problems);
        foreach (StructDeclaration structure in module.Declarations.OfType<StructDeclaration>())
            checker.Visit(structure);
        foreach (FunctionDeclaration function in module.Declarations.OfType<FunctionDeclaration>().TakeWhile(_ => !problems.IsFull))
            checker.Visit(function);
    }

    private void Visit(StructDeclaration structure)
    {
        if (structure.ResolvedType is not StructType type)
            return;
        _structures.TryAdd(type.Name, structure);
        foreach ((StructMember member, Member described) in structure.Members.Zip(type.Members))
            member.Link = ReadLink(member.Attributes, described.Type);
        CheckLocations(structure, type);
    }

    /// <summary>Checks the locations of a structure. It does not matter whether an entry point uses it.</summary>
    private void CheckLocations(StructDeclaration structure, StructType type)
    {
        (StructMember Member, StageLink Link, WgslType Type)[] members =
            [.. structure.Members.Zip(type.Members).Where(pair => pair.First.Link?.Location is not null).Select(pair => (pair.First, pair.First.Link!, pair.Second.Type))];
        if (members.Any(member => member.Link.BlendSource is not null))
        {
            bool isPair = members is [{ Link: { Location: 0, BlendSource: { } one } }, { Link: { Location: 0, BlendSource: { } other } }] && one != other && members[0].Type == members[1].Type;
            if (isPair || structure.Members.Any(member => member.Link is null))
                return;
            _problems.Add(structure.Name, "With '@blend_src', a structure has two members with '@location', and no others: '@location(0) @blend_src(0)' and '@location(0) @blend_src(1)', both of the same type.");
            foreach ((StructMember member, _, _) in members)
                member.Link = null;
            return;
        }

        var names = new Dictionary<long, string>();
        foreach ((StructMember member, StageLink link, _) in members)
        {
            if (names.TryAdd(link.Location!.Value, member.Name.Text))
                continue;
            _problems.Add(SyntaxAttribute.Find(member.Attributes, AttributeKind.Location)!, $"{ProblemList.Quote(names[link.Location.Value])} has this location already.");
            member.Link = null;
        }
    }

    private void Visit(FunctionDeclaration function)
    {
        SyntaxAttribute[] stages = [.. function.Attributes.Where(attribute => FunctionDeclaration.FindStage(attribute) != ShaderStages.None)];
        if (stages.Length > 1)
        {
            _problems.Add(stages[1], "A function can be an entry point for only one stage.");
            return;
        }

        if (function.Stage != ShaderStages.Compute && Array.Find(function.Attributes, attribute => attribute.Kind is AttributeKind.WorkgroupSize or AttributeKind.SubgroupSize) is { } size)
            _problems.Add(size, "This is only for compute shaders.");
        if (function.Stage == ShaderStages.Compute && SyntaxAttribute.Find(function.Attributes, AttributeKind.WorkgroupSize) is null)
            _problems.Add(stages[0], "A compute shader needs '@workgroup_size'.");
        if (function.IsEntryPoint)
        {
            CheckInputs(function);
            CheckOutputs(function);
            return;
        }

        foreach (SyntaxAttribute[] attributes in function.Parameters.Select(parameter => parameter.Attributes).Append(function.ReturnAttributes))
        {
            if (attributes is [var attribute, ..])
                _problems.Add(attribute, "In front of parameters and results, this is only for entry points.");
        }
    }

    private void CheckInputs(FunctionDeclaration function)
    {
        Values inputs = Begin(function.Stage, isInput: true);
        foreach (Parameter parameter in function.Parameters)
        {
            parameter.Link = parameter.ResolvedType is { } type ? ReadLink(parameter.Attributes, type) : null;
            Add(inputs, parameter, parameter.Attributes, parameter.ResolvedType, parameter.Link);
        }

        if (inputs.Count > MostValues)
            _problems.Add(function.Name, $"An entry point can have at most {MostValues} inputs.");
    }

    private void CheckOutputs(FunctionDeclaration function)
    {
        Values outputs = Begin(function.Stage, isInput: false);
        if (function.ReturnType is not null)
        {
            function.ResultLink = function.ResolvedType is { } type ? ReadLink(function.ReturnAttributes, type) : null;
            Add(outputs, function.ReturnType, function.ReturnAttributes, function.ResolvedType, function.ResultLink);
        }

        if (outputs.Count > MostValues)
            _problems.Add(function.Name, $"An entry point can have at most {MostValues} outputs.");
        else if (function.Stage == ShaderStages.Vertex && !outputs.IsWrong && !_builtIns.Contains("position"))
            _problems.Add(function.Name, "A vertex shader has to return '@builtin(position)'.");
    }

    private Values Begin(ShaderStages stage, bool isInput)
    {
        _locations.Clear();
        _builtIns.Clear();
        return new Values(stage, isInput);
    }

    /// <summary>Adds an input or output of an entry point, or a structure of them.</summary>
    /// <param name="place">What it is in the source.</param>
    private void Add(Values values, SyntaxNode place, SyntaxAttribute[] attributes, WgslType? type, StageLink? link)
    {
        if (type is not StructType structure || link != StageLink.None)
        {
            AddOne(values, place, attributes, type, link);
            return;
        }

        StructMember[] members = _structures[structure.Name].Members;
        for (int i = 0; i < members.Length && values.Count <= MostValues; i++)
            AddOne(values, members[i], members[i].Attributes, structure.Members[i].Type, members[i].Link);
    }

    private void AddOne(Values values, SyntaxNode place, SyntaxAttribute[] attributes, WgslType? type, StageLink? link)
    {
        values.Count++;
        if (type is null || link is null)
        {
            values.IsWrong = true;
        }
        else if (FindProblem(values, type, link) is var (about, problem))
        {
            values.IsWrong = true;
            place = SyntaxAttribute.Find(attributes, about) ?? SyntaxAttribute.Find(attributes, AttributeKind.Location) ?? place;
            if (_told.Add(place))
                _problems.Add(place, problem);
        }
    }

    /// <summary>Finds out whether an entry point can have a value as its next input or output, and notes it.</summary>
    /// <returns>What is wrong, and with which attribute, or null if nothing is. This can also be an attribute that is missing.</returns>
    private (AttributeKind About, string Problem)? FindProblem(Values values, WgslType type, StageLink link)
    {
        bool isBetweenStages = values is { Stage: ShaderStages.Vertex, IsInput: false } or { Stage: ShaderStages.Fragment, IsInput: true };
        return link switch
        {
            { Location: null, BuiltIn: null } when type is StructType => (AttributeKind.Location, $"A structure in another one cannot be an {Describe()} of an entry point."),
            { Location: null, BuiltIn: null } => (AttributeKind.Location, $"Each {Describe()} of an entry point needs '@location' or '@builtin'."),
            { Location: not null, BuiltIn: not null } => (AttributeKind.Location, "Either this or '@builtin' can be here, and not both."),
            { BuiltIn: { } value } when ((values.IsInput ? value.Inputs : value.Outputs) & values.Stage) == 0 =>
                (AttributeKind.Builtin, $"'{value.Name}' is no {Describe()} of a {StageChecker.Describe(values.Stage)} shader."),
            { BuiltIn: { } value } => _builtIns.Add(value.Name) ? null : (AttributeKind.Builtin, $"There is another {Describe()} with '@builtin({value.Name})' already."),
            _ when values.Stage == ShaderStages.Compute => (AttributeKind.Location, values.IsInput ? "The inputs of a compute shader can only have '@builtin'." : "A compute shader has no outputs."),
            { BlendSource: not null } when values is not { Stage: ShaderStages.Fragment, IsInput: false } => (AttributeKind.BlendSrc, "Only outputs of fragment shaders can have this."),
            _ when isBetweenStages && link.Interpolation != Interpolation.Flat && (type.Scalar & (Scalars.I32 | Scalars.U32)) != 0 =>
                (AttributeKind.Interpolate, "Whole numbers cannot be interpolated. Between two stages, they need '@interpolate(flat)'."),

            // The two colors for blending have the location 0, and there are no others then. So the second one counts as the next location.
            _ => _locations.Add(link.Location!.Value + (link.BlendSource ?? 0)) ? null : (AttributeKind.Location, $"There is another {Describe()} with this location already."),
        };

        string Describe() => values.IsInput ? "input" : "output";
    }

    /// <summary>Reads what links a value with the stages around a shader, and checks what does not depend on the stage.</summary>
    /// <returns>The link, or null if something is wrong with it.</returns>
    private StageLink? ReadLink(SyntaxAttribute[] attributes, WgslType type)
    {
        StageLink? link = StageLink.None;
        foreach (SyntaxAttribute attribute in attributes)
        {
            (StageLink? next, string? problem) = ReadAttribute(attribute, attributes, type, link ?? StageLink.None);
            if (problem is not null)
                _problems.Add(attribute, problem);
            link = link is null ? null : next;
        }

        return link;
    }

    /// <param name="attributes">All those of the value.</param>
    /// <param name="link">What the attributes before this one say. If one of these is wrong, it does not matter any more.</param>
    /// <returns>What it says together with them, or null if it is wrong. If nothing has told yet what is wrong, this does.</returns>
    private (StageLink? Link, string? Problem) ReadAttribute(SyntaxAttribute attribute, SyntaxAttribute[] attributes, WgslType type, StageLink link)
    {
        switch (attribute.Kind)
        {
            case AttributeKind.Location when type is not (ScalarType or VectorType) || type.Scalar == Scalars.Bool:
                return (null, $"This is only for numbers and vectors of them, and not for {Quote(type)}.");
            case AttributeKind.Location:
                return (attribute.GetNumber() is { } location ? link with { Location = location } : null, null);
            case AttributeKind.BlendSrc or AttributeKind.Interpolate when SyntaxAttribute.Find(attributes, AttributeKind.Location) is null:
                return (null, "This is only for what has '@location' as well.");
            case AttributeKind.BlendSrc:
                return (attribute.GetNumber() is { } source ? link with { BlendSource = source } : null, null);
            case AttributeKind.Interpolate:
                return ReadInterpolation(attribute, link);
            case AttributeKind.Invariant when SyntaxAttribute.Find(attributes, AttributeKind.Builtin) is not { Arguments: [NameExpression { Name.Text: "position" }, ..] }:
                return (null, "This is only for '@builtin(position)'.");
            case AttributeKind.Invariant:
                return (link with { IsInvariant = true }, null);
            case AttributeKind.Builtin:
                return ReadBuiltIn(attribute, type, link);
            default:
                return (link, null);
        }
    }

    private static (StageLink? Link, string? Problem) ReadInterpolation(SyntaxAttribute attribute, StageLink link)
    {
        // If there is nothing, or something else than names, a problem has told that already.
        if (attribute.Arguments is not [NameExpression { Name.Text: var name }, .. var others])
            return (null, null);
        if (!Interpolations.TryGetValue(name, out (Interpolation Interpolation, Sampling[] Samplings) found))
            return (null, $"There is no {ProblemList.Quote(name)} here. It can be 'perspective', 'linear' or 'flat'.");

        // Without a second name, it is the first one of them.
        string[] names = [.. found.Samplings.Select(sampling => $"{sampling}".ToLowerInvariant())];
        int index = others is [NameExpression { Name.Text: var second }] ? Array.IndexOf(names, second) : 0;
        return index < 0
            ? (null, $"Behind '{name}', there can be only {string.Join(", ", names[..^1].Select(one => $"'{one}'"))} or '{names[^1]}'.")
            : (link with { Interpolation = found.Interpolation, Sampling = found.Samplings[index] }, null);
    }

    private (StageLink? Link, string? Problem) ReadBuiltIn(SyntaxAttribute attribute, WgslType type, StageLink link)
    {
        if (attribute.Arguments is not [NameExpression { Name.Text: var name }, .. var others])
            return (null, null);
        if (Array.Find(BuiltInValues.All, value => value.Name == name) is not { } value)
            return (null, $"There is no built-in value {ProblemList.Quote(name)}.");
        if ((value.Extension & ~_extensions) != 0)
            return (null, TypeChecker.DescribeMissing(name, value.Extension));
        if (value.Type is ArrayType most && !(type is ArrayType array && array.Element == most.Element && array.PartCount <= most.PartCount))
            return (null, $"'{name}' is an array of {Quote(most.Element)} with up to {most.Count} elements, and this is {Quote(type)}.");
        if (value.Type is not ArrayType && value.Type != type)
            return (null, $"'{name}' has the type {Quote(value.Type)}, and this is {Quote(type)}.");
        DepthMode? mode = others switch
        {
            [] => DepthMode.Any,
            [NameExpression { Name.Text: "less" }] when name == "frag_depth" => DepthMode.Less,
            [NameExpression { Name.Text: "greater" }] when name == "frag_depth" => DepthMode.Greater,
            _ => null,
        };
        return mode is null
            ? (null, name == "frag_depth" ? "Behind 'frag_depth', there can be only 'less' or 'greater'." : $"Behind '{name}', there can be nothing else.")
            : (link with { BuiltIn = value, DepthMode = mode.Value }, null);
    }

    private static string Quote(WgslType type) => ProblemList.Quote(type.ToString(), 100);

    /// <summary>The inputs or the outputs of an entry point, as far as they are known.</summary>
    private sealed class Values(ShaderStages stage, bool isInput)
    {
        public ShaderStages Stage { get; } = stage;

        public bool IsInput { get; } = isInput;

        public int Count { get; set; }

        /// <summary>Whether something is wrong with one of them.</summary>
        public bool IsWrong { get; set; }
    }
}
