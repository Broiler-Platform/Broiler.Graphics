using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>From the tree of a module to what its names stand for.</summary>
internal static class WgslNameTests
{
    /// <summary>Every kind of declaration outside of functions. The first name is declared, and the second one is what this needs.</summary>
    private static readonly (string Kind, Func<string, string, string> Write)[] Kinds =
    [
        ("alias", (name, needed) => $"alias {name} = vec2<{needed}>;"), ("struct", (name, needed) => $"struct {name} {{ m : {needed} }}"), ("const", (name, needed) => $"const {name} = {needed};"),
        ("override", (name, needed) => $"override {name} = {needed};"), ("var", (name, needed) => $"var<private> {name} = {needed};"), ("fn", (name, needed) => $"fn {name}() {{ _ = {needed}; }}"),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a name stands for the nearest declaration around it", NamesFindTheNearest));
        tests.Add(("outside of functions, a name can be declared later", DeclarationsCanComeLater));
        tests.Add(("what WGSL has itself is there without a declaration, until something hides it", PredeclaredNamesAreFound));
        tests.Add(("some names mean something only in their place, whatever is declared", NamesInTheirPlaceAreLeftAlone));
        tests.Add(("a name is unknown before its declaration and behind its braces", UnknownNamesAreProblems));
        tests.Add(("every name in a module is looked up, wherever it is", EveryNameIsLookedUp));
        tests.Add(("nothing can be declared twice in one scope, and the message tells where the first one is", RepeatedNamesAreProblems));
        tests.Add(("no name that is declared begins with two underscores", UnderscoresAreProblems));
        tests.Add(("no continue leads past a declaration that the end of its loop needs", JumpsLeaveNothingOut));
        tests.Add(("nothing can depend on itself, over whatever it goes", CyclesAreProblems));
        tests.Add(("a declaration comes behind all that it needs", DeclarationsAreSorted));
        tests.Add(("in any module, the rules of the specification find the same", RulesFindTheSame));
        tests.Add(("the time for names grows with the length of a module, and not faster", LongModulesAreResolved));
        tests.Add(("lines end where the specification says", LinesAreCounted));
    }

    private static Declaration[]? Resolve(string source, out Module module, out IReadOnlyList<Problem> problems)
    {
        var list = new ProblemList();
        TestModules.Add(source);
        module = Parser.Read(source, (Extensions)~0, list) ?? throw new CheckFailedException($"This does not fit the grammar: {string.Join(" ", list.Problems)} \"{source}\"");
        Check.Equal(0, list.Problems.Count, $"Problems before the names are looked up in \"{source}\"");
        Declaration[]? order = NameResolver.Resolve(source, module, list);
        problems = list.Problems;
        return order;
    }

    /// <summary>Looks up the names of a module that nothing is wrong with.</summary>
    private static Declaration[] Resolve(string source, out Module module)
    {
        Declaration[]? order = Resolve(source, out module, out IReadOnlyList<Problem> problems);
        Check.Equal("", string.Join(" ", problems), $"What is wrong with \"{source}\"");
        return order ?? throw new CheckFailedException($"There is no order for \"{source}\".");
    }

    private static void CheckProblems(string marked, params string[] messages)
    {
        var source = new MarkedSource(marked);
        Resolve(source.Text, out _, out IReadOnlyList<Problem> problems);
        // They are found in another order, first names that are declared, then those that are used, and then what depends on itself.
        source.CheckProblems([.. problems.OrderBy(problem => problem.Start)], messages);
    }

    /// <summary>
    /// Checks what names stand for. In the source, a#1 is the declaration of a that has the number 1, and a$1 stands for that one. Any other name stands for nothing
    /// in the module.
    /// </summary>
    private static void CheckNames(string marked)
    {
        var source = new StringBuilder();
        var declared = new Dictionary<int, string>();
        var expected = new List<string>();
        foreach (string part in Regex.Split(marked, @"(\w+[#$]\d)"))
        {
            if (part is [.., '#', var declaration])
                declared.Add(source.Length, declaration.ToString());
            if (part is [.., '$', var use])
                expected.Add($"{part[..^2]} at {source.Length} is {use}");
            source.Append(part is [.., '#' or '$', _] ? part[..^2] : part);
        }

        Resolve(source.ToString(), out Module module);
        IEnumerable<string> found = FindNames(module).Where(name => name.Declaration is not null)
            .Select(name => $"{name.Name.Text} at {name.Start} is {declared.GetValueOrDefault(name.Declaration!.Name.Start, "something else")}");
        Check.Equal(string.Join("\n", expected), string.Join("\n", found), $"What the names stand for in \"{marked}\"");
    }

    private static IEnumerable<NameExpression> FindNames(Module module) =>
        WgslParserTests.FindParts(module.Declarations).Concat(WgslParserTests.FindParts(module.Assertions)).OfType<NameExpression>().OrderBy(name => name.Start);

