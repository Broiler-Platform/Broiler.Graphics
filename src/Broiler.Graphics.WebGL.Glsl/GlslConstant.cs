using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// A value that is known while the shader is read. Its components stand one after the other, those of
/// a matrix column by column and those of a structure field by field.
/// </summary>
/// <param name="bits">One entry per component: a whole number, the bits of a floating point number, or
/// 0 or 1 for a truth value.</param>
internal sealed class GlslConstant(GlslType type, int[] bits)
{
    public GlslType Type { get; } = type;

    public int Count => bits.Length;

    public ReadOnlySpan<int> Bits => bits;

    public static GlslConstant From(float value) => new(GlslType.Float, [GlslArithmetic.BitsOf(value)]);

    public static GlslConstant From(int value) => new(GlslType.Int, [value]);

    public static GlslConstant From(uint value) => new(GlslType.UInt, [unchecked((int)value)]);

    public static GlslConstant From(bool value) => new(GlslType.Bool, [value ? 1 : 0]);

    public float Float(int index) => BitConverter.Int32BitsToSingle(bits[index]);

    public int Int(int index) => bits[index];

    public uint UInt(int index) => unchecked((uint)bits[index]);

    public bool Bool(int index) => bits[index] != 0;

    /// <summary>Some of the components, as a value of another type.</summary>
    public GlslConstant Part(GlslType type, int offset) => new(type, bits.AsSpan(offset, (int)type.Size).ToArray());
}

/// <summary>
/// Calculates with known values. Floating point numbers have 32 bits, and whole numbers wrap around.
/// Where the language leaves a result open, this gives the same as browsers, because the size of an
/// array can depend on it.
/// </summary>
internal static class GlslArithmetic
{
    /// <summary>
    /// The bits of a number. Processors have different ones for what is not a number, so this takes the same everywhere.
    /// </summary>
    public static int BitsOf(float value) => float.IsNaN(value) ? 0x7FC00000 : BitConverter.SingleToInt32Bits(value);

    /// <summary>Makes a scalar, a vector or a matrix out of the components of others (GLSL ES 1.00, 5.4).</summary>
    public static GlslConstant Construct(GlslType type, IReadOnlyList<GlslConstant> parts)
    {
        var bits = new int[(int)type.Size];
        GlslConstant first = parts[0];
        if (parts.Count == 1 && first.Count == 1)
        {
            // One number fills a vector, but only the diagonal of a matrix.
            int value = Convert(first, 0, type.Basic);
            if (!type.IsMatrix)
                bits.AsSpan().Fill(value);
            for (int i = 0; type.IsMatrix && i < Math.Min(type.Columns, type.Rows); i++)
                bits[(i * type.Rows) + i] = value;
            return new GlslConstant(type, bits);
        }

        if (type.IsMatrix && first.Type.IsMatrix)
        {
            // What the other matrix does not have comes from the identity matrix.
            for (int column = 0; column < type.Columns; column++)
            {
                for (int row = 0; row < type.Rows; row++)
                {
                    float value = column < first.Type.Columns && row < first.Type.Rows
                        ? first.Float((column * first.Type.Rows) + row)
                        : column == row ? 1 : 0;
                    bits[(column * type.Rows) + row] = BitsOf(value);
                }
            }

            return new GlslConstant(type, bits);
        }

        int filled = 0;
        foreach (GlslConstant part in parts)
        {
            for (int i = 0; i < part.Count && filled < bits.Length; i++)
                bits[filled++] = Convert(part, i, type.Basic);
        }

        return new GlslConstant(type, bits);
    }

    /// <summary>Puts the fields of a structure or the elements of an array together.</summary>
    public static GlslConstant Combine(GlslType type, IReadOnlyList<GlslConstant> parts)
    {
        var bits = new int[(int)type.Size];
        int filled = 0;
        foreach (GlslConstant part in parts)
        {
            part.Bits.CopyTo(bits.AsSpan(filled));
            filled += part.Count;
        }

        return new GlslConstant(type, bits);
    }

    /// <summary>Applies <c>+</c>, <c>-</c>, <c>!</c> or <c>~</c> to a value that fits.</summary>
    public static GlslConstant Apply(GlslTokenKind sign, GlslConstant operand)
    {
        if (sign == GlslTokenKind.Plus)
            return operand;
        var bits = new int[operand.Count];
        for (int i = 0; i < bits.Length; i++)
        {
            bits[i] = sign switch
            {
                GlslTokenKind.Not => 1 - operand.Int(i),
                GlslTokenKind.Tilde => ~operand.Int(i),
                _ when operand.Type.Basic == GlslBasicType.Float => BitsOf(-operand.Float(i)),
                _ => unchecked(-operand.Int(i)),
            };
        }

        return new GlslConstant(operand.Type, bits);
    }

