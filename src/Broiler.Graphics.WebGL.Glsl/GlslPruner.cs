using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Takes out of a checked shader what cannot do anything: functions that nobody calls, branches that a
/// constant decides, whatever follows a <c>return</c>, statements without an effect, and variables that
/// nobody names. What the rest names is active.
/// <para>
/// Pages can see which attributes and uniforms are active, and they expect what browsers tell them. The
/// driver, too, gets only the rest. That is less work for it, and an unused attribute cannot take the
/// place of one that is needed.
/// </para>
/// </summary>
internal sealed class GlslPruner
{
    private readonly GlslDiagnostics _diagnostics;
    private readonly Queue<GlslFunction> _functions = new();
    private readonly Queue<GlslVariable> _variables = new();

    private GlslPruner(GlslDiagnostics diagnostics)
    {
        _diagnostics = diagnostics;
    }

    /// <summary>Prunes a shader that has no error, and marks what is active in it.</summary>
    public static void Prune(GlslShader shader, GlslDiagnostics diagnostics)
    {
        var pruner = new GlslPruner(diagnostics);
        pruner._functions.Enqueue(shader.Main!);
        try
        {
            pruner.Work();
        }
        catch (GlslStopException)
        {
            // The message says why.
        }
    }

    /// <summary>
    /// Goes on until everything that is active has been looked at. An initial value can name a variable
    /// that has one too, and a function can call others. Both can go on for long, so they wait in a queue
    /// and nothing here calls itself for them.
    /// </summary>
    private void Work()
    {
        while (true)
        {
            if (_functions.TryDequeue(out GlslFunction? function))
                function.ActiveBody ??= Prune(function.Definition!.Body!);
            else if (_variables.TryDequeue(out GlslVariable? variable))
                Use(variable.InitialValue!);
            else
                return;
        }
    }

    // ---- statements --------------------------------------------------------------------------------

    /// <summary>
    /// Prunes from the end to the start. By the time a variable's declaration comes up, everything that
    /// could name it has been seen.
    /// </summary>
    private GlslBlock Prune(GlslBlock block)
    {
        int last = 0;
        while (last < block.Statements.Count - 1 && !IsEnd(block.Statements[last]))
            last++;
        var kept = new List<GlslStatement>();
        for (int i = Math.Min(last, block.Statements.Count - 1); i >= 0; i--)
            Prune(block.Statements[i], kept);
        kept.Reverse();
        return new GlslBlock(block.Position, kept);
    }

    /// <summary>Whether nothing after a statement is ever reached, as after a <c>return</c>.</summary>
    private static bool IsEnd(GlslStatement? statement) => statement switch
    {
        GlslJumpStatement => true,
        GlslBlock block => block.Statements.Any(IsEnd),
        GlslIfStatement { Condition.Value: { } condition } choice => IsEnd(condition.Bool(0) ? choice.Then : choice.Otherwise),
        _ => false,
    };

    /// <summary>The same for what may or may not be a block already.</summary>
    private GlslBlock PruneBranch(GlslStatement statement) => Prune(statement as GlslBlock ?? new GlslBlock(statement.Position, [statement]));

    /// <summary>Adds what is left of a statement to <paramref name="kept"/>, last things first.</summary>
    private void Prune(GlslStatement statement, List<GlslStatement> kept)
    {
        _diagnostics.EnsureStack(statement);
        switch (statement)
        {
            case GlslBlock block:
                AddBlock(Prune(block), kept);
                break;
            case GlslExpressionStatement { IsDeclaration: true } other:
                KeepVariables(other.Declaration!, kept);
                break;
            case GlslExpressionStatement { Expression: { } expression }:
                KeepEffects(expression, kept);
                break;
            case GlslDeclarationStatement { Declaration: GlslVariableDeclaration declaration }:
                KeepVariables(declaration, kept);
                break;
            case GlslIfStatement { Condition.Value: { } condition } choice:
                if ((condition.Bool(0) ? choice.Then : choice.Otherwise) is { } chosen)
                    AddBlock(PruneBranch(chosen), kept);
                break;
            case GlslIfStatement choice:
                // This stays even if both branches turn out empty, because browsers count the condition.
                GlslBlock then = PruneBranch(choice.Then);
                GlslStatement? otherwise = choice.Otherwise is null ? null : PruneBranch(choice.Otherwise) switch
                {
                    { Statements: [] } => null,
                    { Statements: [GlslIfStatement next] } => next, // "else if" does not need another block.
                    var block => block,
                };
                Use(choice.Condition);
                kept.Add(new GlslIfStatement(choice.Position, choice.Condition, then, otherwise));
                break;
            case GlslForStatement loop:
                GlslBlock body = PruneBranch(loop.Body);
                Use(loop.Step!);
                Use(loop.Condition!.Value.Expression!);
                Use(((GlslVariableDeclaration)((GlslDeclarationStatement)loop.Initializer).Declaration).Variables[0].Initializer!);
                kept.Add(new GlslForStatement(loop.Position, loop.Initializer, loop.Condition, loop.Step, body));
                break;
            case GlslJumpStatement jump:
                if (jump.Value is not null)
                    Use(jump.Value);
                kept.Add(jump);
                break;
        }
    }

    private static void AddBlock(GlslBlock block, List<GlslStatement> kept)
    {
        if (block.Statements.Count > 0)
            kept.Add(block);
    }

