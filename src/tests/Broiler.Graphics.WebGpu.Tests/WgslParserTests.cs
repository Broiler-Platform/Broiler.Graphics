using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Module = Broiler.Graphics.WebGpu.Wgsl.Syntax.Module;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>From the source of a module to its tree.</summary>
internal static class WgslParserTests
{
    private const Extensions Every = (Extensions)~0;

    /// <summary>What fits the grammar and is written like the text of a tree.</summary>
    private static readonly string[] Statements =
    [
        "{ }", "{ { } a = 1; }", "@diagnostic(off, a) { }",
        "var a;", "var a : i32;", "var a = 1;", "var<function, read_write> a : vec2<f32> = b;", "let a = 1;", "let a : i32 = 1;", "const a = 1;", "const a : i32 = 1;",
        "a = 1;", "a.b[c].d = 1;", "(*a) = 1;", "(*a).b = 1;", "(*a.b) = 1;", "(&a) = 1;", "a() = 1;", "a<b>(1).c = 1;", "_ = 1;",
        "a += 1;", "a -= 1;", "a *= 1;", "a /= 1;", "a %= 1;", "a &= 1;", "a |= 1;", "a ^= 1;", "a <<= 1;", "a >>= 1;", "a++;", "a--;", "a[0].b++;", "(*a)--;",
        "a();", "a(1, b);", "a<b>(c);",
        "if a { }", "if a { b(); } else { c(); }", "if a { } else if b { } else if c { }", "@diagnostic(off, a) if b @diagnostic(info, a) { } else if c @diagnostic(error, a) { } else @diagnostic(warning, a) { }",
        "switch a { default { } }", "switch a { case 1 { } case 2, b { break; } case 3, default, c { } }", "@diagnostic(off, a) switch b @diagnostic(info, a) { default @diagnostic(error, a) { } }",
        "loop { }", "loop { a(); continuing { } }", "loop { a(); continuing { b(); c(); } }", "loop { continuing { break if a; } }", "loop { break; continuing { a++; break if (a > 3); } }",
        "@diagnostic(off, a) loop @diagnostic(info, a) { continuing @diagnostic(error, a) { } }",
        "for (; ; ) { }", "for (var a = 0; (a < 3); a++) { b(); }", "for (let a = 0; ; ) { }", "for (const a = 0; ; ) { }", "for (a = 0; ; b()) { }", "for (a(); ; b += 2) { }", "for (a--; ; ) { }",
        "@diagnostic(off, a) for (; ; ) @diagnostic(info, a) { }", "while a { }", "@diagnostic(off, a) while (a < 3) @diagnostic(info, a) { b(); }",
        "break;", "continue;", "discard;", "return;", "return a;", "const_assert a;",
    ];

    private static readonly string[] Declarations =
    [
        "var a;", "var a : sampler;", "var a = 1;", "var<private> a : vec3<f32> = b;", "@group(0) @binding((1 + 2)) var<storage, read_write> a : array<vec4<f32>, 4>;",
        "override a;", "override a : f32;", "override a = 1;", "@id(3) override a : f32 = 1;", "const a = 1;", "const a : i32 = 1;",
        "alias a = b;", "alias a = array<vec2<f32>, 4>;", "const_assert (a < 1);", "struct a { b : i32 }", "struct a { @size(16) @align(8) b : i32, c : vec3<f32> }",
        "fn a() { }", "fn a(b : i32) { return; }", "fn a(b : vec2<f32>, @builtin(position) @invariant c : d) -> i32 { return 1; }",
        "@compute @workgroup_size(1, 2, 3) fn a() { }", "@fragment @diagnostic(off, b) fn a() -> @location(0) @interpolate(flat, either) vec4<f32> @diagnostic(info, b.c) { }",
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the source of a module becomes a tree of its declarations", DeclarationsAreRead));
        tests.Add(("a function can have every kind of statement in it", StatementsAreRead));
        tests.Add(("a value can be written in every form that there is", ExpressionsAreRead));
        tests.Add(("of two signs, the right one binds closer, or there have to be parentheses", SignsBind));
        tests.Add(("a sign that has no meaning in its place is read as two", SignsAreSplit));
        tests.Add(("every part of a tree knows its place in the source", PartsHavePlaces));
        tests.Add(("a mistake is one problem, which tells what is wrong and where", MistakesAreExplained));
        tests.Add(("after a mistake, the parser goes on with the next declaration", ParserGoesOn));
        tests.Add(("attributes have the right arguments, and are where they mean something", AttributesAreChecked));
        tests.Add(("directives come first, and tell what a module uses and how its findings are reported", DirectivesAreRead));
        tests.Add(("blocks and expressions can be in each other as deep as in browsers", NestingIsLimited));
        tests.Add(("a source that is nested ten thousand deep is a problem, and nothing worse", DeepSourcesAreProblems));
        tests.Add(("whatever is written, there is a tree with everything in it, or a problem", AnythingCanBeParsed));
        tests.Add(("the time for a module grows with its length, and not faster", LongModulesAreParsed));
    }

    private static Module? Read(string source, out IReadOnlyList<Problem> problems)
    {
        var list = new ProblemList();
        Module? module = Parser.Read(source, Every, list);
        problems = list.Problems;
        return module;
    }

    /// <summary>Reads a module that nothing is wrong with.</summary>
    private static Module Read(string source)
    {
        Module? module = Read(source, out IReadOnlyList<Problem> problems);
        if (problems is [var first, ..])
            throw new CheckFailedException($"Nothing is wrong at \"{source[Math.Max(first.Start - 200, 0)..Math.Min(first.Start + 200, source.Length)]}\", but there is: {string.Join(" ", problems)}");
        return module ?? throw new CheckFailedException("There is neither a tree nor a problem.");
    }

    private static string Rewrite(string source) => SyntaxWriter.Write(Read(source));

    private static void CheckDeclaration(string source, string expected) => Check.Equal(expected, Rewrite(source), $"The tree of \"{source}\"");

    private static void CheckStatement(string source, string expected) => CheckDeclaration($"fn f() {{ {source} }}", $"fn f() {{ {(expected == "" ? "" : $"{expected} ")}}}");

    private static void CheckExpression(string source, string expected) => CheckDeclaration($"const c = {source};", $"const c = {expected};");

    /// <summary>Checks what is wrong with a module. In it, the place of each problem is marked with « and ».</summary>
    /// <param name="hasTree">Whether there is a tree in spite of it, because the grammar has nothing against it.</param>
    private static void CheckProblems(string marked, bool hasTree, params string[] messages)
    {
        var source = new StringBuilder();
        var expected = new List<Problem>();
        foreach (char character in marked)
        {
            if (character == '«')
                expected.Add(new Problem(source.Length, 0, messages[expected.Count]));
            else if (character == '»')
                expected[^1] = expected[^1] with { Length = source.Length - expected[^1].Start };
            else
                source.Append(character);
        }

        Check.Equal(messages.Length, expected.Count, $"The places that are marked in \"{marked}\"");
        Module? module = Read(source.ToString(), out IReadOnlyList<Problem> problems);
        Check.Equal(string.Join("\n", expected), string.Join("\n", problems), $"What is wrong with \"{marked}\"");
        Check.Equal(hasTree, module is not null, $"Whether there is a tree for \"{marked}\"");
    }

