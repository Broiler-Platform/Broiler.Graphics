using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Carries out the directives of a shader, replaces its macros (GLSL ES 1.00, 3.4; GLSL ES 3.00, 3.5) and
/// hands out what is left, token by token. What the specification leaves open is done as browsers do it,
/// because that is what shaders were tested with.
/// </summary>
internal sealed class GlslPreprocessor
{
    private readonly GlslLimits _limits;
    private readonly GlslDiagnostics _diagnostics;
    private readonly GlslScanner _scanner;
    private readonly GlslMacroTable _macros;
    private readonly GlslMacroReader _reader;
    private readonly GlslVersion _newest;
    private readonly List<Condition> _conditions = [];

    private bool _hasContent;
    private bool _hasCode;
    private bool _hasEnded;
    private int _count;

    /// <param name="available">The extensions that the page has enabled on its context.</param>
    /// <param name="newest">The newest version of the language that the context knows.</param>
    public GlslPreprocessor(string source, GlslExtensions available, GlslVersion newest, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        if (source.Length > limits.SourceLength)
        {
            diagnostics.Error(new GlslPosition(0, 1), "", $"shader is longer than {limits.SourceLength} characters");
            source = "";
        }

        _newest = newest;
        _limits = limits;
        _diagnostics = diagnostics;
        _scanner = new GlslScanner(source, limits, diagnostics);
        _macros = new GlslMacroTable(limits, diagnostics);
        _reader = new GlslMacroReader(_macros, ReadText);
        Extensions = new GlslExtensionSet(available);

        _macros.AddBuiltIn("GL_ES", 1);
        _macros.AddBuiltIn("GL_FRAGMENT_PRECISION_HIGH", 1);
        _macros.AddBuiltIn("__VERSION__", (int)Version);
        _macros.AddBuiltIn("__LINE__", 0);
        _macros.AddBuiltIn("__FILE__", 0);
        foreach (string name in Extensions.AvailableNames)
            _macros.AddBuiltIn(name, 1);
    }

    /// <summary>The version of the shader. Final once the first token is out.</summary>
    public GlslVersion Version { get; private set; } = GlslVersion.Es100;

    /// <summary>What the directives so far say about extensions. Final once the last token is out.</summary>
    public GlslExtensionSet Extensions { get; }

    /// <summary>Where the shader asks for everything that leaves it to be invariant, or null.</summary>
    public GlslPosition? InvariantPragma { get; private set; }

    private bool IsSkipping => _conditions.Count > 0 && _conditions[^1].IsSkipping;

    /// <summary>
    /// The next token, with names sorted into keywords and others. After the last one comes
    /// <see cref="GlslTokenKind.EndOfFile"/>, however often one asks. Tokens that cannot be part of a
    /// shader are reported and left out.
    /// </summary>
    /// <exception cref="GlslStopException">Nothing after this place can be read.</exception>
    public GlslToken Next()
    {
        while (true)
        {
            GlslToken token = _reader.Next();
            if (token.Kind == GlslTokenKind.EndOfFile)
            {
                // The innermost condition is the one whose end was forgotten, or at least a good guess.
                if (!_hasEnded && _conditions.Count > 0)
                    _diagnostics.Error(_conditions[^1].Position, "#if", "condition has no #endif");
                _hasEnded = true;
                return token;
            }

            string? problem = ProblemWith(token);
            if (problem is not null)
            {
                _diagnostics.Error(token.Position, token.Text, problem);
                continue;
            }

            if (++_count > _limits.Tokens)
                throw _macros.Stop(token, $"shader has more than {_limits.Tokens} tokens");
            return token.Kind == GlslTokenKind.Identifier ? token with { Kind = GlslWords.KindOf(token.Text, Version) } : token;
        }
    }

    /// <summary>
    /// What makes a token impossible in a shader, or null. Characters are judged only here, when they
    /// have turned out to be part of the shader itself (WebGL 1.0, 6.21).
    /// </summary>
    private string? ProblemWith(GlslToken token) => token.Kind switch
    {
        GlslTokenKind.InvalidCharacter or GlslTokenKind.Hash => "character is not allowed in a shader",
        GlslTokenKind.InvalidNumber => "invalid number",
        GlslTokenKind.IntegerLiteral when Version == GlslVersion.Es100 && token.Text[^1] is 'u' or 'U' => "unsigned numbers need GLSL ES 3.00",
        GlslTokenKind.FloatLiteral when Version == GlslVersion.Es100 && token.Text[^1] is 'f' or 'F' => "the suffix f needs GLSL ES 3.00",
        _ => null,
    };

