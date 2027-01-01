using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>The rules for the text of a shader (roadmap M4-1). Each has a shader that keeps it and one that breaks it.</summary>
internal static class SourceTextTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("text: any character may stand in a comment", CommentsMayHoldAnything));
        tests.Add(("text: any character may stand in what the preprocessor removes", RemovedPartsMayHoldAnything));
        tests.Add(("text: only the characters of the language may stand in the shader itself", CodeMayNotHoldEverything));
        tests.Add(("text: a backslash joins two lines, even inside a name or a comment", BackslashJoinsLines));
        tests.Add(("text: a backslash anywhere else is an error", BackslashElsewhereIsAnError));
        tests.Add(("text: names and numbers have up to 256 characters", TokensHaveALargestLength));
        tests.Add(("text: all kinds of numbers are read", NumbersAreRead));
        tests.Add(("text: what only looks like a number is refused", BadNumbersAreRefused));
        tests.Add(("text: lines are counted across all line ends, comments and joined lines", LinesAreCounted));
        tests.Add(("text: a comment needs an end", CommentsNeedAnEnd));
        tests.Add(("text: a NUL ends the shader", NulEndsTheShader));
        tests.Add(("text: words of later versions are ordinary names, reserved words are not", WordsAreSorted));
        tests.Add(("text: a shader has a largest length", ShadersHaveALargestLength));
    }

    private static void CommentsMayHoldAnything()
    {
        Reading.Accept("// 你好 \"$@`'\\ \ud800 \n/* é \0".Replace("\0", "\u0001") + " */" + Reading.Main);
        Reading.Accept("/* a // b */ float a; // c /* d" + Reading.Main);
        Reading.Accept("//" + new string('a', 300) + Reading.Main);
    }

    private static void RemovedPartsMayHoldAnything()
    {
        Reading.Accept("#ifdef __cplusplus\n#line 42 \"foo.glsl\"\n\"@$` é\n#error don't\n#nothing @\n#endif" + Reading.Main);
        Reading.Accept("#define UNUSED \"@\"\n#define FIRST(a, b) a\nfloat x = FIRST(1., @);" + Reading.Main);
        Reading.Accept("#pragma something @ $" + Reading.Main);
    }

    private static void CodeMayNotHoldEverything()
    {
        foreach (string character in new[] { "@", "$", "`", "\"", "'", "é", "你", "\ud800", "\u0001", "\u00a0", "\ufeff" })
            Reading.Refuse("float a;\n" + character + Reading.Main, 2, "character is not allowed");
        Reading.Refuse("#define AT @\n\nfloat a = AT;" + Reading.Main, 3, "'@'");
        Reading.Refuse("float a; # define B" + Reading.Main, 1, "'#'");
    }

    private static void BackslashJoinsLines()
    {
        AssertEx.AreEqual("abc = 1 ;", Reading.Tokens("ab\\\nc = 1;"));
        AssertEx.AreEqual("abc = 1 ;", Reading.Tokens("a\\\r\nb\\\rc = 1;"));
        AssertEx.AreEqual("c", Reading.Tokens("// a \\\nb\nc"));
        AssertEx.AreEqual("c", Reading.Tokens("/\\\n/ a\nc"));
        AssertEx.AreEqual("1.0", Reading.Tokens("#define ONE \\\n  1.0\nONE"));
    }

    private static void BackslashElsewhereIsAnError()
    {
        Reading.Refuse("float a; \\ float b;" + Reading.Main, 1, "'\\'");
        Reading.Refuse("float a; \\ \n float b;" + Reading.Main, 1, "'\\'");
        Reading.Refuse(Reading.Main + "\\", 3, "'\\'");
    }

    private static void TokensHaveALargestLength()
    {
        string longest = new('a', 256);
        Reading.Accept($"float {longest};" + Reading.Main);
        Reading.Refuse($"float {longest}a;" + Reading.Main, 1, "longer than 256");
        Reading.Accept($"float a = 1.{new string('0', 254)};" + Reading.Main);
        Reading.Refuse($"float a = 1.{new string('0', 255)};" + Reading.Main, 1, "longer than 256");

        // This one counts even in parts that are never used.
        Reading.Refuse($"#if 0\n{longest}a\n#endif" + Reading.Main, 2, "longer than 256");
        Reading.Refuse($"#define UNUSED {longest}a" + Reading.Main, 1, "longer than 256");
    }

    private static void NumbersAreRead()
    {
        foreach (string number in new[] { "0", "7", "00", "017", "0x1F", "0Xab", "4294967295", "4294967296" })
            AssertEx.AreEqual(GlslTokenKind.IntegerLiteral, Reading.TokenList(number).Single().Kind, number);
        foreach (string number in new[] { "1.", ".5", "1.5", "1e5", "1E+5", "1.e-5", ".5e5", "08.5", "09e1", "1e400" })
            AssertEx.AreEqual(GlslTokenKind.FloatLiteral, Reading.TokenList(number).Single().Kind, number);

        AssertEx.AreEqual("0xe + 1", Reading.Tokens("0xe+1"));
        AssertEx.AreEqual("1.5 - .5", Reading.Tokens("1.5-.5"));
        AssertEx.AreEqual("a . x", Reading.Tokens("a.x"));
    }

    private static void BadNumbersAreRefused()
    {
        foreach (string number in new[] { "0x", "0xG", "09", "1e", "1e+", "1.2.3", "12abc", "1..2", "0b1", "1_0", "1.x", "0x1.5" })
            Reading.Refuse($"float a = {number};" + Reading.Main, 1, "invalid number");
        Reading.Refuse("float a = 1.5f;" + Reading.Main, 1, "suffix");
        Reading.Refuse("int a = 1u;" + Reading.Main, 1, "unsigned");
    }

    private static void LinesAreCounted()
    {
        foreach ((string text, int line) in new[]
        {
            ("@", 1), ("\n\n@", 3), ("\r\r@", 3), ("\r\n\r\n@", 3),

            // Only a line feed after a carriage return belongs to it.
            ("\n\r\n\r@", 4),
            ("/* a\n b\r\n c */ @", 3), ("// a\n@", 2), ("float a;\\\n\\\n @", 3), ("a\\\nb;\n@", 3),
        })
        {
            // Only the preprocessor runs here, because the parser would stop before it gets that far.
            var diagnostics = new GlslDiagnostics(GlslLimits.Default);
            var preprocessor = new GlslPreprocessor(text, GlslExtensions.None, GlslVersion.Es100, GlslLimits.Default, diagnostics);
            while (preprocessor.Next().Kind != GlslTokenKind.EndOfFile)
            {
            }

            GlslDiagnostic error = diagnostics.Items.Single();
            AssertEx.AreEqual(line, error.Position.Line, $"Wrong line in {Reading.Quote(text)}: {error}");
        }
    }

    private static void CommentsNeedAnEnd()
    {
        Reading.Refuse(Reading.Main + "/* a\n * b", 4, "comment has no end");
        Reading.Refuse("*/" + Reading.Main, 1, "syntax error");
    }

    private static void NulEndsTheShader()
    {
        Reading.Accept(Reading.Main + "\0 @ {");
        AssertEx.AreEqual("a", Reading.Tokens("a // \0\nb"));
    }

    private static void WordsAreSorted()
    {
        Reading.Accept("float uint, layout, smooth, centroid, texture, sample, buffer, shared, patch, case;" + Reading.Main);
        foreach (string word in new[] { "asm", "goto", "switch", "default", "double", "half", "sampler3D", "sizeof", "using", "input" })
            Reading.Refuse($"float {word};" + Reading.Main, 1, "reserved");
        foreach (string word in new[] { "in", "vec2", "true", "struct", "discard" })
            Reading.Refuse($"float {word};" + Reading.Main, 1, "syntax error");
    }

    private static void ShadersHaveALargestLength()
    {
        GlslLimits limits = GlslLimits.Default with { SourceLength = 100 };
        Reading.Accept(Reading.Main.PadRight(100), limits: limits);
        Reading.Refuse(Reading.Main.PadRight(101), 1, "longer than 100 characters", limits: limits);
    }
}
