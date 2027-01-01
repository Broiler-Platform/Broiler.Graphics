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

    /// <summary>
    /// Prunes what is in a <c>switch</c>. A label can be reached even if what stands before it never ends there. So the
    /// statements after a <c>break</c> are left out only up to the next label.
    /// </summary>
    private GlslBlock PruneSwitch(GlslBlock block)
    {
        var isReached = new bool[block.Statements.Count];
        bool isOpen = false;
        for (int i = 0; i < isReached.Length; i++)
        {
            isReached[i] = isOpen |= block.Statements[i] is GlslLabel;
            isOpen &= !IsEnd(block.Statements[i]);
        }

        var kept = new List<GlslStatement>();
        for (int i = isReached.Length - 1; i >= 0; i--)
        {
            GlslStatement statement = block.Statements[i];
            if (isReached[i])
                Prune(statement, kept);
            else if (VariablesIn(statement) is { } variables)
                KeepNames(variables, kept);
        }

        // Something has to follow the last label. Labels alone do nothing.
        if (kept.All(statement => statement is GlslLabel))
            return new GlslBlock(block.Position, []);
        if (kept is [GlslLabel last, ..])
            kept.Insert(0, new GlslJumpStatement(last.Position, GlslTokenKind.Break, null));
        kept.Reverse();
        return new GlslBlock(block.Position, kept);
    }

    /// <summary>The variables that a statement declares, if it does nothing else.</summary>
    public static GlslVariableDeclaration? VariablesIn(GlslStatement statement) => statement switch
    {
        GlslExpressionStatement { IsDeclaration: true } other => other.Declaration,
        GlslDeclarationStatement { Declaration: GlslVariableDeclaration declaration } => declaration,
        _ => null,
    };

    /// <summary>
    /// Keeps variables whose declaration is never reached, but which something behind the next label uses. Their first
    /// values are gone, as they never get them.
    /// </summary>
    private static void KeepNames(GlslVariableDeclaration declaration, List<GlslStatement> kept)
    {
        GlslVariableSyntax[] variables =
        [
            .. declaration.Variables.Where(variable => variable.Variable!.IsActive).Select(variable =>
                variable.Variable!.Kind == GlslVariableKind.Constant ? variable : new GlslVariableSyntax(variable.Position, variable.Name, variable.Array, null) { Variable = variable.Variable }),
        ];
        if (variables.Length > 0)
            kept.Add(new GlslDeclarationStatement(new GlslVariableDeclaration(declaration.Position, declaration.Qualifiers, declaration.Type, variables)));
    }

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
            case var _ when VariablesIn(statement) is { } declaration:
                KeepVariables(declaration, kept);
                break;
            case GlslExpressionStatement { Expression: { } expression }:
                KeepEffects(expression, kept);
                break;
            case GlslLabel:
                kept.Add(statement);
                break;
            case GlslSwitchStatement choice:
                GlslBlock cases = PruneSwitch(choice.Body);
                if (cases.Statements.Count == 0)
                {
                    KeepEffects(choice.Value, kept);
                    break;
                }

                Use(choice.Value);
                kept.Add(new GlslSwitchStatement(choice.Position, choice.Value, cases));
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
            case GlslLoopStatement loop:
                PruneLoop(loop, kept);
                break;
            case GlslJumpStatement jump:
                if (jump.Value is not null)
                    Use(jump.Value);
                kept.Add(jump);
                break;
        }
    }

    private void PruneLoop(GlslLoopStatement loop, List<GlslStatement> kept)
    {
        switch (loop)
        {
            case GlslForStatement { Counter: { } counter } counting:
                GlslBlock body = PruneBranch(loop.Body);
                Use(counting.Step!);
                Use(counting.Condition!.Value.Expression!);
                Use(counter.Initializer!);
                kept.Add(new GlslForStatement(loop.Position, counting.Initializer, counting.Condition, counting.Step, body) { Counter = counter });
                break;
            case GlslForStatement free:
                // What comes before the first round can become several statements, or none. A block around them and the
                // loop keeps the names of the variables to themselves.
                var start = new List<GlslStatement>();
                GlslBlock repeated = PruneBranch(loop.Body);
                if (free.Step is not null)
                    Use(free.Step);
                Use(free.Condition);
                GlslExpression? step = free.Step is not null && HasEffects(free.Step) ? free.Step : null;
                start.Add(new GlslForStatement(loop.Position, new GlslExpressionStatement(loop.Position, null), free.Condition, step, repeated));
                Prune(free.Initializer, start);
                start.Reverse();
                kept.Add(start is [GlslForStatement alone] ? alone : new GlslBlock(loop.Position, start));
                break;
            case GlslWhileStatement again:
                GlslBlock whileBody = PruneBranch(loop.Body);
                Use(again.Condition);
                kept.Add(new GlslWhileStatement(loop.Position, again.Condition, whileBody));
                break;
            case GlslDoStatement again:
                Use(again.Condition);
                kept.Add(new GlslDoStatement(loop.Position, PruneBranch(loop.Body), again.Condition));
                break;
        }
    }

    private void Use(GlslCondition? condition)
    {
        if (condition is null)
            return;
        foreach (GlslVariableSyntax variable in condition.Value.Variable?.Variables ?? [])
            Use(variable.Initializer!);
        if (condition.Value.Expression is not null)
            Use(condition.Value.Expression);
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
        kept.Add(new GlslDeclarationStatement(new GlslVariableDeclaration(declaration.Position, declaration.Qualifiers, declaration.Type, variables)));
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
            case GlslLengthExpression length:
                KeepEffects(length.Operand, kept);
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
        GlslCallExpression call => call.Function is not null || call.HasOutput || call.Arguments.Any(HasEffects),
        GlslIndexExpression index => HasEffects(index.Operand) || HasEffects(index.Index),
        GlslFieldExpression field => HasEffects(field.Operand),
        GlslLengthExpression length => HasEffects(length.Operand),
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
            case GlslLengthExpression { Value: null } length:
                Use(length.Operand);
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
