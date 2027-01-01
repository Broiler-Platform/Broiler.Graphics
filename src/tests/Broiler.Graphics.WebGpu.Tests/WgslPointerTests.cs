using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Two ways to the same memory, of which a function can have only one if it writes there.</summary>
internal static class WgslPointerTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the specification's example for pointers is right and wrong where its comments say", ExampleIsChecked));
        tests.Add(("a function reads, writes or leaves alone what is behind a pointer", UsesAreKnown));
        tests.Add(("each built-in function that takes a pointer does what its name says", BuiltInFunctionsUsePointers));
        tests.Add(("a pointer leads to the variable that it comes from, however it is written", PointersLeadToVariables));
        tests.Add(("a function that gets a pointer to a variable does not use this by its name, if one of both writes", NamesAndPointersDoNotMix));
        tests.Add(("what a function does with a pointer, it also does if it gives it to another one", CallsPassPointersOn));
        tests.Add(("a call with two pointers to the same memory has one problem", CallsHaveOneProblem));
        tests.Add(("in any module, the sets of the specification find the same calls", SetsFindTheSame));
        tests.Add(("the time for pointers grows with the length of a module, and not faster", LongModulesAreChecked));
    }

    /// <summary>What is wrong with a call that gives a function two pointers to the same memory.</summary>
    private static string Two(string first, string second, string variable, string function = "g")
        => $"Here, '{first}' and '{second}' lead to the same memory, which is that of '{variable}'. '{function}' uses both, and writes to one of them.";

    /// <summary>What is wrong with a call that gives a function a pointer to a variable that it uses by its name.</summary>
    private static string Name(string pointer, string variable, string function = "g")
        => $"Here, '{pointer}' leads to '{variable}'. '{function}' also uses '{variable}' itself, and one of the two writes to it.";

    /// <summary>The same if not the function uses the name, but something that it calls.</summary>
    private static string Inner(string pointer, string variable, string function = "g")
        => $"Here, '{pointer}' leads to '{variable}'. Something that '{function}' calls also uses '{variable}' itself, and one of the two writes to it.";

    private static bool IsWrong(string source) => WgslFlowTests.FindProblems(source).Problems.Count > 0;

    private static void ExampleIsChecked()
        => WgslFlowTests.CheckProblems(
            """
            var<private> x : i32 = 0;
            fn f1(p1 : ptr<function, i32>, p2 : ptr<function, i32>) { *p1 = *p2; }
            fn f2(p1 : ptr<function, i32>, p2 : ptr<function, i32>) { f1(p1, p2); }
            fn f3() { var a : i32 = 0; f2(&a, «&a»); }
            fn f4(p1 : ptr<function, i32>, p2 : ptr<function, i32>) -> i32 { return *p1 + *p2; }
            fn f5() { var a : i32 = 0; let b = f4(&a, &a); }
            fn f6(p : ptr<private, i32>) { x = *p; }
            fn f7(p : ptr<private, i32>) -> i32 { return x + *p; }
            fn f8() { f6(«&x»); let b = f7(&x); }
            """, Two("p1", "p2", "a", "f2"), Name("p", "x", "f6"));

    /// <summary>Statements with a pointer p, and what they do with the memory there.</summary>
    private static void UsesAreKnown()
    {
        (string Type, Access Access, string[] Uses)[] samples =
        [
            ("i32", Access.None,
            [
                "", "_ = p;", "let q = p;", "let q = &*p;", "let q = &(*p);", "let q = &*&*p;", "nothing(p);", "if false { let q = p; }", "{ let p = 1; _ = p; }", "{ var p = 1; p = 2; _ = p; }",
            ]),
            ("i32", Access.Read,
            [
                "_ = *p;", "let v = *p;", "var v = *p;", "var v : i32 = *p;", "_ = *p + 1;", "_ = 1 + *p;", "_ = -*p;", "_ = ~*p;", "_ = i == 1 && *p == 1;", "_ = (*p);", "_ = *(p);", "_ = f32(*p);", "_ = vec2(*p, 1);", "_ = abs(*p);", "_ = bitcast<f32>(*p);", "_ = a[*p];", "a[*p] = 1;", "a[*p] += 1;", "a[a[*p]]++;",
                "a[0] = *p;", "a[0] += *p;", "take(*p);", "_ = take(1 + *p);", "reading(p);", "_ = *&*p;", "let q = p; _ = *q;", "let q = &*p; let r = q; _ = *r;", "switch *p { default { } }", "if *p == 1 { }", "if i == 0 { } else if *p == 1 { }", "if i == 0 { _ = *p; }", "if i == 0 { } else { _ = *p; }", "while *p == 1 { }", "while i == 1 { _ = *p; }",
                "for (var j = *p; i == 1; ) { }", "for (; *p == 1; ) { }", "for (; i == 1; _ = *p) { }", "for (; i == 1; ) { _ = *p; }", "loop { _ = *p; break; }", "loop { break; continuing { _ = *p; } }", "loop { continuing { break if *p == 1; } }", "switch i { default { _ = *p; } }", "switch i { case 1 { _ = *p; } default { } }",
                "return *p;", "return 1; _ = *p;", "if false { _ = *p; }", "_ = false && *p == 1;", "{ { _ = *p; } }", "loop { let q = p; if i == 1 { break; } continuing { break if *q == 1; } }",
            ]),
            ("i32", Access.Write,
            [
                "*p = 1;", "(*p) = 1;", "*(p) = 1;", "*p += 1;", "*p <<= 1;", "(*p)++;", "(*p)--;", "*&*p = 1;", "let q = p; *q = 1;", "writing(p);", "*p = *p + 1;", "_ = *p; *p = 1;", "*p = 1; _ = *p;", "if false { *p = 1; }", "return 1; *p = 1;",
                "for (*p = 1; i == 1; ) { }", "for (; i == 1; *p += 1) { }", "loop { break; continuing { *p = 1; } }", "while i == 1 { *p = 1; }", "switch i { default { *p = 1; } }", "if i == 1 { } else if i == 2 { } else { *p = 1; }",
            ]),
            ("vec4i", Access.None, ["let q = &*p;", "let q = p; _ = q;"]),
            ("vec4i", Access.Read, ["_ = *p;", "_ = (*p).x;", "_ = (*p).xy;", "_ = p.x;", "_ = p.xy;", "_ = p.wzyx.x;", "_ = p[0];", "_ = (*p)[i];", "_ = p[i] + 1;", "_ = dot(*p, vec4i());", "var v = p.xy;"]),
            ("vec4i", Access.Write, ["*p = vec4i();", "(*p).x = 1;", "p.x = 1;", "p.xy = vec2i();", "p.xy += vec2i();", "(*p).yx = vec2i();", "p[0] = 1;", "(*p)[i] = 1;", "p.w++;", "p.zyx.xy = vec2i();"]),
            ("array<i32, 4>", Access.None, ["let q = &p[0];", "let q = &(*p)[i];", "nothing(&p[1]);"]),
            ("array<i32, 4>", Access.Read, ["_ = *p;", "_ = p[0];", "_ = (*p)[i];", "let q = &p[1]; _ = *q;", "reading(&p[1]);", "let q = &p[p[0]];", "nothing(&p[p[0]]);"]),
            ("array<i32, 4>", Access.Write, ["p[0] = 1;", "(*p)[i] = 1;", "p[p[0]] = 1;", "let q = &p[1]; *q = 1;", "writing(&(*p)[1]);", "*p = array(1, 2, 3, 4);"]),
            ("S", Access.None, ["let q = &p.a;", "let q = &(*p).b[1];", "nothing(&p.a);"]),
            ("S", Access.Read, ["_ = *p;", "_ = p.a;", "_ = (*p).b[i];", "let q = &p.b; _ = q[1];", "_ = p.c.xy;"]),
            ("S", Access.Write, ["*p = S();", "p.a = 1;", "(*p).b[i] = 1;", "let q = &p.b; q[1] = 1;", "p.c.xy = vec2i();", "p.c.x++;"]),
        ];
        foreach ((string type, Access access, string[] uses) in samples)
        {
            foreach (string use in uses)
            {
                // Two pointers to the same memory are wrong if both are used, and one of them for writing.
                CheckUse(type, use, access, "", false);
                CheckUse(type, use, access, "_ = *o;", access == Access.Write);
                CheckUse(type, use, access, $"*o = {type}();", access != Access.None);
            }
        }

        static void CheckUse(string type, string use, Access access, string other, bool isWrong)
        {
            const string header = "struct S { a : i32, b : array<i32, 2>, c : vec4i } fn nothing(p : ptr<private, i32>) { } fn reading(p : ptr<private, i32>) { _ = *p; } fn writing(p : ptr<private, i32>) { *p = 1; } fn take(a : i32) -> i32 { return a; }";
            foreach ((string parameters, string statements) in new[] { ("p : P, o : P", $"{{ {other} }} {use}"), ("o : P, p : P", $"{{ {other} }} {use}") })
            {
                string source = $"{header} alias P = ptr<private, {type}>; var<private> x : {type}; var<private> y : {type}; fn g(i : i32, {parameters}) -> i32 {{ var a : array<i32, 8>; {statements} return 1; }} ";
                Check.Equal(isWrong, IsWrong($"{source} fn f() {{ g(1, &x, &x); }}"), $"Whether a function cannot get two pointers to the same {type} with \"{use}\", which is {access}, and \"{other}\"");
                Check.Equal(false, IsWrong($"{source} fn f() {{ g(1, &x, &y); }}"), $"Whether a function cannot get two pointers with \"{use}\" and \"{other}\"");
            }
        }
    }

    private static void BuiltInFunctionsUsePointers()
    {
        // For each function that takes a pointer: a call of it, and what it does with the memory there.
        (string Name, string Space, string Type, string Call, Access Access)[] samples =
        [
            ("arrayLength", "storage, read_write", "array<u32>", "_ = arrayLength(p)", Access.None),
            ("atomicLoad", "workgroup", "atomic<i32>", "_ = atomicLoad(p)", Access.Read),
            ("atomicStore", "workgroup", "atomic<i32>", "atomicStore(p, 1)", Access.Write),
            ("atomicAdd", "storage, read_write", "atomic<i32>", "atomicAdd(p, 1)", Access.Write),
            ("atomicSub", "workgroup", "atomic<i32>", "atomicSub(p, 1)", Access.Write),
            ("atomicMax", "workgroup", "atomic<i32>", "atomicMax(p, 1)", Access.Write),
            ("atomicMin", "workgroup", "atomic<i32>", "atomicMin(p, 1)", Access.Write),
            ("atomicAnd", "workgroup", "atomic<i32>", "atomicAnd(p, 1)", Access.Write),
            ("atomicOr", "workgroup", "atomic<i32>", "atomicOr(p, 1)", Access.Write),
            ("atomicXor", "workgroup", "atomic<i32>", "atomicXor(p, 1)", Access.Write),
            ("atomicExchange", "workgroup", "atomic<i32>", "atomicExchange(p, 1)", Access.Write),
            ("atomicCompareExchangeWeak", "workgroup", "atomic<i32>", "atomicCompareExchangeWeak(p, 1, 2)", Access.Write),
            ("atomicStoreMax", "storage, read_write", "atomic<vec2u>", "atomicStoreMax(p, vec2u())", Access.Write),
            ("atomicStoreMin", "storage, read_write", "atomic<vec2u>", "atomicStoreMin(p, vec2u())", Access.Write),
            ("workgroupUniformLoad", "workgroup", "i32", "_ = workgroupUniformLoad(p)", Access.Read),
            ("bufferLength", "workgroup", "buffer<16>", "_ = bufferLength(p)", Access.None),
            ("bufferView", "workgroup", "buffer<16>", "let q = bufferView<u32>(p, 0)", Access.None),
            ("bufferArrayView", "storage, read_write", "buffer", "let q = bufferArrayView<array<u32>>(p, 0, 16)", Access.None),
        ];
        IEnumerable<string> all = FunctionModel.All.Where(function => function.Signatures.Any(signature => signature.Text.Contains("ptr<"))).Select(function => function.Name);
        Check.Equal(string.Join(" ", all.Order()), string.Join(" ", samples.Select(sample => sample.Name).Order()), "The functions that take a pointer");

        foreach ((string name, string space, string type, string call, Access access) in samples)
        {
            string[] parts = space.Split(", ");
            (string read, string write) = type switch
            {
                "atomic<i32>" => ("_ = atomicLoad(o);", "atomicStore(o, 1);"),
                "atomic<vec2u>" => ("", "atomicStoreMin(o, vec2u());"),
                "i32" => ("_ = *o;", "*o = 1;"),
                "array<u32>" => ("_ = o[0];", "o[0] = 1;"),
                _ => ("_ = *bufferView<u32>(o, 0);", "*bufferView<u32>(o, 0) = 1;"),
            };
            foreach ((string other, bool isWrong) in new[] { ("", false), (read, access == Access.Write && read != ""), (write, access != Access.None) })
            {
                string source = $"enable atomic_vec2u_min_max; alias P = ptr<{parts[0]}, {type}{(parts.Length > 1 ? $", {parts[1]}" : "")}>; {(parts[0] == "storage" ? "@group(0) @binding(0) " : "")}var<{space}> x : {type}; fn g(p : P, o : P) {{ {call}; {other} }} fn f() {{ g(&x, &x); }}";
                Check.Equal(isWrong, IsWrong(source), $"Whether a function cannot get two pointers to the same memory with \"{call}\" and \"{other}\"");
            }

            // No other argument is a pointer.
            foreach (Signature signature in BuiltInFunctions.Find(name))
                Check.True(signature.Text.Split("ptr<").Length == 2 && signature.Text.IndexOf("ptr<", StringComparison.Ordinal) < signature.Text.IndexOf(',', signature.Text.IndexOf('(')) || signature.Text.Contains("-> ptr<"), $"Only the first argument is a pointer in {signature.Text}.");
        }
    }

    private static void PointersLeadToVariables()
    {
        const string header = "struct S { a : i32, b : i32, c : array<i32, 2>, d : array<T, 2> } struct T { a : i32 } fn g(a : ptr<function, i32>, b : ptr<function, i32>) { *a = *b; } fn h(a : ptr<workgroup, u32>, b : ptr<workgroup, u32>) { *a = *b; } var<workgroup> v : buffer<64>; var<workgroup> w : buffer<64>;";
        (string Declarations, string First, string Second, string? Variable)[] samples =
        [
            ("var x : i32;", "&x", "&x", "x"), ("var x : i32;", "&(x)", "&(*(&(x)))", "x"), ("var x : i32;", "&*&x", "&x", "x"), ("var x : i32; var y : i32;", "&x", "&y", null),
            // Which part it is does not matter. An index can have any value, and the specification makes no difference between an index and a name.
            ("var x : array<i32, 2>;", "&x[0]", "&x[0]", "x"), ("var x : array<i32, 2>;", "&x[0]", "&x[1]", "x"), ("var x : array<i32, 2>; var y : array<i32, 2>;", "&x[0]", "&y[0]", null), ("var x : S;", "&x.a", "&x.b", "x"), ("var x : S;", "&x.c[0]", "&x.d[1].a", "x"),
            ("var x : S; var i = 0;", "&x.c[i]", "&x.a", "x"), ("var x : array<i32, 2>; var i = 0;", "&x[i]", "&i", null),
            // Constants stand for what they are made of.
            ("var x : i32; let p = &x;", "p", "p", "x"), ("var x : i32; let p = &x;", "p", "&x", "x"), ("var x : i32; let p = &x; let q = p; let r = &*q;", "r", "p", "x"), ("var x : S; let p = &x; let q = &p.c;", "&q[0]", "&p.a", "x"), ("var x : S; let p = &(x.d); let q = &(*p)[1];", "&q.a", "&(*(&(x))).b", "x"),
            ("var x : i32; var y : i32; let p = &x; let q = &y;", "p", "q", null), ("var x : i32; let p : ptr<function, i32> = &x;", "p", "&x", "x"),
        ];
        foreach ((string declarations, string first, string second, string? variable) in samples)
        {
            WgslFlowTests.CheckProblems($"{header} fn f() {{ {declarations} g({first}, {(variable is null ? second : $"«{second}»")}); }}", variable is null ? [] : [Two("a", "b", variable)]);
            WgslFlowTests.CheckProblems($"{header} fn f() {{ {declarations} g({second}, {(variable is null ? first : $"«{first}»")}); }}", variable is null ? [] : [Two("a", "b", variable)]);
        }

        // What is in parentheses is what the problem is about.
        WgslFlowTests.CheckProblems($"{header} fn f() {{ var x : i32; g((&x), ((«&(x)»))); }}", Two("a", "b", "x"));

        // The same name can stand for different variables, and a pointer stays with the first one.
        WgslFlowTests.CheckProblems($"{header} fn f() {{ var x : i32; let p = &x; {{ var x : i32; g(p, &x); g(&x, p); g(p, «p»); g(&x, «&x»); }} }}", Two("a", "b", "x"), Two("a", "b", "x"));

        // A pointer that a function gets itself comes from somewhere that it does not know.
        WgslFlowTests.CheckProblems($"{header} fn f(p : ptr<function, i32>, q : ptr<function, i32>) {{ g(p, q); g(p, «p»); let r = q; g(r, p); g(r, «q»); }}", Two("a", "b", "p"), Two("a", "b", "q"));
        WgslFlowTests.CheckProblems($"{header} fn f(p : ptr<function, S>) {{ g(&p.a, «&(*p).c[1]»); }}", Two("a", "b", "p"));

        // Views of the same buffer lead to the same memory, whatever they show of it.
        WgslFlowTests.CheckProblems($"{header} fn f() {{ h(bufferView<u32>(&v, 0), «bufferView<u32>(&v, 4)»); h(bufferView<u32>(&v, 0), bufferView<u32>(&w, 0)); let p = bufferView<u32>(&v, 8); h(p, «bufferView<u32>(&v, 0)»); h(&bufferView<array<u32, 2>>(&v, 8)[1], «p»); }}",
            Two("a", "b", "v", "h"), Two("a", "b", "v", "h"), Two("a", "b", "v", "h"));
        WgslFlowTests.CheckProblems($"{header} fn k(p : ptr<workgroup, buffer<64>>, q : ptr<workgroup, buffer<64>>) {{ *bufferView<u32>(p, 0) = *bufferView<u32>(q, 4); }} fn f() {{ k(&v, «&v»); k(&v, &w); }}", Two("p", "q", "v", "k"));
    }

    private static void NamesAndPointersDoNotMix()
    {
        (string Space, string Pointer, string Binding)[] spaces =
            [("private", "private, array<i32, 4>", ""), ("workgroup", "workgroup, array<i32, 4>", ""), ("storage, read_write", "storage, array<i32, 4>, read_write", "@group(0) @binding(0) ")];
        foreach ((string space, string pointer, string binding) in spaces)
        {
            string header = $"{binding}var<{space}> x : array<i32, 4>; {binding.Replace("g(0)", "g(1)")}var<{space}> y : array<i32, 4>; fn h() {{ x[0] = 1; }} fn k() -> i32 {{ return x[0]; }} fn n() {{ let q = &x; }} fn g(p : ptr<{pointer}>)";
            foreach ((string body, string? message) in new[]
                     {
                         ("", null), ("_ = p[0];", null), ("p[0] = 1;", null), ("x[0] = 1;", null), ("_ = x[0];", null), ("_ = p[0]; _ = x[0];", null), ("p[0] = y[0];", null), ("y[0] = p[0];", null), ("p[0] = 1; let q = &x; n();", null),
                         ("p[0] = x[0];", Name("p", "x")), ("x[0] = p[0];", Name("p", "x")), ("p[0] = 1; x[0] = 1;", Name("p", "x")), ("p[0]++; x[0]++;", Name("p", "x")), ("if false { x[0] = 1; } return; _ = p[0];", Name("p", "x")), ("let q = &x; p[0] = q[0];", Name("p", "x")),
                         ("_ = p[0]; _ = k();", null), ("h();", null), ("p[0] = k();", Inner("p", "x")), ("_ = p[0]; h();", Inner("p", "x")), ("h(); p[0] = 1;", Inner("p", "x")), ("p[0] = k(); _ = x[0];", Name("p", "x")), ("p[0] = 1; _ = k() + k(); n(); h();", Inner("p", "x")),
                     })
            {
                WgslFlowTests.CheckProblems($"{header} {{ {body} }} fn f() {{ g({(message is null ? "&x" : "«&x»")}); g(&y); }}".Replace(message is not null || !body.Contains("y[0]") ? "%" : "g(&y);", ""), message is null ? [] : [message]);
            }
        }

        // Memory that cannot be changed has no such problem.
        WgslFlowTests.CheckProblems("@group(0) @binding(0) var<uniform> x : vec4i; @group(0) @binding(1) var<storage> y : vec4i; fn g(p : ptr<uniform, vec4i>, q : ptr<storage, vec4i>, r : ptr<storage, vec4i>) { _ = *p + *q + *r + x + y; } fn f() { g(&x, &y, &y); }");

        // It is the variable that counts, and not the name. This one belongs to the function.
        WgslFlowTests.CheckProblems("var<private> x : i32; fn g(p : ptr<private, i32>) { var x = *p; x = 2; } fn f() { g(&x); }");
        WgslFlowTests.CheckProblems("var<private> x : i32; fn g(p : ptr<function, i32>) { *p = x; } fn f() { var x = 1; g(&x); }");

        // A call in an argument is over before the function begins.
        WgslFlowTests.CheckProblems("var<private> x : i32; fn h() -> i32 { x = 2; return x; } fn g(p : ptr<private, i32>, i : i32) { *p = i; } fn f() { g(&x, h()); g(&x, x); }");

        // With more variables than fit into one number, each one is still looked at, and not taken for the one 64 places before. The first function uses them in their order.
        int[] wrong = [0, 1, 62, 63, 65, 127, 128, 191, 192, 199];
        string variables = $"fn all() {{ {string.Concat(Enumerable.Range(0, 200).Select(i => $"_ = x{i}; "))}}} " + string.Concat(Enumerable.Range(0, 200).Select(i => $"var<private> x{i} : i32; fn h{i}() -> i32 {{ return x{(wrong.Contains(i) ? i : (i + 136) % 200)}; }} fn g{i}(p : ptr<private, i32>) {{ *p = h{i}(); }} "));
        WgslFlowTests.CheckProblems($"{variables} fn f() {{ {string.Concat(Enumerable.Range(0, 200).Select(i => wrong.Contains(i) ? $"g{i}(«&x{i}»); " : $"g{i}(&x{i}); "))} }}", [.. wrong.Select(i => Inner("p", $"x{i}", $"g{i}"))]);
    }

    private static void CallsPassPointersOn()
    {
        const string functions = "alias P = ptr<private, i32>; var<private> x : i32; fn nothing(p : P) { } fn reading(p : P) { _ = *p; } fn writing(p : P) { *p = 1; } fn swapping(p : P, q : P) { *q = *p; } "
            + "fn farNothing(p : P) { nothing(p); } fn farReading(p : P) { let q = p; reading(q); nothing(q); } fn farWriting(p : P) { { writing(&*p); } } fn furtherWriting(p : P) { farReading(p); farWriting(p); reading(p); } fn farSwapping(p : P, q : P) { swapping(q, p); } ";
        foreach ((string body, string? message) in new[]
                 {
                     ("farNothing(p); writing(q);", null), ("farReading(p); reading(q);", null), ("farReading(p); farWriting(q);", Two("p", "q", "x")), ("furtherWriting(p); farNothing(q);", null), ("furtherWriting(p); reading(q);", Two("p", "q", "x")), ("farSwapping(p, q);", Two("p", "q", "x")),
                 })
        {
            WgslFlowTests.CheckProblems($"{functions} fn g(p : P, q : P) {{ {body} }} fn f() {{ g(&x, {(message is null ? "&x" : "«&x»")}); }}", message is null ? [] : [message]);
        }

        // If a function gives another one a pointer to a variable, it uses that as if by its name.
        WgslFlowTests.CheckProblems($"{functions} fn g(p : P) {{ _ = *p; farWriting(&x); }} fn f() {{ g(«&x»); }}", Name("p", "x"));
        WgslFlowTests.CheckProblems($"{functions} fn g(p : P) {{ *p = 1; farReading(&x); }} fn f() {{ g(«&x»); }}", Name("p", "x"));
        WgslFlowTests.CheckProblems($"{functions} fn g(p : P) {{ *p = 1; farNothing(&x); }} fn f() {{ g(&x); }}");
        WgslFlowTests.CheckProblems($"{functions} fn g(p : P) {{ _ = *p; farReading(&x); }} fn f() {{ g(&x); }}");
        WgslFlowTests.CheckProblems($"{functions} fn h() {{ farWriting(&x); }} fn g(p : P) {{ _ = *p; h(); }} fn f() {{ g(«&x»); }}", Inner("p", "x"));

        // It does not matter in which order the functions are written.
        WgslFlowTests.CheckProblems("fn f() { var x = 1; g(&x, «&x»); } fn g(a : ptr<function, i32>, b : ptr<function, i32>) { h(a); _ = *b; } fn h(a : ptr<function, i32>) { *a = 1; }", Two("a", "b", "x"));
    }

    private static void CallsHaveOneProblem()
    {
        const string header = "var<private> x : i32; var<private> y : i32; fn g(a : ptr<private, i32>, b : ptr<private, i32>, c : ptr<private, i32>, d : ptr<private, i32>)";
        WgslFlowTests.CheckProblems($"{header} {{ *a = 1; *b = 1; *c = 1; *d = 1; }} fn f() {{ g(&x, «&x», &x, &x); g(&x, &y, «&x», &y); }}", Two("a", "b", "x"), Two("a", "c", "x"));
        WgslFlowTests.CheckProblems($"{header} {{ _ = *a; _ = *b; *c = 1; }} fn f() {{ g(&x, &x, «&x», &x); g(&x, &x, &y, &x); g(&x, &y, «&y», &x); }}", Two("a", "c", "x"), Two("b", "c", "y"));
        WgslFlowTests.CheckProblems($"{header} {{ _ = *a; _ = *b; x = 1; }} fn f() {{ g(«&x», &x, &x, &x); g(&y, «&x», &x, &y); g(&y, &y, &x, &x); }}", Name("a", "x"), Name("b", "x"));
        WgslFlowTests.CheckProblems($"{header} {{ *a = 1; *b = 1; x = 1; }} fn f() {{ g(&x, «&x», &x, &x); }}", Two("a", "b", "x"));
        WgslFlowTests.CheckProblems($"{header} {{ *a = 1; *b = 1; x = 1; y = 1; }} fn f() {{ g(«&x», «&y», &y, &y); }}", Name("a", "x"), Name("b", "y"));

        // A constant leads to the same variable as the pointer that it is made of. That makes no second problem, however many there are.
        WgslFlowTests.CheckProblems($"var<private> x : i32; fn g(a : ptr<private, i32>) {{ *a = x; }} fn f() {{ let p0 = &x; {string.Concat(Enumerable.Range(0, 200).Select(i => $"let p{i + 1} = p{i}; "))}g(«p200»); }}", Name("a", "x"));

        // Each call is a mistake of its own. And what is wrong in another way does not count here.
        WgslFlowTests.CheckProblems($"{header} {{ *a = *b; }} fn f() {{ g(&x, «&x», &x, &x); g(&x, «&x», &x, &x); «g(&x)»; «g(&x, &x, &x, &x, &x)»; g(«x», &x, &x, &x); }}",
            Two("a", "b", "x"), Two("a", "b", "x"), "'g' takes 4 values, and here is 1.", "'g' takes 4 values, and here are 5.", "'a' has to be 'ptr<private, i32>', and this is 'i32'.");
        WgslFlowTests.CheckProblems("fn g(a : ptr<function, i32>, b : ptr<function, f32>) { *a = 1; *b = 1; } fn f() { var x = 1; g(&x, «&x»); }", "'b' has to be 'ptr<function, f32>', and this is 'ptr<function, i32>'.");
    }

    /// <summary>Compares modules with the sets that the specification describes: for each function, what it and those that it calls read and write.</summary>
    private static void SetsFindTheSame()
    {
        var random = new Random(20270102);
        int right = 0, wrong = 0;
        for (int round = 0; round < 3000; round++)
        {
            // Each function has two pointers, and uses them, the variables and the functions before it.
            int variables = random.Next(1, 4), functions = random.Next(2, 6);
            var source = new System.Text.StringBuilder();
            for (int i = 0; i < variables; i++)
                source.Append($"var<private> x{i} : i32; ");
            var sets = new List<(HashSet<string> Read, HashSet<string> Written)>();
            var expected = new List<int>();
            for (int i = 0; i < functions; i++)
            {
                (HashSet<string> read, HashSet<string> written) = ([], []);
                source.Append($"fn f{i}(p : ptr<private, i32>, q : ptr<private, i32>) {{ let r = p; ");
                for (int j = random.Next(4); j > 0; j--)
                {
                    (string place, string root) = Choose(variables, isPointer: false);
                    if (i == 0 || random.Next(3) == 0)
                    {
                        bool isWritten = random.Next(3) == 0;
                        source.Append(isWritten ? $"{place} = 1; " : $"_ = {place}; ");
                        (isWritten ? written : read).Add(root);
                        continue;
                    }

                    int callee = random.Next(i);
                    (string first, string firstRoot) = Choose(variables, isPointer: true);
                    (string second, string secondRoot) = Choose(variables, isPointer: true);
                    int start = source.Length;
                    source.Append($"f{callee}({first}, {second}); ");
                    if (IsWrongCall(sets[callee], firstRoot, secondRoot))
                        expected.Add(start);
                    foreach ((HashSet<string> own, HashSet<string> called) in new[] { (read, sets[callee].Read), (written, sets[callee].Written) })
                        own.UnionWith(called.Select(name => name switch { "p" => firstRoot, "q" => secondRoot, _ => name }));
                }

                sets.Add((read, written));
                source.Append("} ");
            }

            (_, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source.ToString());
            int[] found = [.. problems.Select(problem => source.ToString().LastIndexOfAny(['{', ';'], problem.Start) + 2).Distinct().Order()];
            Check.Equal(string.Join(" ", expected.Order()), string.Join(" ", found), $"Which calls are wrong in \"{source}\"");
            right += expected.Count == 0 ? 1 : 0;
            wrong += expected.Count;
        }

        Check.True(right > 500 && wrong > 500, $"There is enough of both: {right} right modules, {wrong} wrong calls.");

        (string Text, string Root) Choose(int variables, bool isPointer)
        {
            string star = isPointer ? "" : "*";
            return random.Next(6) switch
            {
                0 => ($"{star}p", "p"),
                1 => ($"{star}q", "q"),
                2 => ($"{star}r", "p"),
                _ when random.Next(variables) is var number => ($"{(isPointer ? "&" : "")}x{number}", $"x{number}"),
                _ => throw new InvalidOperationException(),
            };
        }

        static bool IsWrongCall((HashSet<string> Read, HashSet<string> Written) callee, string first, string second)
        {
            // Here the specification leaves out that the other pointer has to be used as well. But the conformance suite and the browsers ask for it.
            bool Uses(string name) => callee.Read.Contains(name) || callee.Written.Contains(name);
            return (first == second && Uses("p") && Uses("q") && (callee.Written.Contains("p") || callee.Written.Contains("q")))
                || new[] { ("p", first), ("q", second) }.Any(pair => pair.Item2.StartsWith('x')
                    && ((callee.Written.Contains(pair.Item1) && Uses(pair.Item2)) || (callee.Read.Contains(pair.Item1) && callee.Written.Contains(pair.Item2))));
        }
    }

    private static void LongModulesAreChecked()
    {
        const int count = 10_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        static string WriteLast(int i, string text) => i == 0 ? "" : text;
        var watch = Stopwatch.StartNew();
        (string Source, int Problems)[] sources =
        [
            // Each function calls the one before and uses a variable of its own. So the last one uses all of them.
            ($"{Write(count, i => $"var<private> x{i} : i32; fn f{i}(p : ptr<private, i32>) {{ x{i} = 1; {WriteLast(i, $"f{i - 1}(p);")} }}")} fn f() {{ {Write(count, i => $"f{count - 1}(&x{i});")} }}", 0),
            ($"{Write(count, i => $"var<private> x{i} : i32; fn f{i}(p : ptr<private, i32>) {{ x{i} = *p; {WriteLast(i, $"f{i - 1}(p);")} }}")} fn f() {{ {Write(count, i => $"f{count - 1}(&x{i});")} }}", ProblemList.Most),
            // Every function calls many others.
            ($"var<private> x : i32; {Write(300, i => $"fn f{i}(p : ptr<private, i32>) {{ _ = *p; {Write(i, j => $"f{j}(p); ")} }}")} fn f() {{ f299(&x); }}", 0),
            // Many pointers, many uses, and many calls.
            ($"fn g(p : ptr<function, i32>) {{ {Write(count, _ => "*p = *p + 1;")} }} fn f() {{ var x = 1; let a0 = &x; {Write(count, i => $"let a{i + 1} = a{i}; g(a{i});")} }}", 0),
            ($"fn g({Write(200, i => $"p{i} : ptr<function, i32>, ")}) {{ {Write(200, i => $"_ = *p{i};")} *p199 = 1; }} fn f() {{ var x = 1; {Write(500, _ => $"g({Write(200, _ => "&x, ")});")} }}", ProblemList.Most),
        ];
        foreach ((string source, int problems) in sources)
            Check.Equal(problems, WgslFlowTests.FindProblems(source).Problems.Count, $"How many problems there are with \"{source[..60]}…\"");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");

        // As deep as a module can be. A thread with a small stack is enough.
        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
        string header = "fn g(p : ptr<function, i32>, q : ptr<function, i32>) -> i32 { *p = *q; return 1; } fn f(a : i32) { var x = a;";
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (string value in new[] { $"{Repeat("1 + ", 1)}{Repeat("(", 100)}x + g(&x, «&x»){Repeat(")", 100)}{Repeat(" + x", 380)}", $"{Repeat("abs(", 120)}g(&x, «&x»){Repeat(")", 120)}" })
                    WgslFlowTests.CheckProblems($"{header} {Repeat("switch a { default { let a = a; if true { ", 63)} _ = {value}; {Repeat("} } }", 63)} }}", Two("p", "q", "x"));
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
}
