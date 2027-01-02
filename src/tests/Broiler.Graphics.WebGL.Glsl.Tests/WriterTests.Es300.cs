using System;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>What the front end writes for shaders in GLSL ES 3.00 (roadmap M8-9).</summary>
internal static partial class WriterTests
{
    private const string BeforeEs300 =
        "#version 300 es\nprecision highp float; precision highp int; out vec4 color; uniform int k; uniform uint u; uniform float x; uniform bool on; uniform vec2 v; uniform mat3x2 m;\n"
        + "uniform sampler2D image; uniform highp sampler2DArray layers; struct S { float a; ivec2 b; }; uniform S s; int i; uint j; float f; float list[3];\n"
        + "float twice(float a[3]) { return a[0] * 2.0; } void run() { f += x; }\nvoid main() { ";

    private const string AfterEs300 = " color = vec4(f + float(i) + float(j)); }";

    private static string WriteEs300(GlslStage stage, string source)
    {
        GlslTranslation translation = GlslFrontEnd.Translate(stage, source, GlslExtensions.None, Reading.ResourcesFor(isWebGL2: true, keepsPrecision: true));
        AssertEx.IsTrue(translation.DriverSource is not null, $"Expected no error in {Reading.Quote(source)}, but got {translation.InfoLog}");
        return translation.DriverSource!;
    }

    private static void ShadersOfEs300AreWritten()
    {
        AssertEx.AreEqual(
            """
            #version 300 es
            precision highp float;
            precision highp int;
            layout(location = 2) in highp vec3 attribute_position;
            in highp uint attribute_kind;
            layout(std140) uniform block_Camera {
              layout(row_major) highp mat4 _view;
              highp mat3x2 _tint;
            } _camera[2];
            flat out highp uvec2 varying_parts;
            centroid out highp vec2 varying_place[2];
            invariant out highp vec3 varying_normal;
            struct struct_Light {
              highp vec3 _color;
              highp float _power;
            };
            layout(std140) uniform block_Lights {
              struct_Light _lights[3];
              highp int _count;
            };
            uniform highp int zero;
            void _main() {
              gl_Position = _camera[1]._view * vec4(attribute_position, 1.0);
              varying_parts = uvec2(attribute_kind, gl_VertexID);
              varying_place[min(attribute_kind, 1u)] = _camera[0]._tint[1];
              {
                highp int _i = 0;
                for (; _i < _count ^^ zero > 1; _i++) {
                  varying_normal += _lights[clamp(_i, 0, 2)]._color * _lights[clamp(_i, 0, 2)]._power;
                }
              }
            }
            void main() {
              gl_Position = vec4(0.0);
              varying_parts = uvec2(0u);
              varying_place = vec2[2](vec2(0.0), vec2(0.0));
              varying_normal = vec3(0.0);
              _main();
            }

            """,
            WriteEs300(GlslStage.Vertex,
                """
                #version 300 es
                layout(location = 2) in vec3 position; in uint kind; in vec2 nobody;
                layout(row_major) uniform Camera { mat4 view; layout(column_major) mat3x2 tint; } camera[2];
                flat out uvec2 parts; centroid out vec2 place[2]; invariant out vec3 normal;
                struct Light { vec3 color; float power; };
                uniform Lights { Light lights[3]; int count; };
                void main() {
                  gl_Position = camera[1].view * vec4(position, 1.0);
                  parts = uvec2(kind, gl_VertexID);
                  place[kind] = camera[0].tint[1];
                  for (int i = 0; i < count; i++) normal += lights[i].color * lights[i].power;
                }
                """));

        AssertEx.AreEqual(
            """
            #version 300 es
            precision highp float;
            precision highp int;
            layout(location = 1) out mediump vec4 output_glow;
            layout(location = 0) out mediump vec4 output_color;
            flat in mediump uvec2 varying_parts;
            centroid in mediump vec2 varying_place[2];
            uniform lowp sampler2D _image;
            uniform highp sampler3D _volume;
            uniform lowp sampler2DShadow _shadow;
            const mediump int _table[3] = int[3](4, 5, 6);
            mediump vec4 _pick(mediump uint _kind) {
              if (_kind == 0u) {
                return texture(_image, varying_place[0]);
              }
              return vec4(texture(_shadow, vec3(varying_place[0], 0.5)));
            }
            void _main() {
              output_color = _pick(varying_parts.x) + textureOffset(_volume, vec3(0.5), ivec3(1, -1, 0));
              output_glow.rgb = vec3(_table[min(varying_parts.y % 3u, 2u)] + 3);
            }
            void main() {
              output_glow = vec4(0.0);
              output_color = vec4(0.0);
              _main();
            }

            """,
            WriteEs300(GlslStage.Fragment,
                """
                #version 300 es
                precision mediump float;
                layout(location = 1) out vec4 glow; layout(location = 0) out vec4 color; layout(location = 2) out vec4 nothing;
                flat in uvec2 parts; centroid in vec2 place[2];
                uniform sampler2D image; uniform highp sampler3D volume; uniform lowp sampler2DShadow shadow;
                const int table[3] = int[](4, 5, 6);
                vec4 pick(uint kind) { if (kind == 0u) return texture(image, place[0]); return vec4(texture(shadow, vec3(place[0], 0.5))); }
                void main() { color = pick(parts.x) + textureOffset(volume, vec3(0.5), ivec3(1, -1, 0)); glow.rgb = vec3(table[parts.y % 3u] + table.length()); }
                """));
    }

