using System;
using System.Collections.Generic;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Cuts the text of a shader into tokens and counts its lines. Comments and space are left out here.
/// <para>
/// Any character may stand in a comment, or in a part that the preprocessor takes out (WebGL 1.0,
/// 6.21). The scanner therefore does not judge characters. It hands out those it does not know as
/// tokens of their own, and whoever uses such a token reports it.
/// </para>
/// </summary>
internal sealed class GlslScanner
{
    private readonly GlslLimits _limits;
    private readonly GlslDiagnostics _diagnostics;
    private readonly string _text;
    private readonly List<int> _joints = [];
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _knownSpans;

    private int _index;
    private int _nextJoint;
    private int _line = 1;
    private int _source;
    private bool _startsLine = true;

    public GlslScanner(string source, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        _limits = limits;
        _diagnostics = diagnostics;
        _knownSpans = _known.GetAlternateLookup<ReadOnlySpan<char>>();

        // A NUL ends the text. Chromium passes the source to its compiler as a C string, so there, too,
        // whatever follows a NUL is not part of the shader.
        int end = source.IndexOf('\0', StringComparison.Ordinal);
        _text = JoinLines(end < 0 ? source : source[..end], _joints);
    }

    /// <summary>The place of whatever comes next. Setting it is what <c>#line</c> does.</summary>
    public GlslPosition Position
    {
        get
        {
            CountJoints(_index);
            return new GlslPosition(_source, _line, _index);
        }
        set
        {
            CountJoints(_index);
            (_source, _line) = (value.Source, value.Line);
        }
    }

    /// <summary>The next token. At the end of the text it is <see cref="GlslTokenKind.EndOfFile"/>, however often one asks.</summary>
    public GlslToken Next()
    {
        bool followsSpace = SkipSpace();
        GlslPosition position = Position;
        bool startsLine = _startsLine;

        if (_index >= _text.Length)
            return new GlslToken(GlslTokenKind.EndOfFile, "end of shader", position, startsLine, followsSpace);

        char first = _text[_index];
        if (first is '\r' or '\n')
        {
            SkipLineEnd();
            _startsLine = true;
            return new GlslToken(GlslTokenKind.EndOfLine, "end of line", position, startsLine, followsSpace);
        }

        _startsLine = false;
        int start = _index;
        GlslTokenKind kind;
        if (IsNameStart(first))
        {
            SkipNameCharacters();
            kind = GlslTokenKind.Identifier;
        }
        else if (IsDigit(first) || (first == '.' && IsDigit(At(1))))
        {
            kind = ScanNumber();
        }
        else
        {
            (kind, string sign) = ScanSign(first);
            _index += sign.Length;
            return new GlslToken(kind, sign, position, startsLine, followsSpace);
        }

        if (_index - start > _limits.TokenLength)
            _diagnostics.Error(position, _text[start.._index], $"token is longer than {_limits.TokenLength} characters");
        return new GlslToken(kind, Text(start, _index), position, startsLine, followsSpace);
    }

    /// <summary>
    /// Takes out every backslash that stands at the end of a line, together with the line end. That
    /// comes before anything else, so it also works inside a name or a comment (WebGL 1.0, 4.3).
    /// <paramref name="joints"/> receives the places, because the lines still have to be counted.
    /// </summary>
    private static string JoinLines(string source, List<int> joints)
    {
        int backslash = source.IndexOf('\\', StringComparison.Ordinal);
        if (backslash < 0)
            return source;

        var text = new StringBuilder(source.Length);
        int copied = 0;
        while (backslash >= 0)
        {
            int after = backslash + 1;
            if (after < source.Length && source[after] is '\r' or '\n')
            {
                text.Append(source, copied, backslash - copied);
                joints.Add(text.Length);
                copied = after + LineEndLength(source, after);
                after = copied;
            }

            backslash = after < source.Length ? source.IndexOf('\\', after) : -1;
        }

        return text.Append(source, copied, source.Length - copied).ToString();
    }

