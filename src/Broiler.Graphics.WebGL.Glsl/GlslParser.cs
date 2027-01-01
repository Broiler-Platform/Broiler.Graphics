using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Builds the syntax tree of a shader by the grammar of GLSL ES 1.00 (specification, chapter 9).
/// <para>
/// The first syntax error ends the work, as it does in browsers: after it, everything would be a
/// guess. What was read before it stays in the tree, even the start of a function, so that it can still
/// be checked.
/// </para>
/// </summary>
internal sealed partial class GlslParser
{
    private const string NoArraysOfArrays = "arrays of arrays do not exist in this version of the language";

    private readonly GlslPreprocessor _preprocessor;
    private readonly GlslLimits _limits;
    private readonly GlslDiagnostics _diagnostics;

    private GlslToken? _following;
    private int _nesting;
    private bool _hasStopped;

    private GlslParser(GlslPreprocessor preprocessor, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        _preprocessor = preprocessor;
        _limits = limits;
        _diagnostics = diagnostics;
    }

    /// <summary>
    /// Reads a whole shader. Tokens are asked for as they are needed, so messages come in the order of
    /// the text, and nothing after a syntax error is looked at. Errors go to <paramref name="diagnostics"/>.
    /// </summary>
    public static GlslShaderSyntax Parse(GlslPreprocessor preprocessor, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var parser = new GlslParser(preprocessor, limits, diagnostics);
        var declarations = new List<GlslDeclaration>();
        try
        {
            parser.Take();
            while (parser.Current.Kind != GlslTokenKind.EndOfFile)
                declarations.Add(parser.ParseGlobalDeclaration());
        }
        catch (GlslStopException)
        {
            parser.End();
        }

        return new GlslShaderSyntax(declarations, preprocessor.Extensions, preprocessor.InvariantVaryings, parser.Current.Position, !parser._hasStopped);
    }

    // ---- reading tokens ----------------------------------------------------------------------------

    private GlslToken Current { get; set; }

    /// <summary>
    /// The kind of the token after the current one. It is read only when somebody asks, so that a
    /// message about it does not come before one about the current token.
    /// </summary>
    private GlslTokenKind NextKind => (_following ??= _preprocessor.Next()).Kind;

    private GlslToken Take()
    {
        GlslToken token = Current;
        Current = _following ?? _preprocessor.Next();
        _following = null;
        return token;
    }

    private bool TryTake(GlslTokenKind kind)
    {
        if (Current.Kind != kind)
            return false;
        Take();
        return true;
    }

    private GlslToken Expect(GlslTokenKind kind) => Current.Kind == kind ? Take() : throw SyntaxError();

    // ---- errors ------------------------------------------------------------------------------------

    private GlslStopException SyntaxError() => Stop(
        Current, Current.Kind == GlslTokenKind.ReservedWord ? "word is reserved for later versions of the language" : "syntax error");

    private GlslStopException Stop(GlslToken token, string message) => Stop(token.Position, token.Text, message);

    /// <summary>
    /// Reports what ends the work. Whatever is open after that has no proper end either, and nobody
    /// needs to be told.
    /// </summary>
    private GlslStopException Stop(GlslPosition position, string subject, string message)
    {
        if (!_hasStopped)
            _diagnostics.Error(position, subject, message);
        return new GlslStopException();
    }

    /// <summary>Makes the text end here, so that everything that is open comes to its end too.</summary>
    private void End()
    {
        _hasStopped = true;
        _following = null;
        Current = new GlslToken(GlslTokenKind.EndOfFile, "end of shader", Current.Position);
    }

    /// <summary>
    /// Goes one level deeper. Everything here that calls itself comes through this, so that a shader
    /// made of nothing but brackets runs into the limit and not out of stack.
    /// </summary>
    private void Enter()
    {
        if (!_limits.AllowsDepth(++_nesting))
            throw Stop(Current, "shader is nested too deeply");
    }

    private void Leave() => _nesting--;

    // ---- declarations ------------------------------------------------------------------------------

    private GlslDeclaration ParseGlobalDeclaration()
    {
        GlslToken start = Current;
        switch (start.Kind)
        {
            case GlslTokenKind.Precision:
                return ParsePrecision();
            case GlslTokenKind.Invariant when NextKind == GlslTokenKind.Identifier:
                return ParseInvariant();
        }

        // Here a name can only be a type. "Light;" declares nothing, but it is allowed like "float;".
        bool isTypeAlone = start.Kind == GlslTokenKind.Identifier && NextKind is GlslTokenKind.Semicolon or GlslTokenKind.Comma;
        if (!isTypeAlone && !StartsDeclaration())
            throw SyntaxError();

        (bool isInvariant, GlslStorage storage) = ParseStorage();
        GlslTypeSyntax type = ParseType();
        if (Current.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.LeftParenthesis)
        {
            if (isInvariant || storage != GlslStorage.None)
                _diagnostics.Error(start.Position, start.Text, "a function cannot have this in front of its type");
            return ParseFunction(type, canHaveBody: true);
        }

        return ParseVariables(start.Position, isInvariant, storage, type);
    }