    /// <summary>
    /// The next token of the text that is not part of a directive and not inside a condition that does
    /// not hold. Directives are carried out on the way, even in the middle of a macro call.
    /// </summary>
    private GlslToken ReadText()
    {
        while (true)
        {
            GlslToken token = _scanner.Next();
            if (token.Kind == GlslTokenKind.EndOfFile)
                return token;
            if (token.Kind == GlslTokenKind.Hash && token.StartsLine)
            {
                CarryOut(_scanner.Next());
            }
            else if (token.Kind != GlslTokenKind.EndOfLine && !IsSkipping)
            {
                _hasContent = true;
                _hasCode = true;
                return token;
            }
        }
    }

    // ---- directives --------------------------------------------------------------------------------

    /// <param name="name">The token after the <c>#</c>.</param>
    private void CarryOut(GlslToken name)
    {
        if (name.EndsLine)
        {
            _hasContent = true;
            return;
        }

        string directive = name.Kind == GlslTokenKind.Identifier ? name.Text : "";
        switch (directive)
        {
            case "if": BeginCondition(name); return;
            case "ifdef": BeginCondition(name, whenDefined: true); return;
            case "ifndef": BeginCondition(name, whenDefined: false); return;
            case "elif": ElseIf(name); return;
            case "else": Else(name); return;
            case "endif": EndCondition(name); return;
        }

        if (IsSkipping)
        {
            SkipLine();
            return;
        }

        // #version is the one directive that asks whether anything came before it.
        bool isFirst = !_hasContent;
        _hasContent = true;
        switch (directive)
        {
            case "define": Define(); break;
            case "undef": Undefine(); break;
            case "error": Error(name); break;
            case "pragma": Pragma(); break;
            case "extension": Extension(name); break;
            case "version": ReadVersion(name, isFirst); break;
            case "line": Line(); break;
            default:
                _diagnostics.Error(name.Position, name.Text, "unknown directive");
                SkipLine(name);
                break;
        }
    }

    private void Define()
    {
        GlslToken name = _scanner.Next();
        if (!CheckMacroName(name))
            return;
        if (name.Text == "defined" || name.Text.StartsWith("GL_", StringComparison.Ordinal))
        {
            _diagnostics.Error(name.Position, name.Text, "name is reserved and cannot be a macro");
            SkipLine();
            return;
        }

        if (name.Text.Contains("__", StringComparison.Ordinal))
            _diagnostics.Warning(name.Position, name.Text, "names with two underscores in a row are reserved for the language");

        // The parenthesis starts a parameter list only if it follows the name directly.
        GlslToken token = _scanner.Next();
        Dictionary<string, int>? parameters = null;
        if (token.Kind == GlslTokenKind.LeftParenthesis && !token.FollowsSpace)
        {
            parameters = ReadParameters();
            if (parameters is null)
                return;
            token = _scanner.Next();
        }

        var body = new List<GlslToken>();
        for (; !token.EndsLine; token = _scanner.Next())
            body.Add(token with { StartsLine = false, FollowsSpace = token.FollowsSpace && body.Count > 0 });

        var macro = new GlslMacro(name.Text, parameters, body);
        if (!_macros.TryGet(name.Text, out GlslMacro? known))
            _macros.Set(macro);
        else if (!known.IsSameAs(macro))
            _diagnostics.Error(name.Position, name.Text, "macro is already defined in another way");
    }

    /// <summary>Reads up to the closing parenthesis. Answers null, with a message, if something is wrong.</summary>
    private Dictionary<string, int>? ReadParameters()
    {
        var parameters = new Dictionary<string, int>(StringComparer.Ordinal);
        for (GlslToken token = _scanner.Next(); token.Kind != GlslTokenKind.RightParenthesis; token = _scanner.Next())
        {
            if (token.Kind != GlslTokenKind.Identifier)
            {
                Unexpected(token);
                return null;
            }

            if (!parameters.TryAdd(token.Text, parameters.Count))
            {
                _diagnostics.Error(token.Position, token.Text, "macro has two parameters of this name");
                SkipLine();
                return null;
            }

            token = _scanner.Next();
            if (token.Kind == GlslTokenKind.RightParenthesis)
                break;
            if (token.Kind != GlslTokenKind.Comma)
            {
                Unexpected(token);
                return null;
            }
        }

        return parameters;
    }