    private static void NamesFindTheNearest()
    {
        string[] sources =
        [
            // Names of the module are known everywhere, and names of a function behind their declaration.
            "const a#1 = 1; fn f() { _ = a$1; let a#2 = a$1; _ = a$2; } const b = a$1;",
            "fn f(a#1 : i32, b#2 : f32) { _ = a$1 + b$2; } fn g(a#3 : i32) { _ = a$3; }",
            "fn f() { var a#1 = 1; a$1 = 2; a$1++; a$1 += a$1; *&a$1 = a$1; (a$1) = vec2(a$1).x; } const a = 1;",
            // Any block can declare them again, and behind it the first one is back.
            "fn f(a#1 : i32) { { _ = a$1; let a#2 = a$1; { let a#3 = a$2; _ = a$3; } _ = a$2; } _ = a$1; }",
            "const a#1 = 1; fn f() { if a$1 { let a#2 = a$1; _ = a$2; } else if a$1 { let a#3 = a$1; _ = a$3; } else { let a#4 = a$1; _ = a$4; } _ = a$1; }",
            "const a#1 = 1; fn f() { while a$1 { let a#2 = a$1; _ = a$2; } _ = a$1; }",
            "const a#1 = 1; fn f() { switch a$1 { case a$1, a$1 { let a#2 = a$1; _ = a$2; } case a$1 { _ = a$1; } default { let a#3 = a$1; _ = a$3; } } _ = a$1; }",
            // The end of a loop knows what its body has declared.
            "const a#1 = 1; fn f() { loop { _ = a$1; let a#2 = a$1; continuing { _ = a$2; let a#3 = a$2; break if a$3; } } _ = a$1; }",
            // The head of a loop is a scope of its own, and its last part does not know what the body declares.
            "const a#1 = 1; fn f() { for (var a#2 = a$1; a$2 < 2; a$2++) { _ = a$2; } _ = a$1; }",
            "const a#1 = 1; fn f() { for (; a$1 < 2; b$3(a$1)) { let a#2 = a$1; _ = a$2; } _ = a$1; } fn b#3(a : i32) { }",
            // By the specification, this would be an error. The suite has a test that wants it to work, and it does in every browser.
            "fn f() { for (var a#1 = 0; a$1 < 2; a$1++) { _ = a$1; var a#2 = 501 + a$1; _ = a$2; } }",
            // Types and attributes of a function belong to the module, not to the function.
            "alias a#1 = i32; fn f(a#2 : a$1, b : array<a$1, 2>) -> a$1 { return a$2; }",
            "const a#1 = 1; struct s { @location(a$1) b : i32 } @workgroup_size(a$1, a$1) @compute fn f(@location(a$1) a : i32) -> @location(a$1) i32 { return 1; }",
            // A function can hide its own name, or that of a type.
            "fn f#1() { } fn g(f#2 : i32) { _ = f$2; { let f#3 = f$2; _ = f$3; } } fn h() { f$1(); let f#4 = 1; _ = f$4; }",
            "fn f(f#1 : i32) { _ = f$1; }",
            "struct s#1 { a : i32 } fn f() { let b#2 = s$1(1); let s#3 = b$2; _ = s$3.a; var c : array<i32, s$3>; }",
            // All parts of a declaration are names of the module or of the function, except for its own.
            "const b#1 = 2; @group(b$1) @binding(b$1 + 1) var<private> a#2 : array<vec2<f32>, b$1> = c$3(b$1); fn c#3() { _ = d$4[b$1].x; const_assert b$1 == b$1; return b$1; } const_assert b$1 == 2; override d#4 = b$1;",
        ];
        foreach (string source in sources)
            CheckNames(source);
    }

    private static void DeclarationsCanComeLater()
    {
        foreach ((string first, Func<string, string, string> writeFirst) in Kinds)
        {
            foreach ((string second, Func<string, string, string> writeSecond) in Kinds)
            {
                // Whether it comes first or later, the order is the same.
                string user = writeFirst("a", "b$1"), needed = writeSecond("b#1", "i32");
                foreach (string marked in new[] { $"{user} {needed}", $"{needed} {user}" })
                {
                    CheckNames(marked);
                    Declaration[] order = Resolve(Regex.Replace(marked, "[#$]1", ""), out _);
                    Check.Equal("b a", string.Join(" ", order.Select(declaration => declaration.Name.Text)), $"The order of \"{marked}\"");
                }
            }
        }

        // In a function, it is the other way round.
        CheckNames("const a#1 = 1; fn f() { _ = a$1; let a = 2; }");
    }

