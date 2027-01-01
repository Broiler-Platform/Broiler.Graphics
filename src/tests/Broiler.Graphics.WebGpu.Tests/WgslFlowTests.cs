using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Where the statements of a function lead to, and where each of them can be.</summary>
internal static class WgslFlowTests
{
    private const string EndlessLoop = "This loop can never end. It needs a 'break', a 'return' or a condition.";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the specification's examples lead to where its comments say", ExamplesLeadWhereTheySay));
        tests.Add(("a function that returns something does so on every way", FunctionsReturnOnEveryWay));
        tests.Add(("every loop has a way out", LoopsHaveAWayOut));
        tests.Add(("nothing jumps from where it cannot leave", JumpsHaveTheirPlaces));
        tests.Add(("a switch has one part for each number, and one for the rest", SwitchesAreComplete));
        tests.Add(("a result that matters is used", ResultsAreUsed));
        tests.Add(("nothing in a module calls an entry point", EntryPointsAreNotCalled));
        tests.Add(("one mistake in the flow makes one problem", MistakesMakeOneProblem));
        tests.Add(("in any function, the table of the specification finds the same", TableFindsTheSame));
        tests.Add(("the time for the flow grows with the length of a module, and not faster", LongModulesAreChecked));
    }

    /// <summary>Looks for everything that is wrong with a module whose grammar and names are right.</summary>
    public static (Module Module, IReadOnlyList<Problem> Problems) FindProblems(string source)
    {
        var list = new ProblemList();
        Module? module = Parser.Read(source, (Extensions)~0, list);
        Declaration[]? order = module is null ? null : NameResolver.Resolve(source, module, list);
        Check.Equal("", string.Join(" ", list.Problems.Where(problem => problem.Severity == Severity.Error)), $"Errors before the types are looked at in \"{source}\"");
        TypeChecker.Check(module!, order!, list);
        FlowChecker.Check(module!, list);
        PointerChecker.Check(order!, list);
        InterfaceChecker.Check(module!, list);
        StageChecker.Check(order!, list);
        UniformityChecker.Check(module!, order!, source, list);
        return (module!, list.Problems);
    }

    /// <summary>Checks what is wrong with a module. In the source, the place of each problem is between « and ».</summary>
    public static void CheckProblems(string marked, params string[] messages)
    {
        var source = new MarkedSource(marked);
        (_, IReadOnlyList<Problem> problems) = FindProblems(source.Text);
        source.CheckProblems([.. problems.OrderBy(problem => problem.Start)], messages);
    }

    /// <summary>Checks what is wrong with some statements in a function. Each problem in them has the same message.</summary>
    private static void CheckBodies(string header, string message, params string[] bodies)
    {
        foreach (string body in bodies)
            CheckProblems($"{header} {{ {body} }}", [.. Enumerable.Repeat(message, body.Count(character => character == '«'))]);
    }

    private static void ExamplesLeadWhereTheySay()
    {
        // Behind each statement is where it leads to, and behind a function where its body does.
        string[] examples =
        [
            """
            fn simple() -> i32 {
                var a: i32; // Next
                return 0;  // Return
                a = 1;     // Next
                return 2;  // Return
            } // Return
            """,
            """
            fn nested() -> i32 {
                var a: i32; // Next
                {
                    a = 2; // Next
                    return 1; // Return
                } // Return
                a = 1; // Next
                return 2; // Return
            } // Return
            """,
            """
            fn if_example() {
                var a: i32 = 0; // Next
                loop {
                    if a == 5 {
                        break; // Break
                    } // Next, Break
                    a = a + 1; // Next
                } // Next
            } // Next
            """,
            """
            fn if_example() {
                var a: i32 = 0; // Next
                loop {
                    if a == 5 {
                        break; // Break
                    } else {
                        continue; // Continue
                    } // Break, Continue
                    a = a + 1; // Next
                } // Next
            } // Next
            """,
            """
            fn if_example() {
                var a: i32 = 0; // Next
                loop {
                    if a == 5 {
                        break; // Break
                    } else if a == 42 {
                        continue; // Continue
                    } else {
                        return; // Return
                    } // Return, Break, Continue
                } // Next, Return
            } // Next, Return
            """,
            """
            fn switch_example() {
                var a: i32 = 0; // Next
                switch a {
                    default: {
                        break; // Break
                    }
                } // Next
                a = 5; // Next
            } // Next
            """,
            """
            fn conditional_continue() {
                var a: i32; // Next
                loop {
                    if a == 5 {
                        break; // Break
                    } // Next, Break
                    if a % 2 == 1 {
                        continue; // Continue
                    } // Next, Continue
                    a = a * 2; // Next
                    continuing {
                        a = a + 1; // Next
                    }
                } // Next
            } // Next
            """,
            """
            fn redundant_continue_with_continuing() {
                var a: i32; // Next
                loop {
                    if a == 5 {
                        break; // Break
                    } // Next, Break
                    continue; // Continue
                    continuing {
                        a = a + 1; // Next
                    }
                } // Next
            } // Next
            """,
            """
            fn continue_end_of_loop_body() {
                for (var i: i32 = 0; i < 5; i++ ) {
                    continue; // Continue
                } // Next
            } // Next
            """,
            // These are for what the examples of the specification leave out.
            """
            fn g() -> i32 { return 1; } fn others(a : i32) -> i32 {
                ;
                const_assert true; // Next
                discard; // Next
                _ = a; // Next
                g(); // Next
                workgroupBarrier(); // Next
                while a == 1 {
                    return 1; // Return
                } // Next, Return
                switch a {
                    case 1 {
                        return 1; // Return
                    }
                    case 2 {
                    }
                    default {
                        loop {
                            break; // Break
                        } // Next
                    }
                } // Next, Return
                loop {
                    return 1; // Return
                    continuing {
                        break if a == 1;
                    }
                } // Return
            } // Return
            """,
        ];
        foreach (string source in examples)
        {
            (Module module, IReadOnlyList<Problem> problems) = FindProblems(source);
            Check.Equal("", string.Join(" ", problems), $"What is wrong with {source}");
            var function = (FunctionDeclaration)module.Declarations[^1];
            Statement[] statements = [.. WgslParserTests.FindParts(function).OfType<BlockStatement>().SelectMany(block => block.Statements)];
            Check.Equal(source.Split("// ").Length - 1, statements.Length + 1, $"How many statements have a comment in {source}");
            foreach (Statement statement in statements.Append(function.Body))
            {
                string rest = source[statement.End..].Split('\n')[0];
                Check.Equal(rest[(rest.IndexOf("// ", StringComparison.Ordinal) + 3)..].Trim(), $"{statement.Behavior}", $"Where \"{source[statement.Start..statement.End]}\" leads to");
            }
        }

        CheckProblems("fn invalid_infinite_loop() { «loop { }» }", EndlessLoop);
        CheckProblems("fn invalid_infinite_loop() { «loop { discard; }» }", EndlessLoop);
        CheckProblems("fn missing_return () -> i32 { var a: i32 = 0; if a == 42 { return a; } «}»", "'missing_return' can end here without returning a value.");
        CheckProblems("fn continue_out_of_loop () { var a: i32 = 0; if a > 0 { «continue»; } }", "'continue' can only be in a loop.");
        CheckProblems("fn continue_out_of_loop () { var a: i32 = 0; if a > 0 { «break»; } }", "'break' can only be in a loop or in a 'switch'.");
    }

    private static void FunctionsReturnOnEveryWay()
    {
        const string header = "fn g() -> i32 { return 1; } fn f(a : bool, i : i32) -> i32";
        CheckBodies(header, "",
            "return 1;", "return 1; return 2;", "{ return 1; }", "_ = i; return 1; ;", "return 1; _ = i;", "{ { return 1; } } _ = i;", "if a { } return 1;", "while a { } return 1;",
            "if a { return 1; } else { return 2; }", "if a { return 1; } else if a { return 2; } else { return 3; }", "if a { _ = i; } else { return 2; } return 1;",
            "switch i { default { return 1; } }", "switch i { case 1 { return 1; } case 2, default { return 2; } }", "switch i { default { return 1; break; } }",
            "loop { return 1; }", "loop { if a { return 1; } }", "loop { if a { return 1; } continuing { _ = i; } }", "loop { return 1; continuing { break if a; } }", "loop { loop { return 1; } }", "loop { loop { break; } return 1; }",
            "loop { switch i { default { return 1; } } }", "loop { switch i { case 1 { continue; } default { return 1; } } }", "for (;;) { return 1; }", "for (;;) { if a { return 1; } }", "for (;;) { while a { } return 1; }");

        string[] others =
        [
            "", ";", "_ = i;", "g();", "discard;", "{ }", "if a { return 1; }", "if a { return 1; } else { }", "if a { } else { return 1; }", "if a { return 1; } else if a { return 2; }", "if a { return 1; } else if a { } else { return 2; }",
            "switch i { case 1 { return 1; } default { } }", "switch i { case 1 { } default { return 1; } }", "switch i { case 1 { break; } default { return 1; } }", "switch i { default { if a { break; } return 1; } }",
            "loop { break; }", "loop { break; return 1; }", "loop { if a { return 1; } else { break; } }", "loop { if a { return 1; } continuing { break if a; } }", "loop { continue; continuing { break if a; } } { }",
            "while a { return 1; }", "for (; a; ) { return 1; }", "for (;;) { break; }",
            // What a condition is does not matter, even if it is a constant.
            "if true { return 1; }", "while true { return 1; }", "for (; true; ) { return 1; }", "switch 1 { case 1 { return 1; } default { } }",
        ];
        foreach (string body in others)
            CheckProblems($"{header} {{ {body} «}}»", "'f' can end here without returning a value.");

        // Without a type for its result, a function can also end at its end.
        CheckBodies("fn f(a : bool)", "", "", "return;", "if a { return; }", "if true { return; } else { }", "while a { return; }");
    }

    private static void LoopsHaveAWayOut()
    {
        const string header = "fn f(a : bool, i : i32)";
        CheckBodies(header, "",
            "loop { break; }", "loop { return; }", "loop { if a { break; } }", "loop { if a { return; } }", "loop { { break; } }", "loop { continuing { break if a; } }", "loop { continue; continuing { break if false; } }", "loop { break; continue; }",
            "loop { if a { continue; } break; }", "loop { switch i { default { return; } } }", "loop { switch i { default { break; } } break; }", "loop { loop { return; } }", "loop { loop { break; } break; }", "loop { break; continuing { } }",
            "while a { }", "while true { }", "while a { continue; }", "for (; a; ) { }", "for (; false; ) { continue; }", "for (;;) { break; }", "for (;;) { if a { return; } }", "for (var j = 0; ; j++) { if j == i { break; } }");
        CheckBodies(header, EndlessLoop,
            "«loop { }»", "«loop { ; }»", "«loop { continue; }»", "«loop { _ = i; }»", "«loop { if a { continue; } }»", "«loop { if a { } else { } }»", "«loop { discard; }»", "«loop { continuing { } }»", "«loop { continue; continuing { _ = i; } }»",
            "«for (;;) { }»", "«for (var j = 0; ; j++) { }»", "«for (;;) { continue; }»", "@diagnostic(off, a.b) loop { break; } «@diagnostic(off, a.b) loop { }»",
            // This break ends something else.
            "«loop { switch i { default { break; } } }»", "«loop { loop { break; } }»", "«loop { while a { break; } }»", "«for (;;) { for (;;) { break; } }»", "«loop { _ = i; continuing { switch i { default { break; } } } }»",
            // And to this one, no way leads.
            "«loop { continue; break; }»", "«loop { { continue; } break; }»", "«loop { if a { continue; } else { continue; } return; }»",
            // A loop is wrong wherever it is, even if no way leads to it.
            "return; «loop { }»", "{ «loop { }» }", "if a { «loop { }» }", "if a { } else if a { «loop { }» }", "if a { } else { «loop { }» }", "switch i { case 1 { «loop { }» } default { «loop { }» } }", "while a { «loop { }» }", "for (; a; ) { «loop { }» }",
            "loop { break; continuing { «loop { }» } }");
    }

    private static void JumpsHaveTheirPlaces()
    {
        const string header = "fn f(a : bool, i : i32)";
        CheckBodies(header, "'break' can only be in a loop or in a 'switch'.",
            "«break»;", "{ «break»; }", "if a { «break»; }", "if a { } else if a { } else { «break»; }", "return; «break»;", "loop { break; } «break»;", "switch i { default { break; } } «break»;");
        CheckBodies(header, "'break' cannot leave the part behind 'continuing'. Only 'break if' at its end can do that.",
            "loop { break; continuing { «break»; } }", "loop { break; continuing { if a { «break»; } { «break»; } } }", "loop { break; continuing { loop { break; continuing { «break»; } } } }", "switch i { default { loop { break; continuing { «break»; } } } }",
            "loop { loop { break; continuing { «break»; } } break; }");
        CheckBodies(header, "'continue' can only be in a loop.",
            "«continue»;", "{ «continue»; }", "if a { «continue»; }", "switch i { default { «continue»; } }", "while a { } «continue»;", "return; «continue»;");
        CheckBodies(header, "'continue' leads to the part behind 'continuing'. So it cannot be in it.",
            "loop { break; continuing { «continue»; } }", "loop { break; continuing { if a { «continue»; } } }", "loop { break; continuing { switch i { default { «continue»; } } } }", "while a { loop { break; continuing { «continue»; } } }");
        CheckBodies(header, "'return' cannot be in the part behind 'continuing'.",
            "loop { break; continuing { «return»; } }", "loop { break; continuing { if a { «return»; } } }", "loop { break; continuing { while a { «return»; } } }", "loop { break; continuing { loop { «return»; } } }", "loop { break; continuing { switch i { default { «return»; } } } }",
            "loop { break; continuing { loop { break; continuing { «return»; } } } }");
        CheckProblems("fn f() -> i32 { loop { return 1; continuing { «return 2»; } } }", "'return' cannot be in the part behind 'continuing'.");

        // In each part of a loop, there can be another one in which everything is possible again.
        const string inner = "loop { break; } loop { if a { continue; } break; } while a { if a { break; } continue; } for (;;) { if a { continue; } break; } switch i { default { break; } }";
        CheckBodies(header, "", inner, $"{inner} return;", $"while a {{ {inner} continue; }}", $"loop {{ {inner} break; continuing {{ {inner} }} }}", $"loop {{ continuing {{ loop {{ {inner} break; continuing {{ {inner} }} }} break if a; }} }}",
            "while a { switch i { case 1 { continue; } default { break; } } return; }", "loop { switch i { case 1 { continue; } case 2 { return; } default { } } break; }");
    }

    private static void SwitchesAreComplete()
    {
        const string header = "const one = 1; fn f(i : i32, u : u32)";
        CheckBodies(header, "",
            "switch i { default { } }", "switch i { case default { } }", "switch i { case 1, default, 2 { } }", "switch i { case 1 { } default { } case 2, 3 { } }", "switch i { case -1, 1, one + one, 0x7fffffff, -0x80000000 { } default { } }", "switch u { case 1, 2u, 4294967295 { } default { } }",
            "switch i { case 1 { switch i { case 1 { } default { } } } default { switch i { case 1 { } default { } } } }");
        CheckBodies(header, "A 'switch' needs a 'default'.", "«switch i { case 1 { } }»", "«switch i { case 1, 2 { } case 3 { } }»", "switch i { default { «switch i { case 1 { } }» } }");
        CheckBodies(header, "There is another 'default' already.", "switch i { default { } «default» { } }", "switch i { default { } case 1, «default» { } }", "switch i { case default, «default», «default» { } }", "switch i { case 1, default { } «default»: { } }");
        CheckBodies(header, "There is another 'case' for 1 already.",
            "switch i { case 1, «1» { } default { } }", "switch i { case 1, 2 { } case 3, «1», «1» { } default { } }", "switch i { case 1, «1i» { } default { } }", "switch i { case one, «0x1» { } default { } }", "switch i { case 2 - 1, default, «one» { } }",
            "switch u { case 1, «1u» { } default { } }", "switch 1 { case 1, «1» { } default { } }", "switch 1 { case 1u, «1» { } default { } }");
        CheckBodies(header, "There is another 'case' for -2147483648 already.", "switch i { case -0x80000000, «i32(-2147483648)» { } default { } }");
        CheckBodies(header, "There is another 'case' for 4294967295 already.", "switch u { case 4294967295, «~0u» { } default { } }");

        // Of what is no number for this switch, nobody knows whether it is there twice.
        CheckBodies(header, "This has the type 'AbstractFloat', and it has to be 'i32'.", "switch i { case «1.0», «1.0» { } default { } }");
        CheckBodies(header, "This has the type 'u32', and it has to be 'i32'.", "switch i { case 1, «1u», «1u» { } default { } }");
        CheckBodies(header, "'u' is not known when the module is created, and that is necessary here.", "switch u { case «u», «u» { } default { } }");
    }

    private static void ResultsAreUsed()
    {
        const string header = "enable subgroups; struct S { a : i32 } alias A = vec2f; var<workgroup> w : atomic<u32>; var<workgroup> v : i32; var<private> p : vec4f; @group(0) @binding(0) var<storage, read_write> s : array<u32>; "
            + "@group(0) @binding(1) var t : texture_2d<f32>; @group(0) @binding(2) var o : texture_storage_2d<r32float, write>; @must_use fn used(a : i32) -> i32 { return a; } fn free() -> i32 { return 1; } fn none(a : i32) { } fn f(i : i32)";
        foreach (string call in new[] { "abs(i)", "max(i, 1)", "all(true)", "select(1, 2, i == 1)", "dot(vec2(i), vec2(1))", "arrayLength(&s)", "workgroupUniformLoad(&v)", "textureLoad(t, vec2(i), 0)", "textureDimensions(t)", "pack4xI8(vec4(i))", "dpdx(p)", "bitcast<u32>(i)", "subgroupAdd(i)", "frexp(1f)" })
        {
            string name = call[..call.IndexOfAny(['(', '<'])];
            CheckBodies(header, $"Something has to be done with the result of '{name}'.", $"«{call}»;", $"for («{call}»; i == 1; «{call}») {{ }}", $"_ = {call};", $"let a = {call}; var b = {call};");
        }

        CheckBodies(header, "Something has to be done with the result of 'used'. It is declared with '@must_use'.", "«used(1)»;", "if i == 1 { «used(used(1))»; }", "_ = used(1);", "none(used(1));", "if used(1) == 1 { }", "switch used(1) { default { } }");
        CheckBodies(header, "This only makes a value, and nothing is done with it.", "«i32(1)»;", "«vec2f()»;", "«vec2f(1)»;", "«vec2(i)»;", "«mat2x2f()»;", "«array(1, 2)»;", "«array<i32, 2>()»;", "«S(1)»;", "«A(1)»;", "«A()»;", "none(i32(1f)); _ = S(1);");

        // These do something else besides returning a result, or they return nothing.
        CheckBodies(header, "", "free();", "none(1);", "free(); free();", "atomicLoad(&w);", "atomicAdd(&w, 1);", "atomicStore(&w, 1);", "atomicExchange(&w, 1);", "atomicCompareExchangeWeak(&w, 1, 2);", "workgroupBarrier();", "storageBarrier();", "textureStore(o, vec2(i), vec4());", "for (free(); i == 1; free()) { }");

        // Only what has a result can have this attribute.
        CheckProblems("«@must_use» fn a() { }", "'a' returns nothing that could be used.");
        CheckProblems("@compute @workgroup_size(1) «@must_use» fn a() { } @must_use fn b() -> i32 { return 1; }", "'a' returns nothing that could be used.");
    }

    private static void EntryPointsAreNotCalled()
    {
        foreach ((string main, string call) in new[]
                 {
                     ("@compute @workgroup_size(1) fn main() { }", "«main»();"), ("@fragment fn main() { }", "«main»();"), ("@fragment fn main(@location(0) a : f32) { }", "if true { «main»(1); }"),
                     ("@fragment @must_use fn main() -> @location(0) f32 { return 1; }", "_ = «main»();"),
                     ("@vertex fn main() -> @builtin(position) vec4f { return vec4f(); }", "_ = «main»(); let a = 1 + «main»().x; «main»();"),
                 })
        {
            CheckProblems($"{main} fn f() {{ {call} }}", [.. Enumerable.Repeat("'main' is an entry point. So only a pipeline can call it.", call.Count(character => character == '«'))]);
            CheckProblems($"{Regex.Replace(main, @"@\w+(\(.*?\))? ", "")} fn f() {{ {call.Replace("«", "").Replace("»", "")} }}");
        }

        // Nothing else matters about such a call.
        CheckProblems("@fragment @must_use fn main() -> @location(0) i32 { return 1; } @fragment fn other() { } fn f() { «main»(1, 2); «main»(); let a : f32 = «main»(); _ = «other»(); _ = 1 + «other»(true); }",
            [.. new[] { "main", "main", "main", "other", "other" }.Select(name => $"'{name}' is an entry point. So only a pipeline can call it.")]);
    }

    private static void MistakesMakeOneProblem()
    {
        // Nobody knows where a statement with a mistake leads to. So nothing is wrong with what is around it, as far as anybody knows.
        string[] bodies =
        [
            "«loop { }»", "if a { «loop { }» }", "loop { «loop { }» }", "loop { «loop { }» break; }", "loop { if a { «loop { }» } }", "for (;;) { «for (;;) { }» }", "loop { continuing { «loop { }» } }", "switch i { default { «loop { }» } }", "«loop { }» _ = i;", "{ _ = i; «loop { }» } _ = i;",
            "«break»;", "if a { «continue»; }", "loop { «loop { continue; }» }", "loop { continuing { «break»; } }", "loop { continuing { if a { «continue»; } } }", "loop { continuing { «return 1»; } }", "loop { _ = i; continuing { «return 1»; } }", "loop { return 1; continuing { «break»; } }",
            "return 1; «loop { }»", "return 1; «break»;",
            // Each of these is a mistake of its own.
            "«loop { }» «loop { }»", "if a { «break»; } else { «continue»; }", "«loop { switch i { default { break; } } }» «break»;",
        ];
        foreach (string body in bodies)
        {
            var source = new MarkedSource($"fn f(a : bool, i : i32) -> i32 {{ {body} }}");
            (_, IReadOnlyList<Problem> problems) = FindProblems(source.Text);
            source.CheckProblems([.. problems.OrderBy(problem => problem.Start)], [.. problems.OrderBy(problem => problem.Start).Take(body.Count(character => character == '«')).Select(problem => problem.Message)]);
        }

        // What is wrong with a call is told, and nothing about its result.
        CheckProblems("fn f() { «abs(true, 1)»; «abs()»; «vec2f(true)»; «sampler()»; }", [.. FindProblems("fn f() { abs(true, 1); abs(); vec2f(true); sampler(); }").Problems.Select(problem => problem.Message)]);
    }

    /// <summary>Compares a function with the table of the specification, in which there are only simple statements, <c>if</c> with <c>else</c>, <c>switch</c> and <c>loop</c>.</summary>
    private static void TableFindsTheSame()
    {
        var random = new Random(20270101);
        var found = new Dictionary<string, int>();
        string end = "";
        for (int round = 0; round < 6000; round++)
        {
            bool hasResult = random.Next(2) == 0;
            end = hasResult ? "return i; " : "return; ";
            string source = $"fn f(a : bool, i : i32){(hasResult ? " -> i32" : "")} {{ {WriteStatements(4, false, false)}{(random.Next(3) > 0 ? end : "")}}}";
            (Module module, IReadOnlyList<Problem> problems) = FindProblems(source);
            var function = (FunctionDeclaration)module.Declarations[0];
            var table = new BehaviorTable(function.Body);
            Behavior? body = table.Find(function.Body);
            if (hasResult && body is not null && body != Behavior.Return)
                table.Problems.Add((function.Body.End - 1, "'f'"));
            Check.True(hasResult || body is null || (body & ~(Behavior.Next | Behavior.Return)) == 0, $"Nothing is left that jumps out of \"{source}\".");

            Check.Equal(string.Join("\n", table.Problems.Distinct().Order()), string.Join("\n", problems.Select(problem => (problem.Start, problem.Message.Split(' ')[0])).Order()), $"What is wrong with \"{source}\"");
            foreach (Statement statement in WgslParserTests.FindParts(function).OfType<Statement>())
                Check.Equal(table.Find(statement), statement.Behavior, $"Where \"{source[statement.Start..statement.End]}\" leads to in \"{source}\"");
            foreach (string kind in problems.Select(problem => problem.Message.Split(' ')[0]).DefaultIfEmpty($"right, {body}").Distinct())
                found[kind] = found.GetValueOrDefault(kind) + 1;
        }

        foreach (string kind in new[] { "'break'", "'continue'", "'return'", "This", "'f'", "right, Next", "right, Return", "right, Next, Return" })
            Check.True(found.GetValueOrDefault(kind) >= 50, $"There is enough of each kind: {string.Join("; ", found.Select(pair => $"{pair.Key} {pair.Value}"))}");

        string WriteStatements(int depth, bool isLoop, bool isEnd) => string.Concat(Enumerable.Range(0, random.Next(4)).Select(_ => WriteStatement(depth - 1, isLoop, isEnd)));

        string WriteBlock(int depth, bool isLoop, bool isEnd) => $"{{ {WriteStatements(depth, isLoop, isEnd)}}} ";

        // Without some care, nearly all functions would be wrong.
        string WriteStatement(int depth, bool isLoop, bool isEnd) => random.Next(depth > 0 ? 16 : 7) switch
        {
            0 or 1 or 2 => "_ = i; ",
            3 => isLoop || random.Next(12) == 0 ? "break; " : "; ",
            4 => isLoop || random.Next(12) == 0 ? "continue; " : "; ",
            5 or 6 => !isEnd || random.Next(8) == 0 ? end : "; ",
            7 => WriteBlock(depth, isLoop, isEnd),
            8 or 9 => $"if a {WriteBlock(depth, isLoop, isEnd)}{(random.Next(2) == 0 ? $"else if a {WriteBlock(depth, isLoop, isEnd)}" : "")}{(random.Next(3) > 0 ? $"else {WriteBlock(depth, isLoop, isEnd)}" : "")}",
            10 or 11 => $"switch i {{ case 1 {WriteBlock(depth, isLoop, isEnd)}{(random.Next(2) == 0 ? $"case 2 {WriteBlock(depth, isLoop, isEnd)}" : "")}default {WriteBlock(depth, isLoop, isEnd)}}} ",
            12 or 13 => $"loop {{ {WriteStatements(depth, true, isEnd)}{(random.Next(2) == 0 ? $"continuing {{ {WriteStatements(depth, false, true)}{(random.Next(2) == 0 ? "break if a; " : "")}}} " : "")}}} ",
            14 => $"while a {WriteBlock(depth, true, isEnd)}",
            _ => $"for ({(random.Next(2) == 0 ? "var j = 0" : "")}; {(random.Next(2) == 0 ? "a" : "")}; {(random.Next(2) == 0 ? "_ = i" : "")}) {WriteBlock(depth, true, isEnd)}",
        };
    }

    private static void LongModulesAreChecked()
    {
        const int count = 50_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = Stopwatch.StartNew();
        (string Source, int Problems)[] sources =
        [
            ($"fn f() -> i32 {{ {Write(count, i => "if true { return 1; }")} return 1; }}", 0), ($"fn f() -> i32 {{ {Write(count, i => "loop { }")} return 1; }}", ProblemList.Most), (Write(count, i => $"fn f{i}() -> i32 {{ }}"), ProblemList.Most),
            ($"fn f(a : i32) -> i32 {{ if a == 0 {{ return 0; }} {Write(count, i => $"else if a == {i} {{ return 1; }}")} else {{ return 2; }} }}", 0), ($"fn f(a : i32) -> i32 {{ switch a {{ {Write(count, i => $"case {i} {{ return 1; }}")} default {{ return 1; }} }} }}", 0),
            ($"fn f(a : i32) {{ switch a {{ {Write(count, i => $"case 1, default {{ }}")} }} }}", ProblemList.Most), (Write(count, i => $"@must_use fn a{i}() {{ }}"), ProblemList.Most),
            ($"{Write(count, i => $"@diagnostic(off, a.b{i}) ")} fn g() {{ }} fn f() {{ {Write(count, _ => "g();")} }}", 0),
        ];
        foreach ((string source, int problems) in sources)
            Check.Equal(problems, FindProblems(source).Problems.Count, $"How many problems there are with \"{source[..60]}…\"");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");

        // As deep as a module can be. A thread with a small stack is enough.
        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                CheckProblems($"fn f(a : bool) -> i32 {{ {Repeat("if a { ", 126)} «loop {{ }}» {Repeat("} ", 126)} }}", EndlessLoop);
                CheckProblems($"fn f(a : bool) -> i32 {{ {Repeat("loop { break; continuing { ", 63)} {Repeat("} } ", 63)} «}}»", "'f' can end here without returning a value.");
                CheckProblems($"fn f(a : i32) -> i32 {{ {Repeat("switch a { default { for (;;) { ", 63)} return 1; {Repeat("} } } ", 63)} }}");
            }
            catch (Exception caught)
            {
                exception = caught;
            }
        }, maxStackSize: 512 << 10);
        thread.Start();
        thread.Join();
        Check.Equal(null, exception, "What went wrong with the deepest function");
    }

    /// <summary>
    /// The specification's rules for where a statement leads to, as they are written there. It has none for <c>while</c>, <c>for</c> and <c>else if</c>, but tells how to replace these.
    /// </summary>
    private sealed class BehaviorTable
    {
        private readonly HashSet<Statement> _misplaced = [];

        public BehaviorTable(Statement body) => CheckPlaces(body, []);

        /// <summary>Where the problems are, and the first word of what they say.</summary>
        public List<(int Start, string Word)> Problems { get; } = [];

        /// <summary>Looks at what is around each statement that jumps, from the inside to the outside.</summary>
        private void CheckPlaces(object part, string[] around)
        {
            switch (part)
            {
                case BreakStatement jump when around.FirstOrDefault(name => name is "round" or "switch" or "continuing") is null or "continuing":
                    _misplaced.Add(jump);
                    Problems.Add((jump.Start, "'break'"));
                    break;
                case ContinueStatement jump when around.FirstOrDefault(name => name is "round" or "continuing") is null or "continuing":
                    _misplaced.Add(jump);
                    Problems.Add((jump.Start, "'continue'"));
                    break;
                case ReturnStatement jump when around.Contains("continuing"):
                    _misplaced.Add(jump);
                    Problems.Add((jump.Start, "'return'"));
                    break;
                case BlockStatement block:
                    Go(around, block.Statements);
                    break;
                case IfStatement condition:
                    Go(around, [.. condition.Clauses.Select(clause => clause.Body).Append(condition.Otherwise)]);
                    break;
                case SwitchStatement choice:
                    Go(["switch", .. around], [.. choice.Clauses.Select(clause => clause.Body)]);
                    break;
                case LoopStatement loop:
                    Go(["round", .. around], loop.Body);
                    Go(["continuing", .. around], loop.Continuing?.Body);
                    break;
                case WhileStatement loop:
                    Go(["round", .. around], loop.Body);
                    break;
                case ForStatement loop:
                    Go(["round", .. around], loop.Body);
                    break;
            }
        }

        private void Go(string[] around, params Statement?[] parts)
        {
            foreach (Statement part in parts.OfType<Statement>())
                CheckPlaces(part, around);
        }

        /// <returns>The behavior, or null if the table has no line for it.</returns>
        public Behavior? Find(Statement statement) => _misplaced.Contains(statement) ? null : statement switch
        {
            ReturnStatement => Behavior.Return,
            BreakStatement => Behavior.Break,
            ContinueStatement => Behavior.Continue,
            BlockStatement block => FindSequence(block.Statements),
            IfStatement { Clauses: [var first, .. var others] } condition => Find(first.Body) | (others.Length > 0 ? Find(new IfStatement([], others, condition.Otherwise, 0, 0)) : Find(condition.Otherwise ?? MakeBlock())),
            SwitchStatement choice => FindSwitch([.. choice.Clauses.Select(clause => Find(clause.Body))]),
            LoopStatement loop => FindLoop(statement.Start, loop.Body, MakeBlock([.. loop.Continuing?.Body.Statements ?? [], .. loop.Continuing?.BreakCondition is null ? Array.Empty<Statement>() : [MakeBreakIf()]])),
            WhileStatement loop => FindLoop(statement.Start, MakeBlock(MakeBreakIf(), loop.Body), MakeBlock()),
            ForStatement loop => FindLoop(statement.Start, loop.Condition is null ? loop.Body : MakeBlock(MakeBreakIf(), loop.Body), loop.Update is null ? MakeBlock() : MakeBlock(loop.Update)),
            _ => Behavior.Next,
        };

        private static BlockStatement MakeBlock(params Statement[] statements) => new([], statements, 0, 0);

        private static IfStatement MakeBreakIf() => new([], [new IfClause(null!, MakeBlock(new BreakStatement(0, 0)))], null, 0, 0);

        private Behavior? FindSequence(Statement[] statements)
        {
            if (statements is not [var first, .. var others])
                return Behavior.Next;
            (Behavior? one, Behavior? two) = (Find(first), FindSequence(others));
            return one is null ? null : one.Value.HasFlag(Behavior.Next) ? (one & ~Behavior.Next) | two : one;
        }

        private static Behavior? FindSwitch(Behavior?[] parts)
        {
            Behavior? all = parts.Aggregate((one, two) => one | two);
            return all is { } known && known.HasFlag(Behavior.Break) ? (known | Behavior.Next) & ~Behavior.Break : all;
        }

        private Behavior? FindLoop(int start, Statement body, Statement continuing)
        {
            (Behavior? one, Behavior? two) = (Find(body), Find(continuing));
            if (one is null || two is null)
                return null;
            if (one == Behavior.Return)
                return Behavior.Return;
            Behavior all = one.Value | two.Value;
            Behavior result = all.HasFlag(Behavior.Break) ? (all | Behavior.Next) & ~(Behavior.Break | Behavior.Continue) : all & ~(Behavior.Continue | Behavior.Next);
            if (result != Behavior.None)
                return result;
            Problems.Add((start, "This"));
            return null;
        }
    }
}
