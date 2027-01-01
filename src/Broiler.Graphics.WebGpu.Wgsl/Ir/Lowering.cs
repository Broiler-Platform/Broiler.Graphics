using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>
/// Writes an entry point, with everything that it uses, as IR. All of it has been checked, and the constants have their values. So nothing can go wrong here. This part is
/// about variables and functions, and has the steps that the others are made of.
/// </summary>
internal sealed partial class Lowering
{
    private readonly TypeMap _types = new();
    private readonly Dictionary<FunctionDeclaration, IrFunction> _functions = [];

    // What the names of variables, constants and parameters stand for. That of a variable stands for a pointer to it.
    private readonly Dictionary<Declaration, IrValue> _values = [];

    // Constants can be made of each other. Here they still are, so that they do not take more memory than before.
    private readonly Dictionary<Constant, IrConstant> _constants = [];

    // Constants that have to be in memory, because the shader takes parts out of them whose numbers it finds only while it runs.
    private readonly Dictionary<IrConstant, IrVariable> _tables = [];

    // The same for other values of this function.
    private readonly Dictionary<IrValue, IrLocal> _copies = [];

    // Pointers to parts of both. Nobody ever writes there.
    private readonly HashSet<IrValue> _parts = [];

    // The block to which instructions are added now, and in how many it is, with itself.
    private IrBlock _block = new();
    private int _depth;

    // How many values the entry point has to return. Other functions return one or none.
    private bool _isEntryPoint;

    private Lowering()
    {
    }

    /// <param name="function">The entry point.</param>
    /// <param name="needed">It and everything that it needs, each one behind all that it needs itself.</param>
    /// <param name="inputs">What it gets, one by one.</param>
    /// <param name="outputs">What it returns, one by one.</param>
    public static IrModule Lower(
        FunctionDeclaration function, Declaration[] needed, IReadOnlyList<ShaderValue> inputs, IReadOnlyList<ShaderValue> outputs, (uint X, uint Y, uint Z) workgroup, uint? subgroup)
    {
        var lowering = new Lowering();
        var variables = new List<IrVariable>();
        foreach (Declaration declaration in needed)
        {
            if (declaration is VariableDeclaration { Kind: VariableKind.Var } variable)
            {
                variables.Add(lowering.Make(variable));
                lowering._values.Add(variable, variables[^1]);
            }
            else if (declaration is FunctionDeclaration next)
            {
                lowering._functions.Add(next, lowering.Write(next, next == function ? inputs : null));
            }
        }

        // An entry point can need a variable only for its type, or name it without doing anything with it.
        IrFunction[] functions = [.. lowering._functions.Values];
        var used = new HashSet<IrValue>();
        foreach (IrFunction written in functions)
            UnusedValues.Remove(written, used);
        return new IrModule(function.Stage, inputs, outputs, [.. variables.Concat(lowering._tables.Values).Where(used.Contains)], functions) { WorkgroupSize = workgroup, SubgroupSize = subgroup };
    }

    private IrVariable Make(VariableDeclaration variable)
    {
        var type = (IrPointerType)_types.Get(variable.ResolvedType);
        (uint, uint)? place = FindNumber(AttributeKind.Group) is { } group && FindNumber(AttributeKind.Binding) is { } binding ? (group, binding) : null;
        IrConstant? initial = type.Space != AddressSpace.Private ? null : variable.Initializer is { Value: { } value } ? Make(value) : IrConstant.MakeZero(type.Target);
        return new IrVariable(type, variable.Name.Text, place, initial);

        uint? FindNumber(AttributeKind kind) => (uint?)SyntaxAttribute.Find(variable.Attributes, kind)?.GetNumber();
    }

    /// <summary>Writes a function.</summary>
    /// <param name="inputs">What it gets from the stage before, if it is the entry point. For all others, this is null.</param>
    private IrFunction Write(FunctionDeclaration function, IReadOnlyList<ShaderValue>? inputs)
    {
        _isEntryPoint = inputs is not null;
        IrParameter[] parameters = inputs is null
            ? [.. function.Parameters.Select(parameter => new IrParameter(_types.Get(parameter.ResolvedType), parameter.Name.Text))]
            : [.. inputs.Select(input => new IrParameter(IrModule.FindType(input), input.Name))];
        var written = new IrFunction(function.Name.Text, parameters, _isEntryPoint ? IrType.None : _types.Get(function.ResolvedType));
        (_block, _depth) = (written.Body, 1);
        _copies.Clear();
        _parts.Clear();

        int next = 0;
        foreach (Parameter parameter in function.Parameters)
        {
            // Of a structure, the entry point gets each member by itself.
            bool isSplit = _isEntryPoint && parameter.ResolvedType is StructType;
            int count = isSplit ? (int)parameter.ResolvedType!.PartCount!.Value : 1;
            _values.Add(parameter, isSplit ? Construct(_types.Get(parameter.ResolvedType), [.. parameters.Skip(next).Take(count)]) : parameters[next]);
            next += count;
        }

        Visit(function.Body);
        if (!_block.IsClosed)
            AddReturn(function);
        if (_copies.Count > 0)
            AddCopies(written);
        return written;
    }

    /// <summary>Ends a function that has no <c>return</c> at its end.</summary>
    private void AddReturn(FunctionDeclaration function)
    {
        // If the function returns something, no way leads here. But the IR can show that only if no chain of conditions has been cut into pieces.
        Add(new IrReturn(function.ResolvedType is null ? [] : Split(IrConstant.MakeZero(_types.Get(function.ResolvedType)))));
    }