    private static void DeclarationsAreRead()
    {
        foreach (string declaration in Declarations)
            CheckDeclaration(declaration, declaration);
        Module module = Read(string.Join("\n", Declarations));
        Check.Equal(string.Join("\n", Declarations), SyntaxWriter.Write(module), "All of them in one module");
        Check.Equal((Declarations.Length - 1, 1), (module.Declarations.Length, module.Assertions.Length), "How many there are of each");

        CheckDeclaration("", "");
        CheckDeclaration(" ;;const a=1;;\n/**/alias b=c;// ;\n;", "const a = 1;\nalias b = c;");
        // A list can have a comma at its end.
        CheckDeclaration("struct a{b:i32,}", "struct a { b : i32 }");
        CheckDeclaration("fn a(b:i32,){}", "fn a(b : i32) { }");
        CheckDeclaration("var<private,>a:array<i32,4,>;", "var<private> a : array<i32, 4>;");
        CheckDeclaration("@workgroup_size(1,2,)@compute@diagnostic(off,b,)fn a(){}", "@workgroup_size(1, 2) @compute @diagnostic(off, b) fn a() { }");

        // The same name is always the same string, so names are quick to compare.
        VariableDeclaration[] variables = [.. Read("const aName = 1; const b = aName;").Declarations.Cast<VariableDeclaration>()];
        Check.True(ReferenceEquals(variables[0].Name.Text, ((NameExpression)variables[1].Initializer!).Name.Text), "Both names are one string.");
    }

    private static void StatementsAreRead()
    {
        foreach (string statement in Statements)
            CheckStatement(statement, statement);
        CheckStatement(string.Join(" ", Statements), string.Join(" ", Statements));

        CheckStatement(";", "");
        CheckStatement(";;a();;{;}", "a(); { }");
        CheckStatement("a(b,);", "a(b);");
        // Parentheses leave nothing behind, not even on the left of an assignment.
        CheckStatement("if(a){}", "if a { }");
        CheckStatement("(a)=1; ((*a).b)=1; (a)++; (a())--;", "a = 1; (*a).b = 1; a++; a()--;");
        CheckStatement("*a = 1; *a.b = 1; &a = 1; *&*a++;", "(*a) = 1; (*a.b) = 1; (&a) = 1; (*(&(*a)))++;");
        CheckStatement("switch a{case 1:{}case 2,:{}case 3,{}default:{}}", "switch a { case 1 { } case 2 { } case 3 { } default { } }");
        CheckStatement("switch a { case default { } case default, { } }", "switch a { default { } default { } }");
        CheckStatement("switch a { case 1: @diagnostic(off, b) { } case 2, @diagnostic(off, b) { } }", "switch a { case 1 @diagnostic(off, b) { } case 2 @diagnostic(off, b) { } }");
        CheckStatement("for(a=1;b<2;c++){}", "for (a = 1; (b < 2); c++) { }");
        // Which of these are values, and which are types, shows only later.
        CheckStatement("for (var<a> b = c<d>(e); f; g<h>()) { }", "for (var<a> b = c<d>(e); f; g<h>()) { }");
    }

    private static void ExpressionsAreRead()
    {
        string[] expressions =
        [
            "1", "1i", "1u", "1.5", "1.5f", "1.5h", "2f", "2e0", "true", "false", "a", "a<b>", "a<1, b>", "a<b<c>, d<e<f>>>", "a()", "a(1)", "a(b, c(d))", "a<b>(c)", "a.b", "a.b.c", "a[0]", "a[b[c]].d[1]",
            "a().b", "a(b)[c]", "(-a)", "(!a)", "(~a)", "(*a)", "(&a)", "(-(-a))", "(!(!(!a)))", "(*(&a))", "(-a).b", "(&a)[0]", "(a + b).c", "(a + b)[c]", "1[0]", "true.a",
        ];
        foreach (string expression in expressions)
            CheckExpression(expression, expression);

        CheckExpression("(a)", "a");
        CheckExpression("(((a)))", "a");
        CheckExpression("(a).b", "a.b");
        CheckExpression("(a)[(b)]", "a[b]");
        CheckExpression("a(b,)", "a(b)");
        CheckExpression("a<b,>", "a<b>");
        CheckExpression("a<(b < c)>", "a<(b < c)>");
        CheckExpression("a<b + c, d[e]>", "a<(b + c), d[e]>");
        // What is behind a value binds closer than what is in front of it.
        CheckExpression("-a.b", "(-a.b)");
        CheckExpression("*a[0]", "(*a[0])");
        CheckExpression("&a.b[c]", "(&a.b[c])");
        CheckExpression("!a(b)", "(!a(b))");
        CheckExpression("-~!*&a", "(-(~(!(*(&a)))))");
        CheckExpression("-a * -b", "((-a) * (-b))");
        CheckExpression("-1", "(-1)");
        // The specification has these two as examples. Which one it is depends only on the signs.
        CheckExpression("A ( B < C, D > ( E ) )", "A(B<C, D>(E))");
        CheckExpression("A ( B < C, D < ( E ) )", "A((B < C), (D < E))");
        CheckExpression("0x10u + 0x1p-1h", "(16u + 0.5h)");
    }

    private static void SignsBind()
    {
        // What each group of signs can have on its left and on its right without parentheses.
        const string product = "* / %", sum = "+ - " + product, comparison = "<< >> " + sum, truth = "< <= > >= == != " + comparison;
        (string Signs, string Left, string Right)[] groups =
        [
            (product, product, ""), ("+ -", sum, product), ("<< >>", "", ""), ("< <= > >= == !=", comparison, comparison), ("&&", "&& " + truth, truth), ("||", "|| " + truth, truth),
            ("&", "&", ""), ("|", "|", ""), ("^", "^", ""),
        ];
        int compared = 0;
        foreach ((string first, string right) in groups.SelectMany(group => group.Signs.Split(' '), (group, sign) => (sign, group.Right)))
        {
            CheckExpression($"1 {first} 2", $"(1 {first} 2)");
            foreach ((string second, string left) in groups.SelectMany(group => group.Signs.Split(' '), (group, sign) => (sign, group.Left)))
            {
                compared++;
                if (left.Split(' ').Contains(first))
                    CheckExpression($"1 {first} 2 {second} 3", $"((1 {first} 2) {second} 3)");
                else if (right.Split(' ').Contains(second))
                    CheckExpression($"1 {first} 2 {second} 3", $"(1 {first} (2 {second} 3))");
                else
                    CheckProblems($"const c = 1 {first} 2 «{second}» 3;", hasTree: false, $"'{second}' cannot follow this expression without parentheses around it.");
                CheckExpression($"(1 {first} 2) {second} 3", $"((1 {first} 2) {second} 3)");
                CheckExpression($"1 {first} (2 {second} 3)", $"(1 {first} (2 {second} 3))");
            }
        }

        Check.Equal(18 * 18, compared, "Pairs of signs");
        CheckExpression("1 + 2 * 3 - 4 / 5 % 6 < 7 << 8", "(((1 + (2 * 3)) - ((4 / 5) % 6)) < (7 << 8))");
        CheckExpression("1 << 2 == 3 >> 4 && 5 < 6 * 7 && !8", "((((1 << 2) == (3 >> 4)) && (5 < (6 * 7))) && (!8))");
        CheckExpression("-1 & ~2 & a.b & (3 | 4)", "((((-1) & (~2)) & a.b) & (3 | 4))");
    }