    /// <summary>Applies a sign to two values. <paramref name="type"/> is the type of the result.</summary>
    public static GlslConstant Apply(GlslTokenKind sign, GlslType type, GlslConstant left, GlslConstant right)
    {
        switch (sign)
        {
            case GlslTokenKind.LogicalAnd: return GlslConstant.From(left.Bool(0) && right.Bool(0));
            case GlslTokenKind.LogicalOr: return GlslConstant.From(left.Bool(0) || right.Bool(0));
            case GlslTokenKind.LogicalXor: return GlslConstant.From(left.Bool(0) != right.Bool(0));
            case GlslTokenKind.EqualTo: return GlslConstant.From(AreEqual(left, right));
            case GlslTokenKind.NotEqualTo: return GlslConstant.From(!AreEqual(left, right));
            case GlslTokenKind.Less: return GlslConstant.From(IsLess(left, right, 0));
            case GlslTokenKind.Greater: return GlslConstant.From(IsLess(right, left, 0));
            case GlslTokenKind.LessOrEqual: return GlslConstant.From(!IsLess(right, left, 0));
            case GlslTokenKind.GreaterOrEqual: return GlslConstant.From(!IsLess(left, right, 0));
            case GlslTokenKind.Star when left.Type.IsMatrix && !right.Type.IsScalar: return MultiplyFromLeft(type, left, right);
            case GlslTokenKind.Star when right.Type.IsMatrix && !left.Type.IsScalar: return MultiplyRow(type, left, right);
        }

        // The rest works on each component by itself, and a scalar goes with every component.
        var bits = new int[(int)type.Size];
        for (int i = 0; i < bits.Length; i++)
        {
            int l = left.Count == 1 ? 0 : i;
            int r = right.Count == 1 ? 0 : i;
            bits[i] = type.Basic switch
            {
                GlslBasicType.Float => BitsOf(Calculate(sign, left.Float(l), right.Float(r))),
                GlslBasicType.UInt => unchecked((int)Calculate(sign, left.UInt(l), right.UInt(r))),
                _ => Calculate(sign, left.Int(l), right.Int(r)),
            };
        }

        return new GlslConstant(type, bits);
    }

    /// <summary>Whether two values of the same type are equal in every component.</summary>
    public static bool AreEqual(GlslConstant left, GlslConstant right)
    {
        int offset = 0;
        return AreEqual(left.Type, left, right, ref offset);
    }

    /// <summary>Whether a component of <paramref name="left"/> is less than the same one of <paramref name="right"/>.</summary>
    public static bool IsLess(GlslConstant left, GlslConstant right, int index) => left.Type.Basic switch
    {
        GlslBasicType.Float => left.Float(index) < right.Float(index),
        GlslBasicType.UInt => left.UInt(index) < right.UInt(index),
        _ => left.Int(index) < right.Int(index),
    };

    /// <summary>Not simply the same bits, because 0 and -0 are equal and what is not a number equals nothing.</summary>
    public static bool IsEqual(GlslConstant left, GlslConstant right, int index, GlslBasicType basic) => basic == GlslBasicType.Float
        ? left.Float(index) == right.Float(index)
        : left.Int(index) == right.Int(index);

    private static bool AreEqual(GlslType type, GlslConstant left, GlslConstant right, ref int offset)
    {
        for (int element = 0; element < Math.Max(type.ArraySize, 1); element++)
        {
            if (type.Structure is { } structure)
            {
                foreach (GlslField field in structure.Fields)
                {
                    if (!AreEqual(field.Type, left, right, ref offset))
                        return false;
                }
            }
            else
            {
                for (int i = 0; i < type.Columns * type.Rows; i++)
                {
                    if (!IsEqual(left, right, offset++, type.Basic))
                        return false;
                }
            }
        }

        return true;
    }

    /// <summary>A matrix times a column vector or another matrix, which is as many columns side by side.</summary>
    private static GlslConstant MultiplyFromLeft(GlslType type, GlslConstant matrix, GlslConstant right)
    {
        int rows = matrix.Type.Rows;
        int inner = matrix.Type.Columns;
        var bits = new int[(int)type.Size];
        for (int i = 0; i < bits.Length; i++)
        {
            (int column, int row) = Math.DivRem(i, rows);
            float sum = 0;
            for (int k = 0; k < inner; k++)
                sum += matrix.Float((k * rows) + row) * right.Float((column * inner) + k);
            bits[i] = BitsOf(sum);
        }

        return new GlslConstant(type, bits);
    }

    /// <summary>A row vector times a matrix.</summary>
    private static GlslConstant MultiplyRow(GlslType type, GlslConstant row, GlslConstant matrix)
    {
        var bits = new int[(int)type.Size];
        for (int column = 0; column < bits.Length; column++)
        {
            float sum = 0;
            for (int k = 0; k < row.Count; k++)
                sum += row.Float(k) * matrix.Float((column * row.Count) + k);
            bits[column] = BitsOf(sum);
        }

        return new GlslConstant(type, bits);
    }

