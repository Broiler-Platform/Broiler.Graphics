using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Builds the syntax tree of a shader by the grammar of its version (GLSL ES 1.00 and 3.00, chapter 9).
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

    /// <summary>Tokens that were looked at before it is their turn. The next one is at <see cref="_nextFollowing"/>.</summary>
    private readonly List<GlslToken> _following = [];
    private int _nextFollowing;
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

        return new GlslShaderSyntax(
            preprocessor.Version, declarations, preprocessor.Extensions, preprocessor.InvariantPragma, parser.Current.Position, !parser._hasStopped);
    }

    private bool IsEs300 => _preprocessor.Version == GlslVersion.Es300;

    // ---- reading tokens ----------------------------------------------------------------------------

    private GlslToken Current { get; set; }

    /// <summary>
    /// The kind of the token after the current one. It is read only when somebody asks, so that a
    /// message about it does not come before one about the current token.
    /// </summary>
    private GlslTokenKind NextKind => KindAt(1);

    /// <summary>The kind of a token further on. The one after the current token has the distance 1.</summary>
    private GlslTokenKind KindAt(int distance)
    {
        int index = _nextFollowing + distance - 1;
        while (index >= _following.Count)
            _following.Add(_preprocessor.Next());
        return _following[index].Kind;
    }

    private GlslToken Take()
    {
        GlslToken token = Current;
        if (_nextFollowing < _following.Count)
        {
            Current = _following[_nextFollowing++];
        }
        else
        {
            _following.Clear();
            _nextFollowing = 0;
            Current = _preprocessor.Next();
        }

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
        _following.Clear();
        _nextFollowing = 0;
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
        bool isTypeAlone = start.Kind == GlslTokenKind.Identifier
            && (NextKind is GlslTokenKind.Semicolon or GlslTokenKind.Comma || (IsEs300 && NextKind == GlslTokenKind.LeftBracket));
        if (!isTypeAlone && !StartsDeclaration())
            throw SyntaxError();

        GlslQualifiers qualifiers = ParseQualifiers();
        if (IsEs300 && !qualifiers.IsEmpty)
        {
            // Browsers accept a precision before these two. It means nothing.
            if (Current.IsPrecision && (NextKind == GlslTokenKind.Semicolon || (NextKind == GlslTokenKind.Identifier && KindAt(2) == GlslTokenKind.LeftBrace)))
                Take();
            if (TryTake(GlslTokenKind.Semicolon))
                return new GlslLayoutDeclaration(qualifiers);
            if (Current.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.LeftBrace)
                return ParseUniformBlock(qualifiers);
            if (Current.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.LeftBracket && KindAfterBrackets() == GlslTokenKind.LeftBrace)
            {
                Take();
                throw Stop(Current, "the size of an array of blocks stands at its end, after the name that the shader uses");
            }
        }

        GlslTypeSyntax type = ParseType();
        if (Current.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.LeftParenthesis)
        {
            if (!qualifiers.IsEmpty)
                _diagnostics.Error(start.Position, start.Text, "a function cannot have this in front of its type");
            return ParseFunction(type, canHaveBody: true);
        }

        return ParseVariables(qualifiers, type);
    }

    /// <summary>
    /// Whether a declaration starts here. A name does so only if another name follows, because then it
    /// can only be a type. So the parser need not know which names are structures.
    /// </summary>
    private bool StartsDeclaration()
    {
        GlslToken token = Current;
        if (token.IsQualifier || token.Kind is GlslTokenKind.Struct or GlslTokenKind.Precision)
            return true;
        if (!token.IsBuiltInType && token.Kind != GlslTokenKind.Identifier)
            return false;
        GlslTokenKind next = IsEs300 && NextKind == GlslTokenKind.LeftBracket ? KindAfterBrackets() : NextKind;
        return token.IsBuiltInType ? next != GlslTokenKind.LeftParenthesis : next == GlslTokenKind.Identifier;
    }

    /// <summary>
    /// What comes after the brackets that follow the current token. This tells <c>Light[2] a;</c> from
    /// <c>lights[2] = a;</c> and <c>float[2] a;</c> from <c>float[2](a, b);</c>.
    /// </summary>
    private GlslTokenKind KindAfterBrackets()
    {
        int open = 0;
        for (int distance = 1; ; distance++)
        {
            switch (KindAt(distance))
            {
                case GlslTokenKind.LeftBracket:
                    open++;
                    break;
                case GlslTokenKind.RightBracket when --open == 0:
                    return KindAt(distance + 1);
                case GlslTokenKind.EndOfFile or GlslTokenKind.Semicolon:
                    return GlslTokenKind.EndOfFile;
            }
        }
    }

    private GlslPrecisionDeclaration ParsePrecision()
    {
        GlslPosition position = Expect(GlslTokenKind.Precision).Position;
        if (!Current.IsPrecision)
            throw SyntaxError();
        GlslTypeSyntax type = ParseType();
        Expect(GlslTokenKind.Semicolon);
        return new GlslPrecisionDeclaration(position, type);
    }

    private GlslInvariantDeclaration ParseInvariant()
    {
        GlslPosition position = Expect(GlslTokenKind.Invariant).Position;
        var names = new List<GlslNameExpression>();
        do
            names.Add(ParseName());
        while (TryTake(GlslTokenKind.Comma));
        Expect(GlslTokenKind.Semicolon);
        return new GlslInvariantDeclaration(position, names);
    }

    private GlslNameExpression ParseName()
    {
        GlslToken name = Expect(GlslTokenKind.Identifier);
        return new GlslNameExpression(name.Position, name.Text);
    }

    // ---- qualifiers --------------------------------------------------------------------------------

    private GlslQualifiers ParseQualifiers() => IsEs300 ? ParseQualifiersOfEs300() : ParseQualifiersOfEs100();

    /// <summary>
    /// Reads what may stand before the precision and the type: <c>const</c>, <c>attribute</c>,
    /// <c>uniform</c>, <c>varying</c> or <c>invariant varying</c>.
    /// </summary>
    private GlslQualifiers ParseQualifiersOfEs100()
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
        return new GlslQualifiers(invariant.Position, storage) { IsInvariant = isInvariant };
    }

    /// <summary>
    /// Reads the same in GLSL ES 3.00, where there is more of it, such as <c>layout(location = 1) in</c> or
    /// <c>invariant flat centroid out</c>. The order is fixed (4.7). Whether it all goes together is for the checker to say.
    /// </summary>
    private GlslQualifiers ParseQualifiersOfEs300()
    {
        GlslToken start = Current;
        IReadOnlyList<GlslLayoutSyntax> layout = Current.Kind == GlslTokenKind.Layout ? ParseLayout() : [];
        bool isInvariant = TryTake(GlslTokenKind.Invariant);
        GlslInterpolation interpolation = Current.Kind switch
        {
            GlslTokenKind.Smooth => GlslInterpolation.Smooth,
            GlslTokenKind.Flat => GlslInterpolation.Flat,
            _ => GlslInterpolation.None,
        };
        if (interpolation != GlslInterpolation.None)
            Take();
        bool isCentroid = TryTake(GlslTokenKind.Centroid);
        GlslStorage storage = Current.Kind switch
        {
            GlslTokenKind.Const => GlslStorage.Const,
            GlslTokenKind.Uniform => GlslStorage.Uniform,
            GlslTokenKind.In => GlslStorage.In,
            GlslTokenKind.Out => GlslStorage.Out,
            _ => GlslStorage.None,
        };
        if (storage != GlslStorage.None)
            Take();
        return new GlslQualifiers(start.Position, storage) { Layout = layout, IsInvariant = isInvariant, Interpolation = interpolation, IsCentroid = isCentroid };
    }

    /// <summary>Reads <c>layout(std140, row_major)</c>.</summary>
    private List<GlslLayoutSyntax> ParseLayout()
    {
        Expect(GlslTokenKind.Layout);
        Expect(GlslTokenKind.LeftParenthesis);
        var items = new List<GlslLayoutSyntax>();
        do
        {
            GlslToken name = Expect(GlslTokenKind.Identifier);
            string? value = TryTake(GlslTokenKind.Assign) ? Expect(GlslTokenKind.IntegerLiteral).Text : null;
            items.Add(new GlslLayoutSyntax(name.Position, name.Text, value));
        }
        while (TryTake(GlslTokenKind.Comma));
        Expect(GlslTokenKind.RightParenthesis);
        return items;
    }

    // ---- types -------------------------------------------------------------------------------------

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
        {
            string order = IsEs300 ? "layout or invariant, flat or smooth, centroid, storage, precision, type" : "invariant, storage, precision, type";
            throw Stop(token, $"stands in the wrong place or twice; the order is {order}");
        }

        if (token.Kind == GlslTokenKind.Struct)
            return ParseStructure(precision);
        if (!token.IsBuiltInType && token.Kind != GlslTokenKind.Identifier)
            throw SyntaxError();
        Take();
        return new GlslTypeSyntax(token.Position, precision, token.Kind, token.Text) { Array = IsEs300 ? ParseArray() : null };
    }

    private GlslTypeSyntax ParseStructure(GlslPrecision precision)
    {
        GlslPosition position = Expect(GlslTokenKind.Struct).Position;
        string name = Current.Kind == GlslTokenKind.Identifier ? Take().Text : "";
        List<GlslFieldSyntax> fields = ParseFields(isBlock: false);
        return new GlslTypeSyntax(position, precision, GlslTokenKind.Struct, name, fields) { Array = IsEs300 ? ParseArray() : null };
    }

    /// <summary>Reads what stands between the braces of a structure or of a block of uniforms.</summary>
    private List<GlslFieldSyntax> ParseFields(bool isBlock)
    {
        Expect(GlslTokenKind.LeftBrace);
        var fields = new List<GlslFieldSyntax>();
        do
        {
            GlslToken start = Current;
            GlslQualifiers qualifiers = isBlock ? ParseQualifiers() : new GlslQualifiers(start.Position);
            if (Current.Kind == GlslTokenKind.Struct)
                throw Stop(Current, isBlock ? "a structure cannot be defined inside a block" : "a structure cannot be defined inside another one");
            if (!isBlock && start.IsQualifier && !start.IsPrecision)
                throw Stop(start, "a field cannot have this in front of its type");
            if (Current.Kind == GlslTokenKind.Identifier && NextKind == GlslTokenKind.LeftBrace)
                throw Stop(Current, "there can be no block inside another one");

            // The size of an array stands after the name. GLSL ES 3.00 also has it after the type, and then it is for
            // all names that follow. Browsers accept this in both versions.
            GlslTypeSyntax type = ParseType();
            if (!IsEs300 && Current.Kind == GlslTokenKind.LeftBracket)
                type = new GlslTypeSyntax(type.Position, type.Precision, type.Keyword, type.Name) { Array = ParseArray() };
            do
            {
                GlslToken field = Expect(GlslTokenKind.Identifier);
                fields.Add(new GlslFieldSyntax(field.Position, qualifiers, type, field.Text, ParseArrayAfterName(type)));
            }
            while (TryTake(GlslTokenKind.Comma));
            Expect(GlslTokenKind.Semicolon);
        }
        while (!TryTake(GlslTokenKind.RightBrace));
        return fields;
    }

    /// <summary>Reads a block of uniforms, the qualifiers of which have been read.</summary>
    private GlslBlockDeclaration ParseUniformBlock(GlslQualifiers qualifiers)
    {
        GlslToken name = Expect(GlslTokenKind.Identifier);
        List<GlslFieldSyntax> fields = ParseFields(isBlock: true);
        GlslNameExpression? instance = Current.Kind == GlslTokenKind.Identifier ? ParseName() : null;
        GlslArraySyntax? array = instance is null ? null : ParseArray();
        Expect(GlslTokenKind.Semicolon);
        return new GlslBlockDeclaration(name.Position, qualifiers, name.Text, fields, instance, array);
    }

    /// <summary>
    /// Reads <c>[size]</c>, if it is there, or in GLSL ES 3.00 <c>[]</c>. Both versions have only arrays of one dimension.
    /// </summary>
    private GlslArraySyntax? ParseArray()
    {
        GlslToken bracket = Current;
        if (!TryTake(GlslTokenKind.LeftBracket))
            return null;
        GlslExpression? size = IsEs300 && Current.Kind == GlslTokenKind.RightBracket ? null : ParseConditional();
        Expect(GlslTokenKind.RightBracket);
        if (Current.Kind == GlslTokenKind.LeftBracket)
            throw Stop(Current, NoArraysOfArrays);
        return new GlslArraySyntax(bracket.Position, size);
    }

    /// <summary>Reads the same after a name, where it cannot be if the type is an array already.</summary>
    private GlslArraySyntax? ParseArrayAfterName(GlslTypeSyntax type) =>
        type.Array is not null && Current.Kind == GlslTokenKind.LeftBracket ? throw Stop(Current, NoArraysOfArrays) : ParseArray();

    // ---- variables and functions -------------------------------------------------------------------

    /// <summary>
    /// Reads the variables of a declaration up to the semicolon. There may be none at all, and even
    /// <c>float, a;</c> is allowed.
    /// </summary>
    private GlslVariableDeclaration ParseVariables(GlslQualifiers qualifiers, GlslTypeSyntax type)
    {
        var variables = new List<GlslVariableSyntax>();
        bool startsEmpty = Current.Kind == GlslTokenKind.Comma;
        if (Current.Kind == GlslTokenKind.Identifier)
            variables.Add(ParseVariable(type));
        while (TryTake(GlslTokenKind.Comma))
            variables.Add(ParseVariable(type));
        Expect(GlslTokenKind.Semicolon);
        return new GlslVariableDeclaration(qualifiers.Position, qualifiers, type, variables) { StartsEmpty = startsEmpty };
    }

    private GlslVariableSyntax ParseVariable(GlslTypeSyntax type)
    {
        GlslToken name = Expect(GlslTokenKind.Identifier);
        GlslArraySyntax? array = ParseArrayAfterName(type);
        if (!IsEs300 && array is not null && Current.Kind == GlslTokenKind.Assign)
            throw Stop(Current, "an array cannot have an initial value in this version of the language");
        GlslExpression? initializer = TryTake(GlslTokenKind.Assign) ? ParseAssignment() : null;
        return new GlslVariableSyntax(name.Position, name.Text, array, initializer);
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

        // The size stands after the name. Without a name it follows the type, and browsers also accept
        // it there when a name comes after it.
        GlslTypeSyntax type = ParseType();
        if (!IsEs300 && Current.Kind == GlslTokenKind.LeftBracket)
            type = new GlslTypeSyntax(type.Position, type.Precision, type.Keyword, type.Name) { Array = ParseArray() };
        if (Current.Kind != GlslTokenKind.Identifier)
            return new GlslParameterSyntax(position, isConst, direction, type, null, null);
        GlslToken name = Take();
        return new GlslParameterSyntax(name.Position, isConst, direction, type, name.Text, ParseArrayAfterName(type));
    }
}
