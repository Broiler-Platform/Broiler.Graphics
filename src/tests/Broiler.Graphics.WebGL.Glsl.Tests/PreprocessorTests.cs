using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>Macros, conditions and the other directives (roadmap M4-2).</summary>
internal static class PreprocessorTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("macros: replacement gives the tokens that C++ gives", MacrosAreReplaced));
        tests.Add(("macros: tokens from a macro are where the call ends", MacroTokensHaveThePlaceOfTheCall));
        tests.Add(("macros: a name can be defined again only in the same way", MacrosAreDefinedOnce));
        tests.Add(("macros: names that belong to the language are out of reach", LanguageNamesAreProtected));
        tests.Add(("macros: a call has to fit its macro", CallsHaveToFit));
        tests.Add(("conditions: numbers and operators", ConditionsAreWorkedOut));
        tests.Add(("conditions: what is wrong in one is reported", BadConditionsAreRefused));
        tests.Add(("conditions: exactly one part is used", OnePartIsUsed));
        tests.Add(("conditions: every #if has an end, and nothing else has", ConditionsAreBalanced));
        tests.Add(("directives: #version comes first and says 100", VersionIsChecked));
        tests.Add(("directives: #extension changes what is available", ExtensionsAreSwitched));
        tests.Add(("directives: #line changes the numbers of the lines after it", LineIsFollowed));
        tests.Add(("directives: #pragma can make varyings invariant", PragmaIsRead));
        tests.Add(("directives: #error and unknown directives are errors", ErrorsAreErrors));
        tests.Add(("limits: macros cannot ask for more work than allowed", MacroWorkIsLimited));
        tests.Add(("limits: deep calls and conditions end in a message", DepthIsLimited));
    }

    private static void MacrosAreReplaced()
    {
        foreach ((string text, string tokens) in new[]
        {
            ("#define A 1.\nA B", "1. B"),
            ("#define A\nx A y", "x y"),
            ("#define A(x) (x*2.)\nA(1.) A (3.) A", "( 1. * 2. ) ( 3. * 2. ) A"),
            ("#define A (x) 1.\nA", "( x ) 1."),
            ("#define A(x) [x]\nA((1,2)) A() A(\n3\n)", "[ ( 1 , 2 ) ] [ ] [ 3 ]"),
            ("#define A(x,y) y x\nA(1,2) A(,) A(,3)", "2 1 3"),
            ("#define A() 1\nA() A( )", "1 1"),

            // A macro does not replace itself, neither directly nor through others.
            ("#define A A+1\nA", "A + 1"),
            ("#define A B\n#define B A\nA B", "A B"),
            ("#define f(x) x f\nf(1)(2)", "1 f ( 2 )"),
            ("#define f(x) x\nf(f)(1)", "f ( 1 )"),

            // Arguments are replaced before they are put in, so this is no recursion.
            ("#define f(x) (x+1)\nf(f(f(0)))", "( ( ( 0 + 1 ) + 1 ) + 1 )"),
            ("#define f(x) x\n#define c 1,2\nf(c)", "1 , 2"),
            ("#define f(x) x x\n#define a b\nf(a)", "b b"),

            // A replacement can end in the middle of a call.
            ("#define f(x) <x>\n#define g f\ng(1)", "< 1 >"),
            ("#define f(x) <x>\n#define g f(\ng 1)", "< 1 >"),

            // Directives between the parentheses of a call are carried out.
            ("#define f(x) x\nf(\n#define B 1\nB)", "1"),
            ("#define f(x) x\nf(\n#ifdef NO\n1\n#else\n2\n#endif\n)", "2"),

            ("#define A 1\n#undef A\nA", "A"),
            ("#undef NEVER_DEFINED\nA", "A"),
            ("#define float int\nfloat", "int"),
            ("GL_ES __VERSION__ GL_FRAGMENT_PRECISION_HIGH __FILE__", "1 100 1 0"),
            ("/* a */ # /* b */ define /* c */ A /* d\n */ 1\nA", "1"),
        })
        {
            AssertEx.AreEqual(tokens, Reading.Tokens(text), $"{Reading.Quote(text)} gave \"{Reading.Tokens(text)}\".");
        }
    }

    private static void MacroTokensHaveThePlaceOfTheCall()
    {
        List<GlslToken> tokens = Reading.TokenList("#define f(x) x __LINE__\n\nf(\n1)\n__LINE__");
        AssertEx.AreEqual("1@4 4@4 5@5", string.Join(' ', tokens.Select(token => $"{token.Text}@{token.Position.Line}")));

        // An argument is replaced before it goes into the body, so there __LINE__ is its own line. The
        // dEQP test preprocessor.predefined_macros.line_2 asks for exactly this.
        AssertEx.AreEqual("7 , 7 , 5 , 6", Reading.Tokens("#define BBB __LINE__, /*\n */ __LINE__\n#define AAA(a, b) BBB, a, b\n\nAAA(__LINE__,\n__LINE__\n)"));
        Reading.Refuse("#define BAD (1 2)\n\nfloat a = BAD;" + Reading.Main, 3, "'2' : syntax error");
    }

    private static void MacrosAreDefinedOnce()
    {
        foreach (string pair in new[] { "A 1. + 1.|A 1.  +  1.", "A 1. |A 1.", "A(x) x|A(x) x", "A|A", "A/**/1|A 1" })
            Reading.Accept("#define " + pair.Replace("|", "\n#define ") + Reading.Main);
        foreach (string pair in new[] { "A 1.|A 2.", "A 1.+1.|A 1. + 1.", "A(x) x|A(y) y", "A(x) x|A x", "A(x) 1|A(x, y) 1", "A 1|A" })
            Reading.Refuse("#define " + pair.Replace("|", "\n#define ") + Reading.Main, 2, "already defined");
        Reading.Accept("#define A 1.\n#undef A\n#define A 2." + Reading.Main);
    }

    private static void LanguageNamesAreProtected()
    {
        foreach (string name in new[] { "GL_ES", "__LINE__", "__FILE__", "__VERSION__" })
        {
            Reading.Refuse($"#define {name} 1" + Reading.Main, 1, "belongs to the language");
            Reading.Refuse($"#undef {name}" + Reading.Main, 1, "belongs to the language");
        }

        Reading.Refuse("#define GL_MINE 1" + Reading.Main, 1, "reserved");
        Reading.Refuse("#define defined 1" + Reading.Main, 1, "reserved");
        Reading.Refuse("#undef GL_EXT_frag_depth" + Reading.Main, 1, "belongs to the language", GlslExtensions.FragmentDepth);

        // Two underscores only draw a warning.
        GlslDiagnostics diagnostics = Reading.Read("#define a__b 1" + Reading.Main).Diagnostics;
        AssertEx.IsFalse(diagnostics.HasErrors);
        AssertEx.AreEqual(GlslSeverity.Warning, diagnostics.Items.Single().Severity);
    }

    private static void CallsHaveToFit()
    {
        const string Define = "#define A(x, y) x\n#define N() 1\n";
        Reading.Refuse(Define + "float a = A(1.);" + Reading.Main, 3, "not enough arguments");
        Reading.Refuse(Define + "float a = A(1., 2., 3.);" + Reading.Main, 3, "too many arguments");
        Reading.Refuse(Define + "int a = N(1);" + Reading.Main, 3, "too many arguments");
        Reading.Refuse(Define + "float a = A(1.," + Reading.Main, 3, "no closing parenthesis");
        Reading.Refuse(Define + "float a = A(\n#undef A\n1., 2.);" + Reading.Main, 4, "inside its own call");
        Reading.Refuse("#define A(x, x) x" + Reading.Main, 1, "two parameters");
        Reading.Refuse("#define A(1) x" + Reading.Main, 1, "'1'");
        Reading.Refuse("#define A(x" + Reading.Main, 1, "end of line");
    }

    private static void ConditionsAreWorkedOut()
    {
        foreach (string condition in new[]
        {
            "1", "-1", "!0", "~0", "- - 1", "1+2*3==7", "(1+2)*3==9", "7/2==3", "-7/2==-3", "7%4==3", "-7%4==-3", "1<<3==8", "8>>1==4",
            "(3&1)==1", "(3|4)==7", "(3^1)==2", "1||0&&0", "1<2&&2<=2&&3>2&&2>=2", "1!=2", "1<2==1", "0x10==16", "010==8", "1u",

            // 32 bits that wrap, and zeros when shifting to the right.
            "4294967295==-1", "2147483647+1<0", "-2147483648/-1==-2147483648", "-2147483648%-1==0", "-8>>1!=-4",

            // What does not matter is not judged, as long as it is well formed.
            "1||foo", "!(0&&foo)", "1||1/0", "!(0&&(foo+1))",
            "defined GL_ES", "defined(GL_ES)", "!defined foo", "defined ( foo ) || 1", "defined X&&!defined Y", "X==2", "F(2)==4", "F(defined(X))==2",
        })
        {
            AssertEx.AreEqual("yes", Reading.Tokens($"#define X 2\n#define F(a) a*2\n#if {condition}\nyes\n#else\nno\n#endif"), $"#if {condition} does not hold.");
        }
    }

    private static void BadConditionsAreRefused()
    {
        foreach (string condition in new[]
        {
            "", "(1", "1)", "1 1", "1,0", "1?1:0", "1=1", "1.0", "foo", "foo&&0", "0||foo", "1&&foo", "1/0", "1%0", "1<<32", "1<<-1", "1>>32", "4294967296",
            "1||", "&&1", "0&&1+", "0&&()", "defined", "defined(foo", "defined 1", "defined foo)", "@", "E", "M foo", "0&&M foo",
        })
        {
            Reading.Refuse($"#define E\n#define M defined\n#if {condition}\n#endif" + Reading.Main, 3, "ERROR");
        }
    }

    private static void OnePartIsUsed()
    {
        foreach ((string first, string second, string expected) in new[] { ("1", "1", "a"), ("1", "0", "a"), ("0", "1", "b"), ("0", "0", "c") })
            AssertEx.AreEqual(expected, Reading.Tokens($"#if {first}\na\n#elif {second}\nb\n#else\nc\n#endif"));

        // Nothing inside an unused part is looked at, not even its conditions.
        AssertEx.AreEqual("a", Reading.Tokens("#if 0\n#if 1 +\n#elif nonsense\n#else\n#else\n#endif\n#define A 1\n#endif\n#ifndef A\na\n#endif"));
        AssertEx.AreEqual("a", Reading.Tokens("#if 1\na\n#elif 1 +\n#endif"));
        AssertEx.AreEqual("b", Reading.Tokens("#define A B\n#ifdef B\na\n#else\nb\n#endif"));
    }

    private static void ConditionsAreBalanced()
    {
        Reading.Refuse("#if 1\n#if 0" + Reading.Main, 2, "no #endif");
        foreach (string directive in new[] { "#endif", "#else", "#elif 1" })
            Reading.Refuse("\n" + directive + Reading.Main, 2, "no #if");
        Reading.Refuse("#if 1\n#else\n#else\n#endif" + Reading.Main, 3, "an #else came before");
        Reading.Refuse("#if 1\n#else\n#elif 1\n#endif" + Reading.Main, 3, "an #else came before");
        Reading.Refuse("#if 1\n#endif extra" + Reading.Main, 2, "'extra'");
        Reading.Refuse("#ifdef\n#endif" + Reading.Main, 1, "end of line");
    }

    private static void VersionIsChecked()
    {
        foreach (string start in new[] { "#version 100", "/* a */ # version 100 // b", "\n\n#version 100", "#if 0\n#version 300 es\n#endif" })
            Reading.Accept(start + Reading.Main);
        foreach (string version in new[] { "300 es", "200", "99", "4294967396" })
            Reading.Refuse($"#version {version}" + Reading.Main, 1, "version 100");
        Reading.Refuse("#version 100 es" + Reading.Main, 1, "'es'");
        Reading.Refuse("#version" + Reading.Main, 1, "end of line");
        foreach (string before in new[] { "#version 100", "#define A", "#", "#pragma foo", "precision mediump float;" })
            Reading.Refuse(before + "\n#version 100" + Reading.Main, 2, "must come before");
    }

    private static void ExtensionsAreSwitched()
    {
        const GlslExtensions Depth = GlslExtensions.FragmentDepth;
        const string Name = "GL_EXT_frag_depth";
        foreach ((string directives, GlslExtensionBehavior behavior) in new[]
        {
            ("", GlslExtensionBehavior.Disable),
            ($"#extension {Name} : enable", GlslExtensionBehavior.Enable),
            ($"#extension {Name} : require", GlslExtensionBehavior.Require),
            ("#extension all : warn", GlslExtensionBehavior.Warn),

            // The last one counts, for the whole shader, and it may even come after code.
            ($"#extension {Name} : enable\n#extension {Name} : disable", GlslExtensionBehavior.Disable),
            ($"float a;\n#extension {Name} : enable", GlslExtensionBehavior.Enable),
            ($"#if 0\n#extension {Name} : enable\n#endif", GlslExtensionBehavior.Disable),
        })
        {
            AssertEx.AreEqual(behavior, Reading.Accept(directives + Reading.Main, Depth).Extensions[Depth], Reading.Quote(directives));
        }

        AssertEx.AreEqual("1", Reading.Tokens(Name, Depth));
        AssertEx.AreEqual(Name, Reading.Tokens(Name));
        Reading.Accept($"#extension {Name} : enable" + Reading.Main);
        Reading.Refuse($"#extension {Name} : require" + Reading.Main, 1, "not available");
        Reading.Refuse("#extension all : enable" + Reading.Main, 1, "all extensions together");
        Reading.Refuse($"float a;\n#extension {Name} : disable" + Reading.Main, 2, "before any code", Depth);
        foreach (string wrong in new[] { "", " : enable", " GL_x", " GL_x :", " GL_x : maybe", " GL_x : enable now", " 1 : enable" })
            Reading.Refuse("#extension" + wrong + Reading.Main, 1, "unexpected in this directive");
    }

    private static void LineIsFollowed()
    {
        AssertEx.AreEqual("5 0 6 7", Reading.Tokens("#line 5\n__LINE__ __FILE__\n__LINE__\n__LINE__"));
        AssertEx.AreEqual("5 3", Reading.Tokens("#line 5 (1+2)\n__LINE__ __FILE__"));
        AssertEx.AreEqual("77", Reading.Tokens("#define L 77\n#line L\n__LINE__"));

        // This is one expression, not a line and a source.
        AssertEx.AreEqual("2 0", Reading.Tokens("#line 5 -3\n__LINE__ __FILE__"));
        AssertEx.AreEqual(new GlslPosition(7, 100, Offset: 12), Reading.FirstError(Reading.Read("#line 100 7\n@").Diagnostics)!.Value.Position);
        foreach (string wrong in new[] { "", " foo", " 1 2 3", " 1.0", " 2147483648" })
            Reading.Refuse("#line" + wrong + Reading.Main, 1, "ERROR");
    }

    private static void PragmaIsRead()
    {
        AssertEx.IsTrue(Reading.Accept("#pragma STDGL invariant(all)" + Reading.Main).InvariantPragma is not null);
        foreach (string pragma in new[] { "", "STDGL invariant", "STDGL other(all)", "optimize(on)", "debug(off)", "invariant(all)", "@ $" })
            AssertEx.IsFalse(Reading.Accept($"#pragma {pragma}" + Reading.Main).InvariantPragma is not null, pragma);
        Reading.Refuse("#pragma optimize(maybe)" + Reading.Main, 1, "on or off");
    }

    private static void ErrorsAreErrors()
    {
        Reading.Refuse("\n#error  this   is \"it\" // not this" + Reading.Main, 2, "this is \"it\"");
        Reading.Refuse("#include <x>" + Reading.Main, 1, "unknown directive");
        Reading.Refuse("#1" + Reading.Main, 1, "unknown directive");
        Reading.Accept("#\n # \n#if 0\n#error\n#include\n#endif" + Reading.Main);
    }

    private static void MacroWorkIsLimited()
    {
        // Each line doubles what the one before it stands for. The last one would be a billion tokens.
        var doubling = new StringBuilder("#define M0 float;\n#define N0(x) x\n");
        for (int i = 0; i < 30; i++)
            doubling.Append($"#define M{i + 1} M{i} M{i}\n#define N{i + 1}(x) N{i}(x x)\n");
        const string TooMuch = "macros describe too much text";
        Reading.Refuse(doubling + "M30", 63, $"more than {GlslLimits.Default.Tokens} tokens");
        Reading.Refuse(doubling + "N30(float;)", 63, TooMuch);
        Reading.Refuse(doubling + "#if M30\n#endif", 63, TooMuch);
        Reading.Refuse("#define A(x)\nA(" + new string('a', 200).Replace("a", "a ") + ")", 2, TooMuch, limits: GlslLimits.Default with { ExpansionSteps = 100 });

        // Where such a macro makes no sense, its first token already ends the work.
        Reading.Refuse(doubling + "float M30", 63, "syntax error", limits: GlslLimits.Default with { ExpansionSteps = 100 });

        GlslLimits few = GlslLimits.Default with { Tokens = 10 };
        Reading.Accept("float a; float b, c;", limits: few);
        Reading.Refuse("float a; float b, c;\nfloat d;", 2, "more than 10 tokens", limits: few);
    }

    private static void DepthIsLimited()
    {
        const int Many = 100_000;
        Reading.Refuse("#define F(x) x\n" + Repeat("F(", 1000) + Repeat(")", 1000), 2, "nested too deeply");
        Reading.Refuse("#define F(x) x\n" + Repeat("F(", Many) + Repeat(")", Many), 2, "macros describe too much text");
        Reading.Refuse("#if " + Repeat("(", Many) + "1" + Repeat(")", Many) + "\n#endif", 1, "nested too deeply");
        Reading.Refuse("#if " + Repeat("- ", Many) + "1\n#endif", 1, "nested too deeply");

        // A long chain of macros needs no recursion, and neither do many conditions inside each other.
        var chain = new StringBuilder("#define M0 a\n");
        for (int i = 0; i < 5000; i++)
            chain.Append($"#define M{i + 1} M{i}\n");
        AssertEx.AreEqual("a", Reading.Tokens(chain + "M5000"));
        AssertEx.AreEqual("a", Reading.Tokens(Repeat("#if 1\n", 5000) + "a\n" + Repeat("#endif\n", 5000)));
    }

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();
}
