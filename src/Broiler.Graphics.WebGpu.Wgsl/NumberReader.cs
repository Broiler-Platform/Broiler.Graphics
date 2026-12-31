using System;
using System.Globalization;
using System.Numerics;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Reads numbers, in every form that they can have.</summary>
internal static class NumberReader
{
    /// <summary>A type of floating point numbers.</summary>
    /// <param name="Precision">How many bits of a number count.</param>
    /// <param name="LowestBit">The exponent of the lowest bit that a number can have.</param>
    private readonly record struct FloatType(string Name, double Largest, int Precision, int LowestBit);

    private static readonly FloatType F16 = new("f16", (double)Half.MaxValue, 11, -24);
    private static readonly FloatType F32 = new("f32", float.MaxValue, 24, -149);
    private static readonly FloatType AbstractFloat = new("AbstractFloat", double.MaxValue, 53, -1074);

    /// <summary>Reads the number that begins there, which is a digit, or a point and a digit.</summary>
    /// <param name="problem">What is wrong with it, or null. Then the value is 0.</param>
    public static Token Read(ReadOnlySpan<char> source, int start, out string? problem)
    {
        ReadOnlySpan<char> text = source[start..];
        bool isHexadecimal = text is ['0', 'x' or 'X', ..];
        int significandStart = isHexadecimal ? 2 : 0;
        int length = significandStart + CountDigits(text[significandStart..], isHexadecimal);
        bool isFloat = text[length..].StartsWith('.');
        if (isFloat)
            length += 1 + CountDigits(text[(length + 1)..], isHexadecimal);
        ReadOnlySpan<char> significand = text[significandStart..length], exponent = [];

        string? mistake = significand is [] or ['.'] ? "it has no digits" : null;
        bool hasExponent = mistake is null && (isHexadecimal ? text[length..] is ['p' or 'P', ..] : text[length..] is ['e' or 'E', ..]);
        if (hasExponent)
        {
            int exponentStart = ++length;
            if (text[length..] is ['+' or '-', ..])
                length++;
            int digits = CountDigits(text[length..], isHexadecimal: false);
            length += digits;
            exponent = text[exponentStart..length];
            isFloat = true;
            if (digits == 0)
                mistake = "its exponent has no digits";
        }

        // In a hexadecimal number without an exponent, an f is a digit. So a suffix needs one there.
        ReadOnlySpan<char> number = text[..length];
        TokenKind kind = text[length..] switch
        {
            ['i', ..] when !isFloat => TokenKind.I32Literal,
            ['u', ..] when !isFloat => TokenKind.U32Literal,
            ['f', ..] when !isHexadecimal || hasExponent => TokenKind.F32Literal,
            ['h', ..] when !isHexadecimal || hasExponent => TokenKind.F16Literal,
            _ => isFloat ? TokenKind.AbstractFloatLiteral : TokenKind.AbstractIntLiteral,
        };
        if (kind is not (TokenKind.AbstractFloatLiteral or TokenKind.AbstractIntLiteral))
            length++;

        if (!isHexadecimal && !isFloat && significand is ['0', _, ..])
            mistake = "a whole number does not begin with 0";

        // Nowhere in the language, a word or a number can follow a number. So whatever is there was meant to belong to it.
        int rest = NameCharacters.MeasureRest(text[length..]);
        if (mistake is null && rest > 0)
            mistake = $"it would be one without {Quote(text.Slice(length, rest))}";
        length += rest;

        long bits = 0;
        string? fault = mistake is not null ? $"is no number: {mistake}" : kind switch
        {
            TokenKind.I32Literal => ReadInteger(significand, isHexadecimal, "i32", int.MaxValue, out bits),
            TokenKind.U32Literal => ReadInteger(significand, isHexadecimal, "u32", uint.MaxValue, out bits),
            TokenKind.AbstractIntLiteral => ReadInteger(significand, isHexadecimal, "AbstractInt", long.MaxValue, out bits),
            _ when isHexadecimal => ReadHexadecimalFloat(kind, significand, exponent, out bits),
            _ => ReadDecimalFloat(kind, number, out bits),
        };
        problem = fault is null ? null : $"{Quote(text[..length])} {fault}.";
        return new Token(kind, start, length, fault is null ? bits : 0);
    }