    private void Undefine()
    {
        GlslToken name = _scanner.Next();
        if (!CheckMacroName(name))
            return;
        _macros.Remove(name.Text);
        ExpectEndOfLine();
    }

    /// <summary>What <c>#define</c> and <c>#undef</c> have in common.</summary>
    private bool CheckMacroName(GlslToken name)
    {
        if (name.Kind != GlslTokenKind.Identifier)
        {
            Unexpected(name);
            return false;
        }

        if (!_macros.TryGet(name.Text, out GlslMacro? macro) || (!macro.IsBuiltIn && !macro.IsCalled))
            return true;
        _diagnostics.Error(name.Position, name.Text, macro.IsBuiltIn ? "macro belongs to the language and cannot be changed" : "macro cannot be changed inside its own call");
        SkipLine();
        return false;
    }

    private void Error(GlslToken directive)
    {
        var text = new StringBuilder();
        for (GlslToken token = _scanner.Next(); !token.EndsLine; token = _scanner.Next())
        {
            if (token.FollowsSpace && text.Length > 0)
                text.Append(' ');
            text.Append(token.Text);
        }

        _diagnostics.Error(directive.Position, "#error", text.ToString());
    }

    /// <summary>
    /// The language knows <c>optimize</c> and <c>debug</c>, which change nothing here, and
    /// <c>STDGL invariant(all)</c>. Everything else is for somebody else and draws a warning.
    /// </summary>
    private void Pragma()
    {
        var tokens = new List<GlslToken>();
        for (GlslToken token = _scanner.Next(); !token.EndsLine; token = _scanner.Next())
            tokens.Add(token);
        if (tokens.Count == 0)
            return;

        GlslToken name = tokens[0];
        if (name.IsNamed("STDGL"))
        {
            if (InvariantPragma is null && tokens.Count == 5 && tokens[1].IsNamed("invariant") && tokens[2].Kind == GlslTokenKind.LeftParenthesis
                && tokens[3].IsNamed("all") && tokens[4].Kind == GlslTokenKind.RightParenthesis)
            {
                InvariantPragma = name.Position;
            }

            return;
        }

        bool isSwitch = (name.IsNamed("optimize") || name.IsNamed("debug")) && tokens.Count == 4 && tokens[1].Kind == GlslTokenKind.LeftParenthesis
            && tokens[2].Kind == GlslTokenKind.Identifier && tokens[3].Kind == GlslTokenKind.RightParenthesis;
        if (!isSwitch)
            _diagnostics.Warning(name.Position, name.Text, "unknown pragma");
        else if (!tokens[2].IsNamed("on") && !tokens[2].IsNamed("off"))
            _diagnostics.Error(tokens[2].Position, tokens[2].Text, "expected on or off");
    }

    private void Extension(GlslToken directive)
    {
        GlslToken name = _scanner.Next();
        if (name.Kind != GlslTokenKind.Identifier)
        {
            Unexpected(name);
            return;
        }

        GlslToken colon = _scanner.Next();
        if (colon.Kind != GlslTokenKind.Colon)
        {
            Unexpected(colon);
            return;
        }

        GlslToken word = _scanner.Next();
        GlslExtensionBehavior? asked = word.Kind != GlslTokenKind.Identifier ? null : word.Text switch
        {
            "disable" => GlslExtensionBehavior.Disable,
            "warn" => GlslExtensionBehavior.Warn,
            "enable" => GlslExtensionBehavior.Enable,
            "require" => GlslExtensionBehavior.Require,
            _ => null,
        };
        if (asked is not { } behavior)
        {
            Unexpected(word);
            return;
        }

        if (!ExpectEndOfLine())
            return;

        // The language wants this before any code. For GLSL ES 1.00, WebGL only insists on it for disable (WebGL
        // 1.0, 6.35; WebGL 2.0, 6.24).
        if (_hasCode && (behavior == GlslExtensionBehavior.Disable || Version == GlslVersion.Es300))
        {
            _diagnostics.Error(directive.Position, name.Text, $"an extension can only be {(behavior == GlslExtensionBehavior.Disable ? "disabled" : "enabled")} before any code");
            return;
        }

        if (_hasCode)
            _diagnostics.Warning(directive.Position, name.Text, "#extension should come before any code");

        if (name.Text == "all")
        {
            if (behavior is GlslExtensionBehavior.Enable or GlslExtensionBehavior.Require)
                _diagnostics.Error(name.Position, name.Text, "all extensions together can only be disabled or warned about");
            else
                Extensions.SetAll(behavior);
        }
        else if (!Extensions.TrySet(name.Text, behavior))
        {
            if (behavior == GlslExtensionBehavior.Require)
                _diagnostics.Error(name.Position, name.Text, "extension is not available");
            else
                _diagnostics.Warning(name.Position, name.Text, "extension is not available");
        }
    }

