using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslParser
{
    /// <summary>One or more expressions with commas between them.</summary>
    private GlslExpression ParseExpression()
    {
        GlslExpression first = ParseAssignment();
        if (Current.Kind != GlslTokenKind.Comma)
            return first;

        GlslPosition position = Current.Position;
        var items = new List<GlslExpression> { first };
        while (TryTake(GlslTokenKind.Comma))
            items.Add(ParseAssignment());
        return new GlslSequenceExpression(position, items);
    }

    /// <summary>
    /// An assignment, or anything that binds stronger. The left side of an assignment can only be a
    /// unary expression, so in <c>a + b = c</c> the error is at the equals sign.
    /// </summary>
    private GlslExpression ParseAssignment()
    {
        Enter();
        GlslExpression result = ParseUnary();
        if (Current.IsAssignment)
        {
            GlslToken sign = Take();
            CheckSign(sign);
            result = Limited(new GlslBinaryExpression(sign.Position, sign.Kind, result, ParseAssignment()));
        }
        else
        {
            result = ParseConditional(result);
        }

        Leave();
        return result;
    }

    /// <summary>An expression without assignments and commas at its top, as an array size has to be.</summary>
    private GlslExpression ParseConditional()
    {
        Enter();
        GlslExpression result = ParseConditional(ParseUnary());
        Leave();
        return result;
    }

    /// <summary>Goes on after the unary expression <paramref name="first"/>.</summary>
    private GlslExpression ParseConditional(GlslExpression first)
    {
        GlslExpression condition = ParseBinary(first, 1);
        if (Current.Kind != GlslTokenKind.Question)
            return condition;

        GlslPosition position = Take().Position;
        GlslExpression whenTrue = ParseExpression();
        Expect(GlslTokenKind.Colon);
        GlslExpression whenFalse = ParseAssignment();
        return Limited(new GlslConditionalExpression(position, condition, whenTrue, whenFalse));
    }

    /// <summary>
    /// Reads operators that are at least as strong as <paramref name="weakest"/>, with
    /// <paramref name="left"/> as the first operand. Operators of the same strength go from left to right.
    /// </summary>
    private GlslExpression ParseBinary(GlslExpression left, int weakest)
    {
        while (true)
        {
            GlslToken sign = Current;
            int precedence = PrecedenceOf(sign.Kind);
            if (precedence == 0 || precedence < weakest)
                return left;

            Take();
            CheckSign(sign);
            GlslExpression right = ParseUnary();
            if (PrecedenceOf(Current.Kind) > precedence)
                right = ParseBinary(right, precedence + 1);
            left = Limited(new GlslBinaryExpression(sign.Position, sign.Kind, left, right));
        }
    }

    /// <summary>Strength of an operator between two operands (GLSL ES 1.00, 5.1); zero for anything else.</summary>
    private static int PrecedenceOf(GlslTokenKind kind) => kind switch
    {
        GlslTokenKind.LogicalOr => 1,
        GlslTokenKind.LogicalXor => 2,
        GlslTokenKind.LogicalAnd => 3,
        GlslTokenKind.Or => 4,
        GlslTokenKind.Xor => 5,
        GlslTokenKind.And => 6,
        GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo => 7,
        GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual => 8,
        GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight => 9,
        GlslTokenKind.Plus or GlslTokenKind.Minus => 10,
        GlslTokenKind.Star or GlslTokenKind.Slash or GlslTokenKind.Percent => 11,
        _ => 0,
    };

    /// <summary>The grammar of GLSL ES 1.00 lists these signs, but keeps them for later (5.1).</summary>
    private void CheckSign(GlslToken sign)
    {
        if (!IsEs300 && sign.Kind is GlslTokenKind.Percent or GlslTokenKind.RemainderAssign
            or GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftLeftAssign or GlslTokenKind.ShiftRight or GlslTokenKind.ShiftRightAssign
            or GlslTokenKind.And or GlslTokenKind.AndAssign or GlslTokenKind.Or or GlslTokenKind.OrAssign
            or GlslTokenKind.Xor or GlslTokenKind.XorAssign or GlslTokenKind.Tilde)
        {
            _diagnostics.Error(sign.Position, sign.Text, "operator needs GLSL ES 3.00");
        }
    }

    private GlslExpression ParseUnary()
    {
        GlslToken sign = Current;
        if (sign.Kind is not (GlslTokenKind.Increment or GlslTokenKind.Decrement
            or GlslTokenKind.Plus or GlslTokenKind.Minus or GlslTokenKind.Not or GlslTokenKind.Tilde))
        {
            return ParsePostfix();
        }

        Enter();
        Take();
        CheckSign(sign);
        GlslExpression result = Limited(new GlslUnaryExpression(sign.Position, sign.Kind, isPostfix: false, ParseUnary()));
        Leave();
        return result;
    }

    private GlslExpression ParsePostfix()
    {
        GlslExpression result = ParsePrimary();
        while (true)
        {
            GlslToken token = Current;
            switch (token.Kind)
            {
                case GlslTokenKind.LeftBracket:
                    Take();
                    if (IsEs300 && result is GlslNameExpression name && Current.Kind == GlslTokenKind.RightBracket)
                    {
                        // Nothing but the type of a new array can look like this.
                        Take();
                        result = ParseCall(name, new GlslArraySyntax(token.Position, null));
                        break;
                    }

                    GlslExpression index = ParseExpression();
                    Expect(GlslTokenKind.RightBracket);
                    result = IsEs300 && result is GlslNameExpression type && Current.Kind == GlslTokenKind.LeftParenthesis
                        ? ParseCall(type, new GlslArraySyntax(token.Position, index))
                        : Limited(new GlslIndexExpression(token.Position, result, index));
                    break;
                case GlslTokenKind.Dot:
                    Take();
                    GlslToken field = Expect(GlslTokenKind.Identifier);
                    result = IsEs300 && Current.Kind == GlslTokenKind.LeftParenthesis
                        ? ParseMethod(field, result)
                        : Limited(new GlslFieldExpression(field.Position, result, field.Text));
                    break;
                case GlslTokenKind.Increment:
                case GlslTokenKind.Decrement:
                    Take();
                    result = Limited(new GlslUnaryExpression(token.Position, token.Kind, isPostfix: true, result));
                    break;
                default:
                    return result;
            }
        }
    }

    private GlslExpression ParsePrimary()
    {
        GlslToken token = Current;
        switch (token.Kind)
        {
            case GlslTokenKind.IntegerLiteral:
            case GlslTokenKind.FloatLiteral:
            case GlslTokenKind.True:
            case GlslTokenKind.False:
                Take();
                return new GlslLiteral(token.Position, token.Kind, token.Text);

            case GlslTokenKind.LeftParenthesis:
                Take();
                GlslExpression inner = ParseExpression();
                Expect(GlslTokenKind.RightParenthesis);
                if (inner is GlslSequenceExpression sequence)
                    sequence.IsInParentheses = true;
                return inner;

            case GlslTokenKind.Identifier when NextKind != GlslTokenKind.LeftParenthesis:
                Take();
                return new GlslNameExpression(token.Position, token.Text);

            case GlslTokenKind.Identifier:
                Take();
                return ParseCall(token, null);

            case var _ when token.IsConstructor:
                Take();
                return ParseCall(token, IsEs300 ? ParseArray() : null);

            default:
                throw SyntaxError();
        }
    }

    private GlslCallExpression ParseCall(GlslNameExpression type, GlslArraySyntax array) =>
        ParseCall(new GlslToken(GlslTokenKind.Identifier, type.Name, type.Position), array);

    /// <param name="array">The brackets after the name of a type. Null if this makes no array.</param>
    private GlslCallExpression ParseCall(GlslToken name, GlslArraySyntax? array) =>
        Limited(new GlslCallExpression(name.Position, name.Kind, name.Text, array, ParseArguments()));

    /// <summary>GLSL ES 3.00 has one thing that is called like this, <c>a.length()</c> for the size of an array.</summary>
    private GlslLengthExpression ParseMethod(GlslToken name, GlslExpression operand)
    {
        if (name.Text != "length")
            _diagnostics.Error(name.Position, name.Text, "there is no such method; the only one is length() of an array");
        if (ParseArguments().Count > 0)
            _diagnostics.Error(name.Position, name.Text, "the method takes no values");
        return Limited(new GlslLengthExpression(name.Position, operand));
    }

    /// <summary>Reads the arguments of a call. <c>f(void)</c> is the same as <c>f()</c>.</summary>
    private List<GlslExpression> ParseArguments()
    {
        Expect(GlslTokenKind.LeftParenthesis);
        var arguments = new List<GlslExpression>();
        if (Current.Kind == GlslTokenKind.Void)
        {
            Take();
        }
        else if (Current.Kind != GlslTokenKind.RightParenthesis)
        {
            do
                arguments.Add(ParseAssignment());
            while (TryTake(GlslTokenKind.Comma));
        }

        Expect(GlslTokenKind.RightParenthesis);
        return arguments;
    }

    /// <summary>
    /// Refuses a tree that is too deep. A long sum nests to the left without any recursion here, but
    /// whatever walks the tree later goes down all of it.
    /// </summary>
    private T Limited<T>(T expression) where T : GlslExpression
    {
        if (expression.Depth > _limits.Nesting)
            throw Stop(expression.Position, "", "expression is too complex");
        return expression;
    }
}