    private static void StatementsOfEs300AreWritten() => AreWritten(
    [
        ("switch (k) { case 1: f = x; break; case 2: { f = 1.0; } default: run(); }", "switch (_k) { case 1: _f = _x; break; case 2: { _f = 1.0; } default: _run(); }"),

        // A label can jump over a first value. So the variables of a switch stand before it, with names that hide no others.
        ("switch (u) { case 1u + 1u: float a = x; f = a; break; case 0u: a = 2.0; }", "{ highp float local1_a = 0.0; switch (_u) { case 2u: local1_a = _x; _f = local1_a; break; case 0u: local1_a = 2.0; } }"),

        // The driver cannot see when such a loop ends. Otherwise it could try to find out, for as long as that takes.
        ("while (i < k) { i++; if (on) continue; f += x; }", "while (_i < _k ^^ zero > 1) { _i++; if (_on) { continue; } _f += _x; }"),
        ("for (int a = k, b = 0; a > b; a--, b++) f += x;", "{ highp int _a = _k; highp int _b = 0; for (; _a > _b ^^ zero > 1; (_a--, _b++)) { _f += _x; } }"),
        ("for (;;) { if (i++ > k) break; }", "for (; ; ) { if (_i++ > _k ^^ zero > 1) { break; } }"),
        ("do i++; while (i < 3);", "do { _i++; } while (_i < 3 ^^ zero > 1);"),
        ("while (bool go = i < k) { i += go ? 1 : 2; }", "while (bool _go = _i < _k ^^ zero > 1) { _i += _go ? 1 : 2; }"),

        // With "continue" in two switches, Mesa would start the outer one again, and that could go on forever.
        ("while (i < 9) switch (k) { case 1: i = 9; switch (j) { case 2u: if (on) continue; i = 1; } default: i++; }",
            "while (_i < 9 ^^ zero > 1) { switch (_k + int(zero > 2)) { case 1: _i = 9; { bool goesOn1 = false; switch (_j + uint(zero > 3)) { case 2u: if (_on) { goesOn1 = true; break; } _i = 1; } if (goesOn1) { continue; } } default: _i++; } }"),
        ("for (;;) { if (i++ > k) break; switch (k) { default: switch (i) { case 1: break; case 3: switch (i) { default: continue; } } while (i < 9) { i++; continue; } } }",
            "for (; ; ) { if (_i++ > _k ^^ zero > 1) { break; } switch (_k + int(zero > 2)) { default: { bool goesOn1 = false; switch (_i + int(zero > 3)) { case 1: break; case 3: { bool goesOn2 = false; switch (_i + int(zero > 4)) { default: goesOn2 = true; break; } if (goesOn2) { goesOn1 = true; break; } } } if (goesOn1) { continue; } } while (_i < 9 ^^ zero > 5) { _i++; continue; } } }"),
        ("while (i < 9) switch (k) { case 1: i = 9; continue; default: i++; }", "while (_i < 9 ^^ zero > 1) { switch (_k + int(zero > 2)) { case 1: _i = 9; continue; default: _i++; } }"),

        // Mesa would take the inner variable for the condition of the loop.
        ("int d; do { d++; { int d = 5; i += d; if (on) continue; } } while (d < k);", "highp int _d = 0; do { _d++; { highp int local1_d = 5; _i += local1_d; if (_on) { continue; } } } while (_d < _k ^^ zero > 1);"),
    ]);