    /// <summary>Shows a part of a module in a message, or the beginning of it if it is long.</summary>
    private static string Quote(ReadOnlySpan<char> text) => text.Length <= 40 ? $"'{text}'" : $"'{text[..40]}…'";

    private static int CountDigits(ReadOnlySpan<char> text, bool isHexadecimal)
    {
        int count = 0;
        while (count < text.Length && (isHexadecimal ? char.IsAsciiHexDigit(text[count]) : char.IsAsciiDigit(text[count])))
            count++;
        return count;
    }

    private static int ToDigit(char character) => char.IsAsciiDigit(character) ? character - '0' : (character | 0x20) - 'a' + 10;

    /// <returns>Why the type cannot have this number, or null. The same goes for the others below.</returns>
    private static string? ReadInteger(ReadOnlySpan<char> digits, bool isHexadecimal, string type, long largest, out long value)
    {
        value = 0;
        int radix = isHexadecimal ? 16 : 10;
        foreach (char character in digits)
        {
            int digit = ToDigit(character);
            if (value > (largest - digit) / radix)
                return TooLarge(type, largest);
            value = value * radix + digit;
        }

        return null;
    }

    /// <param name="number">The number without its suffix. Any number of digits and any exponent are fine.</param>
    private static string? ReadDecimalFloat(TokenKind kind, ReadOnlySpan<char> number, out long bits) =>
        Round(double.Parse(number, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture), kind, out bits);

    private static string? ReadHexadecimalFloat(TokenKind kind, ReadOnlySpan<char> significand, ReadOnlySpan<char> exponent, out long bits)
    {
        // The number is the digits, as an integer, times 2 to the power of this. No number can have so many digits that they make up for the largest exponent
        // here. Beyond it, one is like the other.
        long power = 0;
        foreach (char character in exponent.TrimStart("+-"))
            power = Math.Min(power * 10 + ToDigit(character), 1L << 40);
        if (exponent.StartsWith('-'))
            power = -power;

        // 16 digits count, from the first one that is not 0. The specification lets a compiler take all others for 0.
        ulong digits = 0;
        int count = 0;
        bool isBehindPoint = false;
        foreach (char character in significand)
        {
            if (character == '.')
            {
                isBehindPoint = true;
            }
            else if (count == 16)
            {
                if (!isBehindPoint)
                    power += 4;
            }
            else
            {
                digits = digits << 4 | (uint)ToDigit(character);
                if (digits != 0)
                    count++;
                if (isBehindPoint)
                    power -= 4;
            }
        }

        // Beyond these powers, every number is 0 or infinite.
        string? fault = Round(Math.ScaleB((double)digits, (int)Math.Clamp(power, -2000, 2000)), kind, out bits);
        if (fault is not null || kind == TokenKind.AbstractFloatLiteral || digits == 0)
            return fault;

        // With a suffix, there must be no need to round it.
        FloatType type = GetFloatType(kind);
        int zeros = BitOperations.TrailingZeroCount(digits), length = 64 - BitOperations.LeadingZeroCount(digits) - zeros;
        return length > type.Precision || power + zeros < type.LowestBit
            ? $"has to fit into {type.Name} exactly, as a hexadecimal number with a suffix, and it does not"
            : null;
    }

    /// <summary>Rounds a number to its type. It has been rounded to 64 bits before, which the specification allows.</summary>
    private static string? Round(double value, TokenKind kind, out long bits)
    {
        bits = BitConverter.DoubleToInt64Bits(kind switch
        {
            TokenKind.F16Literal => (double)(Half)value,
            TokenKind.F32Literal => (float)value,
            _ => value,
        });

        // By the letter of the specification, 3.4028234663852886e38 is too large for f32, where the largest number is 3.40282346638528859…e38. But JavaScript
        // writes the largest one like that, and so does the conformance suite, for which it is right. With 64 bits, both are the same.
        FloatType type = GetFloatType(kind);
        return value > type.Largest ? TooLarge(type.Name, type.Largest) : null;
    }

    private static FloatType GetFloatType(TokenKind kind) => kind switch
    {
        TokenKind.F16Literal => F16,
        TokenKind.F32Literal => F32,
        _ => AbstractFloat,
    };

    private static string TooLarge(string type, IFormattable largest) =>
        $"is too large for {type}, where the largest number is {largest.ToString(null, CultureInfo.InvariantCulture)}";
}
