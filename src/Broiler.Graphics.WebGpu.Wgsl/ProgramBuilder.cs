using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Ir;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Gives the constants of an entry point the values that a pipeline has for them, and checks all that had to wait for this.</summary>
internal sealed class ProgramBuilder
{
    private readonly ShaderModule _module;
    private readonly InterfaceReader _entry;
    private readonly ShaderLimits _limits;
    private readonly ProblemList _problems = new(Explain);

    // The entry point and everything that it needs, each one behind all that it needs itself.
    private FunctionDeclaration _function;
    private Declaration[] _needed;

    private ProgramBuilder(ShaderModule module, InterfaceReader entry, ShaderLimits limits)
    {
        _module = module;
        _entry = entry;
        _limits = limits;
        _function = entry.Function;
        _needed = entry.Needed;
    }

    /// <param name="module">A module without errors.</param>
    /// <param name="constants">The values that the pipeline sets, by what it calls the constants.</param>
    public static ShaderProgram Build(ShaderModule module, InterfaceReader entry, IReadOnlyDictionary<string, double> constants, ShaderLimits limits)
    {
        var builder = new ProgramBuilder(module, entry, limits);
        Dictionary<string, ScalarConstant> values = builder.ReadConstants(constants);

        // Each of these steps needs that there was nothing wrong before. If there are no constants, everything has been checked with the module.
        if (!builder._problems.HasErrors && entry.Constants.Count > 0)
            builder.CheckAgain(values);
        return builder._problems.HasErrors || builder._function.Stage != ShaderStages.Compute ? new ShaderProgram(builder._problems.Problems, builder.Write) : builder.FindWorkgroup();
    }

    /// <summary>Writes the code of a program without problems.</summary>
    private IrModule Write(ShaderProgram program) => Lowering.Lower(_function, _needed, _entry.Inputs, _entry.Outputs, program.WorkgroupSize, program.SubgroupSize);

    /// <summary>Reads what the pipeline sets, and checks that it sets all that it has to.</summary>
    /// <returns>The values by the names of the constants.</returns>
    private Dictionary<string, ScalarConstant> ReadConstants(IReadOnlyDictionary<string, double> constants)
    {
        var values = new Dictionary<string, ScalarConstant>();
        VariableDeclaration[] known = [.. _module.Order.OfType<VariableDeclaration>().Where(variable => variable.Kind == VariableKind.Override)];
        Dictionary<string, VariableDeclaration> keys = known.ToDictionary(FindKey);
        foreach ((string key, double number) in constants.TakeWhile(_ => !_problems.IsFull))
        {
            if (!keys.TryGetValue(key, out VariableDeclaration? constant))
            {
                string more = Array.Find(known, named => named.Name.Text == key) is { } other ? $" It has to use the number {FindKey(other)} for this one." : "";
                _problems.Add(0, 0, $"There is no constant {ProblemList.Quote(key)} that a pipeline could set.{more}");
            }
            else if (Convert(number, constant.ResolvedType!.Scalar) is { } value)
            {
                values.Add(constant.Name.Text, value);
            }
            else
            {
                string text = number.ToString(CultureInfo.InvariantCulture).ToLowerInvariant();
                _problems.Add(constant.Name, $"{ProblemList.Quote(constant.Name.Text)} has the type '{constant.ResolvedType}', and the pipeline sets it to {text}. That does not fit.");
            }
        }

        foreach (VariableDeclaration constant in _needed.OfType<VariableDeclaration>())
        {
            if (constant is { Kind: VariableKind.Override, Initializer: null } && !constants.ContainsKey(FindKey(constant)))
                _problems.Add(constant.Name, $"{ProblemList.Quote(constant.Name.Text)} has no value in the module. So the pipeline has to set it.");
        }

        return values;
    }