    private static void PredeclaredNamesAreFound()
    {
        (PredeclaredKind Kind, string[] Names)[] kinds =
        [
            (PredeclaredKind.Type, ["bool", "i32", "u32", "f32", "f16", "sampler", "sampler_comparison", "texture_depth_2d", "texture_depth_multisampled_2d", "texture_external"]),
            (PredeclaredKind.TypeGenerator, ["array", "atomic", "ptr", "vec2", "vec4", "mat2x2", "mat4x3", "texture_1d", "texture_2d_array", "texture_storage_3d", "buffer"]),
            (PredeclaredKind.TypeAlias, ["vec2i", "vec3u", "vec4f", "vec4h", "mat2x2f", "mat4x3h"]),
            (PredeclaredKind.AccessMode, ["read", "write", "read_write"]),
            (PredeclaredKind.AddressSpace, ["function", "private", "workgroup", "uniform", "storage", "immediate"]),
            (PredeclaredKind.TexelFormat, ["rgba8unorm", "bgra8unorm", "r32float", "rg11b10ufloat"]),
            (PredeclaredKind.Function, ["abs", "atan2", "bitcast", "select", "dpdxFine", "textureSampleBaseClampToEdge", "atomicStoreMin", "pack4xI8Clamp", "workgroupUniformLoad", "quadSwapX", "bufferArrayView"]),
            // The first one is a space that cannot be written. The next ones have a meaning in some places, but are no names there. The last ones are not WGSL.
            (PredeclaredKind.None, ["handle", "position", "flat", "off", "derivative_uniformity", "xyz", "subgroups", "__frexp_result_f32", "mat1x1", "vec5", "vec2d", "float4", "double", "main", "", "I32", "Abs"]),
        ];
        foreach ((PredeclaredKind kind, string name) in kinds.SelectMany(kind => kind.Names, (kind, name) => (kind.Kind, name)))
            Check.Equal(kind, Predeclared.Find(name), $"What '{name}' is");

        // The formats of storage textures are those that WebGPU lets a shader write or read.
        string[] formats = [.. Enum.GetValues<GpuTextureFormat>().Select(format => format.ToString().ToLowerInvariant()).Where(name => Predeclared.Find(name) == PredeclaredKind.TexelFormat)];
        Check.Equal(40, formats.Length, "How many formats of WebGPU are known");

        // They are everywhere, and stand for nothing in the module.
        CheckNames("@group(0) @binding(0) var a : texture_storage_2d<rgba8unorm, write>; var<workgroup> b : array<vec4f, 4>; fn f(c : ptr<function, i32>) -> u32 { return u32(abs(min(1, 2))); }");
        // A declaration hides them wherever it is known, also before itself if it is outside of functions.
        CheckNames("fn f() { _ = abs$1(1); _ = vec4(1); } fn abs#1(a : i32) { }");
        CheckNames("const rgba8unorm#1 = 12; const a = rgba8unorm$1; fn f() { _ = abs(1); let abs#2 = abs(1); _ = abs$2; { _ = abs$2; } } fn g() { _ = abs(1); }");
        CheckNames("fn f(f#1 : i32, i32#2 : i32, t : i32) -> i32 { return i32$2 + f$1; }");
        CheckNames("struct private#1 { a : i32 } var<private$1> a : i32;");
    }

    private static void NamesInTheirPlaceAreLeftAlone()
    {
        // Each of these is declared, and is a mistake where it is not meant to be looked up, because then it would depend on itself.
        CheckNames("enable f16; requires subgroup_id; diagnostic(off, derivative_uniformity); const f16 = 1; const subgroup_id = 1; const off = 1; const derivative_uniformity = 1;");
        foreach (string name in new[] { "position", "vertex_index", "align", "builtin", "location", "invariant" })
            CheckNames($"@vertex fn {name}(@builtin({name}) @invariant a : i32, @location(1) b : i32) -> @builtin(position) vec4f {{ return vec4f(); }}");
        foreach (string name in new[] { "flat", "either", "interpolate", "location" })
            CheckNames($"@fragment fn {name}(@location(0) @interpolate(flat, either) a : i32) {{ }}");
        CheckNames("@diagnostic(off, off.on) fn off() { @diagnostic(off, off.off) if true { } }");
        // About an attribute that there is not, one problem is enough.
        var list = new ProblemList();
        const string source = "@unknown(a, b()) var c : i32;";
        NameResolver.Resolve(source, Parser.Read(source, Extensions.None, list)!, list);
        Check.Equal("There is no attribute '@unknown'.", list.Problems.Single().Message, "The only problem");

        // What is behind a point belongs to what is before it.
        CheckNames("struct a { a : i32, x : i32 } const x = vec2(1).x; const xy = vec4().xy; fn b(c#1 : array<i32, 2>) { _ = c$1[c$1.x].b; }");
    }

    private static string DescribeUnknown(string name) => $"There is nothing with the name '{name}' here.";

    private static void UnknownNamesAreProblems()
    {
        string[] sources =
        [
            "const b = «a»;", "const_assert «a»;", "fn f() { _ = «a»; }",
            // Before it is declared, and in its own value.
            "fn f() { _ = «a»; let a = 1; }", "fn f() { let a = «a»; }", "fn f() { var a : array<i32, «a»>; }", "fn f() { { _ = «a»; } let a = 1; }",
            // Behind the block that it is in, or in another one.
            "fn f() { { let a = 1; } _ = «a»; }", "fn f() { if true { let a = 1; } else { _ = «a»; } }", "fn f() { if true { let a = 1; } _ = «a»; }", "fn f() { while true { let a = 1; } _ = «a»; }",
            "fn f() { loop { let a = 1; } _ = «a»; }", "fn f() { loop { _ = «a»; continuing { let a = 1; } } }", "fn f() { loop { continuing { let a = 1; } } _ = «a»; }",
            "fn f() { for (let a = 1; ; ) { } _ = «a»; }", "fn f() { for (; ; ) { let a = 1; } _ = «a»; }", "fn f() { for (; «a»; ) { let a = 1; } }", "fn f() { for (; ; b(«a»)) { let a = 1; } } fn b() { }",
            "fn f() { switch 1 { case 1 { let a = 1; } default { _ = «a»; } } }", "fn f() { switch 1 { case 1 { let a = 1; } default { } } _ = «a»; }", "fn f() { switch 1 { case «a» { let a = 1; } default { } } }",
            // What a function declares, nobody else knows, not even its own head.
            "fn f() { let a = 1; } fn g() { _ = «a»; }", "fn f(a : i32) { } const b = «a»;", "fn f(a : i32, b : array<i32, «a»>) { }", "fn f(a : i32) -> array<i32, «a»> { return 1; }", "@workgroup_size(«a») fn f(a : i32) { }",
            // A member is no name by itself.
            "struct s { a : i32 } fn f() { _ = «a»; }",
        ];
        foreach (string source in sources)
            CheckProblems(source, DescribeUnknown("a"));

        // Once for each declaration is enough, if it is the same name.
        CheckProblems("fn f() { «a»(«b»(a, b)); { a(b); } } fn g() { «a»(); a(); } const c = «a» + a; const_assert «b» == b; const_assert «b»;", [.. "abaabb".Select(name => DescribeUnknown($"{name}"))]);
        string name = new('a', 39);
        CheckProblems($"const b = «{name}bc»;", $"There is nothing with the name '{name}b…' here.");
    }

