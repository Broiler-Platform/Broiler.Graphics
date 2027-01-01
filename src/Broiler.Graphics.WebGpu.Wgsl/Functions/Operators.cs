using System;
using Broiler.Graphics.WebGpu.Wgsl.Types;
using static Broiler.Graphics.WebGpu.Wgsl.Functions.Pattern;

namespace Broiler.Graphics.WebGpu.Wgsl.Functions;

/// <summary>What the signs between and in front of values do. They have versions just like functions.</summary>
internal static class Operators
{
    private static readonly Overload[] Arithmetic =
    [
        new([Scalars.Numbers], [T1, T1], T1),
        new([Scalars.Numbers], [Vec(N, T1), Vec(N, T1)], Vec(N, T1)),
        new([Scalars.Numbers], [Vec(N, T1), T1], Vec(N, T1)),
        new([Scalars.Numbers], [T1, Vec(N, T1)], Vec(N, T1)),
    ];

    private static readonly Signature[]
        Sum = Define([.. Arithmetic, new([Scalars.Floats], [Mat(C, R, T1), Mat(C, R, T1)], Mat(C, R, T1))]),
        Product = Define(
        [
            .. Arithmetic,
            new([Scalars.Floats], [Mat(C, R, T1), T1], Mat(C, R, T1)),
            new([Scalars.Floats], [T1, Mat(C, R, T1)], Mat(C, R, T1)),
            new([Scalars.Floats], [Mat(C, R, T1), Vec(C, T1)], Vec(R, T1)),
            new([Scalars.Floats], [Vec(R, T1), Mat(C, R, T1)], Vec(C, T1)),
            new([Scalars.Floats], [Mat(N, R, T1), Mat(C, N, T1)], Mat(C, R, T1)),
        ]),
        Quotient = Define(Arithmetic),
        Equality = DefineComparison(Scalars.All),
        Order = DefineComparison(Scalars.Numbers),
        AndOr = DefineBitwise(Scalars.Integers | Scalars.Bool),
        Xor = DefineBitwise(Scalars.Integers),
        Shift = Define([new([Scalars.Integers], [T1, U32], T1), new([Scalars.Integers], [Vec(N, T1), Vec(N, U32)], Vec(N, T1))]),
        Logical = Define([new([], [Bool, Bool], Bool)]),
        Negation = DefineUnary(Scalars.Numbers & ~Scalars.U32),
        Complement = DefineUnary(Scalars.Integers),
        Not = DefineUnary(Scalars.Bool);

    /// <summary>What a sign does between two values.</summary>
    public static Signature[] FindBinary(TokenKind sign) => sign switch
    {
        TokenKind.Plus or TokenKind.Minus => Sum,
        TokenKind.Star => Product,
        TokenKind.ForwardSlash or TokenKind.Modulo => Quotient,
        TokenKind.EqualEqual or TokenKind.NotEqual => Equality,
        TokenKind.LessThan or TokenKind.LessThanEqual or TokenKind.GreaterThan or TokenKind.GreaterThanEqual => Order,
        TokenKind.And or TokenKind.Or => AndOr,
        TokenKind.Xor => Xor,
        TokenKind.ShiftLeft or TokenKind.ShiftRight => Shift,
        TokenKind.AndAnd or TokenKind.OrOr => Logical,
        _ => throw new ArgumentOutOfRangeException(nameof(sign), sign, null),
    };

    /// <summary>What a sign does in front of a value. Those that make pointers, or follow them, are not here.</summary>
    public static Signature[] FindUnary(TokenKind sign) => sign switch
    {
        TokenKind.Minus => Negation,
        TokenKind.Tilde => Complement,
        TokenKind.Bang => Not,
        _ => throw new ArgumentOutOfRangeException(nameof(sign), sign, null),
    };

    private static Signature[] DefineComparison(Scalars types) =>
        Define([new([types], [T1, T1], Bool), new([types], [Vec(N, T1), Vec(N, T1)], Vec(N, Bool))]);

    private static Signature[] DefineBitwise(Scalars types) =>
        Define([new([types], [T1, T1], T1), new([types], [Vec(N, T1), Vec(N, T1)], Vec(N, T1))]);

    private static Signature[] DefineUnary(Scalars types) => Define([new([types], [T1], T1), new([types], [Vec(N, T1)], Vec(N, T1))]);

    private static Signature[] Define(Overload[] overloads) => [new(FunctionAttributes.Const, "", "", overloads)];
}