    /// <summary>What a pipeline calls a constant: its number if it has one, and only otherwise its name.</summary>
    private static string FindKey(VariableDeclaration constant) =>
        SyntaxAttribute.Find(constant.Attributes, AttributeKind.Id)?.GetNumber()?.ToString(CultureInfo.InvariantCulture) ?? constant.Name.Text;

    /// <summary>Gives a number of the API a type of WGSL. The specification of the API says how.</summary>
    /// <returns>It, or null if the type cannot hold it.</returns>
    private static ScalarConstant? Convert(double number, Scalars type) => type switch
    {
        _ when !double.IsFinite(number) => null,
        Scalars.Bool => ScalarConstant.From(number != 0),

        // For whole numbers, what is behind the point does not count.
        Scalars.I32 or Scalars.U32 => ScalarConstant.From(type, (Int128)Math.Truncate(number)),
        Scalars.F16 => ScalarConstant.From(Scalars.F32, number)?.Convert(type),
        _ => ScalarConstant.From(type, number),
    };

    /// <summary>Checks the entry point and all that it needs once more, now with the values of its constants.</summary>
    /// <remarks>
    /// The tree of the module has room for values of one pipeline, and other pipelines can need it at the same time. So this makes a tree of its own. What comes of it has no
    /// open constants any more: each expression that depends on them has its value, and each type its size.
    /// </remarks>
    private void CheckAgain(Dictionary<string, ScalarConstant> values)
    {
        // Here, nothing can go wrong that has not gone wrong with the module. Warnings have been told then as well.
        var ignored = new ProblemList();
        Module syntax = Parser.Read(_module.Source, _module.Extensions, ignored)!;
        Declaration[] order = NameResolver.Resolve(_module.Source, syntax, ignored)!;
        _function = order.OfType<FunctionDeclaration>().First(function => function.Start == _function.Start);
        HashSet<Declaration> needed = NameResolver.FindNeeded(_function);
        _needed = [.. order.Where(needed.Contains)];

        // Of all the checks for a module, only these two look at values.
        TypeChecker.Check(syntax, _needed, values, _problems);
        PointerChecker.Check(_needed, _problems);
    }

    /// <summary>Finds how large a workgroup of a compute shader is, and checks that the device allows it.</summary>
    private ShaderProgram FindWorkgroup()
    {
        SyntaxAttribute attribute = SyntaxAttribute.Find(_function.Attributes, AttributeKind.WorkgroupSize)!;
        uint[] size = [1, 1, 1];
        for (int i = 0; i < attribute.Arguments.Length; i++)
            size[i] = (uint)((ScalarConstant)attribute.Arguments[i].Value!).Integer;
        string name = ProblemList.Quote(_function.Name.Text);

        (uint Most, string Limit, string Dimension)[] limits =
        [
            (_limits.MaxComputeWorkgroupSizeX, "maxComputeWorkgroupSizeX", "first"),
            (_limits.MaxComputeWorkgroupSizeY, "maxComputeWorkgroupSizeY", "second"),
            (_limits.MaxComputeWorkgroupSizeZ, "maxComputeWorkgroupSizeZ", "third"),
        ];
        for (int i = 0; i < size.Length; i++)
        {
            if (size[i] > limits[i].Most)
                _problems.Add(attribute.Arguments[i], $"A workgroup of {name} has {size[i]} invocations in the {limits[i].Dimension} dimension, and {limits[i].Limit} is {limits[i].Most}.");
        }

        // If one dimension is too large by itself, this is nothing new.
        if (!_problems.HasErrors && (UInt128)size[0] * size[1] * size[2] is var count && count > _limits.MaxComputeInvocationsPerWorkgroup)
            _problems.Add(attribute, $"A workgroup of {name} has {string.Join(" * ", size)} = {count} invocations, and maxComputeInvocationsPerWorkgroup is {_limits.MaxComputeInvocationsPerWorkgroup}.");
        uint? subgroup = FindSubgroup(size[0]);
        CheckStorage(name);
        return new ShaderProgram(_problems.Problems, Write) { WorkgroupSize = (size[0], size[1], size[2]), SubgroupSize = subgroup };
    }

