using System;
using System.Collections.Generic;
using System.Globalization;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Works out the numbers in <c>#if</c>, <c>#elif</c> and <c>#line</c>. The tokens have been through
/// macro replacement, and <c>defined</c> has been answered before that. Numbers have 32 bits and wrap.
/// </summary>
/// <param name="end">The end of the line, for messages about something that is missing.</param>
/// <param name="largest">The largest number that may be written.</param>
internal sealed class GlslConditionReader(IReadOnlyList<GlslToken> tokens, GlslToken end, uint largest, GlslLimits limits, GlslDiagnostics diagnostics)
{
    private int _index;
    private int _depth;

    /// <summary>Above zero while reading an operand that <c>&amp;&amp;</c> or <c>||</c> does not need. Such an
    /// operand has to be well formed, but its names and its divisions do not matter.</summary>
    private int _unused;

    public bool AtEnd => _index >= tokens.Count;

    /// <summary>The token to look at next, or the end of the line.</summary>
    public GlslToken Current => AtEnd ? end : tokens[_index];

    /// <summary>Reads one expression. Answers false, with a message, if there is none.</summary>
    public bool TryRead(out int value)
    {
        try
        {
            value = ReadBinary(1);
            return true;
        }
        catch (GlslStopException)
        {
            value = 0;
            return false;
        }
    }

    /// <summary>Strength of an operator that stands between two operands; zero for anything else.</summary>
    private static int PrecedenceOf(GlslTokenKind kind) => kind switch
    {
        GlslTokenKind.LogicalOr => 1,
        GlslTokenKind.LogicalAnd => 2,
        GlslTokenKind.Or => 3,
        GlslTokenKind.Xor => 4,
        GlslTokenKind.And => 5,
        GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo => 6,
        GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual => 7,
        GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight => 8,
        GlslTokenKind.Plus or GlslTokenKind.Minus => 9,
        GlslTokenKind.Star or GlslTokenKind.Slash or GlslTokenKind.Percent => 10,
        _ => 0,
    };

    private int ReadBinary(int weakest)
    {
        int left = ReadUnary();
        while (true)
        {
            GlslToken sign = Current;
            int precedence = PrecedenceOf(sign.Kind);
            if (precedence < weakest || precedence == 0)
                return left;

            _index++;
            bool isUnused = (sign.Kind == GlslTokenKind.LogicalAnd && left == 0) || (sign.Kind == GlslTokenKind.LogicalOr && left != 0);
            if (isUnused)
                _unused++;
            int right = ReadBinary(precedence + 1);
            if (isUnused)
                _unused--;
            left = Apply(sign, left, right);
        }
    }

    private int ReadUnary()
    {
        GlslToken token = Current;
        if (!limits.AllowsDepth(++_depth))
            throw Stop(token, "condition is nested too deeply");

        int value;
        _index++;
        switch (token.Kind)
        {
            case GlslTokenKind.Plus:
                value = ReadUnary();
                break;
            case GlslTokenKind.Minus:
                value = unchecked(-ReadUnary());
                break;
            case GlslTokenKind.Not:
                value = ReadUnary() == 0 ? 1 : 0;
                break;
            case GlslTokenKind.Tilde:
                value = ~ReadUnary();
                break;
            case GlslTokenKind.LeftParenthesis:
                value = ReadBinary(1);
                if (Current.Kind != GlslTokenKind.RightParenthesis)
                    throw Stop(Current, "expected ')' in condition");
                _index++;
                break;
            case GlslTokenKind.IntegerLiteral:
                value = ReadNumber(token);
                break;
            case GlslTokenKind.Identifier when _unused > 0:
                value = 0;
                break;
            case GlslTokenKind.Identifier:
                // In C++ an unknown name would count as zero. GLSL ES makes it an error.
                throw Stop(token, "name is not a macro, so it has no value here");
            default:
                throw Stop(token, "expected a number in condition");
        }

        _depth--;
        return value;
    }

    private int ReadNumber(GlslToken token)
    {
        if (!GlslNumbers.TryReadInteger(token.Text, out uint value) || value > largest)
            throw Stop(token, "number is too large");
        return unchecked((int)value);
    }

    private int Apply(GlslToken sign, int left, int right)
    {
        switch (sign.Kind)
        {
            case GlslTokenKind.LogicalOr: return left != 0 || right != 0 ? 1 : 0;
            case GlslTokenKind.LogicalAnd: return left != 0 && right != 0 ? 1 : 0;
            case GlslTokenKind.Or: return left | right;
            case GlslTokenKind.Xor: return left ^ right;
            case GlslTokenKind.And: return left & right;
            case GlslTokenKind.EqualTo: return left == right ? 1 : 0;
            case GlslTokenKind.NotEqualTo: return left != right ? 1 : 0;
            case GlslTokenKind.Less: return left < right ? 1 : 0;
            case GlslTokenKind.Greater: return left > right ? 1 : 0;
            case GlslTokenKind.LessOrEqual: return left <= right ? 1 : 0;
            case GlslTokenKind.GreaterOrEqual: return left >= right ? 1 : 0;
            case GlslTokenKind.Plus: return unchecked(left + right);
            case GlslTokenKind.Minus: return unchecked(left - right);
            case GlslTokenKind.Star: return unchecked(left * right);

            case GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight:
                if (right is < 0 or > 31)
                    return _unused > 0 ? 0 : throw Stop(sign, "shift by a number outside 0 to 31");
                // C++ leaves open what shifting a negative number to the right gives. Browsers fill
                // in zeros.
                return sign.Kind == GlslTokenKind.ShiftLeft ? left << right : (int)((uint)left >> right);

            default:
                if (right == 0)
                    return _unused > 0 ? 0 : throw Stop(sign, "division by zero");
                // The one quotient that does not fit wraps like everything else.
                if (right == -1)
                    return sign.Kind == GlslTokenKind.Slash ? unchecked(-left) : 0;
                return sign.Kind == GlslTokenKind.Slash ? left / right : left % right;
        }
    }

    private GlslStopException Stop(GlslToken token, string message)
    {
        diagnostics.Error(token.Position, token.Text, message);
        return new GlslStopException();
    }
}

/// <summary>Reads the numbers of GLSL ES.</summary>
internal static class GlslNumbers
{
    /// <summary>
    /// Reads a decimal, octal or hexadecimal number, with or without the suffix of an unsigned one.
    /// Answers false if it needs more than 32 bits.
    /// </summary>
    public static bool TryReadInteger(string text, out uint value)
    {
        ReadOnlySpan<char> digits = text.AsSpan().TrimEnd("uU");
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(digits[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        if (digits[0] != '0')
            return uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);

        ulong octal = 0;
        foreach (char digit in digits)
        {
            octal = (octal * 8) + (uint)(digit - '0');
            if (octal > uint.MaxValue)
            {
                value = 0;
                return false;
            }
        }

        value = (uint)octal;
        return true;
    }
}
