using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslParser
{
    private GlslBlock ParseBlock()
    {
        Enter();
        GlslPosition position = Expect(GlslTokenKind.LeftBrace).Position;
        var statements = new List<GlslStatement>();
        try
        {
            while (!_hasStopped && !TryTake(GlslTokenKind.RightBrace))
                statements.Add(ParseStatement());
        }
        catch (GlslStopException)
        {
            // The statements before the error are still worth a look.
            End();
        }

        Leave();
        return new GlslBlock(position, statements);
    }

    private GlslStatement ParseStatement()
    {
        GlslToken start = Current;
        switch (start.Kind)
        {
            case GlslTokenKind.LeftBrace:
                return ParseBlock();
            case GlslTokenKind.If:
                return ParseIf();
            case GlslTokenKind.For:
                return ParseFor();
            case GlslTokenKind.While:
                return ParseWhile();
            case GlslTokenKind.Do:
                return ParseDo();
            case GlslTokenKind.Break:
            case GlslTokenKind.Continue:
            case GlslTokenKind.Discard:
                Take();
                Expect(GlslTokenKind.Semicolon);
                return new GlslJumpStatement(start.Position, start.Kind, null);
            case GlslTokenKind.Return:
                Take();
                GlslExpression? value = Current.Kind == GlslTokenKind.Semicolon ? null : ParseExpression();
                Expect(GlslTokenKind.Semicolon);
                return new GlslJumpStatement(start.Position, start.Kind, value);
            default:
                return ParseSimpleStatement();
        }
    }

    /// <summary>A declaration, an expression, or nothing, each with its semicolon.</summary>
    private GlslStatement ParseSimpleStatement()
    {
        GlslToken start = Current;
        if (start.Kind == GlslTokenKind.Precision)
            return new GlslDeclarationStatement(ParsePrecision());
        if (StartsDeclaration())
        {
            (bool isInvariant, GlslStorage storage) = ParseLocalStorage();
            GlslTypeSyntax type = ParseType();
            if (Current.Kind != GlslTokenKind.Identifier || NextKind != GlslTokenKind.LeftParenthesis)
                return new GlslDeclarationStatement(ParseVariables(start.Position, isInvariant, storage, type));

            GlslFunctionDeclaration function = ParseFunction(type, canHaveBody: false);
            _diagnostics.Error(function.Position, function.Name, "a function cannot be declared inside a function");
            return new GlslDeclarationStatement(function);
        }

        if (start.Kind == GlslTokenKind.Identifier && NextKind is GlslTokenKind.Comma or GlslTokenKind.Semicolon)
            return ParseFromName();
        GlslExpression? expression = start.Kind == GlslTokenKind.Semicolon ? null : ParseExpression();
        Expect(GlslTokenKind.Semicolon);
        return new GlslExpressionStatement(start.Position, expression);
    }

    /// <summary>
    /// Reads <c>Light, a, b = c;</c> or <c>Light;</c> both as an expression and as a declaration, which it is if
    /// <c>Light</c> is a structure.
    /// </summary>
    private GlslExpressionStatement ParseFromName()
    {
        GlslToken first = Take();
        GlslPosition position = Current.Position;
        var items = new List<GlslExpression> { new GlslNameExpression(first.Position, first.Text) };
        List<GlslVariableSyntax>? variables = [];
        while (TryTake(GlslTokenKind.Comma))
        {
            bool isInParentheses = Current.Kind == GlslTokenKind.LeftParenthesis;
            GlslExpression item = ParseAssignment();
            items.Add(item);
            if (!isInParentheses && AsVariable(item) is { } variable)
                variables?.Add(variable);
            else
                variables = null;
        }

        Expect(GlslTokenKind.Semicolon);
        var type = new GlslTypeSyntax(first.Position, GlslPrecision.None, first.Kind, first.Text);
        return new GlslExpressionStatement(
            first.Position,
            items.Count == 1 ? items[0] : new GlslSequenceExpression(position, items),
            variables is null ? null : new GlslVariableDeclaration(first.Position, false, GlslStorage.None, type, variables));
    }

    /// <summary>Reads <c>a</c>, <c>a[2]</c> or <c>a = b</c> as a part of a declaration. Nothing else can be one.</summary>
    private static GlslVariableSyntax? AsVariable(GlslExpression expression) => expression switch
    {
        GlslNameExpression name => new GlslVariableSyntax(name.Position, name.Name, null, null),
        GlslIndexExpression { Index: GlslSequenceExpression { IsInParentheses: false } } => null,
        GlslIndexExpression { Operand: GlslNameExpression name, Index: var size } => new GlslVariableSyntax(name.Position, name.Name, size, null),
        GlslBinaryExpression { Sign: GlslTokenKind.Assign, Left: GlslNameExpression name, Right: var value } => new GlslVariableSyntax(name.Position, name.Name, null, value),
        _ => null,
    };

    /// <summary>Inside a function there is only <c>const</c>.</summary>
    private (bool IsInvariant, GlslStorage Storage) ParseLocalStorage()
    {
        GlslToken start = Current;
        (bool isInvariant, GlslStorage storage) = ParseStorage();
        if (storage is not (GlslStorage.None or GlslStorage.Const))
            _diagnostics.Error(start.Position, start.Text, "is only possible outside of functions");
        return (isInvariant, storage);
    }

    private GlslIfStatement ParseIf()
    {
        Enter();
        GlslPosition position = Expect(GlslTokenKind.If).Position;
        Expect(GlslTokenKind.LeftParenthesis);
        GlslExpression condition = ParseExpression();
        Expect(GlslTokenKind.RightParenthesis);
        GlslStatement then = ParseStatement();
        GlslStatement? otherwise = TryTake(GlslTokenKind.Else) ? ParseStatement() : null;
        Leave();
        return new GlslIfStatement(position, condition, then, otherwise);
    }

    private GlslForStatement ParseFor()
    {
        Enter();
        GlslPosition position = Expect(GlslTokenKind.For).Position;
        Expect(GlslTokenKind.LeftParenthesis);
        GlslStatement initializer = ParseSimpleStatement();
        GlslCondition? condition = Current.Kind == GlslTokenKind.Semicolon ? null : ParseCondition();
        Expect(GlslTokenKind.Semicolon);
        GlslExpression? step = Current.Kind == GlslTokenKind.RightParenthesis ? null : ParseExpression();
        Expect(GlslTokenKind.RightParenthesis);
        GlslStatement body = ParseStatement();
        Leave();
        return new GlslForStatement(position, initializer, condition, step, body);
    }

    private GlslWhileStatement ParseWhile()
    {
        Enter();
        GlslPosition position = Expect(GlslTokenKind.While).Position;
        Expect(GlslTokenKind.LeftParenthesis);
        GlslCondition condition = ParseCondition();
        Expect(GlslTokenKind.RightParenthesis);
        GlslStatement body = ParseStatement();
        Leave();
        return new GlslWhileStatement(position, condition, body);
    }

    private GlslDoStatement ParseDo()
    {
        Enter();
        GlslPosition position = Expect(GlslTokenKind.Do).Position;
        GlslStatement body = ParseStatement();
        Expect(GlslTokenKind.While);
        Expect(GlslTokenKind.LeftParenthesis);
        GlslExpression condition = ParseExpression();
        Expect(GlslTokenKind.RightParenthesis);
        Expect(GlslTokenKind.Semicolon);
        Leave();
        return new GlslDoStatement(position, body, condition);
    }

    /// <summary>Reads what a loop checks: an expression, or one variable that must have an initial value.</summary>
    private GlslCondition ParseCondition()
    {
        if (!StartsDeclaration())
            return new GlslCondition(ParseExpression(), null);

        GlslPosition position = Current.Position;
        (bool isInvariant, GlslStorage storage) = ParseLocalStorage();
        GlslTypeSyntax type = ParseType();
        GlslToken name = Expect(GlslTokenKind.Identifier);
        Expect(GlslTokenKind.Assign);
        var variable = new GlslVariableSyntax(name.Position, name.Text, null, ParseAssignment());
        return new GlslCondition(null, new GlslVariableDeclaration(position, isInvariant, storage, type, [variable]));
    }
}
