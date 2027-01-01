using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

/// <summary>Where a statement can lead to. The specification calls this its behavior. It can have more than one of these.</summary>
[Flags]
internal enum Behavior
{
    None = 0,

    /// <summary>To what comes behind it.</summary>
    Next = 1 << 0,

    /// <summary>Out of the function.</summary>
    Return = 1 << 1,

    /// <summary>Out of the innermost loop or <c>switch</c>.</summary>
    Break = 1 << 2,

    /// <summary>To the next round of the innermost loop.</summary>
    Continue = 1 << 3,
}

/// <summary>A step in a function.</summary>
/// <param name="attributes">What stands in front of it. Only statements that have others in them can have attributes, and these only change how findings are reported.</param>
internal abstract class Statement(int start, int end, SyntaxAttribute[]? attributes = null) : SyntaxNode(start, end)
{
    public SyntaxAttribute[] Attributes { get; } = attributes ?? [];

    /// <summary>Where it can lead to. The <see cref="FlowChecker"/> finds it. It stays null if something is wrong with it, or with a statement in it.</summary>
    public Behavior? Behavior { get; set; }

    /// <summary>The statements and expressions in it, in the order of the source. Numbers that are known before the shader runs, such as those behind <c>case</c>, are not there.</summary>
    public virtual IEnumerable<SyntaxNode?> GetParts() => [];
}

/// <summary>Statements in braces. The body of a function is one as well.</summary>
internal sealed class BlockStatement(SyntaxAttribute[] attributes, Statement[] statements, int start, int end) : Statement(start, end, attributes)
{
    public Statement[] Statements { get; } = statements;

    public override IEnumerable<SyntaxNode?> GetParts() => Statements;
}

/// <summary>The declaration of a variable or a value in a function.</summary>
internal sealed class DeclarationStatement(VariableDeclaration declaration) : Statement(declaration.Start, declaration.End)
{
    public VariableDeclaration Declaration { get; } = declaration;

    public override IEnumerable<SyntaxNode?> GetParts() => [Declaration.Initializer];
}

/// <summary><c>a = b;</c>, <c>a += b;</c> or <c>_ = b;</c>.</summary>
/// <param name="target">What gets the value, or null if nothing does.</param>
/// <param name="sign">The sign that joins both before the value is stored, such as <c>+</c>, or null if there is none.</param>
internal sealed class AssignmentStatement(Expression? target, TokenKind? sign, Expression value, int start, int end) : Statement(start, end)
{
    public Expression? Target { get; } = target;

    public TokenKind? Sign { get; } = sign;

    public Expression Value { get; } = value;

    public override IEnumerable<SyntaxNode?> GetParts() => [Target, Value];
}

/// <summary><c>a++;</c> or <c>a--;</c></summary>
internal sealed class IncrementStatement(Expression target, bool isDecrement, int start, int end) : Statement(start, end)
{
    public Expression Target { get; } = target;

    public bool IsDecrement { get; } = isDecrement;

    public override IEnumerable<SyntaxNode?> GetParts() => [Target];
}

/// <summary>A call by itself. Whatever it returns is dropped.</summary>
internal sealed class CallStatement(CallExpression call) : Statement(call.Start, call.End)
{
    public CallExpression Call { get; } = call;

    public override IEnumerable<SyntaxNode?> GetParts() => [Call];
}

internal sealed class IfStatement(SyntaxAttribute[] attributes, IfClause[] clauses, BlockStatement? otherwise, int start, int end) : Statement(start, end, attributes)
{
    /// <summary>The first one, and then each <c>else if</c>.</summary>
    public IfClause[] Clauses { get; } = clauses;

    /// <summary>What is behind the last <c>else</c>.</summary>
    public BlockStatement? Otherwise { get; } = otherwise;

    public override IEnumerable<SyntaxNode?> GetParts() => Clauses.SelectMany<IfClause, SyntaxNode?>(clause => [clause.Condition, clause.Body]).Append(Otherwise);
}

internal readonly record struct IfClause(Expression Condition, BlockStatement Body);

/// <param name="bodyAttributes">The attributes in front of the braces.</param>
internal sealed class SwitchStatement(SyntaxAttribute[] attributes, Expression selector, SyntaxAttribute[] bodyAttributes, SwitchClause[] clauses, int start, int end)
    : Statement(start, end, attributes)
{
    public Expression Selector { get; } = selector;

    public SyntaxAttribute[] BodyAttributes { get; } = bodyAttributes;

    public SwitchClause[] Clauses { get; } = clauses;

    public override IEnumerable<SyntaxNode?> GetParts() => Clauses.Select(clause => clause.Body).Prepend<SyntaxNode?>(Selector);
}

/// <summary><c>case 1, 2 { }</c> or <c>default { }</c></summary>
/// <param name="selectors">What it is for.</param>
internal sealed class SwitchClause(SwitchSelector[] selectors, BlockStatement body, int start, int end) : SyntaxNode(start, end)
{
    public SwitchSelector[] Selectors { get; } = selectors;

    public BlockStatement Body { get; } = body;
}

/// <summary>What a part of a <c>switch</c> is for.</summary>
/// <param name="value">The number, or null for <c>default</c>.</param>
internal sealed class SwitchSelector(Expression? value, int start, int end) : SyntaxNode(start, end)
{
    public Expression? Value { get; } = value;
}

/// <param name="body">What is in the braces, except for the part behind <c>continuing</c>.</param>
internal sealed class LoopStatement(SyntaxAttribute[] attributes, BlockStatement body, ContinuingClause? continuing, int start, int end) : Statement(start, end, attributes)
{
    public BlockStatement Body { get; } = body;

    public ContinuingClause? Continuing { get; } = continuing;

    public override IEnumerable<SyntaxNode?> GetParts() => [Body, Continuing?.Body, Continuing?.BreakCondition];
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

    public override IEnumerable<SyntaxNode?> GetParts() => [Initializer, Condition, Update, Body];
}

internal sealed class WhileStatement(SyntaxAttribute[] attributes, Expression condition, BlockStatement body, int start, int end) : Statement(start, end, attributes)
{
    public Expression Condition { get; } = condition;

    public BlockStatement Body { get; } = body;

    public override IEnumerable<SyntaxNode?> GetParts() => [Condition, Body];
}

internal sealed class BreakStatement(int start, int end) : Statement(start, end);

internal sealed class ContinueStatement(int start, int end) : Statement(start, end);

internal sealed class DiscardStatement(int start, int end) : Statement(start, end);

internal sealed class ReturnStatement(Expression? value, int start, int end) : Statement(start, end)
{
    public Expression? Value { get; } = value;

    public override IEnumerable<SyntaxNode?> GetParts() => [Value];
}

/// <summary><c>const_assert a;</c>, which can also stand outside of functions.</summary>
internal sealed class ConstAssertStatement(Expression condition, int start, int end) : Statement(start, end)
{
    public Expression Condition { get; } = condition;
}
