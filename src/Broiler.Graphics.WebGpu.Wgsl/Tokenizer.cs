using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Cuts the source of a module into tokens. No source is too broken for it: whatever is not WGSL becomes a problem, and it goes on behind that. The time
/// that it takes grows in proportion to the length.
/// </summary>
/// <remarks>
/// On the way, it finds the template lists. Without that, <c>f(a &lt; b, c &gt; (d))</c> could have two comparisons in it, or one value of the type
/// <c>a&lt;b, c&gt;</c>. The specification decides for the type, and it does so before it begins to parse. Here, a list begins as an ordinary sign, which
/// changes its kind when the end of the list turns up.
/// </remarks>
internal sealed class Tokenizer
{
    private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\n\v\f\r\u0085\u2028\u2029");

    private readonly string _source;
    private readonly ProblemList _problems;
    private readonly List<Token> _tokens = [];

    // Signs that may begin a template list: their places among the tokens, and how many brackets were open there.
    private readonly Stack<(int Token, int Depth)> _candidates = new();

    // How many brackets are open now. Only differences count, so it does not matter if some of them never end, or never began.
    private int _depth;
    private int _position;

    private Tokenizer(string source, ProblemList problems)
    {
        _source = source;
        _problems = problems;
    }

    /// <summary>What has not been read yet.</summary>
    private ReadOnlySpan<char> Rest => _source.AsSpan(_position);

    /// <returns>All tokens of a module. The last one is its end.</returns>
    public static Token[] Read(string source, ProblemList problems)
    {
        var tokenizer = new Tokenizer(source, problems);
        while (tokenizer.MoveToToken())
            tokenizer.ReadToken();
        tokenizer.Add(TokenKind.End, 0);
        return [.. tokenizer._tokens];
    }

    /// <summary>Goes to where the next token begins, over space and comments.</summary>
    /// <returns>Whether there is another one.</returns>
    private bool MoveToToken()
    {
        while (_position < _source.Length)
        {
            if (IsSpace(_source[_position]))
                _position++;
            else if (Rest.StartsWith("//"))
                SkipLineComment();
            else if (Rest.StartsWith("/*"))
                SkipBlockComment();
            else
                return true;
        }

        return false;
    }

    /// <summary>The characters that the specification calls blankspace.</summary>
    private static bool IsSpace(char character) =>
        character is ' ' or (>= '\t' and <= '\r') or '\u0085' or '\u200E' or '\u200F' or '\u2028' or '\u2029';

    private void SkipLineComment()
    {
        int length = Rest.IndexOfAny(LineBreaks);
        FinishComment(length >= 0 ? length : Rest.Length);
    }

    private void SkipBlockComment()
    {
        // Such a comment can have others in it, which have to end as well.
        ReadOnlySpan<char> text = Rest;
        int length = 2, open = 1;
        while (open > 0)
        {
            int next = text[length..].IndexOfAny('/', '*');
            if (next < 0 || length + next + 1 == text.Length)
            {
                _problems.Add(_position, 2, "This comment has no end.");
                Add(TokenKind.Unknown, text.Length);
                return;
            }

            length += next;
            int change = text[length..] switch { ['/', '*', ..] => 1, ['*', '/', ..] => -1, _ => 0 };
            open += change;
            length += change == 0 ? 1 : 2;
        }

        FinishComment(length);
    }

    private void FinishComment(int length)
    {
        // Everything else can be in a comment.
        int index = Rest[..length].IndexOf('\0');
        if (index >= 0)
            _problems.Add(_position + index, 1, "The character U+0000 cannot be in a module, not even in a comment.");
        _position += length;
    }