    /// <summary>
    /// Whether a declaration starts here. A name does so only if another name follows, because then it
    /// can only be a type. Looking one token ahead is enough, so the parser need not know which names
    /// are structures.
    /// </summary>
    private bool StartsDeclaration()
    {
        GlslToken token = Current;
        return token.IsQualifier
            || token.Kind is GlslTokenKind.Struct or GlslTokenKind.Precision
            || (token.IsBuiltInType && NextKind != GlslTokenKind.LeftParenthesis)
            || (token.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.Identifier);
    }

    private GlslPrecisionDeclaration ParsePrecision()
    {
        GlslPosition position = Expect(GlslTokenKind.Precision).Position;
        if (Current.Kind is not (GlslTokenKind.Lowp or GlslTokenKind.Mediump or GlslTokenKind.Highp))
            throw SyntaxError();
        GlslTypeSyntax type = ParseType();
        Expect(GlslTokenKind.Semicolon);
        return new GlslPrecisionDeclaration(position, type);
    }

    private GlslInvariantDeclaration ParseInvariant()
    {
        GlslPosition position = Expect(GlslTokenKind.Invariant).Position;
        string name = Expect(GlslTokenKind.Identifier).Text;
        Expect(GlslTokenKind.Semicolon);
        return new GlslInvariantDeclaration(position, name);
    }

    /// <summary>
    /// Reads what may stand before the precision and the type: <c>const</c>, <c>attribute</c>,
    /// <c>uniform</c>, <c>varying</c> or <c>invariant varying</c>.
    /// </summary>
    private (bool IsInvariant, GlslStorage Storage) ParseStorage()
    {
        GlslToken invariant = Current;
        bool isInvariant = TryTake(GlslTokenKind.Invariant);
        GlslStorage storage = Current.Kind switch
        {
            GlslTokenKind.Const => GlslStorage.Const,
            GlslTokenKind.Attribute => GlslStorage.Attribute,
            GlslTokenKind.Uniform => GlslStorage.Uniform,
            GlslTokenKind.Varying => GlslStorage.Varying,
            _ => GlslStorage.None,
        };
        if (storage != GlslStorage.None)
            Take();
        if (isInvariant && storage != GlslStorage.Varying)
            _diagnostics.Error(invariant.Position, invariant.Text, "only a varying can be invariant");
        return (isInvariant, storage);
    }

    /// <summary>Reads a precision, if there is one, and a type.</summary>
    private GlslTypeSyntax ParseType()
    {
        GlslPrecision precision = Current.Kind switch
        {
            GlslTokenKind.Lowp => GlslPrecision.Low,
            GlslTokenKind.Mediump => GlslPrecision.Medium,
            GlslTokenKind.Highp => GlslPrecision.High,
            _ => GlslPrecision.None,
        };
        if (precision != GlslPrecision.None)
            Take();

        GlslToken token = Current;
        if (token.IsQualifier)
            throw Stop(token, "stands in the wrong place or twice; the order is invariant, storage, precision, type");
        if (token.Kind == GlslTokenKind.Struct)
            return ParseStructure(precision);
        if (!token.IsBuiltInType && token.Kind != GlslTokenKind.Identifier)
            throw SyntaxError();
        Take();
        return new GlslTypeSyntax(token.Position, precision, token.Kind, token.Text);
    }

    private GlslTypeSyntax ParseStructure(GlslPrecision precision)
    {
        GlslPosition position = Expect(GlslTokenKind.Struct).Position;
        string name = Current.Kind == GlslTokenKind.Identifier ? Take().Text : "";
        Expect(GlslTokenKind.LeftBrace);
        var fields = new List<GlslFieldSyntax>();
        do
        {
            if (Current.Kind == GlslTokenKind.Struct)
                throw Stop(Current, "a structure cannot be defined inside another one");
            if (Current.IsQualifier && Current.Kind is not (GlslTokenKind.Lowp or GlslTokenKind.Mediump or GlslTokenKind.Highp))
                throw Stop(Current, "a field cannot have this in front of its type");
            GlslTypeSyntax type = ParseType();

            // The size of an array stands after the name. But browsers also accept it after the type, and then it
            // is for all names that follow.
            GlslExpression? size = ParseArraySize();
            do
            {
                GlslToken field = Expect(GlslTokenKind.Identifier);
                if (size is not null && Current.Kind == GlslTokenKind.LeftBracket)
                    throw Stop(Current, NoArraysOfArrays);
                fields.Add(new GlslFieldSyntax(field.Position, type, field.Text, size ?? ParseArraySize()));
            }
            while (TryTake(GlslTokenKind.Comma));
            Expect(GlslTokenKind.Semicolon);
        }
        while (!TryTake(GlslTokenKind.RightBrace));
        return new GlslTypeSyntax(position, precision, GlslTokenKind.Struct, name, fields);
    }

