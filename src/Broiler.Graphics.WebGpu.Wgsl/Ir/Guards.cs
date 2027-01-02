using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>
/// Puts guards into a module, so that nothing in it can do harm while it runs. A guard comes right in front of the instruction that it is for, and gives it other operands.
/// Everything else stays as it is. This part goes through the code, and has the guards for numbers and for places in memory.
/// </summary>
/// <remarks>
/// <see cref="IrRisks"/> says what the guards have to achieve. Where that leaves several ways, an index that is too large leads to the last part of what it is for. So each
/// pointer leads to memory that is there, wherever it goes.
/// </remarks>
internal sealed partial class Guards
{
    private const uint BitsInNumber = 32;

    private readonly IrModule _module;

    // What there are guards against.
    private readonly IrRisks _risks;

    // The function where this is now, and what has come into the block so far.
    private IrFunction _function;
    private List<IrInstruction> _code = [];

    private Guards(IrModule module, IrRisks risks)
    {
        _module = module;
        _risks = risks;
        _function = module.EntryPoint;
    }

    /// <param name="module">Nobody else can have this, because it changes.</param>
    /// <param name="handled">What needs no guards.</param>
    /// <returns>The module to take from now on.</returns>
    public static IrModule Add(IrModule module, IrRisks handled)
    {
        var guards = new Guards(module, module.Risks & ~handled);
        foreach (IrFunction function in module.Functions)
        {
            guards._function = function;
            guards.Visit(function.Body);
        }

        return guards.Finish(module.Risks & handled);
    }

    private bool IsGuarded(IrRisks risk) => (_risks & risk) != 0;

    private void Visit(IrBlock block)
    {
        List<IrInstruction> outer = _code, own = _code = new List<IrInstruction>(block.Instructions.Count);
        for (int i = 0; i < block.Instructions.Count; i++)
        {
            IrInstruction instruction = block.Instructions[i];
            bool canGoOn = instruction is IrLoop round && IsGuarded(IrRisks.Loops) && !EndsByItself(round);
            foreach (IrBlock inner in instruction.Blocks)
                Visit(inner);
            switch (instruction)
            {
                case IrAccess access:
                    Guard(access);
                    break;
                case IrBinary binary:
                    Guard(binary);
                    break;
                case IrConvert convert:
                    Guard(convert);
                    break;
                case IrBuiltInCall { Function: BuiltInFunction.TextureStore } store when IsGuarded(IrRisks.Texels):
                    GuardStore(store);
                    continue;
                case IrBuiltInCall call:
                    Guard(call);
                    break;
                case IrLoop loop when canGoOn:
                    Guard(loop, isEndReached: block.Instructions.ElementAtOrDefault(i + 1) is not IrUnreachable);
                    break;
            }

            Add(instruction);
        }

        block.Replace(own);
        _code = outer;
    }

    private void Guard(IrBuiltInCall call)
    {
        switch (call.Function)
        {
            case BuiltInFunction.BufferView or BuiltInFunction.BufferArrayView when IsGuarded(IrRisks.Views):
                GuardView(call);
                break;
            case BuiltInFunction.ExtractBits or BuiltInFunction.InsertBits when IsGuarded(IrRisks.BitRanges):
                // The offset and the count are the last two values.
                int at = call.Operands.Count - 2;
                IrValue offset = Least(call.Operands[at], Number(BitsInNumber));
                call.ReplaceOperand(at, offset);
                call.ReplaceOperand(at + 1, Least(call.Operands[at + 1], Apply(IrOperator.Subtract, Number(BitsInNumber), offset)));
                break;
            case BuiltInFunction.TextureLoad or BuiltInFunction.TextureDimensions:
                GuardTexel(call);
                break;
        }
    }

