using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Types, names, constants and the rules of WebGL (roadmap M4-4 and M4-5). Whether a shader is right is
/// compared with Chromium in <see cref="SnippetTests"/> and <see cref="TableTests"/>. The tests here are
/// about what an author gets to see, and about what the checker writes into the tree.
/// </summary>
internal static class CheckerTests
{
    /// <summary>A shader that has something of everything. The statements of a test go into its fourth line.</summary>
    private const string Before =
        "precision mediump float; uniform float u; uniform vec4 color; uniform sampler2D image; uniform bool on; uniform int count;\n"
        + "struct Light { vec3 position; float power; }; uniform Light light; struct Row { float cells[2]; }; varying vec2 place; const int two = 2; float total;\n"
        + "float half_of(float x) { return x * 0.5; } void swap(inout float a, inout float b) { } void main() { float f = 1.0; int i = 2; vec3 v = vec3(1.0); mat3 m = mat3(1.0); float list[4]; Row row;\n";

    private const string After = "\n}";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("checker: messages about types and values", MessagesAboutValues));
        tests.Add(("checker: messages about names", MessagesAboutNames));
        tests.Add(("checker: messages about declarations", MessagesAboutDeclarations));
        tests.Add(("checker: messages about functions", MessagesAboutFunctions));
        tests.Add(("checker: messages about what WebGL 1 forbids", MessagesAboutWebGL));
        tests.Add(("checker: messages about extensions", MessagesAboutExtensions));
        tests.Add(("checker: WebGL 2 where Chromium differs", WebGL2WhereChromiumDiffers));
        tests.Add(("checker: the two shaders that a driver let through are refused", ShadersOfTheProbeAreRefused));
        tests.Add(("checker: one mistake leads to one message", OneMistakeOneMessage));
        tests.Add(("checker: messages come in the order of the text", MessagesAreInOrder));
        tests.Add(("checker: what stands before a syntax error is checked too", UnfinishedShadersAreChecked));
        tests.Add(("checker: the tree says the type of every expression", ExpressionsHaveTypes));
        tests.Add(("checker: the tree says the value of every constant expression", ConstantsHaveValues));
        tests.Add(("checker: a name means what the innermost scope says", ScopesHideNames));
        tests.Add(("checker: the driver decides about gl_MaxVertexAttribs and its relatives", ResourcesAreConstants));
        tests.Add(("limits: large variables and constants end in a message", LargeValuesAreRefused));
        tests.Add(("limits: long chains of calls and circles end in a message", CallsAreLimited));
        tests.Add(("limits: many names and scopes are fine", ManyNamesAreFine));
    }

    private static void MessagesAboutValues()
    {
        foreach ((string statement, string message) in new[]
        {
            ("f = 1;", "'=' : needs a value of type 'float' and got 'int'"),
            ("i = 1.0;", "'=' : needs a value of type 'int' and got 'float'"),
            ("v = vec2(1.0);", "'=' : needs a value of type 'vec3' and got 'vec2'"),
            ("float g = 2;", "'g' : needs a value of type 'float' and got 'int'"),
            ("f + 1;", "'+' : cannot be applied to 'float' and 'int'"),
            ("v * mat2(1.0);", "'*' : cannot be applied to 'vec3' and 'mat2'"),
            ("v < v;", "'<' : cannot be applied to 'vec3' and 'vec3'"),
            ("on && i;", "'&&' : cannot be applied to 'bool' and 'int'"),
            ("f *= v;", "'*=' : cannot be applied to 'float' and 'vec3'"),
            ("list == list;", "'==' : cannot be applied to 'float[4]' and 'float[4]'"),
            ("image + image;", "'+' : cannot be applied to 'sampler2D' and 'sampler2D'"),
            ("!f;", "'!' : cannot be applied to 'float'"),
            ("-on;", "'-' : cannot be applied to 'bool'"),
            ("on++;", "'++' : cannot be applied to 'bool'"),
            ("if (i) { }", "'' : a condition has to be of type 'bool' and not 'int'"),
            ("f = on ? 1.0 : 2;", "'?:' : both values have to be of the same type, and not 'float' and 'int'"),
            ("on ? light : light;", "'?:' : cannot choose between values of type 'Light'"),
            ("v.w;", "'w' : 'vec3' has only 3 components"),
            ("v.xg;", "'xg' : are no components; there are xyzw, rgba and stpq, up to four at a time and not mixed"),
            ("f.x;", "'x' : only structures and vectors have fields, and not 'float'"),
            ("light.color;", "'color' : structure 'Light' has no field of this name"),
            ("v[3];", "'[]' : index 3 is outside of 'vec3'"),
            ("list[-1];", "'[]' : index -1 is outside of 'float[4]'"),
            ("m[1][3];", "'[]' : index 3 is outside of 'vec3'"),
            ("list[1.0];", "'[]' : an index has to be of type 'int' and not 'float'"),
            ("f[0];", "'[]' : only arrays, matrices and vectors have elements, and not 'float'"),
            ("vec3(1.0, 2.0);", "'vec3' : needs 3 numbers and got only 2"),
            ("vec3(v, 1.0);", "'vec3' : has more values than it can take"),
            ("vec3();", "'vec3' : needs at least one value"),
            ("vec3(image);", "'vec3' : cannot be made from 'sampler2D'"),
            ("mat3(mat2(1.0), 1.0);", "'mat3' : a matrix can only be made from another one if there is nothing else"),
            ("Light(v);", "'Light' : needs 2 values, one for each field, and got 1"),
            ("Light(v, 1);", "'Light' : field 'power' needs a value of type 'float' and got 'int'"),
            ("1.0 = f;", "'=' : can only write to a variable or a part of one"),
            ("u = 1.0;", "'=' : cannot write to 'u', because it is a uniform"),
            ("two = 3;", "'=' : cannot write to 'two', because it is constant"),
            ("place.x = 1.0;", "'=' : cannot write to 'place', because a fragment shader can only read a varying"),
            ("gl_FragCoord.x += 1.0;", "'+=' : cannot write to 'gl_FragCoord', because a shader can only read it"),
            ("v.xx = vec2(1.0);", "'=' : cannot write to 'xx', where a component comes twice"),
            ("row = row;", "'=' : arrays and samplers, and structures that contain them, cannot be assigned"),
            ("return 1.0;", "'return' : a function of type 'void' cannot return a value"),
        })
        {
            Refuse(statement, message);
        }
    }

    private static void MessagesAboutNames()
    {
        foreach ((string statement, string message) in new[]
        {
            ("f = g;", "'g' : name is not declared"),
            ("float f;", "'f' : name is already used in this scope"),
            ("Lamp lamp;", "'Lamp' : type is not declared"),
            ("f lamp;", "'f' : is not a type here"),
            ("f = Light;", "'Light' : is a type and not a value"),
            ("f = half_of;", "'half_of' : is a function and not a value"),
            ("f(1.0);", "'f' : is a variable and cannot be called"),
            ("float gl_f;", "'gl_f' : names that start with gl_, webgl_ or _webgl_ are reserved"),
            ("float _webgl_f;", "'_webgl_f' : names that start with gl_, webgl_ or _webgl_ are reserved"),
            ("{ float g; } g = 1.0;", "'g' : name is not declared"),
            ("if (on) float g; g = 1.0;", "'g' : name is not declared"),
            ("for (int j = 0; j < 2; j++) { } j;", "'j' : name is not declared"),
            ("for (int j = 0; j < 2; j++) { int j; }", "'j' : name is already used in this scope"),
            ("float g = g;", "'g' : name is not declared"),
            ("gl_Position;", "'gl_Position' : name is not declared"),
        })
        {
            Refuse(statement, message);
        }

        Accept("{ float f; } float sin = sin(1.0); { int f = 1; f++; } float part = half_of(f);");
        Accept("float a__b = 1.0; a__b += 1.0;");
    }

    private static void MessagesAboutDeclarations()
    {
        foreach ((string declaration, string message) in new[]
        {
            ("const float c;", "'c' : a constant needs a value"),
            ("const float c = u;", "'c' : the value of a constant has to be constant itself"),
            ("const float c[2];", "'c' : an array cannot be constant, because nothing can give it a value in this version of the language"),
            ("uniform float c = 1.0;", "'c' : attributes, uniforms and varyings get their values from outside the shader"),
            ("float c = gl_FragCoord.x;", "'c' : outside of functions, an initial value can only be made of constants, uniforms and other variables declared there"),
            ("float c = f(1.0);", "'c' : outside of functions, an initial value can only be made of constants, uniforms and other variables declared there"),
            ("float c[0];", "'' : size of an array has to be greater than zero"),
            ("float c[2.0];", "'' : size of an array has to be a constant of type 'int'"),
            ("int n = 2; float c[n];", "'' : size of an array has to be a constant of type 'int'"),
            ("varying int c;", "'int' : attributes and varyings can only be made of floating point numbers"),
            ("attribute float c;", "'attribute' : only a vertex shader has attributes"),
            ("sampler2D c;", "'sampler2D' : samplers can only be uniforms or parameters of a function"),
            ("void c;", "'void' : a variable cannot have this type"),
            ("struct S { void c; };", "'c' : a field cannot be of type 'void'"),
            ("struct S { float c, c; };", "'c' : structure has a field of this name already"),
            ("struct A { float a; }; struct B { A a; }; struct C { B a; }; struct D { C a; }; struct E { D a; };", "'a' : structures cannot be nested more than 4 levels deep"),
            ("mediump bool c;", "'bool' : only numbers and samplers have a precision"),
            ("precision mediump vec2;", "'vec2' : only float, int and the types of samplers have a default precision"),
            ("float c; invariant c;", "'c' : only a varying can be invariant"),
        })
        {
            RefuseShader(Reading.Start + "uniform float u; float f(float a) { return a; } " + declaration + Reading.Main, 2, message);
        }

        // Every declaration would need a precision. One message is enough to say so.
        GlslDiagnostics diagnostics = Reading.Check(GlslStage.Fragment, "uniform vec2 a; uniform float b; float c;" + Reading.Main).Diagnostics;
        AssertEx.AreEqual(1, diagnostics.Items.Count);
        AssertEx.AreEqual("needs a precision, because a fragment shader has no default for it; one line \"precision mediump float;\" at the top is enough", diagnostics.Items[0].Message);

        // WebGL allows this, but not everybody does.
        diagnostics = Reading.Check(GlslStage.Fragment, Reading.Start + "uniform float u; float a = u;" + Reading.Main).Diagnostics;
        AssertEx.AreEqual("WARNING: 0:2: 'a' : GLSL ES only allows constant initial values here; WebGL accepts this one\n", diagnostics.ToLog());
    }

    private static void MessagesAboutFunctions()
    {
        foreach ((string declaration, string message) in new[]
        {
            ("void g() { f(1); }", "'f' : there is no function f(int)"),
            ("void g() { mix(1.0, vec2(1.0), 0.5); }", "'mix' : there is no function mix(float, vec2, float)"),
            ("void g() { o(1.0); }", "'o' : can only write to a variable or a part of one"),
            ("uniform float u; void g() { o(u); }", "'o' : cannot write to 'u', because it is a uniform"),
            ("float g() { }", "'g' : function does not return a value"),
            ("float g() { return; }", "'return' : function has to return a value of type 'float'"),
            ("float g() { return 1; }", "'return' : needs a value of type 'float' and got 'int'"),
            ("void f(float a) { }", "'f' : function was declared to return 'float' before"),
            ("float f(float a) { return a; }", "'f' : function has a body already"),
            ("void g(); void g();", "'g' : function has been declared already"),
            ("void o(float a);", "'a' : parameter was declared with other qualifiers before"),
            ("float sin(float a) { return a; }", "'sin' : a function of the language cannot be defined again"),
            ("void g(void a) { }", "'a' : a parameter cannot be of type 'void'"),
            ("void g(out sampler2D a) { }", "'a' : a sampler cannot come out of a function"),
            ("sampler2D g();", "'sampler2D' : a function can return neither arrays nor samplers, nor structures that contain them"),
            ("void g(); void h() { g(); }", "'g' : function has been declared, but it has no body"),
            ("void g() { g(); }", "'g' : function calls itself, directly or through others"),
            ("void h(); void g() { h(); } void h() { g(); }", "'h' : function calls itself, directly or through others"),
            ("int main(int a) { return a; }", "'main' : has to be of the form void main()"),
            ("float f;", "'f' : name is already used in this scope"),
        })
        {
            RefuseShader(Reading.Start + "float f(float a) { return a; } void o(out float a) { a = 1.0; } " + declaration + Reading.Main, 2, message);
        }

        RefuseShader(Reading.Start + "void f() { }\n", 3, "'main' : shader has no function void main()");
        AcceptGlobal("float sin(int a) { return sin(float(a)); } float g() { return sin(1) + sin(1.0); }");
        AcceptGlobal("void g(float a); void g(int a) { } void g(float a) { g(1); }");
    }

    private static void MessagesAboutWebGL()
    {
        const string form = "WebGL 1 only has loops of the form for (int i = 0; i < 9; i++), with constant numbers";
        foreach ((string statement, string message) in new[]
        {
            ("while (on) { }", "'while' : " + form),
            ("do { } while (on);", "'do' : " + form),
            ("for (i = 0; i < 9; i++) { }", "'for' : has to start with the declaration of one counter; " + form),
            ("for (int j = i; j < 9; j++) { }", "'j' : the counter of a loop has to start with a constant; " + form),
            ("for (int j = 0; j < count; j++) { }", "'for' : condition has to compare 'j' with a constant; " + form),
            ("for (int j = 0; ; j++) { }", "'for' : has no condition; " + form),
            ("for (int j = 0; j < 9; j *= 2) { }", "'for' : has to count 'j' up or down by a constant; " + form),
            ("for (int j = 0; j < 9;) { }", "'for' : does not count; " + form),
            ("for (int j = 0; j < 9; j++) { j = 1; }", "'=' : cannot write to 'j', because it counts the loop that is running"),
            ("for (float j = 0.0; j < 9.0; j++) { swap(f, j); }", "'swap' : cannot write to 'j', because it counts the loop that is running"),
            ("list[i] = 1.0;", "'[]' : WebGL 1 only allows an index made of constants and counters of loops here"),
            ("color[count];", "'[]' : WebGL 1 only allows an index made of constants and counters of loops here"),
            ("break;", "'break' : is only possible inside a loop"),
            ("gl_FragColor = color; gl_FragData[0] = color;", "'gl_FragData' : cannot be used together with 'gl_FragColor'"),
        })
        {
            Refuse(statement, message);
        }

        Accept("for (int j = 0; j < two * 2; j += two) { list[j + 1] = float(j); if (j == 2) break; }");
        Accept("for (float j = 1.0; j >= 0.0; j -= 0.25) f += list[int(j)];");

        // A vertex shader can index its uniforms in any way, even those inside a structure, and cannot discard.
        const string vertex = "uniform int i; uniform mat4 bones[8]; struct S { vec4 a[4]; }; uniform S s; attribute vec4 at; void main() { gl_Position = bones[i] * s.a[i]; ";
        AssertEx.IsFalse(Reading.Check(GlslStage.Vertex, vertex + "}").Diagnostics.HasErrors);
        AssertEx.AreEqual("discard", Reading.FirstError(Reading.Check(GlslStage.Vertex, vertex + "discard; }").Diagnostics)!.Value.Subject);
        AssertEx.AreEqual("[]", Reading.FirstError(Reading.Check(GlslStage.Vertex, vertex + "at[i]; }").Diagnostics)!.Value.Subject);
    }

    private static void MessagesAboutExtensions()
    {
        const string use = "precision mediump float; uniform float u; void main() { gl_FragColor = vec4(dFdx(u)); }";
        const string enable = "#extension GL_OES_standard_derivatives : enable\n";
        RefuseShader(use, 1, "'dFdx' : there is no function dFdx(float)");
        RefuseShader(use, 1, "'GL_OES_standard_derivatives' : extension is not enabled; put \"#extension GL_OES_standard_derivatives : enable\" at the top", GlslExtensions.StandardDerivatives);
        AcceptShader(enable + use, GlslExtensions.StandardDerivatives);

        // The directive counts for the whole shader, wherever it stands (WebGL 1.0, 6.35).
        AcceptShader(use + "\n" + enable, GlslExtensions.StandardDerivatives);

        const string depth = "void main() { gl_FragDepthEXT = 0.5; }";
        RefuseShader(depth, 1, "'gl_FragDepthEXT' : name is not declared");
        RefuseShader(depth, 1, "'GL_EXT_frag_depth' : extension is not enabled", GlslExtensions.FragmentDepth);
        AcceptShader("#extension GL_EXT_frag_depth : enable\n" + depth, GlslExtensions.FragmentDepth);

        const string buffers = "void main() { gl_FragData[0] = vec4(1.0); gl_FragData[gl_MaxDrawBuffers - 1] = vec4(1.0); }";
        AcceptShader(buffers);
        RefuseShader(buffers, 1, "'GL_EXT_draw_buffers' : extension is not enabled", GlslExtensions.DrawBuffers);
        AcceptShader("#extension GL_EXT_draw_buffers : require\n" + buffers, GlslExtensions.DrawBuffers);

        // WebGL 2 has no such extension. A shader in the old language has one output there, and only a constant 0 can name it (6.13).
        foreach ((string index, string message) in new[]
        {
            ("0", ""), ("2 - 2", ""), ("1", "index 1 is outside of 'vec4[1]'"), ("gl_MaxDrawBuffers - 1", "index 7 is outside of 'vec4[1]'"), ("i", "WebGL 2 only allows a constant 0 here"),
        })
        {
            string source = $"void main() {{ for (int i = 0; i < 1; i++) gl_FragData[{index}] = vec4(1.0); }}";
            GlslDiagnostic? error = Reading.FirstError(Reading.Check(GlslStage.Fragment, source, GlslExtensions.None, isWebGL2: true).Diagnostics);
            AssertEx.AreEqual(message, error?.Message ?? "", $"{Reading.Quote(source)} gave {error}");
            if (index != "gl_MaxDrawBuffers - 1" && index != "1")
                AcceptShader(source);
        }

        // This one exists in both versions of the language, but only in vertex shaders, and nobody can change it.
        foreach ((string action, string statement, GlslExtensions enabled, string subject) in new[]
        {
            ("require", "gl_Position = vec4(gl_DrawID);", GlslExtensions.MultiDraw, ""), ("warn", "int i = gl_DrawID;", GlslExtensions.MultiDraw, ""),
            ("disable", "gl_Position = vec4(gl_DrawID);", GlslExtensions.MultiDraw, "GL_ANGLE_multi_draw"), ("warn", "gl_Position = vec4(gl_DrawID);", GlslExtensions.None, "gl_DrawID"),
            ("require", "gl_DrawID = 1;", GlslExtensions.MultiDraw, "="), ("require", "float f = gl_DrawID;", GlslExtensions.MultiDraw, "f"),
        })
        {
            foreach (string version in new[] { "", "#version 300 es\n" })
            {
                string source = $"{version}#extension GL_ANGLE_multi_draw : {action}\nvoid main() {{ {statement} }}";
                GlslDiagnostic? error = Reading.FirstError(Reading.Check(GlslStage.Vertex, source, enabled, isWebGL2: version.Length > 0).Diagnostics);
                AssertEx.AreEqual(subject, error?.Subject ?? "", $"{Reading.Quote(source)} gave {error}");
            }
        }

        RefuseShader("#extension GL_ANGLE_multi_draw : require\nvoid main() { gl_FragColor = vec4(gl_DrawID); }", 2, "'gl_DrawID' : name is not declared", GlslExtensions.MultiDraw);
    }

    /// <summary>docs/webgl/architecture.md lists what Mesa did with shaders that WebGL has to refuse.</summary>
    private static void ShadersOfTheProbeAreRefused()
    {
        RefuseShader("precision mediump float; uniform float u;\nvoid main() { float a = u; while (a > 0.0) a -= 0.1; gl_FragColor = vec4(a); }", 2, "'while' : WebGL 1 only has loops of the form");
        RefuseShader("precision mediump float;\nuniform vec4 webgl_color; void main() { gl_FragColor = webgl_color; }", 2, "'webgl_color' : names that start with gl_, webgl_ or _webgl_ are reserved");
    }

    private static void OneMistakeOneMessage()
    {
        foreach (string statement in new[]
        {
            "float g = undeclared; g += f; half_of(g); vec2(g, g);",
            "Lamp lamp; lamp.power = 1.0; f = lamp.power * 2.0; half_of(lamp.power); Light(v, lamp.power);",
            "const float c = u; float a[int(c)]; a[7]; a[0] = c;",
            "float a[0]; a[3] = 1.0; a == a;",
            "f = v.w * 2.0;",
            "undeclared = 1.0;",
            "f = (i + 1.0) * 2.0 + f;",
            "for (Lamp j = 1.0; j < 2.0; j++) { j; }",
            "f = half_of(half_of(1));",
            "sampler2D s; texture2D(s, place);",
        })
        {
            GlslDiagnostics diagnostics = Reading.Check(GlslStage.Fragment, Before + statement + After).Diagnostics;
            AssertEx.IsTrue(diagnostics.Items.Count(item => item.Severity == GlslSeverity.Error) == 1, $"Expected one message for {statement}, but got\n{diagnostics.ToLog()}");
        }
    }

    private static void MessagesAreInOrder()
    {
        const string source = "precision mediump float;\nfloat a = 1;\n#define A 1\n#define A 2\nvoid f() { a = true; }\nvoid main() { a % 2.0; a = 2;\nb = 1.0; }\n+";
        GlslDiagnostics diagnostics = Reading.Check(GlslStage.Fragment, source).Diagnostics;
        AssertEx.AreEqual("2 4 5 6 6 7 8", string.Join(' ', diagnostics.Items.Select(item => item.Position.Line)));

        // The numbers can be anything after #line. The order still follows the text.
        diagnostics = Reading.Check(GlslStage.Fragment, "precision mediump float;\n#line 90\nfloat a = 1;\n#line 5\nfloat b = 1; +").Diagnostics;
        AssertEx.AreEqual("90 5 5", string.Join(' ', diagnostics.Items.Select(item => item.Position.Line)));
    }

    private static void UnfinishedShadersAreChecked()
    {
        // The syntax error is in line 5. A shader that breaks off has no main function and no return, but that is not news.
        const string source = "precision mediump float;\nfloat f() {\nfloat a = 1;\nif (a > 0.0) { a = true;\na = = 2.0; } a = 3; }";
        GlslDiagnostics diagnostics = Reading.Check(GlslStage.Fragment, source).Diagnostics;
        AssertEx.AreEqual("3 4 5", string.Join(' ', diagnostics.Items.Select(item => item.Position.Line)));
        AssertEx.AreEqual("syntax error", diagnostics.Items[^1].Message);
    }

    private static void ExpressionsHaveTypes()
    {
        foreach ((string expression, string type) in new[]
        {
            ("1", "int"), ("1.0", "float"), ("true", "bool"), ("v", "vec3"), ("m[0]", "vec3"), ("m[0][1]", "float"), ("list", "float[4]"), ("list[1]", "float"),
            ("light", "Light"), ("light.position.zy", "vec2"), ("row.cells", "float[2]"), ("v * m", "vec3"), ("m * 2.0", "mat3"), ("v == v", "bool"), ("f += 1.0", "float"),
            ("i++", "int"), ("!on", "bool"), ("on ? v : v", "vec3"), ("(1, v.xy)", "vec2"), ("half_of(1.0)", "float"), ("swap(f, f)", "void"), ("texture2D(image, place)", "vec4"),
            ("lessThan(v, v)", "bvec3"), ("ivec2(v)", "ivec2"), ("Light(v, 1.0)", "Light"), ("gl_DepthRange", "gl_DepthRangeParameters"), ("gl_FragData", "vec4[1]"),
        })
        {
            AssertEx.AreEqual(type, Last(expression).Type.ToString(), $"{expression} has type {Last(expression).Type} and not {type}.");
        }
    }

    private static void ConstantsHaveValues()
    {
        foreach ((string expression, int value) in new[]
        {
            ("two + 1", 3), ("two * two - 7 / 2", 1), ("int(3.9) + int(true)", 4), ("ivec3(1, 2, 3).zyx[0]", 3), ("two > 1 ? 5 : 6", 5), ("int(max(vec2(1.0, 8.0), 3.0).y)", 8),
            ("int(mat2(1.0, 2.0, 3.0, 4.0)[1][0])", 3), ("(1, two)", 2), ("int(Light(vec3(1.0, 2.0, 7.0), 9.0).position.z)", 7), ("int(Light(vec3(1.0), 9.0) == Light(vec3(1.0), 9.0))", 1),
        })
        {
            AssertEx.AreEqual(value, Last(expression).Value?.Int(0), $"{expression} comes to {Last(expression).Value?.Int(0)} and not {value}.");
        }

        foreach (string expression in new[] { "i", "u", "two + i", "on ? 1 : 1", "(i, 1)", "true || on", "ivec2(1, i).x", "half_of(1.0)", "texture2D(image, vec2(0.0))", "i = 1", "gl_FragCoord.x" })
            AssertEx.IsTrue(Last(expression).Value is null, $"{expression} is not constant.");
    }

    private static void ScopesHideNames()
    {
        AssertEx.AreEqual("bool", Last("f; bool total = true; total").Type.ToString());
        AssertEx.AreEqual("float", Last("{ bool total = true; } total").Type.ToString());
        AssertEx.AreEqual("int", Last("struct Light { int a; }; Light(1).a").Type.ToString());
        AssertEx.AreEqual("vec3", Last("{ struct Light { int a; }; } light.position").Type.ToString());
        AssertEx.AreEqual("int", Last("{ { int i = 1; { float i = 1.0; } } } i").Type.ToString());
    }

    /// <summary>
    /// The recorded shaders leave these out. A directive can stand anywhere in a shader in the old language, also in WebGL 2
    /// (6.24), and structures can be chosen from as long as they hold no arrays (6.26). Chromium refuses both.
    /// </summary>
    private static void WebGL2WhereChromiumDiffers()
    {
        const string head = "#version 300 es\nprecision mediump float; out vec4 o; struct S { float a; }; struct T { float a[2]; }; void f() { } ";
        foreach ((string source, string subject) in new[]
        {
            ("precision mediump float;\n#extension GL_ANGLE_multi_draw : enable\nvoid main() { }", ""),
            ("#version 300 es\nprecision mediump float;\n#extension GL_ANGLE_multi_draw : enable\nvoid main() { }", "GL_ANGLE_multi_draw"),
            (head + "void main() { S x, y; S z = o.x > 0.0 ? x : y; o = vec4(z.a); }", ""),
            (head + "void main() { T x, y; T z = o.x > 0.0 ? x : y; o = vec4(z.a[0]); }", "?:"),
            (head + "void main() { float x[2], y[2]; float z[2] = o.x > 0.0 ? x : y; }", "?:"),
            (head + "void main() { o.x > 0.0 ? f() : f(); }", "?:"),
        })
        {
            GlslDiagnostic? error = Reading.FirstError(Reading.Check(GlslStage.Fragment, source, GlslExtensions.MultiDraw, isWebGL2: true).Diagnostics);
            AssertEx.AreEqual(subject, error?.Subject ?? "", $"{Reading.Quote(source)} gave {error}");
        }
    }

    private static void ResourcesAreConstants()
    {
        var resources = new GlslResources { VertexAttribs = 11, DrawBuffers = 4 };
        AssertEx.AreEqual(11, ValueWith("gl_MaxVertexAttribs", GlslExtensions.None));
        AssertEx.AreEqual(1, ValueWith("gl_MaxDrawBuffers", GlslExtensions.None));
        AssertEx.AreEqual(4, ValueWith("gl_MaxDrawBuffers", GlslExtensions.DrawBuffers));

        // In WebGL 2, this is what the context can do, although the shader in the old language cannot.
        resources = resources with { IsWebGL2 = true };
        AssertEx.AreEqual(4, ValueWith("gl_MaxDrawBuffers", GlslExtensions.None));

        int? ValueWith(string name, GlslExtensions extensions)
        {
            GlslShaderSyntax shader = GlslReader.Check(GlslStage.Fragment, $"void main() {{ {name}; }}", extensions, resources, GlslLimits.Default, new GlslDiagnostics(GlslLimits.Default)).Syntax;
            return ((GlslExpressionStatement)((GlslFunctionDeclaration)shader.Declarations[0]).Body!.Statements[0]).Expression!.Value?.Int(0);
        }
    }

    private static void LargeValuesAreRefused()
    {
        AcceptGlobal("float a[4096]; varying vec4 b[1024]; uniform vec4 c[100000];");
        RefuseShader(Reading.Start + "float a[4097];" + Reading.Main, 2, "'a' : is too large for a variable");
        RefuseShader(Reading.Start + "void f(mat4 a[257]) { }" + Reading.Main, 2, "'a' : is too large for a parameter");
        RefuseShader(Reading.Start + "struct A { mat4 a[2147483647]; }; struct B { A a[2147483647]; }; struct C { B a[2147483647]; }; uniform C c;" + Reading.Main, 2, "'c' : is too large for a variable");
        RefuseShader(Reading.Start + Repeat(300, i => $"vec4 a{i}[1000];") + Reading.Main, 2, "'a4' : the variables of this shader are too large together");
        RefuseShader(Reading.Start + $"void f({string.Join(", ", Enumerable.Range(0, 256).Select(i => $"int a{i}"))}) {{ }}" + Reading.Main, 2, "'f' : function has more than 255 parameters");

        // A structure of 250 matrices is still allowed, but not to compare or copy it a hundred thousand times.
        string constant = $"struct A {{ {Repeat(250, i => $"mat4 a{i};")} }}; const mat4 m = mat4(1.0); const A a = A({string.Join(", ", Enumerable.Repeat("m", 250))});\n";
        AcceptShader(Reading.Start + constant + "void main() { a == a; }");
        RefuseShader(Reading.Start + constant + $"void main() {{ {Repeat(50_000, _ => "a == a;")} }}", 3, "constants of this shader are too large");
        RefuseShader(Reading.Start + constant + $"struct B {{ {Repeat(8000, i => $"A a{i};")} }}; const B b = B({string.Join(", ", Enumerable.Repeat("a", 8000))});" + Reading.Main, 3, "constants of this shader are too large");
    }

    private static void CallsAreLimited()
    {
        string Chain(int length) => "void f0() { } " + Repeat(length - 1, i => $"void f{i + 1}() {{ f{i}(); }} ") + $"void main() {{ f{length - 1}(); }}";
        AcceptShader(Chain(255));
        RefuseShader(Chain(256), 1, "calls are nested more than 256 levels deep");
        RefuseShader(Chain(20_000), 1, "calls are nested more than 256 levels deep");

        string circle = Repeat(200, i => $"void f{i}(); ") + Repeat(200, i => $"void f{i}() {{ f{(i + 1) % 200}(); }} ") + "void main() { }";
        RefuseShader(circle, 1, "function calls itself, directly or through others");
    }

    private static void ManyNamesAreFine()
    {
        AcceptShader("void main() { float f; " + Repeat(200, i => $"{{ float a{i}; ") + Repeat(50_000, _ => "f = f + f;") + Repeat(200, _ => "}") + " }", stage: GlslStage.Vertex);
        AcceptShader(Repeat(10_000, i => $"struct S{i} {{ float a; }}; void f(S{i} s) {{ }} ") + "void main() { }", stage: GlslStage.Vertex);
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private static GlslShaderSyntax AcceptShader(string source, GlslExtensions extensions = GlslExtensions.None, GlslStage stage = GlslStage.Fragment) =>
        Reading.Accept(source, extensions, stage: stage);

    private static void RefuseShader(string source, int line, string message, GlslExtensions extensions = GlslExtensions.None) =>
        Reading.Refuse(source, line, message, extensions, stage: GlslStage.Fragment);

    private static void Refuse(string statement, string message) => RefuseShader(Before + statement + After, 4, message);

    private static void Accept(string statement) => AcceptShader(Before + statement + After);

    private static void AcceptGlobal(string declarations) => AcceptShader(Reading.Start + declarations + Reading.Main);

    /// <summary>The expression at the end of some statements, after the checker has seen it.</summary>
    private static GlslExpression Last(string statements)
    {
        GlslShaderSyntax shader = AcceptShader(Before + statements + ";" + After);
        return ((GlslExpressionStatement)((GlslFunctionDeclaration)shader.Declarations[^1]).Body!.Statements[^1]).Expression!;
    }

    private static string Repeat(int count, Func<int, string> part)
    {
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
            text.Append(part(i));
        return text.ToString();
    }
}
