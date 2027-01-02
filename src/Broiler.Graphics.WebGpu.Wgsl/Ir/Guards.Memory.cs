using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Memory of workgroups, which holds anything at first.
internal sealed partial class Guards
{
    private const string InvocationIndex = "local_invocation_index";

    /// <summary>A part of a variable that a single instruction can set to zero.</summary>
    /// <param name="Offset">Where it begins, if the variable is a buffer.</param>
    /// <param name="Type">What is behind the variable, or what the buffer is seen as.</param>
    /// <param name="Steps">How to get from there to the part: the number of a member, or how many elements an array has.</param>
    private sealed record Part(IrVariable Variable, uint? Offset, IrType Type, (bool IsArray, uint Number)[] Steps)
    {
        /// <summary>How many of them there are, with all elements of all arrays.</summary>
        public uint Count => Steps.Aggregate(1u, (count, step) => step.IsArray ? count * step.Number : count);
    }

    private IrModule Finish(IrRisks left)
    {
        IrVariable[] variables = [.. _module.Variables.Where(variable => variable.Type is IrPointerType { Space: AddressSpace.Workgroup })];
        IReadOnlyList<ShaderValue> inputs = _module.Inputs;
        IReadOnlyList<IrFunction> functions = _module.Functions;
        if (variables.Length > 0 && IsGuarded(IrRisks.WorkgroupMemory))
        {
            // The invocations share the work, so each of them needs its number.
            (uint x, uint y, uint z) = _module.WorkgroupSize;
            uint invocations = x * y * z;
            IrFunction main = _module.EntryPoint;
            IrInstruction[] body = [.. main.Body.Instructions];
            int place = inputs.TakeWhile(input => input.BuiltIn != InvocationIndex).Count();
            if (invocations > 1 && place == inputs.Count)
            {
                inputs = [.. inputs, new ShaderValue { Name = InvocationIndex, Scalar = ShaderScalar.U32, Count = 1, BuiltIn = InvocationIndex }];
                main = new IrFunction(main.Name, [.. main.Parameters, new IrParameter(IrScalarType.U32, InvocationIndex)], main.Result);
                functions = [.. functions.SkipLast(1), main];
            }

            Fill(main.Body, () =>
            {
                Clear(variables, invocations, invocations > 1 ? main.Parameters[place] : Number(0));
                _code.AddRange(body);
            });
        }

        return new IrModule(_module.Stage, inputs, _module.Outputs, _module.Variables, functions)
        {
            WorkgroupSize = _module.WorkgroupSize,
            SubgroupSize = _module.SubgroupSize,
            Risks = left,
        };
    }

    /// <summary>Has the invocations of a workgroup set its memory to zero together. None of them goes on before all of it is done.</summary>
    /// <param name="invocation">The number of each of them.</param>
    private void Clear(IrVariable[] variables, uint invocations, IrValue invocation)
    {
        foreach (IGrouping<uint, Part> parts in variables.SelectMany(FindParts).GroupBy(part => part.Count))
        {
            uint count = parts.Key;
            if (count > invocations)
                AddLoop(invocation, count, invocations, number => Clear(parts, number));
            else if (invocations > 1)
                AddIf(Apply(IrOperator.Less, invocation, Number(count)), () => Clear(parts, invocation));
            else
                Clear(parts, invocation);
        }

        if (invocations > 1)
            Call(IrType.None, BuiltInFunction.WorkgroupBarrier);
    }

    /// <summary>Counts from a number up to a limit, in steps.</summary>
    private void AddLoop(IrValue start, uint end, uint step, Action<IrValue> body)
    {
        IrLocal next = AddLocal(start, "next");
        IrLoop loop = Add(new IrLoop(new IrBlock(), new IrBlock()));
        IrLoad number = null!;
        Fill(loop.Body, () =>
        {
            number = Add(new IrLoad(IrScalarType.U32, next));
            Add(new IrIf(Apply(IrOperator.Less, number, Number(end)), new IrBlock(), new IrBlock())).Else.Add(new IrBreak());
            body(number);
        });
        Fill(loop.Continuing, () => Add(new IrStore(next, Apply(IrOperator.Add, number, Number(step)))));
    }

    private static IEnumerable<Part> FindParts(IrVariable variable)
    {
        IrType type = ((IrPointerType)variable.Type).Target;
        if (type is not IrBufferType { Size: { } size })
            return FindParts(new Part(variable, null, type, []), type);

        // The size of a buffer is a multiple of 2, and mostly one of 4.
        const uint word = sizeof(uint);
        uint words = size / word;
        Part[] parts = [new(variable, 0, new IrArrayType(IrScalarType.U32, words), [(true, words)]), new(variable, words * word, IrScalarType.F16, [])];
        return parts[(words == 0 ? 1 : 0)..(size % word == 0 ? 1 : 2)];
    }

    /// <param name="whole">The place from which to go on.</param>
    /// <param name="type">What is there.</param>
    private static IEnumerable<Part> FindParts(Part whole, IrType type)
    {
        // Nobody can store an atomic, and a large array at once would be too much work for a single invocation.
        if (type is not (IrArrayType or IrStructType) || (type.Contents & (IrContents.Arrays | IrContents.Atomics)) == 0)
            return [whole];
        return type is IrArrayType { Element: var element, Count: { } count }
            ? FindParts(whole with { Steps = [.. whole.Steps, (true, count)] }, element)
            : ((IrStructType)type).Members.SelectMany((member, i) => FindParts(whole with { Steps = [.. whole.Steps, (false, (uint)i)] }, member.Type));
    }

    /// <param name="number">Which one of each part it is.</param>
    private void Clear(IEnumerable<Part> parts, IrValue number)
    {
        foreach (Part part in parts)
            Clear(part, number);
    }

    private void Clear(Part part, IrValue number)
    {
        // With each number, the last array moves on by one element, and every other one only when those behind it are at their end.
        var indices = new IrValue[part.Steps.Length];
        for (int i = indices.Length - 1; i >= 0; i--)
        {
            (bool isArray, uint count) = part.Steps[i];
            bool isFirst = !part.Steps.Take(i).Any(step => step.IsArray);
            indices[i] = !isArray ? Number(count) : isFirst ? number : Apply(IrOperator.Remainder, number, Number(count));
            if (isArray && !isFirst)
                number = Apply(IrOperator.Divide, number, Number(count));
        }

        var pointer = (IrPointerType)part.Variable.Type with { Target = part.Type };
        IrValue place = part.Offset is { } offset ? Call(pointer, BuiltInFunction.BufferView, part.Variable, Number(offset)) : part.Variable;
        foreach (IrValue index in indices)
        {
            pointer = pointer with { Target = pointer.Target.GetPart(pointer.Target is IrStructType ? ((IrScalarConstant)index).Bits : 0) };
            place = Add(new IrAccess(pointer, place, index));
        }

        if (pointer.Target is IrAtomicType { Content: var content })
            Call(IrType.None, BuiltInFunction.AtomicStore, place, IrConstant.MakeZero(content));
        else
            Add(new IrStore(place, IrConstant.MakeZero(pointer.Target)));
    }
}
