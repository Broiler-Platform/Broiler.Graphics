using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>
/// Writes a module as text. What the signs in front of names stand for: <c>%</c> for a value of a function, <c>@</c> for a function or a variable outside of them,
/// <c>$</c> for a structure, and <c>#</c> for a constant that is made of others.
/// </summary>
internal sealed class IrWriter
{
    // Those between two values. What is done with only one value has a word, because a minus in front of a number belongs to that.
    private static readonly string[] Signs = ["+", "-", "*", "/", "%", "&", "|", "^", "<<", ">>", "==", "!=", "<", "<=", ">", ">="];

    /// <summary>Each risk by itself.</summary>
    public static readonly IrRisks[] AllRisks = [.. Enum.GetValues<IrRisks>().Where(risk => risk is not (IrRisks.None or IrRisks.All))];

    private readonly StringBuilder _text = new();

    // What everything is called in the text. Names that are there already get a number, and this is the last one for each of them.
    private readonly Dictionary<object, string> _names = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _taken = [];
    private readonly Dictionary<string, int> _numbers = [];

    // Structures and large constants, each one behind all that it is made of.
    private readonly List<IrStructType> _structures = [];
    private readonly List<IrCompositeConstant> _constants = [];
    private readonly HashSet<IrType> _types = [];

    public IrWriter(IrModule module)
    {
        foreach (IrVariable variable in module.Variables)
        {
            AddName('@', variable, variable.Name);
            Visit(variable.Type);
            Visit(variable.Initial);
        }

        foreach (IrFunction function in module.Functions)
            AddName('@', function, function.Name);
        foreach (IrFunction function in module.Functions)
        {
            _taken.Clear();
            _numbers.Clear();
            foreach (IrParameter parameter in function.Parameters)
            {
                AddName('%', parameter, parameter.Name);
                Visit(parameter.Type);
            }

            Visit(function.Result);
            Visit(function.Body);
        }
    }

    public static string Write(IrModule module)
    {
        var writer = new IrWriter(module);
        writer.WriteHead(module);
        foreach (IrFunction function in module.Functions)
            writer.Write(function);
        return writer._text.ToString();
    }

    /// <summary>The sign of an operator for two values.</summary>
    public static string GetSign(IrOperator operation) => Signs[operation - IrOperator.Add];

