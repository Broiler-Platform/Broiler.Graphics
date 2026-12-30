using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>A macro as <c>#define</c> made it, or one that every shader starts with.</summary>
/// <param name="parameters">The parameters and their places. Null for a macro without a parameter list.
/// An empty list is something else: such a macro is replaced only where parentheses follow it.</param>
internal sealed class GlslMacro(string name, IReadOnlyDictionary<string, int>? parameters, IReadOnlyList<GlslToken> body, bool isBuiltIn = false)
{
    public string Name { get; } = name;

    public IReadOnlyDictionary<string, int>? Parameters { get; } = parameters;

    public IReadOnlyList<GlslToken> Body { get; } = body;

    /// <summary>Such a macro can be neither defined again nor taken away.</summary>
    public bool IsBuiltIn { get; } = isBuiltIn;

    /// <summary>The body is being read right now, so the name stands for itself (C++, "rescanning").</summary>
    public bool IsActive { get; set; }

    /// <summary>The arguments of a call are being read right now.</summary>
    public bool IsCalled { get; set; }

    /// <summary>
    /// Whether two definitions are the same: the same parameter names, and the same tokens with space
    /// in the same places. How much space, and which kind, does not matter.
    /// </summary>
    public bool IsSameAs(GlslMacro other)
    {
        if ((Parameters is null) != (other.Parameters is null) || Body.Count != other.Body.Count)
            return false;

        if (Parameters is not null && other.Parameters is not null)
        {
            if (Parameters.Count != other.Parameters.Count)
                return false;
            foreach ((string parameter, int index) in Parameters)
            {
                if (!other.Parameters.TryGetValue(parameter, out int otherIndex) || index != otherIndex)
                    return false;
            }
        }

        for (int i = 0; i < Body.Count; i++)
        {
            GlslToken mine = Body[i];
            GlslToken theirs = other.Body[i];
            if (mine.Kind != theirs.Kind || mine.Text != theirs.Text || mine.FollowsSpace != theirs.FollowsSpace)
                return false;
        }

        return true;
    }
}

/// <summary>
/// Reads tokens and replaces macros in them, as C++ does. The tokens come from the text of the shader
/// or, for the arguments of a call and for the conditions of <c>#if</c>, from a list.
/// <para>
/// The work is counted. A short chain of macros, each naming the one before it twice, would otherwise
/// describe more tokens than fit into memory.
/// </para>
/// </summary>
internal sealed class GlslMacroReader
{
    private readonly GlslMacroTable _table;
    private readonly Func<GlslToken>? _readText;
    private readonly int _depth;
    private readonly List<Frame> _frames = [];

    /// <summary>Reads from the text of the shader.</summary>
    /// <param name="readText">Gives the next token of the text, with directives already carried out.</param>
    public GlslMacroReader(GlslMacroTable table, Func<GlslToken> readText)
    {
        _table = table;
        _readText = readText;
    }

    /// <summary>Reads from <paramref name="tokens"/> and then says that the text has ended.</summary>
    private GlslMacroReader(GlslMacroTable table, IReadOnlyList<GlslToken> tokens, int depth)
    {
        _table = table;
        _depth = depth;
        _frames.Add(new Frame(tokens, null));
    }

    /// <summary>Replaces the macros in a list of tokens that belongs together, such as a condition.</summary>
    public static List<GlslToken> Replace(GlslMacroTable table, IReadOnlyList<GlslToken> tokens) => Replace(table, tokens, 1);

