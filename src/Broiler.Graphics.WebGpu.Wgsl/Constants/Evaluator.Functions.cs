using System;
using System.Linq;
using System.Numerics;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Constants;

// The built-in functions. Where the specification gives a formula for the accuracy of one, this is calculated here step by step, and each step has to fit into
// the type. So the same arguments are wrong here as in browsers.
internal sealed partial class Evaluator
{
    /// <summary>Calls a built-in function.</summary>
    /// <param name="type">The type of the result.</param>
    /// <returns>The result, or null if there is none that fits into its type.</returns>
    private Constant? Call(string name, WgslType type, Constant[] arguments)
    {
        ScalarConstant[] x = GetScalars(arguments[0]), y = arguments.Length > 1 ? GetScalars(arguments[1]) : [];
        switch (name)
        {
            case "all":
                return ScalarConstant.From(x.All(component => component.IsTrue));
            case "any":
                return ScalarConstant.From(x.Any(component => component.IsTrue));
            case "bitcast":
                return Reinterpret(type, x);
            case "cross":
                return Build(type, i => x[(i + 1) % 3] * y[(i + 2) % 3] - x[(i + 2) % 3] * y[(i + 1) % 3]);
            case "determinant":
                return FindDeterminant([.. x.Chunk(((MatrixType)arguments[0].Type).Rows)]);
            case "distance":
                return FindLength([.. x.Zip(y, (a, b) => a - b)]);
            case "dot":
                return Multiply(x, y);
            case "dot4I8Packed" or "dot4U8Packed":
                bool isSigned = name == "dot4I8Packed";
                return ScalarConstant.From(type.Scalar, (Int128)Cut(x[0], 4, isSigned).Zip(Cut(y[0], 4, isSigned), (a, b) => a * b).Sum());
            case "faceForward":
                return Multiply(GetScalars(arguments[2]), y) is { } cosine ? Build(type, i => cosine.IsNegative ? x[i] : -x[i]) : null;
            case "frexp":
                return new CompositeConstant(type,
                [
                    Calculate(type.GetPart(0), arguments, operands => operands[0].With(Split(operands[0].Number).Fraction))!,
                    Calculate(type.GetPart(1), arguments, operands => ScalarConstant.From(type.GetPart(1).Scalar, (Int128)Split(operands[0].Number).Exponent))!,
                ]);
            case "length":
                return FindLength(x);
            case "modf":
                return new CompositeConstant(type,
                [
                    Calculate(type.GetPart(0), arguments, operands => operands[0].With(operands[0].Number - Math.Truncate(operands[0].Number)))!,
                    Calculate(type.GetPart(1), arguments, operands => operands[0].With(Math.Truncate(operands[0].Number)))!,
                ]);
            case "normalize":
                ScalarConstant? length = FindLength(x);
                return Build(type, i => x[i] / length);
            case "reflect":
                ScalarConstant? product = x[0].With(2) * Multiply(x, y);
                return Build(type, i => x[i] - product * y[i]);
            case "refract":
                return Refract(type, x, y, (ScalarConstant)arguments[2]);
            case "transpose":
                int rows = ((MatrixType)type).Rows, columns = ((MatrixType)type).Columns;
                return Build(type, i => x[i % rows * columns + i / rows]);
            case ['p', 'a', 'c', 'k', ..]:
                return Pack(name, x);
            case ['u', 'n', 'p', 'a', 'c', 'k', ..]:
                return Unpack(name, type, x[0]);
            default:
                return Calculate(type, arguments, operands => Calculate(name, operands));
        }
    }

