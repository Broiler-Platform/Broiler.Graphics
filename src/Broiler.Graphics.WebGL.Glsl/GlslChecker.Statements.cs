using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslChecker
{
    private void CheckStatements(GlslBlock block)
    {
        foreach (GlslStatement statement in block.Statements)
            CheckStatement(statement);
    }

    private void CheckStatement(GlslStatement statement)
    {
        _diagnostics.EnsureStack(statement);
        switch (statement)
        {
            case GlslBlock block:
                _scopes.Enter();
                CheckStatements(block);
                _scopes.Leave();
                break;
            case GlslExpressionStatement { Declaration: { } declaration } other when _scopes.Find(declaration.Type.Name) is GlslStructure:
                other.IsDeclaration = true;
                CheckDeclaration(declaration);
                break;
            case GlslExpressionStatement { Expression: { } expression } other:
                CheckExpression(expression);
                if (other.EmptyBrackets is { } brackets)
                    _diagnostics.Error(brackets, "[", "an index is missing after this");
                if (expression.Type.IsBlock)
                    Error(expression, "", "only the uniforms in a block can be used, and not the block itself");
                break;
            case GlslDeclarationStatement { Declaration: var declaration }:
                CheckDeclaration(declaration);
                break;
            case GlslIfStatement choice:
                CheckCondition(choice.Condition);
                CheckInOwnScope(choice.Then);
                if (choice.Otherwise is not null)
                    CheckInOwnScope(choice.Otherwise);
                break;
            case GlslSwitchStatement choice:
                CheckSwitch(choice);
                break;
            case GlslLabel label:
                // Those that belong to a switch have been taken by it.
                Error(label, label.Value is null ? "default" : "case", "a label has to stand directly inside a switch");
                if (label.Value is not null)
                    CheckExpression(label.Value);
                break;
            case GlslForStatement loop when IsEs300:
                CheckFreeFor(loop);
                break;
            case GlslForStatement loop:
                CheckFor(loop);
                break;
            case GlslWhileStatement loop:
                if (!IsEs300)
                    Error(loop, "while", OnlyFor);
                _scopes.Enter();
                CheckCondition(loop.Condition);
                CheckLoopBody(loop.Body);
                _scopes.Leave();
                CheckEnd(loop, loop.Condition, loop.Body);
                break;
            case GlslDoStatement loop:
                if (!IsEs300)
                    Error(loop, "do", OnlyFor);
                _scopes.Enter();
                CheckLoopBody(loop.Body);
                _scopes.Leave();
                CheckCondition(loop.Condition);
                CheckEnd(loop, new GlslCondition(loop.Condition, null), loop.Body);
                break;
            case GlslJumpStatement jump:
                CheckJump(jump);
                break;
        }
    }

    /// <summary>What <c>if (a) float b = 1.0;</c> declares ends right there.</summary>
    private void CheckInOwnScope(GlslStatement statement)
    {
        _scopes.Enter();
        CheckStatement(statement);
        _scopes.Leave();
    }

    private void CheckCondition(GlslExpression condition)
    {
        CheckExpression(condition);
        if (!condition.Type.IsUnknown && condition.Type != GlslType.Bool)
            Error(condition, "", $"a condition has to be of type 'bool' and not '{condition.Type}'");
    }

    private void CheckCondition(GlslCondition condition)
    {
        if (condition.Expression is not null)
            CheckCondition(condition.Expression);
        else
            CheckConditionVariable(condition.Variable!);
    }

    private void CheckConditionVariable(GlslVariableDeclaration declaration)
    {
        CheckVariables(declaration);
        GlslVariableSyntax syntax = declaration.Variables[0];
        if (IsEs300 && syntax.Variable!.Type is { IsUnknown: false } type && type != GlslType.Bool)
            Error(syntax, syntax.Name, $"a condition has to be of type 'bool' and not '{type}'");
    }

    private void CheckJump(GlslJumpStatement jump)
    {
        if (jump.Value is not null)
            CheckExpression(jump.Value);
        switch (jump.Kind)
        {
            case GlslTokenKind.Break when _loops == 0 && _switches == 0:
                Error(jump, "break", IsEs300 ? "is only possible inside a loop or a switch" : "is only possible inside a loop");
                break;
            case GlslTokenKind.Continue when _loops == 0:
                Error(jump, "continue", "is only possible inside a loop");
                break;
            case GlslTokenKind.Discard when _stage != GlslStage.Fragment:
                Error(jump, "discard", "is only possible in a fragment shader");
                break;
            case GlslTokenKind.Return:
                CheckReturn(jump);
                break;
        }
    }

    private void CheckReturn(GlslJumpStatement jump)
    {
        GlslType type = _function!.ReturnType;
        _returnsValue = true;
        if (jump.Value is not null && type.IsVoid)
            Error(jump, "return", "a function of type 'void' cannot return a value");
        else if (jump.Value is not null)
            CheckFits(type, jump.Value, jump, "return");
        else if (!type.IsVoid && !type.IsUnknown)
            Error(jump, "return", $"function has to return a value of type '{type}'");
    }

    // ---- switch ------------------------------------------------------------------------------------

    /// <summary>
    /// Checks a <c>switch</c> and its labels (GLSL ES 3.00, 6.2). All of it is one scope. There can be nothing before the
    /// first label, and something has to follow the last one.
    /// </summary>
    private void CheckSwitch(GlslSwitchStatement choice)
    {
        CheckExpression(choice.Value);
        GlslType type = choice.Value.Type;
        if (!type.IsUnknown && !(type.IsScalar && type.IsWhole))
        {
            Error(choice, "switch", $"needs a value of type 'int' or 'uint' and got '{type}'");
            type = GlslType.Unknown;
        }

        _scopes.Enter();
        _switches++;
        var known = new HashSet<int>();
        bool hasDefault = false, isFilled = true;
        foreach (GlslStatement statement in choice.Body.Statements)
        {
            if (statement is GlslLabel label)
            {
                isFilled = false;
                if (label.Value is not null)
                    CheckLabel(label, type, known);
                else if (hasDefault)
                    Error(label, "default", "there can be only one");
                hasDefault |= label.Value is null;
                continue;
            }

            if (statement == choice.Body.Statements[0])
                Error(statement, "switch", "there can be nothing before the first label");

            // A line about precisions is none of the statements that count here.
            isFilled |= statement is not GlslDeclarationStatement { Declaration: GlslPrecisionDeclaration };
            CheckStatement(statement);
        }

        if (!isFilled && IsFinished(choice))
            Error(choice, "switch", "something has to follow the last label");
        _switches--;
        _scopes.Leave();
    }

    private void CheckLabel(GlslLabel label, GlslType type, HashSet<int> known)
    {
        CheckExpression(label.Value!);
        GlslType own = label.Value!.Type;
        if (own.IsUnknown)
            return;
        if (!own.IsScalar || !own.IsWhole || label.Value.Value is not { } value)
            Error(label, "case", "a label needs a constant of type 'int' or 'uint'");
        else if (!type.IsUnknown && own != type)
            Error(label, "case", $"a label needs a value of the same type as the switch, which is '{type}'");
        else if (!known.Add(value.Int(0)))
            Error(label, "case", "there is a label with this value already");
    }

    /// <summary>Whether all of a statement was read. After a syntax error, the end of everything that was open is missing.</summary>
    private bool IsFinished(GlslStatement statement) => _shader.IsComplete || statement.Position.Offset < _shader.Declarations[^1].Position.Offset;

    // ---- loops -------------------------------------------------------------------------------------

    /// <summary>Loops that never end, or only if something in the shader writes to a variable.</summary>
    private readonly List<(GlslNode Loop, GlslVariable? Variable)> _endlessLoops = [];

    /// <summary>GLSL ES 3.00 has no rules for what a loop counts, or whether it does at all (6.3).</summary>
    private void CheckFreeFor(GlslForStatement loop)
    {
        _scopes.Enter();
        CheckStatement(loop.Initializer);
        if (loop.Condition is { } condition)
            CheckCondition(condition);
        if (loop.Step is not null)
            CheckExpression(loop.Step);

        // If it counts like a loop of GLSL ES 1.00, and nothing else changes the counter, it is clear how often it goes on.
        GlslVariableSyntax? counter = CounterOf(loop);
        if (counter is not null)
            counter.Variable!.IsWritten = false;
        CheckLoopBody(loop.Body);
        if (counter is not null)
        {
            loop.Counter = counter.Variable!.IsWritten ? null : counter;
            counter.Variable.IsWritten = true;
        }

        _scopes.Leave();
        CheckEnd(loop, loop.Condition, loop.Body);
    }

    private static GlslVariableSyntax? CounterOf(GlslForStatement loop) =>
        loop is
        {
            Initializer: GlslDeclarationStatement { Declaration: GlslVariableDeclaration { Variables: [{ Initializer.Value: not null, Variable: { Kind: GlslVariableKind.Ordinary } variable } counter] } },
            Condition: { } condition,
            Step: { } step,
        } && variable.Type.IsScalar && variable.Type.IsNumeric && IsLoopCondition(condition, variable) && IsLoopStep(step, variable)
            ? counter
            : null;

    /// <summary>
    /// Finds loops that clearly never end. They are errors, because the driver would not end either, and it works inside the
    /// application. Browsers refuse nearly the same loops. A page can still write others, but hardly by accident.
    /// </summary>
    /// <param name="condition">What keeps the loop going. Without anything, it goes on for ever.</param>
    private void CheckEnd(GlslStatement loop, GlslCondition? condition, GlslStatement body)
    {
        if (!IsEs300 || condition is { Expression: null, Variable.Qualifiers.Storage: not GlslStorage.Const } || HasWayOut(body))
            return;
        GlslExpression? expression = condition?.Expression ?? condition?.Variable?.Variables[0].Initializer;
        if (expression is null || (expression.Type == GlslType.Bool && expression.Value?.Bool(0) == true))
            _endlessLoops.Add((loop, null));
        else if (expression is GlslNameExpression { Variable: { Kind: GlslVariableKind.Ordinary, FirstValue: { } first } variable } && first.Type == GlslType.Bool && first.Bool(0))
            _endlessLoops.Add((loop, variable));
    }

    private void CheckEndlessLoops()
    {
        foreach ((GlslNode loop, GlslVariable? variable) in _endlessLoops)
        {
            if (variable is null)
                Error(loop, "", "this loop never ends");
            else if (!variable.IsWritten)
                Error(loop, variable.Name, "this loop never ends, because nothing changes the variable");
        }
    }

    /// <summary>Whether something in a loop can end it. What a <c>discard</c> ends depends on the driver, so that is not enough.</summary>
    private static bool HasWayOut(GlslStatement? statement, bool isInside = false) => statement switch
    {
        GlslJumpStatement jump => jump.Kind == GlslTokenKind.Return || (jump.Kind == GlslTokenKind.Break && !isInside),
        GlslBlock block => block.Statements.Any(next => HasWayOut(next, isInside)),
        GlslIfStatement choice => HasWayOut(choice.Then, isInside) || HasWayOut(choice.Otherwise, isInside),
        GlslSwitchStatement choice => HasWayOut(choice.Body, isInside: true),
        GlslForStatement loop => HasWayOut(loop.Body, isInside: true),
        GlslWhileStatement loop => HasWayOut(loop.Body, isInside: true),
        GlslDoStatement loop => HasWayOut(loop.Body, isInside: true),
        _ => false,
    };

    // WebGL 1 has only loops that count, and the three numbers that say how often have to be constant.
    // Every driver can then tell in advance that they end (GLSL ES 1.00, Appendix A, 4; WebGL 1.0, 4.3).
    private const string OnlyFor = "WebGL 1 only has loops of the form for (int i = 0; i < 9; i++), with constant numbers";

    private void CheckFor(GlslForStatement loop)
    {
        _scopes.Enter();
        CheckStatement(loop.Initializer);
        GlslVariable? index = CheckLoopStart(loop.Initializer);

        if (loop.Condition is { } condition)
            CheckCondition(condition);
        if (loop.Condition is null)
            Error(loop, "for", "has no condition; " + OnlyFor);
        else if (index is not null && !IsLoopCondition(loop.Condition.Value, index))
            Error((GlslNode?)loop.Condition.Value.Expression ?? loop.Condition.Value.Variable!, "for", $"condition has to compare '{index.Name}' with a constant; {OnlyFor}");

        if (loop.Step is not null)
            CheckExpression(loop.Step);
        if (loop.Step is null)
            Error(loop, "for", "does not count; " + OnlyFor);
        else if (index is not null && !IsLoopStep(loop.Step, index))
            Error(loop.Step, "for", $"has to count '{index.Name}' up or down by a constant; {OnlyFor}");

        CheckLoopBody(loop.Body, index);
        _scopes.Leave();
        loop.Counter = (loop.Initializer as GlslDeclarationStatement)?.Declaration is GlslVariableDeclaration { Variables: [var counter] } ? counter : null;
    }

    /// <summary>
    /// Finds the counter of a loop. Answers null if there is none, or if its type is not known, because
    /// the rest of the loop cannot be judged then.
    /// </summary>
    private GlslVariable? CheckLoopStart(GlslStatement initializer)
    {
        if (initializer is not GlslDeclarationStatement
            {
                Declaration: GlslVariableDeclaration { Qualifiers.Storage: GlslStorage.None, Variables: [{ Initializer: { } value } start] },
            })
        {
            Error(initializer, "for", "has to start with the declaration of one counter; " + OnlyFor);
            return null;
        }

        if (_scopes.Find(start.Name) is not GlslVariable { Type.IsUnknown: false } index)
            return null;
        if (!index.Type.IsScalar || !index.Type.IsNumeric)
            Error(start, start.Name, "the counter of a loop has to be of type 'int' or 'float'");
        else if (value.Value is null)
            Error(start, start.Name, "the counter of a loop has to start with a constant; " + OnlyFor);
        return index;
    }

    /// <summary>Whether this is a comparison with the counter on its left and a constant on its right.</summary>
    private static bool IsLoopCondition(GlslCondition condition, GlslVariable index)
    {
        if (condition.Expression is not GlslBinaryExpression binary)
            return condition.Expression?.Type.IsUnknown ?? false;
        return binary.Type.IsUnknown
            || (binary.Sign is GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual
                    or GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo
                && IsCounter(binary.Left, index) && binary.Right.Value is not null);
    }

    /// <summary>Whether this is one of <c>i++</c>, <c>++i</c>, <c>i--</c>, <c>--i</c>, <c>i += constant</c> and <c>i -= constant</c>.</summary>
    private static bool IsLoopStep(GlslExpression step, GlslVariable index) => step.Type.IsUnknown || step switch
    {
        GlslUnaryExpression { Sign: GlslTokenKind.Increment or GlslTokenKind.Decrement } unary => IsCounter(unary.Operand, index),
        GlslBinaryExpression { Sign: GlslTokenKind.AddAssign or GlslTokenKind.SubtractAssign, Right.Value: not null } binary => IsCounter(binary.Left, index),
        _ => false,
    };

    private static bool IsCounter(GlslExpression expression, GlslVariable index) => expression is GlslNameExpression name && name.Variable == index;

    /// <summary>
    /// Checks what a loop repeats. It shares the scope of the counter, so it cannot declare another
    /// variable of that name, and it cannot write to the counter.
    /// </summary>
    private void CheckLoopBody(GlslStatement body, GlslVariable? index = null)
    {
        if (index is not null)
            index.IsLoopIndex = true;
        _loops++;
        if (body is GlslBlock block)
            CheckStatements(block);
        else
            CheckStatement(body);
        _loops--;
        if (index is not null)
            index.IsLoopIndex = false;
    }
}
