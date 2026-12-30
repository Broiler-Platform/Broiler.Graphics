using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Gives what the front end writes to a real driver (roadmap M4-7), with both kinds of context that the
/// WebGL layer is going to use. Without a driver, these tests say so and do nothing.
/// </summary>
internal static class DriverTests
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
            Add("compiles damaged shaders that are still valid", DamagedShadersCompile);
            Add("draws what the page wants", DrawingsAreRight);
            Add("puts colours into the right buffers", ColorsAreRight);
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

    private static void EverythingCompiles(OpenGlDriver driver)
    {
        IEnumerable<(string Name, GlslTranslation Translation)> recorded = ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases)
            .Where(shader => shader.Extensions is not null).Select(shader => (shader.Name, ShaderCorpus.Translate(shader)));
        IEnumerable<(string Name, GlslTranslation Translation)> snippets =
            from frame in ShaderCorpus.Snippets
            from snippet in frame.Accepted.Concat(frame.Refused)
            select (snippet, GlslFrontEnd.Translate(frame.Stage, frame.Before + snippet + frame.After, GlslExtensions.None, Reading.ChromiumResources));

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

        AssertEx.IsTrue(count > 9000, $"Only {count} shaders have been compiled.");
        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "shaders are refused by the driver"));
    }

    private static void EverythingLinks(OpenGlDriver driver)
    {
        int count = 0;
        var wrong = new List<string>();
        foreach (RecordedProgram program in ShaderCorpus.Programs.Concat(ShaderCorpus.Pairs))
        {
            if (LinkerTests.Link(program) is not { IsLinked: true } linked)
                continue;
            count++;
            if (driver.Link(linked.VertexSource, linked.FragmentSource, out IReadOnlyList<GlslActiveVariable> attributes, out IReadOnlyList<GlslActiveVariable> uniforms) is { } problem)
            {
                wrong.Add($"{program.Name}: {problem}");
                continue;
            }

            // The driver may do without some, and without the end of an array. It must not have others.
            foreach ((IReadOnlyList<GlslActiveVariable> actual, IReadOnlyList<GlslActiveVariable> known) in new[] { (attributes, linked.Attributes), (uniforms, linked.Uniforms) })
            {
                Dictionary<string, GlslActiveVariable> byName = known.ToDictionary(variable => variable.DriverName);
                foreach (GlslActiveVariable variable in actual)
                {
                    if (!byName.TryGetValue(variable.DriverName, out GlslActiveVariable? own) || own.Type != variable.Type || own.Size < variable.Size)
                        wrong.Add($"{program.Name}: the driver has {variable}, and the front end {own}");
                }
            }
        }

        AssertEx.IsTrue(count > 6000, $"Only {count} programs have been linked.");
        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "programs are not the same for the driver"));
    }

    private static void DamagedShadersCompile(OpenGlDriver driver)
    {
        const int rounds = 100_000;
        var random = new Random(20261230);
        (GlslStage Stage, string Source)[] sources =
        [
            .. ShaderCorpus.Suite.Concat(ShaderCorpus.CornerCases).Where(shader => shader.Accepted && shader.Source.Length < 3000).Select(shader => (shader.Stage, shader.Source)),
            .. ShaderCorpus.Snippets.SelectMany(group => group.Accepted.Select(snippet => (group.Stage, group.Before + snippet + group.After))),
        ];
        string[] texts = [.. sources.Select(source => source.Source)];
        var seen = new HashSet<string>();
        for (int round = 0; round < rounds; round++)
        {
            (GlslStage stage, string source) = sources[random.Next(sources.Length)];
            var text = new StringBuilder(source);
            for (int changes = random.Next(1, 4); changes > 0; changes--)
                FuzzTests.Damage(text, texts, random);
            string damaged = text.ToString();
            string? written = GlslFrontEnd.Translate(stage, damaged, GlslExtensions.All, Reading.ChromiumResources).DriverSource;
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

            // What is constant has been worked out by the front end.
            ("const float tiny = 1e-7; const float huge = 1.0 / 0.0; const vec3 v = vec3(1.0, 2.0, 3.0) * 2.0;", "highp int least = -2147483647 - 1; int o = 010 + 0x1F;", "tiny > 0.0 && huge > 1e30 && v == vec3(2.0, 4.0, 6.0) && least < 0 && least + 1 < 0 && o == 39"),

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
