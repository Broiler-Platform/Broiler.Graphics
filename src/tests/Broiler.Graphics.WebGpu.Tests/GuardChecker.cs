using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>
/// Looks for instructions of a module that can do harm and have no guard. This only looks at the code, so it finds them in all modules, and not only where a test runs one. What
/// the guards do is for other tests.
/// </summary>
internal sealed class GuardChecker
{
    private readonly IrModule _module;
    private readonly List<string> _found = [];

    // The largest number that a value can have, where a condition around it or in front of it has seen to that.
    private readonly Dictionary<IrValue, uint> _most = [];

    private GuardChecker(IrModule module) => _module = module;

    /// <returns>What has no guard, although the module promises it.</returns>
    public static IReadOnlyList<string> Check(IrModule module)
    {
        var checker = new GuardChecker(module);
        foreach (IrFunction function in module.Functions)
            checker.Visit(function.Body, around: null);
        return checker._found;
    }

    private void Visit(IrBlock block, IrIf? around)
    {
        var known = new List<IrValue>();
        foreach (IrInstruction instruction in block.Instructions)
        {
            (IrRisks risk, bool isGuarded) = Look(instruction, around);
            if (!isGuarded && (_module.Risks & risk) == 0)
                _found.Add($"{new IrWriter(_module).Describe(instruction)}: no guard for {IrWriter.GetName(risk)}");

            bool isLimited = instruction is IrIf { Condition: IrBinary { Operator: IrOperator.Less, Right: IrScalarConstant { Kind: ShaderScalar.U32, Bits: > 0 } } };
            foreach (IrBlock inner in instruction.Blocks)
            {
                if (isLimited && instruction is IrIf { Condition: IrBinary { Left: var number, Right: IrScalarConstant limit } } choice)
                {
                    if (inner == choice.Then || choice.Else.Instructions is [IrBreak])
                        _most[number] = limit.Bits - 1;
                    else
                        _most.Remove(number);
                    known.Add(number);
                }

                Visit(inner, instruction as IrIf);
            }
        }

        foreach (IrValue number in known)
            _most.Remove(number);
    }

    /// <summary>Finds out what can go wrong with an instruction.</summary>
    /// <param name="around">What it is in, if this is a choice.</param>
    /// <returns>That, and whether there is a guard.</returns>
    private (IrRisks Risk, bool IsGuarded) Look(IrInstruction instruction, IrIf? around)
    {
        switch (instruction)
        {
            case IrAccess { Pointer.Type: IrPointerType { Space: var space, Target: var target } } access when target is not IrStructType:
                bool isInBuffer = space is AddressSpace.Uniform or AddressSpace.Storage;
                uint most = FindMost(access.Index);
                return target.PartCount is { } count ? (isInBuffer ? IrRisks.BufferIndices : IrRisks.Indices, most < count)
                    : (isInBuffer ? IrRisks.OpenArrays : IrRisks.Indices, most == 0 || IsLimited(access.Index, BuiltInFunction.ArrayLength, access.Pointer));
            case IrBinary { Operator: IrOperator.Divide or IrOperator.Remainder, Left: var dividend, Right: var divisor } when IsWhole(divisor):
                bool isRight = divisor switch
                {
                    IrConstant constant => constant.GetNumbers().All(number => number.Whole != 0 && (number.Whole != -1 || IsAll(dividend, other => other != int.MinValue))),
                    IrBuiltInCall { Function: BuiltInFunction.Max or BuiltInFunction.Select, Operands: [_, IrConstant ones, ..] } => IsAll(ones, number => number == 1),
                    _ => false,
                };
                return (IrRisks.Divisions, isRight);
            case IrBinary { Operator: IrOperator.ShiftLeft or IrOperator.ShiftRight } shift:
                return (IrRisks.Shifts, FindMost(shift.Right) < 32);
            case IrConvert { Operand: var operand } when IsWhole(instruction) && !IsWhole(operand):
                return (IrRisks.Conversions, operand is IrBuiltInCall { Function: BuiltInFunction.Clamp, Operands: [_, IrConstant, IrConstant] });
            case IrLoop loop:
                return (IrRisks.Loops, loop.Body.Instructions is [IrLoad { Pointer: IrLocal { Name: "rounds" } }, IrBinary, IrStore, IrBinary, IrIf, ..] || Guards.EndsByItself(loop));
            case IrBuiltInCall call:
                return Look(call, around);
            default:
                return (IrRisks.None, true);
        }
    }

