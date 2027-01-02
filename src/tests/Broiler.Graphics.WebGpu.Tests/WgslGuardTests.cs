using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What can go wrong while a shader runs, and the guards against it. The machine that runs the code stops if a guard does not keep its promise.</summary>
internal static class WgslGuardTests
{
    /// <summary>One variable of each kind that can have something to do with a risk.</summary>
    private const string Declarations = """
        enable f16; struct S { a : u32, b : array<vec2f> } struct P { a : atomic<u32>, b : i32 }
        var<private> i : i32; var<private> n : u32; var<private> f : f32; var<private> v : vec2i; var<private> u : vec2u; var<private> a : array<i32, 4>;
        var<workgroup> w : array<vec4i, 3>; var<workgroup> p : P; var<immediate> g : vec4f;
        @group(0) @binding(0) var<uniform> c : mat3x3f; @group(0) @binding(1) var<storage, read_write> e : array<i32>; @group(0) @binding(2) var<storage> b : buffer;
        @group(0) @binding(3) var t : texture_2d<f32>; @group(0) @binding(4) var s : texture_storage_2d_array<r32sint, write>; @group(0) @binding(5) var m : texture_multisampled_2d<f32>;
        fn change(q : ptr<function, u32>) { } fn never() -> vec2f { loop { if i == 1 { return vec2f(1); } } }
        """;

    private static readonly IrRisks[] Risks = IrWriter.AllRisks;

