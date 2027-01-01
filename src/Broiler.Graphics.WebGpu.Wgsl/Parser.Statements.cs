using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

internal sealed partial class Parser
{
    // What a statement becomes that is not there. Nobody looks at it.
    private static readonly BreakStatement MissingStatement = new(0, 0);

    /// <summary>Reads statements in braces, with the attributes in front of them.</summary>
    private BlockStatement ReadBlock()
    {
        int start = Current.Start;
        return ReadBlock(start, ReadBlockAttributes());
    }

    private BlockStatement ReadBlock(int start, SyntaxAttribute[] attributes)
    {
        BeginBlock();
        Statement[] statements = ReadStatements();
        EndBlock();
        return new BlockStatement(attributes, statements, start, _end);
    }

    private void BeginBlock()
    {
        Token brace = Current;
        Expect(TokenKind.BraceLeft);
        // The body of the function itself does not count.
        if (++_blocks > MostBlocks + 1)
            Fail(brace.Start, brace.End, $"This block is in too many others. There can be {MostBlocks} in each other.");
    }

    private void EndBlock()
    {
        _blocks--;
        if (Kind == TokenKind.Continuing)
            Fail(Current.Start, Current.End, "'continuing' can only be at the end of a loop.");
        else if (IsAtBreakIf())
            Fail(Current.Start, _tokens[_index + 1].End, "'break if' can only be at the end of the block behind 'continuing'.");
        else
            Expect(TokenKind.BraceRight);
    }

    private Statement[] ReadStatements()
    {
        var statements = new List<Statement>();
        while (Kind is not (TokenKind.BraceRight or TokenKind.Continuing or TokenKind.End) && !IsAtBreakIf())
        {
            if (!TryTake(TokenKind.Semicolon))
                statements.Add(ReadStatement());
        }

        return [.. statements];
    }

    /// <summary>Whether <c>break if</c> comes next, which is only at the end of the last part of a loop.</summary>
    private bool IsAtBreakIf() => Kind == TokenKind.Break && _tokens[_index + 1].Kind == TokenKind.If;

    private Statement ReadStatement()
    {
        int start = Current.Start;
        switch (Kind)
        {
            case TokenKind.Attr or TokenKind.BraceLeft or TokenKind.If or TokenKind.Switch or TokenKind.Loop or TokenKind.For or TokenKind.While:
                return ReadStatementWithBlocks(start, ReadAttributes());

            case TokenKind.Break:
                Take();
                return End(new BreakStatement(start, _end));
            case TokenKind.Continue:
                Take();
                return End(new ContinueStatement(start, _end));
            case TokenKind.Discard:
                Take();
                return End(new DiscardStatement(start, _end));
            case TokenKind.Return:
                Take();
                Expression? value = Kind == TokenKind.Semicolon ? null : ReadExpression();
                return End(new ReturnStatement(value, start, _end));
            case TokenKind.ConstAssert:
                return End(ReadConstAssert());
            default:
                return End(ReadSimpleStatement(canDeclare: true));
        }
    }

    /// <summary>Takes the semicolon behind a statement.</summary>
    private Statement End(Statement statement)
    {
        Expect(TokenKind.Semicolon);
        return statement;
    }

    private Statement ReadStatementWithBlocks(int start, SyntaxAttribute[] attributes)
    {
        if (Kind is not (TokenKind.BraceLeft or TokenKind.If or TokenKind.Switch or TokenKind.Loop or TokenKind.For or TokenKind.While))
        {
            Miss("a block, 'if', 'switch', 'loop', 'for' or 'while' behind the attributes");
            return MissingStatement;
        }

        CheckPlace(attributes, AttributePlaces.Statement);
        switch (Kind)
        {
            case TokenKind.BraceLeft:
                return ReadBlock(start, attributes);
            case TokenKind.If:
                return ReadIf(start, attributes);
            case TokenKind.Switch:
                return ReadSwitch(start, attributes);
            case TokenKind.Loop:
                return ReadLoop(start, attributes);
            case TokenKind.For:
                return ReadFor(start, attributes);
            default:
                Take();
                return new WhileStatement(attributes, ReadExpression(), ReadBlock(), start, _end);
        }
    }

    private IfStatement ReadIf(int start, SyntaxAttribute[] attributes)
    {
        var clauses = new List<IfClause>();
        BlockStatement? otherwise = null;
        while (true)
        {
            Take();
            clauses.Add(new IfClause(ReadExpression(), ReadBlock()));
            if (!TryTake(TokenKind.Else))
                break;
            if (Kind != TokenKind.If)
            {
                otherwise = ReadBlock();
                break;
            }
        }

        return new IfStatement(attributes, [.. clauses], otherwise, start, _end);
    }

    private SwitchStatement ReadSwitch(int start, SyntaxAttribute[] attributes)
    {
        Take();
        Expression selector = ReadExpression();
        SyntaxAttribute[] bodyAttributes = ReadBlockAttributes();
        Expect(TokenKind.BraceLeft);
        var clauses = new List<SwitchClause>();
        do
            clauses.Add(ReadSwitchClause());
        while (Kind is TokenKind.Case or TokenKind.Default);
        Expect(TokenKind.BraceRight);
        return new SwitchStatement(attributes, selector, bodyAttributes, [.. clauses], start, _end);
    }

