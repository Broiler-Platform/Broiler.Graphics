using System;
using System.Globalization;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Constants;

/// <summary>A number or a truth value.</summary>
/// <remarks>
/// The signs of C# calculate here as the specification asks for it: a result is rounded to the type of its operands, and it is null if this type cannot hold it.
/// So a formula can be written down as it is there, and if one of its steps fails, all of it does.
/// </remarks>
internal sealed class ScalarConstant : Constant
{
    private ScalarConstant(Scalars kind, long integer, double number)
        : base(ScalarType.Get(kind))
    {
        Kind = kind;
        Integer = integer;
        Number = number;
    }

    /// <summary>Exactly one of the scalar types.</summary>
    public Scalars Kind { get; }

    /// <summary>The value of a whole number. A truth value has 0 or 1 here, and any other number has 0.</summary>
    public long Integer { get; }

    /// <summary>The value of a number that can have a point. Its type can hold it.</summary>
    public double Number { get; }

    public bool IsTrue => Integer != 0;

    public bool IsNegative => Integer < 0 || Number < 0;

    public override Constant GetPart(int index) => throw new InvalidOperationException("A scalar has no parts.");

    public static ScalarConstant MakeZero(Scalars kind) => new(kind, 0, 0);

    public static ScalarConstant From(bool value) => new(Scalars.Bool, value ? 1 : 0, 0);

    /// <summary>Makes a whole number.</summary>
    /// <returns>It, or null if the type cannot hold it.</returns>
    public static ScalarConstant? From(Scalars kind, Int128 value)
    {
        (long least, long most) = GetRange(kind);
        return value >= least && value <= most ? new ScalarConstant(kind, (long)value, 0) : null;
    }

    /// <summary>Makes a number that can have a point, and rounds it.</summary>
    /// <returns>It, or null if it is not finite in this type.</returns>
    public static ScalarConstant? From(Scalars kind, double value)
    {
        // Rounding twice does no harm here. The specification lets an implementation round up or down, and only for values between two numbers of the type.
        double rounded = kind switch
        {
            Scalars.F32 => (float)value,
            Scalars.F16 => (double)(Half)value,
            _ => value,
        };
        return double.IsFinite(rounded) ? new ScalarConstant(kind, 0, rounded) : null;
    }

    /// <summary>Makes a whole number out of its lowest bits. Numbers without a type of their own are the exception: they have to fit.</summary>
    public static ScalarConstant? Wrap(Scalars kind, Int128 value) => From(kind, kind switch
    {
        Scalars.I32 => unchecked((int)value),
        Scalars.U32 => unchecked((uint)value),
        _ => value,
    });

    /// <summary>The same number in another type, or the nearest one that this has.</summary>
    /// <returns>It, or null if it is too large. If a number becomes a whole one, this cannot happen, because then it becomes the largest one.</returns>
    public ScalarConstant? Convert(Scalars target)
    {
        bool isWhole = (Kind & (Scalars.Integers | Scalars.Bool)) != 0;
        if (Kind == target)
            return this;
        if (target == Scalars.Bool)
            return From(Integer != 0 || Number != 0);
        if ((target & Scalars.Integers) != 0)
        {
            // Between i32 and u32, the bits stay the same.
            if (isWhole)
                return Kind == Scalars.AbstractInt ? From(target, (Int128)Integer) : Wrap(target, Integer);

            // The result is a number that the old type has as well. For f32, these are not so close together that the largest whole number is one.
            (long least, double most) = GetRange(target);
            return From(target, (Int128)Math.Clamp(Math.Truncate(Number), least, Kind == Scalars.F32 ? MathF.BitDecrement((float)most) : most));
        }

        double number = isWhole ? Integer : Number;
        double largest = target switch
        {
            Scalars.F32 => float.MaxValue,
            Scalars.F16 => (double)Half.MaxValue,
            _ => double.MaxValue,
        };
        return Math.Abs(number) <= largest ? From(target, number) : null;
    }

    /// <summary>Which of two numbers of the same type is the larger one: this is below, equal to or above zero, as in <see cref="IComparable"/>.</summary>
    public int CompareTo(ScalarConstant other) => Integer != other.Integer ? Integer.CompareTo(other.Integer) : Number.CompareTo(other.Number);

    /// <summary>A number of the same type.</summary>
    public ScalarConstant? With(double value) => (Kind & Scalars.Floats) != 0 ? From(Kind, value) : From(Kind, (Int128)value);

    public static ScalarConstant? operator +(ScalarConstant? left, ScalarConstant? right) => Calculate(left, right, (a, b) => a + b, (a, b) => a + b);

    public static ScalarConstant? operator -(ScalarConstant? left, ScalarConstant? right) => Calculate(left, right, (a, b) => a - b, (a, b) => a - b);

    public static ScalarConstant? operator *(ScalarConstant? left, ScalarConstant? right) => Calculate(left, right, (a, b) => a * b, (a, b) => a * b);

    /// <summary>Nothing can be divided by zero, and the smallest whole number cannot be divided by -1. The specification has the same rule for the remainder.</summary>
    public static ScalarConstant? operator /(ScalarConstant? left, ScalarConstant? right) =>
        CanDivide(left, right) ? Calculate(left, right, (a, b) => a / b, (a, b) => a / b) : null;

    public static ScalarConstant? operator %(ScalarConstant? left, ScalarConstant? right) =>
        CanDivide(left, right) ? Calculate(left, right, (a, b) => a % b, (a, b) => a % b) : null;

    /// <summary>The negative of a number. The smallest whole number has none, and stays as it is.</summary>
    public static ScalarConstant? operator -(ScalarConstant? value) => value switch
    {
        null => null,
        { Kind: Scalars.AbstractInt, Integer: long.MinValue } => value,
        _ => Calculate(value, value, (a, _) => -a, (a, _) => -a),
    };

    /// <summary>Shows the number as a module would write it, but without a letter for its type.</summary>
    public override string ToString() => Kind switch
    {
        Scalars.Bool => IsTrue ? "true" : "false",
        Scalars.AbstractInt or Scalars.I32 or Scalars.U32 => Integer.ToString(CultureInfo.InvariantCulture),

        // With only as many digits as 16 bits need, 65504 would be 65500.
        Scalars.F32 or Scalars.F16 => ((float)Number).ToString(CultureInfo.InvariantCulture).ToLowerInvariant(),
        _ => Number.ToString(CultureInfo.InvariantCulture).ToLowerInvariant(),
    };

    private static (long Least, long Most) GetRange(Scalars kind) => kind switch
    {
        Scalars.I32 => (int.MinValue, int.MaxValue),
        Scalars.U32 => (0, uint.MaxValue),
        Scalars.Bool => (0, 1),
        _ => (long.MinValue, long.MaxValue),
    };

    private static bool CanDivide(ScalarConstant? left, ScalarConstant? right) =>
        left is null || right is null || (left.Kind & Scalars.Integers) == 0
        || (right.Integer != 0 && (right.Integer != -1 || left.Integer != GetRange(left.Kind).Least));

    private static ScalarConstant? Calculate(ScalarConstant? left, ScalarConstant? right, Func<Int128, Int128, Int128> integers, Func<double, double, double> numbers)
    {
        if (left is null || right is null)
            return null;
        return (left.Kind & Scalars.Floats) != 0 ? From(left.Kind, numbers(left.Number, right.Number)) : Wrap(left.Kind, integers(left.Integer, right.Integer));
    }
}