    // Numbers at which something can change.
    private static readonly uint[] Edges = [0, 1, 2, 3, 4, 5, 7, 30, 31, 32, 33, 63, 64, 0x7FFFFFFE, 0x7FFFFFFF, 0x80000000, 0x80000001, 0xFFFFFFFD, 0xFFFFFFFE, 0xFFFFFFFF];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("each risk has a guard, and the text shows the instruction before and after it", EachRiskHasAGuard));
        tests.Add(("whoever handles a risk gets no guard against it, and the text says so", RisksAreLeftOut));
        tests.Add(("what cannot go wrong stays as it is", HarmlessCodeStays));
        tests.Add(("numbers at their limits give what WGSL says", NumbersAreRight));
        tests.Add(("no index leads out of its variable", IndicesStayInside));
        tests.Add(("a view of a buffer begins where the shader wants it if it fits there, and fits in any case", ViewsFit));
        tests.Add(("a shader reads and writes only texels that are there", TexelsAreThere));
        tests.Add(("every loop ends, and one that counts to a number needs no guard for that", LoopsEnd));
        tests.Add(("a loop without a guard ends, whatever numbers are in it", CountingLoopsEnd));
        tests.Add(("the invocations of a workgroup clear its memory together", MemoryIsCleared));
    }

    /// <summary>Lowers an entry point with these statements.</summary>
    private static IrModule Lower(string body, IrRisks handled, string size = "2") => WgslLoweringTests.Lower($"{Declarations} @compute @workgroup_size({size}) fn main() {{ {body} }}", handled: handled);

    /// <summary>The instructions of the entry point, without the last one.</summary>
    private static string Cut(IrModule code)
    {
        string text = code.ToString();
        return string.Join('\n', text[text.IndexOf("fn @main", StringComparison.Ordinal)..].Split('\n')[1..^3].Select(line => line[2..]));
    }

    /// <summary>The line of the text that says against what there are guards. It is empty if there is none.</summary>
    private static string FindPromise(IrModule code) => code.ToString().Split('\n')[1] is var line && line.StartsWith("safe", StringComparison.Ordinal) ? line : "";

    private static void EachRiskHasAGuard()
    {
        (IrRisks Risk, string Body, string Before, string After)[] cases =
        [
            (IrRisks.Indices, "let x = i; a[x] = 1;",
                """
                %x : i32 = load private @i
                %1 : ptr<private, i32, read_write> = access @a, %x
                store private %1, 1i
                """,
                """
                %x : i32 = load private @i
                %1 : u32 = bitcast %x
                %2 : u32 = min(%1, 3u)
                %3 : ptr<private, i32, read_write> = access @a, %2
                store private %3, 1i
                """),
            (IrRisks.BufferIndices, "let x = i; f = c[x].y;",
                """
                %x : i32 = load private @i
                %1 : ptr<uniform, vec3<f32>, read> = access @c, %x
                %2 : ptr<uniform, f32, read> = access %1, 1u
                %3 : f32 = load uniform %2
                store private @f, %3
                """,
                """
                %x : i32 = load private @i
                %1 : u32 = bitcast %x
                %2 : u32 = min(%1, 2u)
                %3 : ptr<uniform, vec3<f32>, read> = access @c, %2
                %4 : ptr<uniform, f32, read> = access %3, 1u
                %5 : f32 = load uniform %4
                store private @f, %5
                """),
            (IrRisks.OpenArrays, "let x = n; e[x] = e[0];",
                """
                %x : u32 = load private @n
                %1 : ptr<storage, i32, read_write> = access @e, %x
                %2 : ptr<storage, i32, read_write> = access @e, 0i
                %3 : i32 = load storage %2
                store storage %1, %3
                """,
                """
                %x : u32 = load private @n
                %1 : u32 = arrayLength(@e)
                %2 : u32 = %1 - 1u
                %3 : u32 = min(%x, %2)
                %4 : ptr<storage, i32, read_write> = access @e, %3
                %5 : ptr<storage, i32, read_write> = access @e, 0i
                %6 : i32 = load storage %5
                store storage %4, %6
                """),
            (IrRisks.Views, "let x = i; n = *bufferView<u32>(&b, x);",
                """
                %x : i32 = load private @i
                %1 : ptr<storage, u32, read> = bufferView(@b, %x)
                %2 : u32 = load storage %1
                store private @n, %2
                """,
                """
                %x : i32 = load private @i
                %1 : u32 = bitcast %x
                %2 : u32 = bufferLength(@b)
                %3 : u32 = %2 - 4u
                %4 : u32 = min(%1, %3)
                %5 : u32 = %4 & 4294967292u
                %6 : ptr<storage, u32, read> = bufferView(@b, %5)
                %7 : u32 = load storage %6
                store private @n, %7
                """),
            (IrRisks.Views, "let x = n; let y = i; n = arrayLength(&(*bufferArrayView<S>(&b, x, y)).b);",
                """
                %x : u32 = load private @n
                %y : i32 = load private @i
                %1 : ptr<storage, $S, read> = bufferArrayView(@b, %x, %y)
                %2 : ptr<storage, array<vec2<f32>>, read> = access %1, 1u
                %3 : u32 = arrayLength(%2)
                store private @n, %3
                """,
                """
                %x : u32 = load private @n
                %y : i32 = load private @i
                %1 : u32 = bufferLength(@b)
                %2 : u32 = bitcast %y
                %3 : u32 = min(%2, %1)
                %4 : u32 = max(%3, 16u)
                %5 : u32 = %4 - 8u
                %6 : u32 = %5 % 8u
                %7 : u32 = %4 - %6
                %8 : u32 = %1 - %7
                %9 : u32 = min(%x, %8)
                %10 : u32 = %9 & 4294967288u
                %11 : ptr<storage, $S, read> = bufferArrayView(@b, %10, %7)
                %12 : ptr<storage, array<vec2<f32>>, read> = access %11, 1u
                %13 : u32 = arrayLength(%12)
                store private @n, %13
                """),
            (IrRisks.Views, "let x = n; let y = i; n = arrayLength(bufferArrayView<array<vec2f>>(&b, x, y));",
                """
                %x : u32 = load private @n
                %y : i32 = load private @i
                %1 : ptr<storage, array<vec2<f32>>, read> = bufferArrayView(@b, %x, %y)
                %2 : u32 = arrayLength(%1)
                store private @n, %2
                """,
                """
                %x : u32 = load private @n
                %y : i32 = load private @i
                %1 : u32 = bufferLength(@b)
                %2 : u32 = bitcast %y
                %3 : u32 = min(%2, %1)
                %4 : u32 = max(%3, 8u)
                %5 : u32 = %4 % 8u
                %6 : u32 = %4 - %5
                %7 : u32 = %1 - %6
                %8 : u32 = min(%x, %7)
                %9 : u32 = %8 & 4294967288u
                %10 : ptr<storage, array<vec2<f32>>, read> = bufferArrayView(@b, %9, %6)
                %11 : u32 = arrayLength(%10)
                store private @n, %11
                """),
            (IrRisks.Views, "u = *bufferView<vec2u>(&b, 8);",
                """
                %1 : ptr<storage, vec2<u32>, read> = bufferView(@b, 8i)
                %2 : vec2<u32> = load storage %1
                store private @u, %2
                """,
                """
                %1 : u32 = bufferLength(@b)
                %2 : u32 = %1 - 8u
                %3 : u32 = min(8u, %2)
                %4 : u32 = %3 & 4294967288u
                %5 : ptr<storage, vec2<u32>, read> = bufferView(@b, %4)
                %6 : vec2<u32> = load storage %5
                store private @u, %6
                """),
            (IrRisks.Divisions, "let x = i; let y = i; i = x / y;",
                """
                %x : i32 = load private @i
                %y : i32 = load private @i
                %1 : i32 = %x / %y
                store private @i, %1
                """,
                """
                %x : i32 = load private @i
                %y : i32 = load private @i
                %1 : bool = %y == 0i
                %2 : bool = %x == -2147483648i
                %3 : bool = %y == -1i
                %4 : bool = %2 & %3
                %5 : bool = %1 | %4
                %6 : i32 = select(%y, 1i, %5)
                %7 : i32 = %x / %6
                store private @i, %7
                """),
            (IrRisks.Divisions, "let x = u; let y = u; u = x % y;",
                """
                %x : vec2<u32> = load private @u
                %y : vec2<u32> = load private @u
                %1 : vec2<u32> = %x % %y
                store private @u, %1
                """,
                """
                %x : vec2<u32> = load private @u
                %y : vec2<u32> = load private @u
                %1 : vec2<u32> = max(%y, vec2<u32>(1u, 1u))
                %2 : vec2<u32> = %x % %1
                store private @u, %2
                """),
            (IrRisks.Divisions, "let x = i; i = x / -1;",
                """
                %x : i32 = load private @i
                %1 : i32 = %x / -1i
                store private @i, %1
                """,
                """
                %x : i32 = load private @i
                %1 : bool = %x == -2147483648i
                %2 : i32 = select(-1i, 1i, %1)
                %3 : i32 = %x / %2
                store private @i, %3
                """),
            (IrRisks.Shifts, "let x = v; let y = u; v = x >> y;",
                """
                %x : vec2<i32> = load private @v
                %y : vec2<u32> = load private @u
                %1 : vec2<i32> = %x >> %y
                store private @v, %1
                """,
                """
                %x : vec2<i32> = load private @v
                %y : vec2<u32> = load private @u
                %1 : vec2<u32> = %y & vec2<u32>(31u, 31u)
                %2 : vec2<i32> = %x >> %1
                store private @v, %2
                """),
            (IrRisks.BitRanges, "let x = i; let y = n; let z = n; i = extractBits(x, y, z);",
                """
                %x : i32 = load private @i
                %y : u32 = load private @n
                %z : u32 = load private @n
                %1 : i32 = extractBits(%x, %y, %z)
                store private @i, %1
                """,
                """
                %x : i32 = load private @i
                %y : u32 = load private @n
                %z : u32 = load private @n
                %1 : u32 = min(%y, 32u)
                %2 : u32 = 32u - %1
                %3 : u32 = min(%z, %2)
                %4 : i32 = extractBits(%x, %1, %3)
                store private @i, %4
                """),
            (IrRisks.BitRanges, "let x = n; n = insertBits(x, 1, 4, x);",
                """
                %x : u32 = load private @n
                %1 : u32 = insertBits(%x, 1u, 4u, %x)
                store private @n, %1
                """,
                """
                %x : u32 = load private @n
                %1 : u32 = min(%x, 28u)
                %2 : u32 = insertBits(%x, 1u, 4u, %1)
                store private @n, %2
                """),
            (IrRisks.Conversions, "let x = f; i = i32(x);",
                """
                %x : f32 = load private @f
                %1 : i32 = convert %x
                store private @i, %1
                """,
                """
                %x : f32 = load private @f
                %1 : f32 = clamp(%x, -2.1474836e+09f, 2.1474835e+09f)
                %2 : i32 = convert %1
                store private @i, %2
                """),
            (IrRisks.Conversions, "let x = vec2h(v); u = vec2u(x);",
                """
                %1 : vec2<i32> = load private @v
                %x : vec2<f16> = convert %1
                %2 : vec2<u32> = convert %x
                store private @u, %2
                """,
                """
                %1 : vec2<i32> = load private @v
                %x : vec2<f16> = convert %1
                %2 : vec2<f16> = clamp(%x, vec2<f16>(0h, 0h), vec2<f16>(65504h, 65504h))
                %3 : vec2<u32> = convert %2
                store private @u, %3
                """),
            (IrRisks.Texels, "let x = v; f = textureLoad(t, x, 0).x;",
                """
                %x : vec2<i32> = load private @v
                %1 : texture_2d<f32> = load handle @t
                %2 : vec4<f32> = textureLoad(%1, %x, 0i)
                %3 : f32 = extract %2, 0
                store private @f, %3
                """,
                """
                %x : vec2<i32> = load private @v
                %1 : texture_2d<f32> = load handle @t
                %2 : vec2<u32> = bitcast %x
                %3 : vec2<u32> = textureDimensions(%1)
                %4 : vec2<u32> = %3 - vec2<u32>(1u, 1u)
                %5 : vec2<u32> = min(%2, %4)
                %6 : vec4<f32> = textureLoad(%1, %5, 0i)
                %7 : f32 = extract %6, 0
                store private @f, %7
                """),
            (IrRisks.Texels, "let x = i; f = textureLoad(m, vec2(0), x).x;",
                """
                %x : i32 = load private @i
                %1 : texture_multisampled_2d<f32> = load handle @m
                %2 : vec4<f32> = textureLoad(%1, vec2<i32>(0i, 0i), %x)
                %3 : f32 = extract %2, 0
                store private @f, %3
                """,
                """
                %x : i32 = load private @i
                %1 : texture_multisampled_2d<f32> = load handle @m
                %2 : u32 = bitcast %x
                %3 : u32 = textureNumSamples(%1)
                %4 : u32 = %3 - 1u
                %5 : u32 = min(%2, %4)
                %6 : vec4<f32> = textureLoad(%1, vec2<i32>(0i, 0i), %5)
                %7 : f32 = extract %6, 0
                store private @f, %7
                """),
            (IrRisks.Texels, "let x = v; let y = i; textureStore(s, x, y, vec4(1));",
                """
                %x : vec2<i32> = load private @v
                %y : i32 = load private @i
                %1 : texture_storage_2d_array<r32sint, write> = load handle @s
                textureStore(%1, %x, %y, vec4<i32>(1i, 1i, 1i, 1i))
                """,
                """
                %x : vec2<i32> = load private @v
                %y : i32 = load private @i
                %1 : texture_storage_2d_array<r32sint, write> = load handle @s
                %2 : vec2<u32> = bitcast %x
                %3 : vec2<u32> = textureDimensions(%1)
                %4 : vec2<bool> = %2 < %3
                %5 : bool = all(%4)
                %6 : u32 = bitcast %y
                %7 : u32 = textureNumLayers(%1)
                %8 : bool = %6 < %7
                %9 : bool = %5 & %8
                if %9 {
                  textureStore(%1, %x, %y, vec4<i32>(1i, 1i, 1i, 1i))
                }
                """),
            (IrRisks.MipLevels, "let x = i; f = textureLoad(t, v, x).x;",
                """
                %x : i32 = load private @i
                %1 : texture_2d<f32> = load handle @t
                %2 : vec2<i32> = load private @v
                %3 : vec4<f32> = textureLoad(%1, %2, %x)
                %4 : f32 = extract %3, 0
                store private @f, %4
                """,
                """
                %x : i32 = load private @i
                %1 : texture_2d<f32> = load handle @t
                %2 : vec2<i32> = load private @v
                %3 : u32 = bitcast %x
                %4 : u32 = textureNumLevels(%1)
                %5 : u32 = %4 - 1u
                %6 : u32 = min(%3, %5)
                %7 : vec4<f32> = textureLoad(%1, %2, %6)
                %8 : f32 = extract %7, 0
                store private @f, %8
                """),
            (IrRisks.MipLevels, "let x = n; u = textureDimensions(t, x);",
                """
                %x : u32 = load private @n
                %1 : texture_2d<f32> = load handle @t
                %2 : vec2<u32> = textureDimensions(%1, %x)
                store private @u, %2
                """,
                """
                %x : u32 = load private @n
                %1 : texture_2d<f32> = load handle @t
                %2 : u32 = textureNumLevels(%1)
                %3 : u32 = %2 - 1u
                %4 : u32 = min(%x, %3)
                %5 : vec2<u32> = textureDimensions(%1, %4)
                store private @u, %5
                """),
            (IrRisks.Loops, "while i != 3 { i--; }",
                """
                loop {
                  %1 : i32 = load private @i
                  %2 : bool = %1 != 3i
                  if %2 {
                  } else {
                    break
                  }
                  %3 : i32 = load private @i
                  %4 : i32 = %3 - 1i
                  store private @i, %4
                }
                """,
                """
                %rounds : ptr<function, u32, read_write> = var 0u
                %overflows : ptr<function, u32, read_write> = var 0u
                loop {
                  %1 : u32 = load function %rounds
                  %2 : u32 = %1 + 1u
                  store function %rounds, %2
                  %3 : bool = %2 == 0u
                  if %3 {
                    %4 : u32 = load function %overflows
                    %5 : u32 = %4 + 1u
                    store function %overflows, %5
                    %6 : bool = %5 == 0u
                    if %6 {
                      break
                    }
                  }
                  %7 : i32 = load private @i
                  %8 : bool = %7 != 3i
                  if %8 {
                  } else {
                    break
                  }
                  %9 : i32 = load private @i
                  %10 : i32 = %9 - 1i
                  store private @i, %10
                }
                """),
            (IrRisks.WorkgroupMemory, "w[0].x = 1;",
                """
                %1 : ptr<workgroup, vec4<i32>, read_write> = access @w, 0i
                %2 : ptr<workgroup, i32, read_write> = access %1, 0u
                store workgroup %2, 1i
                """,
                """
                %next : ptr<function, u32, read_write> = var %local_invocation_index
                loop {
                  %1 : u32 = load function %next
                  %2 : bool = %1 < 3u
                  if %2 {
                  } else {
                    break
                  }
                  %3 : ptr<workgroup, vec4<i32>, read_write> = access @w, %1
                  store workgroup %3, zero<vec4<i32>>
                } continuing {
                  %4 : u32 = %1 + 2u
                  store function %next, %4
                }
                workgroupBarrier()
                %5 : ptr<workgroup, vec4<i32>, read_write> = access @w, 0i
                %6 : ptr<workgroup, i32, read_write> = access %5, 0u
                store workgroup %6, 1i
                """),
            (IrRisks.WorkgroupMemory, "atomicStore(&p.a, 1); p.b = 2;",
                """
                %1 : ptr<workgroup, atomic<u32>, read_write> = access @p, 0u
                atomicStore(%1, 1u)
                %2 : ptr<workgroup, i32, read_write> = access @p, 1u
                store workgroup %2, 2i
                """,
                """
                %1 : bool = %local_invocation_index < 1u
                if %1 {
                  %2 : ptr<workgroup, atomic<u32>, read_write> = access @p, 0u
                  atomicStore(%2, 0u)
                  %3 : ptr<workgroup, i32, read_write> = access @p, 1u
                  store workgroup %3, 0i
                }
                workgroupBarrier()
                %4 : ptr<workgroup, atomic<u32>, read_write> = access @p, 0u
                atomicStore(%4, 1u)
                %5 : ptr<workgroup, i32, read_write> = access @p, 1u
                store workgroup %5, 2i
                """),
        ];
        foreach ((IrRisks risk, string body, string before, string after) in cases)
        {
            IrModule bare = Lower(body, IrRisks.All), guarded = Lower(body, IrRisks.All & ~risk);
            Check.EqualText(before, Cut(bare), $"\"{body}\" without guards");
            Check.EqualText(after, Cut(guarded), $"\"{body}\" with a guard against {risk}");
            Check.Equal(("", "safe except for " + string.Join(", ", Risks.Where(other => other != risk).Select(IrWriter.GetName))), (FindPromise(bare), FindPromise(guarded)), $"What the texts of \"{body}\" promise");
        }

        Check.Equal(string.Join(' ', Risks), string.Join(' ', cases.Select(part => part.Risk).Distinct()), "The risks that have a case");
    }

    private static void RisksAreLeftOut()
    {
        // Here, everything can go wrong, and indices can do so in all kinds of memory.
        const string body = "a[i] = 1; w[i][n] = 2; var l = a; l[i] = 3; a = l; f = g[i]; f = c[i].y; e[n] = e[7]; n = *bufferView<u32>(&b, n); i = i / i; n = n << n; n = extractBits(n, n, n); i = i32(f); f = textureLoad(t, v, n).x; u = textureDimensions(t, i); "
            + "textureStore(s, v, n, vec4(i)); while i != 3 { i--; } w[0].x = 1; f = never().x;";
        Check.Equal("indices, buffer indices, open arrays, views, divisions, shifts, bit ranges, conversions, texels, mip levels, loops, workgroup memory", string.Join(", ", Risks.Select(IrWriter.GetName)), "All risks");
        Check.Equal((IrRisks.All, "", ""), (Lower(body, IrRisks.All).Risks, FindPromise(Lower(body, IrRisks.All)), string.Join(' ', GuardChecker.Check(Lower(body, IrRisks.All)))), "Code without any guard");
        Check.Equal((IrRisks.None, "safe"), (Lower(body, IrRisks.None).Risks, FindPromise(Lower(body, IrRisks.None))), "Code with all guards");

        string bare = Cut(Lower(body, IrRisks.All));
        var random = new Random(11);
        foreach (IrRisks handled in Risks.Concat(Enumerable.Range(0, 100).Select(_ => (IrRisks)random.Next(1, (int)IrRisks.All))))
        {
            IrModule code = Lower(body, handled);
            string[] names = [.. Risks.Where(risk => (handled & risk) != 0).Select(IrWriter.GetName)];
            Check.Equal((handled, $"safe except for {string.Join(", ", names)}"), (code.Risks, FindPromise(code)), $"What the code promises if somebody handles {handled}");

            // If it promised everything, then just these guards would be missing.
            IReadOnlyList<string> missing = GuardChecker.Check(IrModule.Read(code.ToString().Replace(FindPromise(code), "safe", StringComparison.Ordinal)));
            string[] seen = [.. names.Where(name => name != "workgroup memory")];
            Check.Equal(string.Join(", ", seen), string.Join(", ", Risks.Select(IrWriter.GetName).Where(name => missing.Any(line => line.EndsWith($"no guard for {name}", StringComparison.Ordinal)))), $"The guards that are missing if somebody handles {handled}");
            Check.Equal((handled & IrRisks.WorkgroupMemory) == 0, code.ToString().Contains("%local_invocation_index", StringComparison.Ordinal), $"The shader clears memory if somebody handles {handled}.");

            // No guard comes twice.
            string first = code.ToString();
            Check.EqualText(first, Guards.Add(code, handled).ToString(), $"The code with guards once more, if somebody handles {handled}");
        }

        Check.Throws<FormatException>(() => IrModule.Read("fragment @main\nsafe except for loops"), "A text that ends behind its risks");
        // The code without guards stays as it is, and everybody who asks for guards gets a module of its own.
        ShaderProgram program = ShaderModule.Read($"{Declarations} @compute @workgroup_size(2) fn main() {{ {body} }}", (Extensions)~0).EntryPoints[0].Build(new Dictionary<string, double>(), new ShaderLimits());
        Check.EqualText(bare, Cut(program.Code!), "The code of the same program");
        IrModule[] safe = [program.WriteSafeCode()!, program.WriteSafeCode(IrRisks.Loops)!, program.WriteSafeCode()!];
        Check.EqualText(bare, Cut(program.Code!), "The same code after others have got it with guards");
        Check.Equal((IrRisks.None, IrRisks.Loops, false), (safe[0].Risks, safe[1].Risks, safe[0] == safe[2]), "What the others have");
        Check.EqualText(safe[0].ToString(), safe[2].ToString(), "The code with guards, twice");

        foreach (string text in new[] { "safe except for lops", "safe except", "safe except for", "safe except for loops,", "safe for loops" })
            Check.Throws<FormatException>(() => IrModule.Read($"fragment @main\n{text}\n\nfn @main() {{\n  return\n}}\n"), $"A text with \"{text}\"");
        Check.Equal(IrRisks.Loops | IrRisks.BufferIndices, IrModule.Read("fragment @main\nsafe except for loops, buffer indices // and nothing else\n\nfn @main() {\n  return\n}\n").Risks, "The risks in a text");
        Check.Equal(bare, Cut(Lower(body, IrRisks.All)), "The program after all of this");
    }

    private static void HarmlessCodeStays()
    {
        foreach (string body in new[]
                 {
                     "a[3] = 1; v[1] = 2;", "f = c[2][1];", "e[0] = 1; let q = &e[0u]; *q = 2;", "n = *bufferView<u32>(&b, 0);", "i = i / 7; i = 9 % 4; i %= -3; u = u / vec2(1, 2); u %= 4294967295;",
                     "let k = 5; i = k / -1; let j = -2147483647; i = j % -1; i = k / 3;", "n = n << 31; v = v >> vec2(0, 7); i <<= 1u;", "i = extractBits(i, 0, 32); n = insertBits(n, n, 31, 1); n = extractBits(n, 32, 0);",
                     "f = f32(i) + f32(n); let h = f16(f) + f16(i); f = f32(h); i = i32(n); n = u32(i); n = u32(i == 1); i = i32(bitcast<i32>(f));", "f = f / 0; f = f % f; v = -v; i = ~i; i = i * i - 1;",
                     "f = textureLoad(t, vec2(0), 0).x; f = textureLoad(m, vec2(0u), 0).x; u = textureDimensions(t); u = textureDimensions(t, 0); n = textureNumLevels(t);", "for (var j = 0; j < i; j++) { f += 1; }",
                     "switch i { case 1: { i = 2; } default: { } } if i == 3 { n = 4; } else { n++; }",
                 })
        {
            Check.EqualText(Cut(Lower(body, IrRisks.All)), Cut(Lower(body, IrRisks.None)), $"\"{body}\" with guards");
        }

        // A structure has a part for each number, and a pointer to something without parts has none.
        string text = Lower("p.b = 3;", IrRisks.WorkgroupMemory).ToString();
        Check.True(text.Contains("safe except for workgroup memory\n", StringComparison.Ordinal) && !text.Contains("min(", StringComparison.Ordinal), $"Nothing is wrong with a member: {text}");
    }

    /// <summary>Calculates something for many pairs of numbers, with guards, and returns what comes out.</summary>
    /// <param name="expression">What to calculate of <c>x</c> and <c>y</c>.</param>
    /// <param name="width">How many of them come at once, in a vector.</param>
    private static uint[] Calculate(string expression, (string X, string Y, string Result) types, (uint X, uint Y)[] pairs, int width)
    {
        string Write(string type) => width == 1 ? type : $"vec{width}<{type}>";
        string source = $"enable f16; @group(0) @binding(0) var<storage> xs : array<{Write(types.X)}>; @group(0) @binding(1) var<storage> ys : array<{Write(types.Y)}>; @group(0) @binding(2) var<storage, read_write> o : array<{Write(types.Result)}>; "
            + $"@compute @workgroup_size(1) fn main(@builtin(workgroup_id) id : vec3u) {{ let x = xs[id.x]; let y = ys[id.x]; o[id.x] = {expression}; }}";
        byte[] first = Pack(types.X, pairs.Select(pair => pair.X)), second = Pack(types.Y, pairs.Select(pair => pair.Y)), output = Pack(types.Result, pairs.Select(_ => 0xDEADBEEF));
        new IrMachine(WgslLoweringTests.Lower(source, handled: IrRisks.None), (0, 0, first), (0, 1, second), (0, 2, output)).Dispatch((uint)(pairs.Length / width));
        return types.Result == "f16" ? [.. MemoryMarshal.Cast<byte, ushort>(output).ToArray().Select(bits => (uint)bits)] : MemoryMarshal.Cast<byte, uint>(output).ToArray();

        static byte[] Pack(string type, IEnumerable<uint> numbers) => type == "f16" ? MemoryMarshal.AsBytes<ushort>([.. numbers.Select(bits => (ushort)bits)]).ToArray() : MemoryMarshal.AsBytes<uint>([.. numbers]).ToArray();
    }

    private static void NumbersAreRight()
    {
        (uint X, uint Y)[] pairs = [.. Edges.SelectMany(x => Edges.Select(y => (x, y)))];
        foreach (int width in new[] { 1, 2, 4 })
        {
            // Nothing can be divided by 0, and the least number has no counterpart above 0.
            Compare("x / y", "u32", "u32", (x, y) => y == 0 ? x : x / y);
            Compare("x % y", "u32", "u32", (x, y) => y == 0 ? 0 : x % y);
            Compare("x / y", "i32", "i32", (x, y) => y == 0 || (x == 0x80000000 && y == 0xFFFFFFFF) ? x : (uint)((int)x / (int)y));
            Compare("x % y", "i32", "i32", (x, y) => y == 0 || y == 0xFFFFFFFF ? 0 : (uint)((int)x % (int)y));
            Compare("x << y", "u32", "u32", (x, y) => x << (int)(y % 32));
            Compare("x >> y", "u32", "u32", (x, y) => x >> (int)(y % 32));
            Compare("x << y", "i32", "u32", (x, y) => x << (int)(y % 32));
            Compare("x >> y", "i32", "u32", (x, y) => (uint)((int)x >> (int)(y % 32)));

            void Compare(string expression, string left, string right, Func<uint, uint, uint> model)
            {
                uint[] found = Calculate(expression, (left, right, left), pairs, width);
                foreach ((int i, (uint x, uint y)) in pairs.Index())
                    Check.Equal(model(x, y), found[i], $"{expression} for {left} {(int)x} and {right} {(int)y}, {width} at once");
            }
        }

        // The same if one of them is known, which can come from a name that WGSL does not take for a constant.
        foreach (int number in new[] { 0, 1, -1, 3, int.MinValue })
        {
            string known = number == int.MinValue ? "i32(-2147483648)" : $"{number}i", list = $"vec2({known}, 7)";
            (uint X, uint Y)[] both = [.. Edges.Select(x => (x, x))];
            uint[][] found = [.. new[] { ("{{ let k = K; return x / k; }}", 1), ("{{ let k = K; return k / x; }}", 1), ("{{ let k = K; return x % k; }}", 1), ("{{ let k = L; return x / k; }}", 2), ("{{ let k = L; return k % x; }}", 2) }.Select(part =>
            {
                string type = part.Item2 == 1 ? "i32" : "vec2i", body = part.Item1.Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal).Replace("K", known, StringComparison.Ordinal).Replace("L", list, StringComparison.Ordinal);
                string source = $"@group(0) @binding(0) var<storage, read_write> o : array<{type}>; fn g(x : {type}) -> {type} {body} @compute @workgroup_size(1) fn main(@builtin(workgroup_id) id : vec3u) {{ o[id.x] = g(o[id.x]); }}";
                byte[] bytes = MemoryMarshal.AsBytes(Edges.AsSpan()).ToArray();
                new IrMachine(WgslLoweringTests.Lower(source, handled: IrRisks.None), (0, 0, bytes)).Dispatch((uint)(Edges.Length / part.Item2));
                return MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
            })];
            for (int i = 0; i < Edges.Length; i++)
            {
                (int x, int other) = ((int)Edges[i], i % 2 == 0 ? number : 7);
                Check.Equal((Divide(x, number), Divide(number, x), Rest(x, number), Divide(x, other), Rest(other, x)), ((int)found[0][i], (int)found[1][i], (int)found[2][i], (int)found[3][i], (int)found[4][i]), $"What comes of {x} and the constant {number}");
            }
        }

        static int Divide(int x, int y) => y == 0 || (x == int.MinValue && y == -1) ? x : x / y;
        static int Rest(int x, int y) => y is 0 or -1 ? 0 : x % y;

        // A number that is known to be too large counts in the same way as another one.
        foreach (uint bits in new uint[] { 0, 1, 31, 32, 33, 64, 0xFFFFFFFF })
        {
            string source = $"@group(0) @binding(0) var<storage, read_write> o : array<vec2u>; @compute @workgroup_size(1) fn main(@builtin(workgroup_id) id : vec3u) {{ let k = {bits}u; let m = vec2(3u, {bits}u); let x = o[id.x]; o[id.x] = vec2(x.x << k, u32(i32(x.y) >> k)) ^ (x >> m); }}";
            byte[] bytes = MemoryMarshal.AsBytes(Edges.AsSpan()).ToArray();
            new IrMachine(WgslLoweringTests.Lower(source, handled: IrRisks.None), (0, 0, bytes)).Dispatch((uint)Edges.Length / 2);
            uint[] found = MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
            for (int i = 0; i < found.Length; i += 2)
            {
                (uint x, uint y, int distance) = (Edges[i], Edges[i + 1], (int)(bits % 32));
                Check.Equal(((x << distance) ^ (x >> 3), (uint)((int)y >> distance) ^ (y >> distance)), (found[i], found[i + 1]), $"{x} and {y}, shifted by {bits}");
            }
        }

        // Of more bits than there are, only those count that are there.
        uint[] places = [0, 1, 5, 31, 32, 33, 0x80000000, 0xFFFFFFFF];
        (uint X, uint Y)[] ranges = [.. places.SelectMany(offset => places.Select(count => (offset, count)))];
        foreach ((string expression, string type, Func<int, uint, bool, bool> model) in new (string, string, Func<int, uint, bool, bool>)[]
                 {
                     ("extractBits(2779096485u, x, y)", "u32", (bit, _, isInside) => isInside), ("bitcast<u32>(extractBits(bitcast<i32>(2779096485u), x, y))", "u32", (bit, _, isInside) => isInside),
                 })
        {
            uint[] found = Calculate(expression, ("u32", "u32", type), ranges, 1);
            foreach ((int i, (uint offset, uint count)) in ranges.Index())
            {
                ulong bits = 2779096485, whole = 0;
                uint first = Math.Min(offset, 32), length = Math.Min(count, 32 - first);
                for (int bit = 0; bit < length; bit++)
                    whole |= (bits >> (int)(first + bit) & 1) << bit;
                if (expression.StartsWith("bitcast", StringComparison.Ordinal) && length > 0 && (whole >> (int)(length - 1) & 1) != 0)
                    whole |= ulong.MaxValue << (int)length;
                Check.Equal((uint)whole, found[i], $"{expression} for {offset} and {count}");
            }
        }

        uint[] inserted = Calculate("insertBits(2779096485u, 3735928559u, x, y)", ("u32", "u32", "u32"), ranges, 1);
        foreach ((int i, (uint offset, uint count)) in ranges.Index())
        {
            uint expected = 2779096485;
            for (ulong bit = 0; bit < 32; bit++)
            {
                if (bit >= offset && bit < (ulong)offset + count)
                    expected = (expected & ~(1u << (int)bit)) | ((3735928559u >> (int)(bit - offset) & 1) << (int)bit);
            }

            Check.Equal(expected, inserted[i], $"insertBits for {offset} and {count}");
        }

        // A number that is too large becomes the one next to it that both types have.
        double[] numbers = [0, -0.0, 0.5, -0.5, 1.9, -1.9, 65504, -65504, 2147483520, 2147483648, -2147483648, -2147483904, 4294967040, 4294967296, 1e20, -1e20, float.MaxValue, float.MinValue, double.PositiveInfinity, double.NegativeInfinity, double.NaN];
        foreach ((string type, double most) in new[] { ("f32", 0.0), ("f16", 65504.0) })
        {
            (uint X, uint Y)[] floats = [.. numbers.Select(number => (type == "f16" ? BitConverter.HalfToUInt16Bits((Half)number) : BitConverter.SingleToUInt32Bits((float)number), 0u))];
            uint[] whole = Calculate("i32(x)", (type, "u32", "i32"), floats, 1), positive = Calculate("u32(x)", (type, "u32", "u32"), floats, 1);
            foreach ((int i, double number) in numbers.Index())
            {
                double value = type == "f16" ? (double)(Half)number : number;
                if (!double.IsNaN(value))
                    Check.Equal(((int)Limit(value, int.MinValue, most > 0 ? most : 2147483520), (uint)Limit(value, 0, most > 0 ? most : 4294967040)), ((int)whole[i], positive[i]), $"The whole numbers for {type} {number}");
            }

            double Limit(double number, double least, double largest) => Math.Truncate(Math.Clamp(number, type == "f16" ? Math.Max(least, -65504) : least, largest));
        }
    }

    /// <summary>The number that an index stands for in the end: the last one of them all if it is too large, and also if it is below 0.</summary>
    private static uint Limit(uint index, uint count) => Math.Min(index, count - 1);

    private static void IndicesStayInside()
    {
        // Each of them has only numbers with 32 bits in it. The second number is how many of these there are from one part to the next.
        (string Type, uint Count, uint Stride, uint Inner)[] types =
        [
            ("array<u32, 3>", 3, 1, 0), ("vec2u", 2, 1, 0), ("vec3u", 3, 1, 0), ("vec4u", 4, 1, 0), ("array<vec2u, 3>", 3, 2, 2), ("array<vec3u, 2>", 2, 4, 3), ("array<array<u32, 2>, 3>", 3, 2, 2), ("mat3x2f", 3, 2, 2), ("mat2x3f", 2, 4, 3), ("array<u32, 1>", 1, 1, 0),
        ];
        uint[] indices = [0, 1, 2, 3, 4, 100, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFE, 0xFFFFFFFF];
        foreach ((string type, uint count, uint stride, uint inner) in types)
        {
            foreach (string space in new[] { "function", "private", "workgroup", "storage", "uniform", "immediate" })
            {
                if (space == "immediate" && type.StartsWith("array", StringComparison.Ordinal))
                    continue;
                bool isRead = space is "uniform" or "immediate", isShared = space is "storage" or "uniform" or "immediate";
                string scalar = type.EndsWith('f') ? "f32" : "u32", attributes = space is "storage" or "uniform" ? "@group(0) @binding(2) " : "";
                string variable = $"{attributes}var<{(space == "storage" ? "storage, read_write" : space)}> s : S;", part = inner == 0 ? "s.data[J]" : "s.data[J][K]";
                foreach (string kind in new[] { "i32", "u32" })
                {
                    string place = part.Replace("J", $"{kind}(k.x)", StringComparison.Ordinal).Replace("K", $"{kind}(k.y)", StringComparison.Ordinal);
                    string source = $"struct S {{ before : vec4u, data : {type}, after : vec4u }} {(space == "function" ? "" : variable)} @group(0) @binding(0) var<storage, read_write> o : array<u32>; @group(0) @binding(1) var<storage> k : vec2u; @group(0) @binding(3) var<storage> start : S; "
                        + $"@compute @workgroup_size(1) fn main() {{ {(space == "function" ? "var s : S;" : "")} {(isShared ? "" : "s = start;")} o[0] = bitcast<u32>({place}); {(isRead ? "" : $"{place} = {scalar}(77);")} "
                        + $"{(isShared ? "" : "result = s;")} }} {(isShared ? "" : "@group(0) @binding(4) var<storage, read_write> result : S;")}";
                    IrModule code = WgslLoweringTests.Lower(source, handled: IrRisks.None);
                    uint size = (uint)((IrPointerType)code.Variables.First(other => other.Name == (isShared ? "s" : "start")).Type).Target.Size!.Value;
                    foreach (uint first in indices)
                    {
                        foreach (uint second in inner == 0 ? [0] : indices)
                        {
                            uint[] memory = [.. Enumerable.Range(0, (int)size / 4).Select(i => 1000u + (uint)i)], output = [0], result = new uint[memory.Length];
                            byte[] shared = MemoryMarshal.AsBytes<uint>(memory).ToArray(), read = new byte[4], changed = new byte[size];
                            new IrMachine(code, (0, 0, read), (0, 1, MemoryMarshal.AsBytes<uint>([first, second]).ToArray()), (0, 2, shared), (0, 3, shared), (0, 4, changed)) { Immediates = shared }.Dispatch();

                            // In front of it there are 4 numbers.
                            int found = 4 + (int)(Limit(first, count) * stride + (inner == 0 ? 0 : Limit(second, inner)));
                            string what = $"{space} {type} with {kind} {(int)first} and {(int)second}";
                            Check.Equal(memory[found], BitConverter.ToUInt32(read), $"What a shader reads from {what}");
                            if (isRead)
                                continue;
                            uint[] after = MemoryMarshal.Cast<byte, uint>(isShared ? shared : changed).ToArray();
                            uint written = scalar == "f32" ? BitConverter.SingleToUInt32Bits(77) : 77;
                            for (int i = 0; i < after.Length; i++)
                                Check.True(after[i] == (i == found ? written : memory[i]) || (!isShared && IsPadding(i)), $"Number {i} is as it should be after a shader has written to {what}.");
                            Check.Equal(written, after[found], $"What a shader has written to {what}");
                        }
                    }

                    // Between the parts, and behind the last one.
                    bool IsPadding(int i) => i >= 4 && i < size / 4 - 4 && ((i - 4) / stride >= count || (i - 4) % stride >= Math.Max(inner, 1));
                }
            }
        }

        // Only the buffer knows how many elements these have.
        foreach ((string type, string expression, uint first, uint stride) in new[]
                 {
                     ("array<u32>", "s[J]", 0u, 1u), ("array<vec3u>", "s[J].y", 1u, 4u), ("struct", "s.b[J]", 1u, 1u), ("view", "(*bufferView<array<u32>>(&s, 8))[J]", 2u, 1u), ("sized view", "(*bufferArrayView<array<u32>>(&s, 4, 12))[J]", 1u, 1u),
                 })
        {
            foreach (uint length in new uint[] { 4, 8, 20 })
            {
                string store = type switch { "struct" => "T", "view" or "sized view" => "buffer", _ => type };
                string source = $"struct T {{ a : u32, b : array<u32> }} @group(0) @binding(0) var<storage, read_write> s : {store}; @group(0) @binding(1) var<storage, read_write> k : vec2u; "
                    + $"@compute @workgroup_size(1) fn main() {{ k.y = {expression.Replace("J", "k.x", StringComparison.Ordinal)}; {expression.Replace("J", "i32(k.x)", StringComparison.Ordinal)} = 77; }}";
                IrModule code = WgslLoweringTests.Lower(source, handled: IrRisks.None);
                foreach (uint index in indices)
                {
                    uint[] memory = [.. Enumerable.Range(0, (int)length).Select(i => 1000u + (uint)i)];
                    byte[] bytes = MemoryMarshal.AsBytes<uint>(memory).ToArray(), numbers = MemoryMarshal.AsBytes<uint>([index, 0]).ToArray();
                    new IrMachine(code, (0, 0, bytes), (0, 1, numbers)).Dispatch();
                    uint count = type == "sized view" ? 3 : (length - (type == "array<vec3u>" ? 0 : first)) / stride, found = first + Limit(index, count) * stride;
                    Check.Equal(memory[found], BitConverter.ToUInt32(numbers, 4), $"What a shader reads from {type} with {length} numbers at {(int)index}");
                    memory[found] = 77;
                    Check.Equal(string.Join(' ', memory), string.Join(' ', MemoryMarshal.Cast<byte, uint>(bytes).ToArray()), $"{type} with {length} numbers after a shader has written at {(int)index}");
                }
            }
        }
    }

    private static void ViewsFit()
    {
        // How many bytes each of them has at least, at what they begin, and the bytes of each further element.
        (string Type, string First, uint Least, uint Alignment, uint Before, uint Stride)[] types =
        [
            ("u32", "*p", 4, 4, 0, 0), ("vec2u", "(*p).x", 8, 8, 0, 0), ("vec3u", "(*p).x", 12, 16, 0, 0), ("vec4u", "(*p).x", 16, 16, 0, 0), ("mat2x2f", "bitcast<u32>((*p)[0].x)", 16, 8, 0, 0), ("array<vec2u, 2>", "(*p)[0].x", 16, 8, 0, 0), ("R", "(*p).a", 20, 4, 0, 0),
            ("array<u32>", "(*p)[0]", 4, 4, 0, 4), ("array<vec2u>", "(*p)[0].x", 8, 8, 0, 8), ("array<vec3u>", "(*p)[0].x", 16, 16, 0, 16), ("array<R>", "(*p)[0].a", 20, 4, 0, 20), ("T", "(*p).a", 12, 4, 8, 4), ("V", "(*p).a", 32, 16, 16, 16),
        ];
        var random = new Random(12);
        int fitting = 0;
        const int rounds = 2_000;
        for (int round = 0; round < rounds; round++)
        {
            (string type, string read, uint least, uint alignment, uint before, uint stride) = types[random.Next(types.Length)];
            string space = random.Next(4) switch { 0 => "open", 1 => "storage", 2 => "uniform", _ => "workgroup" };
            uint size = (least + 3) / 4 * 4 + 4 * (uint)random.Next(12);
            bool hasLength = stride > 0 && random.Next(2) == 0, isSigned = random.Next(2) == 0;
            uint offset = random.Next(2) == 0 ? alignment * (uint)random.Next(5) : Pick(), length = random.Next(2) == 0 ? before + stride * (uint)random.Next(1, 6) : Pick();
            string kind = isSigned ? "i32" : "u32", call = hasLength ? $"bufferArrayView<{type}>(&b, j, l)" : $"bufferView<{type}>(&b, j)";
            string count = stride == 0 ? "0" : type.StartsWith("array", StringComparison.Ordinal) ? "arrayLength(p)" : "arrayLength(&(*p).b)";
            string variable = space switch { "open" => "@group(0) @binding(0) var<storage> b : buffer", "workgroup" => $"var<workgroup> b : buffer<{size}>", _ => $"@group(0) @binding(0) var<{space}> b : buffer<{size}>" };
            (string place1, string length1) = (random.Next(4) == 0 ? $"{kind}({offset}u)" : $"{kind}(k.x)", random.Next(4) == 0 ? $"{kind}({length}u)" : $"{kind}(k.y)");
            string source = $"struct R {{ a : u32, b : array<u32, 4> }} struct T {{ a : vec2<u32>, b : array<u32> }} struct V {{ a : vec3u, b : array<vec3u> }} {variable}; @group(0) @binding(1) var<storage, read_write> k : vec4u; "
                .Replace("a : vec2<u32>", "a : u32, c : u32", StringComparison.Ordinal).Replace("a : vec3u", "@align(16) a : u32", StringComparison.Ordinal)
                + $"@compute @workgroup_size(1) fn main() {{ {(space == "workgroup" ? $"for (var i = 0u; i < {size}; i += 4) {{ *bufferView<u32>(&b, i) = i / 4; }}" : "")} let j = {place1}; let l = {length1}; let p = {call}; k.z = {read}; k.w = {count}; }}";
            byte[] buffer = MemoryMarshal.AsBytes<uint>([.. Enumerable.Range(0, (int)size / 4).Select(i => (uint)i)]).ToArray(), numbers = MemoryMarshal.AsBytes<uint>([offset, length, 0, 0]).ToArray();
            new IrMachine(WgslLoweringTests.Lower(source, handled: IrRisks.None), (0, 0, buffer), (0, 1, numbers)).Dispatch();

            // The length counts up to its last whole element, and there has to be one. Then the last place counts that is not behind the one that the shader wants, and that leaves enough room.
            uint wanted = hasLength ? before : least;
            while (hasLength && ((ulong)wanted + stride <= Math.Min(length, size) || wanted < least))
                wanted += stride;
            uint start = 0;
            for (uint place = 0; place <= offset && place + wanted <= size; place += alignment)
                start = place;
            uint elements = stride == 0 ? 0 : ((hasLength ? wanted : size - start) - before) / stride;
            string what = $"{call} for {(int)offset} and {(int)length}, where the buffer is {space} and has {size} bytes";
            Check.Equal((start / 4, elements), (BitConverter.ToUInt32(numbers, 8), BitConverter.ToUInt32(numbers, 12)), $"Where the view begins and how many elements it has: {what}");
            fitting += offset == start && (!hasLength || length == wanted) ? 1 : 0;

            uint Pick() => random.Next(4) == 0 ? Edges[random.Next(Edges.Length)] : (uint)random.Next((int)size + 8);
        }

        Check.True(fitting > rounds / 4 && fitting < rounds * 3 / 4, $"{fitting} of {rounds} views fit as they are.");

        // With numbers of 16 bits, a buffer can have half a number with 32 bits at its end.
        IrModule half = WgslLoweringTests.Lower("enable f16; var<workgroup> b : buffer<6>; @group(0) @binding(0) var<storage, read_write> o : array<f32, 3>; @group(0) @binding(1) var<storage> k : u32; "
            + "@compute @workgroup_size(1) fn main() { o[0] = f32(*bufferView<f16>(&b, k)); *bufferView<f16>(&b, k) = 5; o[1] = f32(*bufferView<f16>(&b, 4)); o[2] = f32(*bufferView<f16>(&b, 0)); }", handled: IrRisks.None);
        foreach ((uint offset, string expected) in new[] { (0u, "0 0 5"), (1u, "0 0 5"), (3u, "0 0 0"), (4u, "0 5 0"), (5u, "0 5 0"), (6u, "0 5 0"), (0xFFFFFFFF, "0 5 0") })
        {
            byte[] output = new byte[12];
            new IrMachine(half, (0, 0, output), (0, 1, BitConverter.GetBytes(offset))).Dispatch();
            Check.Equal(expected, string.Join(' ', MemoryMarshal.Cast<byte, float>(output).ToArray()), $"A view of 16 bits at {offset}");
        }
    }

    private static void TexelsAreThere()
    {
        (string Type, int Dimensions, string More)[] types =
        [
            ("texture_1d<f32>", 1, "level"), ("texture_2d<i32>", 2, "level"), ("texture_2d_array<u32>", 2, "layer level"), ("texture_3d<f32>", 3, "level"), ("texture_multisampled_2d<f32>", 2, "sample"), ("texture_depth_2d", 2, "level"),
            ("texture_depth_2d_array", 2, "layer level"), ("texture_depth_multisampled_2d", 2, "sample"), ("texture_external", 2, ""), ("texture_storage_1d<r32uint, read_write>", 1, "store"), ("texture_storage_2d<r32sint, read>", 2, ""),
            ("texture_storage_2d_array<r32float, read_write>", 2, "layer store"), ("texture_storage_3d<r32uint, read_write>", 3, "store"), ("texture_storage_2d<rgba8unorm, write>", 2, "only store"),
        ];
        var random = new Random(13);
        int wrong = 0, stored = 0;
        foreach ((string type, int dimensions, string more) in types)
        {
            bool isStorage = type.StartsWith("texture_storage", StringComparison.Ordinal), isDepth = type.StartsWith("texture_depth", StringComparison.Ordinal), isOnlyStore = more == "only store";
            string channel = type.Contains("i32", StringComparison.Ordinal) || type.Contains("sint", StringComparison.Ordinal) ? "i32" : type.Contains("u32", StringComparison.Ordinal) || type.Contains("uint", StringComparison.Ordinal) ? "u32" : "f32";
            for (int round = 0; round < 60; round++)
            {
                string kind = random.Next(2) == 0 ? "i32" : "u32", other = random.Next(2) == 0 ? "i32" : "u32";
                string place = dimensions == 1 ? $"{kind}(k[0])" : $"vec{dimensions}<{kind}>({string.Join(", ", Enumerable.Range(0, dimensions).Select(i => $"{kind}(k[{i}])"))})";
                string layer = more.Contains("layer", StringComparison.Ordinal) ? $", {other}(k[3])" : "", last = more.Contains("level", StringComparison.Ordinal) || more.Contains("sample", StringComparison.Ordinal) ? $", {kind}(k[4])" : "";
                string load = $"textureLoad(t, {place}{layer}{last})", result = isDepth ? $"vec4({load})" : load;
                string source = $"@group(0) @binding(0) var t : {type}; @group(0) @binding(1) var<storage> k : array<u32, 5>; @group(0) @binding(2) var<storage, read_write> o : vec4<{channel}>; "
                    + $"@compute @workgroup_size(1) fn main() {{ {(isOnlyStore ? "" : $"o = {result};")} {(more.Contains("store", StringComparison.Ordinal) ? $"textureStore(t, {place}{layer}, vec4<{channel}>(1, 2, 3, 4));" : "")} }}";
                uint[] size = [.. Enumerable.Range(0, dimensions).Select(_ => (uint)random.Next(1, 9))];
                uint layers = layer == "" ? 1 : (uint)random.Next(1, 4), levels = more.Contains("level", StringComparison.Ordinal) ? (uint)random.Next(1, 4) : 1, samples = more == "sample" ? 4u : 1;
                uint[] numbers = [.. Enumerable.Range(0, 5).Select(i => random.Next(3) == 0 ? Edges[random.Next(Edges.Length)] : (uint)random.Next(i < 3 ? 8 : 4))];

                // Without guards, the machine does what it should by itself. With them, it stops if a shader asks for something that is not there.
                string[] results = [.. new[] { IrRisks.All, IrRisks.None }.Select(handled =>
                {
                    var texture = new MachineTexture(size, layers, levels, samples);
                    byte[] output = new byte[16];
                    new IrMachine(WgslLoweringTests.Lower(source, handled: handled), (0, 0, texture), (0, 1, MemoryMarshal.AsBytes<uint>(numbers).ToArray()), (0, 2, output)).Dispatch();
                    return $"{string.Join(' ', MemoryMarshal.Cast<byte, uint>(output).ToArray())} {string.Join(' ', texture.Written)}";
                })];
                Check.Equal(results[0], results[1], $"What \"{source}\" reads and writes for {string.Join(' ', numbers.Select(number => (int)number))} in a texture of {string.Join(" x ", size)} with {layers} layers, {levels} levels and {samples} samples");
                wrong += numbers.Take(dimensions).Zip(size).Any(pair => pair.First >= pair.Second) ? 1 : 0;
                stored += results[0].Contains('(', StringComparison.Ordinal) ? 1 : 0;

                if (isStorage || isOnlyStore || isDepth)
                    continue;

                // The texel says where it was.
                uint level = samples > 1 ? 0 : Limit(numbers[4], levels), row = (dimensions < 2 ? 0 : Near(1)) + 100 * (dimensions < 3 ? 0 : Near(2));
                uint[] expected = [Near(0), row, layer == "" ? 0 : Limit(numbers[3], layers), samples > 1 ? Limit(numbers[4], samples) : last == "" ? 0 : level];
                string bits = string.Join(' ', expected.Select(number => channel == "f32" ? BitConverter.SingleToUInt32Bits(number) : number));
                Check.Equal($"{bits} ", results[1], $"The texel that \"{source}\" reads for {string.Join(' ', numbers.Select(number => (int)number))} in a texture of {string.Join(" x ", size)} with {layers} layers, {levels} levels and {samples} samples");

                uint Near(int axis) => Limit(numbers[axis], Math.Max(size[axis] >> (int)level, 1));
            }
        }

        Check.True(wrong > 300 && stored is > 20 and < 200, $"{wrong} of these are outside, and {stored} texels were written.");

        // The size of a level that is not there is that of the last one.
        IrModule sizes = WgslLoweringTests.Lower("@group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var<storage, read_write> k : vec3u; @compute @workgroup_size(1) fn main() { let s = textureDimensions(t, k.x); k.y = s.x; k.z = textureDimensions(t, i32(k.x)).y; }", handled: IrRisks.None);
        foreach ((uint level, string expected) in new[] { (0u, "0 16 8"), (1u, "1 8 4"), (2u, "2 4 2"), (3u, "3 4 2"), (0xFFFFFFFF, "4294967295 4 2") })
        {
            byte[] numbers = MemoryMarshal.AsBytes<uint>([level, 0, 0, 0]).ToArray();
            new IrMachine(sizes, (0, 0, new MachineTexture([16, 8], levels: 3)), (0, 1, numbers)).Dispatch();
            Check.Equal(expected, string.Join(' ', MemoryMarshal.Cast<byte, uint>(numbers)[..3].ToArray()), $"The size of level {level}");
        }
    }

    private static bool HasLoopGuard(IrModule code) => code.ToString().Contains("%overflows", StringComparison.Ordinal);

    private static void LoopsEnd()
    {
        foreach (string body in new[]
                 {
                     "for (var j = 0; j < i; j++) { }", "for (var j = 0u; j < n; j += 1) { n = 7; }", "for (var j = i; j > 0; j--) { if j == 3 { continue; } }", "for (var j = 9u; j > n; j = j - 1) { }", "for (var j = 0; j <= 10; j += 3) { }",
                     "for (var j = 0u; j < 4294967295; j++) { }", "for (var j = 0u; j < 4294967290; j += 6) { }", "for (var j = 5; j >= 0; j -= 2) { }", "for (var j = 5u; j >= 2; j -= 2) { }", "for (var j = 0; 9 > j; j++) { }", "for (var j = 0; 9 >= j; j++) { }",
                     "var j = 0; while j < 9 { j++; }", "var j = 0; while !(j >= 9) { n = 1; j += 2; }", "var j = 0; loop { if j >= 9 { break; } continuing { j += 2; } }", "var j = 0; loop { let k = j; if !(k < 9) { return; } j = k + 1; }",
                     "var j = 0; loop { j++; if j > 4 { break; } }", "var j = 0; loop { let k = j; j = k + 1; if k > 4 { break; } }", "for (var j = 0; j < 8; j++) { for (var k = j; k < 8; k++) { n++; } }", "for (var j = 9; j > i; j += -1) { }",
                     "for (var j = 0u; 4294967295 > j; j++) { }", "for (var j = 5u; 0 < j; j--) { }", "var j = 9u; loop { if j <= 0 { break; } j--; }", "var j = 0u; loop { if j >= 4294967295 { break; } j++; }", "var j = 0u; loop { if 4294967295 <= j { break; } j++; }",
                     "for (var j = 0u; j <= 4294967293; j += 2) { }", "for (var j = 5u; j > 1; j -= 2) { }", "for (var j = 5; j >= -2147483646; j -= 2) { }", "for (var j = 5; j > -2147483647; j -= 2) { }",
                     "for (var j = 0; j < 8; j++) { switch i { case 1: { continue; } default: { break; } } }", "var j = 0; while j < 9 { n = 1; while i == 2 { i = 3; continue; } j++; }",
                 })
        {
            string inner = body.Contains("while i == 2", StringComparison.Ordinal) ? "%overflows_2" : "%overflows";
            Check.True(!Lower(body, IrRisks.None).ToString().Contains(inner, StringComparison.Ordinal), $"\"{body}\" ends by itself.");
        }

        foreach (string body in new[]
                 {
                     // It can count past the limit, or begin again at the other end.
                     "for (var j = 0; j <= i; j++) { }", "for (var j = 0u; j < n; j += 2) { }", "for (var j = 0u; j < 4294967291; j += 6) { }", "for (var j = 5u; j >= 0; j--) { }", "for (var j = 5u; j >= 1; j -= 2) { }", "for (var j = 0; j <= 2147483647; j++) { }", "for (var j = 0; j != i; j++) { }",
                     "var j = 9u; loop { if j < 1 { break; } j -= 2; }", "var j = 0u; loop { if j > 4294967295 { break; } j++; }", "var j = 0; loop { if 2147483646 < j { break; } j += 2; }",
                     "for (var j = 0u; j <= 4294967294; j += 2) { }", "for (var j = 5u; j > 0; j -= 2) { }", "for (var j = 5; j > -2147483648; j -= 2) { }", "for (var j = 0; j <= 9; j += 0) { }", "for (var j = 9; j >= 0; j -= 0) { }", "for (var j = 9; j > 0; j -= 0) { }",
                     "for (var j = 9; j > i; j -= 2) { }", "for (var j = 9; j >= i; j--) { }", "for (var j = 9; j >= -2147483647; j -= 2) { }",

                     // It counts the wrong way, or not at all.
                     "for (var j = 0; j < 9; j--) { }", "for (var j = 0; j > 9; j++) { }", "for (var j = 0; j < 9; j += 0) { }", "for (var j = 0; j < 9; ) { }", "for (var j = 0; j < 9; j += i) { }", "for (var j = 1; j < 9; j *= 2) { }", "for (var j = 0; j < 9; j = i + 1) { }",
                     "for (i = 0; i < 9; i++) { }", "var j = 0; let k = j; loop { if k > 9 { break; } j++; }", "var j = 0; let k = j; loop { if j > 9 { break; } j = k + 1; }", "loop { var j = 0; if j > 9 { break; } j++; }", "var j = 0; let k = j > 9; loop { if k { break; } j++; }",

                     // Not every round gets there, or the variable changes somewhere else too.
                     "var j = 0; while j < 9 { if i == 1 { continue; } j++; }", "var j = 0; loop { if i == 1 { continue; } if j > 9 { break; } continuing { j++; } }", "var j = 0; while j < 9 { if i == 1 { j++; } }", "for (var j = 0; j < 9; j++) { j--; }", "for (var j = 0; j < 9; j--) { j++; }", "for (var j = 0u; j < 9; j++) { change(&j); }",
                     "for (var j = 0; j < 9; j++) { if i == 1 { j = 0; } }", "var j = 0; loop { if j > 9 { if i == 1 { continue; } break; } continuing { j++; } }", "var j = 0; loop { if j > 9 { if i == 1 { break; } } j++; }",

                     // Another number decides.
                     "while i < 9 { }", "loop { if i == 1 { break; } }", "for (var j = 0; j < 9 && i < 3; j++) { }", "var j = 0f; while j < 9 { j += 1; }", "loop { continuing { break if i == 1; } }", "f = never().x;", "for (var j = 0; f < 9; j++) { }",
                 })
        {
            Check.True(HasLoopGuard(Lower(body, IrRisks.None)), $"\"{body}\" may go on forever.");
        }

        // Nobody can wait for the end of 2^64 rounds. So these begin a little before it.
        foreach ((string expected, string body) in new[]
                 {
                     ("6 1", "loop { o[0]++; if o[7] == 1 { break; } } o[1] = 1;"), ("6 5", "o[1] = give();"), ("18 1", "for (var j = 0; j < 3; j++) { while true { o[0]++; } } o[1] = 1;"), ("6 1", "loop { o[0]++; continue; continuing { break if o[7] == 1; } } o[1] = 1;"),
                     ("6 1", "loop { switch o[7] { case 1: { break; } default: { } } o[0]++; if o[7] == 2 { break; } } o[1] = 1;"), ("3 1", "var j = 0; while j != 3 { j++; o[0]++; } o[1] = 1;"), ("3 4", "loop { o[0]++; if o[0] == 3 { o[1] = 4; break; } }"), ("6 0", "loop { o[0]++; if o[7] == 1 { return; } } o[1] = 1;"),
                 })
        {
            string text = WgslLoweringTests.Lower($"@group(0) @binding(0) var<storage, read_write> o : array<i32, 8>; fn give() -> i32 {{ loop {{ o[0]++; if o[7] == 1 {{ return 7; }} }} }} @compute @workgroup_size(1) fn main() {{ {body.Replace("give()", "give() + 5", StringComparison.Ordinal)} }}", handled: IrRisks.None).ToString();
            string late = string.Join('\n', text.Split('\n').Select(line => line.Contains("%rounds", StringComparison.Ordinal) && line.EndsWith("var 0u", StringComparison.Ordinal) ? line.Replace("var 0u", "var 4294967289u", StringComparison.Ordinal)
                : line.Contains("%overflows", StringComparison.Ordinal) && line.EndsWith("var 0u", StringComparison.Ordinal) ? line.Replace("var 0u", "var 4294967295u", StringComparison.Ordinal) : line));
            Check.True(late != text, $"\"{body}\" has a loop with a guard.");
            byte[] output = new byte[32];
            new IrMachine(IrModule.Read(late), (0, 0, output)) { MostSteps = 2_000 }.Dispatch();
            Check.Equal(expected, string.Join(' ', MemoryMarshal.Cast<byte, int>(output)[..2].ToArray()), $"What \"{body}\" does up to the end");
        }

        // The guard needs 2^32 rounds before the second number moves on at all.
        byte[] counted = new byte[32];
        string early = WgslLoweringTests.Lower("@group(0) @binding(0) var<storage, read_write> o : array<i32, 8>; @compute @workgroup_size(1) fn main() { loop { o[0]++; if o[0] == 20 { break; } } }", handled: IrRisks.None).ToString();
        new IrMachine(IrModule.Read(early.Replace("%rounds : ptr<function, u32, read_write> = var 0u", "%rounds : ptr<function, u32, read_write> = var 4294967286u", StringComparison.Ordinal)), (0, 0, counted)).Dispatch();
        Check.Equal(20, BitConverter.ToInt32(counted), "The rounds of a loop that goes past 2^32 of them");

        // An entry point returns a zero for each of its outputs.
        string outputs = WgslLoweringTests.Lower("struct O { @builtin(position) p : vec4f, @location(0) @interpolate(flat) a : vec2u } var<private> i : i32; @vertex fn main() -> O { loop { if i == 1 { return O(vec4f(1), vec2u(2)); } } }", handled: IrRisks.None).ToString();
        Check.True(outputs.Contains("        return zero<vec4<f32>>, zero<vec2<u32>>\n", StringComparison.Ordinal), $"The loop ends with zeros: {outputs}");
    }

    private static void CountingLoopsEnd()
    {
        // Each of these begins near its limit. If it does not count there, it never ends in this time.
        var random = new Random(14);
        int guarded = 0;
        const int rounds = 2_000;
        for (int round = 0; round < rounds; round++)
        {
            bool isSigned = random.Next(2) == 0, isKnown = random.Next(3) > 0, isMirrored = random.Next(2) == 0;
            long least = isSigned ? int.MinValue : 0, most = isSigned ? int.MaxValue : uint.MaxValue;
            long[] limits = [least, least + 1, least + 2, least + 5, most - 5, most - 2, most - 1, most, 0, 1, 7, isSigned ? -1 : 9];
            long limit = limits[random.Next(limits.Length)], step = random.Next(5) switch { 0 => random.Next(2, 8), _ => 1 };
            string sign = random.Next(8) switch { 0 => "==", 1 => "!=", 2 or 3 => "<", 4 => "<=", 5 or 6 => ">", _ => ">=" };
            bool isUp = random.Next(4) == 0 ? random.Next(2) == 0 : sign[0] == '<';
            long start = Math.Clamp(limit + random.Next(-20, 21), least, most);
            string type = isSigned ? "i32" : "u32", bound = isKnown ? Write(limit) : "k.y", comparison = isMirrored ? $"{bound} {Mirror(sign)} j" : $"j {sign} {bound}", change = $"j {(isUp ? "+" : "-")}= {step};";
            int way = random.Next(7);
            string body = way switch
            {
                0 => $"while {comparison} {{ n++; {change} }}",
                1 => $"loop {{ if !({comparison}) {{ break; }} n++; continuing {{ {change} }} }}",
                2 => $"loop {{ n++; if {comparison} {{ }} else {{ break; }} {change} }}",
                3 => $"loop {{ {change} if !({comparison}) {{ break; }} n++; }}",
                4 => $"while {comparison} {{ if n == 3 {{ continue; }} n++; {change} }}",
                5 => $"loop {{ if {(isMirrored ? $"{bound} {Mirror(Opposite(sign))} j" : $"j {Opposite(sign)} {bound}")} {{ break; }} n++; {change} }}",
                _ => $"for (; {comparison}; {change[..^1]}) {{ n++; if n == 2 {{ continue; }} }}",
            };
            IrModule code = WgslLoweringTests.Lower($"@group(0) @binding(0) var<storage> k : array<{type}, 2>; var<private> n : i32; @compute @workgroup_size(1) fn main() {{ var j = k[0]; {body} }}".Replace("k.y", "k[1]", StringComparison.Ordinal), handled: IrRisks.None);
            if (HasLoopGuard(code))
            {
                guarded++;
                continue;
            }

            // If the first step comes before the first look, it can begin again at the other end, but only this once. That would take too long here.
            long next = start + (isUp ? step : -step);
            if (way == 3 && (next < least || next > most))
                continue;
            byte[] numbers = [.. BitConverter.GetBytes((uint)start), .. BitConverter.GetBytes((uint)limit)];
            new IrMachine(code, (0, 0, numbers)) { MostSteps = 2_000 }.Dispatch();

            string Write(long number) => isSigned ? number == int.MinValue ? "i32(-2147483648)" : $"{number}i" : $"{number}u";
        }

        Check.True(guarded is > rounds / 4 and < rounds * 3 / 4, $"{guarded} of {rounds} loops have a guard.");

        static string Mirror(string sign) => sign[0] == '<' ? $">{sign[1..]}" : sign[0] == '>' ? $"<{sign[1..]}" : sign;
        static string Opposite(string sign) => sign switch { "<" => ">=", "<=" => ">", ">" => "<=", ">=" => "<", "==" => "!=", _ => "==" };
    }

    private static void MemoryIsCleared()
    {
        var random = new Random(15);
        string[] scalars = ["u32", "i32", "f32", "f16", "bool", "vec2<f16>", "vec3<f32>", "vec4<u32>", "vec3<bool>", "mat2x3<f32>", "mat4x2<f16>"];
        for (int round = 0; round < 400; round++)
        {
            // A few structures, each with parts of those before it.
            var structures = new List<string>();
            int count = random.Next(3);
            for (int i = 0; i < count; i++)
                structures.Add($"struct S{i} {{ {string.Join(", ", Enumerable.Range(0, random.Next(1, 4)).Select(member => $"m{member} : {Make(2, i)}"))} }}");
            string[] variables = [.. Enumerable.Range(0, random.Next(1, 4)).Select(i => $"var<workgroup> v{i} : {(random.Next(6) == 0 ? $"buffer<{2 * random.Next(1, 40)}>" : Make(3, count))};")];
            (uint X, uint Y, uint Z) size = ((uint)random.Next(1, 7), (uint)random.Next(1, 4), (uint)random.Next(1, 3));
            string source = $"enable f16; {string.Join(' ', structures)} {string.Join(' ', variables)}";
            ShaderModule module = ShaderModule.Read(source, (Extensions)~0);
            Check.Equal("", string.Join(' ', module.Problems), $"What is wrong with {source}");

            // The entry point does nothing else. Sometimes it has the number of its invocation already.
            var types = new TypeMap();
            IrVariable[] memory = [.. module.Order.OfType<VariableDeclaration>().Select(variable => new IrVariable((IrPointerType)types.Get(variable.ResolvedType), variable.Name.Text))];
            ShaderValue[] inputs = random.Next(2) == 0 ? [] : [new() { Name = "id", Scalar = ShaderScalar.U32, Count = 3, BuiltIn = "workgroup_id" }, new() { Name = "me", Scalar = ShaderScalar.U32, Count = 1, BuiltIn = "local_invocation_index" }];
            var main = new IrFunction("main", [.. inputs.Select(input => new IrParameter(IrModule.FindType(input), input.Name))], IrType.None);
            main.Body.Add(new IrReturn());
            IrModule code = WgslLoweringTests.CheckCode(Guards.Add(new IrModule(ShaderStages.Compute, inputs, [], memory, [main]) { WorkgroupSize = size }, IrRisks.None), source);
            uint invocations = size.X * size.Y * size.Z;
            Check.Equal(inputs.Length > 0 ? 2 : invocations > 1 ? 1 : 0, code.Inputs.Count, $"The inputs of {source} with {invocations} invocations");
            Check.Equal(invocations > 1, code.ToString().Contains("workgroupBarrier()", StringComparison.Ordinal), $"The invocations of {source} wait for each other if there are {invocations}.");

            var machine = new IrMachine(code);
            machine.Dispatch(2);
            foreach (IrVariable variable in code.Variables)
                Check.True(IsZero(((IrPointerType)variable.Type).Target, machine.GetMemory(variable).Span), $"'{variable.Name}' is all zero after {invocations} invocations have begun with {source}.");
        }

        // No invocation has to do all the work. Here, each has 16 of 1024 elements.
        IrModule large = WgslLoweringTests.Lower("var<workgroup> v : array<array<u32, 32>, 32>; @compute @workgroup_size(8, 8) fn main() { v[3][4]++; }", handled: IrRisks.None);
        new IrMachine(large) { MostSteps = 17 * 20 }.Dispatch();

        // Nothing depends on the number of an invocation that is alone, and a structure needs only one instruction.
        string alone = WgslLoweringTests.Lower("struct S { a : vec2f, b : i32 } var<workgroup> v : S; @compute @workgroup_size(1) fn main() { v.b = 1; }", handled: IrRisks.None).ToString();
        Check.True(alone.Contains("fn @main() {\n  store workgroup @v, zero<$S>\n  %1 : ptr<workgroup, i32, read_write> = access @v, 1u\n", StringComparison.Ordinal), $"One instruction clears the memory: {alone}");

        // A shader without such memory has nothing to clear.
        string without = Lower("i = 1;", IrRisks.None).ToString();
        Check.True(!without.Contains("workgroupBarrier", StringComparison.Ordinal) && !without.Contains("local_invocation_index", StringComparison.Ordinal), $"Nothing is cleared: {without}");

        string Make(int depth, int known) => random.Next(depth > 0 ? 6 : 3) switch
        {
            0 => "atomic<u32>",
            1 when known > 0 => $"S{random.Next(known)}",
            1 or 2 => scalars[random.Next(scalars.Length)],
            _ => $"array<{Make(depth - 1, known)}, {random.Next(1, 7)}>",
        };
    }

    private static bool IsZero(IrType type, ReadOnlySpan<byte> bytes)
    {
        switch (type)
        {
            case IrAtomicType { Content: var content }:
                return IsZero(content, bytes);
            case IrBufferType or IrScalarType:
                return !bytes[..(int)type.Size!.Value].ContainsAnyExcept((byte)0);
            case IrStructType { Members: var members }:
                foreach (IrMember member in members)
                {
                    if (!IsZero(member.Type, bytes[(int)member.Offset..]))
                        return false;
                }

                return true;
            default:
                uint stride = type switch { IrArrayType array => array.Stride, IrMatrixType matrix => matrix.Stride, _ => type.GetPart(0).Size!.Value };
                for (uint i = 0; i < type.PartCount; i++)
                {
                    if (!IsZero(type.GetPart(i), bytes[(int)(i * stride)..]))
                        return false;
                }

                return true;
        }
    }
}
