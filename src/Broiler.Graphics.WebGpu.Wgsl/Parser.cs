using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>Makes a tree out of the source of a module, by the grammar of the specification.</summary>
/// <remarks>
/// After a mistake, the parser sees nothing but the end of the source. So each of its methods soon comes to an end, and the declaration with it. What they make
/// until then is dropped. Then it goes on with the next declaration. In this way, one mistake makes one problem, and the next one is found as well.
/// </remarks>
internal sealed partial class Parser
{
    /// <summary>How many blocks can be in each other, by the specification.</summary>
    private const int MostBlocks = 127;

    private readonly string _source;
    private readonly Token[] _tokens;
    private readonly Extensions _available;
    private readonly ProblemList _problems;

    // Most names come up again and again, and each of them is one string here.
    private readonly HashSet<string> _names = [];

    private int _index;
    private int _end;
    private int _blocks;
    private bool _isLost;
    private bool _isComplete = true;

    private Parser(string source, Extensions available, ProblemList problems)
    {
        _source = source;
        _available = available;
        _problems = problems;
        _tokens = Tokenizer.Read(source, problems);
    }

    /// <summary>The next token.</summary>
    private Token Current => _isLost ? _tokens[^1] : _tokens[_index];

    private TokenKind Kind => Current.Kind;

    /// <param name="available">What a module can enable, because the device has the features for it.</param>
    /// <returns>
    /// The module, or null if its source does not fit the grammar. It can have other problems, for example with attributes. But whoever goes on with it finds
    /// everything in its place.
    /// </returns>
    public static Module? Read(string source, Extensions available, ProblemList problems)
    {
        var parser = new Parser(source, available, problems);
        bool hasRightTokens = problems.Problems.Count == 0;
        Module module = parser.ReadModule();
        return hasRightTokens && parser._isComplete ? module : null;
    }

    private Module ReadModule()
    {
        var extensions = Extensions.None;
        var severities = new Dictionary<string, Severity>();
        var declarations = new List<Declaration>();
        var assertions = new List<ConstAssertStatement>();
        bool canHaveDirectives = true;
        while (Kind != TokenKind.End)
        {
            int first = _index;
            if (Kind is TokenKind.Enable or TokenKind.Requires or TokenKind.Diagnostic)
            {
                if (!canHaveDirectives)
                {
                    _problems.Add(Current.Start, Current.Length, $"Directives such as '{Vocabulary.GetText(Kind)}' have to come before everything else.");
                    _isComplete = false;
                }

                ReadDirective(ref extensions, severities);
            }
            else
            {
                canHaveDirectives = false;
                ReadGlobal(declarations, assertions);
            }

            if (_isLost)
                Recover(first);
        }

        return new Module(extensions, severities, [.. declarations], [.. assertions]);
    }

    /// <summary>After a mistake, goes to where the next declaration seems to begin.</summary>
    /// <param name="first">Where the one with the mistake has begun.</param>
    private void Recover(int first)
    {
        int mistake = _index, braces = 0;
        // What this one ends with. As long as nobody knows what it is, both a brace and a semicolon will do. But behind attributes, there has to be a keyword.
        TokenKind end = _tokens[first].Kind == TokenKind.Attr ? TokenKind.End : TokenKind.Unknown;
        bool isOver = false;
        _isLost = false;
        _isComplete = false;
        for (_index = first; Kind != TokenKind.End && !isOver; _index++)
        {
            bool isBehind = _index >= mistake;
            switch (Kind)
            {
                // These are only at the beginning of a declaration. If a brace is still open there, it was forgotten to close it.
                case TokenKind.Fn or TokenKind.Struct or TokenKind.Alias or TokenKind.Override or TokenKind.Enable or TokenKind.Requires when isBehind:
                // These can be in a function as well.
                case TokenKind.Var or TokenKind.Const or TokenKind.ConstAssert when isBehind && braces <= 0:
                    return;

                // Before the mistake, these tell what this is.
                case TokenKind.Fn or TokenKind.Struct:
                    end = TokenKind.BraceRight;
                    break;
                case TokenKind.Var or TokenKind.Const or TokenKind.ConstAssert or TokenKind.Override or TokenKind.Alias when braces == 0:
                    end = TokenKind.Semicolon;
                    break;

                case TokenKind.BraceLeft:
                    braces++;
                    break;
                case TokenKind.BraceRight:
                    isOver = --braces <= 0 && end is TokenKind.BraceRight or TokenKind.Unknown;
                    break;
                case TokenKind.Semicolon:
                    isOver = braces <= 0 && end is TokenKind.Semicolon or TokenKind.Unknown;
                    break;
            }
        }
    }