    /// <summary>Puts copies of values into memory, each one right behind the instruction that gives the value.</summary>
    private void AddCopies(IrFunction function)
    {
        Visit(function.Body);
        function.Body.Replace([.. function.Parameters.Where(_copies.ContainsKey).Select(parameter => _copies[parameter]), .. function.Body.Instructions]);

        void Visit(IrBlock block)
        {
            foreach (IrBlock inner in block.Instructions.SelectMany(instruction => instruction.Blocks))
                Visit(inner);
            block.Replace(block.Instructions.SelectMany(instruction => _copies.TryGetValue(instruction, out IrLocal? copy) ? (IrInstruction[])[instruction, copy] : [instruction]));
        }
    }

    private T Add<T>(T instruction)
        where T : IrInstruction
    {
        _block.Add(instruction);
        return instruction;
    }

    private IrLoad Load(IrValue pointer) => Add(new IrLoad(((IrPointerType)pointer.Type).Target, pointer));

    private void Store(IrValue pointer, IrValue value) => Add(new IrStore(pointer, value));

    private IrLocal AddLocal(IrValue initial, string? name = null) => Add(MakeLocal(initial, name));

    private static IrLocal MakeLocal(IrValue initial, string? name) => new(new IrPointerType(AddressSpace.Function, initial.Type, Access.ReadWrite), initial) { Name = name };

    /// <summary>Makes a pointer to a part of what is behind a pointer.</summary>
    private IrAccess PointTo(IrValue pointer, IrValue index)
    {
        var type = (IrPointerType)pointer.Type;
        index = Limit(index, type.Target);
        uint part = type.Target is IrStructType ? ((IrScalarConstant)index).Bits : 0;
        return Add(new IrAccess(type with { Target = type.Target.GetPart(part) }, pointer, index));
    }

    /// <summary>
    /// Sees to it that an index which is known is not too large. In the source, it can come from a <c>let</c>, and then this is no mistake. The specification only says
    /// that the shader gets any part of the variable or the value then. Here, it gets the last one.
    /// </summary>
    private static IrValue Limit(IrValue index, IrType container) => index is IrScalarConstant { Bits: var number } && number >= container.PartCount ? MakeIndex(container.PartCount.Value - 1) : index;

    private IrValue Construct(IrType type, IrValue[] parts) =>
        Array.TrueForAll(parts, part => part is IrConstant) ? new IrCompositeConstant(type, [.. parts.Cast<IrConstant>()]) : Add(new IrConstruct(type, parts));

    /// <summary>Takes a part out of a value.</summary>
    private IrValue Extract(IrValue container, uint index) => container switch
    {
        IrConstant constant => constant.GetPart(index),
        IrConstruct construct => construct.Operands[(int)index],

        // Of something large in memory, this needs only a part.
        IrLoad { Type: not IrVectorType, Pointer: var memory } when _parts.Contains(memory) => LoadPart(memory, MakeIndex(index)),
        _ => Add(new IrExtract(container.Type.GetPart(index), container, index)),
    };

    /// <summary>Takes a part out of a value whose number shows only while the shader runs.</summary>
    private IrValue Extract(IrValue container, IrValue index)
    {
        if (Limit(index, container.Type) is IrScalarConstant { Bits: var number })
            return Extract(container, number);
        return LoadPart(container is IrLoad { Pointer: var memory } && _parts.Contains(memory) ? memory : container is IrConstant constant ? GetTable(constant) : GetCopy(container), index);
    }

    private IrLoad LoadPart(IrValue memory, IrValue index)
    {
        IrAccess part = PointTo(memory, index);
        _parts.Add(part);
        return Load(part);
    }

    private IrVariable GetTable(IrConstant constant)
    {
        if (!_tables.TryGetValue(constant, out IrVariable? table))
            _tables.Add(constant, table = new IrVariable(new IrPointerType(AddressSpace.Private, constant.Type, Access.Read), name: null, initial: constant));
        return table;
    }

    private IrLocal GetCopy(IrValue value)
    {
        if (!_copies.TryGetValue(value, out IrLocal? copy))
            _copies.Add(value, copy = MakeLocal(value, value.Name));
        return copy;
    }

    /// <summary>The values that a function has to return for one of the source. Only the entry point returns the members of a structure one by one.</summary>
    private IrValue[] Split(IrValue value) =>
        _isEntryPoint && value.Type is IrStructType { Members.Count: var count } ? [.. Enumerable.Range(0, count).Select(i => Extract(value, (uint)i))] : [value];

    private IrConstant Make(Constant value)
    {
        if (value is ScalarConstant scalar)
            return Make(scalar);
        if (value is ZeroConstant)
            return IrConstant.MakeZero(_types.Get(value.Type));
        if (!_constants.TryGetValue(value, out IrConstant? known))
            _constants.Add(value, known = new IrCompositeConstant(_types.Get(value.Type), [.. Enumerable.Range(0, (int)value.Type.PartCount!.Value).Select(i => Make(value.GetPart(i)))]));
        return known;
    }

    private static IrScalarConstant Make(ScalarConstant value) => MakeNumber(TypeMap.Get(value.Kind), (value.Kind & Scalars.Floats) != 0 ? value.Number : value.Integer);

    private static IrScalarConstant MakeNumber(ShaderScalar kind, double number) => new(kind, kind switch
    {
        ShaderScalar.F32 => BitConverter.SingleToUInt32Bits((float)number),
        ShaderScalar.F16 => BitConverter.HalfToUInt16Bits((Half)number),
        ShaderScalar.I32 => (uint)(int)number,
        _ => (uint)number,
    });

    private static IrScalarConstant MakeIndex(long number) => MakeNumber(ShaderScalar.U32, number);
}
