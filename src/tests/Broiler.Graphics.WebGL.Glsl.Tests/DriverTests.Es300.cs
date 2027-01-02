using System;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>What the driver draws from shaders in GLSL ES 3.00 (roadmap M8-9).</summary>
internal static partial class DriverTests
{
    private const string PointOfEs300 = "#version 300 es\nvoid main() { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0; }";

    /// <summary>Everything that a fragment shader of these tests starts with. In the drawing, <c>one</c> is 1.0, and <c>k</c> is 2.</summary>
    private const string HeadOfEs300 = "#version 300 es\nprecision highp float; precision highp int; out vec4 color; uniform float one; uniform int k;\n";

    /// <summary>The uniforms of these tests. The samplers read from the textures of <see cref="OpenGlDriver"/>.</summary>
    private static readonly (string Name, object Value)[] UniformsOfEs300 =
        [("_one", 1f), ("_k", 2), ("_volume", 4), ("_layers", 5), ("_depths", 6), ("_whole", 7), ("_counts", 8), ("_sky", 3)];

    /// <summary>As in <see cref="DrawingsAreRight"/>, each of these has an expression that is true if the writer did the right thing.</summary>
    private static void DrawingsOfEs300AreRight(OpenGlDriver driver)
    {
        foreach ((string declarations, string statements, string isRight) in new[]
        {
            // A switch goes on with the next label unless something ends it. The default can be anywhere.
            ("", "int r; switch (k) { case 1: r += 1; case 2: r += 10; case 3: r += 100; break; default: r += 1000; }", "r == 110"),
            ("", "int r; switch (k + 7) { case 1: r += 1; default: r += 10; case 2: r += 100; } switch (k) { case 1: r += 1; }", "r == 110"),
            ("int f(int x) { switch (x) { case 1: return 5; case -1: return 6; default: break; } return 7; }", "", "f(k - 1) == 5 && f(k - 3) == 6 && f(k) == 7"),
            ("const uint two = 2u;", "int r; switch (uint(k)) { case two + 1u: r = 1; break; case two: { r = 2; } break; }", "r == 2"),
            ("", "int r; for (int i = 0; i < 4; i++) { switch (i) { case 1: continue; case 2: break; default: r += 1; } r += 10; }", "r == 32"),
            ("", "int r; switch (k) { case 2: for (int i = 0; i < 9; i++) { if (i == k) break; r++; } r += 10; break; case 3: r = 7; }", "r == 12"),
            ("", "int r; switch (k) { case 2: switch (r) { case 0: r = 1; break; case 1: r = 50; } r += 2; break; default: r = 9; }", "r == 3"),

            // Variables of a switch belong to all that follows in it. One that was jumped over has no value, so it is zero.
            ("", "int r = 1; switch (k) { case 1: int b = 5; r = b; break; case 2: b = 6; r = b * 2; }", "r == 12"),
            ("", "int r = 1; switch (k) { case 0: int b = 5; case 2: r = b; }", "r == 0"),
            ("", "int b = 9, r; switch (k) { default: int c = b; int b = 3; r = b * 10 + c; } r += b;", "r == 48"),
            ("", "int r; for (int i = 0; i < 2; i++) switch (i) { case 0: int n; n += 5; r += n; break; case 1: float n_ = 2.0; r += int(n_); }", "r == 7"),
            ("", "int r; for (int i = 0; i < 3; i++) { switch (k) { case 2: int n; n++; r += n; } }", "r == 3"),

            // Loops of every form. All of them end, even if the driver is not told when.
            ("", "int n, i; while (i < 5) { i++; if (i == 2) continue; if (i == 4) break; n += i; }", "n == 4 && i == 4"),
            ("", "int n, i; do { i++; if (i == 2) continue; n += i; } while (i < k * 2); do n += 100; while (false);", "n == 108 && i == 4"),
            ("", "int n, i = 4; while (bool go = i > 1) { i--; n += go ? 1 : 0; }", "n == 3 && i == 1"),
            ("", "int n; for (;;) { if (++n > 20) break; } for (; n < 30;) n += k; for (int a = 0, b = 8; a < b; a++, b--) n++;", "n == 35"),
            ("", "int n; for (int i = 0; i < 9000; i++) n += k; int m; while (m < 9000) m++; do m--; while (m > 100);", "n == 18000 && m == 100"),
            ("", "uint n; for (uint i = 3u; i > 0u; i >>= 1) n += i;", "n == 4u"),
            ("int f(int x) { while (true) { if (x > 99) return x; x *= 3; } }", "", "f(k) == 162"),
            ("", "int n, i = 7; for (float f = 0.0; f < 1.0; f += 0.25) n += i--;", "n == 22 && i == 3"),

            // Where it finds continue, Mesa would take the inner variable for the condition of the loop.
            ("", "int n; uint d = 0u; do { d++; vec2 d = vec2(1.0); n++; if (k == 2) continue; n += 10; } while (d < 3u);", "n == 3"),
            ("", "int n, d; do { d++; if (n > 50) break; if (k == 2) { int d = 9; n += d; switch (k) { case 2: int d = 8; continue; } } } while (d < 3);", "n == 27 && d == 3"),
            ("int f(int x) { return x; }", "int n, d; do { d++; for (int f = 0; f < 2; f++) { if (f == k - 2) continue; n += f; } while (bool d = n > 99) n--; int f = 5; n += f; if (k == 2) continue; } while (f(d) < 3);", "n == 18"),

            // Arrays are values: they are copied, compared, and go in and out of functions.
            ("float[2] f(float a[2]) { a[0] += 1.0; return a; }", "float a[2] = float[2](one, 2.0), b[2] = f(a); float[] c = float[](2.0, 2.0);", "b == c && a != b && a[0] == 1.0 && f(f(a))[0] == 3.0"),
            ("void f(out float a[3], inout int b[2]) { a[1] = one; b = int[2](b[1], b[0]); }", "float a[3] = float[3](7.0, 7.0, 7.0); int b[2] = int[2](1, 2); f(a, b);", "a == float[3](0.0, 1.0, 0.0) && b == int[2](2, 1)"),
            ("struct S { float a[2]; ivec2 b; }; S f(S s) { s.a[1] = 5.0; return s; }", "S s = S(float[2](1.0, 2.0), ivec2(3)), t = f(s); S u[2] = S[2](s, t);",
                "t.a[1] == 5.0 && s.a[1] == 2.0 && u[k - 1] == t && u[0] == s && s != t && f(s).a[1] == 5.0"),
            ("int n; float[3] f() { n++; return float[3](1.0, 2.0, 3.0); }", "int a = f().length(); float b[5];", "a == 3 && n == 1 && b.length() == 5"),
            ("const float table[4] = float[4](1.0, 2.0, 4.0, 8.0);", "float s; for (int i = 0; i < table.length(); i++) s += table[i];", "s == 15.0 && table[k + 1] == 8.0 && vec2[2](vec2(1.0), vec2(2.0))[k - 1].x == 2.0"),

            // Any index is fine, and beyond the ends there is only the last element, or the first.
            ("", "float a[3] = float[3](1.0, 2.0, 3.0); vec3 v = vec3(4.0, 5.0, 6.0); mat2x3 m = mat2x3(1.0); m[k * 9] = vec3(7.0); a[k * 50] = 9.0; v[-k] = 8.0;",
                "a[2] == 9.0 && a[-k] == 1.0 && a[uint(-k)] == 9.0 && v == vec3(8.0, 5.0, 6.0) && m[1] == vec3(7.0) && v[k] == 6.0 && m[1][k * 2] == 7.0"),

            // Whole numbers, with a sign and without.
            ("", "int a = k * 3 + 1; uint b = uint(a);", "a % 4 == 3 && b % 4u == 3u && (a & 3) == 3 && (a | 8) == 15 && (a ^ 1) == 6 && ~a == -8 && a << 2 == 28 && a >> 1 == 3 && -a >> 1 == -4"),
            ("", "uint none = uint(k) - 2u;", "none - 1u == 4294967295u && uint(-k) == 4294967294u && (none - 1u) >> 31 == 1u && int(none - 1u) == -1 && 65537u * 65537u * uint(k - 1) == 131073u && -1u == 4294967295u"),
            ("", "ivec3 a = ivec3(7, 8, 9); a %= k + 1; uvec2 b = uvec2(5u, 6u); b <<= 1; b ^= uvec2(1u, 2u); b |= 16u; a.x &= 5; a.yz >>= uvec2(0u, 4u);", "a == ivec3(1, 2, 0) && b == uvec2(27u, 30u)"),
            ("", "int a = 5; a <<= k; a %= 7; a *= k - 3;", "a == -6 && 1 + 2 << 1 == 6 && (1 | 2 ^ 3 & k) == 1 && (k == 2 ? 1 : 0) == 1"),
            ("", "int a = k; int b = a++ + a--; uint c = 1u; c--; c--;", "a == 2 && b == 5 && c == 4294967295u"),

            // Mesa would start the outer switch again, and the second of these would never end.
            ("", "int n = 0; for (int i = 0; i < 3; i++) { switch (k) { default: switch (i) { case 1: n++; continue; } n += 20; } n += 50; }", "n == 141"),
            ("", "int n = 0, i = 0; do { i++; switch (k) { case 2: { int i = 7; switch (k) { case 2: switch (i) { default: n++; if (one > 0.5) continue; } n += 20; } } } n += 50; } while (i < 3);", "n == 3 && i == 3"),
            ("", "int n = 0; for (int i = 0; i < 2; i++) { switch (k) { default: for (int j = 0; j < 2; j++) { switch (k) { default: n++; continue; } } n += 20; } n += 50; }", "n == 144"),

            // Mesa would mix these arrays up, or never finish the shader.
            ("", "mat2 a = mat2(one), b = mat2(5.0 * one); for (int i = 0; i < 3; i++) { mat2 t = a; a = b; b = t; }", "a[k - 2].x == 5.0 && b[k - 2].x == 1.0"),
            ("", "float a[3] = float[](one, 2.0, 3.0), b[3] = float[](4.0, 5.0, 6.0); for (int i = 0; i <= k; i++) { float t[3] = a; a = b; b = t; }", "a[k] == 6.0 && b[k] == 3.0 && a[k - 2] == 4.0"),
            ("", "float a[2] = float[](one, 2.0), b[2] = float[](3.0, 4.0); for (int i = 0; i < 3; i++) { float s = a[0], t = a[1]; a = b; b[0] = s; b[1] = t; }",
                "a[k - 2] == 3.0 && a[k - 1] == 4.0 && b[k - 2] == 1.0 && b[k - 1] == 2.0"),
            ("void swap(inout mat2 a, inout mat2 b) { mat2 t = a; a = b; b = t; } mat2 v[2];", "v[0] = mat2(one); v[1] = mat2(3.0); swap(v[0], v[1]);", "v[k - 2][0].x == 3.0 && v[k - 1][0].x == 1.0"),
            ("struct S { float p; mat2 m[2]; }; S same(S s) { return s; }", "S a, b; a.m[1] = mat2(one); b.m[1] = mat2(7.0); for (int i = 0; i < 5; i++) { S t = same(a); a = b; b = t; }",
                "a.m[k - 1][0].x == 7.0 && b.m[k - 1][1].y == 1.0"),
            ("", "mat2 a = mat2(one), b = mat2(5.0 * one); for (int i = 0; i < 3; i++) { vec2 s = a[0], t = a[1]; if (k == 2) { a[0] = b[0]; a[1] = b[1]; } b[0] = s; b[1] = t; }", "a[k - 2].x == 5.0 && b[k - 1].y == 1.0"),

            // This is right without a remedy: the numbers come back to the array that they are from.
            ("", "float a[2] = float[](one, 2.0); float s = a[0], t = a[1]; a[k - 1] = 7.0; float other = a[k - 1]; a[0] = s; a[1] = t;", "other == 7.0 && a[k - 2] == 1.0 && a[k - 1] == 2.0"),

            // Matrices that are not square.
            ("", "mat2x3 a = mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, one * 6.0); mat3x2 b = transpose(a); mat4x2 c = mat4x2(a);",
                "a[1] == vec3(4.0, 5.0, 6.0) && b[2] == vec2(3.0, 6.0) && a * vec2(1.0, 2.0) == vec3(9.0, 12.0, 15.0) && vec3(1.0) * a == vec2(6.0, 15.0) && (a * b)[0] == vec3(17.0, 22.0, 27.0) && c[3] == vec2(0.0) && c[1] == vec2(4.0, 5.0)"),
            ("", "mat2 a = mat2(2.0, 0.0, 0.0, 4.0 * one);", "inverse(a) == mat2(0.5, 0.0, 0.0, 0.25) && determinant(a) == 8.0 && outerProduct(vec3(1.0, 2.0, 3.0), vec2(1.0, one + 1.0))[1] == vec3(2.0, 4.0, 6.0) && mat3x4(a)[2] == vec4(0.0, 0.0, 1.0, 0.0)"),
            ("", "mat3x2 m = mat3x2(1.0, 2.0, 3.0, 4.0, 5.0, 6.0); m[1] += 1.0; m *= 2.0; m++; mat3x2 n = -m;", "m == mat3x2(3.0, 5.0, 9.0, 11.0, 11.0, 13.0) && n[2].y == -13.0 && matrixCompMult(m, m)[0] == vec2(9.0, 25.0)"),

            // Mesa gets the short forms wrong if they are constant.
            ("const float quarter = 0.25;", "mat4x2 a = mat4x2(0.5), b = mat4x2(quarter), c = mat4x2(one); mat4x2 d[2] = mat4x2[2](mat4x2(-2.0), c);", "a == mat4x2(0.5, 0.0, 0.0, 0.5, 0.0, 0.0, 0.0, 0.0) && a[3] == vec2(0.0) && b[3] == vec2(0.0) && c[3] == vec2(0.0) && d[0][3] == vec2(0.0) && mat4x2(7.0)[3].x == 0.0"),
            ("", "mat4 a = mat4(mat4x3(0.5)), b = mat4(mat3x2(1.0)); mat3x4 c = mat3x4(mat4x2(2.0)); mat4x2 d = mat4x2(mat2(3.0)); mat3 e = mat3(mat3x2(one));",
                "a[3] == vec4(0.0, 0.0, 0.0, 1.0) && b == mat4(1.0) && c[2] == vec4(0.0, 0.0, 1.0, 0.0) && d == mat4x2(3.0, 0.0, 0.0, 3.0, 0.0, 0.0, 0.0, 0.0) && e == mat3(1.0)"),

            // Functions of the language.
            ("", "float i; float f = modf(-2.75 * one, i); vec2 v = vec2(-1.5, 2.5) * one;", "f == -0.75 && i == -2.0 && trunc(v) == vec2(-1.0, 2.0) && roundEven(v) == vec2(-2.0, 2.0) && round(v * 1.1) == vec2(-2.0, 3.0)"),
            ("", "float none = (one - 1.0) / (one - 1.0), much = one / (one - 1.0);", "isnan(none) && !isnan(one) && isinf(much) && isinf(-much) && !isinf(one) && isnan(vec2(one, none)) == bvec2(false, true)"),
            ("", "", "floatBitsToInt(one) == 0x3F800000 && floatBitsToUint(-one) == 0xBF800000u && intBitsToFloat(k + 0x3FFFFFFE) == 2.0 && uintBitsToFloat(uint(k - 2)) == 0.0"),
            ("", "vec2 v = vec2(1.0, -1.0) * one;", "packSnorm2x16(v) == 0x80017FFFu && packUnorm2x16(v) == 65535u && packHalf2x16(v) == 0xBC003C00u && unpackHalf2x16(0xC0004000u + uint(k - 2)) == vec2(2.0, -2.0) && unpackUnorm2x16(0xFFFF0000u) == vec2(0.0, one)"),
            ("", "", "mix(vec3(1.0), vec3(2.0), bvec3(false, k == 2, false)) == vec3(1.0, 2.0, 1.0) && min(k, 1) == 1 && max(uvec2(uint(k)), 5u) == uvec2(5u) && clamp(k, -1, 1) == 1 && abs(-k) == 2 && sign(-k) == -1"),
            ("", "", "abs(sinh(one) - 1.1752) < 0.001 && abs(acosh(one * 2.0) - 1.3170) < 0.001 && abs(atanh(one * 0.5) - 0.5493) < 0.001 && lessThan(uvec2(1u, 3u), uvec2(2u)) == bvec2(true, false)"),

            // Textures of the new kinds.
            ("uniform highp sampler3D volume; uniform highp sampler2DArray layers; float byteOf(float x) { return round(x * 255.0); }", "vec3 end = vec3(0.75) * one;",
                "textureSize(volume, 0) == ivec3(2) && textureSize(layers, 0).z == 2 && byteOf(texture(volume, end).a) == 31.0 && byteOf(texture(layers, vec3(0.25, 0.75, one)).r) == 24.0 && byteOf(texelFetch(volume, ivec3(1, 0, 1), 0).g) == 21.0"),
            ("uniform highp sampler3D volume; float byteOf(float x) { return round(x * 255.0); }", "vec4 p = vec4(0.5, 0.5, 1.5, 2.0) * one;", "textureProj(volume, p) == texture(volume, vec3(0.25, 0.25, 0.75)) && byteOf(textureOffset(volume, vec3(0.25), ivec3(1, 0, 0)).r) == 4.0 && byteOf(textureLod(volume, vec3(0.75, 0.25, 0.25), 0.0).r) == 4.0"),
            ("uniform highp sampler2DShadow depths;", "", "texture(depths, vec3(0.25, 0.25, 0.5 * one)) == 0.0 && texture(depths, vec3(0.75, 0.25, 0.5)) == 1.0 && textureProj(depths, vec4(1.5, 0.5, 1.0, 2.0)) == 1.0 && textureLod(depths, vec3(0.25, 0.25, 0.0), 0.0) == 1.0"),
            ("uniform highp isampler2D whole; uniform highp usampler2D counts;", "", "texelFetch(whole, ivec2(1, k - 1), 0) == ivec4(12, 13, 14, 15) && texture(counts, vec2(0.75, 0.25)) == uvec4(4u, 5u, 6u, 7u) && textureSize(counts, 0) == ivec2(2)"),

            // What the page does not set is zero, and so is the depth. Reading it back gives what was written.
            ("struct L { mat3x4 a[20]; uint b; }; uvec4 g[90];", "uvec3 list[100]; L large[2]; uint n;", "list[k * 49] == uvec3(0u) && large[1].a[19] == mat3x4(0.0) && large[1].b == 0u && g[k] == uvec4(0u) && n == 0u"),
            ("", "float before = gl_FragDepth; gl_FragDepth = 0.5 * one;", "before == 0.0 && gl_FragDepth == 0.5"),
            ("", "", "gl_FragDepth == 0.0"),

            // All numbers have 32 bits, and the page may not know that it has asked for fewer. Mesa can take 16.
            ("", "mediump float a = one * 4096.0 + 0.25; lowp int b = k * 35000; mediump uint c = uint(k) << 20; lowp vec2 d = vec2(one * 100.0, 0.001);", "fract(a) == 0.25 && b / k == 35000 && c >> 20 == 2u && d.x > 99.0 && d.x + d.y > d.x"),
            ("struct S { mediump float a; }; lowp int f(mediump int x) { return x * 9; }", "S s = S(one * 4096.25); mediump float a[2] = float[2](s.a, 1.0);", "fract(a[0]) == 0.25 && f(k * 35000) == 630000"),

            // Structures without arrays can be chosen from.
            ("struct S { float a; ivec2 b; }; S f(float x) { return S(x, ivec2(k)); }", "S s = one > 2.0 ? f(1.0) : f(5.0), t = k == 2 ? s : f(7.0);", "s.a == 5.0 && t == s && (k > 9 ? s : f(3.0)).a == 3.0"),

            // Names that mean something to another version, or to the front end itself.
            ("struct S1 { float texture; }; S1 s1 = S1(7.0); uniform sampler2D image; float attribute_a = 3.0; vec4 textureCube(float x) { return vec4(x); }", "float local0_r = 2.0, texture2D = 5.0; int r; switch (k) { case 2: int r = 4; local0_r += float(r); }", "local0_r == 6.0 && r == 0 && texture2D == 5.0 && s1.texture == 7.0 && textureCube(attribute_a).x == 3.0"),
        })
        {
            string fragment = $"{HeadOfEs300}{declarations}\nvoid main() {{ {statements} color = {isRight} ? vec4(0.0, 1.0, 0.0, 1.0) : vec4(1.0, 0.0, 0.0, 1.0); }}";
            GlslProgram program = LinkerTests.Link(PointOfEs300, fragment, FuzzCase.ResourcesOfWebGL2);
            string picture = driver.Draw(program, UniformsOfEs300);
            AssertEx.AreEqual(Green, picture.Split(' ')[0], $"Expected {isRight} after {statements}, but drew {picture}.\n{program.InfoLog}{program.FragmentSource}");
        }

        // What goes from one shader to the other.
        const string vertex = """
            #version 300 es
            in vec2 nobody; struct S { vec2 a; float b; }; out S s; flat out ivec2 i; flat out uint u; out mat2x3 m; out vec2 list[3]; flat out highp float f; centroid out float c; out float silent;
            void main() {
              gl_Position = vec4(nobody, 0.0, 1.0); gl_PointSize = 1.0; s = S(vec2(1.0, 2.0), 3.0); i = ivec2(-4, 5); u = 4000000000u; m = mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0);
              list[gl_VertexID + 1] = vec2(7.0); list[2] = vec2(8.0, float(gl_InstanceID)); f = 9.0; c = 10.0;
            }
            """;
        const string check = "struct S { vec2 a; float b; }; in S s; flat in ivec2 i; flat in uint u; in mat2x3 m; in vec2 list[3]; flat in float f; centroid in float c; in float silent;\n"
            + "void main() { color = vec4(0.0, s == S(vec2(1.0, 2.0), 3.0) && i == ivec2(-4, 5) && u == 4000000000u && m[1] == vec3(4.0, 5.0, 6.0) && list == vec2[3](vec2(0.0), vec2(7.0), vec2(8.0, 0.0)) && f == 9.0 && c == 10.0 && silent == 0.0, 0.0, 1.0); }";
        AssertEx.AreEqual(Green, driver.Draw(LinkerTests.Link(vertex, HeadOfEs300 + check, FuzzCase.ResourcesOfWebGL2)).Split(' ')[0]);
    }