    /// <summary>Calls a function that works on each component for itself.</summary>
    /// <param name="operands">This component of each argument.</param>
    private static ScalarConstant? Calculate(string name, ScalarConstant[] operands)
    {
        ScalarConstant x = operands[0], y = operands.Length > 1 ? operands[1] : x, z = operands.Length > 2 ? operands[2] : x;
        uint bits = GetBits(x);
        double number = x.Number;
        switch (name)
        {
            case "abs":
                return (x.Kind & Scalars.Floats) != 0 ? x.With(Math.Abs(number)) : x.IsNegative ? -x : x;
            case "clamp":
                ScalarConstant larger = x.CompareTo(y) < 0 ? y : x;
                return z.CompareTo(larger) < 0 ? z : larger;
            case "countLeadingZeros":
                return ScalarConstant.Wrap(x.Kind, BitOperations.LeadingZeroCount(bits));
            case "countOneBits":
                return ScalarConstant.Wrap(x.Kind, BitOperations.PopCount(bits));
            case "countTrailingZeros":
                return ScalarConstant.Wrap(x.Kind, BitOperations.TrailingZeroCount(bits));
            case "extractBits":
                return ScalarConstant.Wrap(x.Kind, TakeBits(bits, (int)y.Integer, (int)z.Integer, x.Kind == Scalars.I32));
            case "firstLeadingBit":
                // Of a negative number, this is the first bit that is 0. If there is none, the result is -1.
                return ScalarConstant.Wrap(x.Kind, Bits - 1 - BitOperations.LeadingZeroCount(x.IsNegative ? ~bits : bits));
            case "firstTrailingBit":
                return ScalarConstant.Wrap(x.Kind, bits == 0 ? -1 : BitOperations.TrailingZeroCount(bits));
            case "fma":
                return x * y + z;
            case "fract":
                return x - x.With(Math.Floor(number));
            case "insertBits":
                int offset = (int)z.Integer, count = (int)operands[3].Integer;
                uint mask = (uint)((1ul << count) - 1 << offset);
                return ScalarConstant.Wrap(x.Kind, bits & ~mask | GetBits(y) << offset & mask);
            case "ldexp":
                return x.With(Math.ScaleB(number, (int)Math.Max(y.Integer, -5000)));
            case "max":
                return x.CompareTo(y) < 0 ? y : x;
            case "min":
                return y.CompareTo(x) < 0 ? y : x;
            case "mix":
                return x * (x.With(1) - z) + y * z;
            case "quantizeToF16":
                return x.Convert(Scalars.F16)?.Convert(Scalars.F32);
            case "reverseBits":
                return ScalarConstant.Wrap(x.Kind, Enumerable.Range(0, Bits).Aggregate(0u, (result, i) => result << 1 | (bits >> i & 1)));
            case "select":
                return z.IsTrue ? y : x;
            case "sign":
                return x.With(Math.Sign(x.CompareTo(ScalarConstant.MakeZero(x.Kind))));
            case "smoothstep":
                ScalarConstant? t = (z - x) / (y - x) is { Number: var position } ? x.With(Math.Clamp(position, 0, 1)) : null;
                return t * t * (x.With(3) - x.With(2) * t);
            default:
                return x.With(Calculate(name, number, y.Number));
        }
    }

