using System;

namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

/// <summary>Something that has a value, or else a type, because these are written in the same way. Brackets around it leave no trace.</summary>
/// <param name="height">How many expressions are in each other here, at the most, with this one.</param>
internal abstract class Expression(int start, int end, int height) : SyntaxNode(start, end)
{
    /// <summary>How many expressions are in each other here. Whoever goes through them with a method that calls itself needs so many calls.</summary>
    public int Height { get; } = height;

    protected static int FindHeight(Expression[] expressions)
    {
        int height = 0;
        foreach (Expression expression in expressions)
            height = Math.Max(height, expression.Height);
        return height;
    }
}

/// <summary>A number, <c>true</c> or <c>false</c>.</summary>
internal sealed class LiteralExpression(Token token) : Expression(token.Start, token.End, 1)
{
    public Token Token { get; } = token;
}

/// <summary>A name for something that is declared: a value, a function or a type. It can have a template list.</summary>
internal sealed class NameExpression(Name name, Expression[] templateArguments, int end) : Expression(name.Start, end, 1 + FindHeight(templateArguments))
{
    public Name Name { get; } = name;

    public Expression[] TemplateArguments { get; } = templateArguments;

    /// <summary>
    /// What the module declares with this name. The <see cref="NameResolver"/> finds it. It stays null for what WGSL declares itself, and for names that mean
    /// something only in their place, such as <c>position</c> in <c>@builtin(position)</c>.
    /// </summary>
    public Declaration? Declaration { get; set; }
}

/// <summary>A call of a function, or of a type that makes a value.</summary>
internal sealed class CallExpression(NameExpression callee, Expression[] arguments, int end)
    : Expression(callee.Start, end, 1 + Math.Max(callee.Height, FindHeight(arguments)))
{
    public NameExpression Callee { get; } = callee;

    public Expression[] Arguments { get; } = arguments;
}

/// <summary><c>-a</c>, <c>!a</c>, <c>~a</c>, <c>*a</c> or <c>&amp;a</c>.</summary>
internal sealed class UnaryExpression(TokenKind sign, Expression operand, int start, int end) : Expression(start, end, 1 + operand.Height)
{
    public TokenKind Sign { get; } = sign;

    public Expression Operand { get; } = operand;
}

/// <summary>Two values with a sign between them.</summary>
internal sealed class BinaryExpression(TokenKind sign, Expression left, Expression right, int start, int end)
    : Expression(start, end, 1 + Math.Max(left.Height, right.Height))
{
    public TokenKind Sign { get; } = sign;

    public Expression Left { get; } = left;

    public Expression Right { get; } = right;
}

/// <summary><c>a[i]</c></summary>
internal sealed class IndexExpression(Expression container, Expression index, int start, int end)
    : Expression(start, end, 1 + Math.Max(container.Height, index.Height))
{
    public Expression Container { get; } = container;

    public Expression Index { get; } = index;
}

/// <summary><c>a.b</c>, which is a member of a structure, or some components of a vector.</summary>
internal sealed class MemberExpression(Expression container, Name member, int start) : Expression(start, member.End, 1 + container.Height)
{
    public Expression Container { get; } = container;

    public Name Member { get; } = member;
}
