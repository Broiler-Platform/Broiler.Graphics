using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

internal sealed partial class Parser
{
    /// <summary>How many expressions can be in each other because of brackets, or of signs in front of them. The specification has no limit, but browsers have this one.</summary>
    private const int MostNesting = 128;

    /// <summary>
    /// How many expressions can be in each other in any way. In <c>a + b + c</c>, for example, the first sum is in the second one, without any brackets. Whoever
    /// goes through the tree needs the limit, and Chrome has the same.
    /// </summary>
    private const int MostHeight = 512;

    // What an expression becomes that is not there. Nobody looks at it.
    private static readonly LiteralExpression Missing = new(default);

    private int _nesting;

    /// <summary>Reads everything that has a value or is a type.</summary>
    private Expression ReadExpression()
    {
        int start = Current.Start;
        Expression expression = ReadUnary();
        TokenKind sign = Kind;
        if (sign is TokenKind.And or TokenKind.Or or TokenKind.Xor)
        {
            // These take nothing without brackets but each other, and only the same ones.
            while (TryTake(sign))
                expression = new BinaryExpression(sign, expression, ReadUnary(), start, _end);
        }
        else
        {
            expression = ReadComparison(start, expression);
            sign = Kind;
            if (sign is TokenKind.AndAnd or TokenKind.OrOr)
            {
                while (TryTake(sign))
                    expression = new BinaryExpression(sign, expression, ReadComparison(Current.Start, ReadUnary()), start, _end);
            }
        }

        if (IsBetweenValues(Kind))
            Fail(Current.Start, Current.End, $"'{Vocabulary.GetText(Kind)}' cannot follow this expression without parentheses around it.");
        CheckHeight(expression);
        return expression;
    }

    /// <summary>Reads on where a comparison can be, or anything that binds closer. The first value of it has been read.</summary>
    private Expression ReadComparison(int start, Expression first)
    {
        Expression left = ReadSum(start, first);
        TokenKind sign = Kind;
        if (sign is not (TokenKind.LessThan or TokenKind.LessThanEqual or TokenKind.GreaterThan or TokenKind.GreaterThanEqual or TokenKind.EqualEqual or TokenKind.NotEqual))
            return left;
        Take();
        return new BinaryExpression(sign, left, ReadSum(Current.Start, ReadUnary()), start, _end);
    }

    /// <summary>Reads on where a sum or a shift can be.</summary>
    private Expression ReadSum(int start, Expression first)
    {
        TokenKind sign = Kind;
        if (sign is TokenKind.ShiftLeft or TokenKind.ShiftRight)
        {
            Take();
            return new BinaryExpression(sign, first, ReadUnary(), start, _end);
        }

        Expression left = ReadProduct(start, first);
        while (Kind is TokenKind.Plus or TokenKind.Minus or TokenKind.MinusMinus)
        {
            sign = TakeSign();
            left = new BinaryExpression(sign, left, ReadProduct(Current.Start, ReadUnary()), start, _end);
        }

        return left;
    }

    private Expression ReadProduct(int start, Expression left)
    {
        while (Kind is TokenKind.Star or TokenKind.ForwardSlash or TokenKind.Modulo)
        {
            TokenKind sign = Take().Kind;
            left = new BinaryExpression(sign, left, ReadUnary(), start, _end);
        }

        return left;
    }

    /// <summary>Reads a value with the signs in front of it. Every other expression is in one of these, so this is where the nesting is counted.</summary>
    private Expression ReadUnary()
    {
        if (_nesting == MostNesting)
        {
            Fail(Current.Start, Current.End, $"Too many expressions are in each other here. There can be {MostNesting}.");
            return Missing;
        }

        _nesting++;
        int start = Current.Start;
        Expression expression = Kind is TokenKind.Minus or TokenKind.MinusMinus or TokenKind.Bang or TokenKind.Tilde or TokenKind.Star or TokenKind.And or TokenKind.AndAnd
            ? new UnaryExpression(TakeSign(), ReadUnary(), start, _end)
            : ReadParts(start, ReadPrimary());
        _nesting--;
        return expression;
    }

    /// <summary>Reads what takes a part out of a value, behind it.</summary>
    private Expression ReadParts(int start, Expression value)
    {
        while (true)
        {
            if (TryTake(TokenKind.BracketLeft))
            {
                Expression index = ReadExpression();
                Expect(TokenKind.BracketRight);
                value = new IndexExpression(value, index, start, _end);
            }
            else if (TryTake(TokenKind.Period))
            {
                value = new MemberExpression(value, TakeName(), start);
            }
            else
            {
                return value;
            }
        }
    }

    private Expression ReadPrimary()
    {
        switch (Kind)
        {
            case TokenKind.Identifier:
                NameExpression name = ReadType();
                return TryTake(TokenKind.ParenLeft) ? new CallExpression(name, ReadList(TokenKind.ParenRight, ReadExpression), _end) : name;
            case >= TokenKind.AbstractIntLiteral and <= TokenKind.F16Literal or TokenKind.True or TokenKind.False:
                return new LiteralExpression(Take());
            case TokenKind.ParenLeft:
                Take();
                Expression value = ReadExpression();
                Expect(TokenKind.ParenRight);
                value.HasParentheses = true;
                return value;
            default:
                Miss("an expression");
                return Missing;
        }
    }

    /// <summary>Reads a name with its template list, if it has one. That is all that a type can be.</summary>
    private NameExpression ReadType()
    {
        Name name = TakeName();
        return new NameExpression(name, ReadTemplateList(), _end);
    }

    private Expression[] ReadTemplateList()
    {
        if (!TryTake(TokenKind.TemplateArgsStart))
            return [];
        if (Kind == TokenKind.TemplateArgsEnd)
            Miss("an expression");
        return ReadList(TokenKind.TemplateArgsEnd, ReadExpression);
    }

    /// <summary>
    /// Takes a sign between two values or in front of one. The specification takes the longest sign that fits in its place. There, <c>--</c> does not fit, and
    /// <c>&amp;&amp;</c> does not fit in front of a value. So these are two signs each, and this takes the first one.
    /// </summary>
    private TokenKind TakeSign()
    {
        Token sign = Current;
        if (sign.Kind is not (TokenKind.MinusMinus or TokenKind.AndAnd))
            return Take().Kind;
        TokenKind half = sign.Kind == TokenKind.MinusMinus ? TokenKind.Minus : TokenKind.And;
        _end = sign.Start + 1;
        _tokens[_index] = new Token(half, _end, 1);
        return half;
    }

    private static bool IsBetweenValues(TokenKind kind) => kind is TokenKind.Plus or TokenKind.Minus or TokenKind.MinusMinus or TokenKind.Star
        or TokenKind.ForwardSlash or TokenKind.Modulo or TokenKind.ShiftLeft or TokenKind.ShiftRight or TokenKind.LessThan or TokenKind.LessThanEqual
        or TokenKind.GreaterThan or TokenKind.GreaterThanEqual or TokenKind.EqualEqual or TokenKind.NotEqual or TokenKind.And or TokenKind.Or or TokenKind.Xor
        or TokenKind.AndAnd or TokenKind.OrOr;

    private void CheckHeight(Expression expression)
    {
        if (expression.Height > MostHeight)
            Fail(expression.Start, expression.End, $"This expression has too many parts that depend on each other. There can be {MostHeight}, one after the other.");
    }
}
