using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Little recipes for fragment shaders that can be made as large as one likes, each in another way
/// (roadmap M4-11). They are what a page would try that wants to keep the application busy. If all uniforms
/// are zero, it does not take long to run them.
/// </summary>
internal static partial class LargeShaders
{
    private const string Head = "precision highp float; uniform float u; uniform int k; uniform vec4 w;\n";

    /// <summary>
    /// These ask a lot of the driver. At some size, the front end has to refuse them, and what it still
    /// accepts has to be bearable for the driver.
    /// </summary>
    public static IReadOnlyList<(string Name, Func<int, string> Make)> ForDriver { get; } =
    [
        // Drivers put functions in the place of their calls.
        ("functions that call the one before twice", n => Head + "float f0(float x) { return x * u + 0.5; }\n" + Many(n, i => $"float f{i + 1}(float x) {{ return f{i}(x) + f{i}(x * 0.5); }}\n") + $"void main() {{ gl_FragColor = vec4(f{n}(u)); }}"),
        ("functions that call all before", n => Head + "float f0(float x) { return x * u + 0.5; }\n" + Many(n, i => $"float f{i + 1}(float x) {{ return {Many(i + 1, j => $"f{j}(x) + ")}x; }}\n") + $"void main() {{ gl_FragColor = vec4(f{n}(u)); }}"),
        ("functions that are called once", n => Head + Many(n, i => $"float f{i}(float x) {{ return x * {i}.0 + u; }}\n") + "void main() { float a = u; " + Many(n, i => $"a = f{i}(a); ") + "gl_FragColor = vec4(a); }"),
        ("a short function that is called often", n => Head + "float f(float x) { return x + u; }\nvoid main() { float a = u; " + Many(n, _ => "a = f(a); ") + "gl_FragColor = vec4(a); }"),
        ("a function with two results", n => Head + "void f(inout vec4 x, out vec4 y) { y = x * u; x += y; }\nvoid main() { vec4 a = w, b; " + Many(n, _ => "f(a, b); ") + "gl_FragColor = a + b; }"),
        ("calls that depend on the one before", n => Head + "float g; float f(float x) { g += x; return g; }\nvoid main() { bool b = true; " + Many(n, i => $"b = b && f(u) > {i}.0; ") + "gl_FragColor = vec4(b); }"),
        ("an array of 4096 numbers as a parameter", n => Head + "float f(float x[4096]) { return x[1]; }\nvoid main() { float a[4096]; a[1] = u; float s = 0.0; " + Many(n, _ => "s += f(a); ") + "gl_FragColor = vec4(s); }"),
        ("an array of 256 numbers as a parameter", n => Head + "float f(float x[256]) { return x[1]; }\nvoid main() { float a[256]; a[1] = u; float s = 0.0; " + Many(n, _ => "s += f(a); ") + "gl_FragColor = vec4(s); }"),
        ("a structure as a parameter", n => Head + $"struct S {{ {Many(64, i => $"float a{i}; ")}}}; S f(S s) {{ s.a1 += u; return s; }}\nvoid main() {{ S s; s.a0 = u; " + Many(n, _ => "s = f(s); ") + "gl_FragColor = vec4(s.a0 + s.a1); }"),

        // They repeat short loops, and with nested ones the copies multiply.
        ("short loops", n => Shader("float a = u; " + Many(n, _ => "for (int i = 0; i < 9; i++) a = a * u + float(i); ") + "gl_FragColor = vec4(a);")),
        ("loops with expensive functions", n => Shader("float a = u; " + Many(n, _ => "for (int i = 0; i < 32; i++) { " + Many(8, _ => "a = sin(a) + u; ") + "} ") + "gl_FragColor = vec4(a);")),
        ("loops that look longer than they are", n => Shader("float a = u; " + Many(n, _ => "for (int i = 0; i < 32; i++) { " + Many(8, _ => "a = sin(a) + u; ") + Many(60, _ => "a = a * 1.0; ") + "} ") + "gl_FragColor = vec4(a);")),
        ("loops with a counter that chooses an element", n => Shader("float a = u; float list[32]; " + Many(n, _ => "for (int i = 0; i < 32; i++) { list[i] = a; " + Many(8, _ => "a = sin(a) + u; ") + "} ") + "gl_FragColor = vec4(a + list[3]);")),
        ("nested loops", n => Shader("float a = u; if (u > 1.0) " + Many(n, i => $"for (int i{i} = 0; i{i} < 4; i{i}++) {{ ") + "a = a * u + 0.5; " + new string('}', n) + " gl_FragColor = vec4(a);")),
        ("nested loops with an array", n => Shader("float a[4]; if (u > 1.0) " + Many(n, i => $"for (int i{i} = 0; i{i} < 4; i{i}++) {{ a[i{i}] += sin(u); ") + new string('}', n) + " gl_FragColor = vec4(a[0], a[1], a[2], a[3]);")),
        ("a loop with many ways out", n => Shader("float a = u; for (int i = 0; i < 30; i++) { " + Many(n, i => $"if (a > {i}.0) break; a += u; ") + "} gl_FragColor = vec4(a);")),
        ("a loop that chooses what to do", n => Shader("float a = u; for (int i = 0; i < 200; i++) { " + Many(n, i => $"if (i == {i}) a = a * {i}.0 + u; ") + "} gl_FragColor = vec4(a);")),

        // Large variables.
        ("one array", n => Shader($"float a[{n}]; float s = 0.0; for (int i = 0; i < {n}; i++) a[i] = u * float(i); for (int i = 0; i < {n}; i++) s += a[i]; gl_FragColor = vec4(s);")),
        ("four arrays", n => Shader("float s = 0.0; " + Many(4, k => $"float a{k}[{n}]; for (int i = 0; i < {n}; i++) a{k}[i] = u * float(i); for (int i = 0; i < {n}; i++) s += a{k}[i]; ") + "gl_FragColor = vec4(s);")),
        ("arrays of 64 numbers", n => Shader("float s = 0.0; " + Many(n, k => $"float a{k}[64]; for (int i = 0; i < 64; i++) a{k}[i] = u * float(i); for (int i = 0; i < 64; i++) s += a{k}[i]; ") + "gl_FragColor = vec4(s);")),
        ("arrays of 9 numbers", n => Shader("float s = u; " + Many(n, k => $"float a{k}[9]; a{k}[1] = s; s += a{k}[2]; ") + "gl_FragColor = vec4(s);")),
        ("arrays outside of functions", n => Head + Many(n, i => $"float a{i}[1000]; ") + "\nvoid main() { float s = 0.0; " + Many(n, i => $"a{i}[1] = u; s += a{i}[1]; ") + "gl_FragColor = vec4(s); }"),
        ("an index that is not constant", n => Head + "struct S { mat4 a[8]; vec4 b[8]; };\nvoid main() { S s[2]; for (int i = 0; i < 2; i++) { " + Many(n, _ => "s[i].a[2][i] = s[1].b[i]; s[i].b[i] += w; ") + "} gl_FragColor = s[0].b[1] + s[1].a[2][0]; }"),
        ("an index into uniforms that is not constant", n => Head + "uniform vec4 list[64];\nvoid main() { vec4 a = w; for (int i = 0; i < 60; i++) { " + Many(n, j => $"a += list[i + {j % 4}]; ") + "} gl_FragColor = a; }"),
        ("variables outside of functions", n => Head + Many(n, i => $"float a{i}; ") + "\nvoid main() { " + Many(n, i => $"a{i} = u * {i}.0; ") + "gl_FragColor = vec4(a0); }"),
        ("structures that are copied", n => Head + $"struct S {{ {Many(n, i => $"float a{i}; ")}}};\nvoid main() {{ S s; s.a0 = u; S t = s; " + Many(20, _ => "t = s; s = t; ") + "gl_FragColor = vec4(t.a0); }"),
        ("structures that are compared", n => Head + $"struct S {{ {Many(16, i => $"float a{i}; ")}}};\nvoid main() {{ S s, t; s.a0 = u; t.a1 = u; bool b = true; " + Many(n, _ => "b = b || s == t; ") + "gl_FragColor = vec4(b); }"),

        // Many of the same.
        ("sums", n => Shader("float a = u; " + Many(n, i => $"a = a * {i}.0 + u; ") + "gl_FragColor = vec4(a);")),
        ("sums of vectors", n => Shader("vec4 a = w; " + Many(n, i => $"a = a * vec4({i}.0, u, 2.0, u) + a.wzyx; ") + "gl_FragColor = a;")),
        ("components", n => Shader("vec4 a = w; " + Many(n, _ => "a.xy = a.zw; a.z = a.x; ") + "gl_FragColor = a;")),
        ("divisions of whole numbers", n => Shader("ivec4 a = ivec4(k); " + Many(n, i => $"a = a / ivec4(k, {i + 3}, k + 1, 2) + {i}; ") + "gl_FragColor = vec4(a);")),
        ("truth values", n => Shader("bool b = u > 1.0; " + Many(n, i => $"b = b && u > {i}.0 || !b; ") + "gl_FragColor = vec4(b);")),
        ("matrices", n => Shader("mat4 a = mat4(u); " + Many(n, _ => "a = a * a; ") + "gl_FragColor = a[0];")),
        ("little matrices", n => Shader("mat2 a = mat2(u); " + Many(n, _ => "a = a * a + mat2(u); ") + "gl_FragColor = vec4(a[0], a[1]);")),
        ("matrices and vectors", n => Shader("vec4 a = w; mat4 m = mat4(u, 1.0, 2.0, 3.0, 4.0, 5.0, 6.0, u, 8.0, 9.0, 1.0, 2.0, u, 4.0, 5.0, u); " + Many(n, _ => "a = m * a; ") + "gl_FragColor = a;")),
        ("conditions", n => Shader("float a = u; " + Many(n, i => $"if (a < {i}.0) a = a * 2.0 + u; else a = a * a; ") + "gl_FragColor = vec4(a);")),
        ("pixels thrown away", n => Shader("float a = u; " + Many(n, i => $"if (a > {i}.0) discard; a += u; ") + "gl_FragColor = vec4(a);")),
        ("a function with many ways out", n => Head + "float f(float a) { " + Many(n, i => $"if (a > {i}.0) return a + {i}.0; a += u; ") + "return a; }\nvoid main() { gl_FragColor = vec4(f(u) + f(u + 1.0)); }"),
        ("reads from a texture", n => Head + "uniform sampler2D s;\nvoid main() { vec4 a = w; " + Many(n, _ => "a += texture2D(s, a.xy); ") + "gl_FragColor = a; }"),
        ("reads from a cube", n => Head + "uniform samplerCube s;\nvoid main() { vec4 a = w; " + Many(n, _ => "a += textureCube(s, a.xyz); ") + "gl_FragColor = a; }"),
        ("a counter that chooses a sampler", n => Head + "uniform sampler2D s[16];\nvoid main() { for (int i = 0; i < 16; i++) { " + Many(n, _ => "gl_FragColor += texture2D(s[i], vec2(0.0)); ") + "} }"),
        .. new[]
        {
            "sin(@)", "cos(@)", "tan(@)", "asin(@)", "acos(@)", "atan(@)", "atan(@, w)", "pow(@, w)", "exp(@)", "log(@)", "exp2(@)", "log2(@)", "sqrt(@)", "inversesqrt(@)",
            "abs(@)", "sign(@)", "floor(@)", "ceil(@)", "fract(@)", "mod(@, w)", "min(@, w)", "max(@, w)", "clamp(@, u, 9.0)", "mix(@, w, u)", "step(@, w)", "smoothstep(@, w, @.wzyx)",
            "vec4(length(@))", "vec4(distance(@, w))", "vec4(dot(@, w))", "vec4(cross(@.xyz, w.xyz), u)", "normalize(@)", "faceforward(@, w, @.wzyx)", "reflect(@, w)", "refract(@, w, u)", "vec4(lessThan(@, w))",
        }.Select(call => ("the function " + call[..call.IndexOf('(', call.StartsWith("vec4(", StringComparison.Ordinal) ? 5 : 0)].Replace("vec4(", ""), new Func<int, string>(n =>
            Shader("vec4 a = vec4(u, 2.0 * u, u + 1.0, u * u); " + Many(n, _ => $"a = {call.Replace("@", "a")} + w; ") + "gl_FragColor = a;")))),
    ];