    private void KeepVariables(GlslVariableDeclaration declaration, List<GlslStatement> kept)
    {
        var variables = new List<GlslVariableSyntax>();
        foreach (GlslVariableSyntax variable in declaration.Variables.Reverse())
        {
            if (!variable.Variable!.IsActive && (variable.Initializer is null || !HasEffects(variable.Initializer)))
                continue;
            if (variable.Initializer is not null)
                Use(variable.Initializer);
            variables.Add(variable);
        }

        if (variables.Count == 0)
            return;
        variables.Reverse();
        kept.Add(new GlslDeclarationStatement(new GlslVariableDeclaration(declaration.Position, false, declaration.Storage, declaration.Type, variables)));
    }

    /// <summary>
    /// Keeps of an expression whose value nobody wants what has an effect. That becomes statements of
    /// their own, because GLSL ES 3.00 leaves it to drivers whether an expression without a value can be
    /// part of a larger one: <c>f(), g()</c> becomes two calls, and <c>a ? f() : g()</c> an <c>if</c>.
    /// </summary>
    private void KeepEffects(GlslExpression expression, List<GlslStatement> kept)
    {
        expression = ActivePart(expression);
        if (!HasEffects(expression))
            return;
        switch (expression)
        {
            case GlslFieldExpression field:
                KeepEffects(field.Operand, kept);
                break;
            case GlslIndexExpression index:
                KeepEffects(index.Index, kept);
                KeepEffects(index.Operand, kept);
                break;
            case GlslSequenceExpression sequence:
                foreach (GlslExpression item in sequence.Items.Reverse())
                    KeepEffects(item, kept);
                break;
            case GlslConditionalExpression choice when choice.Type.IsVoid:
                Prune(new GlslIfStatement(choice.Position, choice.Condition, AsStatement(choice.WhenTrue), AsStatement(choice.WhenFalse)), kept);
                break;
            default:
                Use(expression);
                kept.Add(AsStatement(expression));
                break;
        }
    }

    private static GlslExpressionStatement AsStatement(GlslExpression expression) => new(expression.Position, expression);

    // ---- expressions -------------------------------------------------------------------------------

    /// <summary>Whether working out an expression changes something. A function of the shader might always do so.</summary>
    public static bool HasEffects(GlslExpression expression) => expression switch
    {
        GlslCallExpression call => call.Function is not null || call.Arguments.Any(HasEffects),
        GlslIndexExpression index => HasEffects(index.Operand) || HasEffects(index.Index),
        GlslFieldExpression field => HasEffects(field.Operand),
        GlslUnaryExpression unary => unary.Sign is GlslTokenKind.Increment or GlslTokenKind.Decrement || HasEffects(unary.Operand),
        GlslBinaryExpression binary => binary.Sign is >= GlslTokenKind.Assign and <= GlslTokenKind.XorAssign || HasEffects(binary.Left) || HasEffects(binary.Right),
        GlslConditionalExpression { Condition.Value: { } condition } choice => HasEffects(condition.Bool(0) ? choice.WhenTrue : choice.WhenFalse),
        GlslConditionalExpression choice => HasEffects(choice.Condition) || HasEffects(choice.WhenTrue) || HasEffects(choice.WhenFalse),
        GlslSequenceExpression sequence => sequence.Items.Any(HasEffects),
        _ => false,
    };

    /// <summary>Of expressions with commas between them, those that do something, and the last one, which is the value.</summary>
    public static IReadOnlyList<GlslExpression> ActiveItems(GlslSequenceExpression sequence) =>
        [.. sequence.Items.SkipLast(1).Where(HasEffects), sequence.Items[^1]];

    /// <summary>
    /// The part of an expression that always is its value, if nothing else in it does anything. For all
    /// others, the expression itself.
    /// </summary>
    public static GlslExpression ActivePart(GlslExpression expression)
    {
        while (true)
        {
            switch (expression)
            {
                case GlslConditionalExpression choice when ActivePart(choice.Condition).Value is { } condition:
                    expression = condition.Bool(0) ? choice.WhenTrue : choice.WhenFalse;
                    break;
                case GlslSequenceExpression sequence when ActiveItems(sequence) is [var last]:
                    expression = last;
                    break;
                default:
                    return expression;
            }
        }
    }

    /// <summary>Marks what an expression names and calls.</summary>
    private void Use(GlslExpression expression)
    {
        _diagnostics.EnsureStack(expression);
        expression = ActivePart(expression);
        switch (expression)
        {
            case GlslNameExpression { Variable: { IsActive: false } variable }:
                variable.IsActive = true;
                if (variable.InitialValue is not null)
                    _variables.Enqueue(variable);
                break;
            case GlslCallExpression call:
                if (call.Function is { ActiveBody: null } function)
                    _functions.Enqueue(function);
                foreach (GlslExpression argument in call.Arguments)
                    Use(argument);
                break;
            case GlslIndexExpression index:
                Use(index.Operand);
                Use(index.Index);
                break;
            case GlslFieldExpression field:
                Use(field.Operand);
                break;
            case GlslUnaryExpression unary:
                Use(unary.Operand);
                break;
            case GlslBinaryExpression binary:
                Use(binary.Left);
                Use(binary.Right);
                break;
            case GlslConditionalExpression choice:
                Use(choice.Condition);
                Use(choice.WhenTrue);
                Use(choice.WhenFalse);
                break;
            case GlslSequenceExpression sequence:
                foreach (GlslExpression item in ActiveItems(sequence))
                    Use(item);
                break;
        }
    }
}