    private static float Calculate(GlslTokenKind sign, float left, float right) => sign switch
    {
        GlslTokenKind.Plus => left + right,
        GlslTokenKind.Minus => left - right,
        GlslTokenKind.Star => left * right,
        _ => left / right,
    };

    private static int Calculate(GlslTokenKind sign, int left, int right) => sign switch
    {
        GlslTokenKind.Plus => unchecked(left + right),
        GlslTokenKind.Minus => unchecked(left - right),
        GlslTokenKind.Star => unchecked(left * right),
        GlslTokenKind.And => left & right,
        GlslTokenKind.Or => left | right,
        GlslTokenKind.Xor => left ^ right,

        // A shift by less than zero or more than 31 has no result, and what is left over from a division has none for
        // numbers below zero.
        GlslTokenKind.ShiftLeft => IsShift(right) ? left << right : 0,
        GlslTokenKind.ShiftRight => IsShift(right) ? left >> right : 0,
        GlslTokenKind.Percent => right == 0 ? int.MaxValue : left < 0 || right < 0 ? 0 : left % right,

        // Division by zero has no result either, and one other quotient is too large by one.
        _ when right == 0 || (left == int.MinValue && right == -1) => int.MaxValue,
        _ => left / right,
    };

    private static uint Calculate(GlslTokenKind sign, uint left, uint right) => sign switch
    {
        GlslTokenKind.ShiftRight => IsShift(unchecked((int)right)) ? left >> (int)right : 0,
        GlslTokenKind.Percent => right == 0 ? uint.MaxValue : left % right,
        GlslTokenKind.Slash => right == 0 ? uint.MaxValue : left / right,
        _ => unchecked((uint)Calculate(sign, (int)left, (int)right)),
    };

    private static bool IsShift(int bits) => bits is >= 0 and <= 31;

    /// <summary>A component as another basic type.</summary>
    private static int Convert(GlslConstant value, int index, GlslBasicType basic)
    {
        GlslBasicType from = value.Type.Basic;
        if (from == basic)
            return value.Int(index);
        return basic switch
        {
            GlslBasicType.Float => BitsOf(from == GlslBasicType.UInt ? value.UInt(index) : value.Int(index)),
            GlslBasicType.Int => from == GlslBasicType.Float ? Truncate(value.Float(index)) : value.Int(index),
            GlslBasicType.UInt => from == GlslBasicType.Float ? TruncateToUInt(value.Float(index)) : value.Int(index),
            _ => (from == GlslBasicType.Float ? value.Float(index) != 0 : value.Int(index) != 0) ? 1 : 0,
        };
    }

    /// <summary>
    /// Cuts off the fraction. Numbers that are too large all give the same negative number, as in
    /// browsers. C# would give the largest possible one, and an array of that size.
    /// </summary>
    private static int Truncate(float value) => value is >= int.MinValue and < -(float)int.MinValue ? (int)value : int.MinValue;

    /// <summary>
    /// The same for a number without a sign. What is below zero keeps its bits, and of what is too large the lower 32 bits stay.
    /// </summary>
    private static int TruncateToUInt(float value) => value < 0 ? Truncate(value) : value < long.MaxValue ? unchecked((int)(long)value) : 0;

    // ---- matrices ----------------------------------------------------------------------------------

    public static float Determinant(GlslConstant matrix)
    {
        int size = matrix.Type.Rows;
        if (size == 2)
            return (matrix.Float(0) * matrix.Float(3)) - (matrix.Float(2) * matrix.Float(1));
        float sum = 0;
        for (int column = 0; column < size; column++)
            sum += matrix.Float(column * size) * Cofactor(matrix, column, 0);
        return sum;
    }

    /// <summary>A matrix without an inverse gives zeros, as in browsers.</summary>
    public static GlslConstant Inverse(GlslConstant matrix)
    {
        int size = matrix.Type.Rows;
        float determinant = Determinant(matrix);
        var bits = new int[size * size];
        for (int i = 0; i < bits.Length; i++)
        {
            (int column, int row) = Math.DivRem(i, size);
            bits[i] = BitsOf(determinant == 0 ? 0 : Cofactor(matrix, row, column) / determinant);
        }

        return new GlslConstant(matrix.Type, bits);
    }

    /// <summary>The determinant of what is left without one column and one row, with the sign that belongs to the place.</summary>
    private static float Cofactor(GlslConstant matrix, int column, int row)
    {
        int size = matrix.Type.Rows;
        float sign = (column + row) % 2 == 0 ? 1 : -1;
        if (size == 2)
            return sign * matrix.Float(((1 - column) * 2) + (1 - row));
        var bits = new int[(size - 1) * (size - 1)];
        int filled = 0;
        for (int i = 0; i < matrix.Count; i++)
        {
            if (i / size != column && i % size != row)
                bits[filled++] = matrix.Int(i);
        }

        return sign * Determinant(new GlslConstant(GlslType.Matrix(size - 1, size - 1), bits));
    }
}