    private static void EveryNameIsLookedUp()
    {
        // Each name that is used becomes one that nobody knows, and then there have to be as many problems.
        foreach (string source in WgslParserTests.Declarations.Concat(WgslParserTests.Statements.Select(statement => $"fn a() {{ {statement} }}")))
        {
            var list = new ProblemList();
            Module module = Parser.Read(source, (Extensions)~0, list)!;
            var text = new StringBuilder(source);
            // These are the only ones that are not looked up.
            SyntaxAttribute[] attributes = [.. WgslParserTests.FindParts(module.Declarations).OfType<SyntaxAttribute>().Where(attribute => attribute.Kind is AttributeKind.Builtin or AttributeKind.Interpolate)];
            NameExpression[] names = [.. FindNames(module).Except(attributes.SelectMany(attribute => attribute.Arguments)).Cast<NameExpression>()];
            for (int i = names.Length - 1; i >= 0; i--)
                text.Remove(names[i].Start, names[i].Name.Text.Length).Insert(names[i].Start, $"«u{i}»");
            CheckProblems(text.ToString(), [.. names.Select((_, i) => DescribeUnknown($"u{i}"))]);
        }
    }

    private static void RepeatedNamesAreProblems()
    {
        const string message = "There is another 'a' already, in {0}.";
        foreach ((string first, Func<string, string, string> writeFirst) in Kinds)
        {
            foreach ((string second, Func<string, string, string> writeSecond) in Kinds)
                CheckProblems($"{writeFirst("‹a›", "i32")}\n  {writeSecond("«a»", "i32")}", message);
        }

        string[] sources =
        [
            "fn f(‹a› : i32,\n«a» : f32) { }", "struct s { ‹a› : i32,\n @size(4) «a» : f32 }",
            // The body of a function and its parameters end in the same place.
            "fn f(‹a› : i32) { let «a» = 1; }", "fn f(‹a› : i32) { { let a = 1; } var «a» : i32; }",
            "fn f() { let ‹a› = 1; const «a» = 1; }", "fn f() { var ‹a› : i32;\n\n  { let a = 1; }\n  let «a» = a; }", "fn f() { { let ‹a› = 1; let «a» = 1; } let a = 1; }",
            "fn f() { if true { let ‹a› = 1; let «a» = 1; } }", "fn f() { if true { } else { let ‹a› = 1; let «a» = 1; } }", "fn f() { while true { let ‹a› = 1; let «a» = 1; } }",
            "fn f() { switch 1 { default { let ‹a› = 1; let «a» = 1; } } }", "fn f() { loop { let ‹a› = 1; let «a» = 1; } }", "fn f() { loop { continuing { let ‹a› = 1; let «a» = 1; } } }",
            "fn f() { for (var a = 1; ; ) { let ‹a› = 1; let «a» = 1; } }",
        ];
        foreach (string source in sources)
            CheckProblems(source, message);

        // All of them refer to the first one. What the others say is looked at as well.
        CheckProblems("const ‹a› = 1;\nconst «a» = «b»;\nfn «a»() { let ‹c› = 1; let «c» = 2; var «c» : i32; }", message, DescribeUnknown("b"), message, "There is another 'c' already, in {1}.", "There is another 'c' already, in {1}.");
        CheckProblems("struct s { ‹a› : i32, «a» : i32, «a» : «b» }", message, message, DescribeUnknown("b"));
        // Two names that look the same can be different.
        Resolve("const \u212b = 1; const \u00c5 = 1; const a = 1; const A = 1; fn f(a : i32, A : i32, _a : i32, a_ : i32) { }", out _);
    }

    private static void UnderscoresAreProblems()
    {
        foreach (string name in new[] { "__", "__a", "___", "__é" })
        {
            string message = $"The name '{name}' cannot begin with two underscores.";
            foreach ((string kind, Func<string, string, string> write) in Kinds)
                CheckProblems(write($"«{name}»", "i32"), message);
            foreach (string source in new[] { "fn f(# : i32) { }", "struct s { # : i32 }", "fn f() { let # = 1; }", "fn f() { const # = 1; }", "fn f() { var # : i32; }", "fn f() { for (var # = 1; ; ) { } }" })
                CheckProblems(source.Replace("#", $"«{name}»"), message);
        }

        // Once is enough, wherever it is used.
        CheckProblems("const «__a» = 1; const b = __a; fn f() { _ = __a; }", "The name '__a' cannot begin with two underscores.");
        Resolve("const _a = 1; const a__ = 1; const a__b = 1; const _0 = 1; const _a__ = 1;", out _);
    }