    /// <summary>The next token that is not, or is no longer, the name of a macro to replace.</summary>
    public GlslToken Next()
    {
        while (true)
        {
            GlslToken token = Read();
            if (token.Kind != GlslTokenKind.Identifier || token.IsFinal || !_table.TryGet(token.Text, out GlslMacro? macro))
                return token;

            if (macro.Parameters is null)
            {
                Push(_table.BodyFor(macro, token), macro);
                continue;
            }

            // Without parentheses the name of such a macro is an ordinary name.
            GlslToken next = Read();
            if (next.Kind != GlslTokenKind.LeftParenthesis)
            {
                if (next.Kind != GlslTokenKind.EndOfFile)
                    _frames.Add(new Frame([next], null));
                return token;
            }

            List<List<GlslToken>>? arguments = ReadArguments(macro, token, out GlslPosition end);
            if (arguments is not null)
                Push(Substitute(macro, arguments, token with { Position = end }), macro);
        }
    }

    private static List<GlslToken> Replace(GlslMacroTable table, IReadOnlyList<GlslToken> tokens, int depth)
    {
        var reader = new GlslMacroReader(table, tokens, depth);
        var result = new List<GlslToken>();
        while (true)
        {
            GlslToken token = reader.Next();
            if (token.Kind == GlslTokenKind.EndOfFile)
                return result;
            result.Add(token);
        }
    }

    /// <summary>The next token as it stands. Names of macros that are being replaced become final here.</summary>
    private GlslToken Read()
    {
        GlslToken token;
        while (true)
        {
            if (_frames.Count == 0)
            {
                token = _readText is null
                    ? new GlslToken(GlslTokenKind.EndOfFile, "end of tokens", default)
                    : _readText();
                break;
            }

            Frame frame = _frames[^1];
            if (frame.TryTake(out token))
                break;
            if (frame.Macro is not null)
                frame.Macro.IsActive = false;
            _frames.RemoveAt(_frames.Count - 1);
        }

        _table.CountStep(token);
        return token.Kind == GlslTokenKind.Identifier && _table.IsActive(token.Text) ? token with { IsFinal = true } : token;
    }

    private void Push(IReadOnlyList<GlslToken> tokens, GlslMacro macro)
    {
        macro.IsActive = true;
        _frames.Add(new Frame(tokens, macro));
    }

    /// <summary>
    /// Reads the arguments of a call up to the closing parenthesis. Commas inside parentheses belong to
    /// an argument. Answers null, with a message, if the call does not fit the macro.
    /// </summary>
    /// <param name="end">The place of the closing parenthesis.</param>
    private List<List<GlslToken>>? ReadArguments(GlslMacro macro, GlslToken name, out GlslPosition end)
    {
        var arguments = new List<List<GlslToken>> { new() };
        int parentheses = 0;
        bool wasCalled = macro.IsCalled;
        macro.IsCalled = true;
        while (true)
        {
            GlslToken token = Read();
            end = token.Position;
            if (token.Kind == GlslTokenKind.EndOfFile)
            {
                macro.IsCalled = wasCalled;
                _table.Diagnostics.Error(name.Position, name.Text, "call of a macro has no closing parenthesis");
                return null;
            }

            if (parentheses == 0 && token.Kind == GlslTokenKind.RightParenthesis)
                break;
            if (parentheses == 0 && token.Kind == GlslTokenKind.Comma)
            {
                arguments.Add([]);
                continue;
            }

            if (token.Kind == GlslTokenKind.LeftParenthesis)
                parentheses++;
            else if (token.Kind == GlslTokenKind.RightParenthesis)
                parentheses--;
            arguments[^1].Add(token);
        }

        macro.IsCalled = wasCalled;

        // A macro without parameters is called with nothing between the parentheses, which reads like
        // one empty argument.
        int expected = macro.Parameters!.Count;
        if (expected == 0 && arguments.Count == 1 && arguments[0].Count == 0)
            return arguments;
        if (arguments.Count == expected)
            return arguments;
        _table.Diagnostics.Error(name.Position, name.Text, arguments.Count < expected ? "not enough arguments for macro" : "too many arguments for macro");
        return null;
    }

