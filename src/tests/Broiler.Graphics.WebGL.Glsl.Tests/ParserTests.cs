using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>The grammar and the syntax tree (roadmap M4-3).</summary>
internal static class ParserTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("parser: operators bind as the specification says", OperatorsBind));
        tests.Add(("parser: declarations", DeclarationsAreRead));
        tests.Add(("parser: statements", StatementsAreRead));
        tests.Add(("parser: declarations that the grammar does not have", BadDeclarationsAreRefused));
        tests.Add(("parser: statements and expressions that the grammar does not have", BadStatementsAreRefused));
        tests.Add(("parser: the first syntax error ends the work, and what came before stays", FirstSyntaxErrorEnds));
        tests.Add(("parser: other errors do not end it", OtherErrorsGoOn));
        tests.Add(("parser: messages have the form of a browser's", MessagesHaveTheirForm));
        tests.Add(("limits: deep nesting ends in a message", DeepNestingIsRefused));
        tests.Add(("limits: a caller with little stack left is safe", LittleStackIsEnough));
        tests.Add(("limits: long shaders without nesting are fine", LongShadersAreRead));
        tests.Add(("limits: messages are not kept without end", MessagesAreLimited));
    }

    private static void OperatorsBind()
    {
        foreach ((string text, string tree) in new[]
        {
            ("a + b * c", "(a + (b * c))"),
            ("a * b + c", "((a * b) + c)"),
            ("a - b - c", "((a - b) - c)"),
            ("a / b * c", "((a / b) * c)"),
            ("a < b == c > d", "((a < b) == (c > d))"),
            ("a == b != c", "((a == b) != c)"),
            ("a || b && c ^^ d", "(a || ((b && c) ^^ d))"),
            ("a ^^ b || c && d", "((a ^^ b) || (c && d))"),
            ("a && b == c + d * e", "(a && (b == (c + (d * e))))"),
            ("a * b + c == d && e", "((((a * b) + c) == d) && e)"),
            ("a = b = c", "(a = (b = c))"),
            ("a += b *= c - d", "(a += (b *= (c - d)))"),
            ("a ? b : c ? d : e", "(a ? b : (c ? d : e))"),
            ("a ? b ? c : d : e", "(a ? (b ? c : d) : e)"),
            ("a || b ? c : d", "((a || b) ? c : d)"),
            ("a = b ? c : d", "(a = (b ? c : d))"),
            ("a ? b : c = d", "(a ? b : (c = d))"),
            ("a ? b = c : d", "(a ? (b = c) : d)"),
            ("a ? b, c : d", "(a ? (b, c) : d)"),
            ("a, b = c, d", "(a, (b = c), d)"),
            ("-a * b", "((-a) * b)"),
            ("-a.x", "(-a.x)"),
            ("- -a", "(-(-a))"),
            ("--a", "(--a)"),
            ("-a++", "(-(a++))"),
            ("!a && b", "((!a) && b)"),
            ("a++ + ++b", "((a++) + (++b))"),
            ("a - -b", "(a - (-b))"),
            ("(a + b) * c", "((a + b) * c)"),
            ("((a))", "a"),
            ("a.b.c[d].e", "a.b.c[d].e"),
            ("a[b, c]", "a[(b, c)]"),
            ("(a + b).x", "(a + b).x"),
            ("f(a, b = c)(", null!),
            ("f(a, b = c)", "f(a, (b = c))"),
            ("f((a, b))", "f((a, b))"),
            ("f(void) + g()", "(f() + g())"),
            ("vec2(1., a).x", "vec2(1., a).x"),
            ("1 + 1. * .5e2", "(1 + (1. * .5e2))"),
            ("true ? 0x1F : 017", "(true ? 0x1F : 017)"),
        })
        {
            if (tree is null)
                Reading.Refuse($"void main() {{ {text}; }}", 1, "syntax error");
            else
                AssertEx.AreEqual($"void main() {{ {tree}; }}\n", SyntaxText.Of(Reading.Accept($"void main() {{ {text}; }}")));
        }
    }

    private static void DeclarationsAreRead()
    {
        foreach ((string text, string tree) in new[]
        {
            ("precision highp sampler2D;", ""),
            ("float a;", ""),
            ("float;", ""),
            ("float, a;", "float a;"),
            ("const mediump vec2 a = vec2(1.), b = a;", ""),
            ("attribute vec4 a, b[2];", ""),
            ("uniform highp mat4 a[1 + 2];", "uniform highp mat4 a[(1 + 2)];"),
            ("invariant varying lowp vec3 a;", ""),
            ("invariant gl_Position;", ""),
            ("float a = (1., 2.);", ""),
            ("struct S { highp float a, b[2]; vec2 c; };", "struct S { highp float a; highp float b[2]; vec2 c; };"),
            ("struct { int a; } b, c[2];", "struct { int a; } b, c[2];"),
            ("uniform struct S { sampler2D a; } s;", "uniform struct S { sampler2D a; } s;"),
            ("struct S { int a; }; S s = S(1), t;", "struct S { int a; };\nS s = S(1), t;"),
            ("float f();", ""),
            ("highp vec2 f(void);", "highp vec2 f();"),
            ("void f(float, in vec2 a, out lowp int b, inout S c, const mat2 d);", "void f(in float, in vec2 a, out lowp int b, inout S c, const in mat2 d);"),
            ("void f(float a[2], float[3], float[4] b);", "void f(in float a[2], in float[3], in float b[4]);"),
            ("float f(float a) { return a; }", "float f(in float a) { return a; }"),
        })
        {
            AssertEx.AreEqual((tree.Length == 0 ? text : tree) + "\n", SyntaxText.Of(Reading.Accept(text)));
        }
    }

    private static void StatementsAreRead()
    {
        foreach ((string text, string tree) in new[]
        {
            (";;", "; ;"),
            ("{ { } }", ""),
            ("float a = b, c[2]; a = c[0];", "float a = b, c[2]; (a = c[0]);"),
            ("const int a = 1;", ""),
            ("precision lowp int;", ""),
            ("struct T { int a; } t;", ""),
            ("S s; S(1); s.a;", ""),

            // An else belongs to the nearest if that has none.
            ("if (a) if (b) c; else d;", ""),
            ("if (a) { if (b) c; } else d;", ""),
            ("if (a) ; else if (b) { } else { }", ""),
            ("for (int i = 0; i < 4; i++) { }", "for (int i = 0; (i < 4); (i++)) { }"),
            ("for (;;) ;", "for (; ; ) ;"),
            ("for (i = 0, j = 1; bool b = c; ) float d;", "for (((i = 0), (j = 1)); bool b = c; ) float d;"),
            ("while (a) b++;", "while (a) (b++);"),
            ("while (bool b = c) { }", ""),
            ("do a++; while (b);", "do (a++); while (b);"),
            ("break; continue; discard; return; return a, b;", "break; continue; discard; return; return (a, b);"),
        })
        {
            string expected = $"void main() {{ {(tree.Length == 0 ? text : tree)} }}\n";
            AssertEx.AreEqual(expected, SyntaxText.Of(Reading.Accept($"void main() {{ {text} }}")));
        }
    }

    private static void BadDeclarationsAreRefused()
    {
        foreach (string text in new[]
        {
            ";", "float a;;", "float a, ;", "float a b;", "float a = ;", "float a = 1., 2.;", "a = 1.;", "}", "{ }", "if (true) { }", "1.;", "float a : 2;",
            "struct S;", "struct S { };", "struct S { float a }", "struct S { ; };", "struct S { float; };", "struct S { float a = 1.; };", "struct S { float a; } const b;",
            "precision float;", "precision highp;", "precision highp float a;", "highp precision float;", "invariant;", "invariant a, b;", "uniform;",
            "float a[];", "float a[1, 2];", "float a[1][2];", "float[2] a;", "float a[2] = 1.;",
            "f() { }", "float f(", "float f(float a,);", "float f(,);", "float f(), g();", "float f() return 1.;", "float f() { };", "float f(float a = 1.);",
        })
        {
            Reading.Refuse(text, 1, "ERROR");
        }

        // Qualifiers have one order, and each kind comes once.
        foreach (string text in new[] { "highp uniform float a;", "uniform const float a;", "uniform uniform float a;", "highp lowp float a;", "varying invariant float a;", "in float a;" })
            Reading.Refuse(text, 1, "wrong place or twice");
        Reading.Refuse("invariant uniform float a;", 1, "only a varying");
        Reading.Refuse("const float f();", 1, "in front of its type");
        Reading.Refuse("void f(const out float a);", 1, "goes in");
        Reading.Refuse("void f(in const float a);", 1, "wrong place or twice");
        Reading.Refuse("struct S { uniform float a; };", 1, "field cannot have");
        Reading.Refuse("struct S { struct T { int a; } b; };", 1, "inside another one");
        Reading.Refuse("void f(struct S { int a; } b);", 1, "list of parameters");
    }

    private static void BadStatementsAreRefused()
    {
        foreach (string text in new[]
        {
            "a", "a b c;", "if (a) else ;", "if a b;", "if () a;", "if (bool a = b) c;", "else a;", "for (int i = 0 i < 1; i++) ;", "for (a; b; c;) ;", "while () ;", "do a; while (b)",
            "do ; while (bool a = b);", "break 1;", "return", "a = b +;", "a = * b;", "a = ();", "a = 1. 2.;", "a = f(1.,);", "a = f(, 1.);", "a = (f)(1.);", "a = f(1.)(2.);",
            "a = float;", "a = void(1.);", "a = sampler2D(1.);", "a = float[2](1., 2.);", "a = { 1. };", "a.;", "a.1;", "a[];", "a.length();", "a + b = c;", "a ? b : c = ;", "S s(1.);", "vec2 a(1.);",
        })
        {
            Reading.Refuse("\nvoid main() { " + text + " }", 2, "syntax error");
        }

        foreach (string sign in new[] { "%", "<<", ">>", "&", "|", "^", "%=", "<<=", ">>=", "&=", "|=", "^=" })
            Reading.Refuse($"void main() {{ a {sign} b; }}", 1, $"'{sign}' : operator needs GLSL ES 3.00");
        Reading.Refuse("void main() { ~a; }", 1, "'~' : operator needs GLSL ES 3.00");
        Reading.Refuse("void main() { uniform float a; }", 1, "outside of functions");
        Reading.Refuse("void main() { float f(); }", 1, "inside a function");
        Reading.Refuse("void main() { float f()\n{ } }", 2, "'{' : syntax error");
        Reading.Refuse("void main() { switch (a) { } }", 1, "'switch' : word is reserved");
    }

    private static void FirstSyntaxErrorEnds()
    {
        (GlslShaderSyntax shader, GlslDiagnostics diagnostics) = Reading.Read("float a;\nfloat b;\nfloat 1;\nfloat 2;\n#error not reached");
        AssertEx.AreEqual("ERROR: 0:3: '1' : syntax error\n", diagnostics.ToLog());
        AssertEx.AreEqual("float a;\nfloat b;\n", SyntaxText.Of(shader));
    }

    private static void OtherErrorsGoOn()
    {
        GlslDiagnostics diagnostics = Reading.Read("int a = 1 % 2;\n#error here\nint b = 1 & 2;\nint c = 1 +;").Diagnostics;
        AssertEx.AreEqual("1 2 3 4", string.Join(' ', diagnostics.Items.Select(item => item.Position.Line)));
    }

    private static void MessagesHaveTheirForm()
    {
        AssertEx.AreEqual("ERROR: 0:2: 'b' : syntax error\n", Reading.Read("\nfloat a b;").Diagnostics.ToLog());
        AssertEx.AreEqual("ERROR: 3:7: 'b' : syntax error\n", Reading.Read("#line 7 3\nfloat a b;").Diagnostics.ToLog());
        AssertEx.IsTrue(Reading.Read("#pragma foo" + Reading.Main).Diagnostics.ToLog().StartsWith("WARNING: 0:1: 'foo' : ", StringComparison.Ordinal));
    }

    private static readonly (string Name, Func<int, string> Make)[] Towers =
    [
        ("parentheses", n => $"void main() {{ a = {Repeat("(", n)}a{Repeat(")", n)}; }}"),
        ("open parentheses", n => "void main() { a = " + Repeat("(", n)),
        ("blocks", n => $"void main() {Repeat("{", n)}{Repeat("}", n)}"),
        ("ifs", n => $"void main() {{ {Repeat("if (a) ", n)}; }}"),
        ("elses", n => $"void main() {{ {Repeat("if (a) ; else ", n)}; }}"),
        ("fors", n => $"void main() {{ {Repeat("for (;;) ", n)}; }}"),
        ("whiles", n => $"void main() {{ {Repeat("while (a) ", n)}; }}"),
        ("dos", n => $"void main() {{ {Repeat("do ", n)}; {Repeat("while (a); ", n)} }}"),
        ("signs", n => $"void main() {{ a = {Repeat("- ", n)}a; }}"),
        ("increments", n => $"void main() {{ {Repeat("++", n)}a; }}"),
        ("later increments", n => $"void main() {{ a{Repeat("++", n)}; }}"),
        ("calls", n => $"void main() {{ {Repeat("f(", n)}a{Repeat(")", n)}; }}"),
        ("indices", n => $"void main() {{ {Repeat("a[", n)}a{Repeat("]", n)}; }}"),
        ("later indices", n => $"void main() {{ a{Repeat("[a]", n)}; }}"),
        ("fields", n => $"void main() {{ a{Repeat(".x", n)}; }}"),
        ("conditions to the right", n => $"void main() {{ {Repeat("a ? a : ", n)}a; }}"),
        ("conditions in the middle", n => $"void main() {{ {Repeat("a ? ", n)}a{Repeat(" : a", n)}; }}"),
        ("assignments", n => $"void main() {{ {Repeat("a = ", n)}a; }}"),
        ("sums", n => $"void main() {{ a{Repeat(" + a", n)}; }}"),
        ("all operators at once", n => $"void main() {{ {Repeat("a || a ^^ a && a == a < a + a * (", n)}a{Repeat(")", n)}; }}"),
        ("array sizes", n => $"float a[{Repeat("(", n)}1{Repeat(")", n)}];"),
    ];

    private static void DeepNestingIsRefused()
    {
        foreach ((string name, Func<int, string> make) in Towers)
        {
            GlslDiagnostic? error = Reading.FirstError(Reading.Read(make(50_000)).Diagnostics);
            string message = error?.Message ?? "no error";
            AssertEx.IsTrue(message is "shader is nested too deeply" or "expression is too complex", $"{name}: {message}");

            // What people write is far away from the limit.
            Reading.Accept(name == "open parentheses" ? Reading.Main : make(20));
        }
    }

    /// <summary>
    /// Running out of stack cannot be caught and would end the process, so this reads the deepest
    /// shaders that the limit allows, and deeper ones, on a thread that has hardly any.
    /// </summary>
    private static void LittleStackIsEnough()
    {
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    foreach ((_, Func<int, string> make) in Towers)
                    {
                        foreach (int depth in new[] { 100, 250, 5_000 })
                            Reading.Read(make(depth));
                    }

                    Reading.Read($"#define F(x) x\n{Repeat("F(", 250)}{Repeat(")", 250)}");
                    Reading.Read($"#if {Repeat("1||1&&1|1^1&1==1<1<<1+1*(", 250)}1{Repeat(")", 250)}\n#endif");
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            },
            maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();
        AssertEx.IsTrue(failure is null, $"Expected no exception, but got {failure}");
    }

    private static void LongShadersAreRead()
    {
        Reading.Accept($"void main() {{ {Repeat("a += 1.; ", 20_000)} }}");
        Reading.Accept($"void main() {{ a = 1.{Repeat(", a", 20_000)}; }}");
        Reading.Accept($"float a0{string.Concat(Enumerable.Range(1, 20_000).Select(i => $", a{i}"))};");
        Reading.Accept(Repeat("float f(float a) { if (a > 0.) return a; else return -a; }\n", 5_000));
    }

    private static void MessagesAreLimited()
    {
        GlslDiagnostics diagnostics = Reading.Read(Repeat("@", 10_000) + Reading.Main).Diagnostics;
        AssertEx.AreEqual(GlslLimits.Default.Diagnostics, diagnostics.Items.Count);

        // An error that is no longer kept still counts.
        var full = new GlslDiagnostics(GlslLimits.Default with { Diagnostics = 1 });
        full.Warning(default, "", "first");
        full.Error(default, "", "second");
        AssertEx.IsTrue(full.HasErrors && full.Items.Count == 1);
    }

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();
}