    /// <summary>
    /// Reads <c>#version 100</c> or <c>#version 300 es</c>. The second has to stand on the first line, and a line end
    /// with a backslash before it ends that, too (GLSL ES 3.00, 3.4).
    /// </summary>
    private void ReadVersion(GlslToken directive, bool isFirst)
    {
        if (!isFirst)
        {
            _diagnostics.Error(directive.Position, "#version", "must come before everything but comments and space");
            SkipLine();
            return;
        }

        GlslToken number = _scanner.Next();
        if (number.Kind != GlslTokenKind.IntegerLiteral)
        {
            Unexpected(number);
            return;
        }

        var version = GlslNumbers.TryReadInteger(number.Text, out uint value) ? (GlslVersion)value : 0;
        if (version is not (GlslVersion.Es100 or GlslVersion.Es300) || version > _newest)
        {
            // Nothing in a shader of another version is sure to mean the same, so this ends the work.
            _diagnostics.Error(number.Position, number.Text, _newest == GlslVersion.Es100 ? "a WebGL 1 shader has to be of version 100" : "a shader has to be of version 100 or 300 es");
            throw new GlslStopException();
        }

        if (version == GlslVersion.Es300)
        {
            GlslToken word = _scanner.Next();
            if (!word.IsNamed("es") || word.Position.Line != directive.Position.Line)
            {
                _diagnostics.Error(word.Position, word.Text, "expected \"es\" after the number, as in \"#version 300 es\"");
                throw new GlslStopException();
            }

            if (directive.Position.Line != 1)
                _diagnostics.Error(directive.Position, "#version", "\"#version 300 es\" must be on the first line");
            Version = version;
            _macros.AddBuiltIn("__VERSION__", (int)version);
        }

        ExpectEndOfLine();
    }

    /// <summary>
    /// <c>#line</c> gives the number of the line after it and, if there is a second expression, the
    /// number of the source string.
    /// </summary>
    private void Line()
    {
        GlslConditionReader reader = ReadExpressions(int.MaxValue);
        if (!reader.TryRead(out int line))
            return;

        int source = _scanner.Position.Source;
        if (!reader.AtEnd && !reader.TryRead(out source))
            return;
        if (!reader.AtEnd)
            _diagnostics.Error(reader.Current.Position, reader.Current.Text, "unexpected text after the numbers of #line");
        else
            _scanner.Position = new GlslPosition(source, line);
    }

    // ---- conditions --------------------------------------------------------------------------------

    private void BeginCondition(GlslToken directive)
    {
        if (IsSkipping)
        {
            BeginSkippedCondition(directive);
            return;
        }

        _hasContent = true;
        bool holds = ReadCondition();
        _conditions.Add(new Condition(directive.Position) { HasHeld = holds, IsSkipping = !holds });
    }

    private void BeginCondition(GlslToken directive, bool whenDefined)
    {
        if (IsSkipping)
        {
            BeginSkippedCondition(directive);
            return;
        }

        _hasContent = true;
        GlslToken name = _scanner.Next();
        bool holds = false;
        if (name.Kind != GlslTokenKind.Identifier)
        {
            Unexpected(name);
        }
        else
        {
            holds = _macros.TryGet(name.Text, out _) == whenDefined;
            ExpectEndOfLine();
        }

        _conditions.Add(new Condition(directive.Position) { HasHeld = holds, IsSkipping = !holds });
    }

    /// <summary>A condition inside a part that is left out. Only its end matters, so it is not read.</summary>
    private void BeginSkippedCondition(GlslToken directive)
    {
        SkipLine();
        _conditions.Add(new Condition(directive.Position) { IsInsideSkipped = true, IsSkipping = true });
    }

    private void ElseIf(GlslToken directive)
    {
        if (!TryGetOpenCondition(directive, out Condition? condition))
            return;
        if (condition.IsInsideSkipped || condition.HasHeld)
        {
            // An expression that cannot change anything is not read, so it may even be nonsense.
            condition.IsSkipping = true;
            SkipLine();
            return;
        }

        condition.HasHeld = ReadCondition();
        condition.IsSkipping = !condition.HasHeld;
    }