    /// <summary>Reads what can stand outside of functions.</summary>
    private void ReadGlobal(List<Declaration> declarations, List<ConstAssertStatement> assertions)
    {
        // After a mistake, there are often too many braces.
        if (TryTake(TokenKind.Semicolon) || (!_isComplete && TryTake(TokenKind.BraceRight)))
            return;

        int start = Current.Start;
        SyntaxAttribute[] attributes = ReadAttributes();
        switch (Kind)
        {
            case TokenKind.Fn:
                declarations.Add(ReadFunction(start, attributes));
                return;
            case TokenKind.Var or TokenKind.Override:
            case TokenKind.Const when attributes.Length == 0:
                declarations.Add(ReadVariable(start, attributes));
                Expect(TokenKind.Semicolon);
                return;
            case TokenKind.Struct when attributes.Length == 0:
                declarations.Add(ReadStruct());
                return;
            case TokenKind.Alias when attributes.Length == 0:
                declarations.Add(ReadAlias());
                Expect(TokenKind.Semicolon);
                return;
            case TokenKind.ConstAssert when attributes.Length == 0:
                assertions.Add(ReadConstAssert());
                Expect(TokenKind.Semicolon);
                return;
            default:
                Miss(attributes.Length == 0 ? "a declaration" : "'fn', 'var' or 'override' behind the attributes");
                return;
        }
    }

    private FunctionDeclaration ReadFunction(int start, SyntaxAttribute[] attributes)
    {
        CheckPlace(attributes, AttributePlaces.Function);
        Take();
        Name name = TakeName();
        Expect(TokenKind.ParenLeft);
        Parameter[] parameters = ReadList(TokenKind.ParenRight, ReadParameter);
        SyntaxAttribute[] returnAttributes = [];
        NameExpression? returnType = null;
        if (TryTake(TokenKind.Arrow))
        {
            returnAttributes = ReadAttributes();
            CheckPlace(returnAttributes, AttributePlaces.ReturnType);
            returnType = ReadType();
        }

        BlockStatement body = ReadBlock();
        return new FunctionDeclaration(attributes, name, parameters, returnAttributes, returnType, body, start, _end);
    }

    private Parameter ReadParameter()
    {
        int start = Current.Start;
        SyntaxAttribute[] attributes = ReadAttributes();
        CheckPlace(attributes, AttributePlaces.Parameter);
        Name name = TakeName();
        Expect(TokenKind.Colon);
        return new Parameter(attributes, name, ReadType(), start, _end);
    }

    private StructDeclaration ReadStruct()
    {
        int start = Take().Start;
        Name name = TakeName();
        Expect(TokenKind.BraceLeft);
        if (Kind == TokenKind.BraceRight)
            Miss("a member");
        StructMember[] members = ReadList(TokenKind.BraceRight, ReadMember);
        return new StructDeclaration(name, members, start, _end);
    }

    private StructMember ReadMember()
    {
        int start = Current.Start;
        SyntaxAttribute[] attributes = ReadAttributes();
        CheckPlace(attributes, AttributePlaces.Member);
        Name name = TakeName();
        Expect(TokenKind.Colon);
        return new StructMember(attributes, name, ReadType(), start, _end);
    }

    private AliasDeclaration ReadAlias()
    {
        int start = Take().Start;
        Name name = TakeName();
        Expect(TokenKind.Equal);
        return new AliasDeclaration(name, ReadType(), start, _end);
    }