    private SwitchClause ReadSwitchClause()
    {
        int start = Current.Start;
        var selectors = new List<SwitchSelector>();
        if (Kind == TokenKind.Default)
        {
            selectors.Add(ReadSelector());
        }
        else if (TryTake(TokenKind.Case))
        {
            do
                selectors.Add(ReadSelector());
            while (TryTake(TokenKind.Comma) && Kind is not (TokenKind.Colon or TokenKind.BraceLeft or TokenKind.Attr));
        }
        else
        {
            Miss("'case' or 'default'");
        }

        TryTake(TokenKind.Colon);
        return new SwitchClause([.. selectors], ReadBlock(), start, _end);
    }

    private SwitchSelector ReadSelector()
    {
        int start = Current.Start;
        Expression? value = TryTake(TokenKind.Default) ? null : ReadExpression();
        return new SwitchSelector(value, start, _end);
    }

    private LoopStatement ReadLoop(int start, SyntaxAttribute[] attributes)
    {
        Take();
        int bodyStart = Current.Start;
        SyntaxAttribute[] bodyAttributes = ReadBlockAttributes();
        BeginBlock();
        Statement[] statements = ReadStatements();
        ContinuingClause? continuing = Kind == TokenKind.Continuing ? ReadContinuing() : null;
        EndBlock();
        return new LoopStatement(attributes, new BlockStatement(bodyAttributes, statements, bodyStart, _end), continuing, start, _end);
    }

    private ContinuingClause ReadContinuing()
    {
        int start = Take().Start, bodyStart = Current.Start;
        SyntaxAttribute[] attributes = ReadBlockAttributes();
        BeginBlock();
        Statement[] statements = ReadStatements();
        Expression? condition = null;
        if (IsAtBreakIf())
        {
            Take();
            Take();
            condition = ReadExpression();
            Expect(TokenKind.Semicolon);
        }

        EndBlock();
        return new ContinuingClause(new BlockStatement(attributes, statements, bodyStart, _end), condition, start, _end);
    }

    private ForStatement ReadFor(int start, SyntaxAttribute[] attributes)
    {
        Take();
        Expect(TokenKind.ParenLeft);
        Statement? initializer = Kind == TokenKind.Semicolon ? null : ReadSimpleStatement(canDeclare: true);
        Expect(TokenKind.Semicolon);
        Expression? condition = Kind == TokenKind.Semicolon ? null : ReadExpression();
        Expect(TokenKind.Semicolon);
        Statement? update = Kind == TokenKind.ParenRight ? null : ReadSimpleStatement(canDeclare: false);
        Expect(TokenKind.ParenRight);
        return new ForStatement(attributes, initializer, condition, update, ReadBlock(), start, _end);
    }

    /// <summary>Reads a statement that can stand in the head of a <c>for</c> loop as well: a declaration, an assignment or a call. It has no semicolon yet.</summary>
    private Statement ReadSimpleStatement(bool canDeclare)
    {
        int start = Current.Start;
        switch (Kind)
        {
            case TokenKind.Var or TokenKind.Let or TokenKind.Const when canDeclare:
                return new DeclarationStatement(ReadVariable(start, []));
            case TokenKind.Underscore:
                Take();
                Expect(TokenKind.Equal);
                return new AssignmentStatement(null, null, ReadExpression(), start, _end);
            case TokenKind.Identifier or TokenKind.ParenLeft or TokenKind.Star or TokenKind.And or TokenKind.AndAnd:
                break;
            default:
                Miss("a statement");
                return MissingStatement;
        }

        bool isNameFirst = Kind == TokenKind.Identifier;
        Expression target = ReadUnary();
        CheckHeight(target);
        TokenKind sign = Kind;
        TokenKind? joined = sign switch
        {
            TokenKind.PlusEqual => TokenKind.Plus,
            TokenKind.MinusEqual => TokenKind.Minus,
            TokenKind.TimesEqual => TokenKind.Star,
            TokenKind.DivisionEqual => TokenKind.ForwardSlash,
            TokenKind.ModuloEqual => TokenKind.Modulo,
            TokenKind.AndEqual => TokenKind.And,
            TokenKind.OrEqual => TokenKind.Or,
            TokenKind.XorEqual => TokenKind.Xor,
            TokenKind.ShiftLeftAssign => TokenKind.ShiftLeft,
            TokenKind.ShiftRightAssign => TokenKind.ShiftRight,
            _ => null,
        };
        if (joined is null && sign is not (TokenKind.Equal or TokenKind.PlusPlus or TokenKind.MinusMinus))
        {
            if (isNameFirst && target is CallExpression call)
                return new CallStatement(call);
            Miss("an assignment");
            return MissingStatement;
        }

        if (!IsAssignable(target))
            Fail(target.Start, target.End, "Nothing can be assigned to this.");
        Take();
        if (sign is TokenKind.PlusPlus or TokenKind.MinusMinus)
            return new IncrementStatement(target, sign == TokenKind.MinusMinus, start, _end);
        return new AssignmentStatement(target, joined, ReadExpression(), start, _end);
    }

    /// <summary>Whether something is written like a place in memory. If it really is one, shows only when the types are known.</summary>
    private static bool IsAssignable(Expression target)
    {
        while (true)
        {
            switch (target)
            {
                case IndexExpression index:
                    target = index.Container;
                    break;
                case MemberExpression member:
                    target = member.Container;
                    break;
                case UnaryExpression { Sign: TokenKind.Star or TokenKind.And } unary:
                    target = unary.Operand;
                    break;
                default:
                    return target is CallExpression or NameExpression { TemplateArguments.Length: 0 };
            }
        }
    }
}
