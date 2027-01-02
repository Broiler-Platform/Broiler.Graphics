using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Gives what the front end writes to a real driver (roadmap M4-7), with both kinds of context that the
/// WebGL layer is going to use. Without a driver, these tests say so and do nothing.
/// </summary>
internal static partial class DriverTests
{
    private const string Green = "0,255,0,255";

    /// <summary>A vertex shader that puts one point into the middle.</summary>
    private const string Point = "void main() { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0; }";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach ((string context, bool isDesktop) in new[] { ("OpenGL ES 3", false), ("desktop OpenGL", true) })
        {
            void Add(string what, Action<OpenGlDriver> body) => tests.Add(($"driver: {context} {what}", () => WithDriver(isDesktop, body)));
            Add("compiles every recorded shader that the front end accepts", EverythingCompiles);
            Add("links every recorded program that the front end accepts", EverythingLinks);
            Add("compiles damaged shaders that are still valid", it => DamagedShadersCompile(it, isWebGL2: false));
            Add("compiles damaged shaders of WebGL 2 that are still valid", it => DamagedShadersCompile(it, isWebGL2: true));
            Add("draws what the page wants", DrawingsAreRight);
            Add("draws what the page wants in GLSL ES 3.00", DrawingsOfEs300AreRight);
            Add("gives uniforms the values that are in their blocks", BlocksAreRight);
            Add("survives numbers that would end the process", DangerousNumbersAreHarmless);
            Add("survives such numbers in the functions of GLSL ES 3.00", DangerousNumbersOfEs300AreHarmless);
            if (!isDesktop)
                Add("is soon done with the largest shaders of every kind", LargestShadersAreBearable);
            Add("puts colours into the right buffers", ColorsAreRight);
            Add("puts the outputs of GLSL ES 3.00 into the right buffers", OutputsAreRight);
        }
    }

    /// <summary>
    /// Runs a test if there is a driver. Where <c>BROILER_REQUIRE_OPENGL</c> is set, as it is in CI, its
    /// absence is a failure, because nobody would notice otherwise.
    /// </summary>
    private static void WithDriver(bool isDesktop, Action<OpenGlDriver> body)
    {
        OpenGlDriver driver;
        try
        {
            driver = OpenGlDriver.Open(isDesktop);
        }
        catch (InvalidOperationException exception) when (Environment.GetEnvironmentVariable("BROILER_REQUIRE_OPENGL") != "1")
        {
            Console.WriteLine($"     (not tested, because {exception.Message})");
            return;
        }

        body(driver);
    }

    /// <summary>
    /// Here, the driver for OpenGL ES stands for phones, too, where shaders keep their <c>lowp</c> and <c>mediump</c>.
    /// </summary>
    private static bool KeepsPrecision(OpenGlDriver driver) => !driver.IsDesktop;

    private static void EverythingCompiles(OpenGlDriver driver)
    {
        bool keepsPrecision = KeepsPrecision(driver);
        IEnumerable<(string Name, GlslTranslation Translation)> recorded = ShaderCorpus.Suite.Concat(ShaderCorpus.SuiteOfWebGL2).Concat(ShaderCorpus.CornerCases)
            .Where(shader => shader.Extensions is not null).Select(shader => (shader.Name, ShaderCorpus.Translate(shader, keepsPrecision)));
        IEnumerable<(string Name, GlslTranslation Translation)> snippets =
            from frame in ShaderCorpus.Snippets
            from snippet in frame.Accepted.Concat(frame.Refused)
            select (snippet, GlslFrontEnd.Translate(frame.Stage, frame.Before + snippet + frame.After, GlslExtensions.None, Reading.ResourcesFor(frame.IsWebGL2, keepsPrecision)));

        int count = 0;
        var wrong = new List<string>();
        foreach ((string name, GlslTranslation translation) in recorded.Concat(snippets))
        {
            if (translation.DriverSource is null)
                continue;
            count++;
            if (driver.Compile(translation.Stage, translation.DriverSource) is { } problem)
                wrong.Add($"{name}: {problem}");
        }

        AssertEx.IsTrue(count > 28_000, $"Only {count} shaders have been compiled.");
        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "shaders are refused by the driver"));
    }

    private static void EverythingLinks(OpenGlDriver driver)
    {
        int count = 0;
        var wrong = new List<string>();
        foreach (RecordedProgram program in ShaderCorpus.Programs.Concat(ShaderCorpus.ProgramsOfWebGL2).Concat(ShaderCorpus.Pairs))
        {
            if (LinkerTests.Link(program, KeepsPrecision(driver)) is not { IsLinked: true } linked)
                continue;
            count++;
            if (driver.Link(linked) is { } problem)
                wrong.Add($"{program.Name}: {problem}");
        }

        AssertEx.IsTrue(count > 22_000, $"Only {count} programs have been linked.");
        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "programs are not the same for the driver"));
    }

    private static void DamagedShadersCompile(OpenGlDriver driver, bool isWebGL2)
    {
        const int rounds = 50_000;
        var random = new Random(20261230);
        GlslExtensions extensions = isWebGL2 ? GlslExtensions.None : GlslExtensions.All;
        IEnumerable<RecordedShader> recorded = isWebGL2 ? ShaderCorpus.SuiteOfWebGL2 : ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases);
        (GlslStage Stage, string Source)[] sources =
        [
            .. recorded.Where(shader => shader.Accepted && shader.Source.Length < 3000).Select(shader => (shader.Stage, shader.Source)),
            .. ShaderCorpus.Snippets.Where(group => group.IsWebGL2 == isWebGL2).SelectMany(group => group.Accepted.Select(snippet => (group.Stage, group.Before + snippet + group.After))),
        ];
        string[] texts = [.. sources.Select(source => source.Source)];
        var seen = new HashSet<string>();
        for (int round = 0; round < rounds; round++)
        {
            (GlslStage stage, string source) = sources[random.Next(sources.Length)];
            string damaged = ShaderChanges.Damage(source, texts, random, isWebGL2);
            string? written = GlslFrontEnd.Translate(stage, damaged, extensions, Reading.ResourcesFor(isWebGL2, KeepsPrecision(driver))).DriverSource;
            if (written is not null && seen.Add(written) && driver.Compile(stage, written) is { } problem)
                throw new AssertException($"round {round}: {problem}\n{damaged}\n{written}");
        }

        AssertEx.IsTrue(seen.Count > rounds / 200, $"Only {seen.Count} of {rounds} damaged shaders are still in order.");
    }

    /// <summary>
    /// Each of these is a rule that the writer has to translate, and an expression that is true if it did.
    /// In the drawing, <c>one</c> is 1.0, <c>big</c> is 100 and <c>negative</c> is -5.
    /// </summary>
    private static void DrawingsAreRight(OpenGlDriver driver)
    {
        foreach ((string declarations, string statements, string isRight) in new[]
        {
            // Variables start at zero, wherever they are and however large.
            ("struct S { float x; ivec2 y; bool z; }; float g; S h[2];", "float a; vec3 b; mat2 c; S s; float list[4]; list[1] += one;",
                "a == 0.0 && b == vec3(0.0) && c == mat2(0.0) && s == S(0.0, ivec2(0), false) && list[0] == 0.0 && list[1] == 1.0 && list[3] == 0.0 && g == 0.0 && h[1] == s"),
            ("struct L { mat4 a[20]; float b; }; vec4 g[90];", "vec4 list[100]; L large[2];", "list[99] == vec4(0.0) && large[1].a[19] == mat4(0.0) && large[1].b == 0.0 && g[89] == vec4(0.0)"),
            ("void f(out vec2 a) { a.x = one; }", "vec2 v = vec2(7.0); f(v);", "v == vec2(1.0, 0.0)"),

            // Mesa would never finish this. The loop is so long that the elements have to stay in memory.
            ("", "mat2 v[2]; v[0] = mat2(one); v[1] = mat2(one * 100.0); mat2 t = v[0]; v[0] = v[1]; v[1] = t; float sum = 0.0; for (int i = 0; i < 40; i++) sum += v[i - i / 2 * 2][0].x * float(i - i / 2 * 2 + 1);",
                "sum == 2040.0"),
            ("float f() { if (one > 2.0) return 1.0; }", "", "f() == 0.0"),

            // Initial values can depend on uniforms and on each other.
            ("float a = one * 2.0; float b = a + one; const float c = 3.0;", "", "b == c"),

            // Names that mean something to the driver, and names that hide others.
            ("float texture(float sample) { return sample * 2.0; }", "float input_ = one; float a_b = 2.0, a__b = 3.0, _a = 4.0;", "texture(input_) + a_b + a__b + _a == 11.0"),
            ("float x = 5.0; float sin(int x) { return float(x); }", "float r; { float x = x + one; r = x; } r += x;", "r == 11.0 && sin(3) == 3.0 && sin(0.0) == 0.0"),
            ("struct S { float a; }; S s = S(1.0);", "struct S { int b; }; S t = S(2); { struct S { bool c; }; S u = S(true); }", "s.a == 1.0 && t.b == 2"),

            // The order of operations, with and without parentheses, and with parts that do nothing.
            ("", "float a = 5.0; float b = -(one > 2.0, --a); float c = one - (2.0 - 3.0); float d = 12.0 / (one + 2.0) / 2.0;", "a == 4.0 && b == -4.0 && c == 2.0 && d == 2.0 && -(-one) == 1.0 && !(one > 2.0 && false || false)"),
            ("int n; void f() { n += 1; } void g() { n += 10; }", "f(), g(); one > 0.0 ? f() : g(); true ? f() : g(); float x = (f(), one);", "n == 14 && x == 1.0"),
            ("int n; bool f() { n++; return false; }", "bool a = f() && f(); bool b = one > 2.0 ? f() : true; f() || f();", "n == 3 && !a && b"),
            ("", "int n; for (int i = 0; i < 3; i++) for (int j = 3; j > 0; j--) { if (j == 1) continue; if (i == 2) break; n += i * 10 + j; }", "n == 30"),

            // The front end hides where these end, and they end all the same.
            ("float f(float x) { float s = 0.0; for (int i = 0; i < 40; i++) s += sin(x) * 0.0 + 1.0; return s; }",
                "float n; for (int i = 0; i < 90; i++) n += f(one); float m; for (float x = 45.0; x > 0.0; x -= 0.5) m += f(x); int k; for (int i = 99; i != -1; i--) { if (i == 50) break; k += int(f(one)); }",
                "n == 3600.0 && m == 3600.0 && k == 1960"),

            // LLVM 20 got this wrong while the hidden end could differ from pixel to pixel.
            ("", "highp int a = 5; for (int i = 0; i < 9999; i++) a = 99;", "2 * a != 0"),

            // Divisions of whole numbers, also where one of them is not known to be harmless.
            ("", "int a = int(one) * 7, b = int(one) * -2, c = 9; ivec3 d = ivec3(8, -8, a); c /= b; d /= ivec3(b, b - 1, 1);", "a / b == -3 && c == -4 && d == ivec3(-4, 2, 7) && -a / 2 == -3 && (a - 6) / -1 == -1"),

            // What is constant has been worked out by the front end.
            ("const float tiny = 1e-7; const float huge = 1.0 / 0.0; const vec3 v = vec3(1.0, 2.0, 3.0) * 2.0;", "highp int least = -2147483647 - 1; int o = 010 + 0x1F;", "tiny > 0.0 && huge > 1e30 && v == vec3(2.0, 4.0, 6.0) && least < 0 && least + 1 < 0 && o == 39"),

            // All numbers have 32 bits, and the page may not know that it has asked for fewer. Mesa can take 16.
            ("", "float a = one * 4096.0 + 0.25; int b = int(one) * 70000; lowp vec2 c = vec2(one * 100.0, 0.001);", "fract(a) == 0.25 && b / 2 == 35000 && c.x > 99.0 && c.x + c.y > c.x"),

            // Everything can be indexed by a counter, samplers included.
            ("", "vec4 v = vec4(1.0, 2.0, 3.0, 4.0); mat3 m = mat3(2.0); float s; for (int i = 0; i < 4; i++) s += v[i]; for (int i = 0; i < 3; i++) s += m[i][i];", "s == 16.0"),
            ("uniform sampler2D images[3];", "vec3 s; for (int i = 0; i < 3; i++) s += texture2D(images[i], vec2(0.5)).rgb * float(i + 1);", "s == vec3(1.0, 2.0, 3.0)"),
            ("struct S { sampler2D t[2]; float w; }; uniform S s[2]; vec3 f(S s, sampler2D t) { return texture2D(s.t[1], vec2(0.5)).rgb + texture2D(t, vec2(0.5)).rgb; }",
                "vec3 c; for (int i = 0; i < 2; i++) for (int j = 0; j < 2; j++) c += f(s[i], s[i].t[j]) * float(1 + i + 2 * j);", "c == vec3(1.0, 17.0, 2.0)"),
        })
        {
            string fragment = "precision mediump float; uniform float one; " + declarations + " void main() { " + statements
                + " gl_FragColor = " + isRight + " ? vec4(0.0, 1.0, 0.0, 1.0) : vec4(1.0, 0.0, 0.0, 1.0); }";
            string picture = driver.Draw(
                LinkerTests.Link(Point, fragment), ("_one", 1f), ("_images[1]", 1), ("_images[2]", 2), ("_s[0]._t[1]", 1), ("_s[1]._t[0]", 2), ("_s[1]._t[1]", 1));
            AssertEx.AreEqual(Green, picture.Split(' ')[0], $"Expected {isRight} after {statements}, but drew {picture}.\n{GlslFrontEnd.Translate(GlslStage.Fragment, fragment, GlslExtensions.None, Reading.ChromiumResources).DriverSource}");
        }

        // An index of a vertex shader can be anything. Beyond the ends there is only the last element, or the first.
        const string vertex = "uniform int big, negative; uniform float list[3]; varying float a, b; void main() { a = list[big]; b = list[negative]; gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0; }";
        const string check = "precision mediump float; varying float a, b; void main() { gl_FragColor = vec4(0.0, a == 3.0 && b == 1.0, 0.0, 1.0); }";
        AssertEx.AreEqual(Green, driver.Draw(LinkerTests.Link(vertex, check), ("_big", 100), ("_negative", -5), ("_list[0]", 1f), ("_list[1]", 2f), ("_list[2]", 3f)).Split(' ')[0]);

        // Nobody sets this varying, and it is zero all the same.
        const string silent = "varying float a, b; void main() { a = 1.0; gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0; }";
        const string listener = "precision mediump float; varying float a, b; void main() { gl_FragColor = vec4(0.0, a == 1.0 && b == 0.0, 0.0, 1.0); }";
        AssertEx.AreEqual(Green, driver.Draw(LinkerTests.Link(silent, listener)).Split(' ')[0]);
    }

    /// <summary>Each of these has ended the process with Mesa, before the front end wrote something else for it.</summary>
    private static void DangerousNumbersAreHarmless(OpenGlDriver driver)
    {
        foreach ((string statements, string isRight) in new[]
        {
            // Coordinates that are no number, all known when the shader is translated. The texture is red.
            ("float none = 0.0; none /= none; vec4 c = texture2D(image, vec2(none));", "c == vec4(1.0, 0.0, 0.0, 1.0)"),
            ("vec3 none = vec3(0.0); vec4 c = texture2DProj(image, none);", "c == vec4(1.0, 0.0, 0.0, 1.0)"),
            ("vec4 none = vec4(0.0); vec4 c = texture2DProj(image, none / none, 1.0);", "c == vec4(1.0, 0.0, 0.0, 1.0)"),
            ("vec2 none = vec2(0.0); vec4 c; for (int i = 0; i < 3; i++) if (!(none.x / none.y > 1.0)) c = texture2D(image, none / none + float(i));", "c == vec4(1.0, 0.0, 0.0, 1.0)"),
            ("vec3 none = vec3(0.0); vec4 c = textureCube(sky, none / none);", "c.a == 1.0"),

            // The smallest number divided by -1 does not fit.
            ("highp int least = -2147483647 - 1; highp int minus = -1; least /= minus;", "least > 2147000000"),
            ("highp ivec4 least = ivec4(-2147483647 - 1), minus = ivec4(-1, 1, 2, 0); least = least / minus;", "least.x > 2147000000 && least.y < -2147000000"),
            ("highp int least = (-2147483647 - 1) * int(one); highp int minus = -int(one); least = least / minus;", "least > 2147000000"),

            // Mesa divides as well when it works out after how many rounds a comparison ends a loop.
            ("float n; for (highp int i = 1; i > 0; i--) { if (i < -2147483647) break; n += 1.0; }", "n == 1.0"),
            ("float n; highp int j = -1; for (int i = 0; i < 3; i++) { if (j > 2147483647) { n = 9.0; break; } j--; n += 1.0; }", "n == 3.0"),
            ("float n; for (highp int i = 2; i > 0; i--) { n += 1.0; if (i >= -2147483646) continue; break; }", "n == 2.0"),
            ("float n; for (highp int i = 1; i > 0; i--) { float is = float(i == -2147483647); if (is == 1.0) break; n += 1.0; }", "n == 1.0"),
            ("float n; for (highp int i = 1; i != -2147483647; i--) { n += 1.0; if (n > 3.0) break; }", "n == 4.0"),
        })
        {
            // Both reach the driver if it sees what the page asks for, as on phones.
            GlslResources resources = FuzzCase.Resources with { KeepsPrecision = true };
            foreach (string precision in new[] { "highp", "mediump" })
            {
                string fragment = $"precision {precision} float; uniform highp float one; uniform sampler2D image; uniform samplerCube sky; void main() {{ {statements} gl_FragColor = {isRight} ? vec4(0.0, 1.0, 0.0, 1.0) : vec4(1.0, 0.0, 0.0, 1.0); }}";
                GlslProgram program = GlslFrontEnd.Link(
                    GlslFrontEnd.Translate(GlslStage.Vertex, Point, GlslExtensions.None, resources),
                    GlslFrontEnd.Translate(GlslStage.Fragment, fragment, GlslExtensions.None, resources), resources);
                AssertEx.IsTrue(program.IsLinked, program.InfoLog);
                string picture = driver.Draw(program, ("_one", 1f), ("_sky", 3));
                AssertEx.AreEqual(Green, picture.Split(' ')[0], $"Expected {isRight} after {statements} in {precision}, but drew {picture}.\n{program.FragmentSource}");
            }
        }
    }

    /// <summary>
    /// With a small limit, all of these take a moment. If one takes longer than the others, the front end
    /// underestimates it, and at the real limit it would take minutes.
    /// </summary>
    private static void LargestShadersAreBearable(OpenGlDriver driver)
    {
        const string point = "#version 300 es\nvoid main() { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0; }";
        GlslLimits limits = GlslLimits.Default with { DriverWork = GlslLimits.Default.DriverWork / 32, VariableComponents = 1024, PrivateComponents = 4096 };
        foreach ((string name, Func<int, string> make) in LargeShaders.ForDriver.Concat(LargeShaders.ForDriverOfEs300))
        {
            int size = LargeShaders.LargestAccepted(make, limits);
            if (Reading.Write(GlslStage.Fragment, make(size), GlslExtensions.None, limits, Reading.ResourcesFor(LargeShaders.IsForWebGL2(make(size)))) is not { } written)
                continue; // Even the smallest one is too large for these limits.
            long start = Stopwatch.GetTimestamp();
            string picture = driver.Draw(point, written, [[]]);
            double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            driver.Forget();
            AssertEx.IsTrue(char.IsDigit(picture[0]), $"{name}, {size}: {picture}");
            AssertEx.IsTrue(seconds < 5, $"{name}, {size}: {seconds:F1} seconds");
        }
    }

    private static void ColorsAreRight(OpenGlDriver driver)
    {
        const string enable = "#extension GL_EXT_draw_buffers : enable\n";
        const string half = "0,128,0,255";
        foreach ((string start, string statements, int outputs, string colors) in new[]
        {
            // One colour goes to one buffer, and with the extension to all of them. That holds for an early return, too.
            ("", "gl_FragColor = vec4(0.0, 1.0, 0.0, 1.0);", 1, Green),
            ("", "gl_FragColor.g = 1.0; gl_FragColor.a = 1.0; if (gl_FragCoord.x > 0.0) return; gl_FragColor = vec4(1.0);", 1, Green),
            ("", "gl_FragData[0] = vec4(0.0, 1.0, 0.0, 1.0);", 1, Green),
            ("", "if (gl_FragCoord.x < 0.0) gl_FragColor = vec4(1.0);", 1, "0,0,0,0"),
            (enable, "gl_FragColor = vec4(0.0, 1.0, 0.0, 1.0); if (gl_FragCoord.x > 0.0) return; gl_FragColor = vec4(1.0);", 8, $"{Green} {Green}"),
            (enable, "gl_FragData[0] = vec4(0.0, 1.0, 0.0, 1.0); gl_FragData[1] = vec4(0.0, 0.5, 0.0, 1.0);", 8, $"{Green} {half}"),
            (enable, "for (int i = 0; i < gl_MaxDrawBuffers; i++) gl_FragData[i] = vec4(0.0, 1.0 / float(i + 1), 0.0, 1.0);", 8, $"{Green} {half}"),
            (enable, "gl_FragData[1] = vec4(0.0, 1.0, 0.0, 1.0);", 8, $"0,0,0,0 {Green}"),
        })
        {
            GlslExtensions extensions = start.Length > 0 ? GlslExtensions.DrawBuffers : GlslExtensions.None;
            GlslProgram program = LinkerTests.Link(Point, start + "precision mediump float; void main() { " + statements + " }", extensions);
            AssertEx.AreEqual(outputs, program.ColorOutputs);
            string picture = driver.Draw(program);
            AssertEx.IsTrue(picture.StartsWith(colors, StringComparison.Ordinal), $"Expected {colors} from {statements}, but drew {picture}.");
        }
    }
}
