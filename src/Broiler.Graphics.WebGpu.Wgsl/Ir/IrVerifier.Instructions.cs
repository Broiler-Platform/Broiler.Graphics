using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Each instruction by itself.
internal sealed partial class IrVerifier
{
    /// <param name="isEndOfRound">Whether it is the last thing that a loop does in each round.</param>
    /// <returns>What is wrong with an instruction, or null if nothing is.</returns>
    private string? FindProblem(IrInstruction instruction, bool isEndOfRound)
    {
        IrType type = instruction.Type;
        if (instruction is IrBuiltInCall function)
            return FindProblem(function);
        (bool isRight, string problem) = instruction switch
        {
            IrUnary unary => (type == unary.Operand.Type && CanApply(unary.Operator, type), "The sign does not work with such a value, or it gives another type."),
            IrBinary binary => (type == FindResult(binary.Operator, binary.Left.Type, binary.Right.Type), "The sign does not work with such values, or it gives another type."),
            IrConvert { Operand.Type: var source } => (source is IrScalarType or IrVectorType && CanConvert(source, type), "There is no such conversion."),
            IrBitcast { Operand.Type: var source } =>
                (HasBits(source) && HasBits(type) && source.Size == type.Size && source != type, "Only the bits of another type with the same size can be taken for this one."),
            IrConstruct => (HasParts(type, instruction.Operands), "These are not the parts of such a value."),
            IrExtract { Container.Type: var source, Index: var index } => (index < source.PartCount && type == source.GetPart(index), "The value has no such part."),
            IrSwizzle swizzle => (IsRight(swizzle), "The value has no such components."),
            IrLocal { Initial.Type: var initial } =>
                (type is IrPointerType { Space: AddressSpace.Function, Target: var held } && held == initial, "This is a pointer to memory of the function with what it holds at first."),
            IrAccess access => (IsRight(access), "There is no such part behind the pointer."),
            IrLoad { Pointer.Type: var pointer } =>
                (pointer is IrPointerType { Target: var read } && read == type && (read.IsConstructible || IsHandle(read)), "There is no such value behind the pointer."),
            IrStore store =>
                (store.Pointer.Type is IrPointerType { Access: Access.ReadWrite, Target: var written } && written == store.Value.Type, "Nobody can write such a value there."),
            IrCall call => (IsRight(call), "There is no such function in front of this one, or it takes other values."),
            IrIf { Condition.Type: var condition } => (condition == IrScalarType.Bool, "This is no condition."),
            IrBreakIf { Condition.Type: var condition } => (condition == IrScalarType.Bool && isEndOfRound, "This is no condition, or not at the end of 'continuing'."),
            IrSwitch choice => (IsRight(choice), "The numbers do not fit, or one of them is there twice."),
            IrDiscard => (_module.Stage == ShaderStages.Fragment, "Only a fragment shader has fragments."),
            IrBreak => (_break is not null, "There is no loop and no switch around this that it can end."),
            IrContinue => (_continue is not null, "There is no loop around this that can go on."),
            IrReturn =>
                (!_isInContinuing && instruction.Operands.Select(value => value.Type).SequenceEqual(GetResults()), "The function returns something else, or cannot end here."),
            _ => (true, ""),
        };
        return isRight ? null : problem;
    }

    private static bool CanApply(IrOperator operation, IrType type) => type is IrScalarType or IrVectorType && operation switch
    {
        IrOperator.Negate => type.Scalar is ShaderScalar.I32 or ShaderScalar.F32 or ShaderScalar.F16,
        IrOperator.Not => type.Scalar == ShaderScalar.Bool,
        IrOperator.Complement => type.Scalar is ShaderScalar.I32 or ShaderScalar.U32,
        _ => false,
    };

    /// <summary>The type of what a sign makes of two values, or null if it does not work with them.</summary>
    private static IrType? FindResult(IrOperator operation, IrType left, IrType right)
    {
        if (left.Scalar is not { } scalar || right.Scalar is null)
            return null;
        bool isWhole = scalar is ShaderScalar.I32 or ShaderScalar.U32, isNumber = scalar != ShaderScalar.Bool;
        switch (operation)
        {
            case IrOperator.ShiftLeft or IrOperator.ShiftRight:
                return isWhole && right == left.With(ShaderScalar.U32) ? left : null;
            case IrOperator.Multiply when scalar == right.Scalar && (left is IrMatrixType || right is IrMatrixType):
                return (left, right) switch
                {
                    (IrMatrixType, IrScalarType) => left,
                    (IrMatrixType matrix, IrVectorType vector) when matrix.Columns == vector.Count => matrix.Column,
                    (IrVectorType vector, IrMatrixType matrix) when matrix.Rows == vector.Count => vector with { Count = matrix.Columns },
                    (IrMatrixType first, IrMatrixType second) when first.Columns == second.Rows => first with { Columns = second.Columns },
                    _ => null,
                };
        }

        bool isRight = left == right && operation switch
        {
            IrOperator.Add or IrOperator.Subtract => isNumber,
            _ when left is IrMatrixType => false,
            IrOperator.Multiply or IrOperator.Divide or IrOperator.Remainder => isNumber,
            IrOperator.And or IrOperator.Or => isWhole || !isNumber,
            IrOperator.Xor => isWhole,
            IrOperator.Equal or IrOperator.NotEqual => true,
            _ => isNumber && operation >= IrOperator.Less,
        };
        return !isRight ? null : operation >= IrOperator.Equal ? left.With(ShaderScalar.Bool) : left;
    }