    /// <summary>Calls a function of mathematics. Where it is not defined, the result is no number, or infinite.</summary>
    private static double Calculate(string name, double x, double y) => name switch
    {
        "acos" => Math.Acos(x),
        "acosh" => Math.Acosh(x),
        "asin" => Math.Asin(x),
        "asinh" => Math.Asinh(x),
        "atan" => Math.Atan(x),
        "atan2" => Math.Atan2(x, y),
        "atanh" => Math.Atanh(x),
        "ceil" => Math.Ceiling(x),
        "cos" => Math.Cos(x),
        "cosh" => Math.Cosh(x),
        "degrees" => x * (180 / Math.PI),
        "exp" => Math.Exp(x),
        "exp2" => Math.Pow(2, x),
        "floor" => Math.Floor(x),
        "inverseSqrt" => 1 / Math.Sqrt(x),
        "log" => Math.Log(x),
        "log2" => Math.Log2(x),

        // The formula of the specification is exp2(y * log2(x)). It has no result for a negative x, and for 0 only if y is positive.
        "pow" => x < 0 || (x == 0 && y <= 0) ? double.NaN : Math.Pow(x, y),
        "radians" => x * (Math.PI / 180),
        "round" => Math.Round(x, MidpointRounding.ToEven),
        "saturate" => Math.Clamp(x, 0, 1),
        "sin" => Math.Sin(x),
        "sinh" => Math.Sinh(x),
        "sqrt" => Math.Sqrt(x),
        "step" => x <= y ? 1 : 0,
        "tan" => Math.Tan(x),
        "tanh" => Math.Tanh(x),
        "trunc" => Math.Truncate(x),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    /// <summary>The sum of the products of the components of two vectors.</summary>
    private static ScalarConstant? Multiply(ScalarConstant?[] left, ScalarConstant?[] right) => Multiply(left, 0, 1, right, 0, left.Length);

    /// <summary>The same for a row and a column of two matrices, whose scalars are numbered column by column.</summary>
    /// <param name="start">The first number of the row.</param>
    /// <param name="step">How far it is to the next one.</param>
    /// <param name="first">The first number of the column.</param>
    private static ScalarConstant? Multiply(ScalarConstant?[] left, int start, int step, ScalarConstant?[] right, int first, int count)
    {
        ScalarConstant? sum = left[start] * right[first];
        for (int i = 1; i < count; i++)
            sum += left[start + i * step] * right[first + i];
        return sum;
    }

    /// <summary>Multiplies two matrices, or a matrix and a vector. Each component of the result is a row of the left side times a column of the right one.</summary>
    private static Constant? MultiplyMatrices(WgslType type, Constant left, Constant right)
    {
        // A vector on the left is a single row, and one on the right is a single column.
        ScalarConstant[] x = GetScalars(left), y = GetScalars(right);
        int rows = left.Type is MatrixType matrix ? matrix.Rows : 1, length = x.Length / rows;
        return Build(type, i => Multiply(x, i % rows, rows, y, i / rows * length, length));
    }

    private static ScalarConstant? FindLength(ScalarConstant?[] vector)
    {
        if (vector is [var scalar])
            return scalar?.With(Math.Abs(scalar.Number));
        return Multiply(vector, vector) is { Number: var square } sum ? sum.With(Math.Sqrt(square)) : null;
    }

    /// <summary>Finds a determinant by going down the first column. Each number there counts as often as the determinant of what is not in its row or column.</summary>
    private static ScalarConstant? FindDeterminant(ScalarConstant[][] columns)
    {
        if (columns is [[var only]])
            return only;
        ScalarConstant? sum = null;
        for (int row = 0; row < columns.Length; row++)
        {
            ScalarConstant? part = columns[0][row] * FindDeterminant([.. columns[1..].Select(column => column.Where((_, i) => i != row).ToArray())]);
            sum = row == 0 ? part : row % 2 == 0 ? sum + part : sum - part;
        }

        return sum;
    }

    private static Constant? Refract(WgslType type, ScalarConstant[] x, ScalarConstant[] y, ScalarConstant ratio)
    {
        ScalarConstant? one = ratio.With(1), cosine = Multiply(y, x), k = one - ratio * ratio * (one - cosine * cosine);
        if (k is null)
            return null;
        if (k.IsNegative)
            return Constant.MakeZero(type);
        ScalarConstant? factor = ratio * cosine + k.With(Math.Sqrt(k.Number));
        return Build(type, i => ratio * x[i] - factor * y[i]);
    }

    /// <summary>Splits a number into a fraction from 0.5 up to 1 and a power of two.</summary>
    private static (double Fraction, int Exponent) Split(double value)
    {
        if (value == 0)
            return (value, 0);
        int exponent = Math.ILogB(value) + 1;
        return (Math.ScaleB(value, -exponent), exponent);
    }

    private static uint GetBits(ScalarConstant value) => value.Kind switch
    {
        Scalars.F32 => BitConverter.SingleToUInt32Bits((float)value.Number),
        Scalars.F16 => BitConverter.HalfToUInt16Bits((Half)value.Number),
        _ => unchecked((uint)value.Integer),
    };

    private static ScalarConstant? FromBits(Scalars kind, uint bits) => kind switch
    {
        Scalars.F32 => ScalarConstant.From(kind, (double)BitConverter.UInt32BitsToSingle(bits)),
        Scalars.F16 => ScalarConstant.From(kind, (double)BitConverter.UInt16BitsToHalf((ushort)bits)),
        _ => ScalarConstant.Wrap(kind, bits),
    };

    /// <summary>Makes numbers of another type out of the same bits. The first number has the lowest ones.</summary>
    private Constant? Reinterpret(WgslType type, ScalarConstant[] numbers)
    {
        // A number without a type of its own only comes here if it has to become u32. Then it is not about bits.
        if (numbers[0].Kind == Scalars.AbstractInt)
            return Build(type, i => Convert(numbers[i], Scalars.U32));
        uint[] halves = [.. numbers.SelectMany(number => number.Kind == Scalars.F16 ? [GetBits(number)] : new[] { GetBits(number) & ushort.MaxValue, GetBits(number) >> 16 })];
        return Build(type, i => FromBits(type.Scalar, type.Scalar == Scalars.F16 ? halves[i] : halves[2 * i] | halves[2 * i + 1] << 16));
    }

    /// <summary>Takes out bits that are next to each other. That there are so many is known.</summary>
    /// <param name="isSigned">Whether the last one of them is the sign.</param>
    private static long TakeBits(uint bits, int offset, int count, bool isSigned)
    {
        if (count == 0)
            return 0;

        // First, they go to the upper end, and then to the lower one. If there is a sign, it comes along.
        uint upper = bits << (Bits - offset - count);
        return isSigned ? (int)upper >> (Bits - count) : upper >> (Bits - count);
    }

    /// <summary>Cuts 32 bits into whole numbers of the same size. The first one has the lowest bits.</summary>
    private static long[] Cut(ScalarConstant value, int count, bool isSigned) =>
        [.. Enumerable.Range(0, count).Select(i => TakeBits(GetBits(value), i * (Bits / count), Bits / count, isSigned))];

    /// <summary>Puts numbers into 32 bits. The name of the function says what each one becomes before.</summary>
    private static ScalarConstant? Pack(string name, ScalarConstant[] numbers)
    {
        int size = Bits / numbers.Length, most = (1 << size) - 1;
        uint result = 0;
        for (int i = 0; i < numbers.Length; i++)
        {
            ScalarConstant number = numbers[i];
            long part = name switch
            {
                "pack2x16float" => BitConverter.HalfToUInt16Bits((Half)number.Number),
                "pack4xI8" or "pack4xU8" => number.Integer,
                "pack4xI8Clamp" => Math.Clamp(number.Integer, sbyte.MinValue, sbyte.MaxValue),
                "pack4xU8Clamp" => Math.Min(number.Integer, byte.MaxValue),
                _ when name.EndsWith("snorm", StringComparison.Ordinal) => (long)Math.Floor(0.5 + (most >> 1) * Math.Clamp(number.Number, -1, 1)),
                _ => (long)Math.Floor(0.5 + most * Math.Clamp(number.Number, 0, 1)),
            };
            result |= (uint)(part & most) << (i * size);
        }

        return ScalarConstant.Wrap(Scalars.U32, result);
    }

    /// <summary>Takes numbers out of 32 bits. The name of the function says what each one becomes then.</summary>
    private static Constant? Unpack(string name, WgslType type, ScalarConstant value)
    {
        bool isSigned = name is "unpack4xI8" or "unpack4x8snorm" or "unpack2x16snorm";
        int count = (int)type.PartCount!.Value, most = (1 << (Bits / count)) - 1;
        long[] parts = Cut(value, count, isSigned);
        return Build(type, i => name switch
        {
            "unpack2x16float" => FromBits(Scalars.F16, (uint)parts[i])?.Convert(Scalars.F32),
            "unpack4xI8" or "unpack4xU8" => ScalarConstant.From(type.Scalar, (Int128)parts[i]),
            _ when isSigned => ScalarConstant.From(Scalars.F32, Math.Max((double)parts[i] / (most >> 1), -1)),
            _ => ScalarConstant.From(Scalars.F32, (double)parts[i] / most),
        });
    }
}
