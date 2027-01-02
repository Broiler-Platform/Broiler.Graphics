using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// What the front end writes for the driver (roadmap M4-7 and M4-8), as text. Whether a driver takes it,
/// and whether it then does the right thing, is a question for <see cref="DriverTests"/>.
/// </summary>
internal static partial class WriterTests
{
    /// <summary>Something of every type. What a test does not use is not written, so none of this gets in its way.</summary>
    private const string Before =
        "precision mediump float; uniform float u; uniform vec4 color; uniform bool on; uniform sampler2D image; uniform samplerCube sky; uniform sampler2D images[2];\n"
        + "struct S { float x; vec2 y; }; uniform S s; varying vec2 place; float f; int i; bool b; vec3 v; mat3 m; float list[4]; S t; void run() { f = u; } void walk() { f = 0.0; } float twice(float x) { return x * 2.0; }\n"
        + "void main() {\n";

    private const string After = "\n}";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("writer: a fragment shader", FragmentShaderIsWritten));
        tests.Add(("writer: a vertex shader", VertexShaderIsWritten));
        tests.Add(("writer: every number has all its bits", PrecisionIsFull));
        tests.Add(("writer: operators, and the parentheses that they need", OperatorsAreWritten));
        tests.Add(("writer: constants as numbers", ConstantsAreWritten));
        tests.Add(("writer: an index that is not constant stays inside", IndexesAreClamped));
        tests.Add(("writer: a driver cannot see where a long loop ends", LongLoopsHideTheirEnd));
        tests.Add(("writer: a driver cannot see what ends a loop early", JumpsHideTheirCondition));
        tests.Add(("writer: a division of whole numbers cannot overflow", DivisionsAreSafe));
        tests.Add(("writer: functions of the language have their new names", FunctionsAreRenamed));
        tests.Add(("writer: coordinates for a driver that must only get numbers", CoordinatesAreClamped));
        tests.Add(("writer: statements", StatementsAreWritten));
        tests.Add(("writer: only what can happen is written", OnlyActivePartsAreWritten));
        tests.Add(("writer: variables start with a value", VariablesHaveValues));
        tests.Add(("writer: functions of the page", PageFunctionsAreWritten));
        tests.Add(("writer: structures, with and without a name", StructuresAreWritten));
        tests.Add(("writer: names that the driver might take for something else", NamesAreSafe));
        tests.Add(("writer: a counter that chooses a sampler", SamplersAreChosen));
        tests.Add(("writer: colours and depth", OutputsAreWritten));
        tests.Add(("writer: what is invariant", InvarianceIsWritten));
        tests.Add(("writer: shaders in GLSL ES 3.00", ShadersOfEs300AreWritten));
        tests.Add(("writer: statements of GLSL ES 3.00", StatementsOfEs300AreWritten));
        tests.Add(("writer: expressions of GLSL ES 3.00", ExpressionsOfEs300AreWritten));
        tests.Add(("limits: a short shader that becomes a long one ends in a message", LongResultsAreRefused));
        tests.Add(("limits: deep trees are pruned and written with little stack left", LittleStackIsEnough));
    }

    private static void FragmentShaderIsWritten()
    {
        AssertEx.AreEqual(
            """
            #version 300 es
            precision highp float;
            precision highp int;
            layout(location = 0) out highp vec4 color0;
            uniform lowp sampler2D _image;
            uniform mediump vec4 _tint;
            in mediump vec2 varying_place;
            mediump vec4 _pick(mediump float _alpha) {
              return texture(_image, varying_place) * vec4(1.0, 1.0, 1.0, _alpha);
            }
            void _main() {
              color0 = _pick(0.5) * _tint;
            }
            void main() {
              color0 = vec4(0.0);
              _main();
            }

            """,
            Write(GlslStage.Fragment,
                """
                // Tints a picture.
                precision mediump float;
                #define HALF .5
                uniform sampler2D image;
                uniform vec4 tint, unused;
                varying vec2 place;
                vec4 pick(float alpha) { return texture2D(image, place) * vec4(1., 1., 1., alpha); }
                void main(void) { gl_FragColor = pick(HALF) * tint; }
                """));
    }

    /// <summary>
    /// Pages on PCs count on 32 bits, whatever they ask for. Apart from that, nothing is different. All the other tests
    /// here show the shaders as phones get them, because these say more.
    /// </summary>
    private static void PrecisionIsFull()
    {
        int count = 0;
        var fewerBits = new Regex(@"\b(lowp|mediump)\b");

        // Structures without a name get one that is made from their text.
        var nameFromText = new Regex("structOf[0-9A-F]{64}");
        foreach (RecordedShader shader in ShaderCorpus.Suite.Concat(ShaderCorpus.SuiteOfWebGL2).Concat(ShaderCorpus.CornerCases).Where(shader => shader.Extensions is not null))
        {
            GlslResources resources = Reading.ResourcesFor(shader.IsWebGL2, keepsPrecision: true) with { KeepsPrecision = false };
            string? full = GlslFrontEnd.Translate(shader.Stage, shader.Source, shader.Extensions!.Value, resources).DriverSource, kept = ShaderCorpus.Translate(shader, keepsPrecision: true).DriverSource;
            if (full is null || !fewerBits.IsMatch(kept!))
                continue;
            count++;
            AssertEx.IsFalse(fewerBits.IsMatch(full), full);
            string[] lines = nameFromText.Replace(full, "structure").Split('\n'), others = nameFromText.Replace(fewerBits.Replace(kept!, "highp"), "structure").Split('\n');
            AssertEx.AreEqual(lines.Length, others.Length, shader.Name);
            foreach ((string one, string other) in lines.Zip(others))
                AssertEx.IsTrue(one == other, $"{shader.Name}: '{one}' and '{other}' are not alike.");
        }

        AssertEx.IsTrue(count > 1_000, $"Only {count} shaders ask for fewer bits.");
    }

    private static void VertexShaderIsWritten()
    {
        AssertEx.AreEqual(
            """
            #version 300 es
            precision highp float;
            precision highp int;
            in highp vec3 attribute_position;
            uniform highp mat4 _world;
            out highp vec2 varying_place;
            out highp float varying_never;
            void _main() {
              gl_Position = _world * vec4(attribute_position, 1.0);
              varying_place = attribute_position.xy;
            }
            void main() {
              gl_Position = vec4(0.0);
              varying_place = vec2(0.0);
              varying_never = 0.0;
              _main();
            }

            """,
            Write(GlslStage.Vertex, "attribute vec3 position, normal; uniform mat4 world; varying vec2 place; varying float never;\nvoid main() { gl_Position = world * vec4(position, 1.0); place = position.xy; }"));
    }

    private static void OperatorsAreWritten()
    {
        foreach ((string statement, string written) in new[]
        {
            ("f = u - (f - u);", "_f = _u - (_f - _u);"),
            ("f = (u - f) - u;", "_f = _u - _f - _u;"),
            ("f = u / (f * u);", "_f = _u / (_f * _u);"),
            ("f = (u + f) * u + f;", "_f = (_u + _f) * _u + _f;"),
            ("f = ((((u))));", "_f = _u;"),
            ("f = -(-u);", "_f = -(-_u);"),
            ("f = -(--f);", "_f = -(--_f);"),
            ("f = -(on, --f);", "_f = -(--_f);"),
            ("f = - -f - -u;", "_f = -(-_f) - -_u;"),
            ("f = -(u + f);", "_f = -(_u + _f);"),
            ("f = -f++;", "_f = -_f++;"),
            ("f = (f = u) + 1.0;", "_f = (_f = _u) + 1.0;"),
            ("f = f = u;", "_f = _f = _u;"),
            ("f *= u + 1.0;", "_f *= _u + 1.0;"),
            ("b = !(on && b);", "_b = !(_on && _b);"),
            ("b = on || b && on ^^ b;", "_b = _on || _b && _on ^^ _b;"),
            ("b = (on || b) && (on ^^ b);", "_b = (_on || _b) && (_on ^^ _b);"),
            ("b = u < f == on;", "_b = _u < _f == _on;"),
            ("b = on != (u >= f);", "_b = _on != _u >= _f;"),
            ("f = on ? u : b ? 1.0 : f;", "_f = _on ? _u : _b ? 1.0 : _f;"),
            ("f = (on ? b : on) ? u : f;", "_f = (_on ? _b : _on) ? _u : _f;"),
            ("f = (on ? u : f) * 2.0;", "_f = (_on ? _u : _f) * 2.0;"),
            ("f = twice((f++, u));", "_f = _twice((_f++, _u));"),
            ("v.zx = color.rg;", "_v.zx = _color.rg;"),
            ("f = (v * m).x;", "_f = (_v * _m).x;"),
            ("f = (t = s).y.x;", "_f = (_t = _s)._y.x;"),
        })
        {
            AssertStatements(statement, written);
        }
    }

    private static void ConstantsAreWritten()
    {
        foreach ((string statement, string written) in new[]
        {
            ("f = 1.;", "_f = 1.0;"),
            ("f = .5e1 + 1e-7;", "_f = 5.0;"),
            ("f = 1e-7;", "_f = 1E-07;"),
            ("f = 16777216.0;", "_f = 16777216.0;"),
            ("f = 1e20;", "_f = 1E+20;"),
            ("f = u * -1.0;", "_f = _u * (-1.0);"),
            ("f = -1.0;", "_f = -1.0;"),
            ("f = 1.0 / 0.0;", "_f = (1.0 / 0.0);"),
            ("f = -1.0 / 0.0;", "_f = (-1.0 / 0.0);"),
            ("f = 0.0 / 0.0;", "_f = (0.0 / 0.0);"),
            ("i = 7 / 2 + 010 + 0x1F;", "_i = 42;"),
            ("i = -2147483647 - 1;", "_i = (-2147483647 - 1);"),
            ("b = 1.0 < 2.0;", "_b = true;"),
            ("v = vec3(1.0) * 2.0;", "_v = vec3(2.0, 2.0, 2.0);"),
            ("v = vec3(1.0);", "_v = vec3(1.0);"),
            ("f = sin(0.0) + sqrt(4.0);", "_f = 2.0;"),
            ("f = S(1.0, vec2(2.0, 3.0)).y.y;", "_f = 3.0;"),
            ("m = mat3(2.0);", "_m = mat3(2.0);"),

            // Names stay, because a constant can be large and used often.
            ("const float c = 2.0 * 3.0; f = c;", "const mediump float _c = 6.0; _f = _c;"),
            ("const float c = 2.0; f = c * 3.0;", "const mediump float _c = 2.0; _f = 6.0;"),
            ("i = gl_MaxVertexAttribs;", "_i = 16;"),
        })
        {
            AssertStatements(statement, written);
        }
    }

    private static void IndexesAreClamped()
    {
        AssertStatements("list[1 + 1] = v[0] + m[2][1];", "_list[2] = _v[0] + _m[2][1];");
        AssertStatements(
            "for (int k = 0; k < 9; k++) f = list[k] + v[k + 1] + m[k][k];",
            "for (mediump int _k = 0; _k < 9; _k++) { _f = _list[clamp(_k, 0, 3)] + _v[clamp(_k + 1, 0, 2)] + _m[clamp(_k, 0, 2)][clamp(_k, 0, 2)]; }");

        string vertex = Write(GlslStage.Vertex, "uniform int n; uniform vec4 a[8]; struct S { mat4 b[3]; }; uniform S s[2]; void main() { gl_Position = a[n] * s[n].b[n / 2]; }");
        AssertContains(vertex, "gl_Position = _a[clamp(_n, 0, 7)] * _s[clamp(_n, 0, 1)]._b[clamp(_n / 2, 0, 2)];");
    }

    private static void LongLoopsHideTheirEnd()
    {
        // The driver may repeat the body of a short loop.
        AssertStatements("for (int k = 0; k < 100; k++) f += u;", "for (mediump int _k = 0; _k < 100; _k++) { _f += _u; }");
        AssertStatements("for (int k = 0; k > 5; k--) f += u;", "for (mediump int _k = 0; _k > 5; _k--) { _f += _u; }");
        AssertStatements("for (int k = 5; k == 5; k++) f += u;", "for (mediump int _k = 5; _k == 5; _k++) { _f += _u; }");

        // All rounds together, these are long, or never end.
        AssertStatements("for (int k = 0; k < 10000; k++) f += u;", "for (mediump int _k = 0; _k < 10000 + int(zero > 1); _k++) { _f += _u; }");
        AssertStatements("for (int k = 9999; k >= 0; --k) f += u;", "for (mediump int _k = 9999; _k >= 0 + int(zero > 1); --_k) { _f += _u; }");
        AssertStatements("for (float k = 5000.0; k > -1.0; k -= 0.5) f += u;", "for (mediump float _k = 5000.0; _k > (-1.0) + float(zero > 1); _k -= 0.5) { _f += _u; }");
        AssertStatements("for (int k = 0; k != 1; k += 2147483647) f += u;", "for (mediump int _k = 0; _k != 1; _k += 2147483647) { _f += _u; }");
        AssertStatements("for (int k = 0; k <= 1; k--) f += u;", "for (mediump int _k = 0; _k <= 1 + int(zero > 1); _k--) { _f += _u; }");
        AssertStatements("for (float k = 0.0; k < 1.0; k += 0.0) f += u;", "for (mediump float _k = 0.0; _k < 1.0 + float(zero > 1); _k += 0.0) { _f += _u; }");

        // Of two such loops, only the outer one is too long. A function counts with everything that it does.
        AssertStatements(
            "for (int k = 0; k < 100; k++) for (int l = 0; l < 100; l++) f += u;",
            "for (mediump int _k = 0; _k < 100 + int(zero > 1); _k++) { for (mediump int _l = 0; _l < 100; _l++) { _f += _u; } }");
        AssertContains(
            Write(GlslStage.Fragment, "precision mediump float; uniform float u; void f() { for (int k = 0; k < 100; k++) gl_FragColor += sin(u); } void main() { for (int k = 0; k < 9; k++) f(); }"),
            "void _main() {\n  for (mediump int _k = 0; _k < 9 + int(zero > 1); _k++) {\n");

        string shader = WriteBody("for (int k = 0; k < 10000; k++) f += u;");
        AssertContains(shader, "uniform highp int zero;\nvoid _main() {\n");
        AssertContains(Write(GlslStage.Vertex, "uniform float u; void main() { for (int k = 0; k < 10000; k++) gl_Position.x += u; }"), "uniform highp int zero;\nvoid _main() {\n");
        AssertEx.IsFalse(WriteBody("for (int k = 0; k < 100; k++) f += u;").Contains("zero", StringComparison.Ordinal));
    }

    private static void JumpsHideTheirCondition()
    {
        foreach ((string condition, string written) in new[]
        {
            // The difference of two whole numbers could be too much for Mesa. It finds them behind other types as well.
            ("k < -2147483647", "_k < (-2147483647) ^^ zero > 1"),
            ("i == 3", "_i == 3 ^^ zero > 1"),
            ("b", "_b ^^ zero > 1"),
            ("b || f > 1.0", "(_b || _f > 1.0) ^^ zero > 1"),
            ("f == 1.0", "_f == 1.0 ^^ zero > 1"),
            ("k > 2 && k == i", "_k > 2 && _k == _i ^^ zero > 1"),
            ("k >= int(u)", "_k >= int(_u) ^^ zero > 1"),

            // The counter and a constant that is not large are harmless.
            ("k == 3", "_k == 3"),
            ("-500000000 > k", "(-500000000) > _k"),
            ("!(k < 2) && k != 5 || on", "!(_k < 2) && _k != 5 || _on"),
        })
        {
            AssertStatements($"for (int k = 0; k < 9; k++) {{ if ({condition}) break; f += u; }}", $"for (mediump int _k = 0; _k < 9; _k++) {{ if ({written}) {{ break; }} _f += _u; }}");
        }

        // It can be any kind of jump, wherever it stands, but there has to be a loop around it.
        AssertStatements(
            "for (int k = 0; k < 9; k++) { if (b) f += u; else if (b) continue; for (int l = 0; l < 2; l++) { if (b) { if (b) return; } } }",
            "for (mediump int _k = 0; _k < 9; _k++) { if (_b ^^ zero > 1) { _f += _u; } else if (_b ^^ zero > 2) { continue; } "
                + "for (mediump int _l = 0; _l < 2; _l++) { if (_b ^^ zero > 3) { if (_b ^^ zero > 4) { return; } } } }");
        AssertStatements(
            "if (b) return; for (int k = 0; k < 9; k++) { if (b) for (int l = 0; l < 2; l++) break; if (b) f += u; }",
            "if (_b) { return; } for (mediump int _k = 0; _k < 9; _k++) { if (_b) { for (mediump int _l = 0; _l < 2; _l++) { break; } } if (_b) { _f += _u; } }");
    }

    private static void DivisionsAreSafe()
    {
        const string least = "highp int call1(highp int a1) {\n  return max(a1, -2147483647);\n}\n";
        foreach ((string statement, string written, string? helper) in new[]
        {
            // One of the two numbers rules it out.
            ("i = i / 2;", "_i = _i / 2;", null),
            ("i /= 2;", "_i /= 2;", null),
            ("i = 7 / i;", "_i = 7 / _i;", null),
            ("ivec2 c; c = c / ivec2(2, 3);", "_c = _c / ivec2(2, 3);", null),
            ("f = f / f;", "_f = _f / _f;", null),

            ("i = i / i;", "_i = call1(_i) / _i;", least),
            ("i = i * (i / (i - 1)) * i;", "_i = _i * (call1(_i) / (_i - 1)) * _i;", least),
            ("i = i / -1;", "_i = call1(_i) / (-1);", least),
            ("i = (-2147483647 - 1) / i;", "_i = call1((-2147483647 - 1)) / _i;", least),
            ("i /= i + 1;", "_i = call1(_i) / (_i + 1);", least),
            ("f = float(i /= i);", "_f = float(_i = call1(_i) / _i);", least),
            ("ivec3 c; c.zx /= i;", "_c.zx = call1(_c.zx) / _i;", "highp ivec2 call1(highp ivec2 a1) {\n  return max(a1, -2147483647);\n}\n"),
            ("ivec2 c; c = i / c;", "_c = call1(_i) / _c;", least),
            ("ivec2 c; c = c / ivec2(2, 0);", "_c = call1(_c) / ivec2(2, 0);", "highp ivec2 call1(highp ivec2 a1) {\n  return max(a1, -2147483647);\n}\n"),
        })
        {
            AssertEx.AreEqual(written, Body(statement)[^1]);
            if (helper is not null)
                AssertContains(WriteBody(statement), helper);
        }
    }

    private static void CoordinatesAreClamped()
    {
        foreach ((string call, string written, string helper) in new[]
        {
            ("texture2D(image, place)", "texture(_image, call1(varying_place))", "highp vec2 call1(highp vec2 a1) {\n  return clamp(a1, -1e30, 1e30);\n}\n"),
            ("texture2D(image, place, 1.0)", "texture(_image, call1(varying_place), 1.0)", "highp vec2 call1(highp vec2 a1) {\n  return clamp(a1, -1e30, 1e30);\n}\n"),
            ("textureCubeLodEXT(sky, v, 1.0)", "textureLod(_sky, call1(_v), 1.0)", "highp vec3 call1(highp vec3 a1) {\n  return clamp(a1, -1e30, 1e30);\n}\n"),
            ("texture2DGradEXT(image, place, place, place)", "textureGrad(_image, call1(varying_place), varying_place, varying_place)", "highp vec2 call1(highp vec2 a1) {\n  return clamp(a1, -1e30, 1e30);\n}\n"),

            // The driver divides these by itself, and what comes out can be no number either.
            ("texture2DProj(image, color)", "call1(_color)", "highp vec4 call1(highp vec4 a1) {\n  return texture(_image, clamp(a1.xy / a1.w, -1e30, 1e30));\n}\n"),
            ("texture2DProj(image, v, 1.0)", "call1(_v, 1.0)", "highp vec4 call1(highp vec3 a1, highp float a2) {\n  return texture(_image, clamp(a1.xy / a1.z, -1e30, 1e30), a2);\n}\n"),
            ("texture2DProjLodEXT(image, v, 1.0)", "call1(_v, 1.0)", "highp vec4 call1(highp vec3 a1, highp float a2) {\n  return textureLod(_image, clamp(a1.xy / a1.z, -1e30, 1e30), a2);\n}\n"),
            ("texture2DProjGradEXT(image, color, place, place)", "call1(_color, varying_place, varying_place)",
                "highp vec4 call1(highp vec4 a1, highp vec2 a2, highp vec2 a3) {\n  return textureGrad(_image, clamp(a1.xy / a1.w, -1e30, 1e30), a2, a3);\n}\n"),
        })
        {
            string source = "#extension all : warn\n" + Before + $"vec4 color_; color_ = {call};" + After;
            string shader = GlslFrontEnd.Translate(GlslStage.Fragment, source, GlslExtensions.All, Reading.ChromiumResources with { ClampsCoordinates = true }).DriverSource!;
            AssertContains(shader, $"  _color_ = {written};\n");
            AssertContains(shader, helper);
        }

        const string loop = "precision mediump float; uniform sampler2D images[2]; void main() { for (int i = 0; i < 2; i++) gl_FragColor += texture2D(images[i], vec2(0.5)); }";
        AssertContains(
            GlslFrontEnd.Translate(GlslStage.Fragment, loop, GlslExtensions.None, Reading.ChromiumResources with { ClampsCoordinates = true }).DriverSource!,
            "return texture(_images[0], clamp(a1, -1e30, 1e30));");
    }

    private static void FunctionsAreRenamed()
    {
        foreach ((string statement, string written) in new[]
        {
            ("color_ = texture2D(image, place);", "texture(_image, varying_place)"),
            ("color_ = texture2D(image, place, 1.0);", "texture(_image, varying_place, 1.0)"),
            ("color_ = texture2DProj(image, color);", "textureProj(_image, _color)"),
            ("color_ = textureCube(sky, v);", "texture(_sky, _v)"),
            ("color_ = texture2DLodEXT(image, place, 1.0);", "textureLod(_image, varying_place, 1.0)"),
            ("color_ = texture2DProjLodEXT(image, color, 1.0);", "textureProjLod(_image, _color, 1.0)"),
            ("color_ = textureCubeLodEXT(sky, v, 1.0);", "textureLod(_sky, _v, 1.0)"),
            ("color_ = texture2DGradEXT(image, place, place, place);", "textureGrad(_image, varying_place, varying_place, varying_place)"),
            ("color_ = texture2DProjGradEXT(image, color, place, place);", "textureProjGrad(_image, _color, varying_place, varying_place)"),
            ("color_ = textureCubeGradEXT(sky, v, v, v);", "textureGrad(_sky, _v, _v, _v)"),
            ("color_ = dFdx(color) + dFdy(color) + fwidth(color);", "dFdx(_color) + dFdy(_color) + fwidth(_color)"),
            ("color_ = mix(color, color, 0.5);", "mix(_color, _color, 0.5)"),
        })
        {
            string[] body = Body("vec4 color_; " + statement, "#extension all : warn\n", GlslExtensions.All);
            AssertEx.AreEqual($"_color_ = {written};", body[^1]);
        }

        string vertex = Write(GlslStage.Vertex, "uniform sampler2D image; uniform samplerCube sky; void main() { gl_Position = texture2DLod(image, vec2(0.0), 1.0) + textureCubeLod(sky, vec3(0.0), 1.0) + texture2DProjLod(image, vec3(0.0), 1.0); }");
        AssertContains(vertex, "textureLod(_image, vec2(0.0), 1.0) + textureLod(_sky, vec3(0.0), 1.0) + textureProjLod(_image, vec3(0.0), 1.0)");
    }

    private static void StatementsAreWritten()
    {
        foreach ((string statements, string written) in new[]
        {
            ("if (on) f = u;", "if (_on) { _f = _u; }"),
            ("if (on) f = u; else if (b) { f = 1.0; } else f = 2.0;", "if (_on) { _f = _u; } else if (_b) { _f = 1.0; } else { _f = 2.0; }"),
            ("if (on) if (b) f = u; else f = 1.0;", "if (_on) { if (_b) { _f = _u; } else { _f = 1.0; } }"),
            ("{ f = u; { f = 1.0; } }", "{ _f = _u; { _f = 1.0; } }"),
            ("for (int k = 5; k >= 0; k -= 2) { if (on) break; if (b) continue; f = u; }", "for (mediump int _k = 5; _k >= 0; _k -= 2) { if (_on) { break; } if (_b ^^ zero > 1) { continue; } _f = _u; }"),
            ("for (float k = 0.0; k != 1.0; ++k) f = k;", "for (mediump float _k = 0.0; _k != 1.0; ++_k) { _f = _k; }"),
            ("if (on) discard; if (b) return; f = u;", "if (_on) { discard; } if (_b) { return; } _f = _u;"),
            ("float a = u, c = a; f = c;", "mediump float _a = _u; mediump float _c = _a; _f = _c;"),

            // Expressions whose value nobody wants become statements of their own.
            ("f = u, run();", "_f = _u; _run();"),
            ("on ? run() : walk();", "if (_on) { _run(); } else { _walk(); }"),
            ("(run(), on ? walk() : run()), f++;", "_run(); if (_on) { _walk(); } else { _run(); } _f++;"),
            ("(f++, v).x;", "_f++;"),

            // A function without a value cannot be part of an expression everywhere, so another one gives it a value.
            ("f = (run(), u);", "_f = (call1(), _u);"),
        })
        {
            AssertStatements(statements, written);
        }

        AssertContains(WriteBody("f = (run(), u); f = (run(), 1.0);"), "bool call1() {\n  _run(); return true;\n}\n");
    }

    private static void OnlyActivePartsAreWritten()
    {
        foreach ((string statements, string written) in new[]
        {
            ("f; u + 1.0; (f, u); ;", ""),
            ("f = (u, 1.0);", "_f = 1.0;"),
            ("f = true ? u : twice(u);", "_f = _u;"),
            ("if (false) f = u; else f = 1.0;", "{ _f = 1.0; }"),
            ("if (1 > 2) f = u;", ""),
            ("{ { } }", ""),
            ("return; f = u;", "return;"),
            ("{ discard; } f = u;", "{ discard; }"),
            ("float a = u; float c = a;", ""),
            ("float a = u; float c = twice(a);", "mediump float _a = _u; mediump float _c = _twice(_a);"),
            ("for (int k = 0; k < 3; k++) { break; f = u; }", "for (mediump int _k = 0; _k < 3; _k++) { break; }"),
            ("if (on) { }", "if (_on) { }"),
        })
        {
            AssertStatements(statements, written);
        }

        // Functions and variables that nobody needs are gone, and so is what only they need.
        string shader = Write(GlslStage.Fragment, "precision mediump float; uniform float a, b; float c = b; float d() { return c; } float e() { return d(); } void main() { gl_FragColor = vec4(a); if (false) e(); }");
        AssertContains(shader, "uniform mediump float _a;");
        foreach (string name in new[] { "_b", "_c", "_d", "_e" })
            AssertEx.IsFalse(shader.Contains(name + ";", StringComparison.Ordinal) || shader.Contains(name + "(", StringComparison.Ordinal), $"{name} is not needed in\n{shader}");
    }

    private static void VariablesHaveValues()
    {
        AssertStatements(
            "float a; ivec2 c; mat2 d; bool e; S g; float h[2]; f = a + float(c.x) + d[0].x + float(e) + g.x + h[0];",
            "mediump float _a = 0.0; mediump ivec2 _c = ivec2(0); mediump mat2 _d = mat2(0.0); bool _e = false; struct_S _g = struct_S(0.0, vec2(0.0)); "
                + "mediump float _h[2] = float[2](0.0, 0.0); _f = _a + float(_c.x) + _d[0].x + float(_e) + _g._x + _h[0];");

        // A long list of zeros would be longer than a loop, and drivers are better with a loop from four elements on.
        AssertStatements("vec4 a[17]; f = a[0].x;", "mediump vec4 _a[17]; for (int i1 = 0; i1 < 17; i1++) { _a[i1] = vec4(0.0); } _f = _a[0].x;");
        AssertStatements("bool a[4]; b = a[0];", "bool _a[4]; for (int i1 = 0; i1 < 4; i1++) { _a[i1] = false; } _b = _a[0];");
        AssertStatements("bool a[3]; b = a[0];", "bool _a[3] = bool[3](false, false, false); _b = _a[0];");

        // Outside of functions a driver only takes constants, so the rest happens when the shader starts.
        string shader = Write(GlslStage.Fragment, "precision mediump float; uniform float u; float a, b = 2.0, c = u, d = c * b; struct L { vec4 x[20]; bool y; }; L e; void main() { gl_FragColor = vec4(a + b + c + d) + e.x[0]; }");
        AssertContains(shader, "mediump float _a = 0.0;\nmediump float _b = 2.0;\nmediump float _c;\nmediump float _d;\nstruct struct_L {\n  mediump vec4 _x[20];\n  bool _y;\n};\nstruct_L _e;\n");
        AssertContains(shader, "void main() {\n  color0 = vec4(0.0);\n  _c = _u;\n  _d = _c * _b;\n  for (int i1 = 0; i1 < 20; i1++) {\n    _e._x[i1] = vec4(0.0);\n  }\n  _e._y = false;\n  _main();\n}\n");
    }

    private static void PageFunctionsAreWritten()
    {
        // The parameters are named differently, and the precisions too. Some drivers compare those, so the higher one counts.
        string shader = Write(GlslStage.Fragment, "precision mediump float; float f(float, in lowp vec2 b); void main() { gl_FragColor = vec4(f(1.0, vec2(2.0))); } highp float f(highp float x, vec2 y) { return x + y.x; }");
        AssertContains(shader, "highp float _f(highp float unnamed0, mediump vec2 _b);\n");
        AssertContains(shader, "highp float _f(highp float _x, mediump vec2 _y) {\n  return _x + _y.x;\n}\n");

        // What comes out has a value, whatever the function does.
        shader = Write(GlslStage.Fragment, "precision mediump float; float f(out vec2 a, inout int b, const in bool c) { if (c) return 1.0; b = 2; } void main() { vec2 a; int b; gl_FragColor = vec4(f(a, b, true)); }");
        AssertContains(shader, "mediump float _f(out mediump vec2 _a, inout mediump int _b, bool _c) {\n  _a = vec2(0.0);\n  if (_c) {\n    return 1.0;\n  }\n  _b = 2;\n  return 0.0;\n}\n");
        AssertContains(Write(GlslStage.Fragment, "precision mediump float; struct S { float a; bool b[2]; }; void f(out S s) { } void main() { S s; f(s); gl_FragColor = vec4(s.a); }"), "_s = struct_S(0.0, bool[2](false, false));");
    }

    private static void StructuresAreWritten()
    {
        // One structure hides another, but an initial value may still need the outer one. So they stand before the function.
        const string hiding = "struct S { int z; }; S a = S(1); { struct S { S z; }; S c = S(a); i = c.z.z; }";
        AssertStatements(hiding, "struct1_S _a = struct1_S(1); { struct2_S _c = struct2_S(_a); _i = _c._z._z; }");
        AssertContains(WriteBody(hiding), "struct struct1_S {\n  mediump int _z;\n};\nstruct struct2_S {\n  struct1_S _z;\n};\nvoid _main() {\n");

        // Drivers can take very long for many of them, so what nobody uses is left out.
        AssertEx.IsFalse(WriteBody("struct T { int z; }; struct U { T t; } u; f = 1.0; { struct { float a; } v; }", "precision mediump float; struct Outer { float a; }; Outer never(Outer o) { return o; }\n").Contains("struct ", StringComparison.Ordinal));
        AssertContains(
            Write(GlslStage.Fragment, "precision mediump float; struct A { float a; }; struct B { A a; }; struct C { B b[2]; }; struct D { C c; }; uniform C c; void main() { gl_FragColor = vec4(c.b[1].a.a); }"),
            "color0;\nstruct struct_A {\n  mediump float _a;\n};\nstruct struct_B {\n  struct_A _a;\n};\nstruct struct_C {\n  struct_B _b[2];\n};\nuniform struct_C _c;\nvoid _main() {\n");

        // Two shaders share a uniform only if its type has the same name in both. So without a name, the fields count.
        string first = StructureIn("uniform struct { float a; } x, y;");
        AssertEx.AreEqual(first, StructureIn("uniform struct { float a; } y;"));
        AssertEx.IsFalse(first == StructureIn("uniform struct { vec2 a; } y;"));
        AssertEx.IsFalse(first == StructureIn("uniform struct { highp float a; } y;"));

        // Two that are alike are one for the driver.
        AssertEx.AreEqual(first, StructureIn("uniform struct { float a; } x; uniform struct { float a; } y;"));

        static string StructureIn(string uniforms) =>
            Write(GlslStage.Fragment, $"precision mediump float; {uniforms} void main() {{ gl_FragColor = vec4(vec2(y.a), 0.0, 1.0); }}")
                .Split('\n').Single(line => line.StartsWith("struct ", StringComparison.Ordinal));
    }

    private static void NamesAreSafe()
    {
        foreach ((string name, string expected) in new[]
        {
            ("a", "_a"), ("texture", "_texture"), ("a_b_", "_a_b_"), ("a__b", "_0a_1_1b"), ("_a", "_0_1a"), ("_", "_0_1"), ("__", "_0_1_1"), ("a___b", "_0a_1_1_1b"),
            ("a_1_1b", "_a_1_1b"), ("_1a", "_0_11a"), ("0a_1", "_0a_1"),
        })
        {
            AssertEx.AreEqual(expected, GlslNames.ForDriver(name));
        }

        // No two names may become the same, nothing may start with gl_, and two underscores never follow each other.
        var random = new Random(1);
        string[] pages = [.. Enumerable.Range(0, 20_000).Select(_ => new string([.. Enumerable.Range(0, random.Next(1, 8)).Select(_ => "_01a"[random.Next(4)])])).Where(name => !char.IsDigit(name[0])).Distinct()];
        string[] drivers = [.. pages.Select(GlslNames.ForDriver)];
        AssertEx.AreEqual(pages.Length, drivers.Distinct().Count());
        AssertEx.IsTrue(drivers.All(name => name[0] == '_' && !name.Contains("__", StringComparison.Ordinal)));

        // A page can use all the characters that a driver allows, or nearly all. Ours have to be different, but not longer.
        string longest = new('a', 1024), escaped = string.Concat(Enumerable.Repeat("a__", 341));
        string[] shortened = [GlslNames.ForDriver(longest), GlslNames.ForDriver(longest[1..]), GlslNames.ForDriver(escaped), GlslNames.ForDriver(escaped + "b")];
        AssertEx.AreEqual(4, shortened.Distinct().Count());
        AssertEx.IsTrue(shortened.All(name => name.Length < 100 && name.StartsWith("_9", StringComparison.Ordinal) && !name.Contains("__", StringComparison.Ordinal)));
        AssertEx.AreEqual("_" + longest[..900], GlslNames.ForDriver(longest[..900]));

        // Words of newer languages, and functions of this one that the page adds a variant to.
        string shader = Write(GlslStage.Fragment, "precision mediump float; uniform float sample, buffer; float sin(int layout) { return sin(float(layout)); } void main() { float texture = sample + buffer; gl_FragColor = vec4(sin(1) + texture); }");
        AssertContains(shader, "mediump float _sin(mediump int _layout) {\n  return sin(float(_layout));\n}\n");
        AssertContains(shader, "mediump float _texture = _sample + _buffer;\n  color0 = vec4(_sin(1) + _texture);\n");

        // An attribute can have the name of a uniform in the other shader, but not for every driver.
        AssertContains(Write(GlslStage.Vertex, "attribute vec4 color; varying vec4 tone; uniform vec4 light; void main() { gl_Position = color + light; }"), "in highp vec4 attribute_color;\nout highp vec4 varying_tone;\nuniform highp vec4 _light;\n");
    }

    private static void SamplersAreChosen()
    {
        // The driver wants a constant index, so there is a call for each element.
        string shader = WriteBody("for (int k = 0; k < 2; k++) { f = texture2D(images[k], place).x; f = texture2D(images[k], place).y; f = texture2D(images[1], place).z; }");
        AssertContains(shader, "highp vec4 call1(highp int i0, highp vec2 a1) {\n  if (i0 <= 0) {\n    return texture(_images[0], a1);\n  }\n  {\n    return texture(_images[1], a1);\n  }\n}\n");
        AssertContains(shader, "    _f = call1(_k, varying_place).x;\n    _f = call1(_k, varying_place).y;\n    _f = texture(_images[1], varying_place).z;\n");
        AssertEx.IsFalse(shader.Contains("call2", StringComparison.Ordinal), shader);

        // The sampler can also be a field, or belong to a parameter, and the call can change its arguments.
        shader = Write(GlslStage.Fragment, """
            precision mediump float; struct S { sampler2D t; float w; }; uniform S s[2];
            void f(sampler2D t, inout vec4 c) { c += texture2D(t, vec2(0.0)); }
            vec4 g(S p[2]) { vec4 c; for (int k = 0; k < 2; k++) f(p[k].t, c); return c; }
            void main() { gl_FragColor = g(s); }
            """);
        AssertContains(shader, "void call1(struct_S _p[2], highp int i0, inout highp vec4 a1) {\n  if (i0 <= 0) {\n    _f(_p[0]._t, a1); return;\n  }\n  {\n    _f(_p[1]._t, a1); return;\n  }\n}\n");
        AssertContains(shader, "    call1(_p, _k, _c);\n");
    }

    private static void OutputsAreWritten()
    {
        const string enable = "#extension GL_EXT_draw_buffers : enable\n";
        AssertEx.IsFalse(Write(GlslStage.Fragment, "void main() { }").Contains("out ", StringComparison.Ordinal), "This shader has no colour.");

        // Without a line for the extension there is one buffer, whatever the page has enabled.
        string shader = Write(GlslStage.Fragment, "void main() { gl_FragColor = vec4(1.0); }", GlslExtensions.DrawBuffers);
        AssertContains(shader, "out highp vec4 color0;\nvoid _main() {\n  color0 = vec4(1.0);\n}\n");

        // With it, one colour goes to all of them. The page's main function can return anywhere, so that happens after it.
        shader = Write(GlslStage.Fragment, enable + "void main() { gl_FragColor = vec4(1.0); return; }", GlslExtensions.DrawBuffers);
        AssertContains(shader, "layout(location = 7) out highp vec4 color7;\nhighp vec4 color = vec4(0.0);\nvoid _main() {\n  color = vec4(1.0);\n  return;\n}\nvoid main() {\n  _main();\n  color0 = color;\n  color1 = color;\n");

        shader = Write(GlslStage.Fragment, enable + "void main() { for (int i = 0; i < 3; i++) gl_FragData[i] = vec4(1.0); }", GlslExtensions.DrawBuffers);
        AssertContains(shader, "highp vec4 colors[8] = vec4[8](vec4(0.0), vec4(0.0), ");
        AssertContains(shader, "    colors[clamp(_i, 0, 7)] = vec4(1.0);\n");
        AssertContains(shader, "  _main();\n  color0 = colors[0];\n  color1 = colors[1];\n");
        AssertContains(Write(GlslStage.Fragment, "void main() { gl_FragData[0] = vec4(1.0); }"), "highp vec4 colors[1] = vec4[1](vec4(0.0));\nvoid _main() {\n  colors[0] = vec4(1.0);\n}\nvoid main() {\n  _main();\n  color0 = colors[0];\n}\n");

        // A shader that sets the depth only sometimes gets the usual one at other times.
        shader = Write(GlslStage.Fragment, "#extension GL_EXT_frag_depth : enable\nvoid main() { if (gl_FrontFacing) gl_FragDepthEXT = 0.5; }", GlslExtensions.FragmentDepth);
        AssertContains(shader, "    gl_FragDepth = 0.5;\n");
        AssertContains(shader, "void main() {\n  gl_FragDepth = gl_FragCoord.z;\n  _main();\n}\n");
        AssertContains(Write(GlslStage.Vertex, "void main() { if (gl_Position.x > 0.0) gl_PointSize = 5.0; }"), "void main() {\n  gl_Position = vec4(0.0);\n  gl_PointSize = 1.0;\n  _main();\n}\n");
    }

    private static void InvarianceIsWritten()
    {
        // Only what leaves a shader can be invariant now.
        string vertex = Write(GlslStage.Vertex, "invariant gl_Position; varying float a, b; invariant b; invariant varying float c; void main() { a = b = c = 1.0; }");
        AssertContains(vertex, "invariant gl_Position;\nout highp float varying_a;\ninvariant out highp float varying_b;\ninvariant out highp float varying_c;\n");
        AssertContains(Write(GlslStage.Vertex, "#pragma STDGL invariant(all)\nvarying float a; void main() { a = 1.0; }"), "invariant gl_Position;\ninvariant gl_PointSize;\ninvariant out highp float varying_a;\n");

        string fragment = Write(GlslStage.Fragment, "precision mediump float; invariant varying float a; invariant gl_FragCoord; void main() { gl_FragColor = vec4(a) + gl_FragCoord; }");
        AssertContains(fragment, "in mediump float varying_a;");
        AssertEx.IsFalse(fragment.Contains("invariant", StringComparison.Ordinal), fragment);
    }

    private static void LongResultsAreRefused()
    {
        // The name stands here only once, but in the result it is in every line.
        string shader = $"#define A {new string('a', 250)}\nfloat A; void main() {{ {string.Concat(Enumerable.Repeat("A = A; ", 40_000))}}}";
        GlslTranslation translation = GlslFrontEnd.Translate(GlslStage.Vertex, shader, GlslExtensions.None, Reading.ChromiumResources);
        AssertEx.IsTrue(translation.DriverSource is null);
        AssertEx.AreEqual("ERROR: 0:2: '' : shader becomes too long for a driver\n", translation.InfoLog);
    }

    private static void LittleStackIsEnough()
    {
        const int deep = 120;
        string Nested(string open, string inside, string close) => string.Concat(Enumerable.Repeat(open, deep)) + inside + string.Concat(Enumerable.Repeat(close, deep));
        string[] statements =
        [
            "f = " + Nested("twice(", "f", ")") + ";", "f = " + Nested("(f++, ", "f", ")") + ";", "f = " + Nested("-(", "f", ")") + ";", "f = " + Nested("(on ? f : ", "u", ")") + ";",
            "f = " + Nested("(", "f", " + u)") + ";", "f = " + Nested("(true ? ", "u", " : f)") + ";", Nested("{ ", "f = u;", " }"), Nested("if (on) { ", "f = u;", " }"), Nested("if (on) f = 1.0; else ", "f = u;", ""),
        ];
        Exception? failure = null;
        var results = new List<GlslTranslation>();
        var thread = new Thread(
            () =>
            {
                try
                {
                    foreach (string statement in statements)
                        results.Add(GlslFrontEnd.Translate(GlslStage.Fragment, Before + statement + After, GlslExtensions.None, Reading.ChromiumResources));
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();
        AssertEx.IsTrue(failure is null, $"Expected a result, but got {failure}");
        foreach (GlslTranslation result in results)
            AssertEx.IsTrue(result.DriverSource is not null || result.InfoLog.Contains("shader is nested too deeply", StringComparison.Ordinal), result.InfoLog);
    }

    // ---- helpers -----------------------------------------------------------------------------------

    /// <summary>Writes a shader that has no error, with the precisions of the page. Every line ends as in C.</summary>
    private static string Write(GlslStage stage, string source, GlslExtensions extensions = GlslExtensions.None)
    {
        GlslTranslation translation = GlslFrontEnd.Translate(stage, source, extensions, Reading.ResourcesFor(isWebGL2: false, keepsPrecision: true));
        AssertEx.IsTrue(translation.DriverSource is not null, $"Expected no error in {Reading.Quote(source)}, but got {translation.InfoLog}");
        return translation.DriverSource!;
    }

    private static string WriteBody(string statements, string start = "", GlslExtensions extensions = GlslExtensions.None) =>
        Write(GlslStage.Fragment, start + Before + statements + After, extensions);

    /// <summary>The lines of the page's main function, without the spaces before them.</summary>
    private static string[] Body(string statements, string start = "", GlslExtensions extensions = GlslExtensions.None)
    {
        string[] lines = WriteBody(statements, start, extensions).Split('\n');
        int first = Array.IndexOf(lines, "void _main() {") + 1;
        return [.. lines[first..Array.IndexOf(lines, "}", first)].Select(line => line.Trim())];
    }

    private static void AssertStatements(string statements, string written) =>
        AssertEx.AreEqual(written, string.Join(' ', Body(statements)), $"{statements} became\n{string.Join('\n', Body(statements))}\nand not\n{written}");

    private static void AssertContains(string shader, string part) =>
        AssertEx.IsTrue(shader.Contains(part, StringComparison.Ordinal), $"Expected\n{part}\nin\n{shader}");
}