    private void Guard(IrAccess access)
    {
        (AddressSpace space, IrType target, _) = (IrPointerType)access.Pointer.Type;
        bool isInBuffer = space is AddressSpace.Uniform or AddressSpace.Storage;
        if (target is IrStructType || !IsGuarded(!isInBuffer ? IrRisks.Indices : target.PartCount is null ? IrRisks.OpenArrays : IrRisks.BufferIndices))
            return;

        // A number that is known fits, unless only the buffer knows how many elements there are. The first one is always there.
        if (access.Index is IrScalarConstant { Bits: var known } && (known == 0 || target.PartCount is not null))
            return;
        IrValue last = target.PartCount is { } count ? Number(count - 1) : Apply(IrOperator.Subtract, Call(IrScalarType.U32, BuiltInFunction.ArrayLength, access.Pointer), Number(1));
        access.ReplaceOperand(1, Least(Unsigned(access.Index), last));
    }

    private void Guard(IrBinary binary)
    {
        if (binary.Left.Type.Scalar is not (ShaderScalar.I32 or ShaderScalar.U32))
            return;
        if (binary.Operator is IrOperator.Divide or IrOperator.Remainder && IsGuarded(IrRisks.Divisions))
            binary.ReplaceOperand(1, MakeDivisor(binary.Left, binary.Right));
        else if (binary.Operator is IrOperator.ShiftLeft or IrOperator.ShiftRight && IsGuarded(IrRisks.Shifts) && !IsKnown(binary.Right, number => number < BitsInNumber))
            binary.ReplaceOperand(1, Apply(IrOperator.And, binary.Right, IrConstant.Repeat(binary.Right.Type, BitsInNumber - 1)));
    }

    /// <summary>Puts 1 in place of each divisor that does not work. The quotient is the left number then, and the remainder is 0, as WGSL wants it.</summary>
    private IrValue MakeDivisor(IrValue dividend, IrValue divisor)
    {
        IrType type = divisor.Type;
        IrConstant one = IrConstant.Repeat(type, 1);
        bool canBeZero = !IsKnown(divisor, number => number != 0);
        if (type.Scalar == ShaderScalar.U32)
            return canBeZero ? Call(type, BuiltInFunction.Max, divisor, one) : divisor;

        // The least number has no counterpart above 0. So nothing can divide it by -1.
        IrValue? isWrong = canBeZero ? Apply(IrOperator.Equal, divisor, IrConstant.MakeZero(type)) : null;
        if (!IsKnown(dividend, number => number != int.MinValue) && !IsKnown(divisor, number => number != -1))
        {
            IrValue isTooLarge = Apply(IrOperator.Equal, dividend, IrConstant.Repeat(type, int.MinValue));
            if (!IsKnown(divisor, number => number == -1))
                isTooLarge = Apply(IrOperator.And, isTooLarge, Apply(IrOperator.Equal, divisor, IrConstant.Repeat(type, -1)));
            isWrong = isWrong is null ? isTooLarge : Apply(IrOperator.Or, isWrong, isTooLarge);
        }

        return isWrong is null ? divisor : Call(type, BuiltInFunction.Select, divisor, one, isWrong);
    }

    /// <summary>Whether a value is a constant, and all of its numbers are like that.</summary>
    private static bool IsKnown(IrValue value, Func<long, bool> condition) => value is IrConstant constant && constant.GetNumbers().All(number => condition(number.Whole));

    private void Guard(IrConvert convert)
    {
        IrType from = convert.Operand.Type;
        ShaderScalar to = convert.Type.Scalar!.Value;
        if (to is not (ShaderScalar.I32 or ShaderScalar.U32) || !IsGuarded(IrRisks.Conversions))
            return;

        // These are numbers that both types have. An f32 has no room for all digits of the largest i32, and an f16 does not even get that far.
        double most = from.Scalar == ShaderScalar.F16 ? 65504 : to == ShaderScalar.I32 ? 2147483520 : 4294967040;
        double least = to == ShaderScalar.U32 ? 0 : from.Scalar == ShaderScalar.F16 ? -65504 : int.MinValue;
        convert.ReplaceOperand(0, Call(from, BuiltInFunction.Clamp, convert.Operand, IrConstant.Repeat(from, least), IrConstant.Repeat(from, most)));
    }