    /// <summary>The bytes that are written here say where each uniform has to be.</summary>
    private static void BlocksAreRight(OpenGlDriver driver)
    {
        static byte[] Bytes(int size, params (int Offset, float[] Numbers)[] values)
        {
            var bytes = new byte[size];
            foreach ((int offset, float[] numbers) in values)
                Buffer.BlockCopy(numbers, 0, bytes, offset, 4 * numbers.Length);
            return bytes;
        }

        // The bits of a small whole number, as a number with a point.
        static float Whole(int number) => BitConverter.Int32BitsToSingle(number);
        byte[] box = Bytes(208, (0, [1]), (16, [2, 3, 4]), (28, [5]), (32, [6, 7]), (48, [8, 9]), (64, [10, 11]), (80, [1, 2, 3]), (96, [4, 5, 6]), (112, [1, 4]), (128, [2, 5]), (144, [3, 6]), (160, [Whole(7), Whole(1)]), (176, [Whole(-8), Whole(0)]), (192, [Whole(1), Whole(0)]));
        byte[][] lights = [.. Enumerable.Range(0, 3).Select(i => Bytes(80, (0, [i, 20 + i]), (16, [i * 2, 1, 0]), (28, [30 + i]), (32, [i, i + 1]), (48, [40 + i, 0, 7]), (60, [60 + i]), (64, [50 + i])))];
        const string declarations = """
            struct S { vec2 a; vec3 b; float c; };
            uniform Box { float a; vec3 b; float c; vec2 d[3]; mat2x3 e; layout(row_major) mat2x3 f; ivec2 g[2]; bvec2 h; };
            layout(row_major) uniform Light { S s[2]; float last; } lights[3];
            float sum(S s) { return s.a.x + s.a.y + s.b.x + s.b.y + s.b.z + s.c; }
            """;
        foreach ((string statements, string isRight) in new[]
        {
            ("", "a == 1.0 && b == vec3(2.0, 3.0, 4.0) && c == 5.0 && d[1] == vec2(8.0, 9.0) && d[k] == vec2(10.0, 11.0)"),
            ("", "e == mat2x3(1.0, 2.0, 3.0, 4.0, 5.0, 6.0) && f == e && f[k - 1] == vec3(4.0, 5.0, 6.0) && f[1].z == 6.0 && f[0][k] == 3.0"),
            ("mat2x3 m = f; m[1].x += 1.0; mat3x2 t = transpose(f);", "m[1] == vec3(5.0, 5.0, 6.0) && t[2] == vec2(3.0, 6.0) && f * vec2(one) == vec3(5.0, 7.0, 9.0) && vec3(one) * f == vec2(6.0, 15.0)"),
            ("", "g[0] == ivec2(7, 1) && g[k - 1] == ivec2(-8, 0) && h == bvec2(true, false) && (h.x ? 1 : 0) == 1"),
            ("vec2 copy[3] = d; copy[0] = vec2(0.0);", "copy[1] == d[1] && copy != d && d.length() == 3"),
            ("", "lights[0].s[0].a == vec2(0.0, 20.0) && lights[1].s[1].a == vec2(1.0, 2.0) && lights[1].s[1].b == vec3(41.0, 0.0, 7.0) && lights[2].s[1].c == 62.0 && lights[2].last == 52.0 && lights.length() == 3"),
            ("S copy = lights[2].s[0]; S all[2] = lights[2].s;", "copy == S(vec2(2.0, 22.0), vec3(4.0, 1.0, 0.0), 32.0) && all[0] == copy && all[1].c == 62.0 && sum(copy) == 61.0 && sum(lights[2].s[k - 2]) == 61.0"),
        })
        {
            string fragment = $"{HeadOfEs300}{declarations}\nvoid main() {{ {statements} color = {isRight} ? vec4(0.0, 1.0, 0.0, 1.0) : vec4(1.0, 0.0, 0.0, 1.0); }}";
            GlslProgram program = LinkerTests.Link(PointOfEs300, fragment, FuzzCase.ResourcesOfWebGL2);
            AssertEx.IsTrue(program.IsLinked, program.InfoLog);
            string picture = driver.Draw(program, [.. UniformsOfEs300, ("block_Box", box), .. lights.Select((light, i) => ($"block_Light[{i}]", (object)light))]);
            AssertEx.AreEqual(Green, picture.Split(' ')[0], $"Expected {isRight}, but drew {picture}.\n{program.FragmentSource}");
        }
    }

