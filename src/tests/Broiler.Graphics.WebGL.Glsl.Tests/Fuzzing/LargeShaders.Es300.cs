using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>The recipes that need GLSL ES 3.00 (roadmap M8-9).</summary>
internal static partial class LargeShaders
{
    private const string HeadOfEs300 = "#version 300 es\nprecision highp float; precision highp int; out vec4 color; uniform float u; uniform int k; uniform vec4 w; uniform uvec4 b;\n";

    /// <summary>As in <see cref="ForDriver"/>, these ask a lot of the driver.</summary>
    public static IReadOnlyList<(string Name, Func<int, string> Make)> ForDriverOfEs300 { get; } =
    [
        // Labels and jumps.
        ("labels", n => ShaderOfEs300("float a = u; switch (k) { " + Many(n, i => $"case {i}: a = a * {i}.0 + u; break; ") + "} color = vec4(a);")),
        ("labels that go on with the next one", n => ShaderOfEs300("float a = u; switch (k) { " + Many(n, i => $"case {i}: a = a * {i}.0 + u; ") + "} color = vec4(a);")),
        ("short switches", n => ShaderOfEs300("float a = u; " + Many(n, i => $"switch (k + {i}) {{ case 1: a += u; break; case 7: a *= u; default: a += 2.0; }} ") + "color = vec4(a);")),
        ("switches inside each other", n => ShaderOfEs300("float a = u; " + Many(Math.Min(n, 200), i => $"switch (k + {i}) {{ case 1: a += u; break; default: ") + Many(Math.Max(n / 200, 1), _ => "a += u; ") + Many(Math.Min(n, 200), _ => "a *= u; } ") + "color = vec4(a);")),
        ("a switch in a loop", n => ShaderOfEs300("float a = u; for (int i = 0; i < 30; i++) switch (i + k) { " + Many(n, i => $"case {i}: a += u; {(i % 3 == 0 ? "continue" : "break")}; ") + "} color = vec4(a);")),
        ("variables of a switch", n => ShaderOfEs300("float a = u; switch (k) { case 1: " + Many(n, i => $"vec4 a{i} = w * {i}.0; a += a{i}.x; ") + "} color = vec4(a);")),

        // Loops that nobody can count.
        ("while", n => ShaderOfEs300("float a = u; int i; " + Many(n, _ => "i = 0; while (i < k) { i++; a = a * u + 1.0; } ") + "color = vec4(a);")),
        ("do", n => ShaderOfEs300("float a = u; int i; " + Many(n, _ => "i = 0; do a = a * u + 1.0; while (i++ < k); ") + "color = vec4(a);")),

        // Mesa would get more than 80 of these in one loop wrong, and then the loop could go on forever.
        ("loops that end in the middle", n => ShaderOfEs300("float a = u; " + Many((n + 39) / 40, _ => "for (;;) { " + Many(Math.Min(n, 40), i => $"a += u; if (a > {i}.0) continue; if (k > {i}) break; ") + "break; } ") + "color = vec4(a);")),
        ("loops inside each other", n => ShaderOfEs300("float a = u; int i; " + Many(Math.Min(n, 200), _ => "while (i++ < k) { ") + Many(Math.Max(n / 200, 1), _ => "a = a * u + 1.0; ") + Many(Math.Min(n, 200), _ => "} ") + "color = vec4(a);")),

        // Arrays as values.
        ("arrays that are copied", n => ShaderOfEs300("vec4 p[16], q[16]; p[k] = w; " + Many(n, i => i % 2 == 0 ? "q = p; q[k] += w; " : "p = q; p[1] += w; ") + "color = p[1] + q[k];")),
        ("large arrays that are copied", n => ShaderOfEs300("vec4 p[256], q[256]; p[k] = w; " + Many(n, i => i % 2 == 0 ? "q = p; " : "p = q; ") + "color = p[1] + q[k];")),
        ("matrices that are exchanged", n => ShaderOfEs300("mat4 p[3], q; p[k] = mat4(u); " + Many(n, i => $"q = p[{i % 3}]; p[{i % 3}] = p[{(i + 1) % 3}]; p[{(i + 1) % 3}] = q; ") + "color = p[k][1];")),
        ("long arrays that are exchanged", n => ShaderOfEs300("float p[100], q[100]; p[k] = u; " + Many(n, _ => "{ float t[100] = p; p = q; q = t; } ") + "color = vec4(p[k], q[k], 0.0, 1.0);")),
        ("arrays that are compared", n => ShaderOfEs300("vec4 p[16], q[16]; p[k] = w; q[1] = w; bool c = true; " + Many(n, _ => "c = c || p == q; ") + "color = vec4(c);")),
        ("arrays that come from a function", n => HeadOfEs300 + "float[32] f(float a[32]) { a[k] += u; return a; }\nvoid main() { float a[32]; " + Many(n, _ => "a = f(a); ") + "color = vec4(a[1]); }"),
        ("arrays that are made", n => ShaderOfEs300("float a = u; " + Many(n, i => $"a += float[](a, u, {i}.0, 1.0, w.x, w.y, 2.0, 3.0)[k]; ") + "color = vec4(a);")),
        ("one array that is made", n => ShaderOfEs300($"float[] a = float[]({Many(n, i => i % 5 == 0 ? "u, " : $"{i}.0, ")}u); color = vec4(a[k]);")),
        ("structures that are chosen", n => HeadOfEs300 + $"struct S {{ {Many(16, i => $"vec2 a{i}; ")}}};\nvoid main() {{ S s, t; s.a1 = w.xy; " + Many(n, i => $"{(i % 2 == 0 ? "s" : "t")} = k > {i} ? s : t; ") + "color = vec4(s.a1, t.a1); }"),
        ("structures from a block", n => HeadOfEs300 + "struct S { mat4 a; vec3 b[4]; }; uniform B { S s[16]; } box;\nvoid main() { vec4 a = w; " + Many(n, i => $"{{ S t = box.s[k + {i}]; a += t.a[1] + t.b[k].xyzz; }} ") + "color = a; }"),
        ("matrices from a block", n => HeadOfEs300 + "layout(row_major) uniform B { mat4x3 m[32]; };\nvoid main() { vec4 a = w; " + Many(n, i => $"a.xyz += m[k + {i}] * a; ") + "color = a; }"),

        // Numbers and matrices.
        ("bits", n => ShaderOfEs300("ivec4 a = ivec4(k); " + Many(n, i => $"a = (a << (k & 3) ^ {i}) + (a >> 3 & ~a | {i + 1}); ") + "color = vec4(a);")),
        ("remainders", n => ShaderOfEs300("uvec4 a = b; " + Many(n, i => $"a = a % (b + {i + 3}u) + {i}u; ") + "color = vec4(a);")),
        ("remainders with a sign", n => ShaderOfEs300("ivec4 a = ivec4(b); " + Many(n, i => $"a = a % ivec4(k, {i + 3}, k + 1, 2) + {i}; ") + "color = vec4(a);")),
        ("matrices that are not square", n => ShaderOfEs300("mat4x3 a = mat4x3(u); mat3x4 c; " + Many(n, i => i % 2 == 0 ? "c = transpose(a) * mat3(u); " : "a = mat3(u) * transpose(c); ") + "color = vec4(a[0], c[1].x);")),
        ("matrices made of vectors", n => ShaderOfEs300("mat4 a = mat4(u); " + Many(n, _ => "a = outerProduct(a[1], w) + a; ") + "color = a[0];")),
        ("inverse matrices", n => ShaderOfEs300("mat4 a = mat4(u) + 1.0; " + Many(n, _ => "a = inverse(a) + 1.0; ") + "color = a[0];")),
        ("inverse matrices of three columns", n => ShaderOfEs300("mat3 a = mat3(u) + 1.0; " + Many(n, _ => "a = inverse(a) + 1.0; ") + "color = vec4(a[0], 1.0);")),
        ("determinants", n => ShaderOfEs300("mat4 a = mat4(u) + 1.0; " + Many(n, _ => "a[1] += determinant(a); ") + "color = a[1];")),
        .. new[]
        {
            "sinh(@)", "cosh(@)", "tanh(@)", "asinh(@)", "acosh(@)", "atanh(@)", "trunc(@)", "round(@)", "roundEven(@)", "modf(@, a)", "vec4(isnan(@))", "vec4(isinf(@))", "mix(@, w, lessThan(@, w))", "intBitsToFloat(floatBitsToInt(@))",
            "vec4(abs(ivec4(@)))", "vec4(sign(ivec4(@)))", "vec4(clamp(ivec4(@), -5, k))", "vec4(max(uvec4(@), b))", "vec4(packHalf2x16(@.xy))", "unpackHalf2x16(b.x + uint(@.x)).xyxy", "vec4(packSnorm2x16(@.xy))", "unpackSnorm2x16(b.x + uint(@.x)).xyxy",
            "vec4(packUnorm2x16(@.xy))", "unpackUnorm2x16(b.x + uint(@.x)).xyxy", "dFdx(@)", "fwidth(@)", "vec4(uvec4(@))", "mat4(u) * @",
        }.Select(call => ($"the function {call}", new Func<int, string>(n => ShaderOfEs300("vec4 a = vec4(u, 2.0 * u, u + 1.0, u * u); " + Many(n, _ => $"a = {call.Replace("@", "a")} + w; ") + "color = a;")))),

        // Textures of every kind, read in every way.
        .. new[]
        {
            ("sampler2D", "texture(s, @.xy)"), ("sampler2D", "textureLod(s, @.xy, @.z)"), ("sampler2D", "textureGrad(s, @.xy, @.zw, w.xy)"), ("sampler2D", "textureProjGradOffset(s, @, @.zw, w.xy, ivec2(1, 2))"), ("sampler2D", "textureProjLodOffset(s, @.xyz, @.w, ivec2(1, 2))"),
            ("sampler2D", "texelFetch(s, ivec2(@.xy), int(@.z))"), ("sampler2D", "texelFetchOffset(s, ivec2(@.xy), int(@.z), ivec2(3))"), ("sampler2D", "vec4(textureSize(s, int(@.x)).xyxy)"), ("sampler3D", "texture(s, @.xyz)"), ("sampler3D", "textureProjGradOffset(s, @, @.xyz, w.xyz, ivec3(1))"),
            ("sampler2DArray", "texture(s, @.xyz)"), ("sampler2DArray", "textureGradOffset(s, @.xyz, @.xy, w.xy, ivec2(1))"), ("sampler2DShadow", "vec4(texture(s, @.xyz))"), ("sampler2DShadow", "vec4(textureProjGradOffset(s, @, @.xy, w.xy, ivec2(1)))"), ("samplerCubeShadow", "vec4(texture(s, @))"),
            ("samplerCubeShadow", "vec4(textureGrad(s, @, @.xyz, w.xyz))"), ("sampler2DArrayShadow", "vec4(texture(s, @))"), ("samplerCube", "textureGrad(s, @.xyz, @.yzw, w.xyz)"), ("isampler2D", "vec4(texture(s, @.xy))"), ("usampler3D", "vec4(textureLod(s, @.xyz, @.w))"),
        }.Select(read => ($"{read.Item1}: {read.Item2}", new Func<int, string>(n => HeadOfEs300 + $"uniform highp {read.Item1} s;\nvoid main() {{ vec4 a = w; " + Many(n, _ => $"a += {read.Item2.Replace("@", "a")}; ") + "color = a; }"))),
    ];