    /// <summary>Has a view begin at a multiple of what its type needs, and end inside of the buffer. There is always room for one with a single element.</summary>
    private void GuardView(IrBuiltInCall call)
    {
        IrValue offset = Unsigned(call.Operands[1]);
        if (offset is IrScalarConstant { Bits: 0 } && call.Operands.Count == 2)
            return;
        IrType buffer = ((IrPointerType)call.Operands[0].Type).Target, type = ((IrPointerType)call.Type).Target;
        IrValue all = buffer.Size is { } bytes ? Number(bytes) : Call(IrScalarType.U32, BuiltInFunction.BufferLength, call.Operands[0]);

        // If the type ends with an array, this is where its elements begin, and how many bytes each of them has.
        (uint first, uint stride) = type switch
        {
            IrStructType { Members: [.., { Type: IrArrayType array, Offset: var before }] } => (before, array.Stride),
            IrArrayType array => (0u, array.Stride),
            _ => (0u, 0u),
        };
        IrValue size = Number(type.Size ?? first + stride);
        if (call.Operands.Count > 2)
        {
            // Only whole elements count.
            size = Call(IrScalarType.U32, BuiltInFunction.Max, Least(Unsigned(call.Operands[2]), all), size);
            size = Apply(IrOperator.Subtract, size, Apply(IrOperator.Remainder, Apply(IrOperator.Subtract, size, Number(first)), Number(stride)));
            call.ReplaceOperand(2, size);
        }

        call.ReplaceOperand(1, Apply(IrOperator.And, Least(offset, Apply(IrOperator.Subtract, all, size)), Number(~(type.Alignment - 1))));
    }

    private T Add<T>(T instruction)
        where T : IrInstruction
    {
        _code.Add(instruction);
        return instruction;
    }

    /// <summary>Writes the instructions of a block. None of those around it can be in the same list.</summary>
    private void Fill(IrBlock block, Action write)
    {
        List<IrInstruction> outer = _code;
        _code = [];
        write();
        block.Replace(_code);
        _code = outer;
    }

    private void AddIf(IrValue condition, Action then) => Fill(Add(new IrIf(condition, new IrBlock(), new IrBlock())).Then, then);

    private IrLocal AddLocal(IrValue initial, string name) => Add(new IrLocal(new IrPointerType(AddressSpace.Function, initial.Type, Access.ReadWrite), initial) { Name = name });

    private IrBuiltInCall Call(IrType type, BuiltInFunction function, params IrValue[] arguments) => Add(new IrBuiltInCall(type, function, arguments));

    private static IrScalarConstant Number(uint number) => new(ShaderScalar.U32, number);

    /// <summary>Takes whole numbers for some without a sign. If one of them was below 0, it is too large for everything then.</summary>
    private IrValue Unsigned(IrValue number)
    {
        IrType type = number.Type.With(ShaderScalar.U32);
        if (number.Type == type)
            return number;
        if (number is not IrConstant constant)
            return Add(new IrBitcast(type, number));
        IrScalarConstant[] parts = [.. constant.GetNumbers().Select(part => Number(part.Bits))];
        return type is IrVectorType ? new IrCompositeConstant(type, parts) : parts[0];
    }

    /// <summary>Joins two values with a sign. What is known already needs no instruction.</summary>
    private IrValue Apply(IrOperator sign, IrValue left, IrValue right)
    {
        if (sign == IrOperator.Subtract && right is IrScalarConstant { Bits: 0 })
            return left;
        if (sign is IrOperator.Subtract or IrOperator.And && left is IrScalarConstant { Kind: ShaderScalar.U32, Bits: var first } && right is IrScalarConstant { Bits: var second })
            return Number(sign == IrOperator.And ? first & second : first - second);
        return Add(new IrBinary(sign >= IrOperator.Equal ? left.Type.With(ShaderScalar.Bool) : left.Type, sign, left, right));
    }

    /// <summary>The smaller one of two numbers without a sign, or of each component of two vectors.</summary>
    private IrValue Least(IrValue first, IrValue second) => first is IrScalarConstant { Bits: var left } && second is IrScalarConstant { Bits: var right }
        ? Number(Math.Min(left, right))
        : Call(first.Type, BuiltInFunction.Min, first, second);
}