    private static void JumpsLeaveNothingOut()
    {
        static string Describe(string name) => $"This leads past the declaration of '{name}', and the part behind 'continuing' needs that.";
        string[] samples =
        [
            "«continue»; let x = 1; continuing { _ = x; }", "«continue»; var x = 1; continuing { x = 2; }", "«continue»; var x = 1; continuing { let y = &x; }", "«continue»; let x = true; continuing { break if x; }", "«continue»; const x = 1; continuing { const_assert x == 1; }",
            "«continue»; const x = 1; continuing { var y : array<i32, x>; }", "«continue»; const x = 1; continuing { _ = array<i32, x>(); }", "«continue»; let x = 1; continuing { g(x); }",
            // A continue can be in other statements, but not in a loop of its own.
            "if true { «continue»; } let x = 1; continuing { _ = x; }", "if true { } else { { «continue»; } } let x = 1; continuing { _ = x; }", "switch 1 { default { «continue»; } } let x = 1; continuing { _ = x; }",
            // A name can be used anywhere in this part, also in another loop.
            "«continue»; let x = 1; continuing { if true { } else { _ = x; } }", "«continue»; let x = true; continuing { loop { break; continuing { break if x; } } }", "«continue»; let x = 1; continuing { for (var i = x; ; ) { } }", "«continue»; let x = true; continuing { while x { } }",
            // One problem is enough. The first continue leads past the most.
            "if true { «continue»; } let x = 1; continue; continuing { _ = x; _ = x; }", "«continue»; let y = 1; continue; let x = 2; continuing { _ = x + y; }", "let y = 1; _ = y; «continue»; let x = 2; continuing { _ = y; _ = x; }",
            // This one is never reached, and that does not matter.
            "break; «continue»; let x = 1; continuing { _ = x; }",
        ];
        foreach (string marked in samples)
            CheckProblems($"fn g(i : i32) {{ }} fn f() {{ loop {{ {marked} }} }}", Describe("x"));

        string[] others =
        [
            "continue; let x = 1; continuing { }", "let x = 1; continue; continuing { _ = x; }", "let x = 1; if true { continue; } let y = x; continuing { _ = x; }", "let x = 1; continuing { _ = x; }", "continue; let x = 1;",
            // This leads to the next round of another loop.
            "loop { continue; } let x = 1; continuing { _ = x; }", "while true { continue; } let x = 1; continuing { _ = x; }", "for (; ; ) { if true { continue; } } let x = 1; continuing { _ = x; }", "loop { break; continuing { continue; } } let x = 1; continuing { _ = x; }",
            // And here, the name stands for something else.
            "continue; let x = 1; continuing { let x = 2; _ = x; }", "continue; { let p = 1; } continuing { _ = p; }", "continue; let x = 1; continuing { for (var x = 1; x < 2; x++) { _ = x; } }",
        ];
        foreach (string body in others)
            CheckProblems($"fn f(p : i32) {{ loop {{ {body} }} }}");

        // Every loop is looked at for itself.
        CheckProblems("fn f() { loop { «continue»; let x = 1; loop { «continue»; let y = x; continuing { _ = y + x; } } continuing { loop { «continue»; let z = x; continuing { _ = x + z; } } } } loop { «continue»; let x = 1; continuing { _ = x; } } }",
            Describe("x"), Describe("y"), Describe("z"), Describe("x"));
        CheckProblems("fn f() { loop { let x = 1; loop { continue; let y = 1; continuing { _ = x; } } continuing { _ = x; } } }");
    }

