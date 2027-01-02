using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Ir;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

// What comes out of each instruction that only gives a value, and how values lie in memory.
internal sealed partial class IrMachine
{
    private readonly Evaluator _evaluator = new(new ProblemList(), Phase.Run);
    private readonly TypeMap _types = new();

    /// <summary>Reads a value of a type. Beyond the end, there are only zeros.</summary>
    internal static object Read(IrType type, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < type.Size)
            bytes = new byte[type.Size.Value];
        if (type is IrScalarType { Kind: var kind })
            return kind == ShaderScalar.F16 ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        var parts = new object[type.PartCount!.Value];
        for (uint i = 0; i < parts.Length; i++)
            parts[i] = Read(type.GetPart(i), bytes[FindOffset(type, i)..]);
        return parts;
    }

    internal static void Write(IrType type, object value, Span<byte> bytes)
    {
        if (bytes.Length < type.Size)
            return;
        switch (type)
        {
            case IrScalarType { Kind: ShaderScalar.F16 }:
                BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)(uint)value);
                break;
            case IrScalarType:
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)value);
                break;
            default:
                foreach ((int i, object part) in ((object[])value).Index())
                    Write(type.GetPart((uint)i), part, bytes[FindOffset(type, (uint)i)..]);
                break;
        }
    }

    private static int FindOffset(IrType type, uint index) => (int)(type switch
    {
        IrVectorType => index * type.GetPart(0).Size!.Value,
        IrMatrixType matrix => index * matrix.Stride,
        IrArrayType array => index * array.Stride,
        _ => ((IrStructType)type).Members[(int)index].Offset,
    });

    private object Evaluate(IrConstant constant)
    {
        if (constant is IrScalarConstant scalar)
            return scalar.Bits;
        if (!_constants.TryGetValue(constant, out object? value))
            _constants.Add(constant, value = constant is IrCompositeConstant composite ? composite.Parts.Select(Evaluate).ToArray() : Read(constant.Type, []));
        return value;
    }

    /// <summary>Finds what an instruction gives. This is null for one that gives nothing.</summary>
    private object Calculate(IrInstruction instruction, object[] operands)
    {
        IrType type = instruction.Type;
        switch (instruction)
        {
            case IrUnary { Operator: var sign, Operand.Type.Scalar: { } kind }:
                return Map(operands[0], bits => sign switch
                {
                    IrOperator.Negate => GetBits(kind, -GetNumber(kind, bits)),
                    IrOperator.Not => 1 - bits,
                    _ => ~bits,
                });
            case IrBinary { Left.Type: IrMatrixType or IrVectorType, Right.Type: IrMatrixType or IrVectorType, Operator: IrOperator.Multiply } binary when binary.Left.Type is IrMatrixType || binary.Right.Type is IrMatrixType:
                return MultiplyMatrices(binary, operands[0], operands[1]);
            case IrBinary { Left.Type.Scalar: { } kind } binary:
                return Apply(binary.Operator, kind, operands[0], operands[1]);
            case IrConvert { Operand.Type.Scalar: { } from }:
                return Map(operands[0], bits => Convert(from, type.Scalar!.Value, bits));
            case IrBitcast { Operand.Type: var from }:
                var memory = new byte[from.Size!.Value];
                Write(from, operands[0], memory);
                return Read(type, memory);
            case IrConstruct:
                return operands;
            case IrExtract { Index: var index }:
                return ((object[])operands[0])[index];
            case IrSwizzle { Components: var components }:
                return components.Select(component => ((object[])operands[0])[component]).ToArray();
            case IrAccess access:
                return PointTo(GetPointer(access.Pointer.Type), (Memory<byte>)operands[0], (uint)operands[1]);
            case IrLoad:
                return operands[0] is Memory<byte> bytes ? Read(type, bytes.Span) : operands[0];
            default:
                return Call((IrBuiltInCall)instruction, operands);
        }
    }

    private Memory<byte> PointTo(IrPointerType pointer, Memory<byte> memory, uint index)
    {
        // The number of elements can depend on the buffer. There is always one.
        IrType type = pointer.Target;
        uint count = type.PartCount ?? Math.Max((uint)(memory.Length / ((IrArrayType)type).Stride), 1);
        IrRisks risk = pointer.Space is not (AddressSpace.Uniform or AddressSpace.Storage) ? IrRisks.Indices : type.PartCount is null ? IrRisks.OpenArrays : IrRisks.BufferIndices;
        Watch(risk, index < count, $"The index {index} is for one of {count} parts.");
        index = Math.Min(index, count - 1);
        return type.GetPart(index).Size is { } size ? memory.Slice(FindOffset(type, index), (int)size) : memory[FindOffset(type, index)..];
    }

    private static object Map(object value, Func<uint, uint> function) => value is object[] parts ? Array.ConvertAll(parts, part => Map(part, function)) : function((uint)value);

    /// <summary>Joins each scalar of a value with the one of another that belongs to it. A single one goes with all of them.</summary>
    private object Apply(IrOperator sign, ShaderScalar kind, object left, object right) => (left, right) switch
    {
        (object[] first, object[] second) => first.Zip(second, (a, b) => Apply(sign, kind, a, b)).ToArray(),
        (object[] first, _) => Array.ConvertAll(first, part => Apply(sign, kind, part, right)),
        _ => Calculate(sign, kind, (uint)left, (uint)right),
    };

    private uint Calculate(IrOperator sign, ShaderScalar kind, uint left, uint right)
    {
        double a = GetNumber(kind, left), b = GetNumber(kind, right);
        if (sign >= IrOperator.Equal)
        {
            return sign switch
            {
                IrOperator.Equal => a == b,
                IrOperator.NotEqual => a != b,
                IrOperator.Less => a < b,
                IrOperator.LessOrEqual => a <= b,
                IrOperator.Greater => a > b,
                _ => a >= b,
            } ? 1u : 0;
        }

        if (kind is ShaderScalar.F32 or ShaderScalar.F16)
        {
            return GetBits(kind, sign switch
            {
                IrOperator.Add => a + b,
                IrOperator.Subtract => a - b,
                IrOperator.Multiply => a * b,
                IrOperator.Divide => a / b,
                _ => a % b,
            });
        }

        (long first, long second) = ((long)a, (long)b);
        if (sign is IrOperator.Divide or IrOperator.Remainder)
            Watch(IrRisks.Divisions, second != 0 && (first, second) != (int.MinValue, -1), $"{first} is divided by {second}.");
        else if (sign is IrOperator.ShiftLeft or IrOperator.ShiftRight)
            Watch(IrRisks.Shifts, right < 32, $"A number is shifted by {right} bits.");
        int distance = (int)(right % 32);
        return (uint)(sign switch
        {
            IrOperator.Add => first + second,
            IrOperator.Subtract => first - second,
            IrOperator.Multiply => first * second,
            IrOperator.Divide => second == 0 ? first : first / second,
            IrOperator.Remainder => second == 0 ? 0 : first % second,
            IrOperator.And => first & second,
            IrOperator.Or => first | second,
            IrOperator.Xor => first ^ second,
            IrOperator.ShiftLeft => first << distance,
            _ => first >> distance,
        });
    }

    private object MultiplyMatrices(IrBinary binary, object left, object right)
    {
        ShaderScalar kind = binary.Type.Scalar!.Value;
        object[][] columns = binary.Left.Type is IrMatrixType ? [.. ((object[])left).Cast<object[]>()] : [.. ((object[])left).Select(part => new[] { part })];
        return (binary.Left.Type, binary.Right.Type) switch
        {
            // Each component of the result is a row of the left side times a column of the right one.
            (IrVectorType, _) => ((object[])right).Select(column => MultiplyColumn((object[])column)[0]).ToArray(),
            (_, IrVectorType) => MultiplyColumn((object[])right),
            _ => ((object[])right).Select(column => MultiplyColumn((object[])column)).ToArray(),
        };

        object[] MultiplyColumn(object[] column) => [.. Enumerable.Range(0, columns[0].Length).Select(row => columns
            .Select((part, i) => Calculate(IrOperator.Multiply, kind, (uint)part[row], (uint)column[i])).Aggregate((sum, product) => Calculate(IrOperator.Add, kind, sum, product))).Cast<object>()];
    }

    private static double GetNumber(ShaderScalar kind, uint bits) => kind switch
    {
        ShaderScalar.F32 => BitConverter.UInt32BitsToSingle(bits),
        ShaderScalar.F16 => (double)BitConverter.UInt16BitsToHalf((ushort)bits),
        ShaderScalar.I32 => (int)bits,
        _ => bits,
    };

    /// <summary>Rounds a number to one that the type has. Of a whole number, only the lowest bits stay.</summary>
    private static uint GetBits(ShaderScalar kind, double number) => kind switch
    {
        ShaderScalar.F32 => BitConverter.SingleToUInt32Bits((float)number),
        ShaderScalar.F16 => BitConverter.HalfToUInt16Bits((Half)number),
        _ => (uint)(long)number,
    };

    /// <summary>Converts a number. If it is too large for a whole one, it becomes the one next to it that the other type has as well.</summary>
    private uint Convert(ShaderScalar from, ShaderScalar to, uint bits)
    {
        double number = GetNumber(from, bits);
        if (to is ShaderScalar.I32 or ShaderScalar.U32 && from is ShaderScalar.F32 or ShaderScalar.F16)
        {
            (double least, double most) = to == ShaderScalar.I32 ? (int.MinValue, 2147483520) : (0.0, 4294967040);
            if (from == ShaderScalar.F16)
                (least, most) = (Math.Max(least, -65504), 65504);
            double whole = Math.Truncate(number);
            Watch(IrRisks.Conversions, whole >= least && whole <= most, $"{number} becomes a whole number.");
            number = double.IsNaN(number) ? 0 : Math.Clamp(whole, least, most);
        }

        return GetBits(to, number);
    }

    private object Call(IrBuiltInCall call, object[] operands)
    {
        IrType[] types = [.. call.Operands.Select(operand => operand.Type)];
        switch (call.Function)
        {
            case BuiltInFunction.Select:
                return Choose(operands[0], operands[1], operands[2]);
            case BuiltInFunction.ArrayLength:
                return (uint)(((Memory<byte>)operands[0]).Length / ((IrArrayType)GetPointer(types[0]).Target).Stride);
            case BuiltInFunction.BufferLength:
                return (uint)((Memory<byte>)operands[0]).Length;
            case BuiltInFunction.BufferView or BuiltInFunction.BufferArrayView:
                return View(GetPointer(call.Type).Target, (Memory<byte>)operands[0], (uint)operands[1], operands.Length > 2 ? (uint)operands[2] : null);
            case BuiltInFunction.ExtractBits or BuiltInFunction.InsertBits:
                // While a shader runs, no offset and no count is too large. They only end with the last bit.
                uint offset = Math.Min((uint)operands[^2], 32), count = Math.Min((uint)operands[^1], 32 - offset);
                Watch(IrRisks.BitRanges, offset == (uint)operands[^2] && count == (uint)operands[^1], $"A shader asks for {operands[^1]} bits from bit {operands[^2]} on.");
                (operands[^2], operands[^1]) = (offset, count);
                break;
            case BuiltInFunction.Clamp when types[0].Scalar is ShaderScalar.F32 or ShaderScalar.F16:
                // The guards in front of conversions count on this: what is no number at all becomes one of the limits.
                ShaderScalar type = types[0].Scalar!.Value;
                return Join(Join(operands[0], operands[1], (value, least) => GetNumber(type, value) >= GetNumber(type, least) ? value : least), operands[2],
                    (value, most) => GetNumber(type, value) <= GetNumber(type, most) ? value : most);
            case BuiltInFunction.FaceForward:
                // Of the product, only the sign counts. It has one even if it is too large for a number.
                ShaderScalar kind = types[0].Scalar!.Value;
                double product = ((object[])operands[1]).Zip((object[])operands[2], (a, b) => GetNumber(kind, (uint)a) * GetNumber(kind, (uint)b)).Sum();
                return product < 0 ? operands[0] : Map(operands[0], bits => GetBits(kind, -GetNumber(kind, bits)));
            case >= BuiltInFunction.AtomicLoad and <= BuiltInFunction.AtomicStoreMax:
                return CallAtomic(call, (Memory<byte>)operands[0], operands);
        }

        string name = IrWriter.GetName(call.Function);
        if (operands is [MachineTexture texture, ..])
            return CallTexture(call, texture, operands);
        if (name.StartsWith("texture", StringComparison.Ordinal) || name.StartsWith("dpd", StringComparison.Ordinal) || name.StartsWith("fwidth", StringComparison.Ordinal)
            || name.StartsWith("subgroup", StringComparison.Ordinal) || name.StartsWith("quad", StringComparison.Ordinal))
            return CallOther?.Invoke(call, operands) ?? throw new NotSupportedException($"This machine cannot call '{name}'.");

        return CallFunction(call.Function, call.Type, types, operands);

        static object Join(object first, object second, Func<uint, uint, uint> function) =>
            first is object[] parts ? parts.Zip((object[])second, (a, b) => Join(a, b, function)).ToArray() : function((uint)first, (uint)second);

        static object Choose(object no, object yes, object condition) => condition is object[] conditions
            ? conditions.Select((part, i) => Choose(((object[])no)[i], ((object[])yes)[i], part)).ToArray()
            : (uint)condition != 0 ? yes : no;
    }

    /// <summary>Looks at a part of a buffer as a type. There is always room for one element, if the type ends with an array.</summary>
    /// <param name="start">Where the view should begin.</param>
    /// <param name="length">How many bytes it should have. Without this, it has all that come behind its beginning.</param>
    private Memory<byte> View(IrType type, Memory<byte> buffer, uint start, uint? length)
    {
        uint first = type is IrStructType { Members: [.., { Offset: var offset }] } && type.Size is null ? offset : 0;
        uint stride = type is IrArrayType array ? array.Stride : type is IrStructType { Members: [.., { Type: IrArrayType last }] } ? last.Stride : 0;
        uint least = type.Size ?? first + stride, all = (uint)buffer.Length;
        uint size = Math.Max(Math.Min(length ?? least, all), least), end = length is null ? least : first + (size - first) / stride * stride;
        uint place = Math.Min(start, all - end) / type.Alignment * type.Alignment;
        Watch(IrRisks.Views, place == start && end == (length ?? end), $"A view of '{type}' begins at {start} and has {length ?? least} bytes, and the buffer has {all}.");
        return length is null ? buffer[(int)place..] : buffer.Slice((int)place, (int)end);
    }

    /// <summary>Calls a function of mathematics, or one for the bits of numbers. The compiler calculates it.</summary>
    /// <param name="types">Those of the operands.</param>
    private object CallFunction(BuiltInFunction function, IrType type, IrType[] types, object[] operands)
    {
        // Most of them calculate each component for itself. If one of these has no result, the others still have theirs.
        bool isWhole = function is BuiltInFunction.Cross or BuiltInFunction.Normalize or BuiltInFunction.Reflect or BuiltInFunction.Refract;
        if (!isWhole && type is IrVectorType { Count: var count } && Array.Exists(types, operand => operand.PartCount == count))
        {
            IrType[] parts = Array.ConvertAll(types, operand => operand is IrVectorType ? operand.GetPart(0) : operand);
            return Enumerable.Range(0, count)
                .Select(i => CallFunction(function, type.GetPart(0), parts, Array.ConvertAll(operands, operand => operand is object[] vector ? vector[i] : operand))).ToArray();
        }

        // Where a result is not finite, a GPU can give anything. This machine gives something that is no number.
        Constant[] arguments = [.. operands.Zip(types, (operand, type) => MakeConstant(type, operand)).OfType<Constant>()];
        WgslType result = type is IrStructType ? new ResultType(function == BuiltInFunction.Frexp ? ResultKind.Frexp : ResultKind.Modf, _types.Find(types[0])) : _types.Find(type);
        return arguments.Length == operands.Length && _evaluator.Call(IrWriter.GetName(function), result, arguments) is { } value
            ? GetValue(value)
            : Map(Read(type, []), _ => type.Scalar switch
            {
                ShaderScalar.F32 => BitConverter.SingleToUInt32Bits(float.NaN),
                ShaderScalar.F16 => BitConverter.HalfToUInt16Bits(Half.NaN),
                _ => 0,
            });
    }

    private object CallAtomic(IrBuiltInCall call, Memory<byte> memory, object[] operands)
    {
        IrType content = ((IrAtomicType)GetPointer(call.Operands[0].Type).Target).Content;
        object old = Read(content, memory.Span);
        bool isSigned = content == IrScalarType.I32, isExchanged = true;
        object next = call.Function switch
        {
            BuiltInFunction.AtomicLoad => old,
            BuiltInFunction.AtomicStore or BuiltInFunction.AtomicExchange => operands[1],
            BuiltInFunction.AtomicCompareExchangeWeak => (isExchanged = Equals(old, operands[1])) ? operands[2] : old,
            BuiltInFunction.AtomicMax or BuiltInFunction.AtomicStoreMax => Compare(old, operands[1]) < 0 ? operands[1] : old,
            BuiltInFunction.AtomicMin or BuiltInFunction.AtomicStoreMin => Compare(old, operands[1]) > 0 ? operands[1] : old,
            var function => Calculate(function switch
            {
                BuiltInFunction.AtomicAdd => IrOperator.Add,
                BuiltInFunction.AtomicSub => IrOperator.Subtract,
                BuiltInFunction.AtomicAnd => IrOperator.And,
                BuiltInFunction.AtomicOr => IrOperator.Or,
                _ => IrOperator.Xor,
            }, ShaderScalar.U32, (uint)old, (uint)operands[1]),
        };
        Write(content, next, memory.Span);
        return call.Function == BuiltInFunction.AtomicCompareExchangeWeak ? new[] { old, isExchanged ? 1u : 0 } : old;

        // With 64 bits, the second component has the upper ones.
        int Compare(object left, object right) => left is object[] first && right is object[] second
            ? ((ulong)(uint)first[1] << 32 | (uint)first[0]).CompareTo((ulong)(uint)second[1] << 32 | (uint)second[0])
            : isSigned ? ((int)(uint)left).CompareTo((int)(uint)right) : ((uint)left).CompareTo((uint)right);
    }

    /// <summary>Makes a constant of a value, so that the compiler can calculate with it.</summary>
    /// <returns>It, or null if one of its numbers is not finite.</returns>
    private Constant? MakeConstant(IrType type, object value)
    {
        if (value is uint bits)
        {
            ShaderScalar kind = type.Scalar!.Value;
            return kind is ShaderScalar.F32 or ShaderScalar.F16 ? ScalarConstant.From(_types.Find(type).Scalar, GetNumber(kind, bits)) : ScalarConstant.From(_types.Find(type).Scalar, (Int128)GetNumber(kind, bits));
        }

        Constant?[] parts = [.. ((object[])value).Select((part, i) => MakeConstant(type.GetPart((uint)i), part))];
        return parts.Contains(null) ? null : new CompositeConstant(_types.Find(type), parts!);
    }

    private static object GetValue(Constant constant) => constant is ScalarConstant scalar
        ? GetBits(TypeMap.Get(scalar.Kind), (scalar.Kind & Scalars.Floats) != 0 ? scalar.Number : scalar.Integer)
        : Enumerable.Range(0, (int)constant.Type.PartCount!.Value).Select(i => GetValue(constant.GetPart(i))).ToArray();
}
