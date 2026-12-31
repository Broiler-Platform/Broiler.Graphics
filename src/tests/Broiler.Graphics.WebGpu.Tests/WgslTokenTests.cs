using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;
using static Broiler.Graphics.WebGpu.Wgsl.TokenKind;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>From the source of a module to its tokens.</summary>
internal static class WgslTokenTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the source of a module becomes words, numbers and signs, each with its place", TokensHavePlaces));
        tests.Add(("each sign is read as long as it can be", SignsAreRead));
        tests.Add(("a word is a keyword only if it is written like one, and reserved words are a problem", WordsAreToldApart));
        tests.Add(("names can have letters of every language that Unicode 14 has", NamesFollowUnicode));
        tests.Add(("tokens can have any kind of space between them, and only that", SpaceSeparates));
        tests.Add(("comments end where the specification says, and those in blocks can be in each other", CommentsAreSkipped));
        tests.Add(("numbers in every form have the type and the value that the specification gives them", NumbersHaveValues));
        tests.Add(("a number that is not written right, or does not fit into its type, is a problem", BrokenNumbersAreProblems));
        tests.Add(("a number becomes the nearest one that its type has", NumbersAreRoundedToTheNearest));
        tests.Add(("template lists are found where the specification finds them", TemplateListsAreFound));
        tests.Add(("whatever is written, the algorithm of the specification finds the same template lists", TheAlgorithmFindsTheSame));
        tests.Add(("what is not WGSL is a problem in its place, and everything behind it is read", UnknownCharactersAreProblems));
        tests.Add(("no source is too broken to be read", AnythingCanBeRead));
        tests.Add(("a long source is read in one go, whatever is in it", LongSourcesAreRead));
    }

    private static Token[] Read(string source, out IReadOnlyList<Problem> problems)
    {
        var list = new ProblemList();
        Token[] tokens = Tokenizer.Read(source, list);
        problems = list.Problems;
        return tokens;
    }

    /// <summary>Reads a source that nothing is wrong with. The end is left out.</summary>
    private static Token[] Read(string source)
    {
        Token[] tokens = Read(source, out IReadOnlyList<Problem> problems);
        Check.True(problems.Count == 0, $"Nothing is wrong with \"{source}\", but there is: {string.Join(" ", problems)}");
        Check.Equal(new Token(End, source.Length, 0), tokens[^1], $"The end of \"{source}\"");
        return tokens[..^1];
    }

    private static string TextOf(string source, Token token) => source.Substring(token.Start, token.Length);

    /// <summary>The tokens as they are written, with a line between them.</summary>
    private static string Join(string source) => string.Join("|", Read(source).Select(token => TextOf(source, token)));

    private static Problem GetProblem(string source)
    {
        Read(source, out IReadOnlyList<Problem> problems);
        Check.True(problems.Count == 1, $"One thing is wrong with \"{source}\", but found: {string.Join(" ", problems)}");
        return problems[0];
    }

    private static void TokensHavePlaces()
    {
        const string source = "@fragment\nfn main(x : f32) -> @location(0) vec4<f32> { // go\n  return vec4f(x, .5, 1u, 0x1p-1h);\n}\n";
        Check.Equal("@|fragment|fn|main|(|x|:|f32|)|->|@|location|(|0|)|vec4|<|f32|>|{|return|vec4f|(|x|,|.5|,|1u|,|0x1p-1h|)|;|}", Join(source), "The tokens");
        TokenKind[] kinds =
        [
            Attr, Identifier, Fn, Identifier, ParenLeft, Identifier, Colon, Identifier, ParenRight, Arrow, Attr, Identifier, ParenLeft, AbstractIntLiteral, ParenRight,
            Identifier, TemplateArgsStart, Identifier, TemplateArgsEnd, BraceLeft, Return, Identifier, ParenLeft, Identifier, Comma, AbstractFloatLiteral, Comma,
            U32Literal, Comma, F16Literal, ParenRight, Semicolon, BraceRight,
        ];
        Check.Equal(string.Join(" ", kinds), string.Join(" ", Read(source).Select(token => token.Kind)), "Their kinds");

        // As in the API, a place counts UTF-16 units. A letter from far back in Unicode has two of them.
        Token[] tokens = Read("𐰓𐰏 /* 😀 */ é = b");
        Check.Equal(new Token(Identifier, 0, 4), tokens[0], "A name with such letters");
        Check.Equal(new Token(Identifier, 14, 1), tokens[1], "The token behind such a comment");
        Check.Equal(new Token(Identifier, 18, 1), tokens[3], "The last one");

        Check.Equal(0, Read("").Length, "Tokens in nothing");
        Check.Equal(0, Read(" \t\r\n").Length, "Tokens in space");
        Check.Equal(new Token(Identifier, 0, 1), Read("a").Single(), "A token that is everything");
    }

    private static void SignsAreRead()
    {
        (string Text, TokenKind Kind)[] signs =
        [
            ("&", And), ("&&", AndAnd), ("->", Arrow), ("@", Attr), ("/", ForwardSlash), ("!", Bang), ("[", BracketLeft), ("]", BracketRight), ("{", BraceLeft),
            ("}", BraceRight), (":", Colon), (",", Comma), ("=", TokenKind.Equal), ("==", EqualEqual), ("!=", NotEqual), (">", GreaterThan), (">=", GreaterThanEqual),
            (">>", ShiftRight), ("<", LessThan), ("<=", LessThanEqual), ("<<", ShiftLeft), ("%", Modulo), ("-", Minus), ("--", MinusMinus), (".", Period), ("+", Plus),
            ("++", PlusPlus), ("|", Or), ("||", OrOr), ("(", ParenLeft), (")", ParenRight), (";", Semicolon), ("*", Star), ("~", Tilde), ("_", Underscore), ("^", Xor),
            ("+=", PlusEqual), ("-=", MinusEqual), ("*=", TimesEqual), ("/=", DivisionEqual), ("%=", ModuloEqual), ("&=", AndEqual), ("|=", OrEqual), ("^=", XorEqual),
            (">>=", ShiftRightAssign), ("<<=", ShiftLeftAssign),
        ];
        foreach ((string text, TokenKind kind) in signs)
        {
            Check.Equal(new Token(kind, 0, text.Length), Read(text).Single(), $"The sign {text}");
            Check.Equal(kind, Read($"a {text}")[1].Kind, $"The sign {text} behind a name");
            Check.Equal(new Token(kind, 1, text.Length), Read($"){text}(")[1], $"The sign {text} between two others");
        }

        Check.Equal(string.Join(" ", signs.Select(sign => sign.Kind).Order()), string.Join(" ", Enum.GetValues<TokenKind>().Where(kind => kind >= And)), "All signs");

        Check.Equal("a|<<=|=|b", Join("a<<==b"), "The longest sign comes first");
        Check.Equal("a|--|-|b", Join("a---b"), "The longest sign comes first");
        Check.Equal("a|&&|&|b", Join("a&&&b"), "The longest sign comes first");
        Check.Equal("a|-|>=|b", Join("a- >=b"), "Space ends a sign");
        Check.Equal("a|.|b|.|.|.5", Join("a.b...5"), "A point belongs to the digit behind it");
        Check.Equal("*|/", Join("*/"), "The end of a comment that has not begun");
        Check.Equal("a|/|b|/|*|c", Join("a/b/ *c"), "Division");
    }

    private static void WordsAreToldApart()
    {
        string[] keywords =
        [
            "alias", "break", "case", "const", "const_assert", "continue", "continuing", "default", "diagnostic", "discard", "else", "enable", "false", "fn", "for", "if",
            "let", "loop", "override", "requires", "return", "struct", "switch", "true", "var", "while",
        ];
        foreach (string word in keywords)
        {
            TokenKind kind = Read(word).Single().Kind;
            Check.Equal(word.Replace("_", ""), kind.ToString().ToLowerInvariant(), $"The kind of {word}");
            foreach (string name in new[] { word + "s", word + "_", "_" + word, char.ToUpperInvariant(word[0]) + word[1..], word + "é" })
                Check.Equal(new Token(Identifier, 0, name.Length), Read(name).Single(), $"The name {name}");
        }

        foreach (string word in new[] { "NULL", "Self", "abstract", "asm_fragment", "co_await", "do", "enum", "namespace", "null", "partition", "self", "static_cast", "wgsl", "yield" })
        {
            Token[] tokens = Read($"a.{word};", out IReadOnlyList<Problem> problems);
            Check.Equal(new Problem(2, word.Length, $"The word '{word}' is reserved for later versions of WGSL."), problems.Single(), "The problem");
            // It is a name all the same, so that nothing else seems to be wrong.
            Check.Equal(Identifier, tokens[2].Kind, $"The kind of {word}");
            Read(word + "s");
            Read("x" + word);
        }

        // These have a meaning only in some places. Built-in types and functions are names like any other.
        foreach (string word in new[] { "f32", "vec4", "array", "sampler", "fragment", "read_write", "less", "foo__0", "_0", "NULLs", "self_" })
            Check.Equal(Identifier, Read(word).Single().Kind, $"The kind of {word}");
    }

    private static void NamesFollowUnicode()
    {
        foreach (string name in new[] { "Δέλτα", "réflexion", "Кызыл", "𐰓𐰏𐰇", "朝焼け", "سلام", "검정", "שָׁלוֹם", "गुलाबी", "փիրուզ" })
        {
            Check.Equal(new Token(Identifier, 0, name.Length), Read(name).Single(), $"The name {name}");
            Check.Equal($"_{name}|_{name}0|:|{name}", Join($"_{name} _{name}0:{name}"), "Names with others around them");
        }

        // These counts come from another implementation of Unicode 14, the one of Python 3.11.
        int first = 0, others = 0;
        for (int value = 0; value <= 0x10FFFF; value++)
        {
            if (!Rune.TryCreate(value, out Rune character))
                continue;
            string text = character.ToString();
            bool canBegin = NameCharacters.MeasureWord(text) > 0, canFollow = NameCharacters.MeasureRest(text) > 0;
            Check.True(canFollow || !canBegin, $"What a name can begin with, it can have inside as well, but not U+{value:X}.");
            first += canBegin ? 1 : 0;
            others += canFollow ? 1 : 0;
        }

        Check.Equal(131_974, first, "Characters that a name can begin with");
        Check.Equal(135_053, others, "Characters that a name can have");

        // An underscore alone is a sign, and with others it is a name. A digit, a mark and a joining point can only follow.
        Check.Equal(Underscore, Read("_").Single().Kind, "One underscore");
        Check.Equal(Identifier, Read("__").Single().Kind, "Two underscores");
        Check.Equal("a·b|a\u0301", Join("a·b a\u0301"), "Characters inside of names");
        foreach (string text in new[] { "·", "\u0301", "\u0660" })
            Check.Equal(new Problem(0, 1, GetProblem(text).Message), GetProblem(text + "a"), "A character that no name begins with");

        // .NET knows newer letters. For WGSL, they are none: here are three from the versions 15, 15.1 and 16.
        foreach (int value in new[] { 0x31350, 0x2EBF0, 0x105C0 })
        {
            string letter = char.ConvertFromUtf32(value);
            Check.True(Rune.IsLetter(new Rune(value)), $"This .NET takes U+{value:X} for a letter.");
            Check.Equal(new Problem(1, 2, $"The character '{letter}' (U+{value:X}) has no meaning in WGSL."), GetProblem($"a{letter}b"), "A letter that is too new");
        }
    }

    private static void SpaceSeparates()
    {
        foreach (char space in " \t\n\v\f\r\u0085\u200E\u200F\u2028\u2029")
        {
            Check.Equal("a|b|1|+", Join($"a{space}b{space}{space}1{space}+{space}"), $"Tokens with U+{(int)space:X4} between them");
            Check.Equal(new Token(Identifier, 1, 1), Read($"{space}a").Single(), "A token behind space");
        }

        // These look like space, or like nothing at all. The last one is a byte order mark.
        foreach (char other in "\u0008\u000E\u001C\u00A0\u1680\u2003\u200B\u200C\u200D\u202F\u2060\u3000\uFEFF")
            Check.Equal(new Problem(0, 1, $"The character U+{(int)other:X4} has no meaning in WGSL."), GetProblem($"{other}a"), "Something else");
    }

    private static void CommentsAreSkipped()
    {
        foreach (string lineBreak in new[] { "\n", "\v", "\f", "\r", "\r\n", "\u0085", "\u2028", "\u2029" })
            Check.Equal("a|b", Join($"a// c /* \" {lineBreak}b"), "A comment that ends with its line");
        foreach (string text in new[] { "a // b \t c \u200E d", "a//", "a //b\\", "a /**/", "a /* b */", "a /*/**/*/", "a/***/", "a /* // */", "a /* /* b */ /* c */ */" })
            Check.Equal("a", Join(text), "A comment at the end");
        Check.Equal("a|b", Join("a/*\r\n*/b"), "A comment between two words");
        Check.Equal("a|b|c", Join("a/**/b/*/* */*/c"), "Comments between words");
        Check.Equal("a|b", Join("a/* /* / * /* */ * / */ */b"), "Comments in comments");
        Check.Equal("a|*|/|b", Join("a /* /* */ */ */ b"), "The end of a comment that has ended already");
        Check.Equal("a|1.|0|/|2", Join("a 1./**/0/ 2"), "A comment ends a number");

        // In the last one, the end belongs to another comment, which begins with the third character.
        foreach (string text in new[] { "/*", "/* ", "/*/", "/* *", "/* /* */", "/* b * / c", "/* /* */ // *", "/*//*/" })
        {
            Token[] tokens = Read("a " + text, out IReadOnlyList<Problem> problems);
            Check.Equal(new Problem(2, 2, "This comment has no end."), problems.Single(), $"The problem of {text}");
            Check.Equal($"{new Token(Unknown, 2, text.Length)} {new Token(End, 2 + text.Length, 0)}", $"{tokens[1]} {tokens[2]}", $"The tokens of {text}");
        }

        // The only character that is not even allowed in a comment.
        foreach ((string text, int place) in new[] { ("a // b\0c\0\nd", 6), ("a /* b\0c */ d", 6), ("//\0", 2) })
            Check.Equal(new Problem(place, 1, "The character U+0000 cannot be in a module, not even in a comment."), GetProblem(text), "The problem");
    }

    private static void NumbersHaveValues()
    {
        // First the examples of the specification, then the largest ones.
        (string Text, TokenKind Kind, long Value)[] integers =
        [
            ("1u", U32Literal, 1), ("123", AbstractIntLiteral, 123), ("0", AbstractIntLiteral, 0), ("0i", I32Literal, 0), ("0x123", AbstractIntLiteral, 0x123),
            ("0X123u", U32Literal, 0x123), ("0x3f", AbstractIntLiteral, 0x3F), ("42i", I32Literal, 42), ("42u", U32Literal, 42), ("124", AbstractIntLiteral, 124),
            ("2147483647i", I32Literal, int.MaxValue), ("0x7fffffffi", I32Literal, int.MaxValue), ("4294967295u", U32Literal, uint.MaxValue),
            ("0xFFFFFFFFu", U32Literal, uint.MaxValue), ("9223372036854775807", AbstractIntLiteral, long.MaxValue), ("0x7FFFFFFFFFFFFFFF", AbstractIntLiteral, long.MaxValue),
            // In a hexadecimal number, most letters are digits, and zeros may be in front.
            ("0xe", AbstractIntLiteral, 14), ("0x1e2", AbstractIntLiteral, 0x1E2), ("0x1f", AbstractIntLiteral, 31), ("0xfFi", I32Literal, 255),
            ("0x00000000000000000000001", AbstractIntLiteral, 1), ("0x00u", U32Literal, 0),
        ];
        foreach ((string text, TokenKind kind, long value) in integers)
        {
            Token token = Read(text).Single();
            Check.Equal((kind, 0, text.Length, value), (token.Kind, token.Start, token.Length, token.Integer), $"The integer {text}");
        }

        (string Text, TokenKind Kind, double Value)[] numbers =
        [
            ("0.e+4f", F32Literal, 0), ("01.", AbstractFloatLiteral, 1), (".01", AbstractFloatLiteral, .01), ("12.34", AbstractFloatLiteral, 12.34), (".0f", F32Literal, 0),
            ("0h", F16Literal, 0), ("1e-3", AbstractFloatLiteral, 1e-3), ("0xa.fp+2", AbstractFloatLiteral, 43.75), ("0x1P+4f", F32Literal, 16), ("0X.3", AbstractFloatLiteral, .1875),
            ("0x3p+2h", F16Literal, 12), ("0X1.fp-4", AbstractFloatLiteral, .12109375), ("0x3.2p+2h", F16Literal, 12.5), ("42f", F32Literal, 42), ("1e5f", F32Literal, 1e5),
            ("1.2f", F32Literal, 1.2f), ("0x1.0p10f", F32Literal, 1024), ("42h", F16Literal, 42), ("1.2h", F16Literal, (double)(Half)1.2), ("0x1.0p10h", F16Literal, 1024),
            ("1e5", AbstractFloatLiteral, 1e5), ("1.2", AbstractFloatLiteral, 1.2), ("0x1.0p10", AbstractFloatLiteral, 1024),

            // Here, too, an f can be a digit. An exponent is always in decimal.
            ("0x1.f", AbstractFloatLiteral, 1.9375), ("0x1.8p0f", F32Literal, 1.5), ("0xAp-010", AbstractFloatLiteral, 10 / 1024.0), ("0x0F.p1", AbstractFloatLiteral, 30),

            // Zeros in front, where they are allowed, and numbers that are all zeros.
            ("00012.", AbstractFloatLiteral, 12), ("012e1", AbstractFloatLiteral, 120), ("00.5", AbstractFloatLiteral, .5), ("1E05", AbstractFloatLiteral, 1e5), ("1e-007", AbstractFloatLiteral, 1e-7),
            ("000e5h", F16Literal, 0), ("0.000", AbstractFloatLiteral, 0), ("00.", AbstractFloatLiteral, 0), ("0f", F32Literal, 0), ("0e99999999999999999999", AbstractFloatLiteral, 0),
            ("0x0.0p-99999999999999999999f", F32Literal, 0),

            // The largest numbers of each type. The second one of f32 is what JavaScript writes for it, and it is a little too large.
            ("65504h", F16Literal, 65504), ("0x1.ffcp15h", F16Literal, 65504), ("340282346638528859811704183484516925440f", F32Literal, float.MaxValue),
            ("3.4028234663852886e+38f", F32Literal, float.MaxValue), ("0x1.fffffep+127f", F32Literal, float.MaxValue),
            ("1.7976931348623157e308", AbstractFloatLiteral, double.MaxValue), ("17976931348623157.081e292", AbstractFloatLiteral, double.MaxValue),
            ("0x1.fffffffffffffp1023", AbstractFloatLiteral, double.MaxValue), ("0x.0000001fffffffffffffp1051", AbstractFloatLiteral, double.MaxValue),
            ("0x1.ffffffffffffef8p1023", AbstractFloatLiteral, double.MaxValue), ("0x1.fffffffffffff7p1023", AbstractFloatLiteral, double.MaxValue),

            // The smallest ones. What is even closer to 0 becomes 0, except for a hexadecimal number with a suffix.
            ("5.960464477539063e-8h", F16Literal, 1.0 / (1 << 24)), ("0x1p-24h", F16Literal, 1.0 / (1 << 24)), ("1e-10h", F16Literal, 0),
            ("1.401298464324817e-45f", F32Literal, float.Epsilon), ("0x.8p-148f", F32Literal, float.Epsilon), ("1e-46f", F32Literal, 0), ("0x1.8p-148f", F32Literal, 3 * (double)float.Epsilon),
            ("4.9406564584124654e-324", AbstractFloatLiteral, double.Epsilon), ("0x1p-1074", AbstractFloatLiteral, double.Epsilon), ("1e-324", AbstractFloatLiteral, 0),
            ("0x1p-1076", AbstractFloatLiteral, 0), ("0x1p-99999999999999999999", AbstractFloatLiteral, 0), ("1e-99999999999999999999", AbstractFloatLiteral, 0),
            ("1e-18446744073709551616", AbstractFloatLiteral, 0), ("0x1p-18446744073709551616", AbstractFloatLiteral, 0),

            // Every digit counts, but in a hexadecimal number only the first 16 of them, from the first that is not 0.
            ("9007199254740993.", AbstractFloatLiteral, 9007199254740992), ("9007199254740993.00000000000000000000000000000000000001", AbstractFloatLiteral, 9007199254740994),
            ("123456789012345678901234567890.", AbstractFloatLiteral, 123456789012345678901234567890.0), ("0x100000000000000000000p-80", AbstractFloatLiteral, 1),
            ("0x1.000000000000081p0", AbstractFloatLiteral, Math.BitIncrement(1.0)), ("0x0.00010000000000000801p16", AbstractFloatLiteral, 1), ("0x1.0000000000000001p0f", F32Literal, 1),
        ];
        foreach ((string text, TokenKind kind, double value) in numbers)
        {
            Token token = Read(text).Single();
            Check.Equal((kind, 0, text.Length, value), (token.Kind, token.Start, token.Length, token.Float), $"The number {text}");
        }

        // An exponent makes up for zeros, however many there are.
        string zeros = new('0', 5000);
        Check.Equal(2.5, Read($"0.{zeros}25e5001").Single().Float, "Zeros behind the point");
        Check.Equal(2.5, Read($"25{zeros}e-5001").Single().Float, "Zeros before the point");
        Check.Equal(2.5, Read($"0x.{zeros}28p20004").Single().Float, "Hexadecimal zeros behind the point");
        Check.Equal(2.5, Read($"0x28{zeros}p-20004").Single().Float, "Hexadecimal zeros before the point");
        Check.Equal(1L, Read($"0x{zeros}1").Single().Integer, "Zeros before an integer");
    }

    private static void BrokenNumbersAreProblems()
    {
        (string Fault, string[] Numbers)[] faults =
        [
            ("is no number: a whole number does not begin with 0", ["0123", "00", "01u", "012f"]),
            ("is no number: it has no digits", ["0x", "0X.", "0x.p2", "0xg"]),
            ("is no number: its exponent has no digits", ["1e", "1.ef", "1.0e+f", ".5e-", "1.1eh", "0x1p", "0x1Px", "0x1.00000001pf0"]),
            ("is no number: it would be one without 'abc'", ["12abc", "0.5fabc"]),
            ("is no number: it would be one without '32'", ["1f32", "1u32", "0x1p1f32"]),
            ("is no number: it would be one without 'u'", ["1.5u", "1e5u", "0x1p3u", "1uu"]),
            ("is no number: it would be one without 'i'", ["1.i", "0x1.i"]),
            ("is no number: it would be one without 'h'", ["0xf.h", "0x3h"]),
            ("is no number: it would be one without 'p5'", ["1p5", "1.5p5"]),
            ("is no number: it would be one without '_000'", ["1_000"]),
            ("is no number: it would be one without 'é'", ["5é", "0xeé"]),

            ("is too large for i32, where the largest number is 2147483647", ["2147483648i", "0x80000000i"]),
            ("is too large for u32, where the largest number is 4294967295", ["4294967296u", "0x100000000u"]),
            ("is too large for AbstractInt, where the largest number is 9223372036854775807", ["9223372036854775808", "0x8000000000000000", "0xFFFFFFFFFFFFFFFFF"]),
            ("is too large for f16, where the largest number is 65504", ["65504.00000000001h", "65505h", "1e5h", "0x1p16h", "0x1.ffep15h"]),
            ("is too large for f32, where the largest number is 3.4028234663852886E+38",
                ["3.4028235e38f", "3.4028234663852890e38f", "1.0e+999999999999f", "0x1.0p+999999999999f", "0x1p128f", "0x1.ffffffp127f"]),
            // The last two would have an exponent of 0 if it had 64 bits only.
            ("is too large for AbstractFloat, where the largest number is 1.7976931348623157E+308",
                ["1.7976931348623159e308", "1e309", "0x1p1024", "0x1.fffffffffffff8p1023", "0xFFFFFFFFFFFFFFFFp960", "1e18446744073709551616", "0x1p18446744073709551616"]),

            ("has to fit into f16 exactly, as a hexadecimal number with a suffix, and it does not", ["0x1.002p0h", "0x1p-25h"]),
            ("has to fit into f32 exactly, as a hexadecimal number with a suffix, and it does not", ["0x1.00000001p0f", "0x1.000001p0f", "0x1p-150f", "0x1.8p-149f"]),
        ];
        foreach ((string fault, string text) in faults.SelectMany(fault => fault.Numbers, (fault, number) => (fault.Fault, number)))
        {
            Token[] tokens = Read($"({text})", out IReadOnlyList<Problem> problems);
            Check.Equal(new Problem(1, text.Length, $"'{text}' {fault}."), problems.Single(), $"The problem of {text}");
            // It is a number all the same, so that nothing else seems to be wrong.
            Check.True(tokens.Length == 4 && tokens[1].Kind is >= AbstractIntLiteral and <= F16Literal, $"{text} is read as one number.");
            Check.Equal(new Token(tokens[1].Kind, 1, text.Length), tokens[1], $"The token of {text}");
        }

        string digits = new('1', 1000);
        Check.Equal(new Problem(0, 1001, $"'{digits[..40]}…' is no number: it would be one without 'z'."), GetProblem(digits + "z"), "A message about a long number");

        // Here, it ends early, and something else follows.
        Check.Equal("1.|.5|.|.2|.|x", Join("1..5. .2 .x"), "Points and numbers");
        Check.Equal("'1.e' is no number: its exponent has no digits.", GetProblem("1.e&2f").Message, "An exponent that another sign follows");
        Check.Equal("'0x1p' is no number: its exponent has no digits.", GetProblem("0x1p^").Message, "An exponent that another sign follows");
    }

    private static void NumbersAreRoundedToTheNearest()
    {
        var random = new Random(1);
        for (int i = 0; i < 3000; i++)
        {
            string digits = string.Concat(Enumerable.Range(0, random.Next(1, 24)).Select(_ => (char)('0' + random.Next(10))));
            int point = random.Next(digits.Length + 1);
            foreach ((string suffix, int range, Func<double, double> up, Func<double, double> down) in new (string, int, Func<double, double>, Func<double, double>)[]
            {
                ("", 330, Math.BitIncrement, Math.BitDecrement),
                ("f", 50, value => MathF.BitIncrement((float)value), value => MathF.BitDecrement((float)value)),
                ("h", 9, value => (double)Half.BitIncrement((Half)value), value => (double)Half.BitDecrement((Half)value)),
            })
            {
                int exponent = random.Next(-range, range);
                string text = $"{digits[..point]}.{digits[point..]}e{exponent.ToString(CultureInfo.InvariantCulture)}{suffix}";
                Token token = Read(text, out IReadOnlyList<Problem> problems)[0];

                // To compare them exactly, everything is multiplied by the same powers of 2 and of 10. That makes whole numbers.
                int power = exponent - (digits.Length - point);
                BigInteger tens = BigInteger.Pow(10, Math.Max(-power, 0));
                BigInteger exact = (BigInteger.Parse(digits, CultureInfo.InvariantCulture) << 1200) * BigInteger.Pow(10, Math.Max(power, 0));
                BigInteger Scale(double value) =>
                    value == 0 ? 0 : (new BigInteger(Math.ScaleB(value, 52 - Math.ILogB(value))) << (1200 - 52 + Math.ILogB(value))) * tens;

                // A number with a suffix is rounded to 64 bits first. In very rare cases, it then misses the nearest one, but not here.
                double largest = suffix switch { "" => double.MaxValue, "f" => float.MaxValue, _ => (double)Half.MaxValue };
                Check.Equal(exact > Scale(largest), problems.Count > 0, $"Whether {text} is too large");
                if (problems.Count > 0)
                    continue;
                BigInteger distance = BigInteger.Abs(exact - Scale(token.Float));
                if (token.Float < largest)
                    Check.True(distance <= BigInteger.Abs(exact - Scale(up(token.Float))), $"No number is closer to {text} than {token.Float:R}, but the next one is.");
                if (token.Float > 0)
                    Check.True(distance <= BigInteger.Abs(exact - Scale(down(token.Float))), $"No number is closer to {text} than {token.Float:R}, but the one before is.");
            }

            // A hexadecimal number has the same bits, or there is no such number.
            long significand = random.NextInt64(1L << random.Next(1, 30));
            int shift = random.Next(-160, 130);
            double value = Math.ScaleB(significand, shift);
            foreach ((string suffix, bool fits) in new[] { ("", true), ("f", value == (float)value && float.IsFinite((float)value)), ("h", value == (double)(Half)value && Half.IsFinite((Half)value)) })
            {
                string text = $"0x{significand:x}p{shift.ToString(CultureInfo.InvariantCulture)}{suffix}";
                Token token = Read(text, out IReadOnlyList<Problem> problems)[0];
                Check.Equal(fits, problems.Count == 0, $"Whether there is a number {text}");
                Check.Equal(fits ? value : 0, token.Float, $"The value of {text}");
            }
        }
    }

    /// <summary>Here, a module is written with ‹ and › where its template lists have to begin and to end.</summary>
    private static void CheckTemplateLists(string marked)
    {
        string source = marked.Replace('‹', '<').Replace('›', '>');
        var found = new StringBuilder(source);
        foreach (Token token in Read(source))
        {
            if (token.Kind is TemplateArgsStart or TemplateArgsEnd)
                found[token.Start] = token.Kind == TemplateArgsStart ? '‹' : '›';
        }

        Check.Equal(marked, found.ToString(), "Where the template lists are");
    }

    private static void TemplateListsAreFound()
    {
        // The examples in the text of the specification.
        CheckTemplateLists("vec3‹f32›");
        CheckTemplateLists("var‹storage,read_write› x");
        CheckTemplateLists("array‹vec4‹f32››");
        CheckTemplateLists("A ( B ‹ C, D › ( E ) )");
        CheckTemplateLists("array‹i32,select(2,3,a>b)›");
        CheckTemplateLists("a[b<d]>()");
        CheckTemplateLists("A‹B<<C›");
        CheckTemplateLists("A‹B<=C›");
        CheckTemplateLists("A‹(B>=C)›");
        CheckTemplateLists("A‹(B!=C)›");
        CheckTemplateLists("A‹(B==C)›");
        CheckTemplateLists("a<b || c>d");

        // What the tests of its grammar have, as far as there is something to tell apart.
        string[] cases =
        [
            "const z = a<b;", "const z = a>b;", "const z = (a<b)>c;", "const z = a<(b>c);", "const z = a((b<c), d>(e));", "const z = a<b[c];",
            "const z = a<b[select(1,2,c>(d))];", "const z = a<b[c>(d)];", "alias z = a<b;c>d();", "fn z() {if a < b {} else if c > d {}}", "alias z = a<b&&c>;",
            "const z = a<b&&c>d;", "alias z = a<b<c||d>>;", "const z = a‹b›();", "alias z = a‹b›c;", "alias z = a‹b›=c;", "alias z = a‹b›>=c;", "alias z = a‹b›>c>;",
            "alias z = array‹vec3‹i32›,5›;", "const z = a(b‹c, d›(e));", "const z = a‹1+2›();", "const z = a‹1,b›();", "const z = a‹b,c›=d;", "const z = a‹b,c›==d;",
            "const z = a‹b,c›=d>();", "alias z = a‹b‹c››=;", "const z = a‹b›c>();", "const z = a<b‹c›();", "const z = a‹b‹c››();", "const z = a‹b‹c›()›();", "alias z = a‹b›.c;",
            "alias z = a‹(b&&c)›;", "alias z = a‹(b||c)›d;", "alias z = a‹b‹(c||d)››;", "alias z = a‹(b>>c)›;", "alias z = a‹(b<<c)›;", "alias z = a‹1<<c›;",
            "alias z = a‹1<<c‹d›()›;", "const z = a<<c;", "const z = a<=c;", "const z = a<=c>;", "fn foo() { a<<=c; }", "fn foo() { a>>=c; }", "const z = a>>c;",
            "alias z = array<f32,select(1,2,x=b)>;", "alias z = array<f32,select(1,2,x+=b)>;", "alias z = array<f32,select(1,2,x-=b)>;", "alias z = array<f32,select(1,2,x*=b)>;",
            "alias z = array<f32,select(1,2,x/=b)>;", "alias z = array<f32,select(1,2,x%=b)>;", "alias z = array<f32,select(1,2,x&=b)>;", "alias z = array<f32,select(1,2,x|=b)>;",
            "alias z = array<f32,select(1,2,x^=b)>;", "alias z = array<f32,select(1,2,x<<=b)>;", "alias z = array<f32,select(1,2,x>>=b)>;", "alias z = array‹f32,2›>1>;", "alias z = a‹2›1>;",
            "alias z = a‹1!=2›;", "alias z = a‹!2›;", "alias z = a‹1==2›;", "alias a = array‹f32,(2>>1)›;", "alias z = array‹f32,select(1,2,x<b)›;", "alias z = array‹f32,select(1,2,x>=b)›;",
            "alias z = a<=>;", "alias z = a‹b›=c>;", "var‹workgroup› w: array‹vec3‹f32›,(vec‹i32›(1).x)›;", "const c = array‹a›b>;", "fn f(p: ptr‹function,i32›) {}",
            "alias t = array‹t,(1<2)›;",
        ];
        foreach (string text in cases)
            CheckTemplateLists(text);

        // By the text of the algorithm, the = in <= is an assignment unless a name comes before it, and ends the list. Its assumption 4 says that it is a
        // comparison, and all browsers take it for one.
        CheckTemplateLists("array‹i32, 1<=2›()");
        CheckTemplateLists("array‹i32, select(1, 2, (a)<=2)›()");

        // Space and comments are nowhere in the way.
        CheckTemplateLists("a /* < */ ‹ // >\n b /* > */ ›()");
        // Not everything that looks like a name can have a list. The first of these are values.
        CheckTemplateLists("true<b>c");
        CheckTemplateLists("false<b>c");
        CheckTemplateLists("true_‹b›c");
        CheckTemplateLists("_<b>c");
        CheckTemplateLists("1<b>c");
        CheckTemplateLists("(a)<b>c");
        // A list begins with the last sign that can be its beginning, and in the same brackets that it ends in.
        CheckTemplateLists("a<b‹c, d[e>f], (g<h), i‹j›k(l>m)›");
        CheckTemplateLists("a<b)>c");
        CheckTemplateLists("(a<b)) c‹d›");
        CheckTemplateLists("a‹b(c<d]›");
        // What was open before the end of a statement does not count behind it.
        CheckTemplateLists("((a<b; c‹d›)");
        CheckTemplateLists("((a<b { c‹d›)");
        CheckTemplateLists("((a<b : c‹d›)");
        CheckTemplateLists("((a<b = c‹d›)");
        CheckTemplateLists("a } < b >");
        CheckTemplateLists("a‹ } ›");
        CheckTemplateLists("a‹›");
    }

    private static void TheAlgorithmFindsTheSame()
    {
        string[] pieces =
        [
            "a<", "a<", "a<", "b1 <", "var<", ">", ">", ">", ">", ">", ">", "a", "true", "1", "2.5f", "0x1p3", " ", " ", " ", "/* < */", "// >\n", "<", "<<", ">>", "<=", ">=", "==", "!=",
            "!", "=", "+=", "<<=", "(", "(", "(", ")", ")", ")", "[", "]", ",", ",", ";", ":", "{", "}", "&&", "||", "&", "|", "+", "-", ".",
        ];
        // The algorithm goes by single characters, and this makes a difference here. But nothing like that can be in a module that is right.
        var different = new Regex(@"[-+&|]==|<<==|>>=|->");
        var random = new Random(1);
        int compared = 0, lists = 0;
        for (int i = 0; i < 100_000; i++)
        {
            string source = string.Concat(Enumerable.Range(0, random.Next(2, 25)).Select(_ => pieces[random.Next(pieces.Length)]));
            Token[] tokens = Read(source, out IReadOnlyList<Problem> problems);
            if (problems.Count > 0 || different.IsMatch(source))
                continue;
            compared++;
            List<(int Start, int End)> expected = DiscoverTemplateLists(source);
            lists += expected.Count;
            string found = string.Join(" ", tokens.Where(token => token.Kind is TemplateArgsStart or TemplateArgsEnd).Select(token => (token.Start, token.Kind)).Order());
            string wanted = string.Join(" ", expected.SelectMany(list => new[] { (list.Start, TemplateArgsStart), (list.End, TemplateArgsEnd) }).Order());
            Check.Equal(wanted, found, $"The template lists of \"{source}\"");
        }

        Check.True(compared > 50_000 && lists > 20_000, $"There was enough to compare: {compared} sources with {lists} lists.");
    }

    /// <summary>The algorithm of the specification, step by step and with its names. It is only as fast as it needs to be here.</summary>
    private static List<(int Start, int End)> DiscoverTemplateLists(string text)
    {
        var discoveredTemplateLists = new List<(int Start, int End)>();
        var pending = new Stack<(int Position, int Depth)>();
        int currentPosition = 0, nestingDepth = 0;
        var blankspaceAndComments = new Regex(@"\G(?:\s|/\*.*?\*/|//[^\n]*)+", RegexOptions.Singleline);
        var literals = new Regex(@"\G(?:0x1p3|[0-9]*\.[0-9]+f?|[0-9]+\.?f?|(?:true|false)\b)");
        var identifier = new Regex(@"\G[A-Za-z_][A-Za-z_0-9]*");
        bool Advance(Regex pattern)
        {
            Match match = pattern.Match(text, currentPosition);
            currentPosition += match.Length;
            return match.Success;
        }

        bool Appears(string sign) => string.CompareOrdinal(text, currentPosition, sign, 0, sign.Length) == 0;
        bool Skip(string sign)
        {
            bool appears = Appears(sign);
            currentPosition += appears ? sign.Length : 0;
            return appears;
        }

        while (true)
        {
            while (Advance(blankspaceAndComments) || Advance(literals))
            {
            }

            if (currentPosition >= text.Length)
                return discoveredTemplateLists;

            if (Advance(identifier))
            {
                Advance(blankspaceAndComments);
                if (Appears("<"))
                {
                    pending.Push((currentPosition, nestingDepth));
                    currentPosition++;
                    if (Skip("<") || Skip("="))
                        pending.Pop();
                }
            }
            else if (Appears(">"))
            {
                if (pending.TryPeek(out (int Position, int Depth) top) && top.Depth == nestingDepth)
                {
                    discoveredTemplateLists.Add((top.Position, currentPosition));
                    pending.Pop();
                    currentPosition++;
                }
                else
                {
                    currentPosition++;
                    Skip("=");
                }
            }
            else if (Skip("(") || Skip("["))
            {
                nestingDepth++;
            }
            else if (Skip(")") || Skip("]"))
            {
                while (pending.TryPeek(out (int Position, int Depth) top) && top.Depth >= nestingDepth)
                    pending.Pop();
                nestingDepth = Math.Max(0, nestingDepth - 1);
            }
            else if (Skip("!"))
            {
                Skip("=");
            }
            else if (Skip("="))
            {
                if (!Skip("="))
                {
                    nestingDepth = 0;
                    pending.Clear();
                }
            }
            else if (Skip(";") || Skip("{") || Skip(":"))
            {
                nestingDepth = 0;
                pending.Clear();
            }
            else if (Skip("&&") || Skip("||"))
            {
                while (pending.TryPeek(out (int Position, int Depth) top) && top.Depth >= nestingDepth)
                    pending.Pop();
            }
            else if (Skip("<"))
            {
                // These two steps are not in the specification. See the other test for the reason.
                if (!Skip("<"))
                    Skip("=");
            }
            else
            {
                currentPosition++;
            }
        }
    }

    private static void UnknownCharactersAreProblems()
    {
        Token[] tokens = Read("a # b", out IReadOnlyList<Problem> problems);
        Check.Equal(new Problem(2, 1, "The character '#' (U+0023) has no meaning in WGSL."), problems.Single(), "The problem");
        Check.Equal("Identifier Unknown Identifier End", string.Join(" ", tokens.Select(token => token.Kind)), "The tokens");
        Check.Equal(new Token(Unknown, 2, 1), tokens[1], "The token in its place");

        foreach (string next in new[] { "1", ".5", "a", "_", "_a", "é", "+", ")", " ", "\n", "//", "/**/" })
            Check.Equal(new Problem(0, 1, problems[0].Message), GetProblem($"#{next}"), "The character with something else behind it");

        // What stands together is one problem.
        Check.Equal(new Problem(1, 3, "The character '\"' (U+0022) has no meaning in WGSL."), GetProblem("a\"\\$b"), "Three characters");
        Check.Equal(new Problem(0, 4, "The character '😀' (U+1F600) has no meaning in WGSL."), GetProblem("😀🎉+"), "Two characters of two units each");
        Check.Equal(new Problem(0, 1, "The character U+0000 has no meaning in WGSL."), GetProblem("\0"), "The character that no source can have");
        Check.Equal(new Problem(5, 1, "The character U+0000 has no meaning in WGSL."), GetProblem("const\0name : i32 = 0;"), "It does not separate either");
        // Half of a character counts as the replacement character, which the API would make of it.
        Check.Equal(new Problem(1, 1, "The character '\uFFFD' (U+FFFD) has no meaning in WGSL."), GetProblem("a\uD83Db"), "The first half of a character");
        Check.Equal(new Problem(0, 1, "The character '\uFFFD' (U+FFFD) has no meaning in WGSL."), GetProblem("\uDE00b"), "The second half of a character");
        Read("// \uD83D\n");

        // Three kinds of problems, in the order of the source.
        Read("#a 0x /*", out problems);
        Check.Equal("0 3 6", string.Join(" ", problems.Select(problem => problem.Start)), "The places of all problems");

        // A file that is something else altogether does not fill the memory with messages.
        tokens = Read(string.Concat(Enumerable.Repeat("# ", 1000)), out problems);
        Check.Equal((1001, ProblemList.Most), (tokens.Length, problems.Count), "Tokens and problems of a file that is no WGSL");
        Check.Equal(2 * (ProblemList.Most - 1), problems[^1].Start, "The place of the last problem that is told");
    }

    private static void AnythingCanBeRead()
    {
        string[] pieces =
        [
            "a", "_", "é", "𐰓", "\u0301", "fn", "var", "true", "enum", "0", "00", "7", "9999999999", ".", "e", "E+", "e-", "x", "0x", "0x.", "p", "p-", "f", "h", "i", "u", "<", ">", "=", "!", "&",
            "|", "-", "+", "/", "*", "/*", "*/", "//", "\n", "\r", " ", "\u2028", "(", ")", "[", "]", "{", "}", ";", ":", ",", "@", "%", "^", "~", "#", "\"", "\0", "\uD83D", "\uDE00", "😀", "\uFEFF",
        ];
        var random = new Random(1);
        for (int i = 0; i < 50_000; i++)
        {
            string source = string.Concat(Enumerable.Range(0, random.Next(1, 15)).Select(_ => pieces[random.Next(pieces.Length)]));
            try
            {
                CheckTokens(source);
            }
            catch (Exception exception)
            {
                throw new CheckFailedException($"With \"{source}\" ({string.Join(" ", source.Select(unit => ((int)unit).ToString("X4")))}): {exception}");
            }
        }
    }

    /// <summary>What has to be so for every source.</summary>
    private static void CheckTokens(string source)
    {
        Token[] tokens = Read(source, out IReadOnlyList<Problem> problems);
        int position = 0;
        foreach (Token token in tokens)
        {
            Check.True(token.Start >= position, "No token begins before the end of the last one.");
            Check.Equal(0, Read(source[position..token.Start], out _).Length - 1, "Tokens in what was skipped");
            position = token.Start + token.Length;
            Check.Equal(token.Kind == End, token.Length == 0, "Only the end has no length, for a token");

            // Alone, it is the same again. Only template lists take more than one.
            Token alone = Read(source.Substring(token.Start, token.Length), out _)[0];
            TokenKind kind = token.Kind switch { TemplateArgsStart => LessThan, TemplateArgsEnd => GreaterThan, _ => token.Kind };
            Check.Equal(token with { Kind = kind, Start = 0 }, alone, "The token alone");
        }

        Check.Equal(source.Length, position, "The end");
        Check.Equal(tokens.Count(token => token.Kind == TemplateArgsStart), tokens.Count(token => token.Kind == TemplateArgsEnd), "Template lists that begin and that end");
        foreach (Problem problem in problems)
            Check.True(problem.Length > 0 && problem.Start + problem.Length <= source.Length, $"A problem is somewhere in the source: {problem}");
        foreach (Token token in tokens.Where(token => token.Kind == Unknown))
            Check.True(problems.Any(problem => problem.Start == token.Start), "There is a problem for each token that is unknown.");
    }

    private static void LongSourcesAreRead()
    {
        const int length = 1 << 20;
        static string Repeat(string text, int times) => new StringBuilder().Insert(0, text, times).ToString();
        (string Source, int Tokens)[] sources =
        [
            (new('<', length), length / 2), (new('>', length), length / 2), (new('=', length), length / 2), (new('-', length), length / 2), (new('(', length), length), (new(')', length), length),
            // Half of the signs at the end of the second one end a list, and the others make up pairs.
            (Repeat("a<", length / 2), length), (Repeat("a<", length / 4) + new string('>', length / 2), length / 8 * 7), (Repeat("a<b>", length / 4), length),
            (Repeat("a<(", length / 8) + new string(')', length / 8), length / 2), (Repeat("a<b&&", length / 8), length / 2), (Repeat("a<", length / 4) + ";" + Repeat("a<", length / 4), length + 1),
            (Repeat("/*", 10_000) + Repeat("*/", 10_000), 0), (Repeat("/*", length / 2), 1), (Repeat("/*/", length / 4), 1), (Repeat("/**/", length / 4), 0), (Repeat("//\n", length / 4), 0),
            (new('/', length), 0), ("/*" + new string('*', length) + "/", 0), ("/*" + new string('\0', length) + "*/", 0),
            (new('1', length), 1), ("0x" + new string('F', length), 1), ("0." + new string('0', length) + "1", 1), ("1e" + new string('9', length) + "f", 1), ("0x.8p-" + new string('0', length) + "1h", 1),
            (Repeat("1.", length / 2), length / 2), (Repeat("1 ", length / 2), length / 2), (Repeat("0x ", length / 4), length / 4),
            (new('a', length), 1), (new('_', length), 1), (Repeat("𐰓", length / 2), 1), (Repeat("enum ", length / 8), length / 8),
            (new(' ', length), 0), (new('#', length), 1), (new('\uD83D', length), 1), (Repeat("# ", length / 2), length / 2),
        ];
        var watch = Stopwatch.StartNew();
        foreach ((string source, int tokens) in sources)
            Check.Equal(tokens, Read(source, out _).Length - 1, $"Tokens of {source[..8]}…");

        // It takes about a second. If the time grew faster than the length, it would be hours.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"The time does not grow faster than the length, but all of this took {watch.Elapsed}.");
    }
}