    /// <summary>As in <see cref="DangerousNumbersAreHarmless"/>, all the numbers can be known when the shader is translated.</summary>
    private static void DangerousNumbersOfEs300AreHarmless(OpenGlDriver driver)
    {
        const string samplers = "uniform sampler2D image; uniform samplerCube sky; uniform highp sampler3D volume; uniform highp sampler2DArray layers; uniform highp sampler2DShadow depths; uniform highp isampler2D whole; uniform highp usampler2D counts;";
        const string none = "float n = 0.0; n /= n; vec2 n2 = vec2(n); vec3 n3 = vec3(n); vec4 n4 = vec4(n);";
        string[] calls =
        [
            "texture(image, n2)", "textureLod(image, n2, n)", "textureLod(image, vec2(one), n)", "textureGrad(image, n2, n2, n2)", "textureGrad(image, vec2(one), n2, n2)", "textureProj(image, n3)", "textureProj(image, n4)",
            "textureProjLod(image, n3, n)", "textureProjGrad(image, n4, n2, n2)", "textureOffset(image, n2, ivec2(1, -1))", "textureLodOffset(image, n2, n, ivec2(7))", "textureProjOffset(image, n3, ivec2(-8))",
            "textureProjLodOffset(image, n4, n, ivec2(1))", "textureGradOffset(image, n2, n2, n2, ivec2(1))", "textureProjGradOffset(image, n3, n2, n2, ivec2(1))", "texture(sky, n3)", "textureLod(sky, n3, n)", "textureGrad(sky, n3, n3, n3)",
            "texture(volume, n3)", "textureLod(volume, n3, n)", "textureProj(volume, n4)", "textureGrad(volume, n3, n3, n3)", "textureOffset(volume, n3, ivec3(1))", "textureProjGradOffset(volume, n4, n3, n3, ivec3(1))",
            "texture(layers, n3)", "texture(layers, vec3(0.5, 0.5, n))", "textureLod(layers, n3, n)", "textureGrad(layers, n3, n2, n2)", "textureLodOffset(layers, n3, n, ivec2(1))",
            "vec4(texture(depths, n3))", "vec4(textureLod(depths, n3, n))", "vec4(textureProj(depths, n4))", "vec4(textureGrad(depths, n3, n2, n2))", "vec4(textureProjOffset(depths, n4, ivec2(1)))",
            "vec4(texture(whole, n2))", "vec4(textureLod(counts, n2, n))", "vec4(textureProj(counts, n4))",
            "texelFetch(image, ivec2(n2), 0)", "texelFetch(volume, ivec3(n3), int(n))", "texelFetch(layers, ivec3(1, 1, 1000000), 0)", "texelFetch(layers, ivec3(-5), -7)", "vec4(texelFetch(whole, ivec2(2147483647), 99))", "texelFetchOffset(image, ivec2(-2147483647), 0, ivec2(-8))",
        ];
        foreach (string call in calls)
            Check(samplers, $"{none} vec4 c = {call};", "c.x >= 0.0 || c.x < 1.0 || c.x != c.x");

        // For these, x86 has an instruction that gives up if the result does not fit, and a driver may use it. With a negative
        // number on one side, nobody says what the remainder is.
        foreach ((string statements, string isRight) in new[]
        {
            ("int least = -2147483647 - 1; int minus = -1; int r = least % minus;", "r == r"),
            ("int least = -2147483647 - 1; int minus = -1; least %= minus;", "least == least"),
            ("int least = (-2147483647 - 1) * int(one); int minus = -int(one); least = least % minus;", "least == least"),
            ("ivec4 least = ivec4(-2147483647 - 1), minus = ivec4(-1, 1, 2, 0); ivec4 r = least % minus; least /= minus;", "r.y == 0 && least.y < -2147000000"),
            ("int none = 0; int a = 5 / none + 5 % none; uint b = 5u / uint(none) + 5u % uint(none);", "a == a && b == b"),
            ("int a = 2147483647; a <<= 40; a >>= -3; uint b = 1u << 99; a = a >> 2147483647;", "a == a && b == b"),
            ("float n = 0.0; n /= n; int a = int(n) % int(n); uint b = uint(n) / uint(-n);", "a == a && b == b"),
            ("float n = 1.0 / 0.0; mat2 m = inverse(mat2(n)); uint p = packSnorm2x16(vec2(n, -n / n)) + packHalf2x16(vec2(n, n - n)); vec2 u = unpackHalf2x16(0x7FFF7C00u);", "p == p && (m[0] == m[0] || u.x > 1.0)"),
            ("int i = -2147483647 - 1, j = 2147483647; float big = 1e30; float a[3]; a[i] = 1.0; a[uint(i) + 2147483647u] = 2.0; a[int(big)] += 1.0; vec3 v; v[j] = 5.0;", "a[i] >= 1.0 && v.z == 5.0"),
            ("int n; switch (int(0.0 / 0.0)) { case 0: n = 1; break; case -2147483647 - 1: n = 2; break; default: n = 3; }", "n > 0"),
        })
        {
            Check("", statements, isRight);
        }

        void Check(string declarations, string statements, string isRight)
        {
            string fragment = $"{HeadOfEs300}{declarations}\nvoid main() {{ {statements} color = {isRight} ? vec4(0.0, 1.0, 0.0, 1.0) : vec4(1.0, 0.0, 0.0, 1.0); }}";
            GlslProgram program = LinkerTests.Link(PointOfEs300, fragment, FuzzCase.ResourcesOfWebGL2);
            AssertEx.IsTrue(program.IsLinked, program.InfoLog);
            string picture = driver.Draw(program, UniformsOfEs300);
            AssertEx.AreEqual(Green, picture.Split(' ')[0], $"Expected {isRight} after {statements}, but drew {picture}.\n{program.FragmentSource}");
        }
    }

