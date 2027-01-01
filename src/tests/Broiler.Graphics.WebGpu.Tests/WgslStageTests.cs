using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What an entry point gets to, in its own function and in those that it calls.</summary>
internal static class WgslStageTests
{
    private static readonly string[] Stages = ["vertex", "fragment", "compute"];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("each function is for the stages that the specification names", FunctionsHaveTheirStages));
        tests.Add(("a stage uses only the memory that is for it", MemoryHasItsStages));
        tests.Add(("everything that an entry point gets to has to be for its stage", CallsAreFollowed));
        tests.Add(("no entry point has two resources in the same place", ResourcesHaveDifferentPlaces));
        tests.Add(("an entry point has immediate data only once", ImmediateDataIsThereOnce));
        tests.Add(("in any module, a simple model finds the same", ModelFindsTheSame));
        tests.Add(("the time for entry points grows with the length of a module, and not faster", LongModulesAreChecked));
    }

    /// <summary>Writes an entry point with some statements.</summary>
    private static string WriteEntry(string stage, string body, string name = "main") => stage switch
    {
        "vertex" => $"@vertex fn {name}() -> @builtin(position) vec4f {{ {body} return vec4f(); }} ",
        "compute" => $"@compute @workgroup_size(1) fn {name}() {{ {body} }} ",
        _ => $"@fragment fn {name}() {{ {body} }} ",
    };

    private static void FunctionsHaveTheirStages()
    {
        // This list is by hand. What the specification says about it is not in its tables.
        var limits = new Dictionary<string, ShaderStages>();
        foreach ((ShaderStages stages, string names) in new[]
                 {
                     (ShaderStages.Fragment, "dpdx dpdxCoarse dpdxFine dpdy dpdyCoarse dpdyFine fwidth fwidthCoarse fwidthFine textureSample textureSampleBias textureSampleCompare"),
                     (ShaderStages.Compute, "storageBarrier textureBarrier workgroupBarrier workgroupUniformLoad"),
                     (ShaderStages.Fragment | ShaderStages.Compute, "atomicAdd atomicAnd atomicCompareExchangeWeak atomicExchange atomicLoad atomicMax atomicMin atomicOr atomicStore atomicStoreMax atomicStoreMin atomicSub atomicXor"),
                 })
        {
            foreach (string name in names.Split(' '))
                limits.Add(name, stages);
        }

        foreach ((string name, Signature[] signatures) in FunctionModel.All)
        {
            ShaderStages expected = name.StartsWith("subgroup") || name.StartsWith("quad") ? ShaderStages.Fragment | ShaderStages.Compute : limits.GetValueOrDefault(name, ShaderStages.All);
            foreach (Signature signature in signatures)
                Check.Equal(expected, signature.Stages, $"The stages for {signature}");
            limits.Remove(name);
        }

        Check.Equal("", string.Join(" ", limits.Keys), "Functions that are not there");

        // It is the same with a statement.
        const string header = "enable subgroups; @group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var s : sampler; @group(0) @binding(2) var<storage, read_write> a : atomic<u32>; var<workgroup> w : i32; fn add(p : ptr<storage, atomic<u32>, read_write>) { _ = atomicAdd(p, 1); } ";
        foreach ((string marked, string name, string only) in new[]
                 {
                     ("_ = «dpdx»(1.0);", "'dpdx'", "fragment"), ("_ = «textureSample»(t, s, vec2f());", "'textureSample'", "fragment"), ("_ = 1 + «fwidth»(2 * 1.0);", "'fwidth'", "fragment"), ("«workgroupBarrier»();", "'workgroupBarrier'", "compute"), ("«storageBarrier»();", "'storageBarrier'", "compute"),
                     ("_ = «subgroupAdd»(1);", "'subgroupAdd'", "fragment and compute"), ("if «quadSwapX»(1) == 1 { }", "'quadSwapX'", "fragment and compute"), ("«discard»;", "'discard'", "fragment"), ("if false { «discard»; }", "'discard'", "fragment"),
                     ("_ = textureSampleLevel(t, s, vec2f(), 0); _ = textureLoad(t, vec2u(), 0); _ = sin(1); _ = abs(1.5);", "", "vertex and fragment and compute"),
                 })
        {
            foreach (string stage in Stages)
            {
                bool isRight = only.Split(" and ").Contains(stage);
                string body = isRight ? marked.Replace("«", "").Replace("»", "") : marked;
                WgslFlowTests.CheckProblems($"{header}{WriteEntry(stage, body)}", isRight ? [] : [$"{name} is only for {only} shaders, and 'main' is a {stage} shader."]);
            }
        }
    }

    private static void MemoryHasItsStages()
    {
        foreach ((string variable, string name, string only) in new[]
                 {
                     ("var<workgroup> a : array<i32, 4>;", "Memory in 'workgroup'", "compute"), ("@group(0) @binding(0) var<storage, read_write> a : array<i32, 4>;", "Memory in 'storage' with 'read_write'", "fragment and compute"),
                     ("@group(0) @binding(0) var<storage> a : array<i32, 4>;", "", "vertex and fragment and compute"), ("@group(0) @binding(0) var<uniform> a : array<vec4i, 4>;", "", "vertex and fragment and compute"), ("var<private> a : array<i32, 4>;", "", "vertex and fragment and compute"),
                     ("@group(0) @binding(0) var a : texture_storage_2d<rgba8unorm, write>;", "A storage texture with 'write'", "fragment and compute"), ("@group(0) @binding(0) var a : texture_storage_2d<r32uint, read_write>;", "A storage texture with 'read_write'", "fragment and compute"),
                     ("@group(0) @binding(0) var a : texture_storage_2d<r32uint, read>;", "", "vertex and fragment and compute"), ("@group(0) @binding(0) var a : texture_2d<f32>;", "", "vertex and fragment and compute"),
                 })
        {
            foreach (string stage in Stages)
            {
                // It is enough to name it. Nothing has to be read or written.
                bool isRight = only.Split(" and ").Contains(stage);
                string[] bodies = variable.Contains("array") ? ["_ = «a»[0];", "let p = &«a»;", "if false { _ = «a»[1]; }"] : ["_ = «a»;", "_ = textureDimensions(«a»);"];
                foreach (string body in bodies)
                {
                    WgslFlowTests.CheckProblems($"{variable} {WriteEntry(stage, isRight ? body.Replace("«", "").Replace("»", "") : body)}", isRight ? [] : [$"{name} is only for {only} shaders, and 'main' is a {stage} shader."]);
                }
            }
        }
    }

    private static void CallsAreFollowed()
    {
        // What no entry point gets to can be anything.
        WgslFlowTests.CheckProblems($"var<workgroup> w : i32; fn a() {{ discard; }} fn b() {{ a(); workgroupBarrier(); w = 1; _ = dpdx(1.0); }} {string.Concat(Stages.Select(stage => WriteEntry(stage, "", stage)))}");

        // The message says how it gets there. This is told once for each place, and there can be several in a function.
        WgslFlowTests.CheckProblems($"{WriteEntry("vertex", "a();", "v")} fn a() {{ b(); b(); «discard»; }} fn b() {{ _ = «dpdx»(1.0); _ = «dpdx»(1.0); }} {WriteEntry("compute", "b();", "c")} {WriteEntry("vertex", "b();", "w")} {WriteEntry("fragment", "a(); discard;", "f")}",
            "'discard' is only for fragment shaders, and the vertex shader 'v' gets to 'a'.", "'dpdx' is only for fragment shaders, and the vertex shader 'w' gets to 'b'.", "'dpdx' is only for fragment shaders, and the vertex shader 'w' gets to 'b'.");
        WgslFlowTests.CheckProblems($"var<workgroup> w : i32; fn a() -> i32 {{ return «w»; }} fn b() -> i32 {{ return a() + «w»; }} {WriteEntry("compute", "_ = b();", "c")} {WriteEntry("fragment", "_ = b(); _ = «w»;", "f")}",
            "Memory in 'workgroup' is only for compute shaders, and the fragment shader 'f' gets to 'a'.", "Memory in 'workgroup' is only for compute shaders, and the fragment shader 'f' gets to 'b'.", "Memory in 'workgroup' is only for compute shaders, and 'f' is a fragment shader.");

        // A variable is told once for each function, where the function names it first.
        WgslFlowTests.CheckProblems($"@group(0) @binding(0) var<storage, read_write> s : array<i32>; {WriteEntry("vertex", "_ = arrayLength(&«s»); s[0] = 1; _ = s[1];", "v")}", "Memory in 'storage' with 'read_write' is only for fragment and compute shaders, and 'v' is a vertex shader.");
        // Whoever has another thing with the same name has nothing to do with it.
        WgslFlowTests.CheckProblems($"var<workgroup> w : i32; fn dpdx(a : f32) -> f32 {{ return a; }} {WriteEntry("vertex", "let w = 1; _ = w; _ = dpdx(1.0);")}");
    }

    private static void ResourcesHaveDifferentPlaces()
    {
        static string Tell(string second, string first, string entry) => $"'{second}' has the same '@group' and '@binding' as '{first}', and the entry point '{entry}' uses both.";
        const string header = "@group(1) @binding(2) var<uniform> a : vec4f; @group(1) @binding(2) var «b» : texture_2d<f32>; @group(2) @binding(1) var c : sampler; @group(1) @binding(1 + 1u) var<storage> d : f32; ";
        string plain = header.Replace("«", "").Replace("»", "");
        WgslFlowTests.CheckProblems(header + WriteEntry("fragment", "_ = a; _ = b; _ = c;"), Tell("b", "a", "main"));
        WgslFlowTests.CheckProblems(header + WriteEntry("vertex", "if false { _ = textureDimensions(b); } let p = &a; _ = c;"), Tell("b", "a", "main"));
        WgslFlowTests.CheckProblems(plain.Replace(" d ", " «d» ") + WriteEntry("compute", "_ = d; _ = a;"), Tell("d", "a", "main"));

        // It does not matter which one is used first, or where they are in the module. The later one in it is told.
        WgslFlowTests.CheckProblems($"{WriteEntry("fragment", "f(); _ = a;")} fn f() {{ _ = b; }} {header}", Tell("b", "a", "main"));
        // A variable that is no resource has no place, even if it says so. That is told already, and so is a function for two stages.
        WgslFlowTests.CheckProblems($"«@group(0)» @binding(0) var<private> a : i32; «@group(0)» @binding(0) var<private> b : i32; {WriteEntry("fragment", "_ = a; _ = b;")}", [.. Enumerable.Repeat("This is only for resources, and not for variables in the address space 'private'.", 2)]);
        WgslFlowTests.CheckProblems($"{plain} @vertex «@fragment» fn f() {{ _ = a; _ = b; }}", "A function can be an entry point for only one stage.");

        // Different entry points can have different things there, and nobody asks for what none of them uses.
        WgslFlowTests.CheckProblems(plain + string.Concat("abc".Select((name, i) => WriteEntry("fragment", $"_ = {name}; _ = {name}; _ = c;", $"f{i}"))) + "fn f() { _ = a; _ = b; _ = d; }");

        // Here they come from different functions. One problem for each place is enough, even if there are three variables or several entry points.
        WgslFlowTests.CheckProblems($"{header} fn f() {{ _ = a; }} fn g() {{ f(); }} fn h() {{ _ = b; _ = c; }} {WriteEntry("fragment", "g(); h();")}", Tell("b", "a", "main"));
        WgslFlowTests.CheckProblems($"{header} fn f() {{ _ = a; _ = b; }} {WriteEntry("fragment", "f();")} {WriteEntry("compute", "f(); _ = d;", "other")}", Tell("b", "a", "main"));
        WgslFlowTests.CheckProblems($"{plain.Replace(" d ", " «d» ")} @group(0) @binding(0) var x : sampler; @group(0) @binding(0) var «y» : sampler; {WriteEntry("fragment", "_ = b; _ = d; _ = y; _ = x;")}", Tell("d", "b", "main"), Tell("y", "x", "main"));
        // Only the whole place counts, and a number that is wrong is none.
        WgslFlowTests.CheckProblems($"@group(0) @binding(1) var a : sampler; @group(1) @binding(0) var b : sampler; @group(1) @binding(1) var c : sampler; @group(«-1») @binding(0) var d : sampler; @group(«-1») @binding(0) var e : sampler; {WriteEntry("fragment", "_ = a; _ = b; _ = c; _ = d; _ = e;")}",
            "This has to be at least 0, and not -1.", "This has to be at least 0, and not -1.");

        // Any two of many variables are found, also if their numbers are alike, and if there are more places than fit into one round.
        foreach (int count in new[] { 2, 3, 4, 5, 8, 9, 40 })
        {
            foreach ((int first, int second) in new[] { (0, 1), (0, count - 1), (count - 2, count - 1), (count / 2 - 1, count / 2), (count / 2, count - 1) }.Where(pair => pair.Item1 < pair.Item2))
            {
                string variables = string.Concat(Enumerable.Range(0, count).Select(i => $"@group(0) @binding(3) var {(i == second ? $"«a{i}»" : $"a{i}")} : sampler; "));
                string singles = string.Concat(Enumerable.Range(0, count).Select(i => WriteEntry("fragment", $"_ = a{i};", $"f{i}")));
                WgslFlowTests.CheckProblems($"{variables}{singles}{WriteEntry("fragment", $"_ = a{second}; _ = a{first};")}", Tell($"a{second}", $"a{first}", "main"));
            }

            string pairs = string.Concat(Enumerable.Range(0, count).Select(i => $"@group(0) @binding({i}) var a{i} : sampler; @group(0) @binding({i}) var «b{i}» : sampler; "));
            WgslFlowTests.CheckProblems($"{pairs}{WriteEntry("fragment", string.Concat(Enumerable.Range(0, count).Select(i => $"_ = a{i}; _ = b{i};")))}", [.. Enumerable.Range(0, count).Select(i => Tell($"b{i}", $"a{i}", "main"))]);
        }
    }

    private static void ImmediateDataIsThereOnce()
    {
        const string header = "var<immediate> a : i32; var<immediate> «b» : vec4f; ", message = "An entry point can use only one variable in the address space 'immediate', and 'main' uses 'a' and 'b'.";
        foreach (string stage in Stages)
        {
            WgslFlowTests.CheckProblems(header + WriteEntry(stage, "_ = b; _ = a;"), message);
            WgslFlowTests.CheckProblems($"{header} fn f() {{ _ = b; }} {WriteEntry(stage, "f(); _ = &a;")}", message);
            WgslFlowTests.CheckProblems(header.Replace("«", "").Replace("»", "") + WriteEntry(stage, "_ = a; _ = a;", "f") + WriteEntry(stage, "_ = b;", "g") + "fn h() { _ = a; _ = b; }");
        }
    }

    private static void ModelFindsTheSame()
    {
        // Places with their stages. The first three are memory, and have to be told where a function names them first.
        (string Code, string Only)[] uses = [("_ = w; ", "compute"), ("s = 1; ", "fragment compute"), ("_ = t; ", "fragment compute"), ("discard; ", "fragment"), ("_ = dpdx(1.0); ", "fragment"), ("workgroupBarrier(); ", "compute"), ("_ = 1; ", "vertex fragment compute")];
        const string header = "var<workgroup> w : i32; @group(9) @binding(0) var<storage, read_write> s : i32; @group(9) @binding(1) var t : texture_storage_2d<rgba8unorm, write>; ";
        var random = new Random(5);
        (int right, int wrongUses, int wrongPlaces) = (0, 0, 0);
        for (int round = 0; round < 1500; round++)
        {
            // Some variables have the same place, and some are immediate data.
            int count = random.Next(2, 9);
            string[] places = [.. Enumerable.Range(0, count).Select(_ => random.Next(6) == 0 ? "immediate" : $"@group({random.Next(2)}) @binding({random.Next(3)})")];
            var source = new StringBuilder(header + string.Concat(places.Select((place, i) => place == "immediate" ? $"var<immediate> x{i} : i32; " : $"{place} var<uniform> x{i} : i32; ")));

            // For each function, everything that it gets to: variables, and the places in the source that are not for all stages.
            var functions = new List<(HashSet<int> Variables, HashSet<(int Start, string Only)> Uses)>();
            var entries = new Dictionary<string, int>();
            HashSet<int> expected = [];
            for (int i = 0; i < 7; i++)
            {
                string stage = random.Next(3) == 0 ? Stages[random.Next(3)] : "";
                var function = (Variables: new HashSet<int>(), Uses: new HashSet<(int Start, string Only)>());
                string frame = stage == "" ? $"fn f{i}() {{ }} " : WriteEntry(stage, "", $"f{i}");
                source.Append(frame[..(frame.LastIndexOf('{') + 2)]);
                HashSet<string> named = [];
                for (int j = random.Next(5); j >= 0; j--)
                {
                    int callee = random.Next(i + 1);
                    switch (random.Next(4))
                    {
                        case 0 when callee < i && !entries.ContainsKey($"f{callee}"):
                            source.Append($"f{callee}(); ");
                            function.Variables.UnionWith(functions[callee].Variables);
                            function.Uses.UnionWith(functions[callee].Uses);
                            break;
                        case 1 or 2:
                            int variable = random.Next(count);
                            source.Append($"_ = x{variable}; ");
                            function.Variables.Add(variable);
                            break;
                        default:
                            (string code, string only) = uses[random.Next(uses.Length)];
                            bool isMemory = Array.FindIndex(uses, use => use.Code == code) < 3;
                            if (!isMemory || named.Add(code))
                                function.Uses.Add((source.Length + (code.StartsWith("_ = ") ? 4 : 0), only));
                            source.Append(code);
                            break;
                    }
                }

                source.Append(frame[(frame.LastIndexOf('{') + 2)..]);
                functions.Add(function);
                if (stage == "")
                    continue;
                entries.Add($"f{i}", i);
                expected.UnionWith(function.Uses.Where(use => !use.Only.Split(' ').Contains(stage)).Select(use => use.Start));
            }

            (_, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source.ToString());
            Problem[] found = [.. problems.Where(problem => problem.Message.Contains(" is only for "))];
            Check.Equal(string.Join(" ", expected.Order()), string.Join(" ", found.Select(problem => problem.Start).Order()), $"What is not for its stage in \"{source}\"");

            // Every place that is there twice is told once, and the message names two variables and an entry point that really uses both.
            HashSet<string> twice = [.. entries.Values.SelectMany(entry => functions[entry].Variables.GroupBy(variable => places[variable]).Where(group => group.Count() > 1).Select(group => group.Key))];
            var told = new List<string>();
            foreach (Problem problem in problems.Except(found))
            {
                Match match = Regex.Match(problem.Message, @"^'x(?<two>\d)' has the same '@group' and '@binding' as 'x(?<one>\d)', and the entry point '(?<entry>f\d)' uses both\.$|'immediate', and '(?<entry>f\d)' uses 'x(?<one>\d)' and 'x(?<two>\d)'\.$");
                (int one, int two) = (int.Parse(match.Groups["one"].Value), int.Parse(match.Groups["two"].Value));
                Check.True(one < two && functions[entries[match.Groups["entry"].Value]].Variables.IsSupersetOf([one, two]) && places[one] == places[two] && source.ToString(problem.Start, problem.Length) == $"x{two}", $"{problem} is right about \"{source}\"");
                told.Add(places[one]);
            }

            Check.Equal(string.Join(" ", twice.Order()), string.Join(" ", told.Order()), $"Which places are there twice in \"{source}\"");
            (right, wrongUses, wrongPlaces) = (right + (problems.Count == 0 ? 1 : 0), wrongUses + expected.Count, wrongPlaces + twice.Count);
        }

        Check.True(right > 200 && wrongUses > 500 && wrongPlaces > 200, $"There is enough of everything: {right} right modules, {wrongUses} wrong uses, {wrongPlaces} places that are there twice.");
    }

    private static void LongModulesAreChecked()
    {
        const int count = 5_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        static string WriteLast(int i, string text) => i == 0 ? "" : text;
        var watch = Stopwatch.StartNew();
        (string Source, int Problems)[] sources =
        [
            // Each function calls the one before, and uses a resource of its own. Two of them have the same place each time.
            ($"{Write(count, i => $"@group(0) @binding({i / 2}) var a{i} : sampler; fn f{i}() {{ _ = a{i}; {WriteLast(i, $"f{i - 1}();")} }} ")} {Write(count, i => WriteEntry("fragment", "f0();", $"m{i}"))}", 0),
            ($"{Write(count, i => $"@group(0) @binding({i / 2}) var a{i} : sampler; fn f{i}() {{ _ = a{i}; {WriteLast(i, $"f{i - 1}();")} }} ")} {Write(count, i => WriteEntry("fragment", $"f{i}();", $"m{i}"))}", ProblemList.Most),
            // All have the same place, and every second entry point is for another stage.
            ($"{Write(count, i => $"@group(0) @binding(0) var a{i} : sampler; ")} {Write(count, i => WriteEntry(Stages[i % 3], $"_ = a{i};", $"m{i}"))}", 0), ($"{Write(count, i => $"@group(0) @binding(0) var a{i} : sampler; ")} {WriteEntry("fragment", Write(count, i => $"_ = a{i};"))}", 1),
            // Every function calls many others, and the last one does what only one stage can do.
            ($"fn f0() {{ {Write(count, _ => "_ = dpdx(1.0);")} }} {Write(300, i => $"fn f{i + 1}() {{ {Write(i + 1, j => $"f{j}();")} }} ")} {Write(count, i => WriteEntry("fragment", "f300();", $"m{i}"))}", 0),
            ($"fn f0() {{ {Write(count, _ => "_ = dpdx(1.0);")} }} {Write(300, i => $"fn f{i + 1}() {{ {Write(i + 1, j => $"f{j}();")} }} ")} {Write(count, i => WriteEntry("vertex", "f300();", $"m{i}"))}", ProblemList.Most),
            // Many entry points with many values, and many members with all attributes.
            ($"struct s {{ {Write(1000, i => $"@location({i}) a{i} : f32, ")} }} {Write(count / 2, i => $"@fragment fn m{i}(a : s) {{ }} ")}", 0), ($"struct s {{ {Write(count, i => $"@location({i}) @interpolate(flat) @align(16) @size(64) a{i} : vec3f, ")} }}", 0),
            // Arrays that are in each other as often as they can be, and many arrays of the last one.
            ($"{Write(250, i => $"alias a{i} = array<{(i == 0 ? "i32" : $"a{i - 1}")}, 1>; ")} {Write(count, i => $"alias b{i} = array<a249, 1>; ")}", 0),
        ];
        foreach ((string source, int problems) in sources)
            Check.Equal(problems, WgslFlowTests.FindProblems(source).Problems.Count, $"How many problems there are with \"{source[..80]}…\"");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
    }
}
