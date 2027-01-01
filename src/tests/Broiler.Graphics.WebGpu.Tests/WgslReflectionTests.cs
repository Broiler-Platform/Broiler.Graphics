using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What a shader module tells about its entry points, so that the rest of a pipeline can be compared with them.</summary>
internal static class WgslReflectionTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("an entry point tells what it gets, gives and uses", EntryPointsTellWhatTheyUse));
        tests.Add(("each type of texture and sampler is told as what it is", TexturesAreToldAsTheyAre));
        tests.Add(("a buffer has to be as large as its type, with one element of an array without a size", BuffersHaveLeastSizes));
        tests.Add(("a view needs room in its buffer, wherever a function gets the buffer from", ViewsNeedRoom));
        tests.Add(("textures and samplers are followed to where they meet", SamplersAreFollowed));
        tests.Add(("of the immediate data, only the gaps do not have to be set", GapsDoNotMatter));
        tests.Add(("a module is read with the features of its device", ModulesAreReadWithFeatures));
        tests.Add(("the time for what an entry point tells grows with the length of a module, and not faster", LongModulesAreTold));
    }

    /// <summary>Reads a module that is right, and gives its only entry point.</summary>
    private static ShaderEntryPoint ReadEntryPoint(string source)
    {
        TestModules.Add(source);
        ShaderModule module = ShaderModule.Read(source, (Extensions)~0);
        Check.Equal("", string.Join(" ", module.Problems), $"What is wrong with {source}");
        return module.EntryPoints.Single();
    }

    /// <summary>Writes down all that an entry point tells, one thing in each line.</summary>
    private static string Describe(ShaderEntryPoint entry) => string.Join("\n",
    [
        $"{entry.Stage} {entry.Name}",
        .. entry.Inputs.Select(value => $"gets {Describe(value)}"),
        .. entry.Outputs.Select(value => $"gives {Describe(value)}"),
        .. entry.Resources.Select(resource => $"uses {resource.Group}/{resource.Binding} {resource.Name}: {Describe(resource)}"),
        .. entry.SamplerUses.Select(use => $"reads {use.Texture.Name} with {use.Sampler.Name}"),
        .. entry.Constants.Select(constant => $"{(constant.HasDefault ? "takes" : "needs")} {constant.Key}{(constant.Key == constant.Name ? "" : $" for {constant.Name}")}: {constant.Scalar}"),
        .. entry.ImmediateSize == 0 ? Array.Empty<string>() : [$"needs {entry.ImmediateSize} bytes of immediate data"],
    ]);

    private static string Describe(ShaderValue value)
    {
        string place = value switch
        {
            { Location: { } location, BuiltIn: null } => $"{location}{(value.BlendSource is { } source ? $" from source {source}" : "")}, {value.Interpolation} {value.Sampling}",
            { Location: null, BuiltIn: { } builtIn, BlendSource: null } => builtIn,
            _ => "nothing or too much",
        };
        return $"{value.Name ?? "a result"}: {value.Count} {value.Scalar} at {place}";
    }

    private static string Describe(ShaderResource resource) => resource switch
    {
        ShaderBuffer buffer => $"{(buffer.IsUniform ? "uniform" : "storage")}{(buffer.CanWrite ? " to write" : "")} with {buffer.MinBindingSize} bytes",
        ShaderSampler sampler => sampler.IsComparison ? "sampler that compares" : "sampler",
        ShaderTexture texture => $"{texture.Dimension} {(texture.IsMultisampled ? "multisampled " : "")}{(texture.IsDepth ? "depth " : "")}{texture.Scalar}",
        ShaderStorageTexture texture => $"{texture.Dimension} {texture.Format} for {texture.Access}",
        ShaderExternalTexture => "external",
        _ => "something else",
    };

    private static void EntryPointsTellWhatTheyUse()
    {
        (string Source, string Expected)[] modules =
        [
            // Nothing at all.
            ("@compute @workgroup_size(1) fn main() { }", "Compute main"),
            ("@fragment fn empty() { }", "Fragment empty"),

            // Buffers, in the order of their places and not of the source. What nobody gets to is not there.
            ("""
             struct Particle { position : vec3f, speed : f32 }
             @group(1) @binding(0) var<storage, read_write> particles : array<Particle>;
             @group(0) @binding(7) var<uniform> time : f32;
             @group(0) @binding(2) var<storage> forces : array<vec4f, 3>;
             @group(0) @binding(3) var<storage> nobody : array<f32>;
             override count = 8; @id(7) override scale : f32; override other : bool;
             var<workgroup> shared_sum : atomic<u32>;
             fn move_all(by : f32) { particles[0].position += forces[1].xyz * by; }
             fn nobody_calls_this() { _ = nobody[0]; _ = other; }
             @compute @workgroup_size(count) fn main(@builtin(global_invocation_id) id : vec3u, @builtin(local_invocation_index) index : u32) { move_all(time * scale); _ = atomicLoad(&shared_sum); }
             """,
             """
             Compute main
             gets id: 3 U32 at global_invocation_id
             gets index: 1 U32 at local_invocation_index
             uses 0/2 forces: storage with 48 bytes
             uses 0/7 time: uniform with 4 bytes
             uses 1/0 particles: storage to write with 16 bytes
             takes count: I32
             needs 7 for scale: F32
             """),

            // It does not matter whether the shader gets there, or whether something is done with it.
            ("@group(0) @binding(0) var<uniform> a : u32; @group(0) @binding(1) var<storage> b : u32; @group(0) @binding(2) var c : sampler; @fragment fn main() { if false { _ = a; } return; _ = &b; let unused = c; }",
             """
             Fragment main
             uses 0/0 a: uniform with 4 bytes
             uses 0/1 b: storage with 4 bytes
             uses 0/2 c: sampler
             """),

            // A vertex shader with attributes, and with what it gives to the next stage.
            ("""
             struct Result { @builtin(position) place : vec4f, @location(0) color : vec3f, @location(5) @interpolate(flat) number : u32, @location(2) @interpolate(linear, sample) weight : f32, @location(3) @interpolate(flat, either) kind : vec2i, @location(4) @interpolate(perspective, centroid) near : vec4f }
             @vertex fn main(@location(1) position : vec2f, @builtin(vertex_index) vertex : u32, @builtin(instance_index) instance : u32, @location(0) color : vec4f) -> Result { return Result(); }
             """,
             """
             Vertex main
             gets position: 2 F32 at 1, Perspective Center
             gets vertex: 1 U32 at vertex_index
             gets instance: 1 U32 at instance_index
             gets color: 4 F32 at 0, Perspective Center
             gives place: 4 F32 at position
             gives color: 3 F32 at 0, Perspective Center
             gives number: 1 U32 at 5, Flat First
             gives weight: 1 F32 at 2, Linear Sample
             gives kind: 2 I32 at 3, Flat Either
             gives near: 4 F32 at 4, Perspective Centroid
             """),
            ("enable clip_distances; struct Result { @builtin(position) place : vec4f, @builtin(clip_distances) distances : array<f32, 5> } @vertex fn main() -> Result { return Result(); }",
             """
             Vertex main
             gives place: 4 F32 at position
             gives distances: 5 F32 at clip_distances
             """),

            // A fragment shader, whose inputs are in a structure and beside it.
            ("""
             enable f16; struct Inputs { @location(0) color : vec4h, @builtin(front_facing) front : bool }
             struct Outputs { @location(0) color : vec4f, @location(3) number : vec2u, @builtin(frag_depth) depth : f32, @builtin(sample_mask) samples : u32 }
             @fragment fn main(inputs : Inputs, @builtin(position) place : vec4f, @location(1) @interpolate(flat) number : i32) -> Outputs { return Outputs(); }
             """,
             """
             Fragment main
             gets color: 4 F16 at 0, Perspective Center
             gets front: 1 Bool at front_facing
             gets place: 4 F32 at position
             gets number: 1 I32 at 1, Flat First
             gives color: 4 F32 at 0, Perspective Center
             gives number: 2 U32 at 3, Perspective Center
             gives depth: 1 F32 at frag_depth
             gives samples: 1 U32 at sample_mask
             """),
            ("@fragment fn main() -> @location(2) vec4f { return vec4f(); }", "Fragment main\ngives a result: 4 F32 at 2, Perspective Center"),
            ("@vertex fn main() -> @builtin(position) vec4f { return vec4f(); }", "Vertex main\ngives a result: 4 F32 at position"),
            ("enable dual_source_blending; struct Colors { @location(0) @blend_src(1) second : vec4f, @location(0) @blend_src(0) first : vec4f } @fragment fn main() -> Colors { return Colors(); }",
             """
             Fragment main
             gives second: 4 F32 at 0 from source 1, Perspective Center
             gives first: 4 F32 at 0 from source 0, Perspective Center
             """),

            // The constants of the example in the specification. Some count although only other constants, types or variables need them.
            ("""
             @id(0) override has_point_light : bool = true; @id(1200) override specular_param : f32 = 2.3; @id(1300) override gain : f32;
             override width : f32 = 0.0; override depth : f32; override height = 2 * depth;
             @fragment fn main() { if has_point_light { _ = specular_param * gain; } _ = width * height; }
             """,
             """
             Fragment main
             takes 0 for has_point_light: Bool
             takes 1200 for specular_param: F32
             needs 1300 for gain: F32
             takes width: F32
             needs depth: F32
             takes height: F32
             """),
            ("override b = a; override a = 1; @fragment fn main() { _ = b; }", "Fragment main\ntakes b: I32\ntakes a: I32"),
            ("override a : u32; override b : i32; override c : u32; override d : f32 = 1; override e : bool; alias numbers = array<f32, a>; var<workgroup> cells : numbers; var<private> start = b; fn take(p : ptr<workgroup, numbers>) -> f32 { return p[start]; } @compute @workgroup_size(c) fn main() { _ = take(&cells); }",
             """
             Compute main
             needs a: U32
             needs b: I32
             needs c: U32
             """),
            ("struct Push { color : vec3f, scale : f32 } var<immediate> push : Push; @fragment fn main() -> @location(0) vec4f { return vec4f(push.color * push.scale, 1); }",
             """
             Fragment main
             gives a result: 4 F32 at 0, Perspective Center
             needs 16 bytes of immediate data
             """),
        ];
        foreach ((string source, string expected) in modules)
            Check.Equal(expected.ReplaceLineEndings("\n"), Describe(ReadEntryPoint(source)), $"What an entry point tells of {source}");

        // Each entry point tells only what is its own.
        ShaderModule several = ShaderModule.Read("@group(0) @binding(0) var<uniform> a : f32; @group(0) @binding(0) var<uniform> b : vec2f; override c = 1; fn f() { _ = b; } @vertex fn first() -> @builtin(position) vec4f { return vec4f(a); } @fragment fn second() { f(); } @compute @workgroup_size(c) fn third() { }", (Extensions)~0);
        Check.Equal("Vertex first\ngives a result: 4 F32 at position\nuses 0/0 a: uniform with 4 bytes\n\nFragment second\nuses 0/0 b: uniform with 8 bytes\n\nCompute third\ntakes c: I32", string.Join("\n\n", several.EntryPoints.Select(Describe)), "What three entry points tell");
    }

    private static void TexturesAreToldAsTheyAre()
    {
        foreach ((string type, string expected) in new[]
                 {
                     ("sampler", "sampler"), ("sampler_comparison", "sampler that compares"), ("texture_external", "external"), ("texture_1d<f32>", "D1 F32"), ("texture_2d<f32>", "D2 F32"), ("texture_2d<i32>", "D2 I32"), ("texture_2d_array<u32>", "D2Array U32"),
                     ("texture_3d<f32>", "D3 F32"), ("texture_cube<f32>", "Cube F32"), ("texture_cube_array<i32>", "CubeArray I32"), ("texture_multisampled_2d<f32>", "D2 multisampled F32"), ("texture_multisampled_2d<u32>", "D2 multisampled U32"),
                     ("texture_depth_2d", "D2 depth F32"), ("texture_depth_2d_array", "D2Array depth F32"), ("texture_depth_cube", "Cube depth F32"), ("texture_depth_cube_array", "CubeArray depth F32"), ("texture_depth_multisampled_2d", "D2 multisampled depth F32"),
                     ("texture_storage_1d<r32float, read_write>", "D1 r32float for ReadWrite"), ("texture_storage_2d<rgba8unorm, write>", "D2 rgba8unorm for Write"), ("texture_storage_2d_array<rgba16uint, read>", "D2Array rgba16uint for Read"), ("texture_storage_3d<bgra8unorm, write>", "D3 bgra8unorm for Write"),
                 })
        {
            Check.Equal($"Fragment main\nuses 3/4294967295 a: {expected}", Describe(ReadEntryPoint($"@group(3) @binding(4294967295u) var a : {type}; @fragment fn main() {{ _ = a; }}")), $"What is told of {type}");
        }
    }

    private static void BuffersHaveLeastSizes()
    {
        const string structures = "enable f16; struct small { a : vec3f } struct wide { @size(64) a : u32 } struct open { a : u32, b : array<vec3f> } struct tail { a : vec4f, b : f32, c : array<u32> } struct halves { a : vec3h, b : array<f16> } struct atoms { a : atomic<u32>, b : array<atomic<i32>> }";
        foreach ((string type, int size) in new[]
                 {
                     ("f32", 4), ("f16", 2), ("vec3f", 12), ("vec3h", 6), ("mat3x3f", 48), ("array<vec3f, 2>", 32), ("small", 16), ("wide", 64), ("buffer<48>", 48),

                     // Here, the size of the buffer decides how many elements there are. The size of a structure is always a multiple of its alignment.
                     ("array<f32>", 4), ("array<vec3f>", 16), ("array<mat4x4f>", 64), ("array<wide>", 64), ("array<vec3h>", 8), ("open", 32), ("tail", 32), ("halves", 8), ("buffer", 0),
                 })
        {
            Check.Equal($"Fragment main\nuses 0/0 a: storage with {size} bytes", Describe(ReadEntryPoint($"{structures} @group(0) @binding(0) var<storage> a : {type}; @fragment fn main() {{ _ = &a; }}")), $"How large a buffer has to be for {type}");
        }

        Check.Equal("Fragment main\nuses 0/0 a: storage to write with 8 bytes", Describe(ReadEntryPoint($"{structures} @group(0) @binding(0) var<storage, read_write> a : atoms; @fragment fn main() {{ _ = &a; }}")), "How large a buffer has to be for atomics");
    }

    private static void ViewsNeedRoom()
    {
        const string header = "struct tail { a : vec4f, c : array<u32> } @group(0) @binding(0) var<storage> a : buffer; @group(0) @binding(1) var<storage> b : buffer; override o = 64;";
        const string functions = "fn look(p : ptr<storage, buffer>) { _ = bufferView<vec4f>(p, 0); } fn swap(p : ptr<storage, buffer>, q : ptr<storage, buffer>, r : i32) { look(q); _ = bufferView<u32>(p, 0); } fn never(p : ptr<storage, buffer>) { _ = bufferView<mat4x4f>(p, 0); _ = bufferView<mat4x4f>(&a, 0); }";
        foreach ((string body, int first, int second) in new[]
                 {
                     // Where a view begins does not count, and neither does how long it is.
                     ("_ = bufferView<vec3f>(&a, 0); _ = &b;", 12, 0), ("_ = bufferView<vec3f>(&a, 64); _ = &b;", 12, 0), ("_ = bufferView<u32>(&a, o); _ = &b;", 4, 0), ("_ = bufferArrayView<array<vec3f>>(&a, 0, 64); _ = bufferArrayView<tail>(&b, 32, 24);", 16, 20), ("_ = bufferLength(&a); _ = bufferView<tail>(&b, 0);", 0, 20),

                     // The largest view counts.
                     ("_ = bufferView<u32>(&a, 0); _ = bufferView<mat2x2f>(&a, 0); _ = bufferView<vec2f>(&a, 0); _ = &b;", 16, 0),

                     // Functions get a pointer, and hand it on.
                     ("look(&a); _ = &b;", 16, 0), ("swap(&a, &b, 1);", 4, 16), ("swap(&b, &a, 1);", 16, 4), ("swap(&a, &a, 1); _ = &b;", 16, 0), ("let p = &a; let q = p; look(q); let r = &b; _ = bufferView<vec2u>(&(*r), 0);", 16, 8),
                 })
        {
            Check.Equal($"{first} {second}", string.Join(" ", ReadEntryPoint($"{header} {functions} @fragment fn main() {{ {body} }}").Resources.Cast<ShaderBuffer>().Select(buffer => buffer.MinBindingSize)), $"How large both buffers have to be for {body}");
        }
    }

    private static void SamplersAreFollowed()
    {
        const string header = """
            @group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var u : texture_2d<f32>; @group(0) @binding(2) var d : texture_depth_2d; @group(0) @binding(3) var n : texture_2d<u32>; @group(0) @binding(4) var x : texture_external;
            @group(1) @binding(0) var s : sampler; @group(1) @binding(1) var r : sampler; @group(1) @binding(2) var c : sampler_comparison;
            fn both(a : texture_2d<f32>, b : sampler) { _ = textureSample(a, b, vec2f()); }
            fn swapped(b : sampler, i : i32, a : texture_2d<f32>) { both(a, b); }
            fn with_s(a : texture_2d<f32>) { _ = textureSample(a, s, vec2f()); }
            fn with_t(b : sampler) { both(t, b); }
            fn three(a : texture_2d<f32>, b : texture_2d<f32>, p : sampler, q : sampler) { both(a, p); both(b, q); with_s(b); }
            fn never() { _ = textureSample(u, r, vec2f()); }
            """;
        foreach ((string body, string expected) in new[]
                 {
                     // Every function that takes both.
                     ("_ = textureSample(t, s, vec2f()); _ = textureSampleBias(u, r, vec2f(), 0);", "ts ur"), ("_ = textureSampleLevel(t, r, vec2f(), 0); _ = textureSampleGrad(t, s, vec2f(), vec2f(), vec2f());", "ts tr"), ("_ = textureGather(0, n, s, vec2f()); _ = textureGather(d, r, vec2f());", "dr ns"),
                     ("_ = textureSampleCompare(d, c, vec2f(), 0);", "dc"), ("_ = textureSampleCompareLevel(d, c, vec2f(), 0); _ = textureGatherCompare(d, c, vec2f(), 0);", "dc"), ("_ = textureSampleBaseClampToEdge(x, s, vec2f()); _ = textureSampleBaseClampToEdge(t, s, vec2f());", "ts xs"),

                     // Without a sampler, a texture meets none, even if both are there.
                     ("_ = textureLoad(t, vec2u(), 0); _ = textureDimensions(u); _ = s; _ = d;", ""),

                     // Constants stand for what they are made of.
                     ("let a = t; let b = a; let p = r; _ = textureSample(b, p, vec2f());", "tr"),

                     // Functions can get one of them or both, in any order, and hand them on.
                     ("both(t, r);", "tr"), ("swapped(s, 1, u);", "us"), ("with_s(u);", "us"), ("with_t(r);", "tr"), ("three(t, u, s, r);", "ts us ur"), ("three(u, t, r, r); both(t, s);", "ts tr ur"), ("let a = u; swapped(r, 1, a);", "ur"), ("for (var i = 0; i < 1; i++) { if i > 0 { both(u, s); } }", "us"),
                 })
        {
            // Nobody asks here whether all invocations get to a call.
            string source = $"diagnostic(off, derivative_uniformity); {header} @fragment fn main() {{ {body} }}";
            Check.Equal(expected, string.Join(" ", ReadEntryPoint(source).SamplerUses.Select(use => use.Texture.Name + use.Sampler.Name)), $"What meets in {body}");
        }
    }

    private static void GapsDoNotMatter()
    {
        foreach ((string type, string expected) in new[]
                 {
                     // One digit for each four bytes.
                     ("u32", "1"), ("vec3f", "111"), ("mat2x3f", "1110111"), ("mat3x2f", "111111"), ("f16", "1"), ("vec3h", "11"), ("mat2x3h", "1111"), ("mat4x4f", "1111111111111111"), ("struct s { a : vec3f, b : f32 }", "1111"), ("struct s { a : vec2f, b : vec4f }", "11001111"), ("struct s { a : f32, b : vec3f }", "10001110"),
                     ("struct s { @size(12) a : f32, b : f32 }", "1001"), ("struct s { @size(6) a : f32, b : f16 }", "11"), ("struct s { a : f16, @align(8) b : f16, c : f16 }", "1010"), ("struct s { a : f32, @align(16) b : f16, @size(6) c : f16, d : f16 }", "10001010"), ("struct t { a : f32, b : vec2f } struct s { a : t, b : t, c : f32 }", "1011101110"), ("struct s { a : mat2x3f, b : f32 }", "111011101000"),
                 })
        {
            string source = type.Contains('{') ? $"{type} var<immediate> i : s;" : $"var<immediate> i : {type};";
            ShaderEntryPoint entry = ReadEntryPoint($"enable f16; {source} @fragment fn main() {{ _ = i; }}");

            // A type can have a gap at its end, and this counts for the size.
            Check.Equal(expected, string.Concat(Enumerable.Range(0, (int)entry.ImmediateSize / 4).Select(slot => entry.UsesImmediate((uint)slot) ? '1' : '0')).PadRight(expected.Length, '0')[..expected.Length], $"What has to be set for {type}");
            Check.Equal((0u, false, false, false), (entry.ImmediateSize % 4, entry.UsesImmediate(entry.ImmediateSize / 4), entry.UsesImmediate(1u << 30), entry.UsesImmediate(uint.MaxValue)), $"What is behind {type}");
        }

        foreach ((string type, uint size) in new[] { ("f16", 4u), ("vec3h", 8u), ("mat2x3f", 32u), ("struct s { a : f32, b : vec3f }", 32u), ("struct s { @size(12) a : f32, b : f32 }", 16u) })
            Check.Equal(size, ReadEntryPoint($"enable f16; {(type.Contains('{') ? $"{type} var<immediate> i : s;" : $"var<immediate> i : {type};")} @fragment fn main() {{ _ = i; }}").ImmediateSize, $"How many bytes {type} needs");
        ShaderEntryPoint without = ReadEntryPoint("var<immediate> i : u32; @fragment fn main() { }");
        Check.Equal((0u, false), (without.ImmediateSize, without.UsesImmediate(0)), "What a shader needs that does not use the immediate data");
    }

    private static void ModulesAreReadWithFeatures()
    {
        // A device gives the names of its features, and each of them lets a module enable something.
        (string Feature, string Extension)[] features =
        [
            ("shader-f16", "f16"), ("clip-distances", "clip_distances"), ("dual-source-blending", "dual_source_blending"), ("subgroups", "subgroups"), ("primitive-index", "primitive_index"), ("subgroup-size-control", "subgroup_size_control"), ("atomic-vec2u-min-max", "atomic_vec2u_min_max"),
        ];
        foreach ((string feature, string extension) in features)
        {
            string source = $"enable {extension}; @fragment fn main() {{ }}";
            ShaderModule with = ShaderModule.Read(source, ["float32-filterable", feature]), without = ShaderModule.Read(source, [.. features.Select(other => other.Feature).Where(other => other != feature), "nonsense"]);
            Check.Equal((true, 0, 1), (with.IsValid, with.Problems.Count, with.EntryPoints.Count), $"Whether a module can enable {extension} with {feature}, its problems and its entry points");
            Check.Equal((false, 1, 0), (without.IsValid, without.Problems.Count, without.EntryPoints.Count), $"Whether a module can enable {extension} without {feature}, its problems and its entry points");
        }

        ShaderModule all = ShaderModule.Read($"enable {string.Join(", ", features.Select(feature => feature.Extension))}; @fragment fn main() {{ }}", features.Select(feature => feature.Feature));
        Check.Equal((true, 0), (all.IsValid, all.Problems.Count), "Whether a module can enable everything with all features, and its problems");

        // All checks run, and a warning is no error.
        ShaderModule warned = ShaderModule.Read("diagnostic(warning, derivative_uniformity); @fragment fn main(@location(0) a : f32) { if a > 0 { _ = dpdx(a); } }", []);
        Check.Equal((true, 1, Severity.Warning, 1), (warned.IsValid, warned.Problems.Count, warned.Problems[0].Severity, warned.EntryPoints.Count), "What a module with a warning is");
        foreach (string wrong in new[] { "fn", "fn f() { a; }", "const a = b; const b = a;", "const a = 1u + 1i;", "fn f() -> i32 { }", "fn f(a : ptr<function, i32>, b : ptr<function, i32>) { *a = *b; } fn g() { var x = 1; f(&x, &x); }", "@vertex fn main() { }", "var<workgroup> w : i32; @fragment fn main() { _ = w; }", "@fragment fn main(@location(0) a : f32) { if a > 0 { _ = dpdx(a); } }" })
        {
            ShaderModule module = ShaderModule.Read(wrong, []);
            Check.Equal((false, 1, 0), (module.IsValid, module.Problems.Count, module.EntryPoints.Count), $"Whether this is right, its problems and its entry points: {wrong}");
        }

        Check.Throws<ArgumentNullException>(() => ShaderModule.Read(null!, []), "A module without a source");
        Check.Throws<ArgumentNullException>(() => ShaderModule.Read("", (IEnumerable<string>)null!), "A device without features");
        Check.Equal((true, "", 0), (ShaderModule.Read("", []).IsValid, ShaderModule.Read("", []).Source, ShaderModule.Read("", []).EntryPoints.Count), "An empty module");
    }

    private static void LongModulesAreTold()
    {
        const int length = 5_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = Stopwatch.StartNew();
        (string Source, int Resources, int Uses)[] modules =
        [
            // Long chains of constants, and each of them is used.
            ($"@group(0) @binding(0) var<storage> b : buffer; @group(0) @binding(1) var t : texture_2d<f32>; @group(0) @binding(2) var s : sampler; @fragment fn main() {{ let p0 = &b; let t0 = t; {Write(length, i => $"let p{i + 1} = p{i}; let t{i + 1} = t{i}; _ = bufferView<u32>(p{i}, 0); _ = textureSample(t{i}, s, vec2f());")} }}", 3, 1),

            // Long chains of functions.
            ($"@group(0) @binding(0) var<storage> b : buffer; @group(0) @binding(1) var t : texture_2d<f32>; @group(0) @binding(2) var s : sampler; fn g0(p : ptr<storage, buffer>, t : texture_2d<f32>, s : sampler) {{ _ = bufferView<u32>(p, 0); _ = textureSample(t, s, vec2f()); }} {Write(length, i => $"fn g{i + 1}(p : ptr<storage, buffer>, t : texture_2d<f32>, s : sampler) {{ g{i}(p, t, s); g{i}(p, t, s); }}")} @fragment fn main() {{ g{length}(&b, t, s); }}", 3, 1),

            // Many resources, and many entry points that use all of them.
            ($"{Write(length, i => $"@group(0) @binding({i}) var<storage> b{i} : u32;")} fn f() {{ {Write(length, i => $"_ = b{i};")} }} {Write(length, i => $"@fragment fn e{i}() {{ f(); }}")}", length, 0),
        ];
        foreach ((string source, int resources, int uses) in modules)
        {
            ShaderModule module = ShaderModule.Read(source, []);
            Check.Equal("", string.Join(" ", module.Problems.Take(1)), $"What is wrong with \"{source[..80]}…\"");
            Check.Equal((resources, uses), (module.EntryPoints[^1].Resources.Count, module.EntryPoints[^1].SamplerUses.Count), $"How many resources there are in \"{source[..80]}…\", and how many textures meet a sampler");
        }

        // So many bytes are possible in a few lines. Nobody may go through all of them.
        ShaderEntryPoint large = ReadEntryPoint($"struct s0 {{ a : u32 }} {Write(28, i => $"struct s{i + 1} {{ a : s{i}, b : s{i} }}")} var<immediate> i : s28; @fragment fn main() {{ _ = &i; }}");
        Check.Equal((1u << 30, true, true, false), (large.ImmediateSize, large.UsesImmediate(0), large.UsesImmediate((1u << 28) - 1), large.UsesImmediate(1u << 28)), "How many immediate data there are, and what has to be set of them");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
    }
}