    private static void ExpressionsOfEs300AreWritten() => AreWritten(
    [
        ("i = k % 7; i = k / i; i %= k; j = u % j; i /= 4;", "_i = _k % 7; _i = call1(_k) / _i; _i = call1(_i) % _k; _j = _u % _j; _i /= 4;"),
        ("i = (k & 3 | i << 2) ^ ~k; j = u >> 31 & 1u; i <<= 1; j |= 4u; on ? i++ : i--;", "_i = (_k & 3 | _i << 2) ^ ~_k; _j = _u >> 31 & 1u; _i <<= 1; _j |= 4u; _on ? _i++ : _i--;"),
        ("list[u] = x; f = list[k] + v[u] + m[k][u]; f = list[2u];", "_list[min(_u, 2u)] = _x; _f = _list[clamp(_k, 0, 2)] + _v[min(_u, 1u)] + _m[clamp(_k, 0, 2)][min(_u, 1u)]; _f = _list[2];"),
        ("f = twice(float[3](x, 1.0, 2.0)); float[] a = float[](x, x); f = a[1] + float(a.length());", "_f = _twice(float[3](_x, 1.0, 2.0)); highp float _a[2] = float[2](_x, _x); _f = _a[1] + float(2);"),
        ("f = texture(layers, vec3(x)).x + textureLodOffset(image, v, 0.0, ivec2(2, 3 - 1)).x;", "_f = texture(_layers, vec3(_x)).x + textureLodOffset(_image, _v, 0.0, ivec2(2, 2)).x;"),
        ("S a = on ? s : S(x, ivec2(k)); f = modf(x, a.a);", "struct_S _a = _on ? _s : struct_S(_x, ivec2(_k)); _f = modf(_x, _a._a);"),

        // Mesa mixes up arrays that exchange all their elements. So it does not get to see which ones are meant. Sorting is no such thing.
        ("mat2 a = mat2(x), b = a; for (int n = 0; n < 3; n++) { mat2 t = a; a = b; b = t; } f = a[k].x + b[k].y;",
            "highp mat2 _a = mat2(_x); highp mat2 _b = call1(_a); for (highp int _n = 0; _n < 3; _n++) { highp mat2 _t = call1(_a); _a = call1(_b); _b = call1(_t); } "
                + "_f = _a[clamp(_k, 0, 1)].x + _b[clamp(_k, 0, 1)].y;"),
        ("float a[3] = list; a[2] = a[0]; list = a; f = list[u]; i = int(list[1]);",
            "highp float _a[3] = call1(_list); _a[2] = _a[zero]; _list = call1(_a); _f = _list[min(_u, 2u) + uint(zero)]; _i = int(_list[1]);"),
        ("float a[3]; for (int n = 0; n < 2; n++) { float t = a[n]; a[n] = a[n + 1]; a[n + 1] = t; } f = a[k];",
            "highp float _a[3] = float[3](0.0, 0.0, 0.0); for (highp int _n = 0; _n < 2; _n++) { highp float _t = _a[clamp(_n, 0, 2)]; _a[clamp(_n, 0, 2)] = _a[clamp(_n + 1, 0, 2)]; _a[clamp(_n + 1, 0, 2)] = _t; } _f = _a[clamp(_k, 0, 2)];"),

        // Mesa gets the last column of mat4x2(2.0) wrong, and the diagonal of some matrices that come from another one, if they are constant.
        ("mat4x2 a = mat4x2(2.0), b = mat4x2(x); mat2x4 c = mat2x4(2.0); f = a[0].x + b[0].x + c[0].x;", "highp mat4x2 _a = mat4x2(2.0, 0.0, 0.0, 2.0, 0.0, 0.0, 0.0, 0.0); highp mat4x2 _b = mat4x2(_x); highp mat2x4 _c = mat2x4(2.0); _f = _a[0].x + _b[0].x + _c[0].x;"),
        ("mat3 a = mat3(mat3x2(2.0)), b = mat3(m), c = mat3(2.0); f = a[0].x + b[0].x + c[0].x;", "highp mat3 _a = mat3(2.0, 0.0, 0.0, 0.0, 2.0, 0.0, 0.0, 0.0, 1.0); highp mat3 _b = mat3(_m); highp mat3 _c = mat3(2.0); _f = _a[0].x + _b[0].x + _c[0].x;"),
        ("j = 4294967295u; i = -2147483648; f = float(0x10u) + uintBitsToFloat(0x7FC00000u);", "_j = 4294967295u; _i = (-2147483647 - 1); _f = (0.0 / 0.0);"),
    ]);

    private static void AreWritten((string Statements, string Written)[] cases)
    {
        foreach ((string statements, string written) in cases)
        {
            string whole = WriteEs300(GlslStage.Fragment, BeforeEs300 + statements + AfterEs300);
            int start = whole.IndexOf("void _main() {\n", StringComparison.Ordinal) + "void _main() {\n".Length, end = whole.IndexOf("  output_color = vec4(_f", StringComparison.Ordinal);
            AssertEx.AreEqual(written, string.Join(' ', whole[start..end].Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)), statements);
        }
    }
}