    /// <summary>Whether a conversion changes what a number is. Between i32 and u32, only the bits are taken for something else.</summary>
    private static bool CanConvert(IrType from, IrType to)
    {
        bool isWhole = from.Scalar is ShaderScalar.I32 or ShaderScalar.U32, becomesWhole = to.Scalar is ShaderScalar.I32 or ShaderScalar.U32;
        return from.Scalar != ShaderScalar.Bool && to.Scalar is { } kind && kind != ShaderScalar.Bool && from != to && from.With(kind) == to && !(isWhole && becomesWhole);
    }

    /// <summary>Whether the bits of a type can be taken for something else.</summary>
    private static bool HasBits(IrType type) => type is IrScalarType or IrVectorType && type.Scalar != ShaderScalar.Bool;

    private static bool IsRight(IrSwizzle swizzle) => swizzle.Vector.Type is IrVectorType vector && swizzle.Components.All(component => component >= 0 && component < vector.Count)
        && swizzle.Type == vector with { Count = swizzle.Components.Count };

    /// <summary>A number that is known has to fit. Of a structure, it is always known.</summary>
    private static bool IsRight(IrAccess access)
    {
        if (access.Pointer.Type is not IrPointerType pointer || access.Index.Type is not IrScalarType { Kind: ShaderScalar.I32 or ShaderScalar.U32 })
            return false;
        uint? index = (access.Index as IrScalarConstant)?.Bits;
        IrType target = pointer.Target;
        if (target is not (IrVectorType or IrMatrixType or IrArrayType or IrStructType) || (target is IrStructType && index is null) || index >= target.PartCount)
            return false;
        return access.Type == pointer with { Target = target.GetPart(index ?? 0) };
    }

    private bool IsRight(IrCall call)
    {
        if (!_functions.Contains(call.Function) || call.Type != call.Function.Result || call.Operands.Count != call.Function.Parameters.Count)
            return false;
        return call.Operands.Zip(call.Function.Parameters).All(pair => CanPass(pair.First.Type, pair.Second.Type));
    }

    /// <summary>Whether a function can take a value for a parameter. It can need less of a buffer than there is.</summary>
    private static bool CanPass(IrType type, IrType parameter) => type == parameter
        || (type is IrPointerType { Target: IrBufferType { Size: { } size } } pointer && parameter is IrPointerType { Target: IrBufferType needed } && pointer with { Target = needed } == parameter
            && !(needed.Size > size));

    private static bool IsRight(IrSwitch choice)
    {
        (long least, long most) = choice.Selector.Type is IrScalarType { Kind: ShaderScalar.I32 } ? (int.MinValue, int.MaxValue) : (0L, uint.MaxValue);
        long[] values = [.. choice.Cases.SelectMany(part => part.Values)];
        return choice.Selector.Type is IrScalarType { Kind: ShaderScalar.I32 or ShaderScalar.U32 } && choice.Cases.All(part => part.Values.Count > 0)
            && values.All(value => value >= least && value <= most) && values.Distinct().Count() == values.Length;
    }

    /// <summary>Looks for the version of a built-in function that a call means.</summary>
    /// <returns>What is wrong with the call, or null if nothing is.</returns>
    private string? FindProblem(IrBuiltInCall call)
    {
        WgslType[] arguments = [.. call.Operands.Select(value => _types.Find(value.Type))];
        WgslType? template = call is { Function: BuiltInFunction.BufferView or BuiltInFunction.BufferArrayView, Type: IrPointerType view } ? _types.Find(view.Target) : null;
        Choice? choice = OverloadResolver.Choose(BuiltInFunctions.Find(IrWriter.GetName(call.Function)), template, arguments, Scalars.All & ~Scalars.Abstract);
        if (choice is null || _types.Get(choice.Result) != call.Type || (template is not null && !IsView(call.Function, ((IrPointerType)call.Type).Target)))
            return "There is no such version of the function.";
        if ((choice.Signature.Stages & _module.Stage) == 0)
            return "The function does not exist in this stage.";
        foreach (Limit limit in (choice.Signature.Limits ?? []).Where(limit => limit.IsConstant))
        {
            if (call.Operands[limit.Argument] is not IrConstant constant || !GetNumbers(constant).All(number => number >= limit.Least && number <= limit.Most))
                return $"Value {limit.Argument + 1} has to be a constant from {limit.Least} to {limit.Most}.";
        }

        // In the source, one value can be enough for all components.
        bool isSplit = call.Function switch
        {
            BuiltInFunction.Select => call.Operands[2].Type == call.Type.With(ShaderScalar.Bool),
            BuiltInFunction.Mix => call.Operands[2].Type == call.Type,
            _ => true,
        };
        return isSplit ? null : "Each component needs a value of its own.";
    }

    /// <summary>Whether a shader can look at a part of a buffer as this type. Only the function for an array says how long that part is.</summary>
    private static bool IsView(BuiltInFunction function, IrType type) =>
        type.Alignment > 0 && (type.Contents & IrContents.Atomics) == 0 && (function == BuiltInFunction.BufferView || (type.Contents & IrContents.Open) != 0);

    /// <summary>The whole numbers in a scalar or a vector.</summary>
    private static IEnumerable<long> GetNumbers(IrConstant constant) => constant is IrScalarConstant { Kind: var kind, Bits: var bits }
        ? [kind == ShaderScalar.I32 ? (int)bits : bits]
        : Enumerable.Range(0, (int)constant.Type.PartCount!.Value).SelectMany(i => GetNumbers(constant.GetPart((uint)i)));
}
