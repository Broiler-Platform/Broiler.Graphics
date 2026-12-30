using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Puts shaders together (roadmap M4-6) and compares the verdict, and what is active in the program, with
/// Chromium: for the programs of the conformance suite, and for small pairs with one question each.
/// </summary>
internal static class LinkerTests
{
    /// <summary>OpenGL's numbers for types, as WebGL has them.</summary>
    private static readonly Dictionary<uint, string> TypeNames = new()
    {
        [0x1404] = "int", [0x1406] = "float", [0x8B50] = "vec2", [0x8B51] = "vec3", [0x8B52] = "vec4", [0x8B53] = "ivec2", [0x8B54] = "ivec3", [0x8B55] = "ivec4",
        [0x8B56] = "bool", [0x8B57] = "bvec2", [0x8B58] = "bvec3", [0x8B59] = "bvec4", [0x8B5A] = "mat2", [0x8B5B] = "mat3", [0x8B5C] = "mat4", [0x8B5E] = "sampler2D", [0x8B60] = "samplerCube",
    };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("linker: programs of the suite are judged as in Chromium", () => ProgramsAreTheSame(ShaderCorpus.Programs, fewest: 6300)));
        tests.Add(("linker: pairs of small shaders are judged as in Chromium", () => ProgramsAreTheSame(ShaderCorpus.Pairs, fewest: 340)));
        tests.Add(("linker: messages say what does not fit", MessagesSayWhatIsWrong));
        tests.Add(("linker: attributes and uniforms have a name for the page and one for the driver", VariablesHaveTwoNames));
        tests.Add(("linker: a sampler of two precisions gets the higher one in both shaders", SamplersOfTwoPrecisionsFit));
        tests.Add(("linker: the program says how many colours it has", ColorsAreCounted));
        tests.Add(("linker: a shader with errors, or in the wrong place, is noticed", WrongShadersAreNoticed));
        tests.Add(("linker: varyings are packed as the specification says", VaryingsArePacked));
        tests.Add(("limits: structures of thousands of fields and samplers are linked or refused at once", LargeStructuresAreHarmless));
    }

    /// <summary>Links a recorded program. Null if one of its shaders needs an extension that does not exist here.</summary>
    public static GlslProgram? Link(RecordedProgram program) =>
        program.Vertex.Extensions is null || program.Fragment.Extensions is null
            ? null
            : GlslFrontEnd.Link(ShaderCorpus.Translate(program.Vertex), ShaderCorpus.Translate(program.Fragment), Reading.ChromiumResources);

    /// <summary>Links two shaders that have no errors of their own.</summary>
    public static GlslProgram Link(string vertex, string fragment, GlslExtensions extensions = GlslExtensions.None) =>
        GlslFrontEnd.Link(Translate(GlslStage.Vertex, vertex, extensions), Translate(GlslStage.Fragment, fragment, extensions), Reading.ChromiumResources);

    private static GlslTranslation Translate(GlslStage stage, string source, GlslExtensions extensions = GlslExtensions.None)
    {
        GlslTranslation translation = GlslFrontEnd.Translate(stage, source, extensions, Reading.ChromiumResources);
        AssertEx.IsTrue(translation.DriverSource is not null, $"Expected no error in {Reading.Quote(source)}, but got {translation.InfoLog}");
        return translation;
    }

    private static void ProgramsAreTheSame(IReadOnlyList<RecordedProgram> programs, int fewest)
    {
        int count = 0;
        var wrong = new List<string>();
        foreach (RecordedProgram program in programs)
        {
            if (Link(program) is not { } linked)
                continue;
            count++;
            if (linked.IsLinked != (program.Linked == program.Different is null))
                wrong.Add($"{program.Name}: {(linked.IsLinked ? "is linked, but Chromium says " + program.Log : linked.InfoLog)}");
            if (!linked.IsLinked || !program.Linked)
                continue;

            foreach ((IReadOnlyList<GlslActiveVariable> actual, IReadOnlyList<string> expected) in new[] { (linked.Attributes, program.Attributes), (linked.Uniforms, program.Uniforms) })
            {
                if (FindDifference(actual, expected) is { } difference)
                    wrong.Add($"{program.Name}: {difference}");
            }
        }

        AssertEx.IsTrue(count >= fewest, $"Only {count} programs have been linked.");
        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "programs are judged differently"));
    }

    private static string? FindDifference(IReadOnlyList<GlslActiveVariable> actual, IReadOnlyList<string> expected)
    {
        string[] texts = [.. actual.Select(Describe)];
        string[] missing = [.. expected.Except(texts)];
        string[] extra = [.. texts.Except(expected)];
        return missing.Length + extra.Length == 0 && texts.Length == expected.Count ? null : $"[{string.Join(", ", missing.Take(5))}] should be there, and [{string.Join(", ", extra.Take(5))}] should not";
    }

    private static string Describe(GlslActiveVariable variable) => $"{TypeNames[variable.Type]} {variable.Name} {variable.Size}";

    private static void MessagesSayWhatIsWrong()
    {
        foreach ((string vertex, string fragment, string use, string message) in new[]
        {
            ("", "varying float a;", "a", "varying 'a' is not declared in the vertex shader"),
            ("varying vec2 a;", "varying vec3 a;", "a.x", "varying 'a' is of type 'vec2' in the vertex shader and 'vec3' in the fragment shader"),
            ("varying float a[2];", "varying float a[3];", "a[0]", "varying 'a' is of type 'float[2]' in the vertex shader and 'float[3]' in the fragment shader"),
            ("invariant varying float a;", "varying float a;", "a", "varying 'a' is invariant in only one of the shaders"),
            ("", "invariant gl_FragCoord;", "gl_FragCoord.x", "'gl_FragCoord' can only be invariant if 'gl_Position' is"),
            ("uniform vec2 a;", "uniform vec3 a;", "0.0", "uniform 'a' is of type 'vec2' in the vertex shader and 'vec3' in the fragment shader"),
            ("uniform float a; float f() { return a; }", "uniform float a;", "a", "uniform 'a' is highp in the vertex shader and mediump in the fragment shader"),
            ("struct S { vec2 b; }; uniform S a;", "struct T { vec2 b; }; uniform T a;", "0.0", "uniform 'a' is of type 'S' in the vertex shader and 'T' in the fragment shader"),
            ("struct S { vec2 b; }; uniform S a;", "struct S { vec2 b, c; }; uniform S a;", "0.0", "uniform 'a' has 1 fields in the vertex shader and 2 in the fragment shader"),
            ("struct S { vec2 b; }; uniform S a;", "struct S { vec2 c; }; uniform S a;", "0.0", "uniform 'a' has a field 'b' in the vertex shader where it has 'c' in the fragment shader"),
            ("struct S { vec2 b; }; struct T { S c; }; uniform T a;", "struct S { vec3 b; }; struct T { S c; }; uniform T a;", "0.0", "uniform 'a.c.b' is of type 'vec2' in the vertex shader and 'vec3' in the fragment shader"),
            ("varying vec4 a[32];", "varying vec4 a[32];", "a[0].x", "varying 'a' does not fit; the driver has room for 31 vectors"),
            ("", "uniform vec4 a[4097];", "a[0].x", "uniform 'a' does not fit; the driver has room for 4096 vectors in a fragment shader"),
            ("", "uniform sampler2D a[33];", "texture2D(a[0], vec2(0.0)).x", "the fragment shader uses 33 samplers; the driver has room for 32"),
        })
        {
            GlslProgram program = Link(vertex + " void main() { gl_Position = vec4(0.0); }", $"precision mediump float; {fragment} void main() {{ gl_FragColor = vec4({use}); }}");
            AssertEx.IsFalse(program.IsLinked, $"Expected a message for {fragment}");
            AssertEx.AreEqual(message, program.InfoLog);
        }

        const string attributes = "attribute mat4 a, b, c, d; attribute float e; void main() { gl_Position = (a + b + c + d)[0] * e; }";
        AssertEx.AreEqual("the attributes need 17 places; the driver has 16", Link(attributes, "void main() { }").InfoLog);

        // Every problem has a line of its own.
        GlslProgram two = Link("uniform int b; void main() { gl_Position = vec4(0.0); }", "precision mediump float; varying float a; uniform bool b; void main() { gl_FragColor = vec4(a); }");
        AssertEx.AreEqual("varying 'a' is not declared in the vertex shader\nuniform 'b' is of type 'int' in the vertex shader and 'bool' in the fragment shader", two.InfoLog);
    }

    private static void VariablesHaveTwoNames()
    {
        const string vertex = "attribute vec4 place; attribute mat3 texture; struct Light { vec3 color; float power[3]; }; struct Room { Light lights[2]; bool __open; }; uniform Room room; uniform Room rooms[2];"
            + "varying vec4 passed; uniform ivec2 sizes[4]; void main() { gl_Position = place * texture[0].x * rooms[1].lights[0].power[2] * float(sizes[0].x); passed = place; }";
        const string fragment = "precision highp float; varying vec4 passed; uniform samplerCube sky; void main() { gl_FragColor = passed + textureCube(sky, vec3(gl_DepthRange.near)); }";
        GlslProgram program = Link(vertex, fragment);
        AssertEx.AreEqual("place=attribute_place texture=attribute_texture", Names(program.Attributes));
        AssertEx.AreEqual(
            "rooms[0].lights[0].color=_rooms[0]._lights[0]._color rooms[0].lights[0].power[0]=_rooms[0]._lights[0]._power[0] rooms[0].lights[1].color=_rooms[0]._lights[1]._color "
            + "rooms[0].lights[1].power[0]=_rooms[0]._lights[1]._power[0] rooms[0].__open=_rooms[0]._0_1_1open rooms[1].lights[0].color=_rooms[1]._lights[0]._color "
            + "rooms[1].lights[0].power[0]=_rooms[1]._lights[0]._power[0] rooms[1].lights[1].color=_rooms[1]._lights[1]._color rooms[1].lights[1].power[0]=_rooms[1]._lights[1]._power[0] "
            + "rooms[1].__open=_rooms[1]._0_1_1open sizes[0]=_sizes[0] sky=_sky gl_DepthRange.near=gl_DepthRange.near gl_DepthRange.far=gl_DepthRange.far gl_DepthRange.diff=gl_DepthRange.diff",
            Names(program.Uniforms));
        AssertEx.AreEqual("vec4 place 1, mat3 texture 1", string.Join(", ", program.Attributes.Select(Describe)));
        AssertEx.AreEqual("ivec2 sizes[0] 4", Describe(program.Uniforms.Single(variable => variable.Name.StartsWith("sizes", StringComparison.Ordinal))));

        static string Names(IEnumerable<GlslActiveVariable> variables) => string.Join(' ', variables.Select(variable => $"{variable.Name}={variable.DriverName}"));
    }

    private static void SamplersOfTwoPrecisionsFit()
    {
        const string body = "void main() { gl_Position = texture2D(s.a, vec2(0.0)) + texture2D(b, vec2(0.0)); }";
        GlslTranslation vertex = Translate(GlslStage.Vertex, "struct S { sampler2D a; }; uniform S s; uniform sampler2D b; " + body);
        GlslTranslation alike = Translate(GlslStage.Fragment, "struct S { sampler2D a; }; uniform S s; uniform sampler2D b; " + body.Replace("gl_Position", "gl_FragColor"));
        GlslProgram usual = GlslFrontEnd.Link(vertex, alike, Reading.ChromiumResources);
        AssertEx.IsTrue(ReferenceEquals(usual.VertexSource, vertex.DriverSource) && ReferenceEquals(usual.FragmentSource, alike.DriverSource), "Usually the driver has these shaders already.");

        foreach (string other in new[] { "struct S { mediump sampler2D a; }; uniform S s; uniform sampler2D b; ", "struct S { sampler2D a; }; uniform S s; uniform highp sampler2D b; " })
        {
            GlslProgram program = GlslFrontEnd.Link(vertex, Translate(GlslStage.Fragment, other + body.Replace("gl_Position", "gl_FragColor")), Reading.ChromiumResources);
            AssertEx.IsTrue(program.IsLinked, program.InfoLog);
            foreach (string source in new[] { program.VertexSource, program.FragmentSource })
                AssertEx.IsTrue(source.Contains("  highp sampler2D _a;", StringComparison.Ordinal) && source.Contains("uniform highp sampler2D _b;", StringComparison.Ordinal), source);
        }
    }

    private static void ColorsAreCounted()
    {
        foreach ((string body, GlslExtensions extensions, int outputs) in new[]
        {
            ("gl_FragColor = vec4(1.0);", GlslExtensions.None, 1), ("gl_FragColor = vec4(1.0);", GlslExtensions.DrawBuffers, 1), ("gl_FragData[0] = vec4(1.0);", GlslExtensions.None, 1),
            ("", GlslExtensions.None, 0), ("discard;", GlslExtensions.None, 0), ("if (false) gl_FragColor = vec4(1.0);", GlslExtensions.None, 0), ("return; gl_FragData[0] = vec4(1.0);", GlslExtensions.None, 0),
        })
        {
            AssertEx.AreEqual(outputs, Link("void main() { }", $"void main() {{ {body} }}", extensions).ColorOutputs, $"{body} should give {outputs} colours.");
        }

        AssertEx.AreEqual(8, Link("void main() { }", "#extension GL_EXT_draw_buffers : enable\nvoid main() { gl_FragColor = vec4(1.0); }", GlslExtensions.DrawBuffers).ColorOutputs);
    }

    private static void WrongShadersAreNoticed()
    {
        GlslTranslation vertex = Translate(GlslStage.Vertex, "void main() { }");
        GlslTranslation fragment = Translate(GlslStage.Fragment, "void main() { }");
        GlslTranslation broken = GlslFrontEnd.Translate(GlslStage.Fragment, "void main() { a; }", GlslExtensions.None, Reading.ChromiumResources);
        AssertEx.IsTrue(broken.DriverSource is null);
        AssertEx.AreEqual("ERROR: 0:1: 'a' : name is not declared\n", broken.InfoLog);
        AssertEx.AreEqual("the fragment shader has errors of its own", GlslFrontEnd.Link(vertex, broken, Reading.ChromiumResources).InfoLog);
        AssertEx.Throws<ArgumentException>(() => GlslFrontEnd.Link(fragment, vertex, Reading.ChromiumResources));
        AssertEx.Throws<ArgumentException>(() => GlslFrontEnd.Link(vertex, vertex, Reading.ChromiumResources));
    }

    private static void VaryingsArePacked()
    {
        // The example at the end of GLSL ES 1.00, Appendix A, 7. It fills eight rows, except for two columns of the last one.
        const string example = "vec4 a; mat3 b; vec2 c[3]; vec2 d[2]; vec2 e; float f[3]; float g[2]; float h;";
        AssertEx.IsTrue(Fits(example, 8));
        AssertEx.IsFalse(Fits(example, 7));
        AssertEx.IsTrue(Fits(example + " vec4 i[3];", 11));

        // Narrow things fill the gaps beside wide ones, but nothing is turned or cut into pieces.
        AssertEx.IsTrue(Fits("vec3 a[4]; float b[4];", 4));
        AssertEx.IsFalse(Fits("vec3 a[4]; vec2 b;", 4));
        AssertEx.IsTrue(Fits("vec3 a[4]; float b[5];", 5));
        AssertEx.IsTrue(Fits("vec2 a[4]; vec2 b[4];", 4));
        AssertEx.IsFalse(Fits("vec2 a[3]; vec2 b[3]; vec2 c[2];", 4));
        AssertEx.IsTrue(Fits("mat2 a; vec4 b;", 3));
        AssertEx.IsFalse(Fits("mat2 a; vec2 b; vec2 c; vec2 d;", 3));
        AssertEx.IsTrue(Fits("float a; float b; float c; float d;", 1));
        AssertEx.IsFalse(Fits("float a[2]; float b; float c; float d;", 1));

        // Numbers go to the column with the least room for them. Otherwise the last one would find no place here.
        const string full = "vec3 a[4]; vec2 b[7]; vec2 c[6]; vec2 d[6]; float e[4]; float f[3]; float g[3]; float h[2]; float i[2];";
        AssertEx.IsTrue(Fits(full, 16));
        AssertEx.IsFalse(Fits(full + " float j;", 16));

        static bool Fits(string varyings, int rows)
        {
            string[] list = varyings.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string declarations = "precision mediump float; " + string.Concat(list.Select(item => $"varying {item}; "));
            string uses = string.Concat(list.Select(item => item.Split(' ', '[')[1] + "; "));
            GlslResources resources = Reading.ChromiumResources with { VaryingVectors = rows };
            return GlslFrontEnd.Link(
                GlslFrontEnd.Translate(GlslStage.Vertex, declarations + "void main() { }", GlslExtensions.None, resources),
                GlslFrontEnd.Translate(GlslStage.Fragment, declarations + "void main() { " + uses + "}", GlslExtensions.None, resources),
                resources).IsLinked;
        }
    }

    private static void LargeStructuresAreHarmless()
    {
        const string vertex = "void main() { }";
        string Fields(int count, string type) => string.Concat(Enumerable.Range(0, count).Select(i => $"{type} a{i}; "));

        // A hundred million samplers in a few lines.
        string samplers = $"struct A {{ {Fields(100, "sampler2D")}}}; struct B {{ {Fields(100, "A")}}}; struct C {{ {Fields(100, "B")}}}; struct D {{ {Fields(100, "C")}}}; uniform D d; ";
        AssertEx.AreEqual("the fragment shader uses 100000000 samplers; the driver has room for 32", Link(vertex, samplers + "void main() { gl_FragColor = texture2D(d.a0.a0.a0.a0, vec2(0.0)); }").InfoLog);
        AssertEx.IsTrue(Link(vertex, samplers + "void main() { }").IsLinked);

        // The same structures in both shaders, one inside the other thousands of times.
        string nested = $"struct A {{ mediump vec4 a; }}; struct B {{ {Fields(500, "A")}}}; struct C {{ {Fields(500, "B")}}}; struct D {{ {Fields(400, "C")}}}; uniform D d; ";
        AssertEx.IsTrue(Link(nested + vertex, nested + "void main() { }").IsLinked);

        // Thousands of problems make a short message.
        var many = new StringBuilder("precision mediump float; ");
        for (int i = 0; i < 20_000; i++)
            many.Append($"varying vec4 a{i}; ");
        many.Append("void main() { gl_FragColor = vec4(0.0); ");
        for (int i = 0; i < 20_000; i++)
            many.Append($"gl_FragColor += a{i}; ");
        AssertEx.AreEqual(100, Link(vertex, many.Append('}').ToString()).InfoLog.Split('\n').Length);
    }
}