    private static void CyclesAreProblems()
    {
        // From each kind of declaration to each other kind, and to itself.
        foreach ((string first, Func<string, string, string> writeFirst) in Kinds)
        {
            CheckProblems(writeFirst("a", "«a»"), "'a' cannot depend on itself.");
            foreach ((string second, Func<string, string, string> writeSecond) in Kinds)
                CheckProblems($"{writeFirst("a", "‹«b»›")}\n  {writeSecond("b", "‹a›")}", "'a' cannot depend on itself: 'a' needs 'b' in {0}, and 'b' needs 'a' in {1}.");
        }

        // Every place in which a declaration can name something.
        string[] sources =
        [
            "alias a = «a»;", "alias a = array<i32, 2 + «a»>;", "struct a { b : array<i32, «a»().b> }", "struct a { @size(«a»(4).b) b : i32 }", "struct a { @align(4) b : i32, @location(«a») c : i32 }",
            "var a : «a»;", "var<«a»> a : i32;", "var<private, «a»> a : i32;", "@group(0) @binding(«a») var a : sampler;", "const a : «a» = 1;", "const a = -(1 + b[«a»]); const b = 1;", "@id(«a») override a : i32;",
            "override a : «a»;", "fn a(b : «a») { }", "fn a(@location(«a») b : i32) { }", "fn a() -> «a» { return 1; }", "fn a() -> @location(«a») i32 { return 1; }", "@workgroup_size(1, «a») fn a() { }",
            "fn a() { «a»(); }", "fn a() { let b = «a»(); }", "fn a() { «a» = 1; }", "fn a() { «a»++; }", "fn a() { if «a» { } }", "fn a() { if true { } else if «a» { } }", "fn a() { if true { } else { return «a»; } }",
            "fn a() { switch «a» { default { } } }", "fn a() { switch 1 { case «a» { } default { } } }", "fn a() { switch 1 { default { const_assert «a»; } } }", "fn a() { while «a» { } }", "fn a() { while true { _ = «a»; } }",
            "fn a() { loop { _ = «a»; } }", "fn a() { loop { continuing { _ = «a»; } } }", "fn a() { loop { continuing { break if «a»; } } }", "fn a() { for (let b = «a»; ; ) { } }", "fn a() { for (; «a»; ) { } }",
            "fn a() { for (; ; «a»()) { } }", "fn a() { for (; ; ) { _ = «a»; } }",
        ];
        foreach (string source in sources)
            CheckProblems(source, "'a' cannot depend on itself.");

        // Only the way around is told, and not how one gets there.
        CheckProblems("const x = a;\nconst a = ‹«b»›;\nconst b = 1 +\n  ‹c›;\nfn c() { _ = ‹a›; }\nconst y = b;",
            "'a' cannot depend on itself: 'a' needs 'b' in {0}, 'b' needs 'c' in {1}, and 'c' needs 'a' in {2}.");
        // It is the first place that counts.
        CheckProblems("fn a() { _ = ‹«b»› + b; b(); } fn b() { _ = ‹a› + a; }", "'a' cannot depend on itself: 'a' needs 'b' in {0}, and 'b' needs 'a' in {1}.");
        // No declaration is in two messages. So if two ways around have something in common, the second one is told when the first one is gone.
        CheckProblems("const a = «a»; const b = ‹«c»›; const c = ‹b›; const d = a + b;", "'a' cannot depend on itself.", "'b' cannot depend on itself: 'b' needs 'c' in {0}, and 'c' needs 'b' in {1}.");
        CheckProblems("const a = ‹«b»› + c; const b = ‹a›; const c = a; const d = c + «d»;", "'a' cannot depend on itself: 'a' needs 'b' in {0}, and 'b' needs 'a' in {1}.", "'d' cannot depend on itself.");

        CheckProblems("const a = b; const b = ‹«c»›; const c = ‹b› + a;", "'b' cannot depend on itself: 'b' needs 'c' in {0}, and 'c' needs 'b' in {1}.");

        // Of a long way, the message has the beginning and the end.
        string Write(int count) => string.Join("\n", Enumerable.Range(1, count).Select(i => $"const c{i} = {(i == 1 ? "‹«c2»›" : i == count ? "‹c1›" : $"‹c{i + 1}›")};"));
        string Describe(int from, int to) => string.Join(", ", Enumerable.Range(from, to - from + 1).Select(i => $"'c{i}' needs 'c{i + 1}' in {{{i - 1}}}"));
        CheckProblems(Write(8), $"'c1' cannot depend on itself: {Describe(1, 7)}, and 'c8' needs 'c1' in {{7}}.");
        CheckProblems(Write(9), $"'c1' cannot depend on itself: {Describe(1, 7)}, and so on, until 'c9' needs 'c1' in {{8}}.");

        // Something else may have the same name, and then there is no way around.
        foreach (string source in new[]
        {
            "fn a() { let a = 1; _ = a; }", "fn a(a : i32) { _ = a; }", "fn a() { for (var a = 1; a < 2; a++) { } }", "const a = 1; fn f() { let a = a; }", "struct a { a : i32 } fn f() { _ = a(1).a; }",
            "const a = b + c; const b = d; const c = d; const d = 1;", "fn f() { let g = 1; } fn g() { f(); }",
        })
        {
            Resolve(source, out _);
        }

        // There is no order then. What else is wrong is told all the same.
        Check.True(Resolve("const a = a; const b = 1;", out _, out _) is null, "There is no order for something that depends on itself.");
        CheckProblems("const a = «a» + «c»; const ‹b› = 1; const «b» = 2;", "'a' cannot depend on itself.", DescribeUnknown("c"), "There is another 'b' already, in {0}.");
        Check.True(Resolve("const a = c; const b = 1;", out _, out _) is { Length: 2 }, "There is an order if something else is wrong.");
    }

    private static void DeclarationsAreSorted()
    {
        static string Sort(string source) => string.Join(" ", Resolve(source, out _).Select(declaration => declaration.Name.Text));
        Check.Equal("", Sort(""), "The order of nothing");
        Check.Equal("a b c", Sort("const a = 1; const b = 1; const_assert c == 1; const c = 1;"), "The order of what does not need each other");
        Check.Equal("d b c a e", Sort("const a = b + c; const b = d; const c = d; const d = 1; const e = a;"), "The order of what needs one thing twice");
        Check.Equal("g f h", Sort("fn f() { g(); } fn g() { } fn h() { f(); g(); }"), "The order of functions");
    }

    /// <summary>Where a declaration of a function is known, by the text of the specification: from the first place up to the second one.</summary>
    private static List<(Declaration Declaration, object Owner, int From, int To)> FindScopes(Module module)
    {
        var scopes = new List<(Declaration, object, int, int)>();
        foreach (SyntaxNode part in WgslParserTests.FindParts(module.Declarations))
        {
            switch (part)
            {
                case FunctionDeclaration function:
                    scopes.AddRange(function.Parameters.Select(parameter => ((Declaration)parameter, (object)function.Body, function.Body.Start, function.Body.End)));
                    break;
                case BlockStatement block:
                    scopes.AddRange(block.Statements.OfType<DeclarationStatement>().Select(statement => ((Declaration)statement.Declaration, (object)block, statement.End, block.End)));
                    break;
                case ForStatement { Initializer: DeclarationStatement head } loop:
                    scopes.Add((head.Declaration, loop, head.End, loop.End));
                    break;
            }
        }

        return scopes;
    }