    private static void SignsAreSplit()
    {
        CheckExpression("a--b", "(a - (-b))");
        CheckExpression("a---b", "(a - (-(-b)))");
        CheckExpression("a - --b", "(a - (-(-b)))");
        CheckExpression("a * b--c", "((a * b) - (-c))");
        CheckExpression("--a", "(-(-a))");
        CheckExpression("---a", "(-(-(-a)))");
        CheckExpression("!--a", "(!(-(-a)))");
        CheckExpression("a(--b, c--d)", "a((-(-b)), (c - (-d)))");
        CheckExpression("&&a", "(&(&a))");
        CheckExpression("&&&a", "(&(&(&a)))");
        CheckExpression("a&&b", "(a && b)");
        CheckExpression("a&&&b", "(a && (&b))");
        CheckExpression("a&&&&b", "(a && (&(&b)))");
        CheckExpression("a & &&b", "(a & (&(&b)))");
        CheckStatement("a--; a = b--c; &&a = 1; *&&a--;", "a--; a = (b - (-c)); (&(&a)) = 1; (*(&(&a)))--;");
        CheckStatement("return--a;", "return (-(-a));");

        // Behind a value, there is no other meaning for it.
        CheckProblems("fn f() { a = b--«;» }", hasTree: false, "Expected an expression, and found ';'.");
        CheckProblems("fn f() { a = b«++»; }", hasTree: false, "Expected ';', and found '++'.");
        // Read as & and &b, this would fit the grammar. But there is no & for addresses, so what was meant has to be the other one.
        CheckProblems("const c = a & b «&&» d;", hasTree: false, "'&&' cannot follow this expression without parentheses around it.");
    }

