using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What becomes of a shader in the form for backends. Most of these tests run it, and look at the numbers that come out.</summary>
internal static class WgslLoweringTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("each type of the source has its counterpart, which takes as much memory", TypesAreTranslated));
        tests.Add(("each kind of statement becomes the instructions that it is short for", StatementsAreWrittenOut));
        tests.Add(("what is written first is done first, and only once", OrderIsKept));
        tests.Add(("control goes the way that the statements say", ControlGoesItsWay));
        tests.Add(("each part of memory changes alone", MemoryChangesInParts));
        tests.Add(("signs, conversions and constructors do the same as in the source", ValuesAreCalculated));
        tests.Add(("an index can be one that only the running shader knows, whatever it is for", IndicesAreFound));
        tests.Add(("functions of WGSL that are short for others do the same as these", FunctionsAreWrittenOut));
        tests.Add(("invocations wait for each other", InvocationsWait));
        tests.Add(("an entry point gets its inputs and gives its outputs one by one", EntryPointsAreSplit));
        tests.Add(("a program has the values of the pipeline's constants in it", ConstantsAreInside));
        tests.Add(("what nobody needs is left out, and what does something is not", UnusedPartsAreLeftOut));
        tests.Add(("the longest and the deepest shaders become IR too", LargeShadersFit));
        tests.Add(("several threads can have the same program", ThreadsShareCode));
        tests.Add(("every module of all these tests that is right becomes right IR, and survives the trip through text", EveryModuleBecomesCode));
    }

    /// <summary>Lowers the first entry point of a module, and checks what comes out.</summary>
    /// <param name="constants">What the pipeline sets: <c>a=1 b=2.5</c>.</param>
    /// <param name="handled">Against what there are no guards.</param>
    internal static IrModule Lower(string source, string constants = "", IrRisks handled = IrRisks.All)
    {
        ShaderModule module = ShaderModule.Read(source, (Extensions)~0);
        Check.Equal("", string.Join(" ", module.Problems.Where(problem => problem.Severity == Severity.Error)), $"What is wrong with {source}");
        ShaderProgram program = module.EntryPoints[0].Build(
            constants.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(constant => constant.Split('=')).ToDictionary(pair => pair[0], pair => double.Parse(pair[1], CultureInfo.InvariantCulture)), new ShaderLimits());
        Check.Equal("", string.Join(" ", program.Problems), $"What is wrong with {source} and {constants}");
        return CheckCode(handled == IrRisks.All ? program.Code! : program.WriteSafeCode(handled)!, source);
    }

    /// <summary>Checks that the verifier has nothing to say about some code, and that its text has all that is in it.</summary>
    /// <returns>What was read from the text.</returns>
    internal static IrModule CheckCode(IrModule code, string source)
    {
        Check.Equal("", string.Join(" ", code.FindProblems()), $"What the verifier says about {source}");
        Check.Equal("", string.Join(" ", GuardChecker.Check(code)), $"What has no guard in {source}");
        string text = code.ToString();
        IrModule again = IrModule.Read(text);
        Check.EqualText(text, again.ToString(), $"The text of {source}");
        Check.Equal("", string.Join(" ", again.FindProblems()), $"What the verifier says about the text of {source}");
        return again;
    }

    /// <summary>Runs a shader that writes to <c>o</c>, and finds <c>0, 1, 2, …</c> in <c>i</c>.</summary>
    /// <param name="declarations">What is in front of the function.</param>
    /// <returns>The first numbers in <c>o</c>.</returns>
    private static string Run(string declarations, string body, int count, string constants = "", string size = "1", uint groups = 1)
    {
        string source = $"@group(0) @binding(0) var<storage, read_write> o : array<i32>; @group(0) @binding(1) var<storage> i : array<i32, 8>; {declarations} "
            + $"@compute @workgroup_size({size}) fn main(@builtin(global_invocation_id) id : vec3u) {{ {body} }}";

        // With guards, it has to do the same.
        string[] results = [.. new[] { IrRisks.All, IrRisks.None }.Select(handled =>
        {
            byte[] output = new byte[256], input = MemoryMarshal.AsBytes<int>(Enumerable.Range(0, 8).ToArray()).ToArray();
            new IrMachine(Lower(source, constants, handled), (0, 0, output), (0, 1, input)).Dispatch(groups);
            return string.Join(", ", MemoryMarshal.Cast<byte, int>(output)[..count].ToArray());
        })];
        Check.Equal(results[0], results[1], $"What guards make of \"{body}\"");
        return results[0];
    }

    /// <summary>Checks what some shaders write.</summary>
    /// <param name="declarations">What is in front of each of them.</param>
    private static void CheckNumbers(string declarations, params (string Expected, string Body)[] shaders)
    {
        foreach ((string expected, string body) in shaders)
            Check.Equal(expected, Run(declarations, body, expected.Count(character => character == ',') + 1), $"What \"{body}\" writes");
    }

    private static void TypesAreTranslated()
    {
        string[] scalars = ["i32", "u32", "f32", "f16", "bool"], floats = ["f32", "f16"], channels = ["f32", "i32", "u32"];
        int[] sizes = [2, 3, 4];
        (string Source, string Expected)[] others =
        [
            ("S", "$S"), ("array<S, 7>", "array<$S, 7>"), ("array<array<vec3<f32>, 2>, 3>", "array<array<vec3<f32>, 2>, 3>"), ("array<vec3<f16>, 3>", "array<vec3<f16>, 3>"), ("ptr<function, i32>", "ptr<function, i32, read_write>"), ("ptr<private, S>", "ptr<private, $S, read_write>"),
            ("ptr<workgroup, atomic<i32>>", "ptr<workgroup, atomic<i32>, read_write>"), ("ptr<uniform, mat3x2<f32>>", "ptr<uniform, mat3x2<f32>, read>"), ("ptr<storage, array<atomic<u32>>, read_write>", "ptr<storage, array<atomic<u32>>, read_write>"), ("ptr<storage, buffer>", "ptr<storage, buffer, read>"),
            ("ptr<storage, buffer<64>, read_write>", "ptr<storage, buffer<64>, read_write>"), ("ptr<immediate, vec2<u32>>", "ptr<immediate, vec2<u32>, read>"), ("sampler", "sampler"), ("sampler_comparison", "sampler_comparison"), ("texture_external", "texture_2d<f32>"),
        ];
        string[] same =
        [
            .. scalars, .. scalars.SelectMany(scalar => sizes.Select(size => $"vec{size}<{scalar}>")), .. floats.SelectMany(scalar => sizes.SelectMany(columns => sizes.Select(rows => $"mat{columns}x{rows}<{scalar}>"))),
            .. new[] { "1d", "2d", "2d_array", "3d", "cube", "cube_array", "multisampled_2d" }.SelectMany(name => channels.Select(channel => $"texture_{name}<{channel}>")), .. new[] { "2d", "2d_array", "cube", "cube_array", "multisampled_2d" }.Select(name => $"texture_depth_{name}"),
            .. new[] { "1d", "2d", "2d_array", "3d" }.SelectMany(name => new[] { "rgba8unorm, write", "r32uint, read_write", "rgba32sint, read" }.Select(rest => $"texture_storage_{name}<{rest}>")),
        ];
        const string structure = "struct T { a : f32, @align(16) b : vec2<u32> } struct S { a : vec2<f16>, @size(44) b : T, c : array<mat2x3<f32>, 2> }";
        foreach ((string source, string expected) in same.Select(name => (name, name)).Concat(others))
        {
            ShaderModule module = ShaderModule.Read($"enable f16; {structure} fn f(x : {source}) {{ }}", (Extensions)~0);
            Check.Equal("", string.Join(" ", module.Problems), $"What is wrong with a parameter of the type {source}");
            WgslType type = module.Order.OfType<FunctionDeclaration>().Single().Parameters[0].ResolvedType!;
            var map = new TypeMap();
            IrType found = map.Get(type);
            Check.Equal((expected, (uint)type.Alignment, (uint?)type.ByteSize), (found.ToString(), found.Alignment, found.Size), $"What becomes of {source}, with its alignment and its size");

            // The verifier needs the way back. It does not get the attributes of structures again, but it does not lose where their members are.
            if (source != "texture_external" && !expected.Contains('$', StringComparison.Ordinal))
                Check.Equal(type, map.Find(found), $"What {expected} comes from");
            var back = new TypeMap();
            Check.Equal(found, back.Get(back.Find(found)), $"The type {expected} after the way back and forth");
        }

        // Some functions give two values at once.
        foreach ((string call, string expected) in new[]
                 {
                     ("frexp(x)", "__frexp_result_f32 align 4 size 8 {\n  fract : f32 at 0\n  exp : i32 at 4"), ("frexp(vec3(x))", "__frexp_result_vec3_f32 align 16 size 32 {\n  fract : vec3<f32> at 0\n  exp : vec3<i32> at 16"),
                     ("frexp(f16(x))", "__frexp_result_f16 align 4 size 8 {\n  fract : f16 at 0\n  exp : i32 at 4"), ("modf(vec3(f16(x)))", "__modf_result_vec3_f16 align 8 size 16 {\n  fract : vec3<f16> at 0\n  whole : vec3<f16> at 8"),
                     ("modf(vec2(x))", "__modf_result_vec2_f32 align 8 size 16 {\n  fract : vec2<f32> at 0\n  whole : vec2<f32> at 8"),
                 })
        {
            string text = Lower($"enable f16; var<private> x = 1f; var<private> b : bool; @compute @workgroup_size(1) fn main() {{ let r = {call}; b = all(r.fract == r.fract); }}").ToString();
            Check.True(text.Contains($"struct ${expected}\n}}\n", StringComparison.Ordinal), $"{call} gives the structure {expected}: {text}");
        }
    }

    private static void StatementsAreWrittenOut()
    {
        const string declarations = "enable f16; var<private> x : i32; var<private> v : vec3i; var<private> a : array<i32, 4>; var<private> m : mat2x2f; var<private> b : bool; var<immediate> c : vec4i; fn f(n : i32) -> i32 { return n; } fn g() { }";
        foreach ((string body, string expected) in new[]
                 {
                     ("x = 1;", "store private @x, 1i"),
                     ("x = x;", "%1 : i32 = load private @x\nstore private @x, %1"),
                     ("x += 2;", "%1 : i32 = load private @x\n%2 : i32 = %1 + 2i\nstore private @x, %2"),
                     ("x--;", "%1 : i32 = load private @x\n%2 : i32 = %1 - 1i\nstore private @x, %2"),
                     ("a[x] = 3;", "%1 : i32 = load private @x\n%2 : ptr<private, i32, read_write> = access @a, %1\nstore private %2, 3i"),
                     ("a[1] *= a[2];", "%1 : ptr<private, i32, read_write> = access @a, 1i\n%2 : i32 = load private %1\n%3 : ptr<private, i32, read_write> = access @a, 2i\n%4 : i32 = load private %3\n%5 : i32 = %2 * %4\nstore private %1, %5"),
                     ("v.y = 4;", "%1 : ptr<private, i32, read_write> = access @v, 1u\nstore private %1, 4i"),
                     ("v.zx = vec2(5, 6);", "%1 : vec3<i32> = load private @v\n%2 : i32 = extract %1, 1\n%3 : vec3<i32> = construct 6i, %2, 5i\nstore private @v, %3"),
                     ("v *= 2;", "%1 : vec3<i32> = load private @v\n%2 : vec3<i32> = %1 * vec3<i32>(2i, 2i, 2i)\nstore private @v, %2"),
                     ("m = 2 * m;", "%1 : mat2x2<f32> = load private @m\n%2 : mat2x2<f32> = %1 * 2f\nstore private @m, %2"),
                     ("let n = x; x = n;", "%n : i32 = load private @x\nstore private @x, %n"),
                     ("var n = 1; var k : vec2i; n = k.y;", "%n : ptr<function, i32, read_write> = var 1i\n%k : ptr<function, vec2<i32>, read_write> = var zero<vec2<i32>>\n%1 : ptr<function, i32, read_write> = access %k, 1u\n%2 : i32 = load function %1\nstore function %n, %2"),
                     ("let p = &a[2]; *p = 1;", "%p : ptr<private, i32, read_write> = access @a, 2i\nstore private %p, 1i"),
                     ("g(); _ = f(7);", "call @g()\n%1 : i32 = call @f(7i)"),
                     ("x = -(~x);", "%1 : i32 = load private @x\n%2 : i32 = complement %1\n%3 : i32 = negate %2\nstore private @x, %3"),

                     // Each component has a condition of its own, and each column of a matrix is converted by itself.
                     ("v = select(v, v.zyx, b);", "%1 : vec3<i32> = load private @v\n%2 : vec3<i32> = load private @v\n%3 : vec3<i32> = swizzle %2, 2, 1, 0\n%4 : bool = load private @b\n%5 : vec3<bool> = construct %4, %4, %4\n%6 : vec3<i32> = select(%1, %3, %5)\nstore private @v, %6"),
                     ("m[0] = mix(m[0], m[1], 0.5);", """
                         %1 : ptr<private, vec2<f32>, read_write> = access @m, 0i
                         %2 : ptr<private, vec2<f32>, read_write> = access @m, 0i
                         %3 : vec2<f32> = load private %2
                         %4 : ptr<private, vec2<f32>, read_write> = access @m, 1i
                         %5 : vec2<f32> = load private %4
                         %6 : vec2<f32> = mix(%3, %5, vec2<f32>(0.5f, 0.5f))
                         store private %1, %6
                         """),
                     ("m = mat2x2f(mat2x2h(m));", """
                         %1 : mat2x2<f32> = load private @m
                         %2 : vec2<f32> = extract %1, 0
                         %3 : vec2<f16> = convert %2
                         %4 : vec2<f32> = extract %1, 1
                         %5 : vec2<f16> = convert %4
                         %6 : vec2<f32> = convert %3
                         %7 : vec2<f32> = convert %5
                         %8 : mat2x2<f32> = construct %6, %7
                         store private @m, %8
                         """),

                     // Behind a pointer to what nobody can write, letters take a value.
                     ("let p = &c; v = p.zyx;", "%1 : vec4<i32> = load immediate @c\n%2 : vec3<i32> = swizzle %1, 2, 1, 0\nstore private @v, %2"),

                     // What is known is calculated already.
                     ("let k = vec3i(1, 2, 3); v = k.zyx;", "store private @v, vec3<i32>(3i, 2i, 1i)"), ("let k = vec3i(1, 2, 3); x = k.y + vec3(x).z;", "%1 : i32 = load private @x\n%2 : i32 = 2i + %1\nstore private @x, %2"),
                     ("v = vec3(x, 1, 2).zyx;", "%1 : i32 = load private @x\n%2 : vec3<i32> = construct 2i, 1i, %1\nstore private @v, %2"), ("b = true && b;", "%1 : bool = load private @b\nstore private @b, %1"), ("b = false || (false && b);", "store private @b, false"),

                     // A branch gives its value to a variable.
                     ("if x == 1 && x == 2 { x = 3; }", """
                         %1 : i32 = load private @x
                         %2 : bool = %1 == 1i
                         %3 : ptr<function, bool, read_write> = var %2
                         if %2 {
                           %4 : i32 = load private @x
                           %5 : bool = %4 == 2i
                           store function %3, %5
                         }
                         %6 : bool = load function %3
                         if %6 {
                           store private @x, 3i
                         }
                         """),
                     ("if x == 1 || x == 2 { x = 3; }", """
                         %1 : i32 = load private @x
                         %2 : bool = %1 == 1i
                         %3 : ptr<function, bool, read_write> = var %2
                         if %2 {
                         } else {
                           %4 : i32 = load private @x
                           %5 : bool = %4 == 2i
                           store function %3, %5
                         }
                         %6 : bool = load function %3
                         if %6 {
                           store private @x, 3i
                         }
                         """),
                     ("if x == 1 { return; } else if x == 2 { x = 3; } else { x = 4; }", """
                         %1 : i32 = load private @x
                         %2 : bool = %1 == 1i
                         if %2 {
                           return
                         } else {
                           %3 : i32 = load private @x
                           %4 : bool = %3 == 2i
                           if %4 {
                             store private @x, 3i
                           } else {
                             store private @x, 4i
                           }
                         }
                         """),
                     ("switch x { case 1, default, 2: { g(); } case 3, -4 { return; } }", """
                         %1 : i32 = load private @x
                         switch %1 {
                           case 3, -4 {
                             return
                           }
                           default {
                             call @g()
                           }
                         }
                         """),
                     ("for (var n = 0; n < 3; n++) { if n == x { continue; } g(); }", """
                         %n : ptr<function, i32, read_write> = var 0i
                         loop {
                           %1 : i32 = load function %n
                           %2 : bool = %1 < 3i
                           if %2 {
                           } else {
                             break
                           }
                           %3 : i32 = load function %n
                           %4 : i32 = load private @x
                           %5 : bool = %3 == %4
                           if %5 {
                             continue
                           }
                           call @g()
                         } continuing {
                           %6 : i32 = load function %n
                           %7 : i32 = %6 + 1i
                           store function %n, %7
                         }
                         """),
                     ("while x < 3 { x++; }", """
                         loop {
                           %1 : i32 = load private @x
                           %2 : bool = %1 < 3i
                           if %2 {
                           } else {
                             break
                           }
                           %3 : i32 = load private @x
                           %4 : i32 = %3 + 1i
                           store private @x, %4
                         }
                         """),
                     ("loop { let n = x; if n == 1 { continue; } g(); continuing { x = n; break if x == 5; } }", """
                         loop {
                           %n : i32 = load private @x
                           %1 : bool = %n == 1i
                           if %1 {
                             continue
                           }
                           call @g()
                         } continuing {
                           store private @x, %n
                           %2 : i32 = load private @x
                           %3 : bool = %2 == 5i
                           break if %3
                         }
                         """),

                     // Where no way leads, nothing is left. The specification asks that for functions with a result.
                     ("if x == 1 { return; } else { return; } g();", "%1 : i32 = load private @x\n%2 : bool = %1 == 1i\nif %2 {\n  return\n} else {\n  return\n}\nunreachable"),
                     ("loop { if x == 1 { return; } g(); } g();", "loop {\n  %1 : i32 = load private @x\n  %2 : bool = %1 == 1i\n  if %2 {\n    return\n  }\n  call @g()\n}\nunreachable"),
                     ("loop { return; g(); continuing { g(); } } g();", "loop {\n  return\n} continuing {\n  unreachable\n}\nunreachable"),
                     ("switch x { case 1 { return; } default { loop { break; } return; } } g();", """
                         %1 : i32 = load private @x
                         switch %1 {
                           case 1 {
                             return
                           }
                           default {
                             loop {
                               break
                             } continuing {
                               unreachable
                             }
                             return
                           }
                         }
                         unreachable
                         """),
                     ("{ { x = 1; } const c = 2; const_assert c == 2; ; x = c; }", "store private @x, 1i\nstore private @x, 2i"),
                 })
        {
            string text = Lower($"{declarations} @compute @workgroup_size(1) fn main() {{ {body} }}").ToString(), last = text[(text.LastIndexOf("fn @main", StringComparison.Ordinal) + 1)..];
            string found = string.Join('\n', last.Split('\n')[1..^2].Select(line => line[2..]));

            // At its end, the function returns, unless no way leads there.
            bool isOpen = !expected.EndsWith("unreachable", StringComparison.Ordinal);
            Check.EqualText(expected.ReplaceLineEndings("\n") + (isOpen ? "\nreturn" : ""), found, $"What becomes of \"{body}\"");
        }

        Check.EqualText("fragment @main\n\nfn @main() {\n  discard\n  return\n}\n", Lower("@fragment fn main() { discard; }").ToString(), "What becomes of 'discard'");
    }

    // A function that writes down that it was called, and gives back what it gets.
    private const string Noting = "var<private> at : i32 = 8; fn n(x : i32) -> i32 { o[at] = x; at++; return x; } fn t(x : i32) -> bool { return n(x) > 0; } var<private> k : i32;";

    private static void OrderIsKept()
    {
        foreach ((string notes, string body) in new[]
                 {
                     ("1, 2, 3, 0", "_ = n(1) + n(2) * n(3);"), ("1, 2, 3, 0", "_ = vec3(n(1), vec2(n(2), n(3)));"), ("1, 2, 3, 0", "_ = array(n(1), n(2), n(3));"), ("1, 2, 3, 0", "_ = select(n(1), n(2), t(3));"), ("1, 2, 0", "_ = max(n(1), n(2));"),
                     ("3, 1, 2, 0", "_ = (n(3) + n(1)) * n(2);"), ("2, 1, 3, 0", "_ = n(n(2) + n(1));"), ("1, 2, 3, 0", "_ = n(1) == n(2) || n(3) == 3;"), ("1, 5, 2, 0", "_ = array(n(1), n(5))[n(2) - 2];"),

                     // The place comes before the value, and both only once.
                     ("1, 2, 0", "var a : array<i32, 4>; a[n(1)] = n(2);"), ("1, 2, 0", "var a : array<i32, 4>; a[n(1)] += n(2);"), ("1, 0", "var a : array<i32, 4>; a[n(1)]++;"), ("0, 1, 2, 0", "var a : array<vec4i, 4>; a[n(0)][n(1)] -= n(2);"),
                     ("1, 2, 0", "var a : array<vec4i, 4>; a[n(1)].zx = vec2(n(2));"), ("1, 2, 0", "var a : array<vec4i, 4>; a[n(1)].zx *= n(2);"), ("1, 2, 3, 0", "let p = &o[n(1)]; *p = n(2); _ = n(3);"),

                     // The right side only where it can still decide.
                     ("1, 2, 0", "_ = t(1) && t(2);"), ("0, 0, 0", "_ = t(0) && t(2);"), ("1, 0, 0", "_ = t(1) || t(2);"), ("0, 2, 0", "_ = t(0) || t(2);"), ("1, 0, 3, 0", "_ = (t(1) && t(0)) || t(3);"), ("0, 3, 0", "_ = (t(0) && t(2)) || t(3);"),
                     ("1, 2, 0", "_ = t(1) & t(2);"), ("0, 2, 0", "_ = t(0) & t(2);"), ("1, 2, 0", "_ = t(1) | t(2);"), ("0, 1, 5, 0", "if t(0) { _ = n(9); } else if t(1) { _ = n(5); } else if t(2) { }"),

                     // Known values decide before the shader runs.
                     ("2, 0", "_ = true && t(2);"), ("0, 0", "_ = false && t(2);"), ("2, 0", "_ = false || t(2);"), ("0, 0", "_ = true || t(2);"), ("1, 0", "const c = true; _ = c && (c || t(5)) && t(1);"),
                     ("3, 1, 2, 3, 0", "switch n(3) { case 3 { _ = n(1); _ = n(2); } default { } } _ = n(3);"), ("7, 0, 1, 2, 0", "for (var j = n(7) - 7; j < 3; j++) { _ = n(j); }"),
                     ("1, 5, 2, 1, 5, 2, 0", "var j = 0; while t(1 - j / 2) { _ = n(5); j += n(2) - 1; if j == 2 { break; } }"),
                 })
            Check.Equal(notes, string.Join(", ", Run(Noting, body, 64).Split(", ").Skip(8).Take(notes.Split(", ").Length)), $"The order in \"{body}\"");

        // A value comes from memory when it is its turn.
        const string changing = "var<private> g = 1; fn put(x : i32) -> i32 { g = x; return 2; } var<private> v = vec3i(1, 2, 3); fn puts() -> vec2i { v = vec3i(7, 8, 9); return vec2i(1); }";
        CheckNumbers(changing,
            ("3, 10", "o[0] = g + put(10); o[1] = g;"), ("12", "o[0] = put(10) + g;"), ("3", "g += put(10); o[0] = g;"), ("2", "g = put(10); o[0] = g;"), ("11", "let old = g; _ = put(10); o[0] = old + g;"), ("2, 8, 4", "v.xz += puts(); o[0] = v.x; o[1] = v.y; o[2] = v.z;"),
            ("1, 8, 1", "v.xz = puts(); o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("1, 2, 3", "let old = v; _ = puts(); o[0] = old.x; o[1] = old.y; o[2] = old.z;"), ("0, 5", "var a : array<i32, 3>; let p = &a[g]; g = 2; *p = 5; o[0] = a[2]; o[1] = a[1];"),
            ("10, 1", "var a = array(1, 2); let b = a; a[0] = 10; o[0] = a[0]; o[1] = b[0];"), ("1", "var a = array(1, 2); let b = a; a[0] = 10; o[0] = b[i[0]];"), ("10", "var a = array(1, 2); let b = &a; a[0] = 10; o[0] = b[i[0]];"));
    }

    private static void ControlGoesItsWay()
    {
        CheckNumbers("fn f(x : i32) -> i32 { for (var j = 0; ; j++) { switch j { case 3 { return j * x; } default { continue; } } } } fn g(x : i32) -> i32 { loop { if x > 1 { return 1; } else { return 2; } } } fn h(x : i32) -> i32 { switch x { case 1 { return 5; } default { } } return 6; }",
            ("0, 1, 3, 4, 0", "var n = 0; for (var j = 0; j < 5; j++) { if j == 2 { continue; } o[n] = j; n++; }"), ("0, 1, 0", "for (var j = 0; j < 5; j++) { if j == 2 { break; } o[j] = j; }"),
            ("3, 2", "var c = 0; var d = 0; for (var j = 0; j < 3; j++) { for (var k = 0; k < 3; k++) { if k == 1 { break; } c++; } if j == 0 { continue; } d++; } o[0] = c; o[1] = d;"),
            ("1, 1, 1", "for (var j = 0; j < 3; j++) { var c : i32; c++; o[j] = c; }"), ("0, 1, 3, 6", "var c = 0; for (var j = 0; j < 4; j++) { c += j; o[j] = c; }"), ("5", "var j = 0; loop { if j == 5 { break; } j++; } o[0] = j;"),
            ("15", "var j = 0; loop { let was = j; j++; continuing { j += was; break if j >= 10; } } o[0] = j;"), ("1, 2, 0", "var j = 0; loop { j++; if j == 3 { break; } o[j - 1] = j; }"), ("0, 0", "while false { o[0] = 1; } for (; false; ) { o[1] = 1; }"),
            ("4, 2", "var j = 0; var c = 0; loop { j++; if j % 2 == 0 { continue; } c++; continuing { if j == 4 { o[1] = c; } break if j == 4; } } o[0] = j;"),

            // A break belongs to the innermost loop or switch, and a continue to the innermost loop.
            ("3, 3", "var c = 0; for (var j = 0; j < 3; j++) { switch j { default { c++; break; } } o[1]++; } o[0] = c;"), ("3, 1", "var c = 0; for (var j = 0; j < 3; j++) { c++; switch j { case 1 { } default { continue; } } o[1]++; } o[0] = c;"),
            ("10, 20, 30, 20", "for (var j = 0; j < 4; j++) { switch i[j] { case 0 { o[j] = 10; } case 2 { o[j] = 30; } case 1, default { o[j] = 20; } } }"), ("1, 2, 3", "for (var j = -1; j < 2; j++) { switch j { case -1 { o[j + 1] = 1; } case 1 { o[j + 1] = 3; } default { o[j + 1] = 2; } } }"),
            ("7, 8", "switch u32(i[0]) - 1 { case 4294967295u { o[0] = 7; } default { } } switch i[1] { default { o[1] = 8; } }"), ("21, 1, 2, 5, 6", "o[0] = f(7); o[1] = g(i[2]); o[2] = g(i[1]); o[3] = h(i[1]); o[4] = h(i[2]);"),
            ("1, 0", "o[0] = 1; if i[1] == 1 { return; } o[1] = 1;"), ("1, 0", "o[0] = 1; loop { loop { if i[1] == 1 { return; } } } o[1] = 1;"));

        // There can be any number of conditions in a row. Each of these has an answer of its own, and the last one is for all others.
        foreach ((int length, int depth) in new[] { (1, 0), (2, 0), (62, 0), (63, 0), (64, 0), (65, 0), (200, 0), (1000, 0), (3, 62), (3, 63), (3, 64), (70, 120) })
        {
            string chain = string.Join(" else ", Enumerable.Range(0, length).Select(j => $"if x == {j} {{ r = {j + 100}; }}")) + " else { r = -1; }", ends = string.Join(" else ", Enumerable.Range(0, length).Select(j => $"if x == {j} {{ return {j + 100}; }}"));
            string open = string.Concat(Enumerable.Repeat("if true { ", depth)), close = string.Concat(Enumerable.Repeat("} ", depth));
            int[] asked = [0, length / 2, Math.Max(length - 2, 0), length - 1, length];
            string questions = string.Concat(asked.Select((x, j) => $"o[{2 * j}] = f({x} + i[0]); o[{2 * j + 1}] = g({x} + i[0]); "));
            Check.Equal(string.Join(", ", asked.SelectMany(x => x < length ? [x + 100, x + 100] : new[] { -1, -2 })),
                Run($"fn f(x : i32) -> i32 {{ var r = 0; {open}{chain}{close} return r; }} fn g(x : i32) -> i32 {{ {open}{ends} else {{ return -2; }} {close}{(depth == 0 ? "" : "return 0;")} }}", questions, 2 * asked.Length), $"The answers of {length} conditions in {depth} blocks");
        }

        // Without such a row, nothing is cut, however deep it is.
        string nested = Lower($"var<private> x = 1; @compute @workgroup_size(1) fn main() {{ {string.Concat(Enumerable.Repeat("if x == 1 { ", 100))}x = 2;{string.Concat(Enumerable.Repeat(" }", 100))} }}").ToString();
        Check.Equal((100, 0), (nested.Split("if %").Length - 1, nested.Split(" = var ").Length - 1), "Conditions and variables in a shader with 100 conditions in each other");

        // No condition is asked behind the right one, even if the chain was cut in between.
        string asking = string.Join(" else ", Enumerable.Range(0, 150).Select(j => $"if ask({j}) == x {{ r = {j}; }}"));
        foreach (int x in new[] { 0, 1, 63, 64, 100, 149, 150 })
            Check.Equal($"{Math.Min(x + 1, 150)}, {(x < 150 ? x : -5)}", Run("var<private> c = 0; fn ask(j : i32) -> i32 { c++; return j; }", $"let x = i[0] + {x}; var r = -5; {asking} o[0] = c; o[1] = r;", 2), $"How many of 150 conditions are asked for {x}");
    }

    private static void MemoryChangesInParts()
    {
        const string declarations = """
            struct S { a : i32, b : vec3i, c : array<vec2i, 2> }
            var<private> s : S; var<private> m : mat3x2f; var<private> g = 5; var<workgroup> w : array<S, 2>;
            fn add(p : ptr<function, i32>, x : i32) { *p += x; }
            fn fill(p : ptr<private, S>) { (*p).a = 3; p.b.y = 4; p.c[1] = vec2i(5, 6); let q = &p.c; (*q)[0].x = 7; q[0].y = 8; }
            fn sum(p : ptr<workgroup, array<S, 2>>, n : i32) -> i32 { let x = (*p)[n]; return x.a + x.b.z + p[n].c[1].y; }
            fn change(x : S) -> S { var y = x; y.a = 9; return y; }
            """;
        CheckNumbers(declarations,
            ("3, 0, 4, 0, 7, 8, 5, 6", "fill(&s); o[0] = s.a; o[1] = s.b.x; o[2] = s.b.y; o[3] = s.b.z; o[4] = s.c[0].x; o[5] = s.c[0].y; o[6] = s.c[1].x; o[7] = s.c[1].y;"),
            ("6, 1", "var x = 1; let y = x; add(&x, 5); o[0] = x; o[1] = y;"), ("111, 0", "w[1].a = 1; w[1].b = vec3i(0, 0, 10); w[1].c[1].y = 100; o[0] = sum(&w, 1); o[1] = sum(&w, 0);"), ("9, 0, 2", "s.b.x = 2; let x = change(s); o[0] = x.a; o[1] = s.a; o[2] = x.b.x;"),

            // Components of vectors, in any order.
            ("3, 2, 1", "var v = vec3i(1, 2, 3); v.xz = v.zx; o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("2, 3, 1", "var v = vec3i(1, 2, 3); v = v.yzx; o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("1, 7, 3", "var v = vec3i(1, 2, 3); v.zyx[1] = 7; o[0] = v.x; o[1] = v.y; o[2] = v.z;"),
            ("7, 2, 3", "var v = vec3i(1, 2, 3); v.zyx[i[2]] = 7; o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("1, 2, 7", "var v = vec3i(1, 2, 3); v.zyx.x = 7; o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("1, 8, 7", "var v = vec3i(1, 2, 3); v.zyx.xy = vec2(7, 8); o[0] = v.x; o[1] = v.y; o[2] = v.z;"),
            ("7, 2, 9, 4", "var v = vec4i(1, 2, 3, 4); v.bgra[i[2]] = 7; v.ba.r = 9; o[0] = v.x; o[1] = v.y; o[2] = v.z; o[3] = v.w;"), ("3, 2, 1, 1", "let v = vec3i(i[1], i[2], i[3]); let u = v.zyxx; o[0] = u.x; o[1] = u.y; o[2] = u.z; o[3] = u.w;"),
            ("11, 2, 13", "var v = vec3i(1, 2, 3); v.zx += 10; o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("-9, 2, -17", "var v = vec3i(1, 2, 3); v.xz -= vec2(10, 20); o[0] = v.x; o[1] = v.y; o[2] = v.z;"), ("1, 3, 3", "var v = vec3i(1, 2, 3); v[i[1]]++; o[0] = v.x; o[1] = v.y; o[2] = v.z;"),

            ("4, 3, 1, 4", "let v = vec4i(1, 2, 3, i[4]); o[0] = v.a; o[1] = v.b; o[2] = v.rgba.r; var w = v; w.a += 0; o[3] = w.ba.g;"),

            // Columns of matrices.
            ("0, 0, 1, 7, 5, 6", "m[1] = vec2f(1, 2); m[i[1]].y = 7; m[2][0] = 5; m[i[2]][i[1]] = 6; for (var j = 0; j < 6; j++) { o[j] = i32(m[j / 2][j % 2]); }"), ("2, 4, 6", "m = mat3x2f(1, 2, 3, 4, 5, 6); m *= 2; o[0] = i32(m[0].x); o[1] = i32(m[0].y); o[2] = i32(m[1].x);"),

            // Inner names hide others only as long as they are there.
            ("5, 1, 2, 1, 5", "o[0] = g; { var g = 1; o[1] = g; { let g = g + 1; o[2] = g; } o[3] = g; } o[4] = g;"), ("0, 1, 9", "let j = 9; for (var j = 0; j < 2; j++) { o[j] = j; } o[2] = j;"),
            ("1, 0", "var t = array<bool, 2>(false, true); t[i[1]] = !t[i[0]]; o[0] = select(0, 1, t[1]); o[1] = select(0, 1, t[0]);"));

        // In a buffer, each part is where its type says.
        IrModule code = Lower("enable f16; struct S { a : u32, @align(16) b : u32, c : mat2x3f, d : vec2<f16>, e : array<vec3u, 2> } @group(3) @binding(9) var<storage, read_write> s : S; @compute @workgroup_size(1) fn main() { s.a = 1; s.b = 2; s.c[1].y = 1; s.d.y = 1; s.e[1].z = 6; }");
        byte[] bytes = new byte[112];
        new IrMachine(code, (3, 9, bytes)).Dispatch();
        Check.Equal("0: 1, 16: 2, 52: 1065353216, 64: 1006632960, 104: 6", string.Join(", ", MemoryMarshal.Cast<byte, uint>(bytes).ToArray().Index().Where(pair => pair.Item != 0).Select(pair => $"{pair.Index * 4}: {pair.Item}")), "What is at which offset");
    }

    private static void ValuesAreCalculated()
    {
        CheckNumbers("",
            ("9, 5, 14, 3, 1, 2, 7, 5, 28, 1", "let a = i[7]; let b = i[2]; o[0] = a + b; o[1] = a - b; o[2] = a * b; o[3] = a / b; o[4] = a % b; o[5] = a & b; o[6] = a | b; o[7] = a ^ b; o[8] = a << u32(b); o[9] = a >> u32(b);"),
            ("0, 1, 0, 0, 1, 1", "let a = i[7]; let b = i[2]; o[0] = i32(a == b); o[1] = i32(a != b); o[2] = i32(a < b); o[3] = i32(a <= b); o[4] = i32(a > b); o[5] = i32(a >= b);"), ("-7, -8, 1, 0", "let a = i[7]; o[0] = -a; o[1] = ~a; o[2] = i32(!(a == 0)); o[3] = i32(!(a == 7));"),
            ("1, 0, 1, 1, 0", "let t = i[1] == 1; let f = i[1] == 2; o[0] = i32(t & t); o[1] = i32(t & f); o[2] = i32(t | f); o[3] = i32(t != f); o[4] = i32(t == f);"), ("-4, 2147483644, -1, 1", "let a = -i[7]; o[0] = a >> 1; o[1] = i32(u32(a) >> 1); o[2] = a % 2; o[3] = i32(u32(a) % 2);"),
            ("1, 0", "let a = -i[1]; o[0] = i32(u32(a) > 5); o[1] = i32(a > 5);"),
            ("1, 1, 0, 0", "let a = i[3]; let b = i[2] + 1; o[0] = i32(a <= b); o[1] = i32(a >= b); o[2] = i32(a < b); o[3] = i32(a > b);"),

            // A number goes with each component, on both sides.
            ("6, 7, 3, 2", "let v = vec2(i[7], i[7] + 1); let u = v - 1; let w = 10 - v; o[0] = u.x; o[1] = u.y; o[2] = w.x; o[3] = w.y;"), ("3, 4, 2, 1", "let v = vec2(i[7], i[7] + 1); let u = v / 2; let w = 16 / v; o[0] = u.x; o[1] = u.y; o[2] = w.x; o[3] = w.y / 2;"),
            ("1, 0, 2, 6", "let v = vec2(i[7], 2 * i[4]); let u = v % 2; let w = 30 % v; o[0] = u.x; o[1] = u.y; o[2] = w.x; o[3] = w.y;"), ("6, 15", "var v = vec2(i[2], i[5]); v *= 3; o[0] = v.x; o[1] = v.y;"), ("1, 0, 0", "let v = vec3(i[1], i[2], i[3]) == vec3(1, 1, 4); o[0] = i32(v.x); o[1] = i32(v.y); o[2] = i32(v.z);"),

            // Matrices. Their columns are (1, 2, 3) and (4, 5, 6).
            ("9, 12, 15", "let m = mat2x3f(f32(i[1]), 2, 3, 4, 5, 6); let v = m * vec2f(1, 2); o[0] = i32(v.x); o[1] = i32(v.y); o[2] = i32(v.z);"), ("14, 32", "let m = mat2x3f(f32(i[1]), 2, 3, 4, 5, 6); let v = vec3f(1, 2, 3) * m; o[0] = i32(v.x); o[1] = i32(v.y);"),
            ("9, 12, 15, 19, 26, 33", "let m = mat2x3f(f32(i[1]), 2, 3, 4, 5, 6); let n = m * mat2x2f(1, 2, 3, 4); for (var j = 0; j < 6; j++) { o[j] = i32(n[j / 3][j % 3]); }"), ("2, 12, 2, 12", "let m = mat2x3f(f32(i[1]), 2, 3, 4, 5, 6); let a = 2 * m; let b = m * 2; o[0] = i32(a[0].x); o[1] = i32(a[1].z); o[2] = i32(b[0].x); o[3] = i32(b[1].z);"),
            ("2, 12, 0, 0", "let m = mat2x3f(f32(i[1]), 2, 3, 4, 5, 6); let a = m + m; let b = m - m; o[0] = i32(a[0].x); o[1] = i32(a[1].z); o[2] = i32(b[0].x); o[3] = i32(b[1].z);"),

            // Conversions.
            ("1, 0, 1, 1, 0, 5", "o[0] = i32(bool(i[5])); o[1] = i32(bool(i[0])); o[2] = i32(bool(-0.5 * f32(i[1]))); o[3] = i32(bool(u32(i[2]))); o[4] = i32(bool(f32(i[0]))); o[5] = i32(5.9 + f32(i[0]));"), ("-1, 0, 1, 65535", "let a = u32(-i[1]); o[0] = i32(a); o[1] = i32(u32(f32(-i[1]))); o[2] = i32(f32(i[3] == 3)); o[3] = i32(u32(65535.5 + f32(i[0])));"),
            ("1, 0, 1, 5, 1, 1", "let b = vec3<bool>(vec3(i[5], i[0], -1)); let v = vec3i(b); o[0] = v.x; o[1] = v.y; o[2] = v.z; let f = vec2f(vec2(i[5], i[1])); o[3] = i32(f.x); o[4] = i32(f.y); let u = vec2u(vec2f(1.5) * f32(i[1])); o[5] = i32(u.y);"),
            ("1065353216, 3, -1, 5", "o[0] = bitcast<i32>(f32(i[1])); o[1] = bitcast<i32>(bitcast<u32>(i[3])); let v = bitcast<vec2i>(vec2u(u32(-i[1]), 5)); o[2] = v.x; o[3] = bitcast<vec2i>(v).y;"),

            // Values that are made of others.
            ("1, 2, 3, 4", "let v = vec4(vec2(i[1], i[2]), i[3], i[4]); o[0] = v.x; o[1] = v.y; o[2] = v.z; o[3] = v.w;"), ("1, 2, 3, 4", "let v = vec4(i[1], vec3(vec2(i[2], i[3]), i[4])); o[0] = v.x; o[1] = v.y; o[2] = v.z; o[3] = v.w;"), ("6, 6, 6", "let v = vec3(i[6]); o[0] = v.x; o[1] = v.y; o[2] = v.z;"),
            ("1, 2, 3, 4, 2", "let m = mat2x2f(f32(i[1]), 2, 3, 4); o[0] = i32(m[0][0]); o[1] = i32(m[0][1]); o[2] = i32(m[1][0]); o[3] = i32(m[1][1]); o[4] = i32(mat2x2f(m)[0].y);"), ("3, 4, 1, 2", "let m = mat2x2f(vec2f(f32(i[3]), 4), vec2f(1, 2)); o[0] = i32(m[0][0]); o[1] = i32(m[0][1]); o[2] = i32(m[1][0]); o[3] = i32(m[1][1]);"),
            ("5, 0, 7, 8", "let a = array<vec2i, 2>(vec2(i[5], 0), vec2(7, 8)); o[0] = a[0].x; o[1] = a[0].y; o[2] = a[1].x; o[3] = a[1].y;"), ("0, 0", "let a = array<vec2i, 2>(); let v = vec2f(); o[0] = a[1].y; o[1] = i32(v.x);"));
        CheckNumbers("struct S { a : i32, b : vec2i } fn make(x : i32) -> S { return S(x, vec2(x + 1, x + 2)); } alias t = S;", ("5, 6, 7, 1, 3", "let s = make(i[5]); o[0] = s.a; o[1] = s.b.x; o[2] = s.b.y; o[3] = t(i[1], vec2(2, 3)).a; o[4] = make(i[1]).b[1];"));

        // Numbers with 16 bits are only there if a module enables them.
        IrModule code = Lower("""
            enable f16; @group(0) @binding(0) var<storage, read_write> o : array<i32, 5>; @group(0) @binding(1) var<storage> h : vec2h;
            @compute @workgroup_size(1) fn main() { let m = mat2x2h(mat2x2f(f32(h.y), 0, 0, 1)); o = array(i32(h.x), i32(f32(h.x) * 2), i32(m[0].x), i32(mat2x2f(m)[1].y), i32(f16(i32(h.y)) - 1)); }
            """);
        byte[] output = new byte[20];
        new IrMachine(code, (0, 0, output), (0, 1, (byte[])[.. BitConverter.GetBytes((Half)1.5), .. BitConverter.GetBytes((Half)(-2))])).Dispatch();
        Check.Equal("1, 3, -2, 1, -3", string.Join(", ", MemoryMarshal.Cast<byte, int>(output).ToArray()), "What a shader with f16 writes");
    }

    private static void IndicesAreFound()
    {
        const string declarations = """
            struct S { a : i32, b : vec2i }
            const table = array(array(1, 2, 3), array(4, 5, 6)); const points = array(S(1, vec2(2, 3)), S(4, vec2(5, 6))); const columns = mat2x2f(1, 2, 3, 4);
            fn give() -> array<vec3i, 2> { return array(vec3(i[1], i[2], i[3]), vec3(i[4], i[5], i[6])); }
            fn pick(x : array<i32, 3>, n : i32) -> i32 { return x[n]; }
            """;
        CheckNumbers(declarations,
            ("6, 1", "o[0] = table[i[1]][i[2]]; o[1] = table[i[0]][i[0]];"), ("5, 3, 6", "o[0] = table[1][i[1]]; o[1] = table[i[0]][2]; let row = table[i[1]]; o[2] = row[i[2]];"), ("5, 4, 3", "o[0] = points[i[1]].b.x; o[1] = points[i[1]].a; o[2] = points[i[0]].b[i[1]];"),
            ("3, 2, 4", "o[0] = i32(columns[i[1]].x); o[1] = i32(columns[0][i[1]]); o[2] = i32(columns[u32(i[1])][i[1]]);"), ("7, 9", "o[0] = vec3(7, 8, 9)[i[0]]; o[1] = vec3(7, 8, 9)[u32(i[2])];"), ("6, 2", "o[0] = give()[i[1]][i[2]]; let x = give(); o[1] = x[i[0]].y;"),
            ("3, 1", "let v = vec3(i[1], i[2], i[3]); o[0] = v[i[2]]; o[1] = v[i[0]];"), ("5, 4", "o[0] = pick(table[1], i[1]); o[1] = pick(array(i[4], i[5], i[6]), i[0]);"), ("4, 1", "let m = mat2x2f(f32(i[1]), 2, 3, 4); o[0] = i32(m[i[1]][i[1]]); o[1] = i32(m[i[0]].x);"),

            // A copy is made once, where the value comes from, and not where the index is.
            ("1, 2, 3", "for (var j = 0; j < 3; j++) { let a = array(i[1], i[2], i[3]); for (var k = 0; k < 3; k++) { if k == j { o[j] = a[k]; } } }"), ("2, 4", "var j = 0; loop { let a = array(j, j + 2); j++; continuing { o[a[0]] = a[i[1]]; break if j == 2; } } o[1] += 1;"),

            // An index that is known, but too large, is no mistake if it comes from here. Then it leads to the last part.
            ("3, 3, 3, 6", "let n = 9; let m = -1; let a = array(i[1], i[2], i[3]); var b = a; o[0] = a[n]; o[1] = b[n]; o[2] = a[m]; o[3] = table[n][n];"), ("1, 2, 9", "let n = 9u; var v = vec3i(1, 2, 3); v[n] = 9; o[0] = v.x; o[1] = v.y; o[2] = v.z;"),
            ("3, 3, 2, 5", "let n = 3; let a = array(i[1], i[2], i[3]); var b = a; o[0] = a[n]; o[1] = b[n]; let m = 1; o[2] = a[m]; o[3] = table[m][m];"));

        // Each constant is in memory only once, and only if somebody needs that.
        string text = Lower("const a = array(1, 2); const b = array(a, a); @group(0) @binding(0) var<storage, read_write> o : array<i32, 4>; @compute @workgroup_size(1) fn main() { o[0] = a[o[0]] + a[o[1]]; o[1] = b[1][0] + vec2(1)[o[2]]; }").ToString();
        Check.Equal("var @o : ptr<storage, array<i32, 4>, read_write> at 0, 0, var @1 : ptr<private, array<i32, 2>, read> = #1, var @2 : ptr<private, vec2<i32>, read> = vec2<i32>(1i, 1i)", string.Join(", ", text.Split('\n').Where(line => line.StartsWith("var", StringComparison.Ordinal))), "The variables of a shader with two tables");
        foreach ((string body, string expected) in new[]
                 {
                     // Of a table, only the part is read that somebody needs, and a value is copied only once.
                     ("o = b[o][1][o];", "%1 : i32 = load storage @o\n%2 : ptr<private, array<array<i32, 2>, 2>, read> = access @1, %1\n%3 : ptr<private, array<i32, 2>, read> = access %2, 1u\n%4 : i32 = load storage @o\n%5 : ptr<private, i32, read> = access %3, %4\n%6 : i32 = load private %5\nstore storage @o, %6"),
                     ("let v = vec2(o); o = v[o] + v[o];", "%1 : i32 = load storage @o\n%v : vec2<i32> = construct %1, %1\n%v_2 : ptr<function, vec2<i32>, read_write> = var %v\n%2 : i32 = load storage @o\n%3 : ptr<function, i32, read_write> = access %v_2, %2\n%4 : i32 = load function %3\n"
                         + "%5 : i32 = load storage @o\n%6 : ptr<function, i32, read_write> = access %v_2, %5\n%7 : i32 = load function %6\n%8 : i32 = %4 + %7\nstore storage @o, %8"),
                 })
        {
            string found = Lower($"const a = array(array(1, 2), array(3, 4)); const b = array(a, a); @group(0) @binding(0) var<storage, read_write> o : i32; @compute @workgroup_size(1) fn main() {{ {body} }}").ToString();
            Check.EqualText($"{expected}\nreturn", string.Join('\n', found[found.IndexOf("fn @main", StringComparison.Ordinal)..].Split('\n')[1..^2].Select(line => line[2..])), $"What becomes of \"{body}\"");
        }

        Check.Equal(0, Lower("const a = array(1, 2); @fragment fn main(@location(0) @interpolate(flat) n : i32) { let b = a[1] + n; }").Variables.Count, "The variables of a shader that knows all its indices");
    }

    private static void FunctionsAreWrittenOut()
    {
        CheckNumbers("var<private> g : vec2i; struct S { a : vec4u, b : array<u32> } @group(1) @binding(0) var<storage, read_write> n : atomic<u32>;",
            ("3, 2, 1, 2", "let x = frexp(f32(i[6])); o[0] = x.exp; o[1] = i32(x.fract * 3); let y = modf(f32(i[3]) / 2); o[2] = i32(y.whole); o[3] = i32(y.fract * 4);"), ("1, 1, 2", "let b = vec2(i[1], i[2]) == vec2(1, 3); let s = select(vec2(7, 2), vec2(1), b); o[0] = s.x; o[1] = select(5, 1, i[1] == 1); o[2] = s.y;"),
            ("2, 2, 3", "let v = mix(vec2f(f32(i[1]), 1), vec2f(3, 5), 0.5); o[0] = i32(v.x); o[1] = i32(mix(f32(i[1]), 3, 0.5)); o[2] = i32(mix(vec2f(1), vec2f(5), vec2f(0, 0.5)).y);"), ("5, 1, 6", "o[0] = bitcast<i32>(i[5]); o[1] = i32(all(vec2(i[1] == 1, true))); o[2] = max(i[5], i[6]);"));

        // The result of a compare and exchange has two members.
        IrModule atomics = Lower("@group(0) @binding(0) var<storage, read_write> o : array<u32, 8>; @group(0) @binding(1) var<storage, read_write> n : atomic<u32>; @group(0) @binding(2) var<storage, read_write> raw : buffer; @compute @workgroup_size(1) fn main() { "
            + "let x = atomicCompareExchangeWeak(&n, 5, 7); o[0] = x.old_value; o[1] = u32(x.exchanged); o[2] = atomicAdd(&n, 3); atomicStore(&n, atomicLoad(&n) * 2); let v = bufferView<array<u32>>(&raw, 8); o[3] = arrayLength(v); o[4] = v[1]; v[0] = 9; (*bufferArrayView<array<u32>>(&raw, 0, 8))[1] = bufferLength(&raw); }");
        byte[] output = new byte[32], number = [5, 0, 0, 0], raw = new byte[24];
        raw[12] = 77;
        new IrMachine(atomics, (0, 0, output), (0, 1, number), (0, 2, raw)).Dispatch();
        Check.Equal("5, 1, 7, 4, 77, 0, 0, 0; 20; 0, 24, 9, 77, 0, 0", $"{Show(output)}; {Show(number)}; {Show(raw)}", "What is in three buffers");

        // For backends, an external texture is a 2D texture with one level. To sample it means to stay half a texel away from its edges.
        const string sample = "@group(0) @binding(0) var t : {0}; @group(0) @binding(1) var s : sampler; @fragment fn main(@location(0) uv : vec2f) -> @location(0) vec4f {{ return textureSampleBaseClampToEdge(t, s, uv); }}";
        foreach (string type in new[] { "texture_external", "texture_2d<f32>" })
        {
            IrModule code = Lower(string.Format(CultureInfo.InvariantCulture, sample, type));
            Check.EqualText("""
                fragment @main
                input "uv" : vec2<f32> location 0
                output : vec4<f32> location 0

                var @t : ptr<handle, texture_2d<f32>, read> at 0, 0
                var @s : ptr<handle, sampler, read> at 0, 1

                fn @main(%uv : vec2<f32>) {
                  %1 : texture_2d<f32> = load handle @t
                  %2 : sampler = load handle @s
                  %3 : vec2<u32> = textureDimensions(%1)
                  %4 : vec2<f32> = convert %3
                  %5 : vec2<f32> = vec2<f32>(0.5f, 0.5f) / %4
                  %6 : vec2<f32> = vec2<f32>(1f, 1f) - %5
                  %7 : vec2<f32> = clamp(%uv, %5, %6)
                  %8 : vec4<f32> = textureSampleLevel(%1, %2, %7, 0f)
                  return %8
                }

                """, code.ToString(), $"The code for {type}");

            // This one gives back where it was sampled. It has four texels in a row, and two rows.
            var machine = new IrMachine(code, (0, 0, "a texture"), (0, 1, "a sampler"))
            {
                CallOther = (call, operands) => call.Function == BuiltInFunction.TextureDimensions ? new object[] { 4u, 2u } : new object[] { ((object[])operands[2])[0], ((object[])operands[2])[1], 0u, 0u },
            };
            foreach ((float x, float y, string expected) in new[] { (0f, 0f, "0.125, 0.25"), (1f, 1f, "0.875, 0.75"), (0.5f, 0.3f, "0.5, 0.3"), (-7f, 9f, "0.125, 0.75") })
            {
                object color = machine.Run([new object[] { BitConverter.SingleToUInt32Bits(x), BitConverter.SingleToUInt32Bits(y) }])![0];
                Check.Equal(expected, string.Join(", ", ((object[])color).Take(2).Select(part => BitConverter.UInt32BitsToSingle((uint)part).ToString(CultureInfo.InvariantCulture))), $"Where {type} is sampled for {x} and {y}");
            }
        }

        string load = Lower("@group(0) @binding(0) var t : texture_external; fn f(x : texture_external, at : vec2u) -> vec4f { return textureLoad(x, at); } @fragment fn main() -> @location(0) vec4f { return f(t, textureDimensions(t) / 2); }").ToString();
        Check.True(load.Contains("fn @f(%x : texture_2d<f32>, %at : vec2<u32>) -> vec4<f32> {\n  %1 : vec4<f32> = textureLoad(%x, %at, 0u)\n", StringComparison.Ordinal), $"The only level of an external texture has the number 0: {load}");
    }

    private static string Show(byte[] bytes) => string.Join(", ", MemoryMarshal.Cast<byte, int>(bytes).ToArray());

    private static void InvocationsWait()
    {
        const string declarations = "var<workgroup> w : array<i32, 4>; var<workgroup> u : i32; var<workgroup> n : atomic<i32>;";
        foreach ((string expected, string body) in new[]
                 {
                     ("20, 30, 40, 10", "w[id.x] = i32(id.x + 1) * 10; workgroupBarrier(); o[id.x] = w[(id.x + 1) % 4];"),

                     // All of them get the same value, whoever writes before or behind it.
                     ("5, 5, 5, 5", "if id.x == 3 { u = 5; } o[id.x] = workgroupUniformLoad(&u);"), ("0, 0, 0, 0", "o[id.x] = workgroupUniformLoad(&u); if id.x == 0 { u = 5; }"), ("4, 4, 4, 4", "atomicAdd(&n, 1); o[id.x] = workgroupUniformLoad(&n); atomicAdd(&n, 1);"),
                     ("10, 20, 30, 40", "if id.x == 1 { w = array(10, 20, 30, 40); } o[id.x] = workgroupUniformLoad(&w)[id.x];"),
                 })
            Check.Equal(expected, Run(declarations, body, 4, size: "4"), $"What four invocations write with \"{body}\"");

        // The next workgroup begins with zeros again.
        Check.Equal("1, 2, 1, 2, 1, 2", Run("var<workgroup> c : atomic<i32>; var<private> p = 1;", "o[id.x] = atomicAdd(&c, 1) + p; p = 7;", 6, size: "2", groups: 3), "What three workgroups write");
        foreach (string barrier in new[] { "storageBarrier", "textureBarrier", "workgroupBarrier" })
            Check.True(Lower($"@compute @workgroup_size(1) fn main() {{ {barrier}(); }}").ToString().Contains($"\n  {barrier}()\n", StringComparison.Ordinal), $"There is a {barrier}.");
    }

    private static void EntryPointsAreSplit()
    {
        const string source = """
            struct In { @location(3) @interpolate(flat, first) n : vec2i, @builtin(position) at : vec4f, @location(1) @interpolate(perspective, sample) uv : f32 }
            struct Out { @location(1) b : vec4u, @builtin(frag_depth) depth : f32, @location(0) a : vec2f }
            var<private> p : In;
            fn make(x : In, k : u32) -> Out { return Out(vec4u(k), x.uv, vec2f(x.n)); }
            @fragment fn main(@builtin(sample_index) k : u32, x : In, @location(7) @interpolate(flat) m : u32) -> Out { p = x; var r = make(p, k + m); r.depth *= 2; return r; }
            """;
        IrModule code = Lower(source);
        string text = code.ToString();
        Check.EqualText("""
            fragment @main
            input "k" : u32 builtin sample_index
            input "n" : vec2<i32> location 3 flat first
            input "at" : vec4<f32> builtin position
            input "uv" : f32 location 1 perspective sample
            input "m" : u32 location 7 flat first
            output "b" : vec4<u32> location 1
            output "depth" : f32 builtin frag_depth
            output "a" : vec2<f32> location 0
            """, string.Join('\n', text.Split('\n')[..9]), "The inputs and outputs of a shader with structures");
        Check.True(text.Contains("fn @main(%k : u32, %n : vec2<i32>, %at : vec4<f32>, %uv : f32, %m : u32) {\n  %1 : $In = construct %n, %at, %uv\n", StringComparison.Ordinal), $"The entry point gets each of them by itself: {text}");

        // What nobody puts together again does not need to be put together.
        object[] outputs = new IrMachine(code).Run(3u, new object[] { 1u, 2u }, new object[] { 0u, 0u, 0u, 0u }, BitConverter.SingleToUInt32Bits(0.25f), 4u)!;
        Check.Equal("7 7 7 7, 0.5, 1 2", string.Join(", ", string.Join(' ', (object[])outputs[0]), ShowNumber(outputs[1]), string.Join(' ', ((object[])outputs[2]).Select(ShowNumber))), "What the shader returns");
        string direct = Lower("struct S { @location(0) a : vec4f, @location(1) b : f32 } @fragment fn main(s : S) -> S { return S(s.a * s.b, 1); }").ToString();
        Check.EqualText("fn @main(%a : vec4<f32>, %b : f32) {\n  %1 : vec4<f32> = construct %b, %b, %b, %b\n  %2 : vec4<f32> = %a * %1\n  return %2, 1f\n}\n", direct[direct.IndexOf("fn @main", StringComparison.Ordinal)..], "A shader that uses only parts of its structures");

        // The other stages, with what only they have.
        Check.EqualText("""
            vertex @main
            input "i" : u32 builtin vertex_index
            output "p" : vec4<f32> builtin position invariant
            output "c" : array<f32, 2> builtin clip_distances

            fn @main(%i : u32) {
              return zero<vec4<f32>>, zero<array<f32, 2>>
            }

            """, Lower("enable clip_distances; struct S { @builtin(position) @invariant p : vec4f, @builtin(clip_distances) c : array<f32, 2> } @vertex fn main(@builtin(vertex_index) i : u32) -> S { return S(); }").ToString(), "A vertex shader");
        Check.EqualText("""
            compute @main workgroup 8, 2, 1 subgroup 4
            input "a" : vec3<u32> builtin workgroup_id

            fn @main(%a : vec3<u32>) {
              return
            }

            """, Lower("enable subgroups; enable subgroup_size_control; @compute @workgroup_size(8, 2) @subgroup_size(4) fn main(@builtin(workgroup_id) a : vec3u) { }").ToString(), "A compute shader");
        Check.EqualText("fragment @main\noutput : f32 builtin frag_depth greater\n\nfn @main() {\n  return 0.5f\n}\n", Lower("@fragment fn main() -> @builtin(frag_depth, greater) f32 { return 0.5; }").ToString(), "A shader for depths");
        string blended = Lower("enable dual_source_blending; struct S { @location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f } @fragment fn main() -> S { return S(vec4f(1), vec4f()); }").ToString();
        Check.EqualText("output \"a\" : vec4<f32> location 0 blend_src 0\noutput \"b\" : vec4<f32> location 0 blend_src 1", string.Join('\n', blended.Split('\n')[1..3]), "Two colors for blending");

        static string ShowNumber(object bits) => BitConverter.UInt32BitsToSingle((uint)bits).ToString(CultureInfo.InvariantCulture);
    }

    private static void ConstantsAreInside()
    {
        const string source = "@id(7) override a = 2; override b = a * 3; override c : bool; override d : f32 = 1; var<workgroup> w : array<i32, b>; var<private> p = b + 1;";
        const string body = "o[0] = a; o[1] = b; o[2] = i32(c); o[3] = i32(d * 2); w[i[1]] = 4; o[4] = w[1]; o[5] = p; if c { o[6] = 1; }";
        Check.Equal("2, 6, 0, 2, 4, 7, 0", Run(source, body, 7, "c=0"), "What a shader writes with most of its own constants");
        Check.Equal("5, 15, 1, 5, 4, 16, 1", Run(source, body, 7, "7=5 c=1 d=2.5"), "What it writes with others");
        Check.Equal("5, 9, 1, 5, 4, 10, 1", Run(source, body, 7, "7=5 b=9 c=1 d=2.5"), "What it writes if the pipeline sets all of them");

        // Sizes come from them too, and nothing is left that is not known.
        string text = Lower("override n = 4u; var<workgroup> w : array<u32, n * 2>; @compute @workgroup_size(n, 1, n + 1) fn main() { w[0] = n; }", "n=3").ToString();
        Check.EqualText("compute @main workgroup 3, 1, 4\n\nvar @w : ptr<workgroup, array<u32, 6>, read_write>\n\nfn @main() {\n  %1 : ptr<workgroup, u32, read_write> = access @w, 0i\n  store workgroup %1, 3u\n  return\n}\n", text, "A shader whose sizes depend on a constant");

        // A program with something wrong in it has no code.
        ShaderProgram wrong = ShaderModule.Read("override n : i32; @fragment fn main() { _ = n; }", []).EntryPoints[0].Build(new Dictionary<string, double>(), new ShaderLimits());
        Check.Equal((false, null), (wrong.IsValid, wrong.Code), "Whether a program without its constant is valid, and its code");
    }

    private static void UnusedPartsAreLeftOut()
    {
        foreach ((string what, string source, string expected) in new[]
                 {
                     ("values that nobody uses", "var<private> x = 1; @compute @workgroup_size(1) fn main() { let a = x + 1; let b = vec2(a); _ = b * 2; _ = vec2(a).xx; }", "fn @main() {\n  return\n}\n"),
                     ("variables that are only named", "@group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var<storage, read_write> b : array<u32>; var<workgroup> w : array<i32, 4>; @compute @workgroup_size(1) fn main() { _ = t; _ = &b; let p = &w[0]; _ = arrayLength(&b); }", "fn @main() {\n  return\n}\n"),
                     ("functions and variables of others", "var<private> x = 1; var<private> y = 2; fn f() { y++; } @compute @workgroup_size(1) fn main() { x = 2; } @fragment fn other() { f(); }", "var @x : ptr<private, i32, read_write> = 1i\n\nfn @main() {\n  store private @x, 2i\n  return\n}\n"),
                     ("what does something", "@group(0) @binding(0) var<storage, read_write> n : atomic<u32>; fn f() -> i32 { return 1; } @compute @workgroup_size(1) fn main() { _ = f(); _ = atomicAdd(&n, 1); let old = atomicLoad(&n); _ = atomicExchange(&n, 2); _ = atomicCompareExchangeWeak(&n, 1, 2); }", """
                         struct $__atomic_compare_exchange_result_u32 align 4 size 8 {
                           old_value : u32 at 0
                           exchanged : bool at 4
                         }

                         var @n : ptr<storage, atomic<u32>, read_write> at 0, 0

                         fn @f() -> i32 {
                           return 1i
                         }

                         fn @main() {
                           %1 : i32 = call @f()
                           %2 : u32 = atomicAdd(@n, 1u)
                           %old : u32 = atomicLoad(@n)
                           %3 : u32 = atomicExchange(@n, 2u)
                           %4 : $__atomic_compare_exchange_result_u32 = atomicCompareExchangeWeak(@n, 1u, 2u)
                           return
                         }

                         """),
                     ("what a branch needs", "var<private> x = 1; @compute @workgroup_size(1) fn main() { let a = x; let b = x; if a == 1 { let c = b; x = c; } else { _ = b; } }", "var @x : ptr<private, i32, read_write> = 1i\n\nfn @main() {\n  %a : i32 = load private @x\n  %b : i32 = load private @x\n  %1 : bool = %a == 1i\n  if %1 {\n    store private @x, %b\n  }\n  return\n}\n"),
                 })
        {
            string text = Lower(source).ToString();
            Check.EqualText(expected, text[(text.IndexOf("\n\n", StringComparison.Ordinal) + 2)..], $"What is left of {what}");
        }

        // Each function that is there changes something if it says so, and no other.
        string[] effects = [.. Enum.GetValues<BuiltInFunction>().Where(UnusedValues.HasEffect).Select(IrWriter.GetName)];
        Check.Equal(string.Join(' ', Enum.GetValues<BuiltInFunction>().Select(IrWriter.GetName).Where(name => name.StartsWith("atomic", StringComparison.Ordinal) || name.EndsWith("Barrier", StringComparison.Ordinal) || name.EndsWith("Store", StringComparison.Ordinal))), string.Join(' ', effects), "The functions that do something");
    }

    private static void LargeShadersFit()
    {
        // As deep as a shader can be, in several ways, and some of them at once. A thread with a small stack is enough.
        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
        string[] deepest =
        [
            $"{Repeat("if x == 1 { ", 126)}x = x{Repeat(" + x", 511)};{Repeat("} ", 126)}", $"{Repeat("if x == 1 { } else if x == 2 { ", 126)}b = {Repeat("(b && ", 127)}b{Repeat(")", 127)};{Repeat("} ", 126)}", $"b = {Repeat("(b && ", 127)}b{Repeat(")", 127)};", $"b = {Repeat("!(b || ", 63)}b{Repeat(")", 63)};",
            $"{Repeat("loop { switch x { case 1 { ", 42)}x = 2;{Repeat("} default { } } break; } ", 42)}", $"{Repeat("for (var i = 0; i < 2 && b; i++) { ", 126)}x++;{Repeat("} ", 126)}", $"x = {Repeat("a[", 120)}x{Repeat("]", 120)};", $"{Repeat("while b { if x == 1 { } else if x == 2 { ", 63)}x = 1;{Repeat("} } ", 63)}",
            $"{string.Join(" else ", Enumerable.Range(0, 5_000).Select(i => $"if x == {i} {{ x = {i}; }}"))}",
        ];
        foreach (string body in deepest)
        {
            WgslVerifierTests.RunWithSmallStack(() =>
            {
                string source = $"var<private> x : i32; var<private> b : bool; var<private> a : array<i32, 2>; @group(0) @binding(0) var t : texture_storage_1d<r32uint, write>; @compute @workgroup_size(1) fn main() {{ {body} }}";
                Lower(source);

                // Guards can have blocks in them, and there has to be room for these as well.
                Lower(source.Replace("x++;", "x++; textureStore(t, x, vec4(1)); while b { x++; } ", StringComparison.Ordinal).Replace("x = 2;", "x = 2; textureStore(t, x, vec4(1)); ", StringComparison.Ordinal), handled: IrRisks.None);
            });
        }

        const int length = 5_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = Stopwatch.StartNew();
        foreach (string source in new[]
                 {
                     $"var<private> x = 1; {Write(length, i => $"fn g{i}() {{ x += {i}; }}")} @fragment fn main() {{ {Write(length, i => $"g{i}();")} }}",
                     $"{Write(length, i => $"var<private> v{i} = {i};")} @fragment fn main() {{ {Write(length, i => $"v{i}++;")} }}",
                     $"@fragment fn main() {{ let v0 = vec4f(); {Write(length, i => $"let v{i + 1} = v{i} + v{i}; var w{i} = v{i}[i32(v{i}.x)];")} }}",
                     $"const c0 = array(1, 2); {Write(25, i => $"const c{i + 1} = array(c{i}, c{i});")} @fragment fn main(@location(0) @interpolate(flat) n : i32) {{ var x = c25; {Write(length, i => "x[n] = c24;")} var y = c25{Repeat("[n]", 26)}; }}",
                     $"struct S0 {{ a : i32, b : i32 }} {Write(25, i => $"struct S{i + 1} {{ a : S{i}, b : S{i} }}")} var<private> x : S25; var<private> y : S25; @fragment fn main() {{ {Write(length, i => "x = y; y = x;")} x{Repeat(".a", 26)} = 1; }}",
                     $"var<private> x = 1; @fragment fn main() {{ {Write(length, i => $"if x == {i} {{ x = 1; }} ")} }}",
                 })
        {
            ShaderProgram program = ShaderModule.Read(source, []).EntryPoints[0].Build(new Dictionary<string, double>(), new ShaderLimits());
            CheckCode(program.Code!, source[..Math.Min(60, source.Length)]);
            CheckCode(program.WriteSafeCode()!, source[..Math.Min(60, source.Length)]);
        }

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
    }

    private static void ThreadsShareCode()
    {
        // The tree of a module belongs to all of its pipelines. With constants, each has one of its own.
        foreach ((string source, string constant) in new[] { ("var<private> x = array(1, 2, 3); fn f(n : i32) -> i32 { let y = x; return y[n]; } @compute @workgroup_size(1) fn main() { x[f(1)] = f(2); }", ""), ("override n = 1; var<private> x = array(1, 2, 3); @compute @workgroup_size(n) fn main() { x[0] = n; }", "n") })
        {
            ShaderEntryPoint entry = ShaderModule.Read(source, []).EntryPoints[0];
            ShaderProgram first = entry.Build(new Dictionary<string, double>(), new ShaderLimits());
            IrModule?[] codes = new IrModule?[16];
            System.Threading.Tasks.Parallel.For(0, codes.Length, i => codes[i] = first.Code);
            Check.True(codes.All(code => code is not null && code == first.Code), "A program has one code, whoever asks for it.");
            string[] texts = new string[32];
            System.Threading.Tasks.Parallel.For(0, texts.Length, i => texts[i] = entry.Build(constant == "" ? new Dictionary<string, double>() : new Dictionary<string, double> { [constant] = i % 4 + 1 }, new ShaderLimits()).Code!.ToString());
            Check.Equal(constant == "" ? 1 : 4, texts.Distinct().Count(), "Different codes of the same module");
            if (constant == "")
                Check.Equal(first.Code!.ToString(), texts[0], "The code of another program");
        }
    }

    private static void EveryModuleBecomesCode()
    {
        // This comes behind all the tests that read modules.
        int modules = 0, functions = 0;
        foreach (string source in TestModules.All)
        {
            ShaderModule module = ShaderModule.Read(source, (Extensions)~0);
            if (!module.IsValid)
                continue;
            modules++;
            foreach (ShaderEntryPoint entry in module.EntryPoints)
            {
                // A test can have constants without values, or a workgroup that is too large for any device.
                ShaderProgram program = entry.Build(entry.Constants.Where(constant => !constant.HasDefault).ToDictionary(constant => constant.Key, _ => 1.0), new ShaderLimits());
                if (!program.IsValid)
                    continue;
                CheckCode(program.Code!, source);
                CheckCode(program.WriteSafeCode()!, source);
                functions++;
            }

            // Most of these modules are only there for a function that no entry point calls.
            HashSet<Declaration> called = [.. module.Order.OfType<FunctionDeclaration>().Where(function => function.IsEntryPoint).SelectMany(NameResolver.FindNeeded)];
            foreach (FunctionDeclaration function in module.Order.OfType<FunctionDeclaration>().Where(function => !called.Contains(function)))
            {
                HashSet<Declaration> needed = NameResolver.FindNeeded(function);
                if (needed.OfType<VariableDeclaration>().Any(variable => variable.Kind == VariableKind.Override))
                    continue;
                CheckFunction(Lowering.Lower(function, [.. module.Order.Where(needed.Contains)], null!, [], default, null), source, hasGuards: false);
                CheckFunction(Lowering.Lower(function, [.. module.Order.Where(needed.Contains)], null!, [], default, null), source, hasGuards: true);
                functions++;
            }
        }

        Check.True(modules > 3000 && functions > 3000, $"The tests have {modules} right modules, and {functions} functions in them became IR.");

        // An empty entry point behind a function makes a whole module of it. Some functions are only for one stage, and some are for none.
        static void CheckFunction(IrModule code, string source, bool hasGuards)
        {
            var main = new IrFunction("main__", [], IrType.None);
            main.Body.Add(new IrReturn());
            IrModule[] stages = [.. new[] { ShaderStages.Fragment, ShaderStages.Compute }.Select(stage => new IrModule(stage, [], [], code.Variables, [.. code.Functions, main]) { WorkgroupSize = stage == ShaderStages.Compute ? (1u, 1u, 1u) : default })];
            IrModule? right = Array.Find(stages, stage => stage.FindProblems().Count == 0);
            if (right is not null || !stages.All(stage => stage.FindProblems().All(problem => problem.EndsWith("in this stage.", StringComparison.Ordinal) || problem.EndsWith("has fragments.", StringComparison.Ordinal))))
                CheckCode(Guards.Add(right ?? stages[0], hasGuards ? IrRisks.None : IrRisks.All), source);
        }
    }
}
