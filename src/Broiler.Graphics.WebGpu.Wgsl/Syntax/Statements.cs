namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

/// <summary>A step in a function.</summary>
/// <param name="attributes">What stands in front of it. Only statements that have others in them can have attributes, and these only change how findings are reported.</param>
internal abstract class Statement(int start, int end, SyntaxAttribute[]? attributes = null) : SyntaxNode(start, end)
{
    public SyntaxAttribute[] Attributes { get; } = attributes ?? [];
}

/// <summary>Statements in braces. The body of a function is one as well.</summary>
internal sealed class BlockStatement(SyntaxAttribute[] attributes, Statement[] statements, int start, int end) : Statement(start, end, attributes)
{
    public Statement[] Statements { get; } = statements;
}

/// <summary>The declaration of a variable or a value in a function.</summary>
internal sealed class DeclarationStatement(VariableDeclaration declaration) : Statement(declaration.Start, declaration.End)
{
    public VariableDeclaration Declaration { get; } = declaration;
}

/// <summary><c>a = b;</c>, <c>a += b;</c> or <c>_ = b;</c>.</summary>
/// <param name="target">What gets the value, or null if nothing does.</param>
/// <param name="sign">The sign that joins both before the value is stored, such as <c>+</c>, or null if there is none.</param>
internal sealed class AssignmentStatement(Expression? target, TokenKind? sign, Expression value, int start, int end) : Statement(start, end)
{
    public Expression? Target { get; } = target;

    public TokenKind? Sign { get; } = sign;

    public Expression Value { get; } = value;
}

/// <summary><c>a++;</c> or <c>a--;</c></summary>
internal sealed class IncrementStatement(Expression target, bool isDecrement, int start, int end) : Statement(start, end)
{
    public Expression Target { get; } = target;

    public bool IsDecrement { get; } = isDecrement;
}

/// <summary>A call by itself. Whatever it returns is dropped.</summary>
internal sealed class CallStatement(CallExpression call) : Statement(call.Start, call.End)
{
    public CallExpression Call { get; } = call;
}

internal sealed class IfStatement(SyntaxAttribute[] attributes, IfClause[] clauses, BlockStatement? otherwise, int start, int end) : Statement(start, end, attributes)
{
    /// <summary>The first one, and then each <c>else if</c>.</summary>
    public IfClause[] Clauses { get; } = clauses;

    /// <summary>What is behind the last <c>else</c>.</summary>
    public BlockStatement? Otherwise { get; } = otherwise;
}

internal readonly record struct IfClause(Expression Condition, BlockStatement Body);

/// <param name="bodyAttributes">The attributes in front of the braces.</param>
internal sealed class SwitchStatement(SyntaxAttribute[] attributes, Expression selector, SyntaxAttribute[] bodyAttributes, SwitchClause[] clauses, int start, int end)
    : Statement(start, end, attributes)
{
    public Expression Selector { get; } = selector;

    public SyntaxAttribute[] BodyAttributes { get; } = bodyAttributes;

    public SwitchClause[] Clauses { get; } = clauses;
}

/// <summary><c>case 1, 2 { }</c> or <c>default { }</c></summary>
/// <param name="selectors">What it is for. A null stands for <c>default</c>.</param>
internal sealed class SwitchClause(Expression?[] selectors, BlockStatement body, int start, int end) : SyntaxNode(start, end)
{
    public Expression?[] Selectors { get; } = selectors;

    public BlockStatement Body { get; } = body;
}

/// <param name="body">What is in the braces, except for the part behind <c>continuing</c>.</param>
internal sealed class LoopStatement(SyntaxAttribute[] attributes, BlockStatement body, ContinuingClause? continuing, int start, int end) : Statement(start, end, attributes)
{
    public BlockStatement Body { get; } = body;

    public ContinuingClause? Continuing { get; } = continuing;
}

/// <summary>The end of a loop, which runs before the next round.</summary>
/// <param name="body">What is in its braces, except for the condition at the end.</param>
/// <param name="breakCondition">With which there is no next round: <c>break if a;</c></param>
internal sealed class ContinuingClause(BlockStatement body, Expression? breakCondition, int start, int end) : SyntaxNode(start, end)
{
    public BlockStatement Body { get; } = body;

    public Expression? BreakCondition { get; } = breakCondition;
}

internal sealed class ForStatement(
    SyntaxAttribute[] attributes, Statement? initializer, Expression? condition, Statement? update, BlockStatement body, int start, int end) : Statement(start, end, attributes)
{
    public Statement? Initializer { get; } = initializer;

    public Expression? Condition { get; } = condition;

    public Statement? Update { get; } = update;

    public BlockStatement Body { get; } = body;
}

internal sealed class WhileStatement(SyntaxAttribute[] attributes, Expression condition, BlockStatement body, int start, int end) : Statement(start, end, attributes)
{
    public Expression Condition { get; } = condition;

    public BlockStatement Body { get; } = body;
}

internal sealed class BreakStatement(int start, int end) : Statement(start, end);

internal sealed class ContinueStatement(int start, int end) : Statement(start, end);

internal sealed class DiscardStatement(int start, int end) : Statement(start, end);

internal sealed class ReturnStatement(Expression? value, int start, int end) : Statement(start, end)
{
    public Expression? Value { get; } = value;
}

/// <summary><c>const_assert a;</c>, which can also stand outside of functions.</summary>
internal sealed class ConstAssertStatement(Expression condition, int start, int end) : Statement(start, end)
{
    public Expression Condition { get; } = condition;
}