    /// <summary>The name that a function has in WGSL.</summary>
    public static string GetName(BuiltInFunction function)
    {
        string name = $"{function}";
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>What a risk is called in the text: the words that its name is made of.</summary>
    public static string GetName(IrRisks risk) => string.Concat($"{risk}".Select((letter, i) => char.IsAsciiLetterUpper(letter) ? $"{(i > 0 ? " " : "")}{char.ToLowerInvariant(letter)}" : $"{letter}"));

    /// <summary>What a function is called in the text.</summary>
    public string GetName(IrFunction function) => _names.GetValueOrDefault(function, "@?");

    private void AddName(char sign, object named, string? name)
    {
        // A name in WGSL never begins with a digit. So what has only a number has no name.
        string text;
        int number = _numbers.GetValueOrDefault(name ?? "");
        do
        {
            number++;
            text = name is null ? $"{number}" : number == 1 ? name : $"{name}_{number}";
        }
        while (!_taken.Add(text));
        _numbers[name ?? ""] = number;
        _names[named] = sign + text;
    }

    private void Visit(IrBlock block)
    {
        foreach (IrInstruction instruction in block.Instructions)
        {
            if (instruction.Type != IrType.None)
            {
                AddName('%', instruction, instruction.Name);
                Visit(instruction.Type);
            }

            foreach (IrValue operand in instruction.Operands)
                Visit(operand as IrConstant);
            foreach (IrBlock inner in instruction.Blocks)
                Visit(inner);
        }
    }

    /// <summary>Finds the structures in a type. Types can be in each other 255 times.</summary>
    private void Visit(IrType type)
    {
        if (!_types.Add(type))
            return;
        switch (type)
        {
            case IrStructType structure:
                foreach (IrMember member in structure.Members)
                    Visit(member.Type);
                _structures.Add(structure);
                break;
            case IrArrayType { Element: var element }:
                Visit(element);
                break;
            case IrPointerType { Target: var target }:
                Visit(target);
                break;
        }
    }

    private void Visit(IrConstant? constant)
    {
        if (constant is null)
            return;
        Visit(constant.Type);
        if (constant is not IrCompositeConstant { Type: not IrVectorType } composite || _names.ContainsKey(constant))
            return;
        foreach (IrConstant part in composite.Parts)
            Visit(part);
        _constants.Add(composite);
        _names[constant] = $"#{_constants.Count}";
    }

    private void WriteHead(IrModule module)
    {
        _text.Append(CultureInfo.InvariantCulture, $"{$"{module.Stage}".ToLowerInvariant()} {GetName(module.EntryPoint)}");
        if (module.Stage == ShaderStages.Compute)
            _text.Append(CultureInfo.InvariantCulture, $" workgroup {module.WorkgroupSize.X}, {module.WorkgroupSize.Y}, {module.WorkgroupSize.Z}");
        if (module.SubgroupSize is { } size)
            _text.Append(CultureInfo.InvariantCulture, $" subgroup {size}");
        _text.Append('\n');
        if (module.Risks != IrRisks.All)
            _text.Append("safe").Append(module.Risks == IrRisks.None ? "" : $" except for {string.Join(", ", AllRisks.Where(risk => (module.Risks & risk) != 0).Select(GetName))}").Append('\n');
        foreach (ShaderValue input in module.Inputs)
            _text.Append("input ").Append(Describe(input)).Append('\n');
        foreach (ShaderValue output in module.Outputs)
            _text.Append("output ").Append(Describe(output)).Append('\n');

        foreach (IrStructType structure in _structures)
        {
            _text.Append(CultureInfo.InvariantCulture, $"\nstruct {structure} align {structure.Alignment}{(structure.Size is { } bytes ? $" size {bytes}" : "")} {{\n");
            foreach ((string name, IrType type, uint offset) in structure.Members)
                _text.Append(CultureInfo.InvariantCulture, $"  {name} : {type} at {offset}\n");
            _text.Append("}\n");
        }

        foreach (IrCompositeConstant constant in _constants)
            _text.Append(CultureInfo.InvariantCulture, $"\nconst {Describe(constant)} : {constant.Type} = {Join(constant.Parts)}\n");
        if (module.Variables.Count > 0)
            _text.Append('\n');
        foreach (IrVariable variable in module.Variables)
        {
            string place = variable.Place is var (group, binding) ? $" at {group}, {binding}" : "", initial = variable.Initial is { } constant ? $" = {Describe(constant)}" : "";
            _text.Append(CultureInfo.InvariantCulture, $"var {Describe(variable)} : {variable.Type}{place}{initial}\n");
        }
    }

    private static string Describe(ShaderValue value)
    {
        string name = value.Name is null ? "" : $"\"{value.Name}\" ", place = value.BuiltIn is null ? $"location {value.Location}" : $"builtin {value.BuiltIn}";
        string way = (value.Interpolation, value.Sampling) == default ? "" : $" {value.Interpolation} {value.Sampling}".ToLowerInvariant();
        string depth = value.DepthMode == DepthMode.Any ? "" : $" {value.DepthMode}".ToLowerInvariant();
        return $"{name}: {IrModule.FindType(value)} {place}{(value.BlendSource is { } source ? $" blend_src {source}" : "")}{way}{depth}{(value.IsInvariant ? " invariant" : "")}";
    }

    private void Write(IrFunction function)
    {
        string parameters = string.Join(", ", function.Parameters.Select(parameter => $"{Describe(parameter)} : {parameter.Type}"));
        _text.Append(CultureInfo.InvariantCulture, $"\nfn {GetName(function)}({parameters}){(function.Result == IrType.None ? "" : $" -> {function.Result}")} {{\n");
        Write(function.Body, 1);
        _text.Append("}\n");
    }

    private void Write(IrBlock block, int depth)
    {
        foreach (IrInstruction instruction in block.Instructions)
        {
            _text.Append(' ', 2 * depth).Append(Describe(instruction));
            WriteBlocks(instruction, depth);
            _text.Append('\n');
        }
    }

    private void WriteBlocks(IrInstruction instruction, int depth)
    {
        switch (instruction)
        {
            case IrIf choice:
                WriteBlock(" ", choice.Then, depth);
                if (choice.Else.Instructions.Count > 0)
                    WriteBlock(" else ", choice.Else, depth);
                break;
            case IrSwitch choice:
                _text.Append(" {\n");
                foreach (IrCase part in choice.Cases)
                {
                    _text.Append(' ', 2 * depth + 2);
                    WriteBlock($"case {string.Join(", ", part.Values)} ", part.Body, depth + 1);
                    _text.Append('\n');
                }

                _text.Append(' ', 2 * depth + 2);
                WriteBlock("default ", choice.Default, depth + 1);
                _text.Append('\n').Append(' ', 2 * depth).Append('}');
                break;
            case IrLoop loop:
                WriteBlock(" ", loop.Body, depth);
                if (loop.Continuing.Instructions.Count > 0)
                    WriteBlock(" continuing ", loop.Continuing, depth);
                break;
        }
    }

    private void WriteBlock(string start, IrBlock block, int depth)
    {
        _text.Append(start).Append("{\n");
        Write(block, depth + 1);
        _text.Append(' ', 2 * depth).Append('}');
    }

    /// <summary>Shows an instruction without the blocks that are in it.</summary>
    public string Describe(IrInstruction instruction)
    {
        string operands = Join(instruction.Operands), what = instruction switch
        {
            IrUnary unary => $"{unary.Operator} ".ToLowerInvariant() + operands,
            IrBinary binary => $"{Describe(binary.Left)} {GetSign(binary.Operator)} {Describe(binary.Right)}",
            IrExtract extract => $"extract {operands}, {extract.Index}",
            IrSwizzle swizzle => $"swizzle {operands}, {string.Join(", ", swizzle.Components)}",
            IrLocal => $"var {operands}",
            IrLoad load => $"load {GetSpace(load.Pointer)} {operands}",
            IrStore store => $"store {GetSpace(store.Pointer)} {operands}",
            IrCall call => $"call {GetName(call.Function)}({operands})",
            IrBuiltInCall call => $"{GetName(call.Function)}({operands})",
            IrConvert => $"convert {operands}",
            IrBitcast => $"bitcast {operands}",
            IrConstruct => $"construct {operands}",
            IrAccess => $"access {operands}",
            IrIf => $"if {operands}",
            IrSwitch => $"switch {operands}",
            IrLoop => "loop",
            IrDiscard => "discard",
            IrBreakIf => $"break if {operands}",
            IrBreak => "break",
            IrContinue => "continue",
            IrReturn => operands == "" ? "return" : $"return {operands}",
            _ => "unreachable",
        };
        return instruction.Type == IrType.None ? what : $"{_names.GetValueOrDefault(instruction, "%?")} : {instruction.Type} = {what}";
    }

    /// <summary>The address space to which a pointer leads.</summary>
    public static string GetSpace(IrValue pointer) => pointer.Type is IrPointerType { Space: var space } ? $"{space}".ToLowerInvariant() : "nowhere";

    private string Join(IReadOnlyList<IrValue> values) => string.Join(", ", values.Select(Describe));

    private string Describe(IrValue value) => value switch
    {
        IrScalarConstant scalar => Describe(scalar),
        IrZeroConstant => $"zero<{value.Type}>",
        IrCompositeConstant { Type: IrVectorType } vector => $"{value.Type}({Join(vector.Parts)})",
        _ => _names.GetValueOrDefault(value, "%?"),
    };

    private static string Describe(IrScalarConstant constant) => constant.Kind switch
    {
        ShaderScalar.Bool => constant.Bits == 0 ? "false" : "true",
        ShaderScalar.I32 => string.Create(CultureInfo.InvariantCulture, $"{(int)constant.Bits}i"),
        ShaderScalar.U32 => $"{constant.Bits}u",
        ShaderScalar.F16 => string.Create(CultureInfo.InvariantCulture, $"{(float)BitConverter.UInt16BitsToHalf((ushort)constant.Bits)}h").ToLowerInvariant(),
        _ => string.Create(CultureInfo.InvariantCulture, $"{BitConverter.UInt32BitsToSingle(constant.Bits)}f").ToLowerInvariant(),
    };
}