    /// <summary>Finds how large a subgroup has to be, if the shader says it.</summary>
    /// <param name="width">How many invocations a workgroup has in the first dimension.</param>
    private uint? FindSubgroup(uint width)
    {
        if (SyntaxAttribute.Find(_function.Attributes, AttributeKind.SubgroupSize) is not { } attribute)
            return null;
        var size = (uint)attribute.GetNumber()!.Value;
        if (size < _limits.SubgroupMinSize || size > _limits.SubgroupMaxSize)
            _problems.Add(attribute.Arguments[0], $"There are no subgroups with {size} invocations. subgroupMinSize is {_limits.SubgroupMinSize}, and subgroupMaxSize is {_limits.SubgroupMaxSize}.");
        else if (width % size != 0)
            _problems.Add(attribute.Arguments[0], $"A workgroup has {width} invocations in the first dimension. That has to be a multiple of those in a subgroup, and there are {size} of them.");
        return size;
    }

    /// <summary>Checks that there is enough memory for all that the invocations of a workgroup share.</summary>
    private void CheckStorage(string name)
    {
        // Each variable takes a multiple of this, because its size has to be one.
        const int unit = 16;
        VariableDeclaration[] variables = [.. _needed.OfType<VariableDeclaration>().Where(variable => variable.ResolvedType is ReferenceType { Space: AddressSpace.Workgroup })];
        long bytes = variables.Sum(variable => WgslType.RoundUp(unit, ((ReferenceType)variable.ResolvedType!).Store.ByteSize!.Value)), most = _limits.MaxComputeWorkgroupStorageSize;
        if (bytes > most)
            _problems.Add(_function.Name, $"The variables of {name} in the address space 'workgroup' need {bytes} bytes, and maxComputeWorkgroupStorageSize is {most}.", about: variables);
    }

    /// <summary>Says from which constants something comes, and which values the pipeline has for them.</summary>
    /// <returns>A sentence with a blank in front of it, or nothing if there are no constants in it.</returns>
    private static string Explain(SyntaxNode[] about)
    {
        const int most = 3;
        var constants = new List<VariableDeclaration>();
        var seen = new HashSet<SyntaxNode>();
        var open = new Stack<SyntaxNode>(Enumerable.Reverse(about));
        while (constants.Count <= most && open.TryPop(out SyntaxNode? node))
        {
            if (!seen.Add(node))
                continue;
            if (node is VariableDeclaration { Kind: VariableKind.Override, Value: not null } constant)
                constants.Add(constant);
            foreach (SyntaxNode part in GetParts(node).Reverse())
                open.Push(part);
        }

        string[] texts = [.. constants.Take(most).Select(constant => $"{ProblemList.Quote(constant.Name.Text)} is {constant.Value}")];
        return texts switch
        {
            [] => "",
            [var only] => $" Here, {only}.",
            _ when constants.Count > most => $" Here, {string.Join(", ", texts)}, and so on.",
            _ => $" Here, {string.Join(", ", texts[..^1])} and {texts[^1]}.",
        };
    }

    /// <summary>Where constants can be that have something to do with a part of a module. The size of a variable or of what a pointer leads to can come from them.</summary>
    private static IEnumerable<SyntaxNode> GetParts(SyntaxNode node) => node switch
    {
        NameExpression { Declaration: { } declaration } => [declaration],
        NameExpression name => name.TemplateArguments,
        Expression expression => expression.GetParts(),
        SyntaxAttribute attribute => attribute.Arguments,
        VariableDeclaration { Kind: VariableKind.Var, Type: { } type } => [type],
        VariableDeclaration { Kind: VariableKind.Let, ResolvedType: PointerType, Initializer: { } pointer } => [pointer],
        Parameter { ResolvedType: PointerType } parameter => [parameter.Type],
        AliasDeclaration alias => [alias.Type],
        _ => [],
    };
}
