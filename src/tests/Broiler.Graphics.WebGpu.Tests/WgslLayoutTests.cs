using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>How values lie in memory, and what has to fit where.</summary>
internal static class WgslLayoutTests
{
    private const string TooLarge = "This would have more than 4294967295 bytes, and that is too much for any type.", TooLong = "Only in 'storage', an array can have more than 65535 elements";

    /// <summary>The table of the specification, with all types that it is about.</summary>
    private static readonly (string Name, long Alignment, long Size)[] Types =
    [
        .. new (string Names, long Alignment, long Size)[]
        {
            ("bool i32 u32 f32 atomic<i32> atomic<u32>", 4, 4), ("f16", 2, 2), ("vec2<bool> vec2<i32> vec2<u32> vec2<f32> atomic<vec2<u32>>", 8, 8), ("vec2<f16>", 4, 4), ("vec3<bool> vec3<i32> vec3<u32> vec3<f32>", 16, 12), ("vec3<f16>", 8, 6),
            ("vec4<bool> vec4<i32> vec4<u32> vec4<f32>", 16, 16), ("vec4<f16>", 8, 8), ("mat2x2<f32>", 8, 16), ("mat2x2<f16>", 4, 8), ("mat3x2<f32>", 8, 24), ("mat3x2<f16>", 4, 12), ("mat4x2<f32>", 8, 32), ("mat4x2<f16>", 4, 16),
            ("mat2x3<f32>", 16, 32), ("mat2x3<f16>", 8, 16), ("mat3x3<f32>", 16, 48), ("mat3x3<f16>", 8, 24), ("mat4x3<f32>", 16, 64), ("mat4x3<f16>", 8, 32), ("mat2x4<f32>", 16, 32), ("mat2x4<f16>", 8, 16), ("mat3x4<f32>", 16, 48),
            ("mat3x4<f16>", 8, 24), ("mat4x4<f32>", 16, 64), ("mat4x4<f16>", 8, 32),
        }.SelectMany(row => row.Names.Split(' ').Select(name => (name, row.Alignment, row.Size))),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("each type has the alignment and the size that the specification lists", TypesHaveSizes));
        tests.Add(("the specification's examples lie in memory as their comments say, byte for byte", ExamplesLieInMemory));
        tests.Add(("any structure lies in memory as a simple model has it", StructuresLieLikeTheModel));
        tests.Add(("a member can have more room than its type needs, and not less", MembersCanHaveMoreRoom));
        tests.Add(("no type is larger than any buffer can be, and only 'storage' has long arrays", TypesHaveLimits));
        tests.Add(("a view lies in its buffer, and begins and ends where its type can", ViewsLieInTheirBuffers));
        tests.Add(("a function gets buffers that are large enough for its views", FunctionsGetLargeBuffers));
        tests.Add(("any view fits if a simple model says so", ViewsFitLikeTheModel));
    }

    private static WgslType FindType(string type, string header = "")
    {
        (Module module, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems($"enable f16; enable atomic_vec2u_min_max; {header} alias test = {type};");
        Check.Equal("", string.Join(" ", problems), $"What is wrong with the type {type}");
        return module.Declarations[^1].ResolvedType!;
    }

    private static void TypesHaveSizes()
    {
        foreach ((string name, long alignment, long size) in Types)
        {
            WgslType type = FindType(name);
            Check.Equal((alignment, size, size), (type.Alignment, type.ByteSize, type.LeastByteSize), $"Alignment and size of {name}");
        }

        // The specification's examples for arrays, and others. Without a number of elements, nobody knows the size. But there is at least one.
        foreach ((string name, long alignment, long stride, long? size) in new (string, long, long, long?)[] { ("array<f32, 8>", 4, 4, 32), ("array<vec3<f32>, 8>", 16, 16, 128), ("array<f32>", 4, 4, null), ("array<vec3<f32>>", 16, 16, null), ("array<vec3h, 3>", 8, 8, 24) })
        {
            var type = (ArrayType)FindType(name);
            Check.Equal((alignment, stride, size, size ?? stride), (type.Alignment, type.Stride, type.ByteSize, type.LeastByteSize), $"Alignment, stride and size of {name}");
        }

        // What a pipeline decides is not known yet. Nor is the size of a buffer that does not say it, and a texture has none at all.
        foreach (string name in new[] { "array<vec4f, count>", "buffer", "buffer<count>", "texture_2d<f32>", "sampler", "ptr<function, i32>" })
            Check.Equal(null, FindType(name, "override count = 4;").ByteSize, $"The size of {name}");
        Check.Equal(64, FindType("buffer<4 * 16>").ByteSize, "The size of a buffer that says it");

        // The results of some functions are structures as well.
        foreach ((string call, long alignment, long size) in new[] { ("frexp(1f)", 4L, 8L), ("frexp(1h)", 4, 8), ("frexp(vec3f())", 16, 32), ("modf(vec3h())", 8, 16), ("modf(vec2f())", 8, 16), ("atomicCompareExchangeWeak(&a, 1, 2)", 4, 8) })
        {
            (Module module, _) = WgslFlowTests.FindProblems($"enable f16; var<workgroup> a : atomic<i32>; fn f() {{ let b = {call}; }}");
            WgslType type = ((DeclarationStatement)((FunctionDeclaration)module.Declarations[^1]).Body.Statements[0]).Declaration.ResolvedType!;
            Check.Equal((alignment, size), (type.Alignment, type.ByteSize), $"Alignment and size of {type}");
        }
    }

    private static void ExamplesLieInMemory()
    {
        CheckComments("""
            struct A {                                     //             align(8)  size(24)
                u: f32,                                    // offset(0)   align(4)  size(4)
                v: f32,                                    // offset(4)   align(4)  size(4)
                w: vec2<f32>,                              // offset(8)   align(8)  size(8)
                x: f32                                     // offset(16)  align(4)  size(4)
                // -- implicit struct size padding --      // offset(20)            size(4)
            }

            struct B {                                     //             align(16) size(160)
                a: vec2<f32>,                              // offset(0)   align(8)  size(8)
                // -- implicit member alignment padding -- // offset(8)             size(8)
                b: vec3<f32>,                              // offset(16)  align(16) size(12)
                c: f32,                                    // offset(28)  align(4)  size(4)
                d: f32,                                    // offset(32)  align(4)  size(4)
                // -- implicit member alignment padding -- // offset(36)            size(4)
                e: A,                                      // offset(40)  align(8)  size(24)
                f: vec3<f32>,                              // offset(64)  align(16) size(12)
                // -- implicit member alignment padding -- // offset(76)            size(4)
                g: array<A, 3>,    // element stride 24       offset(80)  align(8)  size(72)
                h: i32                                     // offset(152) align(4)  size(4)
                // -- implicit struct size padding --      // offset(156)           size(4)
            }

            @group(0) @binding(0)
            var<storage,read_write> storage_buffer: B;
            """);
        CheckComments("""
            struct A {                                     //             align(8)  size(32)
                u: f32,                                    // offset(0)   align(4)  size(4)
                v: f32,                                    // offset(4)   align(4)  size(4)
                w: vec2<f32>,                              // offset(8)   align(8)  size(8)
                @size(16) x: f32                           // offset(16)  align(4)  size(16)
            }

            struct B {                                     //             align(16) size(208)
                a: vec2<f32>,                              // offset(0)   align(8)  size(8)
                // -- implicit member alignment padding -- // offset(8)             size(8)
                b: vec3<f32>,                              // offset(16)  align(16) size(12)
                c: f32,                                    // offset(28)  align(4)  size(4)
                d: f32,                                    // offset(32)  align(4)  size(4)
                // -- implicit member alignment padding -- // offset(36)            size(12)
                @align(16) e: A,                           // offset(48)  align(16) size(32)
                f: vec3<f32>,                              // offset(80)  align(16) size(12)
                // -- implicit member alignment padding -- // offset(92)            size(4)
                g: array<A, 3>,    // element stride 32       offset(96)  align(8)  size(96)
                h: i32                                     // offset(192) align(4)  size(4)
                // -- implicit struct size padding --      // offset(196)           size(12)
            }

            @group(0) @binding(0)
            var<uniform> uniform_buffer: B;
            """);

        // At the end of this one is an array without a size.
        const string lights = """
            struct PointLight {                          //             align(16) size(32)
              position : vec3f,                          // offset(0)   align(16) size(12)
              // -- implicit member alignment padding -- // offset(12)            size(4)
              color : vec3f,                             // offset(16)  align(16) size(12)
              // -- implicit struct size padding --      // offset(28)            size(4)
            }

            struct LightStorage {                        //             align(16)
              pointCount : u32,                          // offset(0)   align(4)  size(4)
              // -- implicit member alignment padding -- // offset(4)             size(12)
              point : array<PointLight>,                 // offset(16)  align(16) elementsize(32)
            }

            @group(0) @binding(1) var<storage> lights : LightStorage;
            """;
        CheckComments(lights);
        WgslType storage = FindType("LightStorage", lights);
        Check.Equal((null, 48), (storage.ByteSize, storage.LeastByteSize), "The size of LightStorage is not known, but there is at least one light");
    }

    /// <summary>Checks that everything in a module lies where its comments say.</summary>
    private static void CheckComments(string source)
    {
        (Module module, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source);
        Check.Equal("", string.Join(" ", problems), $"What is wrong with {source}");
        var structure = (StructType)module.Declarations[0].ResolvedType!;
        foreach (string[] line in source.Split('\n').Select(line => line.Split("//")).Where(line => line.Length == 2))
        {
            // Names are in front of the comment. Lines about padding have none.
            string code = line[0];
            (WgslType type, long offset) = (structure, 0);
            if (Regex.Match(code, @"struct (\w+)") is { Success: true } name)
                type = structure = (StructType)module.Declarations.Single(declaration => declaration.Name.Text == name.Groups[1].Value).ResolvedType!;
            else if (Regex.Match(code, @"(\w+) ?:") is { Success: true } member)
                (_, type, offset) = structure.Members.Single(one => one.Name == member.Groups[1].Value);
            else
                continue;
            foreach (Match fact in Regex.Matches(line[1], @"(offset|align|size|elementsize|element stride )\(?(\d+)"))
            {
                // An attribute is about this member, and not about its type.
                long? found = fact.Groups[1].Value switch
                {
                    "offset" => offset,
                    "align" when !code.Contains("@align") => type.Alignment,
                    "size" when !code.Contains("@size") => type.ByteSize,
                    "align" or "size" => long.Parse(Regex.Match(code, $@"@{fact.Groups[1]}\((\d+)\)").Groups[1].Value),
                    _ => ((ArrayType)type).Stride,
                };
                Check.Equal(fact.Groups[2].Value, $"{found}", $"{fact.Groups[1]} in the line \"{string.Join("//", line)}\"");
            }
        }
    }

    private static void StructuresLieLikeTheModel()
    {
        var random = new Random(1);
        int attributes = 0, wrong = 0;
        for (int round = 0; round < 400; round++)
        {
            var source = new StringBuilder("enable f16; enable atomic_vec2u_min_max; ");
            var types = new List<(string Name, long Alignment, long Size)>(Types);
            List<string> expected = [], messages = [];
            for (int i = 0; i < 6; i++)
            {
                string offsets = "";
                (long most, long end) = (1, 0);
                source.Append($"struct s{i} {{ ");
                for (int j = random.Next(1, 6); j > 0; j--)
                {
                    // Every second time, this is a structure or an array if there is one.
                    (string name, long alignment, long size) = types[random.Next(random.Next(2) * Types.Length % types.Count, types.Count)];
                    if (random.Next(5) == 0)
                    {
                        long wish = 1L << random.Next(1, 10);
                        source.Append($"@align({wish}) ");
                        if (wish < alignment)
                            messages.Add($"'{name}' has an alignment of {alignment}. So a member cannot have {wish}.");
                        alignment = Math.Max(alignment, wish);
                        attributes++;
                    }

                    if (random.Next(5) == 0)
                    {
                        long wish = Math.Max(1, size + random.Next(-3, 40));
                        source.Append($"@size({wish}) ");
                        if (wish < size)
                            messages.Add($"'{name}' has {size} bytes. So a member cannot have {wish}.");
                        size = Math.Max(size, wish);
                        attributes++;
                    }

                    end = FindNext(alignment, end);
                    offsets += $" {end}";
                    (most, end) = (Math.Max(most, alignment), end + size);
                    source.Append($"m{j} : {name}, ");
                }

                source.Append("} ");
                end = FindNext(most, end);
                expected.Add($"s{i} {most} {end}{offsets}");
                types.Add(($"s{i}", most, end));
                (string Name, long Alignment, long Size) element = types[random.Next(types.Count)];
                int count = random.Next(1, 5);
                types.Add(($"array<{element.Name}, {count}>", element.Alignment, count * FindNext(element.Alignment, element.Size)));
            }

            (Module module, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source.ToString());
            Check.Equal(string.Join("\n", messages), string.Join("\n", problems.Select(problem => problem.Message)), $"What is wrong with {source}");
            IEnumerable<string> found = module.Declarations.Select(declaration => (StructType)declaration.ResolvedType!).Select(type => $"{type.Name} {type.Alignment} {type.ByteSize}{string.Concat(type.Members.Select(member => $" {member.Offset}"))}");
            Check.Equal(string.Join("\n", expected), string.Join("\n", found), $"Where everything is in {source}");
            wrong += messages.Count;
        }

        Check.True(attributes > 2000 && wrong > 200, $"There is enough of both: {attributes} attributes, and {wrong} of them are wrong.");

        // The next place that fits, byte by byte.
        static long FindNext(long alignment, long offset)
        {
            while (offset % alignment != 0)
                offset++;
            return offset;
        }
    }

    private static void MembersCanHaveMoreRoom()
    {
        foreach (string right in new[] { "@align(4) a : i32", "@align(8) a : i32", "@align(64u) @size(4u) a : i32", "@size(2 * 7) a : vec3f", "@align(2147483648u) a : f32", "@size(4294967292u) a : f32", "@align(16) a : array<f32>", "@align(4) a : bool", "@size(8) a : array<vec3h, 1>" })
            WgslFlowTests.CheckProblems($"enable f16; struct s {{ {right} }}");
        foreach ((string marked, string message) in new[]
                 {
                     ("«@align(2)» a : i32", "'i32' has an alignment of 4. So a member cannot have 2."), ("«@align(8)» a : array<vec3u, 2>", "'array<vec3<u32>, 2>' has an alignment of 16. So a member cannot have 8."), ("«@align(1)» a : bool", "'bool' has an alignment of 4. So a member cannot have 1."),
                     ("«@align(8)» a : array<vec4f>", "'array<vec4<f32>>' has an alignment of 16. So a member cannot have 8."), ("@align(«3») a : i32", "This has to be a power of two, and not 3."), ("@align(«12u») a : i32", "This has to be a power of two, and not 12."),
                     ("@align(«0») a : i32", "This has to be at least 1, and not 0."), ("@align(«-4») a : i32", "This has to be at least 1, and not -4."), ("@align(«4.0») a : i32", "This has the type 'AbstractFloat', and it has to be 'i32'."),
                     ("@align(«4294967296») a : i32", "4294967296 does not fit into 'i32'."), ("@align(«n») a : i32", "'n' is not known when the module is created, and that is necessary here."),
                     ("«@size(3)» a : i32", "'i32' has 4 bytes. So a member cannot have 3."), ("«@size(31)» a : mat2x3f", "'mat2x3<f32>' has 32 bytes. So a member cannot have 31."), ("@size(«0») a : i32", "This has to be at least 1, and not 0."),
                     ("@size(«true») a : i32", "This has the type 'bool', and it has to be 'i32'."), ("@size(«n») a : i32", "'n' is not known when the module is created, and that is necessary here."),
                     ("b : i32, «@size(16)» a : array<i32>", "How many bytes 'array<i32>' has shows only when the shader runs. So this cannot be changed."),
                 })
        {
            WgslFlowTests.CheckProblems($"override n = 4; struct s {{ {marked} }}", message);
        }

        // Where an attribute is wrong, the member is as if it was not there. So nothing else goes wrong because of it.
        (Module module, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems("struct s { @align(2) @size(3) a : vec3f, @align(3) @size(-1) b : i32, c : i32 }");
        Check.Equal((4, "0 12 16"), (problems.Count, string.Join(" ", ((StructType)module.Declarations[0].ResolvedType!).Members.Select(member => member.Offset))), "How many things are wrong, and where the members are");
    }

    private static void TypesHaveLimits()
    {
        // These are as large as a type can be.
        foreach (string right in new[] { "array<i32, 1073741823>", "array<vec4f, 268435455>", "array<array<i32, 65535>, 16384>", "array<s, 2>", "buffer<4294967292u>" })
            WgslFlowTests.CheckProblems($"struct s {{ @align(1073741824) a : i32 }} @group(0) @binding(0) var<storage> a : {right};");
        WgslFlowTests.CheckProblems("struct s { a : array<i32, 1073741822>, b : i32 } struct t { @size(4294967292u) a : i32 } struct u { a : array<i32, 1073741822>, b : array<i32> }");
        foreach (string marked in new[]
                 {
                     "alias a = «array»<i32, 1073741824>;", "alias a = «array»<vec3f, 268435456>;", "alias a = «array»<array<i32, 65536>, 16384>;", "alias a = «array»<array<i32, 1073741823>, 4294967295u>;",
                     "struct «s» { a : array<i32, 1073741823>, b : i32 }", "struct «s» { a : i32, @align(2147483648u) b : i32 }", "struct «s» { @size(4294967295u) a : i32 }", "struct «s» { a : array<i32, 1073741823>, b : array<i32> }",
                     "struct s { @align(2147483648u) a : i32 } alias a = «array»<s, 2>;", "@group(0) @binding(0) var<storage> a : «array»<i32, 1073741824>;", "const a = «array»<f32, 1073741824>();",
                 })
        {
            WgslFlowTests.CheckProblems(marked, TooLarge);
        }

        // Constants can share their parts. So a short module can have very long ones, and here the last one would have too many numbers.
        string doubles = string.Concat(Enumerable.Range(1, 28).Select(i => $"const a{i} = array(a{i - 1}, a{i - 1}); "));
        WgslFlowTests.CheckProblems($"const a0 = array(1, 2); {doubles}");
        WgslFlowTests.CheckProblems($"const a0 = array(1, 2); {doubles} const b = «array»(a28, a28); const c = array(b, b);", TooLarge);

        // How long an array can be depends on where it is. It does not matter whether it is a part of something else.
        (string Marked, string Reason)[] places =
        [
            ("var<private> a : «#»;", "'#' cannot be in the address space 'private'. {0}."), ("var<workgroup> a : «#»;", "'#' cannot be in the address space 'workgroup'. {0}."), ("@group(0) @binding(0) var<uniform> a : «#»;", "'#' cannot be in the address space 'uniform'. {0}."),
            ("fn f() { var a : «#»; }", "'#' cannot be in the address space 'function'. {0}."), ("alias a = ptr<function, «#»>;", "'#' cannot be in the address space 'function'. {0}."), ("fn f(a : ptr<uniform, «#»>) { }", "'#' cannot be in the address space 'uniform'. {0}."),
            ("fn f() { let a = «#()»; }", "{0}."), ("fn f() { let a : «#» = #(); }", "{0}."), ("const a = «#()»;", "{0}."), ("const a : «#» = #();", "{0}."), ("fn f(a : «#») { }", "{0}."), ("fn f() -> «#» { return #(); }", "{0}."), ("fn f() { _ = «#()»; }", "{0}."),
            ("fn f(a : ptr<uniform, buffer>) { let b = bufferView<«#»>(a, 0); }", "{0}."), ("fn f(a : ptr<workgroup, buffer>) { let b = bufferView<«#»>(a, 0); }", "{0}."),
        ];
        foreach ((string marked, string reason) in places)
        {
            foreach (string type in new[] { "array<i32, 65536>", "array<array<vec2<f32>, 65536>, 2>", "s" })
            {
                const string header = "struct s { a : i32, b : array<i32, 65536> }";
                WgslFlowTests.CheckProblems($"{header} {marked.Replace("#", type)}", string.Format(reason.Replace("#", type), TooLong));
                WgslFlowTests.CheckProblems($"{header.Replace("65536", "65535")} {marked.Replace("#", type.Replace("65536", "65535")).Replace("«", "").Replace("»", "")}");
            }
        }

        // In storage, and in types that nothing has yet, there can be more. Nobody knows how long an array is if the pipeline decides that.
        WgslFlowTests.CheckProblems("""
            alias a = array<i32, 100000>; struct s { a : a } override n = 100000; var<workgroup> w : array<i32, n>; @group(0) @binding(0) var<storage, read_write> v : a; @group(0) @binding(1) var<storage, read_write> b : buffer;
            fn f(p : ptr<storage, a, read_write>) { v = a(); *p = v; let q = &v; _ = v[99999]; _ = a()[65536]; let c = bufferView<s>(&b, 0); (*c).a = v; }
            """);
    }

    private static void ViewsLieInTheirBuffers()
    {
        const string header = "struct s { a : vec3f, b : f32 } struct t { a : vec2u, b : array<vec3u> } struct u { a : u32, b : array<u32> } var<workgroup> b0 : buffer<64>; @group(0) @binding(0) var<uniform> b1 : buffer<64>; @group(0) @binding(1) var<storage> b2 : buffer<64>; @group(0) @binding(2) var<storage> b3 : buffer; struct v { a : vec2f, b : array<f32> } var<workgroup> b4 : buffer<12>; override o = 3;";
        string[] right =
        [
            "bufferView<f32>(&b0, 60)", "bufferView<f32>(&b1, 60u)", "bufferView<vec3f>(&b2, 48)", "bufferView<vec3f>(&b3, 4294967280u)", "bufferView<s>(&b0, 48)", "bufferView<array<vec3f, 4>>(&b1, 0)", "bufferView<mat4x4f>(&b2, 0)", "bufferView<f32>(&b0, i)", "bufferView<vec4f>(&b0, 4 * i)",
            "bufferView<t>(&b2, 32)", "bufferView<array<vec2f>>(&b2, 56)", "bufferView<u>(&b2, 56)", "bufferArrayView<array<f32>>(&b2, 0, 64)", "bufferArrayView<array<f32>>(&b2, 60, 4)", "bufferArrayView<array<vec3f>>(&b2, 16, 48)", "bufferArrayView<t>(&b2, 0, 64)", "bufferArrayView<t>(&b2, 32, 32)",
            "bufferArrayView<u>(&b2, 4, 60)", "bufferArrayView<array<f32>>(&b2, i, 64)", "bufferArrayView<array<f32>>(&b2, 60, i)", "bufferArrayView<array<f32>>(&b3, 4294967288u, 4)", "bufferArrayView<u>(&b0, i, i)", "bufferArrayView<u>(&b1, 8, 8)", "bufferView<f32>(&b0, 4 * o)",
            // There is no room behind the last element, even if the whole structure has a larger alignment.
            "bufferView<v>(&b4, 0)", "bufferArrayView<v>(&b4, 0, 12)", "bufferArrayView<v>(&b2, 48, 12)",
        ];
        foreach (string call in right)
            WgslFlowTests.CheckProblems($"{header} fn f(i : i32) {{ let p = {call}; }}");
        foreach ((string marked, string message) in new[]
                 {
                     ("bufferView<f32>(&b3, «2»)", "A view of 'f32' can only begin at a multiple of 4, and not at 2."), ("bufferView<vec3f>(&b1, «8»)", "A view of 'vec3<f32>' can only begin at a multiple of 16, and not at 8."), ("bufferView<s>(&b3, «60u»)", "A view of 's' can only begin at a multiple of 16, and not at 60."),
                     ("bufferArrayView<array<vec2f>>(&b3, «4», i)", "A view of 'array<vec2<f32>>' can only begin at a multiple of 8, and not at 4."), ("bufferArrayView<t>(&b3, «8», 32)", "A view of 't' can only begin at a multiple of 16, and not at 8."),
                     ("bufferArrayView<array<vec3f>>(&b3, 0, «12»)", "'array<vec3<f32>>' needs at least 16 bytes, and not 12."), ("bufferArrayView<t>(&b3, i, «16»)", "'t' needs at least 32 bytes, and not 16."), ("bufferArrayView<u>(&b3, 0, «0»)", "'u' needs at least 8 bytes, and not 0."),
                     ("bufferArrayView<array<vec3f>>(&b3, 0, «24»)", "Each element of the array has 16 bytes here. So the view cannot end at 24."), ("bufferArrayView<t>(&b3, i, «40»)", "Each element of the array has 16 bytes here, and the first one begins at 16. So the view cannot end at 40."),
                     ("bufferArrayView<u>(&b3, 0, «10»)", "Each element of the array has 4 bytes here, and the first one begins at 4. So the view cannot end at 10."),
                     ("«bufferView<f32>(&b0, 64)»", "This view needs 68 bytes, and the buffer has 64."), ("«bufferView<vec3f>(&b1, 64)»", "This view needs 76 bytes, and the buffer has 64."), ("«bufferView<array<mat4x4f, 2>>(&b2, 0)»", "This view needs 128 bytes, and the buffer has 64."),
                     ("«bufferView<array<mat4x4f, 2>>(&b2, i)»", "This view needs 128 bytes, and the buffer has 64."), ("«bufferView<t>(&b2, 48)»", "This view needs 80 bytes, and the buffer has 64."), ("«bufferArrayView<array<f32>>(&b2, 0, 68)»", "This view needs 68 bytes, and the buffer has 64."),
                     ("«bufferArrayView<array<f32>>(&b2, 32, 36)»", "This view needs 68 bytes, and the buffer has 64."), ("«bufferArrayView<array<f32>>(&b2, i, 68)»", "This view needs 68 bytes, and the buffer has 64."), ("«bufferArrayView<u>(&b2, 60, i)»", "This view needs 68 bytes, and the buffer has 64."),
                     ("«bufferView<vec4f>(&b3, 4294967280u)»", "This view would end at 4294967296, and no buffer can have more than 4294967295 bytes."), ("«bufferArrayView<array<f32>>(&b3, 2147483648u, 2147483648u)»", "This view would end at 4294967296, and no buffer can have more than 4294967295 bytes."),
                     // About a number below 0, there is one problem and no more.
                     ("bufferView<vec4f>(&b0, «-1»)", "This has to be at least 0, and not -1."), ("bufferArrayView<t>(&b0, 0, «-16»)", "This has to be at least 0, and not -16."),
                 })
        {
            WgslFlowTests.CheckProblems($"{header} fn f(i : i32) {{ let p = {marked}; }}", message);
        }
    }

    private static void FunctionsGetLargeBuffers()
    {
        static string Need(string function, long bytes, long size) => $"'{function}' needs {bytes} bytes for its views of this buffer, and it has {size}.";
        const string header = "var<workgroup> b : buffer<64>; var<workgroup> c : buffer<128>; @group(0) @binding(0) var<storage> d : buffer; fn view(p : ptr<workgroup, buffer>, i : u32) { let q = bufferView<vec4f>(p, 64); let r = bufferView<vec4f>(p, i); }";
        WgslFlowTests.CheckProblems($"{header} fn f() {{ view(«&b», 0); view(&c, 0); }}", Need("view", 80, 64));
        // It does not matter how the buffer gets there, or whether the view is ever used.
        WgslFlowTests.CheckProblems($"{header} fn f() {{ let p = &b; let q = p; if false {{ view(«q», 0); }} view(«&*p», 0); }}", Need("view", 80, 64), Need("view", 80, 64));
        // A function that only hands on a buffer needs what the other one does, and the largest of all.
        WgslFlowTests.CheckProblems($"{header} fn g(p : ptr<workgroup, buffer>) {{ view(p, 0); let q = bufferView<f32>(p, 124); let r = bufferView<f32>(p, 0); }} fn h(p : ptr<workgroup, buffer>) {{ let q = p; g(q); }} fn f() {{ h(«&b»); h(&c); view(&c, 1); }}", Need("h", 128, 64));
        // If a function says itself how large the buffer is, this counts.
        WgslFlowTests.CheckProblems($"{header} fn g(p : ptr<workgroup, buffer<64>>) {{ view(«p», 0); let q = «bufferView<vec4f>(p, 64)»; }} fn h(p : ptr<workgroup, buffer<128>>) {{ view(p, 0); }} fn f() {{ g(&b); h(&c); }}", Need("view", 80, 64), "This view needs 80 bytes, and the buffer has 64.");
        // Each buffer is looked at by itself, and a function that makes no view of it needs nothing.
        WgslFlowTests.CheckProblems($"{header} fn g(p : ptr<workgroup, buffer>, q : ptr<workgroup, buffer>, r : ptr<workgroup, buffer>) {{ view(q, 0); _ = bufferLength(r); }} fn f() {{ g(&b, «&b», &b); g(&b, &c, &b); }}", Need("g", 80, 64));
        // One of these gets its size with a pipeline, and the other one only when the shader runs. So nothing can be said about them here.
        WgslFlowTests.CheckProblems("override n = 4; var<workgroup> b : buffer<n>; @group(0) @binding(0) var<storage> d : buffer; fn g(p : ptr<storage, buffer>) { let q = bufferView<vec4f>(p, 64); } fn h(p : ptr<workgroup, buffer>) { let q = bufferArrayView<array<f32>>(p, 0, 64); } fn f() { g(&d); h(&b); }");
    }

    private static void ViewsFitLikeTheModel()
    {
        // Name, alignment, the smallest size, and the bytes of each element if there can be more of them.
        (string Name, long Alignment, long Least, long Stride)[] views = [("u32", 4, 4, 0), ("vec3f", 16, 12, 0), ("mat3x2f", 8, 24, 0), ("s", 16, 48, 0), ("array<vec2i>", 8, 8, 8), ("array<vec3i>", 16, 16, 16), ("t", 8, 32, 12), ("v", 16, 20, 4)];
        const string header = "struct v { a : vec4f, b : array<u32> } struct s { a : f32, b : vec3f, @size(8) c : f32 } struct e { a : f32, b : f32, c : f32 } struct t { @align(8) @size(20) a : f32, b : array<e> } ";
        var random = new Random(3);
        int right = 0, wrong = 0;
        for (int round = 0; round < 3000; round++)
        {
            (string name, long alignment, long least, long stride) = views[random.Next(views.Length)];
            long? offset = random.Next(5) == 0 ? null : random.Next(8) == 0 ? random.Next(40) : alignment * random.Next(4);
            bool isArray = stride > 0 && random.Next(2) == 0;
            long? size = !isArray || random.Next(5) == 0 ? null : random.Next(8) == 0 ? random.Next(60) : least + stride * random.Next(3);
            long end = (offset ?? 0) + (size ?? least), all = Math.Max(1, end + 4 * random.Next(-3, 4)) / 4 * 4 + 4;
            bool isRight = (offset ?? 0) % alignment == 0 && (size is null || (size >= least && (size - least) % stride == 0)) && end <= all;

            // The view is made somewhere behind this many calls.
            int depth = random.Next(4);
            string call = isArray ? $"bufferArrayView<{name}>(p, {Write(offset)}, {Write(size)})" : $"bufferView<{name}>(p, {Write(offset)})";
            var source = new StringBuilder($"{header} var<workgroup> b : buffer<{all}>; ");
            for (int i = 0; i < depth; i++)
                source.Append($"fn f{i}(p : ptr<workgroup, buffer>, i : u32) {{ {(i == 0 ? $"let q = {call};" : $"f{i - 1}(p, i);")} }} ");
            source.Append($"fn main(i : u32) {{ let p = &b; {(depth == 0 ? $"let q = {call};" : $"f{depth - 1}(p, i);")} }}");
            (_, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source.ToString());
            Check.Equal(isRight ? 0 : 1, problems.Count, $"How many problems there are in \"{source}\"");
            (right, wrong) = isRight ? (right + 1, wrong) : (right, wrong + 1);
        }

        Check.True(right > 500 && wrong > 500, $"There is enough of both: {right} right views, {wrong} wrong ones.");

        static string Write(long? number) => number is { } value ? $"{value}" : "i";
    }
}