    /// <summary>Reads the declaration of a variable or a value, without the semicolon behind it. It looks the same in and outside of functions.</summary>
    private VariableDeclaration ReadVariable(int start, SyntaxAttribute[] attributes)
    {
        VariableKind kind = Take().Kind switch
        {
            TokenKind.Const => VariableKind.Const,
            TokenKind.Override => VariableKind.Override,
            TokenKind.Let => VariableKind.Let,
            _ => VariableKind.Var,
        };
        CheckPlace(attributes, kind == VariableKind.Override ? AttributePlaces.Override : AttributePlaces.Variable);
        // Only var can have one. Behind the other words, the tokenizer sees no template list.
        Expression[] templateArguments = ReadTemplateList();
        Name name = TakeName();
        NameExpression? type = TryTake(TokenKind.Colon) ? ReadType() : null;
        Expression? initializer = null;
        if (TryTake(TokenKind.Equal))
            initializer = ReadExpression();
        else if (kind is VariableKind.Const or VariableKind.Let)
            Miss("'=' and a value");
        return new VariableDeclaration(kind, attributes, templateArguments, name, type, initializer, start, _end);
    }

    private ConstAssertStatement ReadConstAssert()
    {
        int start = Take().Start;
        return new ConstAssertStatement(ReadExpression(), start, _end);
    }

    /// <summary>Takes the next token, whatever it is.</summary>
    private Token Take()
    {
        Token token = Current;
        if (token.Kind != TokenKind.End)
        {
            _index++;
            _end = token.End;
        }

        return token;
    }

    private bool TryTake(TokenKind kind)
    {
        if (Kind != kind)
            return false;
        Take();
        return true;
    }

    /// <summary>Takes a keyword or a sign, which has to be there.</summary>
    private void Expect(TokenKind kind)
    {
        if (!TryTake(kind))
            Miss($"'{Vocabulary.GetText(kind)}'");
    }

    private Name TakeName()
    {
        Token token = Current;
        if (token.Kind != TokenKind.Identifier)
        {
            if (!_isLost)
            {
                Miss("a name");
                // If this is a keyword, it was most likely meant to be the name. So the next declaration does not begin with it.
                _index++;
            }

            return new Name("", token.Start);
        }

        Take();
        ReadOnlySpan<char> text = GetText(token);
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> names = _names.GetAlternateLookup<ReadOnlySpan<char>>();
        if (!names.TryGetValue(text, out string? name))
            _names.Add(name = text.ToString());
        return new Name(name, token.Start);
    }

    /// <summary>Reads things with commas between them, up to the sign that ends the list. Behind the last one, there can be a comma as well.</summary>
    private T[] ReadList<T>(TokenKind end, Func<T> read)
    {
        var items = new List<T>();
        while (Kind != end)
        {
            items.Add(read());
            if (!TryTake(TokenKind.Comma))
                break;
        }

        if (!TryTake(end))
            Miss($"',' or '{Vocabulary.GetText(end)}'");
        return [.. items];
    }

    private ReadOnlySpan<char> GetText(Token token) => _source.AsSpan(token.Start, token.Length);

    /// <summary>Reports that there should be something else.</summary>
    /// <param name="expected">What should be there.</param>
    private void Miss(string expected)
    {
        if (_isLost)
            return;

        Token found = Current;
        bool isKeyword = Vocabulary.FindKeyword(GetText(found)) != TokenKind.Identifier;
        string name = found.Kind == TokenKind.End ? "the end of the module" : ProblemList.Quote(GetText(found));
        // If the tokenizer has said already what is wrong with it, that is enough.
        if (!_problems.Problems.Any(problem => problem.Start == found.Start))
            _problems.Add(found.Start, found.Length, $"Expected {expected}, and found {(isKeyword ? "the keyword " : "")}{name}.");
        _isLost = true;
    }

    /// <summary>Reports a mistake that the grammar does not allow, but that says more than what is missing.</summary>
    private void Fail(int start, int end, string message)
    {
        if (!_isLost)
            _problems.Add(start, end - start, message);
        _isLost = true;
    }
}