    /// <summary>A carriage return with a line feed after it is one line end. Everything else counts by itself.</summary>
    private static int LineEndLength(string text, int index) =>
        text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;

    private void CountJoints(int upTo)
    {
        while (_nextJoint < _joints.Count && _joints[_nextJoint] <= upTo)
        {
            _line++;
            _nextJoint++;
        }
    }

    private void SkipLineEnd()
    {
        _index += LineEndLength(_text, _index);
        _line++;
    }

    /// <summary>Skips space and comments. Line ends are tokens, except inside a comment.</summary>
    private bool SkipSpace()
    {
        int start = _index;
        while (_index < _text.Length)
        {
            char c = _text[_index];
            if (c is ' ' or '\t' or '\v' or '\f')
            {
                _index++;
            }
            else if (c == '/' && At(1) == '/')
            {
                int end = _text.AsSpan(_index).IndexOfAny('\r', '\n');
                _index = end < 0 ? _text.Length : _index + end;
            }
            else if (c == '/' && At(1) == '*')
            {
                SkipBlockComment();
            }
            else
            {
                break;
            }
        }

        return _index > start;
    }

    private void SkipBlockComment()
    {
        _index += 2;
        while (_index < _text.Length)
        {
            char c = _text[_index];
            if (c is '\r' or '\n')
            {
                SkipLineEnd();
            }
            else if (c == '*' && At(1) == '/')
            {
                _index += 2;
                return;
            }
            else
            {
                _index++;
            }
        }

        _diagnostics.Error(Position, "/*", "comment has no end");
    }

    /// <summary>
    /// Reads the longest number there is. If a name character or another point follows directly, the
    /// whole run is one invalid number, so that <c>09</c> or <c>1.2.3</c> cannot fall apart into tokens
    /// that happen to make sense.
    /// </summary>
    private GlslTokenKind ScanNumber()
    {
        GlslTokenKind kind = GlslTokenKind.IntegerLiteral;
        int start = _index;
        if (_text[start] == '0' && At(1) is 'x' or 'X')
        {
            _index += 2;
            while (IsHexDigit(At(0)))
                _index++;
            if (_index == start + 2)
                kind = GlslTokenKind.InvalidNumber;
        }
        else
        {
            SkipDigits();
            // A leading zero means octal. That matters only if this does not turn out to be a fraction.
            bool isInteger = _text[start] != '0' || _text.AsSpan(start, _index - start).IndexOfAny('8', '9') < 0;
            if (At(0) == '.')
            {
                _index++;
                SkipDigits();
                kind = GlslTokenKind.FloatLiteral;
            }

            int sign = At(1) is '+' or '-' ? 1 : 0;
            if (At(0) is 'e' or 'E' && IsDigit(At(1 + sign)))
            {
                _index += 1 + sign;
                SkipDigits();
                kind = GlslTokenKind.FloatLiteral;
            }

            if (kind == GlslTokenKind.IntegerLiteral && !isInteger)
                kind = GlslTokenKind.InvalidNumber;
        }

        // The suffixes of GLSL ES 3.00 belong to the number. Whether they are allowed is decided later.
        if ((kind == GlslTokenKind.IntegerLiteral && At(0) is 'u' or 'U') || (kind == GlslTokenKind.FloatLiteral && At(0) is 'f' or 'F'))
            _index++;

        if (IsNameStart(At(0)) || IsDigit(At(0)) || At(0) == '.')
        {
            while (IsNameStart(At(0)) || IsDigit(At(0)) || At(0) == '.')
                _index++;
            kind = GlslTokenKind.InvalidNumber;
        }

        return kind;
    }