    private static void RulesFindTheSame()
    {
        var random = new Random(1);
        int found = 0, repeated = 0, unknown = 0, cycles = 0, sorted = 0, skipped = 0;
        for (int i = 0; i < 3000; i++)
        {
            string source = string.Join("\n", Enumerable.Range(0, random.Next(1, 6)).Select(_ => WriteDeclaration()));
            Declaration[]? order = Resolve(source, out Module module, out IReadOnlyList<Problem> problems);
            List<(Declaration Declaration, object Owner, int From, int To)> scopes = FindScopes(module);
            var expected = new List<string>();

            // Two declarations with the same name cannot have the same end of their scope.
            (Declaration Declaration, object Owner)[] all = [.. module.Declarations.Select(declaration => (declaration, (object)module)), .. scopes.Select(scope => (scope.Declaration, scope.Owner))];
            foreach (var same in all.GroupBy(one => (one.Declaration.Name.Text, one.Owner)))
                expected.AddRange(same.OrderBy(one => one.Declaration.Name.Start).Skip(1).Select(one => $"{one.Declaration.Name.Start}: There is another"));
            repeated += expected.Count;

            // A name stands for the nearest declaration that it is in the scope of, then for one of the module, and then for what WGSL has.
            var needs = module.Declarations.ToDictionary(declaration => declaration, _ => new HashSet<Declaration>());
            foreach (Declaration global in module.Declarations)
            {
                foreach (var uses in WgslParserTests.FindParts(global).OfType<NameExpression>().GroupBy(name => name.Name.Text))
                {
                    bool isKnown = true;
                    foreach (NameExpression name in uses.OrderBy(name => name.Start))
                    {
                        Declaration? nearest = scopes.Where(scope => scope.Declaration.Name.Text == uses.Key && scope.From <= name.Start && name.Start < scope.To)
                            .GroupBy(scope => scope.Owner).MaxBy(owner => owner.Max(scope => scope.From))?.MinBy(scope => scope.From).Declaration;
                        Declaration? outside = module.Declarations.FirstOrDefault(declaration => declaration.Name.Text == uses.Key);
                        Check.Equal(nearest ?? outside, name.Declaration, $"What '{uses.Key}' at {name.Start} is in \"{source}\"");
                        found += name.Declaration is null ? 0 : 1;
                        if (nearest is null && outside is not null)
                            needs[global].Add(outside);
                        if (name.Declaration is null && uses.Key != "i32" && isKnown)
                        {
                            isKnown = false;
                            unknown++;
                            expected.Add($"{name.Start}: There is nothing");
                        }
                    }
                }
            }

            // The first continue that leads to the end of a loop cannot lead past what this needs.
            Statement[] loops = [.. WgslParserTests.FindParts(module.Declarations).OfType<Statement>().Where(statement => statement is LoopStatement or ForStatement)];
            foreach (LoopStatement loop in loops.OfType<LoopStatement>())
            {
                int first = WgslParserTests.FindParts(loop.Body).OfType<ContinueStatement>().Where(jump => loops.Where(other => other.Start < jump.Start && jump.End < other.End).MaxBy(other => other.Start) == loop)
                    .Select(jump => jump.Start).Append(int.MaxValue).Min();
                if (WgslParserTests.FindParts(loop.Continuing!).OfType<NameExpression>().Any(name => name.Declaration?.Start > first && loop.Body.Statements.OfType<DeclarationStatement>().Any(statement => statement.Declaration == name.Declaration)))
                {
                    expected.Add($"{first}: This leads");
                    skipped++;
                }
            }

            string[] others = [.. problems.Where(problem => !problem.Message.Contains("depend on itself")).Select(problem => $"{problem.Start}: {problem.Message[..problem.Message.IndexOf(" ", 10, StringComparison.Ordinal)]}")];
            Check.Equal(string.Join("\n", expected.Order()), string.Join("\n", others.Order()), $"What is wrong with \"{source}\"");

            // As long as there is a declaration that needs no other one, take it away. What is left at the end needs itself.
            while (needs.FirstOrDefault(pair => pair.Value.Count == 0).Key is { } free)
            {
                needs.Remove(free);
                foreach (HashSet<Declaration> rest in needs.Values)
                    rest.Remove(free);
            }

            Check.Equal(needs.Count > 0, order is null, $"Whether something depends on itself in \"{source}\"");
            Check.Equal(needs.Count > 0, problems.Count > others.Length, $"Whether this is told for \"{source}\"");
            cycles += needs.Count > 0 ? 1 : 0;
            if (order is null)
                continue;
            sorted++;
            Check.Equal(module.Declarations.Length, order.Distinct().Count(), "How many declarations the order has");
            foreach ((Declaration declaration, int index) in order.Select((declaration, index) => (declaration, index)))
            {
                IEnumerable<Declaration> needed = WgslParserTests.FindParts(declaration).OfType<NameExpression>().Select(name => name.Declaration).OfType<Declaration>().Where(module.Declarations.Contains);
                Check.True(needed.All(one => Array.IndexOf(order, one) < index), $"Everything comes behind what it needs in \"{source}\".");
            }
        }

        Check.True(found > 10_000 && repeated > 1000 && unknown > 500 && cycles > 500 && sorted > 500 && skipped > 20, $"There was enough of everything: {found} names, {repeated} repeated, {unknown} unknown, {cycles} cycles, {sorted} orders, {skipped} skipped.");

        string Name() => random.Next(8) == 0 ? "i32" : ((char)('a' + random.Next(5))).ToString();

        string WriteDeclaration() => random.Next(6) switch
        {
            0 => $"alias {Name()} = {Name()};",
            1 => $"const {Name()} = {Name()} + 1;",
            2 => $"struct {Name()} {{ m : {Name()} }}",
            _ => $"fn {Name()}({(random.Next(2) == 0 ? "" : $"{Name()} : {Name()}, {Name()} : {Name()}")}) {{ {WriteStatements(3)}}}",
        };

        string WriteStatements(int depth) => string.Concat(Enumerable.Range(0, random.Next(4)).Select(_ => WriteStatement(depth) + " "));

        string WriteStatement(int depth) => random.Next(depth > 0 ? 11 : 5) switch
        {
            0 or 1 => $"let {Name()} = {Name()};",
            2 => $"var {Name()} : {Name()};",
            3 => $"_ = {Name()} + {Name()};",
            4 => "continue;",
            5 => $"{{ {WriteStatements(depth - 1)}}}",
            6 => $"if {Name()} {{ {WriteStatements(depth - 1)}}} else {{ {WriteStatements(depth - 1)}}}",
            7 or 8 => $"loop {{ {WriteStatements(depth - 1)}continuing {{ {WriteStatements(depth - 1)}break if {Name()}; }} }}",
            9 => $"for (var {Name()} = {Name()}; {Name()}; {Name()}++) {{ {WriteStatements(depth - 1)}}}",
            _ => $"switch {Name()} {{ case {Name()} {{ {WriteStatements(depth - 1)}}} default {{ {WriteStatements(depth - 1)}}} }}",
        };
    }