    private static void OutputsAreRight(OpenGlDriver driver)
    {
        const string green = "vec4(0.0, 1.0, 0.0, 1.0)", half = "vec4(0.0, 0.5, 0.0, 1.0)", nothing = "0,0,0,0", darker = "0,128,0,255";
        foreach ((string declarations, string statements, int outputs, string colors) in new[]
        {
            ("out vec4 a;", $"a = {green};", 1, Green),
            ("layout(location = 1) out vec4 a; layout(location = 0) out vec4 b;", $"a = {half}; b = {green};", 2, $"{Green} {darker}"),
            ("out vec4 a[2];", $"a[1] = {half}; a[0] = {green};", 2, $"{Green} {darker}"),

            // What is not set is zero, also if something ends the shader early. A part of a colour leaves zeros in the others.
            ("out vec4 a[2];", $"a[1] = {green};", 2, $"{nothing} {Green}"),
            ("layout(location = 0) out vec4 a; layout(location = 1) out vec4 b;", $"b.g = 1.0; b.a = 1.0; if (gl_FragCoord.x > 0.0) return; a = {green};", 2, $"{nothing} {Green}"),
            ("out mediump float a;", "if (gl_FragCoord.x < 0.0) a = 1.0;", 1, "0,"),

            // An output can be read, and it can go into a function.
            ("out vec4 a; void f(inout vec4 x) { x.g += 0.5; }", "a.g = 0.5; a.a = a.g * 2.0; f(a);", 1, Green),

            // The elements of an output are exchanged with those of an array. Their indices have to stay constant.
            ("out vec4 a[4]; uniform int k;", $"vec4 b[4]; b[1] = {half}; b[0] = {green}; for (int i = 0; i <= k; i++) {{ vec4 t[4] = a; a[0] = b[0]; a[1] = b[1]; a[2] = b[2]; a[3] = b[3]; b = t; }} a[2] = b[k];", 4, $"{Green} {darker}"),

            // One that the shader never names is not there.
            ("layout(location = 0) out vec4 a; layout(location = 3) out vec4 b;", $"a = {green};", 1, Green),
            ("layout(location = 0) out vec4 a; layout(location = 3) out vec4 b;", $"a = {green}; b = a;", 4, Green),
        })
        {
            GlslProgram program = LinkerTests.Link(PointOfEs300, $"#version 300 es\nprecision mediump float; {declarations}\nvoid main() {{ {statements} }}", FuzzCase.ResourcesOfWebGL2);
            AssertEx.AreEqual(outputs, program.ColorOutputs, statements);
            string picture = driver.Draw(program);
            AssertEx.IsTrue(picture.StartsWith(colors, StringComparison.Ordinal), $"Expected {colors} from {statements}, but drew {picture}.");
        }
    }
}
