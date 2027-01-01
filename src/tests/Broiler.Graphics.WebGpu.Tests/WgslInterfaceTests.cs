using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What links a shader with the rest of a pipeline: its inputs and outputs, its resources, and the constants that a pipeline can set.</summary>
internal static class WgslInterfaceTests
{
    private const string NeedsFlat = "Whole numbers cannot be interpolated. Between two stages, they need '@interpolate(flat)'.", NeedsPosition = "A vertex shader has to return '@builtin(position)'.",
        Pair = "With '@blend_src', a structure has two members with '@location', and no others: '@location(0) @blend_src(0)' and '@location(0) @blend_src(1)', both of the same type.";

    /// <summary>Every built-in value with its type, the stages that get it, those that give it, and what has to be enabled for it.</summary>
    private static readonly (string Name, string Type, string Inputs, string Outputs, string Extension)[] Values =
    [
        ("vertex_index", "u32", "vertex", "", ""), ("instance_index", "u32", "vertex", "", ""), ("clip_distances", "array<f32, 8>", "", "vertex", "clip_distances"), ("position", "vec4<f32>", "fragment", "vertex", ""), ("front_facing", "bool", "fragment", "", ""),
        ("frag_depth", "f32", "", "fragment", ""), ("primitive_index", "u32", "fragment", "", "primitive_index"), ("sample_index", "u32", "fragment", "", ""), ("sample_mask", "u32", "fragment", "fragment", ""), ("local_invocation_id", "vec3<u32>", "compute", "", ""),
        ("local_invocation_index", "u32", "compute", "", ""), ("global_invocation_id", "vec3<u32>", "compute", "", ""), ("global_invocation_index", "u32", "compute", "", ""), ("workgroup_id", "vec3<u32>", "compute", "", ""), ("workgroup_index", "u32", "compute", "", ""),
        ("num_workgroups", "vec3<u32>", "compute", "", ""), ("subgroup_invocation_id", "u32", "fragment compute", "", "subgroups"), ("subgroup_size", "u32", "fragment compute", "", "subgroups"), ("subgroup_id", "u32", "compute", "", "subgroups"), ("num_subgroups", "u32", "compute", "", "subgroups"),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("an attribute has the values that it can have, and no others", AttributesHaveTheirValues));
        tests.Add(("resources have a place in the pipeline, and nothing else has", ResourcesHavePlaces));
        tests.Add(("no two constants have the same number for the pipeline", NumbersAreDifferent));
        tests.Add(("a stage gets and gives the built-in values that are its own", StagesHaveTheirValues));
        tests.Add(("a built-in value has its type, and some need an extension", ValuesHaveTheirTypes));
        tests.Add(("locations are for numbers, and for one value each", LocationsAreForOneValue));
        tests.Add(("whole numbers are not interpolated, and names go together", InterpolationHasItsNames));
        tests.Add(("blending takes two colors or none", BlendingTakesTwoColors));
        tests.Add(("an entry point has what its stage asks for", EntryPointsAreComplete));
        tests.Add(("what links a value with other stages is kept for those that need it", LinksAreKept));
    }

    /// <summary>Writes an entry point with one input.</summary>
    private static string WriteInput(string stage, string input) => stage switch
    {
        "vertex" => $"@vertex fn main({input}) -> @builtin(position) vec4f {{ return vec4f(); }}",
        "compute" => $"@compute @workgroup_size(1) fn main({input}) {{ }}",
        _ => $"@{stage} fn main({input}) {{ }}",
    };

    private static void AttributesHaveTheirValues()
    {
        const string header = "enable f16; enable dual_source_blending; enable subgroup_size_control; const two = 2; override later = 1;";
        static string AtLeast(int least, string found) => $"This has to be at least {least}, and not {found}.";
        static string TooLate(string name) => $"'{name}' is not known when the module is created, and that is necessary here.";

        // Where the place of a number is, all others are right.
        string[] places =
        [
            "@group(#) @binding(0) var<uniform> a : i32;", "@group(0) @binding(#) var a : sampler;", "struct s { @location(#) a : i32 }", "@id(#) override a = 1;",
        ];
        foreach (string place in places)
        {
            foreach (string right in new[] { "0", "1i", "1u", "two * 3", "65535" })
                WgslFlowTests.CheckProblems($"{header} {place.Replace("#", right)}");
            foreach ((string wrong, string message) in new[]
                     {
                         ("-1", AtLeast(0, "-1")), ("two - 3", AtLeast(0, "-1")), ("1.0", "This has the type 'AbstractFloat', and it has to be 'i32'."), ("1f", "This has the type 'f32', and it has to be 'i32'."), ("true", "This has the type 'bool', and it has to be 'i32'."),
                         ("vec2(1)", "This has the type 'vec2<AbstractInt>', and it has to be 'i32'."), ("later", TooLate("later")),
                     })
            {
                WgslFlowTests.CheckProblems($"{header} {place.Replace("#", $"«{wrong}»")}", message);
            }
        }

        // Only the numbers of constants have an end before that of their type.
        WgslFlowTests.CheckProblems($"{header} @group(4294967295u) @binding(4294967295u) var<uniform> a : i32; struct s {{ @location(4294967295u) a : f32 }} @id(«65536») override c = 1;", "This can be at most 65535, and not 65536.");

        // The size of a workgroup has one to three numbers of the same type. Here it is right to let the pipeline decide.
        foreach (string right in new[] { "1", "2, 2", "1u, two, 3u", "8i, 4, later", "later", "later * 2, later, later - 9", "4294967295u" })
            WgslFlowTests.CheckProblems($"{header} @compute @workgroup_size({right}) fn main() {{ }}");
        foreach ((string marked, string message) in new[]
                 {
                     ("«0»", AtLeast(1, "0")), ("4, «-4»", AtLeast(1, "-4")), ("1, 1, «two - 2»", AtLeast(1, "0")), ("1i, «1u»", "This has the type 'u32', and it has to be 'i32'."), ("1, 1u, «1i»", "This has the type 'i32', and it has to be 'u32'."), ("«1.0»", "This has the type 'AbstractFloat', and it has to be 'i32'."),
                     ("«v»", "'v' is known only while the shader runs, and that is too late here."),
                 })
        {
            WgslFlowTests.CheckProblems($"{header} var<private> v = 1; @compute @workgroup_size({marked}) fn main() {{ }}", message);
        }

        foreach (string right in new[] { "1", "2u", "128", "two * 16", "later", "2147483648u" })
            WgslFlowTests.CheckProblems($"{header} @compute @workgroup_size(1) @subgroup_size({right}) fn main() {{ }}");
        foreach ((string marked, string message) in new[] { ("«0»", AtLeast(1, "0")), ("«-2»", AtLeast(1, "-2")), ("«12»", "This has to be a power of two, and not 12."), ("«4294967295u»", "This has to be a power of two, and not 4294967295."), ("«4.0»", "This has the type 'AbstractFloat', and it has to be 'i32'.") })
            WgslFlowTests.CheckProblems($"{header} @compute @workgroup_size(1) @subgroup_size({marked}) fn main() {{ }}", message);

        // Two attributes need an extension.
        foreach ((string marked, string name, string extension) in new[] { ("struct s { @location(0) «@blend_src(0)» a : f32, @location(0) «@blend_src(1)» b : f32 }", "@blend_src", "dual_source_blending"), ("@compute @workgroup_size(4) «@subgroup_size(4)» fn main() { }", "@subgroup_size", "subgroup_size_control") })
        {
            int count = marked.Count(character => character == '«');
            WgslFlowTests.CheckProblems(marked, [.. Enumerable.Repeat($"'{name}' needs 'enable {extension};'.", count)]);
            WgslFlowTests.CheckProblems($"enable {extension}; {marked.Replace("«", "").Replace("»", "")}");
        }
    }

    private static void ResourcesHavePlaces()
    {
        foreach (string resource in new[] { "var<uniform> # : vec4f;", "var<storage> # : array<f32>;", "var<storage, read_write> # : atomic<u32>;", "var # : sampler;", "var # : texture_2d<f32>;", "var # : texture_storage_2d<rgba8unorm, write>;", "var<uniform> # : buffer<16>;" })
        {
            WgslFlowTests.CheckProblems($"@group(1) @binding(2) {resource.Replace("#", "a")}");
            WgslFlowTests.CheckProblems($"@binding(2) @group(1) {resource.Replace("#", "a")}");
            foreach (string attributes in new[] { "", "@group(1) ", "@binding(2) " })
                WgslFlowTests.CheckProblems($"{attributes}{resource.Replace("#", "«a»")}", "'a' is a resource. So it needs '@group' and '@binding'.");
        }

        foreach ((string variable, string space) in new[] { ("var<private> a : i32;", "private"), ("var<workgroup> a : i32;", "workgroup"), ("var<immediate> a : i32;", "immediate") })
        {
            WgslFlowTests.CheckProblems(variable);
            foreach (string attributes in new[] { "«@group(1)»", "«@binding(2)»", "«@group(1)» @binding(2)", "«@binding(2)» @group(1)" })
                WgslFlowTests.CheckProblems($"{attributes} {variable}", $"This is only for resources, and not for variables in the address space '{space}'.");
        }

        // If the variable itself is wrong, nobody knows what it needs.
        WgslFlowTests.CheckProblems("var<uniform> a : «bool»; var a2 : «i32»;", "'bool' cannot be in the address space 'uniform'. It is not host-shareable.", "Only textures and samplers need no address space. 'i32' needs one, such as 'private'.");
    }

    private static void NumbersAreDifferent()
    {
        WgslFlowTests.CheckProblems("@id(1) override a = 1; @id(0) override b = 2; override c = 3; override d : i32; @id(65535) override e = true;");
        WgslFlowTests.CheckProblems("@id(1) override a = 1; «@id(1)» override b = 2; «@id(2 - 1)» override c : f32; @id(2) override d = 4;", "'a' has the number 1 already.", "'a' has the number 1 already.");
        // A number that is wrong is none.
        WgslFlowTests.CheckProblems("@id(«-1») override a = 1; @id(«-1») override b = 2;", "This has to be at least 0, and not -1.", "This has to be at least 0, and not -1.");
    }

    private static void StagesHaveTheirValues()
    {
        string enabled = string.Concat(Values.Select(value => value.Extension).Where(name => name != "").Distinct().Select(name => $"enable {name}; "));
        foreach ((string name, string type, string inputs, string outputs, _) in Values)
        {
            string attribute = $"@builtin({name})";
            foreach (string stage in new[] { "vertex", "fragment", "compute" })
            {
                // An input is a parameter or a member of one.
                string header = $"{(stage == "compute" ? "@workgroup_size(1) " : "")}@{stage} fn main(", footer = stage == "vertex" ? ") -> @builtin(position) vec4f { return vec4f(); }" : ") { }";
                string[] message = inputs.Split(' ').Contains(stage) ? [] : [$"'{name}' is no input of a {stage} shader."];
                string marked = message.Length == 0 ? attribute : $"«{attribute}»";
                WgslFlowTests.CheckProblems($"{enabled} {header}{marked} a : {type}{footer}", message);
                WgslFlowTests.CheckProblems($"{enabled} struct s {{ {marked} a : {type} }} {header}a : s{footer}", message);

                // An output is what the function returns, or a member of that. A vertex shader has to return the position as well.
                message = outputs.Split(' ').Contains(stage) ? [] : [$"'{name}' is no output of a {stage} shader."];
                marked = message.Length == 0 ? attribute : $"«{attribute}»";
                string position = stage == "vertex" && name != "position" ? "@builtin(position) b : vec4f" : "";
                WgslFlowTests.CheckProblems($"{enabled} struct s {{ {marked} a : {type}, {position} }} {header}) -> s {{ return s(); }}", message);
                if (position == "" || message.Length > 0)
                    WgslFlowTests.CheckProblems($"{enabled} {header}) -> {marked} {type} {{ return {type}(); }}", message);
            }
        }

        // Each value is there once. Inputs and outputs are counted by themselves, and so is every entry point.
        WgslFlowTests.CheckProblems("struct s { @builtin(sample_mask) a : u32 } @fragment fn f(@builtin(sample_mask) a : u32, @builtin(position) b : vec4f) -> s { return s(); } @fragment fn g(@builtin(position) b : vec4f) -> @builtin(sample_mask) u32 { return 1; }");
        WgslFlowTests.CheckProblems("struct s { @builtin(sample_mask) a : u32, «@builtin(sample_mask)» b : u32 } @fragment fn f() -> s { return s(); }", "There is another output with '@builtin(sample_mask)' already.");
        WgslFlowTests.CheckProblems("struct s { @builtin(vertex_index) a : u32 } struct t { «@builtin(vertex_index)» a : u32 } @vertex fn f(a : s, b : t, @builtin(instance_index) c : u32, «@builtin(instance_index)» d : u32) -> @builtin(position) vec4f { return vec4f(); }",
            "There is another input with '@builtin(vertex_index)' already.", "There is another input with '@builtin(instance_index)' already.");
        // In a structure that no entry point uses, this does not matter.
        WgslFlowTests.CheckProblems("struct s { @builtin(sample_mask) a : u32, @builtin(sample_mask) b : u32 } fn f(a : s) -> s { return a; }");
    }

    private static void ValuesHaveTheirTypes()
    {
        string[] types = ["u32", "i32", "f32", "bool", "f16", "vec2<u32>", "vec3<u32>", "vec3<i32>", "vec4<f32>", "vec4<u32>", "vec3<f32>", "vec4<f16>", "mat2x2<f32>", "array<f32, 8>", "array<u32, 3>", "t"];
        string enabled = string.Concat(Values.Select(value => value.Extension).Where(name => name != "").Distinct().Select(name => $"enable {name}; "));
        foreach ((string name, string type, _, _, string extension) in Values)
        {
            // This is so for every structure, also if no entry point uses it.
            foreach (string other in types)
            {
                string source = $"enable f16; {enabled} struct t {{ a : u32 }} struct s {{ #@builtin({name})% a : {other} }}";
                string message = type.StartsWith("array") ? $"'{name}' is an array of 'f32' with up to 8 elements, and this is '{other}'." : $"'{name}' has the type '{type}', and this is '{other}'.";
                WgslFlowTests.CheckProblems(other == type ? source.Replace("#", "").Replace("%", "") : source.Replace('#', '«').Replace('%', '»'), other == type ? [] : [message]);
            }

            if (extension != "")
                WgslFlowTests.CheckProblems($"struct s {{ «@builtin({name})» a : {type} }}", $"'{name}' needs 'enable {extension};'.");
        }

        // There can be up to 8 distances, and their number has to be known.
        foreach (string length in new[] { "1", "7", "8u", "2 * 4" })
            WgslFlowTests.CheckProblems($"enable clip_distances; struct s {{ @builtin(clip_distances) a : array<f32, {length}> }}");
        foreach (string wrong in new[] { "array<f32, 9>", "array<f16, 8>", "array<f32>", "array<vec2<f32>, 4>" })
            WgslFlowTests.CheckProblems($"enable f16; enable clip_distances; struct s {{ «@builtin(clip_distances)» a : {wrong} }}", $"'clip_distances' is an array of 'f32' with up to 8 elements, and this is '{wrong}'.");

        foreach (string right in new[] { "frag_depth", "frag_depth, less", "frag_depth, greater" })
            WgslFlowTests.CheckProblems($"@fragment fn main() -> @builtin({right}) f32 {{ return 1; }}");
        foreach ((string names, string message) in new[]
                 {
                     ("frag_depth, any", "Behind 'frag_depth', there can be only 'less' or 'greater'."), ("sample_mask, less", "Behind 'sample_mask', there can be nothing else."), ("position, position", "Behind 'position', there can be nothing else."), ("depth", "There is no built-in value 'depth'."), ("depth, less", "There is no built-in value 'depth'."),
                 })
        {
            WgslFlowTests.CheckProblems($"struct s {{ «@builtin({names})» a : {(names.StartsWith("frag") ? "f32" : names.StartsWith("sample") ? "u32" : "vec4f")} }}", message);
        }
    }

    private static void LocationsAreForOneValue()
    {
        foreach (string right in new[] { "f32", "i32", "u32", "f16", "vec2f", "vec3i", "vec4u", "vec4h" })
            WgslFlowTests.CheckProblems($"enable f16; struct s {{ @location(0) a : {right} }} {WriteInput("vertex", $"a : s, @location(1) b : {right}")}");
        foreach (string wrong in new[] { "bool", "vec2<bool>", "mat2x2<f32>", "array<f32, 4>", "array<f32>", "t", "atomic<u32>" })
            WgslFlowTests.CheckProblems($"struct t {{ a : f32 }} struct s {{ «@location(0)» a : {wrong} }}", $"This is only for numbers and vectors of them, and not for '{wrong}'.");
        foreach (string wrong in new[] { "bool", "mat2x2<f32>", "t", "sampler", "texture_2d<f32>", "ptr<function, i32>" })
            WgslFlowTests.CheckProblems($"struct t {{ @location(0) a : f32 }} {WriteInput("fragment", $"«@location(0)» a : {wrong}")}", $"This is only for numbers and vectors of them, and not for '{wrong}'.");

        // In a structure, no two values have the same location, even if no entry point uses it.
        WgslFlowTests.CheckProblems("struct s { @location(0) a : f32, @location(2) b : f32, «@location(0)» c : vec2f, «@location(1 + 1)» d : f32, e : i32, @location(1) f : f32 }", "'a' has this location already.", "'b' has this location already.");
        WgslFlowTests.CheckProblems("struct s { @location(0) a : f32, «@location(0)» b : f32 } @fragment fn f(a : s) -> s { return a; }", "'a' has this location already.");
        // All inputs of an entry point count together, and its outputs by themselves.
        WgslFlowTests.CheckProblems($"struct s {{ @location(1) a : f32 }} struct t {{ «@location(1)» a : f32, @location(3) b : f32 }} {WriteInput("fragment", "@location(0) a : f32, b : s, c : t, «@location(3)» d : f32, «@location(0)» e : f32")}", [.. Enumerable.Repeat("There is another input with this location already.", 3)]);
        WgslFlowTests.CheckProblems("struct s { @location(0) a : f32, @location(1) b : f32 } @fragment fn f(a : s) -> s { return a; } @fragment fn g(a : s) -> @location(0) f32 { return a.a; } @fragment fn h(@location(0) a : f32, @builtin(position) b : vec4f) { }");

        // Compute shaders have no locations.
        WgslFlowTests.CheckProblems($"struct s {{ «@location(0)» a : f32 }} {WriteInput("compute", "a : s, «@location(1)» b : f32")}", "The inputs of a compute shader can only have '@builtin'.", "The inputs of a compute shader can only have '@builtin'.");
        WgslFlowTests.CheckProblems("struct s { «@location(0)» a : f32 } @compute @workgroup_size(1) fn f() -> «@location(0)» f32 { return 1; } @compute @workgroup_size(1) fn g() -> s { return s(); }", "A compute shader has no outputs.", "A compute shader has no outputs.");
    }

    private static void InterpolationHasItsNames()
    {
        (string Type, string[] Samplings)[] types = [("perspective", ["center", "centroid", "sample"]), ("linear", ["center", "centroid", "sample"]), ("flat", ["first", "either"])];
        string[] names = ["center", "centroid", "sample", "first", "either", "flat", "linear"];
        foreach ((string type, string[] samplings) in types)
        {
            WgslFlowTests.CheckProblems($"struct s {{ @location(0) @interpolate({type}) a : f32 }}");
            string listed = type == "flat" ? "'first' or 'either'" : "'center', 'centroid' or 'sample'";
            foreach (string name in names)
            {
                bool isRight = samplings.Contains(name);
                WgslFlowTests.CheckProblems($"struct s {{ @location(0) {(isRight ? "" : "«")}@interpolate({type}, {name}){(isRight ? "" : "»")} a : vec2f }}", isRight ? [] : [$"Behind '{type}', there can be only {listed}."]);
            }

            // Whole numbers go from a vertex to a fragment as they are. In all other places, they can have any of these, and it means nothing.
            string attributes = $"@location(0) @interpolate({type})", marked = type == "flat" ? attributes : $"@location(0) «@interpolate({type})»";
            string[] messages = type == "flat" ? [] : [NeedsFlat];
            foreach (string number in new[] { "i32", "u32", "vec3i", "vec4u" })
            {
                WgslFlowTests.CheckProblems($"struct s {{ {marked} a : {number}, @builtin(position) b : vec4f }} @vertex fn main() -> s {{ return s(); }}", messages);
                WgslFlowTests.CheckProblems(WriteInput("fragment", $"{marked} a : {number}"), messages);
                WgslFlowTests.CheckProblems($"struct s {{ {marked} a : {number} }} {WriteInput("fragment", "a : s")} @fragment fn other(a : s) {{ }}", messages);
                WgslFlowTests.CheckProblems($"struct s {{ {attributes} a : {number} }} {WriteInput("vertex", "a : s")} @fragment fn other() -> {attributes} {number} {{ return {number}(); }}");
            }
        }

        foreach (string number in new[] { "i32", "vec2u" })
        {
            WgslFlowTests.CheckProblems(WriteInput("fragment", $"«@location(0)» a : {number}"), NeedsFlat);
            WgslFlowTests.CheckProblems($"struct s {{ «@location(0)» a : {number}, @builtin(position) b : vec4f }} @vertex fn main() -> s {{ return s(); }}", NeedsFlat);
            WgslFlowTests.CheckProblems($"{WriteInput("vertex", $"@location(0) a : {number}")} @fragment fn other() -> @location(0) {number} {{ return {number}(); }}");
        }

        WgslFlowTests.CheckProblems("struct s { @location(0) «@interpolate(center)» a : f32, «@interpolate(flat)» b : f32, «@interpolate(flat)» @builtin(position) c : vec4f }", "There is no 'center' here. It can be 'perspective', 'linear' or 'flat'.", "This is only for what has '@location' as well.", "This is only for what has '@location' as well.");
    }

    private static void BlendingTakesTwoColors()
    {
        const string header = "enable dual_source_blending; struct «s» {", other = "«@blend_src(0)»", none = "This is only for what has '@location' as well.";
        foreach (string right in new[]
                 {
                     "@location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f", "@blend_src(1) @location(0) a : f32, @builtin(frag_depth) b : f32, @blend_src(0) @location(0) c : f32", "@location(0) @blend_src(0) a : vec2u, @location(0) @blend_src(2 - 1) b : vec2u, @builtin(sample_mask) c : u32",
                     // What does not matter for outputs can be different.
                     "@location(0) @blend_src(0) @interpolate(flat) a : vec4f, @location(0) @blend_src(1) b : vec4f",
                 })
        {
            WgslFlowTests.CheckProblems($"{header.Replace("«s»", "s")} {right} }} @fragment fn main() -> s {{ return s(); }}");
        }

        foreach (string wrong in new[]
                 {
                     "@location(0) @blend_src(0) a : vec4f", "@location(0) @blend_src(1) a : vec4f", "@location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(0) b : vec4f", "@location(0) @blend_src(0) a : vec4f, @location(0) b : vec4f", "@location(0) @blend_src(0) a : vec4f, @location(1) @blend_src(1) b : vec4f",
                     "@location(1) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f", "@location(1) @blend_src(0) a : vec4f, @location(1) @blend_src(1) b : vec4f", "@location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec3f", "@location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4i",
                     "@location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f, @location(1) c : vec4f",
                 })
        {
            WgslFlowTests.CheckProblems($"{header} {wrong} }}", Pair);
            // There is no second problem if an entry point uses it.
            WgslFlowTests.CheckProblems($"{header} {wrong} }} @fragment fn main() -> s {{ return s(); }}", Pair);
        }

        // Only the numbers 0 and 1 are there, and if something else is wrong with a member, nobody knows whether there are two.
        WgslFlowTests.CheckProblems($"{header.Replace("«s»", "s")} @location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(«2») b : vec4f }}", "This can be at most 1, and not 2.");
        WgslFlowTests.CheckProblems($"{header.Replace("«s»", "s")} @location(0) @blend_src(0) a : vec4f, «@location(0)» @blend_src(1) b : bool }}", "This is only for numbers and vectors of them, and not for 'bool'.");
        WgslFlowTests.CheckProblems($"{header.Replace("«s»", "s")} {other} a : vec4f, {other} @builtin(frag_depth) b : f32 }}", none, none);

        // Nothing but a fragment shader gives colors, and nothing gets them.
        const string pair = "@location(0) «@blend_src(0)» a : vec4f, @location(0) «@blend_src(1)» b : vec4f", only = "Only outputs of fragment shaders can have this.";
        WgslFlowTests.CheckProblems($"enable dual_source_blending; struct s {{ {pair} }} {WriteInput("fragment", "a : s")}", only, only);
        WgslFlowTests.CheckProblems($"enable dual_source_blending; struct s {{ {pair}, @builtin(position) c : vec4f }} @vertex fn main() -> s {{ return s(); }}", only, only);
    }

    private static void EntryPointsAreComplete()
    {
        const string stages = "A function can be an entry point for only one stage.", onlyCompute = "This is only for compute shaders.", onlyEntry = "In front of parameters and results, this is only for entry points.";
        // One stage, and nothing else is said about such a function.
        WgslFlowTests.CheckProblems("@vertex «@fragment» fn f() { discard; } @compute «@vertex» @fragment fn g(a : i32) { } @fragment «@compute» @workgroup_size(1) fn h() { }", stages, stages, stages);

        // Compute shaders need the size of a workgroup, and only they can have one.
        WgslFlowTests.CheckProblems("enable subgroup_size_control; «@compute» fn a() { } «@compute» @subgroup_size(4) fn b() { } @workgroup_size(1) @subgroup_size(4) @compute fn c() { }", "A compute shader needs '@workgroup_size'.", "A compute shader needs '@workgroup_size'.");
        WgslFlowTests.CheckProblems("enable subgroup_size_control; «@workgroup_size(1)» fn a() { } «@subgroup_size(4)» fn b() { } @fragment «@workgroup_size(1)» fn c() { } @fragment «@subgroup_size(4)» fn d() { } @vertex «@workgroup_size(1)» fn e() -> @builtin(position) vec4f { return vec4f(); }",
            [.. Enumerable.Repeat(onlyCompute, 5)]);

        // A vertex shader has to say where the vertex is.
        WgslFlowTests.CheckProblems("struct s { @builtin(position) a : vec4f } @vertex fn f() -> s { return s(); } @vertex fn g() -> @builtin(position) @invariant vec4f { return vec4f(); }");
        WgslFlowTests.CheckProblems("struct s { @location(0) a : vec4f } @vertex fn «f»() { } @vertex fn «g»() -> @location(0) vec4f { return vec4f(); } @vertex fn «h»() -> s { return s(); }", NeedsPosition, NeedsPosition, NeedsPosition);

        // If something is wrong with a value, it can be the position.
        WgslFlowTests.CheckProblems("struct s { «@builtin(position)» a : vec3f } @vertex fn f() -> s { return s(); } @vertex fn g() -> «@builtin(position)» vec3f { return vec3f(); } @vertex fn h() -> «vec4f» { return vec4f(); }",
            "'position' has the type 'vec4<f32>', and this is 'vec3<f32>'.", "'position' has the type 'vec4<f32>', and this is 'vec3<f32>'.", "Each output of an entry point needs '@location' or '@builtin'.");

        // Every value needs one of two attributes, and not both.
        static string Need(string direction) => $"Each {direction} of an entry point needs '@location' or '@builtin'.";
        WgslFlowTests.CheckProblems("struct s { «a : f32», @location(0) b : f32 } @fragment fn f(a : s, «b : f32», «c : sampler», «d : ptr<function, i32>») -> «f32» { return 1; } @fragment fn g() -> s { return s(); }", Need("input"), Need("input"), Need("input"), Need("input"), Need("output"));
        WgslFlowTests.CheckProblems("struct s { a : f32, @location(0) @builtin(position) b : vec4f } fn f(a : s) -> s { return a; }");
        WgslFlowTests.CheckProblems("struct s { «@location(0)» @builtin(position) a : vec4f } @fragment fn f(a : s) { } @fragment fn g(@builtin(position) «@location(1)» a : vec4f) { }", "Either this or '@builtin' can be here, and not both.", "Either this or '@builtin' can be here, and not both.");
        WgslFlowTests.CheckProblems("struct s { @location(0) a : f32 } struct t { @location(1) a : f32, «b : s» } @fragment fn f(a : t) { } @fragment fn g() -> t { return t(); }", "A structure in another one cannot be an input of an entry point.");
        WgslFlowTests.CheckProblems("struct s { a : f32 } @fragment fn f(«@location(0)» a : s) -> «@location(0)» s { return a; }", [.. Enumerable.Repeat("This is only for numbers and vectors of them, and not for 's'.", 2)]);

        // Only entry points have such attributes. Structures with them can be anywhere.
        WgslFlowTests.CheckProblems("struct s { @location(0) a : f32 } fn f(«@location(0)» a : f32, b : s, «@builtin(position)» @invariant c : vec4f) -> «@location(0)» f32 { return a; }", onlyEntry, onlyEntry, onlyEntry);
        WgslFlowTests.CheckProblems("struct s { «@invariant» a : vec4f, @location(0) «@invariant» b : vec4f, @builtin(sample_mask) «@invariant» c : u32, @invariant @builtin(position) d : vec4f }", [.. Enumerable.Repeat("This is only for '@builtin(position)'.", 3)]);

        // No pipeline can have nearly as many values as there can be here.
        string members = string.Concat(Enumerable.Range(0, 1023).Select(i => $"@location({i}) a{i} : f32, "));
        WgslFlowTests.CheckProblems($"struct s {{ {members} }} @fragment fn f(a : s) -> s {{ return a; }}");
        WgslFlowTests.CheckProblems($"struct s {{ {members} }} struct t {{ {members} @location(2000) b : f32 }} @fragment fn «f»(a : s, @builtin(position) b : vec4f) {{ }} @fragment fn «g»() -> t {{ return t(); }}", "An entry point can have at most 1023 inputs.", "An entry point can have at most 1023 outputs.");
    }

    private static void LinksAreKept()
    {
        // Whoever makes a pipeline out of this has to find it again.
        (Module module, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems("""
            enable dual_source_blending;
            struct colors { @location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f, @builtin(frag_depth, less) c : f32 }
            struct plain { a : i32 }
            @fragment fn f(@builtin(position) a : vec4f, @location(3) b : f32, @location(4) @interpolate(linear) c : f32, @location(5) @interpolate(perspective, sample) d : f32, @location(6) @interpolate(flat, either) e : vec2i, @location(7) @interpolate(flat) g : u32) -> colors { return colors(); }
            @fragment fn g() -> @builtin(frag_depth, greater) f32 { return 1; }
            @vertex fn v() -> @builtin(position) @invariant vec4f { return vec4f(); }
            fn n(a : i32) -> i32 { return a; }
            """);
        Check.Equal("", string.Join(" ", problems), "What is wrong");
        static string Describe(StageLink? link) => link is null ? "nothing" : $"{link.Location} {link.BuiltIn?.Name} {link.DepthMode} {link.Interpolation} {link.Sampling} {link.BlendSource} {link.IsInvariant}";
        Check.Equal("0  Any Perspective Center 0 False; 0  Any Perspective Center 1 False;  frag_depth Less Perspective Center  False;   Any Perspective Center  False",
            string.Join("; ", module.Declarations.OfType<StructDeclaration>().SelectMany(structure => structure.Members).Select(member => Describe(member.Link))), "The links of the members");
        FunctionDeclaration[] functions = [.. module.Declarations.OfType<FunctionDeclaration>()];
        Check.Equal(" position Any Perspective Center  False; 3  Any Perspective Center  False; 4  Any Linear Center  False; 5  Any Perspective Sample  False; 6  Any Flat Either  False; 7  Any Flat First  False; nothing",
            string.Join("; ", functions.SelectMany(function => function.Parameters).Select(parameter => Describe(parameter.Link))), "The links of the parameters");
        Check.Equal("  Any Perspective Center  False;  frag_depth Greater Perspective Center  False;  position Any Perspective Center  True; nothing", string.Join("; ", functions.Select(function => Describe(function.ResultLink))), "The links of the results");
    }
}