    private static void LongModulesAreResolved()
    {
        const int count = 100_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = Stopwatch.StartNew();
        (string Source, int Problems)[] sources =
        [
            // Each one needs the next one, and the last one nothing or the first one.
            (Write(count, i => $"alias a{i} = a{i + 1};") + $"alias a{count} = i32;", 0), (Write(count, i => $"alias a{i} = a{(i + 1) % count};"), 1), (Write(count, i => $"alias a{count - i} = a{count - i - 1};") + "alias a0 = i32;", 0),
            // One function with many names, and one name in many functions.
            ($"const b = 1; fn f() {{ {Write(count, i => $"let a{i} = b;")} }}", 0), (Write(count, i => $"fn f{i}(a : i32) {{ _ = a; }}"), 0), ($"fn f() {{ {Write(count, _ => "{ let a = 1; } ")} }}", 0),
            (Write(count, _ => "const a = 1;"), ProblemList.Most), ($"fn f() {{ {Write(count, _ => "let a = b;")} }}", ProblemList.Most), ($"struct s {{ {Write(count, i => $"a{i} : i32, ")} }}", 0), ($"struct s {{ {Write(count, _ => "a : b, ")} }}", ProblemList.Most),
            ($"fn f() {{ {Write(count, _ => "a();")} }}", 1), ($"const a = 1; const b = c({Write(count, _ => "a, ")}); fn c() {{ }}", 0),
            // To tell where the first one is takes the whole way from the beginning.
            (new string('\n', 1 << 18) + Write(count, _ => "const a = 1;"), ProblemList.Most), (new string('\n', 1 << 18) + Write(count, i => $"const a{i} = a{i ^ 1};"), ProblemList.Most),
            // Every jump leads past all of these.
            ($"fn f() {{ loop {{ {Write(count, _ => "if true { continue; }")} {Write(count, i => $"let a{i} = 1;")} continuing {{ {Write(count, i => $"_ = a{i};")} }} }} }}", 1),
            ($"fn f() {{ loop {{ {Write(count, i => $"let a{i} = 1; if true {{ continue; }}")} continuing {{ {Write(count, i => $"_ = a{i};")} }} }} }}", 1),
            // Every function needs all others.
            (Write(300, i => $"fn f{i}() {{ {Write(300, j => $"f{j}(); ")} }}"), ProblemList.Most), (Write(300, i => $"fn f{i}() {{ {Write(i, j => $"f{j}(); ")} }}"), 0),
        ];
        foreach ((string source, int problems) in sources)
        {
            Resolve(source, out _, out IReadOnlyList<Problem> found);
            Check.Equal(problems, found.Count, $"How many problems there are with \"{source.Trim()[..60]}…\"");
        }

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");

        // As deep as a module can be, each time with the same name again. A thread with a small stack is enough.
        string deep = string.Concat(Enumerable.Repeat("switch a { default { let a = a; ", 127)) + $"_ = a{string.Concat(Enumerable.Repeat(" + a", 511))};" + string.Concat(Enumerable.Repeat("} }", 127));
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                Resolve($"fn f(a : i32) {{ {deep} }}", out _);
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

    private static void LinesAreCounted()
    {
        foreach (string lineBreak in new[] { "\n", "\v", "\f", "\r", "\r\n", "\u0085", "\u2028", "\u2029" })
        {
            string source = $"{lineBreak}a{lineBreak}{lineBreak}\tb 𐰓c";
            Check.Equal((1, 1), SourceLines.Find(source, 0), "The beginning");
            Check.Equal((2, 1), SourceLines.Find(source, source.IndexOf('a')), "The second line");
            Check.Equal((4, 2), SourceLines.Find(source, source.IndexOf('b')), "Behind an empty line and a tab");
            Check.Equal((4, 6), SourceLines.Find(source, source.IndexOf('c')), "Behind a letter with two units");
        }

        Check.Equal((1, 1), SourceLines.Find("", 0), "Nothing");
        Check.Equal((4, 1), SourceLines.Find("\n\r\n\ra", 4), "A line feed before a carriage return does not belong to it");
        Check.Equal((1, 4), SourceLines.Find("abc\n", 3), "The end of a line belongs to it");
    }
}