    /// <summary>All parts of a tree, at every depth.</summary>
    private static IEnumerable<SyntaxNode> FindParts(object? value)
    {
        IEnumerable<object?> inside = value switch
        {
            SyntaxNode or IfClause => value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.GetValue(value)),
            string => [],
            IEnumerable list => list.Cast<object?>(),
            _ => [],
        };
        IEnumerable<SyntaxNode> parts = inside.SelectMany(FindParts);
        return value is SyntaxNode node ? parts.Prepend(node) : parts;
    }

    /// <summary>The tokens of a module, as they are written.</summary>
    private static List<string> GetTokens(string source) =>
        [.. Tokenizer.Read(source, new ProblemList()).Where(token => token.Kind != TokenKind.End).Select(token => source.Substring(token.Start, token.Length))];

    private static void PartsHavePlaces()
    {
        const string expressions = """
            const_assert -a + b * c - d / e < f && ~g >> h != (i + j)[0].k && m(n, (-o).p);
            const_assert a & !b & (c | d); const_assert &&a; const_assert a - b--c * --d % e;
            """;
        // Between all tokens, there is space, which belongs to no part.
        string source = string.Join(' ', GetTokens($"{string.Join(" ", Declarations)} fn f() {{ {string.Join(" ", Statements)} {expressions} }}"));
        Module module = Read(source);
        var kinds = new HashSet<string>();
        SyntaxNode[] parts = [.. FindParts(module.Declarations), .. FindParts(module.Assertions)];
        // The end of a loop is in its braces, and only there. So these braces are no block that could be read by itself.
        (string Word, SyntaxNode Whole, BlockStatement Body)[] bodies =
        [
            .. parts.OfType<LoopStatement>().Select(loop => ("loop", (SyntaxNode)loop, loop.Body)),
            .. parts.OfType<ContinuingClause>().Select(clause => ("continuing", (SyntaxNode)clause, clause.Body)),
        ];
        foreach ((string word, SyntaxNode whole, BlockStatement body) in bodies)
        {
            Check.True(source[whole.Start..body.Start].EndsWith($"{word} "), $"The body begins behind {word}.");
            Check.Equal(whole.End, body.End, "The end of the body");
        }

        foreach (SyntaxNode part in parts.Except(bodies.Select(body => body.Body)))
        {
            string text = source[part.Start..part.End], kind = part.GetType().Name;
            kinds.Add(kind);
            Check.Equal(text.Trim(), text, $"The place of a {kind}");
            Check.True(!text.EndsWith(';'), $"The semicolon does not belong to a {kind}: \"{text}\".");
            // Read by itself, the text is the same as in the module.
            (string before, string behind) = part switch
            {
                Expression => ("const_assert ", ";"),
                Statement or VariableDeclaration { Attributes: [], Kind: not VariableKind.Override } => ("fn f() { ", "; }"),
                SwitchClause => ("fn f() { switch a { ", " } }"),
                ContinuingClause => ("fn f() { loop { ", " } }"),
                Parameter => ("fn f(", ") { }"),
                StructMember => ("struct a { ", " }"),
                SyntaxAttribute => ("", " fn f() { }"),
                DiagnosticFilter => ("@diagnostic", " fn f() { }"),
                _ => ("", ";"),
            };
            Module? alone = Read(before + text + behind, out _), again = Read(before + SyntaxWriter.Write(part) + behind, out _);
            Check.True(alone is not null && again is not null, $"A {kind} can be read by itself: \"{text}\".");
            Check.Equal(SyntaxWriter.Write(again!), SyntaxWriter.Write(alone!), $"The {kind} at \"{text}\"");
        }

        IEnumerable<string> all = typeof(SyntaxNode).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(SyntaxNode)) && !type.IsAbstract).Select(type => type.Name);
        Check.Equal("", string.Join(" ", all.Except(kinds)), "The kinds that this module does not have");
    }

    /// <summary>Declarations with one mistake each, so that they do not fit the grammar, and what the parser says about it.</summary>
    private static readonly (string Marked, string Message)[] Mistakes =
    [
        ("«foo» bar;", "Expected a declaration, and found 'foo'."),
        ("«1»;", "Expected a declaration, and found '1'."),
        ("«function» a() { b(); c(); }", "Expected a declaration, and found 'function'."),
        ("«let» a = 1;", "Expected a declaration, and found the keyword 'let'."),
        ("@compute «const» a = 1;", "Expected 'fn', 'var' or 'override' behind the attributes, and found the keyword 'const'."),
        ("@id(1) «struct» a { b : i32 }", "Expected 'fn', 'var' or 'override' behind the attributes, and found the keyword 'struct'."),
        ("@id(1) «alias» a = b;", "Expected 'fn', 'var' or 'override' behind the attributes, and found the keyword 'alias'."),
        ("@id(1) «const_assert» a;", "Expected 'fn', 'var' or 'override' behind the attributes, and found the keyword 'const_assert'."),
        ("@compute«;»", "Expected 'fn', 'var' or 'override' behind the attributes, and found ';'."),
        ("@«1» fn f() { }", "Expected the name of an attribute, and found '1'."),
        ("@«if» fn f() { }", "Expected the name of an attribute, and found the keyword 'if'."),
        // Here, it is no use to say that this one is there already, or that two arguments are too many.
        ("@id(1) @id(1, 2«;» override a;", "Expected ',' or ')', and found ';'."),

        ("const a«;»", "Expected '=' and a value, and found ';'."),
        ("const a = «;»", "Expected an expression, and found ';'."),
        ("const a = 1 «b»;", "Expected ';', and found 'b'."),
        ("const a = 1 «}»;", "Expected ';', and found '}'."),
        ("var a = «{» 1, 2 };", "Expected an expression, and found '{'."),
        ("var a = b(«{» 1 }, 2);", "Expected an expression, and found '{'."),
        ("const a = b(«{» 1, 2 }, { 3, 4 });", "Expected an expression, and found '{'."),
        ("override a = b(«{» 1 }[0]);", "Expected an expression, and found '{'."),
        ("alias a = b «{» 1 }, 2;", "Expected ';', and found '{'."),
        ("const_assert a(«{» 1 }, 2);", "Expected an expression, and found '{'."),
        ("const «1» = 1;", "Expected a name, and found '1'."),
        ("const «_» = 1;", "Expected a name, and found '_'."),
        ("const «loop» = 1;", "Expected a name, and found the keyword 'loop'."),
        ("const «fn» = 1;", "Expected a name, and found the keyword 'fn'."),
        ("const a : «1» = 1;", "Expected a name, and found '1'."),
        ("const«<»a> b = 1;", "Expected a name, and found '<'."),
        ("override «<»a> b = 1;", "Expected a name, and found '<'."),
        ("var<«>» a : i32;", "Expected an expression, and found '>'."),
        ("var<private «read»> a : i32;", "Expected ',' or '>', and found 'read'."),
        ("var<private> a «i32»;", "Expected ';', and found 'i32'."),
        ("alias a «:» b;", "Expected '=', and found ':'."),
        ("alias a = b«<<»c>;", "Expected ';', and found '<<'."),
        ("alias a = «1»;", "Expected a name, and found '1'."),
        ("struct a { «}»", "Expected a member, and found '}'."),
        ("struct a { b «i32» }", "Expected ':', and found 'i32'."),
        ("struct a { b : i32«;» c : i32 };", "Expected ',' or '}', and found ';'."),
        ("struct a «b» : i32 }", "Expected '{', and found 'b'."),
        ("struct a { @id(1«;» b : i32 }", "Expected ',' or ')', and found ';'."),
        ("struct a { b : i32, «,» }", "Expected a name, and found ','."),
        ("struct a «;»", "Expected '{', and found ';'."),
        ("const_assert«;»", "Expected an expression, and found ';'."),
        ("fn «(») { }", "Expected a name, and found '('."),
        ("fn a «{» }", "Expected '(', and found '{'."),
        ("fn a(b«)» { }", "Expected ':', and found ')'."),
        ("fn a(b : i32 «c» : i32) { }", "Expected ',' or ')', and found 'c'."),
        ("fn a(b : i32«;» c : i32) { d(); if e { } f(); }", "Expected ',' or ')', and found ';'."),
        ("fn a(«,») { }", "Expected a name, and found ','."),
        ("fn a() -> «{» }", "Expected a name, and found '{'."),
        ("fn a() «i32» { }", "Expected '{', and found 'i32'."),
        ("fn a() @location(0) «i32» { }", "Expected '{', and found 'i32'."),
        ("fn a()«;»", "Expected '{', and found ';'."),

        ("const a = (1«;»", "Expected ')', and found ';'."),
        ("const a = b[1«;»", "Expected ']', and found ';'."),
        ("const a = b(1«;»", "Expected ',' or ')', and found ';'."),
        ("const a = b(1 «2»);", "Expected ',' or ')', and found '2'."),
        ("const a = b(«,»);", "Expected an expression, and found ','."),
        ("const a = b.«;»", "Expected a name, and found ';'."),
        ("const a = b.«[»0];", "Expected a name, and found '['."),
        ("const a = («)»;", "Expected an expression, and found ')'."),
        ("const a = b[«]»;", "Expected an expression, and found ']'."),
        ("const a = 1 + «/» 2;", "Expected an expression, and found '/'."),
        ("const a = 1 + «if»;", "Expected an expression, and found the keyword 'if'."),
        ("const a = 1 + «_»;", "Expected an expression, and found '_'."),
        ("const a = b «=» c;", "Expected ';', and found '='."),
        ("const a = 1 < 2 «<» 3;", "'<' cannot follow this expression without parentheses around it."),

        ("fn a() { let b«;» }", "Expected '=' and a value, and found ';'."),
        ("fn a() { let b = «;» }", "Expected an expression, and found ';'."),
        ("fn a() { let «let» = 1; }", "Expected a name, and found the keyword 'let'."),
        ("fn a() { let b = 1 «}»", "Expected ';', and found '}'."),
        ("fn a() { b«;» }", "Expected an assignment, and found ';'."),
        ("fn a() { b.c«;» }", "Expected an assignment, and found ';'."),
        ("fn a() { b()[0]«;» }", "Expected an assignment, and found ';'."),
        ("fn a() { (b())«;» }", "Expected an assignment, and found ';'."),
        ("fn a() { b «+» 1 = 1; }", "Expected an assignment, and found '+'."),
        ("fn a() { b++ «+» 1; }", "Expected ';', and found '+'."),
        ("fn a() { b() «c»(); }", "Expected ';', and found 'c'."),
        ("fn a() { («b + 1») = 1; }", "Nothing can be assigned to this."),
        ("fn a() { «(-b).c» = 1; }", "Nothing can be assigned to this."),
        ("fn a() { («1»)++; }", "Nothing can be assigned to this."),
        ("fn a() { «b<c>» = 1; }", "Nothing can be assigned to this."),
        ("fn a() { «*b<c>[0]» += 1; }", "Nothing can be assigned to this."),
        ("fn a() { «1» = b; }", "Expected a statement, and found '1'."),
        ("fn a() { «-»b = 1; }", "Expected a statement, and found '-'."),
        ("fn a() { «override» b = 1; }", "Expected a statement, and found the keyword 'override'."),
        ("fn a() { «else» { } }", "Expected a statement, and found the keyword 'else'."),
        ("fn a() { _ «+=» 1; }", "Expected '=', and found '+='."),
        ("fn a() { _«++»; }", "Expected '=', and found '++'."),
        ("fn a() { return 1 «}»", "Expected ';', and found '}'."),
        ("fn a() { break «b»; }", "Expected ';', and found 'b'."),
        ("fn a() { continue «b»; }", "Expected ';', and found 'b'."),
        ("fn a() { const_assert b «c»; }", "Expected ';', and found 'c'."),
        ("fn a() { discard«(»); }", "Expected ';', and found '('."),
        ("fn a() { @diagnostic(off, b) «let» c = 1; }", "Expected a block, 'if', 'switch', 'loop', 'for' or 'while' behind the attributes, and found the keyword 'let'."),
        ("fn a() { if «{» } }", "Expected an expression, and found '{'."),
        ("fn a() { if b «c»(); }", "Expected '{', and found 'c'."),
        ("fn a() { if b { } else «c»(); }", "Expected '{', and found 'c'."),
        ("fn a() { if b { } else { } «else» { } }", "Expected a statement, and found the keyword 'else'."),
        ("fn a() { switch b { «}» }", "Expected 'case' or 'default', and found '}'."),
        ("fn a() { switch b { «c»(); } }", "Expected 'case' or 'default', and found 'c'."),
        ("fn a() { switch b { case 1 { } «@»diagnostic(off, c) default { } } }", "Expected '}', and found '@'."),
        ("fn a() { switch b { case «{» } } }", "Expected an expression, and found '{'."),
        ("fn a() { switch b { case 1 «2» { } } }", "Expected '{', and found '2'."),
        ("fn a() { switch b { default «,» 1 { } } }", "Expected '{', and found ','."),
        ("fn a() { switch b { case 1:«:» { } } }", "Expected '{', and found ':'."),
        ("fn a() { loop «;» }", "Expected '{', and found ';'."),
        ("fn a() { loop { continuing { } «b»(); } }", "Expected '}', and found 'b'."),
        ("fn a() { loop { continuing { break if b; «c»(); } } }", "Expected '}', and found 'c'."),
        ("fn a() { loop { continuing { break if b «}» } }", "Expected ';', and found '}'."),
        ("fn a() { «continuing» { } }", "'continuing' can only be at the end of a loop."),
        ("fn a() { loop { if b { «continuing» { } } } }", "'continuing' can only be at the end of a loop."),
        ("fn a() { loop { continuing { «continuing» { } } } }", "'continuing' can only be at the end of a loop."),
        ("fn a() { «break  if» b; }", "'break if' can only be at the end of the block behind 'continuing'."),
        ("fn a() { loop { «break if» b; } }", "'break if' can only be at the end of the block behind 'continuing'."),
        ("fn a() { loop { continuing { { «break if» b; } } } }", "'break if' can only be at the end of the block behind 'continuing'."),
        ("fn a() { for «b» { } }", "Expected '(', and found 'b'."),
        ("fn a() { for («)» { } }", "Expected a statement, and found ')'."),
        ("fn a() { for (b()«)» { } }", "Expected ';', and found ')'."),
        ("fn a() { for (; b«)» { } }", "Expected ';', and found ')'."),
        ("fn a() { for (; ; «var» b = 1) { } }", "Expected a statement, and found the keyword 'var'."),
        ("fn a() { for (; ; b()«;») { } }", "Expected ')', and found ';'."),
        ("fn a() { while b«;» }", "Expected '{', and found ';'."),

        // The tokenizer has found these. The parser does not add that it would have liked something else better.
        ("const a = «#»;", "The character '#' (U+0023) has no meaning in WGSL."),
        ("const «enum» = 1;", "The word 'enum' is reserved for later versions of WGSL."),
        ("const a = 1 «#»;", "The character '#' (U+0023) has no meaning in WGSL."),
        ("const a = «01»;", "'01' is no number: a whole number does not begin with 0."),
    ];

    private static void MistakesAreExplained()
    {
        foreach ((string marked, string message) in Mistakes)
        {
            CheckProblems(marked, hasTree: false, message);
            // Whatever is behind it is no problem, and nothing before it.
            CheckProblems($"{string.Join(" ", Declarations)} {marked}", hasTree: false, message);
        }

        // Something is missing at the end.
        string[] unfinished =
        [
            "alias a = b", "const a = 1", "enable f16", "fn a() {", "fn a() { b(); ", "fn a() { if b { }", "fn a() { loop { continuing { }", "fn a() { switch b { case 1 { }", "struct a { b : i32,", "fn a(", "fn",
            "@compute", "@", "const a = (1", "const a = b(", "const a = -", "diagnostic(", "fn a() { b", "fn a() { return",
        ];
        foreach (string source in unfinished)
        {
            Module? module = Read(source, out IReadOnlyList<Problem> problems);
            Check.Equal((1, source.Length, 0, true), (problems.Count, problems[0].Start, problems[0].Length, problems[0].Message.EndsWith("and found the end of the module.")), $"The problem of \"{source}\"");
            Check.True(module is null, $"There is no tree for \"{source}\".");
        }

        // Whatever a module has in it, a message shows only the beginning of it. A letter with two units is not cut in half.
        string name = new('a', 39);
        CheckProblems($"const a = 1 «{name}bc»;", hasTree: false, $"Expected ';', and found '{name}b…'.");
        CheckProblems($"const a = 1 «{name}𐰓»;", hasTree: false, $"Expected ';', and found '{name}…'.");
        const string everywhere = "enable «#»; requires «#»; diagnostic(off, #); diagnostic«(info, #)»; diagnostic(«#», b); «@#» @diagnostic(off, #) «@diagnostic(off, #)» fn a() { }";
        CheckProblems(everywhere.Replace("#", $"{name}bc"), hasTree: true, $"There is no extension '{name}b…'.", $"There is no language extension '{name}b…'.", $"Another directive has '{name}b…' with 'off'.",
            $"'{name}b…' is no severity. These are 'error', 'warning', 'info' and 'off'.", $"There is no attribute '@{name}…'.", $"There is another filter for '{name}b…' here already.");
    }

    private static void ParserGoesOn()
    {
        // The parser knows where most of the declarations end, so it reads even an attribute right behind them. Behind these, it goes on at the next keyword.
        string[] unclear = ["const «fn» = 1;", "struct a «;»", "fn a()«;»", "@compute«;»"];
        foreach ((string marked, string message) in Mistakes)
        {
            if (unclear.Contains(marked))
                CheckProblems($"{marked} @foo var «1»; fn b() {{ }}", hasTree: false, message, "Expected a name, and found '1'.");
            else
                CheckProblems($"{marked} «@foo» var «1»; fn b() {{ }}", hasTree: false, message, "There is no attribute '@foo'.", "Expected a name, and found '1'.");
        }

        // If the end is what is missing, a keyword shows where the next one begins. The second problem shows that this one is read.
        (string Keyword, string Behind)[] declarations = [("fn", "«1»() { }"), ("struct", "«1» { a : i32 }"), ("alias", "«1» = a;"), ("override", "«1»;"), ("var", "«1»;"), ("const", "«1» = 2;"), ("const_assert", "«,»;")];
        foreach ((string keyword, string behind) in declarations)
        {
            string next = keyword == "const_assert" ? "Expected an expression, and found ','." : "Expected a name, and found '1'.";
            foreach (string unfinished in new[] { "const a = 1", "var<private> a : b", "alias a = b", "const_assert a" })
                CheckProblems($"{unfinished} «{keyword}» {behind}", hasTree: false, $"Expected ';', and found the keyword '{keyword}'.", next);
            CheckProblems($"const a = «{keyword}» {behind}", hasTree: false, $"Expected an expression, and found the keyword '{keyword}'.", next);
            CheckProblems($"fn a() «{keyword}» {behind}", hasTree: false, $"Expected '{{', and found the keyword '{keyword}'.", next);

            // The last three can also be in the function that is not over yet.
            if (keyword is not ("var" or "const" or "const_assert"))
            {
                CheckProblems($"fn a() {{ if b {{ c(); }} «{keyword}» {behind}", hasTree: false, $"Expected a statement, and found the keyword '{keyword}'.", next);
                CheckProblems($"struct a {{ b «{keyword}» {behind}", hasTree: false, $"Expected ':', and found the keyword '{keyword}'.", next);
            }
        }

        CheckProblems("enable f16 «enable» «1»; requires subgroup_id «requires» «1»;", hasTree: false,
            "Expected ';', and found the keyword 'enable'.", "Expected a name, and found '1'.", "Expected ';', and found the keyword 'requires'.", "Expected a name, and found '1'.");
        CheckProblems("const a = 1 «}» const «1» = 2;", hasTree: false, "Expected ';', and found '}'.", "Expected a name, and found '1'.");
        // In a function with a mistake, no other one is looked for, and nothing in it is taken for the next declaration.
        CheckProblems("fn a() { b«;» var 1; const 1; const_assert; { } } «@foo» fn c() { }", hasTree: false, "Expected an assignment, and found ';'.", "There is no attribute '@foo'.");
        // As long as there are too many braces, that is one problem.
        CheckProblems("fn a() { } «}» } } const b = «;»", hasTree: false, "Expected a declaration, and found '}'.", "Expected an expression, and found ';'.");
        CheckProblems("fn a() { b(«;» } } } «foo» fn c() { }", hasTree: false, "Expected an expression, and found ';'.", "Expected a declaration, and found 'foo'.");
    }

    private static void AttributesAreChecked()
    {
        // What each of them can be in front of, and how many arguments it takes at least and at most.
        const string interfaces = "parameters, return types, members of structures";
        (string Name, int Least, int Most, string Places)[] attributes =
        [
            ("align", 1, 1, "members of structures"), ("binding", 1, 1, "variables outside of functions"), ("blend_src", 1, 1, "members of structures"), ("builtin", 1, 2, interfaces),
            ("compute", 0, 0, "functions"), ("const", 0, 0, "built-in functions"), ("fragment", 0, 0, "functions"), ("group", 1, 1, "variables outside of functions"),
            ("id", 1, 1, "override declarations"), ("interpolate", 1, 2, interfaces), ("invariant", 0, 0, interfaces), ("location", 1, 1, interfaces), ("must_use", 0, 0, "functions"),
            ("size", 1, 1, "members of structures"), ("subgroup_size", 1, 1, "functions"), ("vertex", 0, 0, "functions"), ("workgroup_size", 1, 3, "functions"),
            ("diagnostic", 2, 2, "functions, statements with blocks"),
        ];
        // Where they can be written at all, with a # there.
        (string Place, string Source)[] places =
        [
            ("functions", "# fn a() { }"), ("parameters", "fn a(b : i32, # c : i32) { }"), ("return types", "fn a() -> # i32 { return 1; }"), ("members of structures", "struct a { # b : i32 }"),
            ("variables outside of functions", "# var<private> a : i32;"), ("override declarations", "# override a : i32;"),
            .. new[]
            {
                "# { }", "# if b { }", "if b # { }", "if b { } else if c # { }", "if b { } else # { }", "# switch b { default { } }", "switch b # { default { } }", "switch b { default # { } }",
                "# loop { }", "loop # { }", "loop { continuing # { } }", "# for (; ; ) { }", "for (; ; ) # { }", "# while b { }", "while b # { }",
            }.Select(statement => ("statements with blocks", $"fn a() {{ {statement} }}")),
            ("statements with blocks", "fn a() # { }"),
        ];
        foreach ((string name, int least, int most, string allowed) in attributes)
        {
            string text = name == "diagnostic" ? "@diagnostic(off, b)" : least == 0 ? $"@{name}" : $"@{name}({string.Join(", ", Enumerable.Repeat("b", least))})";
            string[] others = allowed.Split(", ");
            string description = others.Length == 1 ? others[0] : $"{string.Join(", ", others[..^1])} and {others[^1]}";
            foreach ((string place, string source) in places)
            {
                if (others.Contains(place))
                    Check.Equal(source.Replace("#", text), Rewrite(source.Replace("#", text)), "The tree with the attribute");
                else
                    CheckProblems(source.Replace("#", $"«{text}»"), hasTree: true, $"'@{name}' cannot be here. It is for {description}.");
            }

            if (name is "const" or "diagnostic")
                continue;
            string front = places.First(place => others.Contains(place.Place)).Source;
            CheckProblems(front.Replace("#", $"{text} «{text}»"), hasTree: true, $"There is another '@{name}' here already.");
            string expected = most == least ? $"{most}" : most == least + 1 ? $"{least} or {most}" : $"{least} to {most}";
            for (int count = 0; count <= most + 2; count++)
            {
                string arguments = $"@{name}({string.Join(", ", Enumerable.Repeat("b", count))})";
                if (most == 0)
                    CheckProblems(front.Replace("#", $"«{arguments}»"), hasTree: true, $"'@{name}' takes no arguments, and so it has no brackets.");
                else if (count >= least && count <= most)
                    Check.Equal(front.Replace("#", arguments), Rewrite(front.Replace("#", arguments)), "The tree with the attribute");
                else
                    CheckProblems(front.Replace("#", $"«{arguments}»"), hasTree: true, $"'@{name}' takes {expected} argument{(most == 1 ? "" : "s")}, and here {(count == 1 ? "is" : "are")} {count}.");
            }

            if (most > 0)
                CheckProblems(front.Replace("#", $"«@{name}»"), hasTree: true, $"'@{name}' takes {expected} argument{(most == 1 ? "" : "s")}, and here are 0.");
        }

        // These two take names, which stand for nothing that a module declares. Everything else takes values.
        foreach (string name in new[] { "builtin", "interpolate" })
        {
            foreach (string value in new[] { "1", "b.c", "b<c>", "b()", "-b" })
                CheckProblems($"struct a {{ «@{name}({value})» b : i32 }}", hasTree: true, $"'@{name}' takes only names.");
        }

        CheckDeclaration("@workgroup_size(1 + b, c(2), (3)) @compute fn a() { }", "@workgroup_size((1 + b), c(2), 3) @compute fn a() { }");

        // What has no meaning is a problem wherever it is, and only once.
        CheckProblems("«@foo» «@foo(1, 2)» var a : i32; struct b { «@Align(4)» c : i32 } fn d() { «@stage()» { } }", hasTree: true,
            "There is no attribute '@foo'.", "There is no attribute '@foo'.", "There is no attribute '@Align'.", "There is no attribute '@stage'.");

        // Filters are only twice in one place if they are for the same rule. If they say the same, that is no help.
        CheckDeclaration("@diagnostic(off, b) @diagnostic(off, c) @diagnostic(off, b.c) fn a() @diagnostic(off, b) { }", "@diagnostic(off, b) @diagnostic(off, c) @diagnostic(off, b.c) fn a() @diagnostic(off, b) { }");
        CheckProblems("@diagnostic(off, b) «@diagnostic(info, b)» «@diagnostic(off, b)» fn a() { }", hasTree: true, "There is another filter for 'b' here already.", "There is another filter for 'b' here already.");
        CheckProblems("@diagnostic(off, b.c) @compute «@diagnostic(off, b . c)» fn a() { }", hasTree: true, "There is another filter for 'b.c' here already.");
        CheckProblems("@diagnostic(«fatal», b) fn a() { }", hasTree: true, "'fatal' is no severity. These are 'error', 'warning', 'info' and 'off'.");
        // Its brackets have a form of their own, so here it is the grammar that has something against it.
        CheckProblems("@diagnostic «fn» a() { }", hasTree: false, "Expected '(', and found the keyword 'fn'.");
        CheckProblems("@diagnostic(off«)» fn a() { }", hasTree: false, "Expected ',', and found ')'.");
        CheckProblems("@diagnostic(off, b, «c») fn a() { }", hasTree: false, "Expected ')', and found 'c'.");
        CheckProblems("@const«(») fn a() { }", hasTree: false, "Expected 'fn', 'var' or 'override' behind the attributes, and found '('.");
    }

    private static void DirectivesAreRead()
    {
        (Extensions Extension, string Name, string Feature)[] extensions =
        [
            (Extensions.F16, "f16", "shader-f16"), (Extensions.ClipDistances, "clip_distances", "clip-distances"), (Extensions.DualSourceBlending, "dual_source_blending", "dual-source-blending"),
            (Extensions.Subgroups, "subgroups", "subgroups"), (Extensions.PrimitiveIndex, "primitive_index", "primitive-index"),
            // This one cannot do without the other.
            (Extensions.SubgroupSizeControl | Extensions.Subgroups, "subgroup_size_control", "subgroup-size-control"), (Extensions.AtomicVec2uMinMax, "atomic_vec2u_min_max", "atomic-vec2u-min-max"),
        ];
        foreach ((Extensions extension, string name, string feature) in extensions)
        {
            Check.Equal(extension, Read($"enable {name};").Extensions, $"What {name} enables");
            var list = new ProblemList();
            Module? module = Parser.Read($"enable {name}; const a = 1;", Extensions.None, list);
            Check.Equal(new Problem(7, name.Length, $"The extension '{name}' needs a device with the feature '{feature}'."), list.Problems.Single(), "The problem with a device that has nothing");
            Check.Equal(extension, module!.Extensions, "What is enabled all the same");
            Check.True(Parser.Read($"enable {name};", extension, new ProblemList()) is not null, "A device can have it alone.");
        }

        Check.Equal(Enum.GetValues<Extensions>().Length - 1, extensions.Length, "How many extensions there are");
        Check.Equal(Extensions.None, Read("const a = 1;").Extensions, "What is enabled without a directive");
        Check.Equal(Extensions.F16 | Extensions.Subgroups | Extensions.ClipDistances, Read("enable f16, subgroups,; enable clip_distances; enable f16;").Extensions, "What several directives enable");
        CheckProblems("enable f16, «foo», «F16»;", hasTree: true, "There is no extension 'foo'.", "There is no extension 'F16'.");
        // This is one that a module can use without enabling it.
        CheckProblems("enable «pointer_composite_access»;", hasTree: true, "There is no extension 'pointer_composite_access'.");

        string[] languageExtensions =
        [
            "readonly_and_readwrite_storage_textures", "packed_4x8_integer_dot_product", "unrestricted_pointer_parameters", "pointer_composite_access", "uniform_buffer_standard_layout",
            "subgroup_id", "subgroup_uniformity", "texture_and_sampler_let", "texture_formats_tier1", "linear_indexing", "immediate_address_space", "fragment_depth", "buffer_view", "swizzle_assignment",
            "atomic_vec2u_min_max",
        ];
        Read(string.Concat(languageExtensions.Select(name => $"requires {name};")));
        Read($"requires {string.Join(", ", languageExtensions)},;");
        Check.Equal(string.Join(" ", languageExtensions), string.Join(" ", ExtensionTable.LanguageExtensions), "The names that this knows");
        CheckProblems("requires subgroup_id, «f16», «foo»;", hasTree: true, "There is no language extension 'f16'.", "There is no language extension 'foo'.");

        Module filtered = Read("diagnostic(off, a); diagnostic(info, b.c); diagnostic(warning, d,); diagnostic(error, e); diagnostic(off, a);");
        Check.Equal("a Off, b.c Info, d Warning, e Error", string.Join(", ", filtered.Severities.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key} {pair.Value}")), "What the filters say");
        Check.True(Severity.Off < Severity.Info && Severity.Info < Severity.Warning && Severity.Warning < Severity.Error, "The worst comes last.");
        CheckProblems("diagnostic(off, a); diagnostic(off, b); diagnostic«(info, a)»;", hasTree: true, "Another directive has 'a' with 'off'.");
        CheckProblems("diagnostic(«on», a);", hasTree: true, "'on' is no severity. These are 'error', 'warning', 'info' and 'off'.");

        // They have to be the first things in a module.
        Read("enable f16; diagnostic(off, a); requires subgroup_id; const a = 1;");
        foreach (string first in new[] { "const a = 1;", ";", "fn a() { }", "const_assert true;" })
        {
            CheckProblems($"{first} «enable» f16; const b = 1; «requires» subgroup_id; «diagnostic»(off, a);", hasTree: false,
                "Directives such as 'enable' have to come before everything else.", "Directives such as 'requires' have to come before everything else.", "Directives such as 'diagnostic' have to come before everything else.");
        }

        CheckProblems("enable«;»", hasTree: false, "Expected a name, and found ';'.");
        CheckProblems("enable f16 «subgroups»;", hasTree: false, "Expected ';', and found 'subgroups'.");
        CheckProblems("enable f16, «,»;", hasTree: false, "Expected a name, and found ','.");
        CheckProblems("requires «1»;", hasTree: false, "Expected a name, and found '1'.");
        CheckProblems("diagnostic «off», a;", hasTree: false, "Expected '(', and found 'off'.");
        CheckProblems("diagnostic(off, a.b«.»c);", hasTree: false, "Expected ')', and found '.'.");
        CheckProblems("diagnostic(off, a); diagnostic(info, a«;»", hasTree: false, "Expected ')', and found ';'.");
        CheckProblems("diagnostic(off, a) «const» b = 1;", hasTree: false, "Expected ';', and found the keyword 'const'.");
        // After a mistake in one, there can be others.
        CheckProblems("enable «1»; enable f16; diagnostic«;» enable «foo»;", hasTree: false, "Expected a name, and found '1'.", "Expected '(', and found ';'.", "There is no extension 'foo'.");
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    /// <summary>Puts something into itself again and again, where it has a #.</summary>
    private static string Nest(string text, int count, string inside) => Repeat(text[..text.IndexOf('#')], count) + inside + Repeat(text[(text.IndexOf('#') + 1)..], count);

    private static readonly string[] NestedBlocks =
    [
        "{ # }", "if a { # }", "if a { } else { # }", "if a { } else if b { # }", "switch a { default { # } }", "loop { # }", "for (; ; ) { # }", "while a { # }", "@diagnostic(off, b) if a { b(); # b(); }",
    ];

    /// <summary>The second text is what the innermost one looks like, with a mark on the first expression in it.</summary>
    private static readonly (string Text, string Innermost)[] NestedExpressions =
    [
        ("(#)", "(«a»)"), ("-#", "-«a»"), ("!#", "!«a»"), ("~#", "~«a»"), ("*#", "*«a»"), ("&#", "&«a»"), ("- #", "- «a»"), ("a(#)", "a(«a»)"), ("a(1, #, 2)", "a(«1», a, 2)"), ("a[#]", "a[«a»]"),
        ("a[#].b", "a[«a»].b"), ("a<#>", "a<«a»>"), ("a<b, #>()", "a<«b», a>()"), ("(1 + #)", "(«1» + a)"), ("(# + 1)", "(«a» + 1)"), ("1 + (2 * #)", "1 + («2» * a)"), ("a & (#)", "a & («a»)"),
    ];

    private static void NestingIsLimited()
    {
        const string tooManyBlocks = "This block is in too many others. There can be 127 in each other.";
        const string tooManyExpressions = "Too many expressions are in each other here. There can be 128.";
        foreach (string block in NestedBlocks)
        {
            // Those of one function do not count for the next one, whether they were too many or not.
            string most = Nest(block, 127, "a();");
            Read($"fn a() {{ {most} {most} }} fn b() {{ {most} }}");
            CheckProblems($"fn a() {{ {Nest(block, 127, "a(); «{» } a();")} }} fn b() {{ {most} }}", hasTree: false, tooManyBlocks);
        }

        // The end of a loop is one of its blocks as well.
        Read($"fn a() {{ {Nest("loop { continuing { # } }", 63, "{ }")} }}");
        CheckProblems($"fn a() {{ {Nest("loop { continuing { # } }", 63, "{ «{» } }")} }}", hasTree: false, tooManyBlocks);
        CheckProblems($"fn a() {{ {Nest("{ # }", 126, "loop { continuing «{» } }")} }}", hasTree: false, tooManyBlocks);
        // Where another one would be too many, it is not there at all.
        CheckProblems($"fn a() {{ {Nest("{ # }", 127, "if a «b»();")} }}", hasTree: false, "Expected '{', and found 'b'.");

        foreach ((string expression, string innermost) in NestedExpressions)
        {
            string most = Nest(expression, 127, "a");
            Read($"const a = {most}; const b = {most}; fn a() {{ a = {most}; a[{Nest(expression, 126, "a")}]++; }}");
            CheckProblems($"const a = {Nest(expression, 127, innermost)}; const b = {most};", hasTree: false, tooManyExpressions);
        }

        CheckProblems($"fn a() {{ {Repeat("*", 128)}«a» = 1; }}", hasTree: false, tooManyExpressions);
        // In a sign that is read as two, the second one can be too much.
        Read($"const a = {Repeat("--", 63)}-a;");
        CheckProblems($"const a = {Repeat("--", 64)}«a»;", hasTree: false, tooManyExpressions);
        CheckProblems($"const a = !{Repeat("--", 63)}-«-»a;", hasTree: false, tooManyExpressions);

        // Without any brackets, each of these has the one before it as a part.
        const string tooManyParts = "This expression has too many parts that depend on each other. There can be 512, one after the other.";
        foreach (string next in new[] { " + a", " * a", "-a", " && a", " || a", " & a", " | a", " ^ a", ".b", "[0]" })
        {
            Read($"const a = a{Repeat(next, 511)};");
            CheckProblems($"const a = «a{Repeat(next, 512)}»;", hasTree: false, tooManyParts);
            CheckProblems($"const a = 1 - ((«a{Repeat(next, 512)}») + 1);", hasTree: false, tooManyParts);
            if (next[0] is '.' or '[')
            {
                Read($"fn a() {{ a{Repeat(next, 511)} = 1; }}");
                CheckProblems($"fn a() {{ «a{Repeat(next, 512)}» = 1; }}", hasTree: false, tooManyParts);
            }
        }

        // Things that are only beside each other can be as many as one likes.
        Read($"const a = b({Repeat("(a), ", 1000)}); fn a() {{ {Repeat("{ } ", 1000)} if a {{ }} {Repeat("else if a { } ", 1000)} }}");

        // This needs the most calls in each other, and a thread with a small stack can read it as well.
        string deepest = Nest("switch a { default { # } }", 127, $"a = {Nest("a<b, #>()", 127, "a")};");
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                Read($"fn a() {{ {deepest} }}");
            }
            catch (Exception caught)
            {
                exception = caught;
            }
        }, maxStackSize: 512 << 10);
        thread.Start();
        thread.Join();
        Check.Equal(null, exception, "What went wrong with the deepest module");
    }

    private static void DeepSourcesAreProblems()
    {
        const int depth = 10_000;
        foreach (string block in NestedBlocks)
        {
            CheckOneProblem($"fn a() {{ {Nest(block, depth, "")} }}");
            CheckOneProblem($"fn a() {{ {Repeat(block[..block.IndexOf('#')], depth)}");
        }

        foreach ((string expression, _) in NestedExpressions)
        {
            CheckOneProblem($"const a = {Nest(expression, depth, "a")};");
            CheckOneProblem($"const a = {Repeat(expression[..expression.IndexOf('#')], depth)}");
            CheckOneProblem($"fn a() {{ {Nest(expression, depth, "a")} = 1; }}");
        }

        CheckOneProblem($"var a : {Nest("a<#>", depth, "a")};");
        CheckOneProblem($"const a = a{Repeat(" + a", depth)};");
        CheckOneProblem($"const a = a{Repeat(".a", depth)};");

        static void CheckOneProblem(string source)
        {
            Module? module = Read(source, out IReadOnlyList<Problem> problems);
            Check.True(module is null && problems.Count == 1, $"\"{source[..60]}…\" is one problem: {string.Join(" ", problems)}");
        }
    }

    private static void AnythingCanBeParsed()
    {
        string[] texts =
        [
            "alias", "break", "case", "const", "const_assert", "continue", "continuing", "default", "diagnostic", "discard", "else", "enable", "false", "fn", "for", "if", "let", "loop", "override",
            "requires", "return", "struct", "switch", "true", "var", "while", "a", "b", "off", "1", "2.5f", "&", "&&", "->", "@", "/", "!", "[", "]", "{", "}", ":", ",", "=", "==", ">", ">=", ">>",
            "<", "<<", "%", "-", "--", ".", "+", "++", "|", "||", "(", ")", ";", "*", "~", "_", "^", "+=", "<<=", "#", "enum", "01", "/*", "//", "\n",
        ];
        var random = new Random(1);
        for (int i = 0; i < 30_000; i++)
            CheckAny(string.Join(' ', Enumerable.Range(0, random.Next(1, 40)).Select(_ => texts[random.Next(texts.Length)])));

        // Modules that were right before one or two changes. Some of them still are.
        string[] values = ["a", "b", "1", "0x1p3", "true", "(b)", "-a", "--b", "&&a", "a.b", "a[1]", "a(1, b)", "a<b>(1)", "a<b, 1>", "a + b", "a--b", "a && b", "a | b"];
        int right = 0;
        for (int i = 0; i < 30_000; i++)
        {
            string source = random.Next(2) == 0
                ? $"{Pick(Declarations)} {Pick(Declarations)}"
                : $"fn a() {{ {Pick(Statements)} {Pick(Statements)} }}";
            List<string> parts = GetTokens(source);
            for (int changes = random.Next(1, 3); changes > 0; changes--)
            {
                int place = random.Next(parts.Count);
                switch (random.Next(6))
                {
                    case 0:
                        parts.RemoveAt(place);
                        break;
                    case 1:
                        parts.Insert(place, parts[random.Next(parts.Count)]);
                        break;
                    case 2:
                        parts[place] = Pick(texts);
                        break;
                    default:
                        int[] names = [.. Enumerable.Range(0, parts.Count).Where(index => parts[index] is "a" or "b" or "c")];
                        if (names.Length > 0)
                            parts[names[random.Next(names.Length)]] = Pick(values);
                        break;
                }
            }

            right += CheckAny(string.Join(' ', parts)) ? 1 : 0;
        }

        Check.True(right is > 1000 and < 29_000, $"Some of these are right, and others are not: {right} of them are.");

        string Pick(string[] list) => list[random.Next(list.Length)];

        static bool CheckAny(string source)
        {
            Module? module = Read(source, out IReadOnlyList<Problem> problems);
            Check.True(module is not null || problems.Count > 0, $"\"{source}\" gives a tree or a problem.");
            if (problems.Count > 0)
                return false;
            // Then everything in it is in the tree, and in the same order.
            string text = SyntaxWriter.Write(module!);
            Check.Equal(GetContent(source), GetContent(text), $"What is in the tree of \"{source}\"");
            Check.Equal(text, Rewrite(text), "The tree of the text of a tree");
            return true;
        }

        // Without everything that only separates.
        static string GetContent(string source) => string.Join(' ', Tokenizer.Read(source, new ProblemList())
            .Where(token => token.Kind is not (TokenKind.ParenLeft or TokenKind.ParenRight or TokenKind.Comma or TokenKind.Colon or TokenKind.Semicolon or TokenKind.Case or TokenKind.End))
            .Select(token => token.Kind switch
            {
                >= TokenKind.AbstractIntLiteral and <= TokenKind.F16Literal => $"{token.Kind} {token.Bits}",
                TokenKind.MinusMinus => "- -",
                TokenKind.AndAnd => "& &",
                _ => source.Substring(token.Start, token.Length),
            }));
    }

    private static void LongModulesAreParsed()
    {
        const int count = 100_000;
        string[] right =
        [
            Repeat("const a : vec2<f32> = b(1.5, c.d[2]);\n", count), Repeat("fn a() { }", count), Repeat(";", count), $"fn a() {{ {Repeat("a = b * c + d;", count)} }}", $"fn a() {{ {Repeat("{ } ", count)} }}",
            $"fn a() {{ if a {{ }} {Repeat("else if a { }", count)} }}", $"fn a() {{ switch a {{ {Repeat("case 1 { }", count)} }} }}", $"fn a() {{ switch a {{ case {Repeat("1, ", count)} {{ }} }} }}",
            $"struct a {{ {Repeat("b : i32, ", count)} }}", $"fn a({Repeat("b : i32, ", count)}) {{ }}", $"const a = b({Repeat("1, ", count)});", $"var a : b<{Repeat("1, ", count)}>;",
        ];
        string[] wrong =
        [
            Repeat("const a = ;", count), Repeat("fn ", count), Repeat("fn a() { if ", count), Repeat("}", count), Repeat("struct { ", count), Repeat("@", count), Repeat("@a ", count), Repeat("enable ", count),
            Repeat("a ", count), $"fn a() {{ 1 {Repeat("a();", count)} }}", $"const {Repeat("fn a() { }", count)}", $"{Repeat("@a(1) ", count)} fn a() {{ }}", Repeat("const enum = 1;", count),
        ];
        var watch = Stopwatch.StartNew();
        foreach (string source in right)
            Read(source);
        foreach (string source in wrong)
        {
            Read(source, out IReadOnlyList<Problem> problems);
            Check.True(problems.Count is > 0 and <= ProblemList.Most, $"There are {problems.Count} problems with \"{source[..60]}…\".");
        }

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
        Check.Equal(ProblemList.Most, CountProblems(Repeat("const a = ;", count)), "How many problems a module can have");

        static int CountProblems(string source)
        {
            Read(source, out IReadOnlyList<Problem> problems);
            return problems.Count;
        }
    }
}
