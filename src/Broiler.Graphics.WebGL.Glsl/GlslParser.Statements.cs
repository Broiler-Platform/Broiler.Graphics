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
            case GlslTokenKind.Switch:
                return ParseSwitch();
            case GlslTokenKind.Case or GlslTokenKind.Default:
                Take();
                GlslExpression? label = start.Kind == GlslTokenKind.Case ? ParseExpression() : null;
                Expect(GlslTokenKind.Colon);
                return new GlslLabel(start.Position, label);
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
            GlslQualifiers qualifiers = ParseLocalQualifiers();
            GlslTypeSyntax type = ParseType();
            if (Current.Kind != GlslTokenKind.Identifier || NextKind != GlslTokenKind.LeftParenthesis)
                return new GlslDeclarationStatement(ParseVariables(qualifiers, type));

            GlslFunctionDeclaration function = ParseFunction(type, canHaveBody: false);
            _diagnostics.Error(function.Position, function.Name, "a function cannot be declared inside a function");
            return new GlslDeclarationStatement(function);
        }

        if (start.Kind == GlslTokenKind.Identifier)
        {
            GlslTokenKind next = IsEs300 && NextKind == GlslTokenKind.LeftBracket ? KindAfterBrackets() : NextKind;
            if (next is GlslTokenKind.Comma or GlslTokenKind.Semicolon)
                return ParseFromName();
        }

        GlslExpression? expression = start.Kind == GlslTokenKind.Semicolon ? null : ParseExpression();
        Expect(GlslTokenKind.Semicolon);
        return new GlslExpressionStatement(start.Position, expression);
    }

    /// <summary>
    /// Reads <c>Light, a, b = c;</c> or <c>Light;</c> both as an expression and as a declaration, which it is if
    /// <c>Light</c> is a structure. In GLSL ES 3.00, brackets can follow the first name.
    /// </summary>
    private GlslExpressionStatement ParseFromName()
    {
        GlslNameExpression first = ParseName();
        var items = new List<GlslExpression> { first };
        List<GlslVariableSyntax>? variables = [];
        GlslArraySyntax? array = null;
        if (Current.Kind == GlslTokenKind.LeftBracket)
        {
            GlslPosition bracket = Take().Position;
            GlslExpression? size = Current.Kind == GlslTokenKind.RightBracket ? null : ParseExpression();
            Expect(GlslTokenKind.RightBracket);
            array = new GlslArraySyntax(bracket, size);
            if (size is not null)
                items[0] = Limited(new GlslIndexExpression(bracket, first, size));
            if (size is GlslSequenceExpression { IsInParentheses: false })
                variables = null;
        }

        var type = new GlslTypeSyntax(first.Position, GlslPrecision.None, GlslTokenKind.Identifier, first.Name) { Array = array };
        GlslPosition? emptyBrackets = array is { Size: null } ? array.Position : null;
        GlslPosition position = Current.Position;
        bool startsEmpty = Current.Kind == GlslTokenKind.Comma;
        while (TryTake(GlslTokenKind.Comma))
        {
            if (IsEs300 && Current.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.LeftBracket && KindAt(2) == GlslTokenKind.RightBracket)
            {
                // No expression can have such brackets, so the checker only needs to know where they are.
                GlslVariableSyntax open = ParseVariable(type);
                emptyBrackets ??= open.Array!.Position;
                variables?.Add(open);
                continue;
            }

            bool isInParentheses = Current.Kind == GlslTokenKind.LeftParenthesis;
            GlslExpression item = ParseAssignment();
            items.Add(item);
            if (!isInParentheses && AsVariable(item) is { } variable && (array is null || variable.Array is null))
                variables?.Add(variable);
            else
                variables = null;
        }

        Expect(GlslTokenKind.Semicolon);
        return new GlslExpressionStatement(
            first.Position,
            items.Count == 1 ? items[0] : new GlslSequenceExpression(position, items),
            variables is null ? null : new GlslVariableDeclaration(first.Position, new GlslQualifiers(first.Position), type, variables) { StartsEmpty = startsEmpty })
        {
            EmptyBrackets = emptyBrackets,
        };
    }

    /// <summary>Reads <c>a</c>, <c>a[2]</c>, <c>a = b</c> or <c>a[2] = b</c> as a part of a declaration. Nothing else can be one.</summary>
    private GlslVariableSyntax? AsVariable(GlslExpression expression)
    {
        GlslExpression? value = null;
        if (expression is GlslBinaryExpression { Sign: GlslTokenKind.Assign } assignment)
            (expression, value) = (assignment.Left, assignment.Right);
        return expression switch
        {
            GlslNameExpression name => new GlslVariableSyntax(name.Position, name.Name, null, value),
            GlslIndexExpression { Index: GlslSequenceExpression { IsInParentheses: false } } => null,
            GlslIndexExpression { Operand: GlslNameExpression name, Index: var size } index when IsEs300 || value is null =>
                new GlslVariableSyntax(name.Position, name.Name, new GlslArraySyntax(index.Position, size), value),
            _ => null,
        };
    }

    /// <summary>Inside a function there is only <c>const</c>.</summary>
    private GlslQualifiers ParseLocalQualifiers()
    {
        GlslToken start = Current;
        GlslQualifiers qualifiers = ParseQualifiers();
        if (qualifiers is { Storage: not (GlslStorage.None or GlslStorage.Const) } or { Layout.Count: > 0 } or { Interpolation: not GlslInterpolation.None }
            or { IsCentroid: true } || (IsEs300 && qualifiers.IsInvariant))
        {
            _diagnostics.Error(start.Position, start.Text, "is only possible outside of functions");
        }

        return qualifiers;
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

    /// <summary>The labels can stand anywhere among the statements, as far as the grammar is concerned.</summary>
    private GlslSwitchStatement ParseSwitch()
    {
        Enter();
        GlslPosition position = Expect(GlslTokenKind.Switch).Position;
        Expect(GlslTokenKind.LeftParenthesis);
        GlslExpression value = ParseExpression();
        Expect(GlslTokenKind.RightParenthesis);
        if (Current.Kind != GlslTokenKind.LeftBrace)
            throw SyntaxError();
        GlslBlock body = ParseBlock();
        Leave();
        return new GlslSwitchStatement(position, value, body);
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

        GlslQualifiers qualifiers = ParseLocalQualifiers();
        GlslTypeSyntax type = ParseType();
        GlslToken name = Expect(GlslTokenKind.Identifier);
        Expect(GlslTokenKind.Assign);
        var variable = new GlslVariableSyntax(name.Position, name.Text, null, ParseAssignment());
        return new GlslCondition(null, new GlslVariableDeclaration(qualifiers.Position, qualifiers, type, [variable]));
    }
}