    private (GlslTokenKind Kind, string Text) ScanSign(char first)
    {
        char second = At(1);
        switch (first)
        {
            case '#': return (GlslTokenKind.Hash, "#");
            case '(': return (GlslTokenKind.LeftParenthesis, "(");
            case ')': return (GlslTokenKind.RightParenthesis, ")");
            case '[': return (GlslTokenKind.LeftBracket, "[");
            case ']': return (GlslTokenKind.RightBracket, "]");
            case '{': return (GlslTokenKind.LeftBrace, "{");
            case '}': return (GlslTokenKind.RightBrace, "}");
            case '.': return (GlslTokenKind.Dot, ".");
            case ',': return (GlslTokenKind.Comma, ",");
            case ':': return (GlslTokenKind.Colon, ":");
            case ';': return (GlslTokenKind.Semicolon, ";");
            case '?': return (GlslTokenKind.Question, "?");
            case '~': return (GlslTokenKind.Tilde, "~");
            case '+' when second == '+': return (GlslTokenKind.Increment, "++");
            case '+' when second == '=': return (GlslTokenKind.AddAssign, "+=");
            case '+': return (GlslTokenKind.Plus, "+");
            case '-' when second == '-': return (GlslTokenKind.Decrement, "--");
            case '-' when second == '=': return (GlslTokenKind.SubtractAssign, "-=");
            case '-': return (GlslTokenKind.Minus, "-");
            case '*' when second == '=': return (GlslTokenKind.MultiplyAssign, "*=");
            case '*': return (GlslTokenKind.Star, "*");
            case '/' when second == '=': return (GlslTokenKind.DivideAssign, "/=");
            case '/': return (GlslTokenKind.Slash, "/");
            case '%' when second == '=': return (GlslTokenKind.RemainderAssign, "%=");
            case '%': return (GlslTokenKind.Percent, "%");
            case '!' when second == '=': return (GlslTokenKind.NotEqualTo, "!=");
            case '!': return (GlslTokenKind.Not, "!");
            case '=' when second == '=': return (GlslTokenKind.EqualTo, "==");
            case '=': return (GlslTokenKind.Assign, "=");
            case '<' when second == '<' && At(2) == '=': return (GlslTokenKind.ShiftLeftAssign, "<<=");
            case '<' when second == '<': return (GlslTokenKind.ShiftLeft, "<<");
            case '<' when second == '=': return (GlslTokenKind.LessOrEqual, "<=");
            case '<': return (GlslTokenKind.Less, "<");
            case '>' when second == '>' && At(2) == '=': return (GlslTokenKind.ShiftRightAssign, ">>=");
            case '>' when second == '>': return (GlslTokenKind.ShiftRight, ">>");
            case '>' when second == '=': return (GlslTokenKind.GreaterOrEqual, ">=");
            case '>': return (GlslTokenKind.Greater, ">");
            case '&' when second == '&': return (GlslTokenKind.LogicalAnd, "&&");
            case '&' when second == '=': return (GlslTokenKind.AndAssign, "&=");
            case '&': return (GlslTokenKind.And, "&");
            case '|' when second == '|': return (GlslTokenKind.LogicalOr, "||");
            case '|' when second == '=': return (GlslTokenKind.OrAssign, "|=");
            case '|': return (GlslTokenKind.Or, "|");
            case '^' when second == '^': return (GlslTokenKind.LogicalXor, "^^");
            case '^' when second == '=': return (GlslTokenKind.XorAssign, "^=");
            case '^': return (GlslTokenKind.Xor, "^");
            default: return (GlslTokenKind.InvalidCharacter, Text(_index, _index + 1));
        }
    }

    private char At(int offset) => _index + offset < _text.Length ? _text[_index + offset] : '\0';

    private void SkipDigits()
    {
        while (IsDigit(At(0)))
            _index++;
    }

    private void SkipNameCharacters()
    {
        while (IsNameStart(At(0)) || IsDigit(At(0)))
            _index++;
    }

    /// <summary>The same names come up again and again, so each is kept only once.</summary>
    private string Text(int start, int end)
    {
        ReadOnlySpan<char> span = _text.AsSpan(start, end - start);
        if (_knownSpans.TryGetValue(span, out string? known))
            return known;
        string text = span.ToString();
        _known.Add(text);
        return text;
    }

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private static bool IsHexDigit(char c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static bool IsNameStart(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '_';
}