    private void ReadToken()
    {
        ReadOnlySpan<char> text = Rest;
        if (text is [>= '0' and <= '9', ..] or ['.', >= '0' and <= '9', ..])
        {
            Token number = NumberReader.Read(_source, _position, out string? problem);
            if (problem is not null)
                _problems.Add(number.Start, number.Length, problem);
            _tokens.Add(number);
            _position += number.Length;
        }
        else if (NameCharacters.MeasureWord(text) is > 0 and int length)
        {
            ReadOnlySpan<char> word = text[..length];
            if (Vocabulary.IsReserved(word))
                _problems.Add(_position, length, $"The word '{word}' is reserved for later versions of WGSL.");
            Add(Vocabulary.FindKeyword(word), length);
        }
        else
        {
            ReadSign();
        }
    }

    private void ReadSign()
    {
        // This comes before everything else that the sign could be a part of: the end of a<b<c>>= is two of them, and an assignment.
        if (Rest[0] == '>' && _candidates.TryPeek(out (int Token, int Depth) list) && list.Depth == _depth)
        {
            _candidates.Pop();
            _tokens[list.Token] = _tokens[list.Token] with { Kind = TokenKind.TemplateArgsStart };
            Add(TokenKind.TemplateArgsEnd, 1);
            return;
        }

        (TokenKind kind, int length) = Vocabulary.FindSign(Rest);
        switch (kind)
        {
            case TokenKind.Unknown:
                ReadUnknown();
                return;

            // Nothing else can have a template list behind it.
            case TokenKind.LessThan when _tokens is [.., { Kind: TokenKind.Identifier or TokenKind.Var }]:
                _candidates.Push((_tokens.Count, _depth));
                break;

            // A list ends within the brackets that it began in.
            case TokenKind.ParenLeft or TokenKind.BracketLeft:
                _depth++;
                break;
            case TokenKind.ParenRight or TokenKind.BracketRight:
                DropCandidates();
                _depth--;
                break;

            // With these, a < b || c > d are two comparisons. In a list, they have to be in brackets of their own.
            case TokenKind.AndAnd or TokenKind.OrOr:
                DropCandidates();
                break;

            // No expression has any of these in it, and so no list has.
            case TokenKind.Semicolon or TokenKind.Colon or TokenKind.BraceLeft or TokenKind.Equal or TokenKind.PlusEqual or TokenKind.MinusEqual
                or TokenKind.TimesEqual or TokenKind.DivisionEqual or TokenKind.ModuloEqual or TokenKind.AndEqual or TokenKind.OrEqual or TokenKind.XorEqual
                or TokenKind.ShiftLeftAssign or TokenKind.ShiftRightAssign:
                _candidates.Clear();
                break;
        }

        Add(kind, length);
    }

    /// <summary>Gives up on the signs that may begin a template list, as far as they are in the innermost brackets.</summary>
    private void DropCandidates()
    {
        while (_candidates.TryPeek(out (int Token, int Depth) list) && list.Depth >= _depth)
            _candidates.Pop();
    }

    private void ReadUnknown()
    {
        // Whatever is unknown in one place is one problem, because it has most likely one cause.
        ReadOnlySpan<char> text = Rest;
        Rune.DecodeFromUtf16(text, out Rune first, out int length);
        while (length < text.Length && IsUnknown(text[length..]))
        {
            Rune.DecodeFromUtf16(text[length..], out _, out int next);
            length += next;
        }

        _problems.Add(_position, length, $"The character {Describe(first)} has no meaning in WGSL.");
        Add(TokenKind.Unknown, length);
    }

    /// <summary>Whether neither space nor any token begins there.</summary>
    private static bool IsUnknown(ReadOnlySpan<char> text) =>
        !IsSpace(text[0]) && !char.IsAsciiDigit(text[0]) && NameCharacters.MeasureWord(text) == 0 && Vocabulary.FindSign(text).Kind == TokenKind.Unknown;

    private static string Describe(Rune character)
    {
        bool isVisible = Rune.IsLetterOrDigit(character) || Rune.IsPunctuation(character) || Rune.IsSymbol(character);
        return isVisible ? $"'{character}' (U+{character.Value:X4})" : $"U+{character.Value:X4}";
    }

    private void Add(TokenKind kind, int length)
    {
        _tokens.Add(new Token(kind, _position, length));
        _position += length;
    }
}
