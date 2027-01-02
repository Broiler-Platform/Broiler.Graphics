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
        [0x1405] = "uint", [0x8DC6] = "uvec2", [0x8DC7] = "uvec3", [0x8DC8] = "uvec4", [0x8B65] = "mat2x3", [0x8B66] = "mat2x4", [0x8B67] = "mat3x2", [0x8B68] = "mat3x4", [0x8B69] = "mat4x2", [0x8B6A] = "mat4x3",
        [0x8B5F] = "sampler3D", [0x8B62] = "sampler2DShadow", [0x8DC1] = "sampler2DArray", [0x8DC4] = "sampler2DArrayShadow", [0x8DC5] = "samplerCubeShadow",
        [0x8DCA] = "isampler2D", [0x8DCB] = "isampler3D", [0x8DCC] = "isamplerCube", [0x8DCF] = "isampler2DArray", [0x8DD2] = "usampler2D", [0x8DD3] = "usampler3D", [0x8DD4] = "usamplerCube", [0x8DD7] = "usampler2DArray",
    };

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("linker: programs of the suite are judged as in Chromium", () => ProgramsAreTheSame(ShaderCorpus.Programs, fewest: 6300)));
        tests.Add(("linker: programs of the suite for WebGL 2 are judged as in Chromium", () => ProgramsAreTheSame(ShaderCorpus.ProgramsOfWebGL2, fewest: 16_700)));
        tests.Add(("linker: pairs of small shaders are judged as in Chromium", () => ProgramsAreTheSame(ShaderCorpus.Pairs, fewest: 340)));
        tests.Add(("linker: messages say what does not fit", MessagesSayWhatIsWrong));
        tests.Add(("linker: messages say what does not fit in GLSL ES 3.00", MessagesOfEs300SayWhatIsWrong));
        tests.Add(("linker: attributes and uniforms have a name for the page and one for the driver", VariablesHaveTwoNames));
        tests.Add(("linker: blocks, outputs and captured varyings have them as well", BlocksHaveTwoNames));
        tests.Add(("linker: a sampler of two precisions gets the higher one in both shaders", SamplersOfTwoPrecisionsFit));
        tests.Add(("linker: the program says how many colours it has", ColorsAreCounted));
        tests.Add(("linker: many draws in one call have numbers", DrawsHaveNumbers));
        tests.Add(("linker: points that desktop OpenGL would drop have a uniform for that", PointsBecomeSmaller));
        tests.Add(("linker: a shader with errors, or in the wrong place, is noticed", WrongShadersAreNoticed));
        tests.Add(("linker: varyings are packed as the specification says", VaryingsArePacked));
        tests.Add(("limits: structures of thousands of fields and samplers are linked or refused at once", LargeStructuresAreHarmless));
    }

    /// <summary>Links a recorded program. Null if one of its shaders needs an extension that does not exist here.</summary>
    public static GlslProgram? Link(RecordedProgram program, bool keepsPrecision = false) =>
        program.Vertex.Extensions is null || program.Fragment.Extensions is null
            ? null
            : GlslFrontEnd.Link(
                ShaderCorpus.Translate(program.Vertex, keepsPrecision), ShaderCorpus.Translate(program.Fragment, keepsPrecision),
                Reading.ResourcesFor(program.Vertex.IsWebGL2, keepsPrecision), program.Request);

    /// <summary>Links two shaders that have no errors of their own.</summary>
    public static GlslProgram Link(string vertex, string fragment, GlslExtensions extensions = GlslExtensions.None) => Link(vertex, fragment, Reading.ChromiumResources, extensions);

    public static GlslProgram Link(string vertex, string fragment, GlslResources resources, GlslExtensions extensions = GlslExtensions.None, GlslLinkRequest? request = null) =>
        GlslFrontEnd.Link(Translate(GlslStage.Vertex, vertex, extensions, resources), Translate(GlslStage.Fragment, fragment, extensions, resources), resources, request);

    private static GlslTranslation Translate(GlslStage stage, string source, GlslExtensions extensions = GlslExtensions.None, GlslResources? resources = null)
    {
        GlslTranslation translation = GlslFrontEnd.Translate(stage, source, extensions, resources ?? Reading.ChromiumResources);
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

            foreach ((IEnumerable<string> actual, IReadOnlyList<string> expected) in new[]
            {
                (linked.Attributes.Select(Describe), program.Attributes),
                (linked.Uniforms.Select(uniform => Describe(uniform, linked.Blocks)), program.Uniforms),
                (linked.Blocks.Select(Describe), program.Blocks),
                (linked.CapturedVaryings.Select(Describe), program.Captured.Count > 0 ? program.Captured : [.. linked.CapturedVaryings.Select(Describe)]),
            })
            {
                if (FindDifference([.. actual], expected) is { } difference)
                    wrong.Add($"{program.Name}: {difference}");
            }

            foreach ((IReadOnlyList<GlslActiveVariable> variables, IReadOnlyDictionary<string, int> places) in new[] { (linked.Attributes, program.Places), (linked.Outputs, program.Outputs) })
            {
                foreach ((string name, int place) in places)
                {
                    if (PlaceOf(name, variables) is var own && own != place)
                        wrong.Add($"{program.Name}: '{name}' should be at {place}, and is at {own}");
                }
            }
        }

        AssertEx.IsTrue(count >= fewest, $"Only {count} programs have been linked.");
        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "programs are judged differently"));
    }

    /// <summary>Finds a variable or an element of an array, as <c>getAttribLocation</c> and <c>getFragDataLocation</c> do. Answers -1 if there is none.</summary>
    private static int PlaceOf(string name, IReadOnlyList<GlslActiveVariable> variables)
    {
        foreach (GlslActiveVariable variable in variables)
        {
            for (int i = 0; i < variable.Size; i++)
            {
                if (name == variable.Name.Replace("[0]", $"[{i}]", StringComparison.Ordinal) || (i == 0 && name + "[0]" == variable.Name))
                    return variable.Location!.Value + i;
            }
        }

        return -1;
    }

    private static string? FindDifference(string[] actual, IReadOnlyList<string> expected)
    {
        string[] missing = [.. expected.Except(actual)];
        string[] extra = [.. actual.Except(expected)];
        return missing.Length + extra.Length == 0 && actual.Length == expected.Count ? null : $"[{string.Join(", ", missing.Take(5))}] should be there, and [{string.Join(", ", extra.Take(5))}] should not";
    }

    public static string Describe(GlslActiveVariable variable) => $"{TypeNames[variable.Type]} {variable.Name} {variable.Size}";

    public static string Describe(GlslActiveVariable uniform, IReadOnlyList<GlslActiveBlock> blocks) => Describe(uniform) + (uniform.Place is not { } place
        ? ""
        : $" in {blocks[place.Block].Name} at {place.Offset} {place.ArrayStride} {place.MatrixStride}{(place.IsRowMajor ? " row_major" : "")}");

    public static string Describe(GlslActiveBlock block) => $"{block.Name} {block.Size}{(block.IsInVertexShader ? " vertex" : "")}{(block.IsInFragmentShader ? " fragment" : "")}";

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

    private static void MessagesOfEs300SayWhatIsWrong()
    {
        string blocks = string.Concat(Enumerable.Range(0, 15).Select(i => $"uniform B{i} {{ float a{i}; }}; "));
        foreach ((string vertex, string fragment, string use, string message) in new[]
        {
            ("", "in float a;", "a", "varying 'a' is not declared in the vertex shader"),
            ("flat out float a;", "in float a;", "a", "varying 'a' is flat in only one of the shaders"),
            ("flat out int a;", "flat in uint a;", "a", "varying 'a' is of type 'int' in the vertex shader and 'uint' in the fragment shader"),
            ("struct S { vec2 b; }; out S a;", "struct S { vec3 b; }; in S a;", "a.b.x", "varying 'a.b' is of type 'vec2' in the vertex shader and 'vec3' in the fragment shader"),
            ("out vec4 a[32];", "in vec4 a[32];", "a[0].x", "varying 'a' does not fit; the driver has room for 31 vectors"),
            ("uniform mat2x3 a;", "uniform mat3x2 a;", "0", "uniform 'a' is of type 'mat2x3' in the vertex shader and 'mat3x2' in the fragment shader"),
            ("", "uniform float a[4097];", "a[0]", "uniform 'a' does not fit; the driver has room for 4096 vectors in a fragment shader"),
            ("uniform B { float a; } b;", "uniform B { highp float a; };", "0", "uniform block 'B' has an instance name in only one of the shaders"),
            ("uniform B { float a; } b[2];", "uniform B { highp float a; } b[3];", "0", "uniform block 'B' is of type 'B[2]' in the vertex shader and 'B[3]' in the fragment shader"),
            ("uniform B { float a; };", "uniform B { float a; };", "0", "uniform block 'B.a' is highp in the vertex shader and mediump in the fragment shader"),
            ("uniform B { mat2 a; };", "uniform B { layout(row_major) highp mat2 a; };", "0", "uniform block 'B.a' is row_major in only one of the shaders"),

            // Chromium only compares this for matrices. It counts for everything in a block (WebGL 2.0, 6.28).
            ("uniform B { layout(row_major) float a; };", "uniform B { highp float a; };", "0", "uniform block 'B.a' is row_major in only one of the shaders"),
            ("uniform B { layout(row_major) vec2 a; };", "uniform B { layout(column_major) highp vec2 a; };", "0", "uniform block 'B.a' is row_major in only one of the shaders"),
            ("uniform B { float a; };", "uniform B { highp float a, b; };", "0", "uniform block 'B' has 1 fields in the vertex shader and 2 in the fragment shader"),
            ("uniform B { float a; };", "uniform highp float a;", "a", "uniform 'a' is in block 'B' in the vertex shader and in no block in the fragment shader"),
            ("uniform B { float a; };", "uniform C { highp float a; };", "a", "uniform 'a' is in block 'B' in the vertex shader and in block 'C' in the fragment shader"),
            ("", blocks, "0", "the fragment shader has 15 blocks of uniforms; the driver has room for 14"),
            ("", "uniform B { vec4 a[4096]; float b; };", "0", "uniform block 'B' takes 65540 bytes; the driver has room for 65536"),
            ("layout(location = 1) in mat2 a; layout(location = 2) in vec4 b;", "", "0", "attribute 'b' cannot be at 2, where 'a' is"),
            ("layout(location = 14) in mat3 a;", "", "0", "attribute 'a' does not fit at 14; the driver has 16 places"),
            ("layout(location = 3) in vec4 a; layout(location = 7) in vec4 b; layout(location = 11) in vec4 c; in mat4 d, e;", "", "0", "there is no place left for attribute 'e'"),
            ("in mat4 a, b, c, d; in float e;", "", "0", "the attributes need 17 places; the driver has 16"),
        })
        {
            GlslProgram program = LinkEs300(vertex, "", fragment, use);
            AssertEx.IsFalse(program.IsLinked, $"Expected a message for {vertex} and {fragment}");
            AssertEx.AreEqual(message, program.InfoLog);
        }

        foreach ((string captured, bool isSeparate, string message) in new[]
        {
            ("a a", false, "'a' cannot be captured twice"),
            ("b", false, "'b' cannot be captured, because it is an array"),
            ("b[1]", false, "'b[1]' cannot be captured, because it is part of an array"),
            ("s", false, "'s' cannot be captured, because it is a structure"),
            ("s.z gl_VertexID p", false, "'s.z' cannot be captured, because the vertex shader has no such output\n'gl_VertexID' cannot be captured, because the vertex shader has no such output\n'p' cannot be captured, because the vertex shader has no such output"),
            ("m", true, "'m' cannot be captured into a buffer of its own, because it has more than 4 components"),
            ("l0 l1 l2 l3 l4 l5 l6 l7 a", false, "132 components are to be captured; the driver has room for 128"),
        })
        {
            string list = string.Concat(Enumerable.Range(0, 8).Select(i => $"out mat4 l{i}; "));
            var request = new GlslLinkRequest { CapturedVaryings = captured.Split(' '), CapturesSeparately = isSeparate };
            string outputs = (captured.Contains("l7", StringComparison.Ordinal) ? list : "") + "in vec4 p; out vec4 a; out float b[2]; struct S { vec3 x; }; out S s; out mat2x3 m;";
            string log = LinkEs300(outputs, "gl_Position += p;", "", "0", request).InfoLog;
            AssertEx.IsTrue(log == message || log.StartsWith(message + "\n", StringComparison.Ordinal), $"Expected {message}, but got {log}");
        }

        GlslTranslation old = Translate(GlslStage.Vertex, "void main() { }", resources: Reading.ChromiumResourcesOfWebGL2), current = Translate(GlslStage.Fragment, "#version 300 es\nvoid main() { }", resources: Reading.ChromiumResourcesOfWebGL2);
        AssertEx.AreEqual("the two shaders are not written in the same version of the language", GlslFrontEnd.Link(old, current, Reading.ChromiumResourcesOfWebGL2).InfoLog);
    }

    /// <summary>Links two shaders in GLSL ES 3.00 that consist of little more than these declarations.</summary>
    /// <param name="use">A number that the fragment shader puts into its colour.</param>
    private static GlslProgram LinkEs300(string vertex, string statements, string fragment, string use, GlslLinkRequest? request = null) => Link(
        $"#version 300 es\n{vertex} void main() {{ gl_Position = vec4(0.0); {statements} }}",
        $"#version 300 es\nprecision mediump float; layout(location = 0) out vec4 color; {fragment} void main() {{ color = vec4({use}); }}",
        Reading.ChromiumResourcesOfWebGL2,
        request: request);

    private static void BlocksHaveTwoNames()
    {
        const string vertex = "struct Light { vec3 color; float power; }; uniform Room { Light lights[2]; bool __open; } room[2]; layout(row_major) uniform Shape { mat2x3 turn; float sizes[3]; };"
            + "in vec4 place; layout(location = 1) in mat2 texture; out vec4 passed; out Light shine; uniform float own;";
        GlslProgram program = LinkEs300(
            vertex, "gl_Position += place * texture[0].x * room[1].lights[0].power * own;", "layout(location = 2) out vec4 more[2]; layout(location = 1) out ivec2 __last; in highp vec4 passed;", "passed",
            new GlslLinkRequest { CapturedVaryings = ["shine.power", "gl_Position", "passed"], AttributeLocations = new Dictionary<string, uint> { ["place"] = 5, ["texture"] = 9 } });
        AssertEx.AreEqual("", program.InfoLog);
        AssertEx.AreEqual("place=attribute_place at 5, texture=attribute_texture at 1", string.Join(", ", program.Attributes.Select(variable => $"{variable.Name}={variable.DriverName} at {variable.Location}")));
        AssertEx.AreEqual("Room[0]=block_Room[0], Room[1]=block_Room[1], Shape=block_Shape", string.Join(", ", program.Blocks.Select(block => $"{block.Name}={block.DriverName}")));
        AssertEx.AreEqual("Room[0] 36 vertex, Room[1] 36 vertex, Shape 96", string.Join(", ", program.Blocks.Select(Describe)));
        AssertEx.AreEqual(
            "own=_own Room.lights[0].color=block_Room._lights[0]._color Room.lights[0].power=block_Room._lights[0]._power Room.lights[1].color=block_Room._lights[1]._color "
            + "Room.lights[1].power=block_Room._lights[1]._power Room.__open=block_Room._0_1_1open turn=_turn sizes[0]=_sizes[0]",
            string.Join(' ', program.Uniforms.Select(variable => $"{variable.Name}={variable.DriverName}")));
        AssertEx.AreEqual("mat2x3 turn 1 in Shape at 0 0 16 row_major, float sizes[0] 3 in Shape at 48 16 0", string.Join(", ", program.Uniforms.Where(variable => variable.Place?.Block == 2).Select(uniform => Describe(uniform, program.Blocks))));
        AssertEx.AreEqual("float shine.power 1, vec4 gl_Position 1, vec4 passed 1", string.Join(", ", program.CapturedVaryings.Select(Describe)));
        AssertEx.AreEqual("varying_shine._power gl_Position varying_passed", string.Join(' ', program.CapturedVaryings.Select(variable => variable.DriverName)));

        // The outputs that the shader never names are not there.
        AssertEx.AreEqual("color=output_color at 0", string.Join(", ", program.Outputs.Select(variable => $"{variable.Name}={variable.DriverName} at {variable.Location}")));
        program = LinkEs300("", "", "layout(location = 2) out vec4 more[2]; layout(location = 1) out highp ivec2 __last;", "(more[1].x = 1.0, __last.y = 3)");
        AssertEx.AreEqual("ivec2 __last 1 at 1, vec4 color 1 at 0, vec4 more[0] 2 at 2", string.Join(", ", program.Outputs.Select(variable => $"{Describe(variable)} at {variable.Location}").Order(StringComparer.Ordinal)));
        AssertEx.AreEqual(4, program.ColorOutputs);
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
            + "rooms[1].__open=_rooms[1]._0_1_1open sizes[0]=_sizes[0] gl_DepthRange.near=gl_DepthRange.near gl_DepthRange.far=gl_DepthRange.far gl_DepthRange.diff=gl_DepthRange.diff sky=_sky",
            Names(program.Uniforms));
        AssertEx.AreEqual("vec4 place 1, mat3 texture 1", string.Join(", ", program.Attributes.Select(Describe)));
        AssertEx.AreEqual("ivec2 sizes[0] 4", Describe(program.Uniforms.Single(variable => variable.Name.StartsWith("sizes", StringComparison.Ordinal))));

        // Every kind of sampler comes behind the other uniforms, wherever it is, and blocks come at the end.
        string[] kinds = ["sampler2D", "sampler3D", "samplerCube", "samplerCubeShadow", "sampler2DShadow", "sampler2DArray", "sampler2DArrayShadow",
            "isampler2D", "isampler3D", "isamplerCube", "isampler2DArray", "usampler2D", "usampler3D", "usamplerCube", "usampler2DArray"];
        foreach (string kind in kinds)
        {
            string at = kind switch { "sampler2D" or "isampler2D" or "usampler2D" => "vec2(0.0)", "samplerCubeShadow" or "sampler2DArrayShadow" => "vec4(0.0)", _ => "vec3(0.0)" };
            program = LinkEs300(
                $"struct S {{ highp {kind} first; float a; }}; uniform S s; uniform highp {kind} second; uniform Block {{ float last; }}; uniform float b;", $"gl_Position = vec4(s.a + b + last) + vec4(texture(s.first, {at})) + vec4(texture(second, {at}));", "uniform int c;", "c");
            AssertEx.AreEqual("s.a b c s.first second last", string.Join(' ', program.Uniforms.Select(uniform => uniform.Name)), program.InfoLog);
        }

        static string Names(IEnumerable<GlslActiveVariable> variables) => string.Join(' ', variables.Select(variable => $"{variable.Name}={variable.DriverName}"));
    }

    private static void SamplersOfTwoPrecisionsFit()
    {
        const string body = "void main() { gl_Position = texture2D(s.a, vec2(0.0)) + texture2D(b, vec2(0.0)); }";
        foreach (bool keepsPrecision in new[] { true, false })
        {
            GlslResources resources = Reading.ResourcesFor(isWebGL2: false, keepsPrecision);
            GlslTranslation TranslateBody(GlslStage stage, string head) =>
                Translate(stage, head + (stage == GlslStage.Vertex ? body : body.Replace("gl_Position", "gl_FragColor")), resources: resources);
            bool HasBoth(GlslProgram program, GlslTranslation vertex, GlslTranslation fragment) =>
                ReferenceEquals(program.VertexSource, vertex.DriverSource) && ReferenceEquals(program.FragmentSource, fragment.DriverSource);
            GlslTranslation vertex = TranslateBody(GlslStage.Vertex, "struct S { sampler2D a; }; uniform S s; uniform sampler2D b; ");
            GlslTranslation alike = TranslateBody(GlslStage.Fragment, "struct S { sampler2D a; }; uniform S s; uniform sampler2D b; ");
            AssertEx.IsTrue(HasBoth(GlslFrontEnd.Link(vertex, alike, resources), vertex, alike), "Usually the driver has these shaders already.");

            foreach (string other in new[] { "struct S { mediump sampler2D a; }; uniform S s; uniform sampler2D b; ", "struct S { sampler2D a; }; uniform S s; uniform highp sampler2D b; " })
            {
                GlslTranslation fragment = TranslateBody(GlslStage.Fragment, other);
                GlslProgram program = GlslFrontEnd.Link(vertex, fragment, resources);
                AssertEx.IsTrue(program.IsLinked, program.InfoLog);
                AssertEx.AreEqual(!keepsPrecision, HasBoth(program, vertex, fragment), "Only a driver that sees the precisions needs other shaders.");
                foreach (string source in new[] { program.VertexSource, program.FragmentSource })
                    AssertEx.IsTrue(source.Contains("  highp sampler2D _a;", StringComparison.Ordinal) && source.Contains("uniform highp sampler2D _b;", StringComparison.Ordinal), source);
            }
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

    /// <summary>What stands for gl_DrawID is a uniform of the layer. Pages do not get to see it, and it is only there if a shader uses it.</summary>
    private static void DrawsHaveNumbers()
    {
        const string enable = "#extension GL_ANGLE_multi_draw : enable\n";
        foreach ((string vertex, string? name) in new[]
        {
            (enable + "uniform float draw; void main() { gl_Position = vec4(float(gl_DrawID) + draw); }", "draw"), (enable + "uniform float draw; void main() { gl_Position = vec4(draw); }", null),
            (enable + "uniform float draw; void main() { gl_Position = vec4(draw); if (false) gl_Position.x = float(gl_DrawID); }", null),
        })
        {
            GlslProgram program = Link(vertex, "void main() { }", GlslExtensions.MultiDraw);
            AssertEx.AreEqual(name, program.DrawNumber, vertex);
            AssertEx.AreEqual("draw", string.Join(' ', program.Uniforms.Select(uniform => uniform.Name)), vertex);
            AssertEx.AreEqual(name is not null, program.VertexSource.Contains("uniform highp int draw;\n", StringComparison.Ordinal), program.VertexSource);
        }
    }

    /// <summary>
    /// Only for desktop OpenGL, and only if a shader says how large its points are. The positions are final when the page's own
    /// <c>main</c> is done, wherever it returns.
    /// </summary>
    private static void PointsBecomeSmaller()
    {
        const string statement = "gl_Position.xy -= gl_Position.xy * shrink;\n}\n";
        foreach (bool dropsPoints in new[] { true, false })
        {
            GlslResources resources = Reading.ResourcesFor(isWebGL2: false) with { DropsPoints = dropsPoints };
            foreach ((string body, bool hasSize) in new[]
            {
                ("gl_Position = vec4(shrink); gl_PointSize = 9.0;", true), ("gl_Position = vec4(shrink); if (shrink > 1.0) return; gl_PointSize = 9.0;", true), ("gl_Position = vec4(shrink);", false),
                ("gl_Position = vec4(shrink); if (false) gl_PointSize = 9.0;", false),
            })
            {
                string vertex = $"uniform float shrink; void main() {{ {body} }}";
                GlslProgram program = Link(vertex, "void main() { }", resources);
                AssertEx.AreEqual("", program.InfoLog);
                bool shrinks = dropsPoints && hasSize;
                AssertEx.AreEqual(shrinks ? "shrink" : null, program.PointShrink, vertex);
                AssertEx.AreEqual("shrink", string.Join(' ', program.Uniforms.Select(uniform => uniform.Name)), vertex);
                AssertEx.AreEqual(shrinks, program.VertexSource.Contains("uniform highp vec2 shrink;\n", StringComparison.Ordinal), program.VertexSource);
                AssertEx.AreEqual(shrinks, program.VertexSource.EndsWith(statement, StringComparison.Ordinal), program.VertexSource);
            }
        }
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
        for (int i = 0; i < 4000; i++)
            many.Append($"varying vec4 a{i}; ");
        many.Append("void main() { gl_FragColor = vec4(0.0); ");
        for (int i = 0; i < 4000; i++)
            many.Append($"gl_FragColor += a{i}; ");
        AssertEx.AreEqual(100, Link(vertex, many.Append('}').ToString()).InfoLog.Split('\n').Length);
    }
}