    /// <summary>As in <see cref="ForFrontEnd"/>, these ask a lot of the front end.</summary>
    public static IReadOnlyList<(string Name, int Size, Func<int, string> Make)> ForFrontEndOfEs300 { get; } =
    [
        ("labels", 120_000, n => ShaderOfEs300("switch (k) { " + Many(n, i => $"case {i}:") + "; }")),
        ("switches", 60_000, n => ShaderOfEs300(Many(n, _ => "switch (k) { case 1: ; }"))),
        ("switches inside each other", 120, n => ShaderOfEs300(Many(n, _ => "switch(k){default:int a;") + new string('}', n))),
        ("variables of a switch", 100_000, n => ShaderOfEs300("switch (k) { case 1: " + Many(n, i => $"int a{i};") + "}")),
        ("numbers in an array", 250_000, n => ShaderOfEs300($"int[] a = int[]({Many(n, _ => "1,")}1);")),
        ("arrays of arrays of types", 200_000, n => ShaderOfEs300(Many(n / 2, i => $"int[2] a{i};"))),
        ("do inside do", 120, n => ShaderOfEs300("int a; " + Many(n, i => $"do {{ int a = {i}; ") + Many(5_000, _ => "{int a=k;if(a>1)continue;}") + Many(n, _ => "} while (a < 3); "))),
        ("loops without an end", 100_000, n => ShaderOfEs300(Many(n, _ => "for(;;)break;"))),
        ("loops that may not end", 60_000, n => ShaderOfEs300("bool a = true;" + Many(n, _ => "while(a)break;") + "a = false;")),
        ("blocks of uniforms", 60_000, n => HeadOfEs300 + Many(n, i => $"uniform B{i}{{float b{i};}};") + "void main() { }"),
        ("uniforms in a block", 150_000, n => HeadOfEs300 + $"uniform B{{{Many(n, i => $"float b{i};")}}};void main() {{ color=vec4(b1); }}"),
        ("blocks of structures that double", 60, n => HeadOfEs300 + "struct S0 { int a; };" + Many(n, i => $"struct S{i + 1} {{ S{i} a; S{i} b; }};") + $"uniform B {{ S{n} s; }}; void main() {{ S0 a = s{Many(n, _ => ".a")}; color = vec4(a.a); }}"),
        ("layouts", 60_000, n => HeadOfEs300 + Many(n, _ => "layout(row_major)uniform;") + "void main() { }"),
        ("one layout", 250_000, n => HeadOfEs300 + $"layout({Many(n, _ => "std140,")}std140) uniform B {{ int c; }}; void main() {{ }}"),
        ("names of 1024 characters", 4_000, n => ShaderOfEs300(Many(n, i => "int " + i.ToString().PadLeft(1024, 'a') + ";"))),
        ("constant matrices", 20_000, n => ShaderOfEs300("const mat4 a=mat4(2.);" + Many(n, i => $"const mat4 a{i}=inverse(a*a);"))),
        ("constant arrays compared", 300, n => ShaderOfEs300($"const int[] a=int[]({Many(4_000, _ => "1,")}1);" + Many(n, i => $"const bool b{i}=a==a;"))),
        ("arrays that go from one to the next", 30_000, n => ShaderOfEs300("float a[9], b[9]; a[k] = u; " + Many(n, i => i % 2 == 0 ? "a=b;" : "b=a;") + "color = vec4(a[k]);")),
        ("one array assigned inside each other", 100_000, n => ShaderOfEs300($"float a[{n}], b[{n}]; a[k] = u; " + Many(200, i => i % 2 == 0 ? "a=(" : "b=(") + $"float[]({Many(n - 1, _ => "u,")}u)" + new string(')', 200) + "; color = vec4(a[k], b[k], 0, 1);")),
        ("outputs", 100_000, n => "#version 300 es\n" + Many(n, i => $"layout(location={i % 8}) out lowp vec4 a{i};") + "void main() { }"),
        ("inputs", 60_000, n => HeadOfEs300 + Many(n, i => $"in float a{i};") + "void main() { float x=0.;" + Many(n, i => $"x+=a{i};") + "color=vec4(x); }"),
    ];

    private static string ShaderOfEs300(string statements) => HeadOfEs300 + "void main() { " + statements + " }";
}