    /// <summary>
    /// Puts the arguments into the body. Macros in an argument are replaced first, as if the argument
    /// stood alone, so a <c>__LINE__</c> there gives its own line.
    /// </summary>
    /// <param name="name">The name of the macro, with the place where the call ends. The result gets
    /// that place, which is what a <c>__LINE__</c> in the body then gives.</param>
    private List<GlslToken> Substitute(GlslMacro macro, List<List<GlslToken>> arguments, GlslToken name)
    {
        if (!_table.Limits.AllowsDepth(_depth + 1))
            throw _table.Stop(name, "calls of macros are nested too deeply");

        var replaced = new List<GlslToken>?[arguments.Count];
        var result = new List<GlslToken>();
        foreach (GlslToken token in macro.Body)
        {
            if (token.Kind != GlslTokenKind.Identifier || !macro.Parameters!.TryGetValue(token.Text, out int index))
            {
                result.Add(token with { Position = name.Position });
                continue;
            }

            foreach (GlslToken part in replaced[index] ??= Replace(_table, arguments[index], _depth + 1))
            {
                _table.CountStep(part);
                result.Add(part with { Position = name.Position });
            }
        }

        return result;
    }

    /// <summary>A list of tokens on its way to be read, and the macro it came from.</summary>
    private sealed class Frame(IReadOnlyList<GlslToken> tokens, GlslMacro? macro)
    {
        private int _index;

        public GlslMacro? Macro { get; } = macro;

        public bool TryTake(out GlslToken token)
        {
            if (_index >= tokens.Count)
            {
                token = default;
                return false;
            }

            token = tokens[_index++];
            return true;
        }
    }
}

/// <summary>The macros of one shader, and the count of the work done on them.</summary>
internal sealed class GlslMacroTable(GlslLimits limits, GlslDiagnostics diagnostics)
{
    private readonly Dictionary<string, GlslMacro> _macros = new(StringComparer.Ordinal);
    private int _steps;

    public GlslLimits Limits { get; } = limits;

    public GlslDiagnostics Diagnostics { get; } = diagnostics;

    /// <summary>Adds a macro that stands for a number and that a shader cannot change.</summary>
    public void AddBuiltIn(string name, int value)
    {
        var body = new GlslToken(GlslTokenKind.IntegerLiteral, value.ToString(CultureInfo.InvariantCulture), default);
        _macros[name] = new GlslMacro(name, null, [body], isBuiltIn: true);
    }

    public bool TryGet(string name, [NotNullWhen(true)] out GlslMacro? macro) =>
        _macros.TryGetValue(name, out macro);

    public bool IsActive(string name) => _macros.TryGetValue(name, out GlslMacro? macro) && macro.IsActive;

    public void Set(GlslMacro macro) => _macros[macro.Name] = macro;

    public void Remove(string name) => _macros.Remove(name);

    /// <summary>
    /// What a macro without parameters stands for at the place of <paramref name="name"/>.
    /// <c>__LINE__</c> and <c>__FILE__</c> depend on that place.
    /// </summary>
    public IReadOnlyList<GlslToken> BodyFor(GlslMacro macro, GlslToken name)
    {
        if (macro.IsBuiltIn && name.Text is "__LINE__" or "__FILE__")
        {
            // #line can make these negative. As an unsigned number they are still one token, and the
            // same 32 bits.
            uint value = unchecked((uint)(name.Text == "__LINE__" ? name.Position.Line : name.Position.Source));
            return [new GlslToken(GlslTokenKind.IntegerLiteral, value.ToString(CultureInfo.InvariantCulture), name.Position)];
        }

        var body = new GlslToken[macro.Body.Count];
        for (int i = 0; i < body.Length; i++)
            body[i] = macro.Body[i] with { Position = name.Position };
        return body;
    }

    /// <summary>Counts one more token that was looked at, and stops when there have been too many.</summary>
    public void CountStep(GlslToken token)
    {
        if (++_steps > Limits.ExpansionSteps)
            throw Stop(token, "macros describe too much text");
    }

    public GlslStopException Stop(GlslToken token, string message)
    {
        Diagnostics.Error(token.Position, token.Text, message);
        return new GlslStopException();
    }
}