    /// <summary>Reads <c>[size]</c>, if it is there. GLSL ES 1.00 has only arrays of one dimension and a given size.</summary>
    private GlslExpression? ParseArraySize()
    {
        if (!TryTake(GlslTokenKind.LeftBracket))
            return null;
        GlslExpression size = ParseConditional();
        Expect(GlslTokenKind.RightBracket);
        if (Current.Kind == GlslTokenKind.LeftBracket)
            throw Stop(Current, NoArraysOfArrays);
        return size;
    }

    /// <summary>
    /// Reads the variables of a declaration up to the semicolon. There may be none at all, and even
    /// <c>float, a;</c> is allowed.
    /// </summary>
    private GlslVariableDeclaration ParseVariables(GlslPosition position, bool isInvariant, GlslStorage storage, GlslTypeSyntax type)
    {
        var variables = new List<GlslVariableSyntax>();
        if (Current.Kind == GlslTokenKind.Identifier)
            variables.Add(ParseVariable());
        while (TryTake(GlslTokenKind.Comma))
            variables.Add(ParseVariable());
        Expect(GlslTokenKind.Semicolon);
        return new GlslVariableDeclaration(position, isInvariant, storage, type, variables);
    }

    private GlslVariableSyntax ParseVariable()
    {
        GlslToken name = Expect(GlslTokenKind.Identifier);
        GlslExpression? size = ParseArraySize();
        if (size is not null && Current.Kind == GlslTokenKind.Assign)
            throw Stop(Current, "an array cannot have an initial value in this version of the language");
        GlslExpression? initializer = TryTake(GlslTokenKind.Assign) ? ParseAssignment() : null;
        return new GlslVariableSyntax(name.Position, name.Text, size, initializer);
    }

    private GlslFunctionDeclaration ParseFunction(GlslTypeSyntax returnType, bool canHaveBody)
    {
        GlslToken name = Expect(GlslTokenKind.Identifier);
        Expect(GlslTokenKind.LeftParenthesis);
        var parameters = new List<GlslParameterSyntax>();
        if (Current.Kind == GlslTokenKind.Void && NextKind == GlslTokenKind.RightParenthesis)
            Take();
        if (Current.Kind != GlslTokenKind.RightParenthesis)
        {
            do
                parameters.Add(ParseParameter());
            while (TryTake(GlslTokenKind.Comma));
        }

        Expect(GlslTokenKind.RightParenthesis);
        GlslBlock? body = canHaveBody && Current.Kind == GlslTokenKind.LeftBrace ? ParseBlock() : null;
        if (body is null)
            Expect(GlslTokenKind.Semicolon);
        return new GlslFunctionDeclaration(name.Position, returnType, name.Text, parameters, body);
    }

    private GlslParameterSyntax ParseParameter()
    {
        GlslToken start = Current;
        GlslPosition position = start.Position;
        bool isConst = TryTake(GlslTokenKind.Const);
        GlslDirection direction = Current.Kind switch
        {
            GlslTokenKind.Out => GlslDirection.Out,
            GlslTokenKind.InOut => GlslDirection.InOut,
            _ => GlslDirection.In,
        };
        if (Current.Kind is GlslTokenKind.In or GlslTokenKind.Out or GlslTokenKind.InOut)
            Take();
        if (isConst && direction != GlslDirection.In)
            _diagnostics.Error(start.Position, start.Text, "only a parameter that goes in can be constant");

        if (Current.Kind == GlslTokenKind.Struct)
            throw Stop(Current, "a structure cannot be defined in a list of parameters");
        GlslTypeSyntax type = ParseType();

        // The size stands after the name. Without a name it follows the type, and browsers also accept
        // it there when a name comes after it.
        GlslExpression? size = ParseArraySize();
        string? name = null;
        if (Current.Kind == GlslTokenKind.Identifier)
        {
            GlslToken token = Take();
            (position, name) = (token.Position, token.Text);
            if (size is not null && Current.Kind == GlslTokenKind.LeftBracket)
                throw Stop(Current, NoArraysOfArrays);
            size ??= ParseArraySize();
        }

        return new GlslParameterSyntax(position, isConst, direction, type, name, size);
    }
}