    /// <summary>
    /// These ask a lot of the front end. Each comes with a size at which it is as long as a shader can be, or
    /// at which it has been too much for some limit for long.
    /// </summary>
    public static IReadOnlyList<(string Name, int Size, Func<int, string> Make)> ForFrontEnd { get; } =
    [
        // Characters and words.
        ("one long line comment", 4_000_000, n => "//" + new string('a', n) + "\nvoid main() { }"),
        ("one long comment", 4_000_000, n => "/*" + new string('*', n) + "*/ void main() { }"),
        ("a comment without an end", 4_000_000, n => "/*" + new string('/', n)),
        ("spaces", 4_000_000, n => new string(' ', n) + "void main() { }"),
        ("empty lines", 4_000_000, n => new string('\n', n) + "void main() { }"),
        ("continued lines", 2_000_000, n => Many(n, _ => "\\\n") + "void main() { }"),
        ("one long name", 4_000_000, n => new string('a', n)),
        ("one long number", 4_000_000, n => new string('1', n)),
        ("one long fraction", 4_000_000, n => "." + new string('1', n)),
        ("characters that mean nothing", 4_000_000, n => new string('@', n)),
        ("names of 256 characters", 15_000, n => Shader(Many(n, i => "int " + i.ToString().PadLeft(256, 'a') + ";"))),

        // Directives.
        ("macros", 200_000, n => Many(n, i => $"#define A{i} {i}\n") + "void main() { }"),
        ("macros that are used", 100_000, n => Many(n, i => $"#define A{i} {i}\n") + Shader(Many(n, i => $"int a{i}=A{i};"))),
        ("one macro defined again and again", 200_000, n => Many(n, _ => "#define A 1\n") + "void main() { }"),
        ("a macro with a long body", 500_000, n => "#define A " + Many(n, _ => "a ") + "\nvoid main() { }"),
        ("a long body defined twice", 250_000, n => Many(2, _ => "#define A " + Many(n, _ => "a ") + "\n") + "void main() { }"),
        ("a long body used often", 1_000, n => "#define A " + Many(n, _ => "a ") + "\n" + Many(n, _ => "A ")),
        ("macros that double", 60, n => "#define A0 a\n" + Many(n, i => $"#define A{i + 1} A{i} A{i}\n") + $"A{n}"),
        ("macros that double and are nothing", 60, n => "#define A0\n" + Many(n, i => $"#define A{i + 1} A{i} A{i}\n") + $"A{n} void main() {{ }}"),
        ("arguments that double", 60, n => "#define F(x) x x\n" + Many(n, _ => "F(") + "a" + new string(')', n)),
        ("a macro with many arguments", 250, n => $"#define F({string.Join(",", Enumerable.Range(0, n).Select(i => "a" + i))}) {Many(n, i => $"a{i} ")}\n" + Many(200, _ => $"F({string.Join(",", Enumerable.Repeat("1", n))})\n")),
        ("conditions one after the other", 250_000, n => Many(n, _ => "#if 1\n#endif\n") + "void main() { }"),
        ("a condition with many branches", 400_000, n => "#if 0\n" + Many(n, _ => "#elif 0\n") + "#endif\nvoid main() { }"),
        ("conditions inside each other", 250, n => Many(n, _ => "#if 1\n") + "void main() { }\n" + Many(n, _ => "#endif\n")),
        ("one long condition", 500_000, n => "#if 0" + Many(n, _ => "||0") + "\n#endif\nvoid main() { }"),
        ("numbers for lines", 400_000, n => Many(n, _ => "#line 1\n") + "void main() { }"),
        ("pragmas", 400_000, n => Many(n, _ => "#pragma a\n") + "void main() { }"),
        ("one extension again and again", 120_000, n => Many(n, _ => "#extension GL_OES_standard_derivatives : warn\n") + "void main() { }"),
        ("extensions that do not exist", 120_000, n => Many(n, i => $"#extension GL_a{i} : warn\n") + "void main() { }"),

        // Declarations.
        ("variables", 170_000, n => Shader(Many(n, i => $"int a{i};"))),
        ("variables in one declaration", 260_000, n => Shader("int a" + Many(n, i => $",a{i}") + ";")),
        ("variables outside of functions", 170_000, n => Head + Many(n, i => $"float a{i};") + "void main() { }"),
        ("one name in many scopes", 120_000, n => Shader(Many(n, _ => "{int a;}"))),
        ("uniforms", 170_000, n => Head + Many(n, i => $"uniform float a{i};") + "void main() { }"),
        ("uniforms that are used", 60_000, n => Head + Many(n, i => $"uniform float a{i};") + "void main() { float x=0.;" + Many(n, i => $"x+=a{i};") + "gl_FragColor=vec4(x); }"),
        ("varyings", 60_000, n => Head + Many(n, i => $"varying float a{i};") + "void main() { float x=0.;" + Many(n, i => $"x+=a{i};") + "gl_FragColor=vec4(x); }"),
        ("one variable made invariant again and again", 100_000, n => "varying float a;" + Many(n, _ => "invariant a;") + "void main() { }"),
        ("precisions", 120_000, n => Many(n, _ => "precision highp float;") + "void main() { }"),
        ("functions", 85_000, n => Many(n, i => $"void f{i}(){{}}") + "void main() { }"),
        ("functions that are called", 45_000, n => Many(n, i => $"void f{i}(){{}}") + "void main() { " + Many(n, i => $"f{i}();") + "}"),
        ("one name for many functions", 10_000, n => Many(n, i => $"void f({string.Join(",", Enumerable.Range(0, 14).Select(bit => (i >> bit & 1) == 0 ? "int" : "bool"))}){{}}") + "void main() { " + Many(n, i => $"f({string.Join(",", Enumerable.Range(0, 14).Select(bit => (i >> bit & 1) == 0 ? "1" : "true"))});") + "}"),
        ("one function declared again and again", 85_000, n => Many(n, _ => "void f();") + "void f(){}void main() { }"),
        ("a chain of functions", 250, n => "void f0(){}" + Many(n, i => $"void f{i + 1}(){{f{i}();}}") + $"void main() {{ f{n}(); }}"),
        ("functions in a circle", 45_000, n => Many(n, i => $"void f{i}();") + Many(n, i => $"void f{i}(){{f{(i + 1) % n}();}}") + "void main() { f0(); }"),
        ("fields", 16_000, n => $"struct S {{ {Many(n, i => $"int a{i};")} }}; void main() {{ S s; }}"),
        ("fields that are used", 16_000, n => $"struct S {{ {Many(n, i => $"int a{i};")} }}; void main() {{ S s;{Many(n, i => $"s.a{i}=1;")} }}"),
        ("structures", 60_000, n => Many(n, i => $"struct S{i}{{int a;}};") + "void main() { }"),
        ("structures that double", 60, n => "struct S0 { int a; };" + Many(n, i => $"struct S{i + 1} {{ S{i} a; S{i} b; }};") + $"void main() {{ S{n} s; }}"),
        ("uniforms of structures that double", 60, n => "struct S0 { int a; };" + Many(n, i => $"struct S{i + 1} {{ S{i} a; S{i} b; }};") + $"uniform S{n} s; void main() {{ S0 a = s{Many(n, _ => ".a")}; gl_FragColor = vec4(a.a); }}"),
        ("large structures compared", 13, n => "struct S0 { int a; };" + Many(n, i => $"struct S{i + 1} {{ S{i} a; S{i} b; }};") + $"void main() {{ S{n} s,t; bool b={Many(200, _ => "s==t&&")}true; gl_FragColor=vec4(b); }}"),
        ("large constants compared", 400, n => Head + "struct S { mat4 a,b,c,d,e,f,g,h; }; const mat4 m=mat4(1.); const S s=S(m,m,m,m,m,m,m,m); void main() { " + Many(n, i => $"const bool b{i}=s==s;") + "}"),
        ("constant matrices", 25_000, n => Shader("const mat4 a=mat4(1.);" + Many(n, i => $"const mat4 a{i}=a*a;"))),

        // Statements and expressions.
        ("semicolons", 500_000, n => Shader(new string(';', n))),
        ("empty blocks", 260_000, n => Shader(Many(n, _ => "{}"))),
        ("assignments", 130_000, n => Shader("float a=0.;" + Many(n, _ => "a=a;"))),
        ("long sums", 500_000, n => Shader("float a=0.;" + Many(n / 400, _ => "a=" + Many(200, _ => "a+") + "a;"))),
        ("long sums of constants", 500_000, n => Shader(Many(n / 400, i => $"const float a{i}=" + Many(195, _ => "1.+") + "1.;"))),
        ("many arguments", 260_000, n => Shader("vec4 a=vec4(1." + Many(n, _ => ",1.") + ");")),
        ("parts of matrices", 60_000, n => Shader("mat4 m=mat4(1.);" + Many(n, _ => "m[0][1]=m[1][2];"))),
        ("loops", 40_000, n => Shader(Many(n, _ => "for(int i=0;i<9;i++){}"))),
        ("loops inside each other", 120, n => Shader(Many(n, i => $"for(int i{i}=0;i{i}<9;i{i}++){{") + new string('}', n))),
        ("parentheses inside each other", 1_000, n => Shader(Many(n, i => $"float a{i}={new string('(', 240)}1.{new string(')', 240)};"))),
        ("a million parentheses", 1_000_000, n => Shader("float a=" + new string('(', n))),
        ("a million blocks", 1_000_000, n => Shader(new string('{', n))),
        ("branches inside each other", 240, n => Shader("bool a=gl_FrontFacing;if(a){}" + Many(n, _ => "else if(a){}"))),
        ("components of components", 240, n => Shader("vec4 a;a=a" + Many(n, _ => ".xyzw") + ";")),
        ("choices inside each other", 240, n => Shader("bool a;float b=" + Many(n, _ => "a?1.:") + "1.;")),
        ("mistakes", 170_000, n => Shader(Many(n, _ => "b=1;"))),
        ("sampler arrays in one loop", 4_000, n => Head + Many(n, i => $"uniform sampler2D s{i}[32];") + "void main() { for(int i=0;i<32;i++){" + Many(n, i => $"gl_FragColor+=texture2D(s{i}[i],vec2(0.));") + "} }"),
    ];

    /// <summary>
    /// The largest size at which the front end still accepts a shader, or one that is a little smaller. The
    /// answer is at most a million.
    /// </summary>
    public static int LargestAccepted(Func<int, string> make, GlslLimits limits)
    {
        bool IsAccepted(int size) => !Check(make(size), limits).HasErrors;
        int low = 1, high = 2;
        while (high < 1_000_000 && IsAccepted(high))
            (low, high) = (high, high * 2);
        while (high - low > Math.Max(low / 50, 1))
        {
            int middle = (low + high) / 2;
            if (IsAccepted(middle))
                low = middle;
            else
                high = middle;
        }

        return low;
    }

    public static bool IsForWebGL2(string source) => source.StartsWith("#version 300 es", StringComparison.Ordinal);

    public static GlslDiagnostics Check(string source, GlslLimits? limits = null) =>
        Reading.Check(GlslStage.Fragment, source, GlslExtensions.None, limits, IsForWebGL2(source)).Diagnostics;

    private static string Shader(string statements) => Head + "void main() { " + statements + " }";

    private static string Many(int count, Func<int, string> part)
    {
        var text = new StringBuilder();
        for (int i = 0; i < count; i++)
            text.Append(part(i));
        return text.ToString();
    }
}
