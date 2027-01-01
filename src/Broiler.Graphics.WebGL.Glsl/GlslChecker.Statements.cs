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
            case GlslExpressionStatement { Expression: { } expression }:
                CheckExpression(expression);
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
            case GlslForStatement loop:
                CheckFor(loop);
                break;
            case GlslWhileStatement loop:
                Error(loop, "while", OnlyFor);
                _scopes.Enter();
                CheckCondition(loop.Condition);
                CheckLoopBody(loop.Body);
                _scopes.Leave();
                break;
            case GlslDoStatement loop:
                Error(loop, "do", OnlyFor);
                _scopes.Enter();
                CheckLoopBody(loop.Body);
                _scopes.Leave();
                CheckCondition(loop.Condition);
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
            CheckVariables(condition.Variable!);
    }

    private void CheckJump(GlslJumpStatement jump)
    {
        if (jump.Value is not null)
            CheckExpression(jump.Value);
        switch (jump.Kind)
        {
            case GlslTokenKind.Break when _loops == 0:
                Error(jump, "break", "is only possible inside a loop");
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

    // ---- loops -------------------------------------------------------------------------------------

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
    }

    /// <summary>
    /// Finds the counter of a loop. Answers null if there is none, or if its type is not known, because
    /// the rest of the loop cannot be judged then.
    /// </summary>
    private GlslVariable? CheckLoopStart(GlslStatement initializer)
    {
        if (initializer is not GlslDeclarationStatement
            {
                Declaration: GlslVariableDeclaration { Storage: GlslStorage.None, Variables: [{ Initializer: { } value } start] },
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