    private void Else(GlslToken directive)
    {
        if (!TryGetOpenCondition(directive, out Condition? condition))
            return;
        condition.HasElse = true;
        if (condition.IsInsideSkipped)
        {
            SkipLine();
            return;
        }

        condition.IsSkipping = condition.HasHeld;
        condition.HasHeld = true;
        ExpectEndOfLine();
    }

    private void EndCondition(GlslToken directive)
    {
        if (_conditions.Count == 0)
        {
            _diagnostics.Error(directive.Position, "#endif", "there is no #if that this belongs to");
            SkipLine();
            return;
        }

        _conditions.RemoveAt(_conditions.Count - 1);
        ExpectEndOfLine();
    }

    /// <summary>The condition that an <c>#elif</c> or <c>#else</c> goes on with, if it may.</summary>
    private bool TryGetOpenCondition(GlslToken directive, [NotNullWhen(true)] out Condition? condition)
    {
        condition = _conditions.Count > 0 ? _conditions[^1] : null;
        if (condition is { HasElse: false } or { IsInsideSkipped: true })
            return true;
        _diagnostics.Error(directive.Position, "#" + directive.Text, condition is null ? "there is no #if that this belongs to" : "an #else came before this");
        SkipLine();
        condition = null;
        return false;
    }

    private bool ReadCondition()
    {
        GlslConditionReader reader = ReadExpressions(uint.MaxValue);
        if (!reader.TryRead(out int value))
            return false;
        if (reader.AtEnd)
            return value != 0;
        _diagnostics.Error(reader.Current.Position, reader.Current.Text, "unexpected text after the condition");
        return false;
    }

    /// <summary>
    /// Reads the rest of the line for <c>#if</c>, <c>#elif</c> or <c>#line</c>. <c>defined</c> is
    /// answered first, because the name after it must not be replaced. If a macro brings up another
    /// <c>defined</c>, that is an error (WebGL 1.0, 6.34).
    /// </summary>
    private GlslConditionReader ReadExpressions(uint largest)
    {
        var line = new List<GlslToken>();
        GlslToken token = _scanner.Next();
        for (; !token.EndsLine; token = _scanner.Next())
        {
            if (!token.IsNamed("defined"))
            {
                line.Add(token);
                continue;
            }

            GlslToken name = _scanner.Next();
            bool hasParenthesis = name.Kind == GlslTokenKind.LeftParenthesis;
            if (hasParenthesis)
                name = _scanner.Next();
            GlslToken last = hasParenthesis && !name.EndsLine ? _scanner.Next() : name;
            if (name.Kind != GlslTokenKind.Identifier || (hasParenthesis && last.Kind != GlslTokenKind.RightParenthesis))
            {
                _diagnostics.Error(token.Position, "defined", "expected the name of a macro after this");
                token = last;
                if (token.EndsLine)
                    break;
                continue;
            }

            line.Add(new GlslToken(GlslTokenKind.IntegerLiteral, _macros.TryGet(name.Text, out _) ? "1" : "0", token.Position));
        }

        List<GlslToken> tokens = GlslMacroReader.Replace(_macros, line);
        foreach (GlslToken left in tokens)
        {
            if (left.IsNamed("defined"))
                _diagnostics.Error(left.Position, "defined", "must stand in the condition itself and not come out of a macro");
        }

        return new GlslConditionReader(tokens, token, largest, _limits, _diagnostics);
    }

    // ---- small helpers -----------------------------------------------------------------------------

    private void SkipLine()
    {
        while (!_scanner.Next().EndsLine)
        {
        }
    }

    /// <summary>Skips the rest of the line, of which <paramref name="last"/> has been read already.</summary>
    private void SkipLine(GlslToken last)
    {
        if (!last.EndsLine)
            SkipLine();
    }

    private void Unexpected(GlslToken token)
    {
        _diagnostics.Error(token.Position, token.Text, "unexpected in this directive");
        SkipLine(token);
    }

    private bool ExpectEndOfLine()
    {
        GlslToken token = _scanner.Next();
        if (token.EndsLine)
            return true;
        Unexpected(token);
        return false;
    }

    private sealed class Condition(GlslPosition position)
    {
        public GlslPosition Position { get; } = position;

        /// <summary>The whole condition stands in a part that is left out.</summary>
        public bool IsInsideSkipped { get; init; }

        /// <summary>The part being read is left out.</summary>
        public bool IsSkipping { get; set; }

        /// <summary>One of the parts has been used, so no later one can be.</summary>
        public bool HasHeld { get; set; }

        public bool HasElse { get; set; }
    }
}