    private (IrRisks Risk, bool IsGuarded) Look(IrBuiltInCall call, IrIf? around)
    {
        IReadOnlyList<IrValue> operands = call.Operands;
        switch (call.Function)
        {
            case BuiltInFunction.BufferView or BuiltInFunction.BufferArrayView:
                uint alignment = ((IrPointerType)call.Type).Target.Alignment;
                IrValue start = operands[1];
                bool isRight = start is IrScalarConstant { Bits: var known } ? known % alignment == 0 && (known == 0 || ((IrPointerType)operands[0].Type).Target.Size is not null)
                    : start is IrBinary { Operator: IrOperator.And, Left: IrBuiltInCall { Function: BuiltInFunction.Min }, Right: IrScalarConstant { Bits: var mask } } && mask == ~(alignment - 1);
                return (IrRisks.Views, isRight);
            case BuiltInFunction.ExtractBits or BuiltInFunction.InsertBits:
                (IrValue offset, IrValue count) = (operands[^2], operands[^1]);
                bool isShort = count is IrBuiltInCall { Function: BuiltInFunction.Min, Operands: [_, IrBinary { Operator: IrOperator.Subtract, Left: IrScalarConstant { Bits: 32 }, Right: var before }] }
                    && before == offset;
                return (IrRisks.BitRanges, FindMost(offset) <= 32 && (isShort || (ulong)FindMost(offset) + FindMost(count) <= 32));
            case BuiltInFunction.TextureDimensions:
                return (IrRisks.MipLevels, operands.Count == 1 || IsInTexture(operands[1], BuiltInFunction.TextureNumLevels, operands[0]));
            case BuiltInFunction.TextureLoad:
                return Look(operands, operands[0].Type);
            case BuiltInFunction.TextureStore:
                return (IrRisks.Texels, around?.Then.Instructions is [IrBuiltInCall { Function: BuiltInFunction.TextureStore }]);
            default:
                return (IrRisks.None, true);
        }
    }

    private (IrRisks Risk, bool IsGuarded) Look(IReadOnlyList<IrValue> load, IrType texture)
    {
        bool hasLayers = texture is IrTextureType { Dimension: TextureDimension.D2Array } or IrStorageTextureType { Dimension: TextureDimension.D2Array };
        IrValue? level = texture is IrTextureType { IsMultisampled: false } ? load[^1] : null;
        if (level is not null && (_module.Risks & IrRisks.MipLevels) == 0 && !IsInTexture(level, BuiltInFunction.TextureNumLevels, load[0]))
            return (IrRisks.MipLevels, false);

        // The size has to be that of the level from which the texel comes.
        bool isFirst = level is null || FindMost(level) == 0;
        bool isInside = FindMost(load[1]) == 0 || (load[1] is IrBuiltInCall { Function: BuiltInFunction.Min, Operands: [_, IrBinary { Operator: IrOperator.Subtract, Left: IrBuiltInCall size }] }
            && size.Function == BuiltInFunction.TextureDimensions && size.Operands[0] == load[0] && (isFirst ? size.Operands.Count == 1 : size.Operands.ElementAtOrDefault(1) == level));
        bool hasLayer = !hasLayers || IsInTexture(load[2], BuiltInFunction.TextureNumLayers, load[0]);
        bool hasSample = texture is not IrTextureType { IsMultisampled: true } || IsInTexture(load[^1], BuiltInFunction.TextureNumSamples, load[0]);
        return (IrRisks.Texels, isInside && hasLayer && hasSample);
    }

    private bool IsInTexture(IrValue number, BuiltInFunction count, IrValue texture) => FindMost(number) == 0 || IsLimited(number, count, texture);

    /// <summary>Whether a number is smaller than what a function finds out.</summary>
    private static bool IsLimited(IrValue number, BuiltInFunction count, IrValue of) => number is IrBuiltInCall
    {
        Function: BuiltInFunction.Min,
        Operands: [_, IrBinary { Operator: IrOperator.Subtract, Left: IrBuiltInCall { Operands: [var counted, ..] } most, Right: IrScalarConstant { Bits: 1 } }],
    } && most.Function == count && counted == of;

    private static bool IsWhole(IrValue value) => value.Type.Scalar is ShaderScalar.I32 or ShaderScalar.U32;

    private static bool IsAll(IrValue value, Func<long, bool> condition) => value is IrConstant constant && constant.GetNumbers().All(number => condition(number.Whole));

    /// <summary>The largest number that a value can have, or one of its components. If that is not known, it is the largest one that there is.</summary>
    private uint FindMost(IrValue value) => value switch
    {
        _ when _most.TryGetValue(value, out uint known) => known,
        IrConstant constant => constant.GetNumbers().Max(number => number.Bits),
        IrBuiltInCall { Function: BuiltInFunction.Min, Operands: [var first, var second] } => Math.Min(FindMost(first), FindMost(second)),
        IrBinary { Operator: IrOperator.And } and => Math.Min(FindMost(and.Left), FindMost(and.Right)),
        IrBinary { Operator: IrOperator.Remainder, Right: IrScalarConstant { Bits: var divisor } } => divisor - 1,
        IrBinary { Operator: IrOperator.Divide, Left: var left, Right: IrScalarConstant { Bits: var divisor } } => FindMost(left) / divisor,
        _ => uint.MaxValue,
    };
}
