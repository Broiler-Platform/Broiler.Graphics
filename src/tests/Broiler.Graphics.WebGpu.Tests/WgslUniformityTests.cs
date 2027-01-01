using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Functions that invocations have to call together, and what can keep some of them from getting there.</summary>
internal static class WgslUniformityTests
{
    // What the functions in these tests use: memory to which nobody can write, such as "block" and "fixed", and memory that others can change, such as "open" and "cells".
    private const string Header = """
        enable subgroups; struct Pair { a : u32, b : u32 } const known = 1u; override late : u32 = 1; var<private> own : u32;
        var<workgroup> cells : array<u32, 4>; var<workgroup> one : u32; var<workgroup> counter : atomic<u32>; @group(0) @binding(0) var<uniform> block : vec4u;
        @group(0) @binding(1) var<storage> fixed : array<u32, 4>; @group(0) @binding(2) var<storage, read_write> open : array<u32, 4>; @group(0) @binding(3) var<storage, read_write> any_length : array<u32>;
        @group(0) @binding(4) var t : texture_2d<f32>; @group(0) @binding(5) var s : sampler; @group(0) @binding(6) var stored : texture_storage_2d<r32uint, read>;
        @group(0) @binding(7) var written : texture_storage_2d<r32uint, read_write>; @group(0) @binding(8) var depth : texture_depth_2d; @group(0) @binding(9) var compare : sampler_comparison;
        @group(0) @binding(10) var<storage> bytes : buffer; var<workgroup> more_bytes : buffer<64>; var<immediate> data : vec4u;
        """;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the examples of the specification about uniformity are judged as it says", ExamplesAreJudgedAsTheySay));
        tests.Add(("each built-in function has the rule that the specification has for it", FunctionsHaveTheirRules));
        tests.Add(("functions that need all invocations are right only where all of them get to", FunctionsNeedAllInvocations));
        tests.Add(("a value is the same for all invocations or not, by what it is made of", ValuesAreTheSameOrNot));
        tests.Add(("an input is the same for all invocations or not, by what it is", InputsAreTheSameOrNot));
        tests.Add(("ways are together again at their end, unless some invocations may have left", WaysComeTogether));
        tests.Add(("a variable depends on all assignments that can have come before", VariablesDependOnAssignments));
        tests.Add(("what a pointer changes is changed in its variable", PointersLeadToVariables));
        tests.Add(("a function hands on what it needs, and what it gives back", FunctionsHandOn));
        tests.Add(("what is the same in a subgroup does not have to be the same outside of it", SubgroupsAreLookedAtByThemselves));
        tests.Add(("a filter is for what it stands in front of, and for nothing else", FiltersHaveTheirPlaces));
        tests.Add(("a filter for a rule that nobody knows is worth a warning", UnknownRulesGiveWarnings));
        tests.Add(("a message about uniformity says what decides, and what can differ", MessagesSayTheReason));
        tests.Add(("each value that decides makes one problem, and the worst one comes first", EachValueMakesOneProblem));
        tests.Add(("in any function, a simple model finds the same calls", ModelFindsTheSame));
        tests.Add(("the time for uniformity grows with the length of a function, and not faster", LongFunctionsAreChecked));
    }

    /// <summary>Writes a compute shader. Each invocation has another "id", and all of a workgroup have the same "group".</summary>
    private static string WriteCompute(string body, string declarations = "") =>
        $"{Header} {declarations} @compute @workgroup_size(4) fn main(@builtin(local_invocation_index) id : u32, @builtin(workgroup_id) group : vec3u) {{ {body} }}";

    /// <summary>Writes a fragment shader. Each invocation has another "place".</summary>
    private static string WriteFragment(string body, string declarations = "") => $"{Header} {declarations} @fragment fn main(@builtin(position) place : vec4f) {{ {body} }}";

    /// <summary>Checks what is wrong with modules, but not what the messages say. In them, the place of each error is between « and ».</summary>
    private static void CheckPlaces(IEnumerable<string> modules)
    {
        foreach (string marked in modules)
        {
            var source = new MarkedSource(marked);
            var found = new StringBuilder(source.Text);
            foreach (Problem problem in WgslFlowTests.FindProblems(source.Text).Problems.Where(problem => problem.Severity == Severity.Error).OrderByDescending(problem => problem.Start))
                found.Insert(problem.Start + problem.Length, '»').Insert(problem.Start, '«');
            Check.Equal(marked.Replace(Header, "…"), $"{found}".Replace(Header, "…"), "What is wrong");
        }
    }

    private static void CheckBodies(params string[] bodies) => CheckPlaces(bodies.Select(body => WriteCompute(body)));

    private static void CheckCalls(string declarations, params string[] bodies) => CheckPlaces(bodies.Select(body => WriteCompute(body, declarations)));

    private static void ExamplesAreJudgedAsTheySay()
    {
        const string rule = " The rule for this is 'derivative_uniformity'.";
        WgslFlowTests.CheckProblems("""
            @group(0) @binding(0) var t : texture_2d<f32>;
            @group(0) @binding(1) var s : sampler;

            @fragment
            fn main(@builtin(position) pos : vec4<f32>) {
              if (‹pos.x < 0.5) {
                // Invalid textureSample function call.
                _ = «textureSample(t, s, pos.xy)»;
              }
            }
            """, $"All invocations of a draw have to call 'textureSample' together. The value in {{0}} decides about this, and it depends on 'pos', which can be different in each of them.{rule}");
        WgslFlowTests.CheckProblems("""
            @group(0) @binding(0) var<storage, read_write> a : i32;
            @group(0) @binding(1) var<uniform> b : i32;

            @compute @workgroup_size(16,1,1)
            fn main() {
              var x : i32;
              x = a;
              if ‹x > 0 {
                // Invalid barrier function call.
                «workgroupBarrier()»;
              }
              x = b;
              if x < 0 {
                // Valid barrier function call.
                storageBarrier();
              }
            }
            """, "All invocations of a workgroup have to call 'workgroupBarrier' together. The value in {0} decides about this, and it depends on 'a', which can be different in each of them.");
        WgslFlowTests.CheckProblems("""
            struct Inputs {
              // workgroup_id is a uniform built-in value.
              @builtin(workgroup_id) wgid : vec3<u32>,
              // local_invocation_index is a non-uniform built-in value.
              @builtin(local_invocation_index) lid : u32
            }

            @compute @workgroup_size(16,1,1)
            fn main(inputs : Inputs) {
              // This comparison is always uniform,
              // but the analysis cannot determine that.
              if ‹inputs.wgid.x == 1 {
                «workgroupBarrier()»;
              }
            }
            """, "All invocations of a workgroup have to call 'workgroupBarrier' together. The value in {0} decides about this, and it depends on 'inputs' with its member 'lid', which can be different in each of them.");
        WgslFlowTests.CheckProblems("""
            @compute @workgroup_size(16,1,1)
            fn main(@builtin(workgroup_id) wgid : vec3<u32>,
                    @builtin(local_invocation_index) lid : u32) {
              // The uniformity analysis can now correctly determine this comparison is
              // always uniform.
              if wgid.x == 1 {
                // Valid barrier function call.
                workgroupBarrier();
              }
            }
            """);
        WgslFlowTests.CheckProblems("""
            @compute @workgroup_size(16,1,1)
            fn main(@builtin(local_invocation_index) lid : u32) {
              for (var i = 0u; i < 10; i++) {
                «workgroupBarrier()»;
                if ‹(lid + i) > 7 {
                  break;
                }
              }
            }
            """, "All invocations of a workgroup have to call 'workgroupBarrier' together. The value in {0} decides about this, and it depends on 'lid', which can be different in each of them.");
        WgslFlowTests.CheckProblems("""
            fn scale(in1 : f32, in2 : f32) -> f32 {
              let v = in1 / in2;
              return v;
            }

            @group(0) @binding(0) var t : texture_2d<f32>;
            @group(0) @binding(1) var s : sampler;

            @fragment
            fn main(@builtin(position) pos : vec4<f32>) {
              let tmp = scale(pos.x, 0.5);
              if ‹tmp > 1.0 {
                _ = «textureSample(t, s, pos.xy)»;
              }
            }
            """, $"All invocations of a draw have to call 'textureSample' together. The value in {{0}} decides about this, and it depends on 'pos', which can be different in each of them.{rule}");
    }

    private static void FunctionsHaveTheirRules()
    {
        // This list is by hand: which functions have a rule, which of them give invocations something else with the same arguments, and what has to be the same.
        const string derivatives = "dpdx dpdxCoarse dpdxFine dpdy dpdyCoarse dpdyFine fwidth fwidthCoarse fwidthFine textureSample textureSampleBias textureSampleCompare";
        const string alike = "subgroupAdd subgroupAll subgroupAnd subgroupAny subgroupBallot subgroupBroadcast subgroupBroadcastFirst subgroupMax subgroupMin subgroupMul subgroupOr subgroupXor";
        const string others = "subgroupElect subgroupExclusiveAdd subgroupExclusiveMul subgroupInclusiveAdd subgroupInclusiveMul subgroupShuffle subgroupShuffleDown subgroupShuffleUp subgroupShuffleXor quadBroadcast quadSwapDiagonal quadSwapX quadSwapY";
        var expected = new Dictionary<string, (TriggeringRule Rule, Uniformity Uniformity, int? SameArgument)>();
        foreach ((string names, TriggeringRule rule, Uniformity uniformity) in new[]
                 {
                     ("storageBarrier textureBarrier workgroupBarrier workgroupUniformLoad", TriggeringRule.Synchronization, Uniformity.All), (derivatives, TriggeringRule.DerivativeUniformity, Uniformity.None),
                     (alike, TriggeringRule.SubgroupUniformity, Uniformity.Subgroup), (others, TriggeringRule.SubgroupUniformity, Uniformity.None),
                 })
        {
            foreach (string name in names.Split(' '))
                expected.Add(name, (rule, uniformity, name switch { "workgroupUniformLoad" => 0, "subgroupShuffleUp" or "subgroupShuffleDown" or "subgroupShuffleXor" => 1, _ => null }));
        }

        foreach ((string name, Signature[] signatures) in FunctionModel.All)
        {
            foreach (Signature signature in signatures)
                Check.Equal(expected.GetValueOrDefault(name, (TriggeringRule.None, Uniformity.All, null)), (signature.Rule, signature.Uniformity, signature.SameArgument), $"What is special about {signature}");
            expected.Remove(name);
        }

        Check.Equal("", string.Join(" ", expected.Keys), "Functions that are not there");
        Check.Equal("derivative_uniformity subgroup_uniformity", string.Join(" ", TriggeringRuleTable.All.Select(rule => rule.Name)), "The rules that have a name");
    }

    private static void FunctionsNeedAllInvocations()
    {
        string[] barriers = ["workgroupBarrier()", "storageBarrier()", "textureBarrier()"];
        string[] subgroups =
        [
            "subgroupAdd(1)", "subgroupAll(true)", "subgroupAnd(1u)", "subgroupAny(true)", "subgroupBallot(true)", "subgroupBroadcast(1, 0u)", "subgroupBroadcastFirst(1)", "subgroupElect()", "subgroupExclusiveAdd(1)", "subgroupExclusiveMul(1)",
            "subgroupInclusiveAdd(1)", "subgroupInclusiveMul(1)", "subgroupMax(1)", "subgroupMin(1)", "subgroupMul(1)", "subgroupOr(1u)", "subgroupShuffle(1, 0u)", "subgroupShuffleDown(1, 0u)", "subgroupShuffleUp(1, 0u)", "subgroupShuffleXor(1, 0u)",
            "subgroupXor(1u)", "quadBroadcast(1, 0u)", "quadSwapDiagonal(1)", "quadSwapX(1)", "quadSwapY(1)",
        ];
        string[] derivatives =
        [
            "dpdx(1.)", "dpdxCoarse(1.)", "dpdxFine(1.)", "dpdy(1.)", "dpdyCoarse(1.)", "dpdyFine(1.)", "fwidth(1.)", "fwidthCoarse(1.)", "fwidthFine(1.)", "textureSample(t, s, vec2f())", "textureSampleBias(t, s, vec2f(), 1.)", "textureSampleCompare(depth, compare, vec2f(), 1.)",
        ];
        foreach (string call in barriers)
            CheckBodies($"{call};", $"if id > 0 {{ «{call}»; }}", $"if group.x > 0 {{ {call}; }}");
        foreach (string call in subgroups.Append("workgroupUniformLoad(&one)"))
            CheckBodies($"_ = {call};", $"if id > 0 {{ _ = «{call}»; }}", $"if group.x > 0 {{ _ = {call}; }}");
        foreach (string call in derivatives.Concat(subgroups))
            CheckPlaces([WriteFragment($"_ = {call};"), WriteFragment($"if place.x > 0 {{ _ = «{call}»; }}"), WriteFragment($"if block.x > 0 {{ _ = {call}; }}")]);

        // All others are right everywhere.
        string[] free = ["textureSampleLevel(t, s, vec2f(), 0)", "textureSampleCompareLevel(depth, compare, vec2f(), 1.)", "textureSampleGrad(t, s, vec2f(), vec2f(), vec2f())", "textureGather(0, t, s, vec2f())", "textureLoad(t, vec2u(), 0)", "textureDimensions(t)", "arrayLength(&any_length)", "sin(1.)"];
        foreach (string call in free)
            CheckPlaces([WriteFragment($"if place.x > 0 {{ _ = {call}; }}")]);
        CheckBodies("if id > 0 { atomicStore(&counter, 1); _ = atomicLoad(&counter); own = 1; open[id] = 1; }");

        // These need the same argument as well, and only this one.
        CheckBodies("_ = workgroupUniformLoad(«&cells[id]»);", "_ = workgroupUniformLoad(&cells[group.x]);", "let p = &cells[id]; _ = workgroupUniformLoad(«p»);", "_ = subgroupShuffleUp(id, group.x);", "_ = subgroupShuffleUp(1, «id»);", "_ = subgroupShuffleDown(1, «id»);",
            "_ = subgroupShuffleXor(1, «id + 1»);", "_ = subgroupShuffle(1, id);", "_ = subgroupAdd(id);", "if id > 0 { _ = «subgroupShuffleUp(1, id)»; }");
    }

    private static void ValuesAreTheSameOrNot()
    {
        // For each value, whether a barrier can be behind a condition with it, and whether a subgroup operation can be there.
        (string Values, bool IsSame, bool IsSameInSubgroup)[] compute =
        [
            ("1u; known; late; group.x; block.x; data.x; fixed[0]; fixed[group.x]; Pair(1, 2).a; array(1u, 2u)[1]; vec2u(group.xy).y; select(1u, block.x, late > 1); max(block.x, 2); u32(1 + i32(fixed[1]))", true, true),
            ("workgroupUniformLoad(&one); workgroupUniformLoad(&counter); arrayLength(&any_length); textureDimensions(written).x; textureDimensions(t).x; textureLoad(stored, vec2u()).x; u32(textureLoad(t, vec2u(), 0).x)", true, true),
            ("id; own; open[0]; cells[0]; one; fixed[id]; block[id % 4]; array(1u, 2u)[id]; array(1u, id)[0]; Pair(id, 1).b; vec2u(id, 1).y; select(1u, id, late > 1); max(id, 2); -i32(id); ~id; id + group.x; group.x * id; id - id; select(1u, 2u, id > 0)", false, false),
            ("atomicLoad(&counter); atomicAdd(&counter, 1); atomicSub(&counter, 1); atomicMax(&counter, 1); atomicMin(&counter, 1); atomicAnd(&counter, 1); atomicOr(&counter, 1); atomicXor(&counter, 1); atomicExchange(&counter, 1)", false, false),
            ("atomicCompareExchangeWeak(&counter, 1, 2).old_value; textureLoad(written, vec2u()).x; textureLoad(stored, vec2u(id)).x; u32(textureLoad(t, vec2u(), id).x)", false, false),
            ("subgroupAdd(1u); subgroupAnd(1u); subgroupBallot(true).x; subgroupBroadcast(1u, 0); subgroupBroadcastFirst(1u); subgroupMax(1u); subgroupMin(1u); subgroupMul(1u); subgroupOr(1u); subgroupXor(1u)", false, true),
            ("subgroupAdd(group.x); subgroupAdd(subgroupAdd(1u)); subgroupAdd(1u) + group.x; select(1u, 2u, subgroupAll(true)); select(1u, 2u, subgroupAny(true))", false, true),
            ("subgroupAdd(id); subgroupBroadcastFirst(id); subgroupAdd(1u) + id; select(1u, 2u, subgroupAny(id > 0)); subgroupExclusiveAdd(1u); subgroupExclusiveMul(1u); subgroupInclusiveAdd(1u); subgroupInclusiveMul(1u)", false, false),
            ("subgroupShuffle(1u, 0); subgroupShuffleUp(1u, 0); subgroupShuffleDown(1u, 0); subgroupShuffleXor(1u, 0); quadBroadcast(1u, 0); quadSwapX(1u); quadSwapY(1u); quadSwapDiagonal(1u); select(1u, 2u, subgroupElect())", false, false),
        ];
        foreach ((string values, bool isSame, bool isSameInSubgroup) in compute)
        {
            foreach (string value in values.Split("; "))
            {
                CheckBodies(isSame ? $"if ({value}) > 1 {{ workgroupBarrier(); }}" : $"if ({value}) > 1 {{ «workgroupBarrier()»; }}",
                    isSameInSubgroup ? $"if ({value}) > 1 {{ _ = subgroupAdd(1); }}" : $"if ({value}) > 1 {{ _ = «subgroupAdd(1)»; }}");
            }
        }

        // Derivatives are for fragment shaders, and there is nothing to be sure of about what they give back.
        foreach (string value in "place.x; dpdx(1.); dpdyFine(f32(block.x)); fwidthCoarse(1.); textureSample(t, s, vec2f()).x; textureSampleBias(t, s, vec2f(), 0.).x; textureSampleCompare(depth, compare, vec2f(), 0.); textureSampleLevel(t, s, place.xy, 0).x".Split("; "))
            CheckPlaces([WriteFragment($"if {value} > 1 {{ _ = «dpdx(1.)»; }}"), WriteFragment($"if {value} > 1 {{ _ = «subgroupAdd(1)»; }}")]);
        foreach (string value in "f32(block.x); textureSampleLevel(t, s, vec2f(), 0).x; textureLoad(t, vec2u(), 0).x; textureGather(0, t, s, vec2f()).x".Split("; "))
            CheckPlaces([WriteFragment($"if {value} > 1 {{ _ = dpdx(1.); }}"), WriteFragment($"if {value} > 1 {{ _ = subgroupAdd(1); }}")]);

        // Only the rules count, and not what a value really is. What is right of && and || is only for those that get there.
        CheckBodies("if false && id > 0 { «workgroupBarrier()»; }", "if true || id > 0 { «workgroupBarrier()»; }", "if id > 0 && false { «workgroupBarrier()»; }", "if id > 0 || group.x > 0 { «workgroupBarrier()»; }", "if group.x > 0 && block.x > 0 { workgroupBarrier(); }",
            "_ = id > 0 && «subgroupAny(true)»;", "_ = id > 0 || «subgroupAny(true)»;", "_ = subgroupAny(true) && id > 0;", "_ = group.x > 0 && subgroupAny(true);", "_ = (id > 0 && group.x > 0) || «subgroupAny(true)»;", "_ = (id > 0 && group.x > 0); _ = subgroupAny(true);",
            "_ = id > 0 || (block.x > 0 && «subgroupAny(true)»);", "_ = (id > 0) & subgroupAny(true);", "if group.x > 0 && subgroupAny(true) { _ = subgroupAny(true); }", "_ = id > 0 && «workgroupUniformLoad(&cells[id])» > 0;");
    }

    private static void InputsAreTheSameOrNot()
    {
        // For each input, its type, and for whom it is the same.
        foreach ((string stage, string call, string inputs) in new[]
                 {
                     ("@compute @workgroup_size(1)", "workgroupBarrier()", "local_invocation_id:vec3u:none local_invocation_index:u32:none global_invocation_id:vec3u:none global_invocation_index:u32:none workgroup_index:u32:none workgroup_id:vec3u:all num_workgroups:vec3u:all subgroup_invocation_id:u32:none subgroup_id:u32:subgroup subgroup_size:u32:all num_subgroups:u32:all"),
                     ("@fragment", "dpdx(1.)", "position:vec4f:none front_facing:bool:none sample_index:u32:none sample_mask:u32:none primitive_index:u32:none subgroup_invocation_id:u32:none subgroup_size:u32:none"),
                 })
        {
            foreach (string[] input in inputs.Split(' ').Select(input => input.Split(':')))
            {
                (string name, string type, string same) = (input[0], input[1], input[2]);
                foreach ((string needed, bool isRight) in new[] { (call, same == "all"), ("subgroupElect()", same != "none") })
                {
                    string marked = isRight ? needed : $"«{needed}»", statement = needed == "workgroupBarrier()" ? $"{marked};" : $"_ = {marked};";
                    CheckPlaces([$"enable subgroups, primitive_index; {stage} fn main(@builtin({name}) x : {type}) {{ if {WriteCondition("x")} {{ {statement} }} }}"]);

                    // In a structure, another member can be what makes the difference, and it does not matter which of them is asked for.
                    string other = stage == "@fragment" || name == "num_workgroups" ? "" : "@builtin(num_workgroups) y : vec3u, ";
                    foreach (string condition in other == "" ? [WriteCondition("inputs.x")] : new[] { WriteCondition("inputs.x"), "inputs.y.x > 0" })
                        CheckPlaces([$"enable subgroups, primitive_index; struct Inputs {{ {other}@builtin({name}) x : {type} }} {stage} fn main(inputs : Inputs) {{ if {condition} {{ {statement} }} }}"]);
                }

                string WriteCondition(string value) => type switch { "bool" => value, "u32" => $"{value} > 0", _ => $"{value}.x > 0" };
            }
        }

        // What comes from the stage before has a value for each invocation, even if it is flat.
        CheckPlaces(["@fragment fn main(@location(0) x : f32) { if x > 0 { _ = «dpdx(1.)»; } }", "@fragment fn main(@location(0) @interpolate(flat) x : u32) { if x > 0 { _ = «dpdx(1.)»; } }", "struct In { @location(0) x : f32 } @fragment fn main(in : In) { if in.x > 0 { _ = «dpdx(1.)»; } }"]);
    }

    private static void WaysComeTogether() => CheckBodies(
        // Behind a condition, all are together again. But some may have left the function, and then nobody knows.
        "if id > 0 { } workgroupBarrier();", "if id > 0 { } else { } workgroupBarrier();", "if id > 0 { return; } «workgroupBarrier()»;", "if id > 0 { } else { return; } «workgroupBarrier()»;", "{ if id > 0 { return; } } «workgroupBarrier()»;", "if group.x > 0 { return; } workgroupBarrier();",
        "if id > 0 { } else if group.x > 0 { «workgroupBarrier()»; }", "if group.x > 0 { workgroupBarrier(); } else if id > 0 { } else { «storageBarrier()»; }", "if group.x > 0 { return; } else if id > 0 { } else { } workgroupBarrier();", "if group.x > 0 { } else if id > 0 { return; } else { } «workgroupBarrier()»;",
        "if group.x > 0 { if id > 0 { } workgroupBarrier(); }", "if id > 0 { if group.x > 0 { «workgroupBarrier()»; } } workgroupBarrier();",
        // This looks only at where each statement can lead to. So it does not matter that no way leads from the inner condition to the barrier.
        "if group.x > 0 { if id > 0 { return; } else { return; } } «workgroupBarrier()»;",
        // The same with a switch. What ends only the switch is no way out.
        "switch id { default { «workgroupBarrier()»; } }", "switch group.x { case 1 { workgroupBarrier(); } default { storageBarrier(); } }", "switch id { case 1 { break; } default { } } workgroupBarrier();", "switch id { case 1 { return; } default { } } «workgroupBarrier()»;",
        "switch group.x { case 1 { if id > 0 { break; } «workgroupBarrier()»; } default { workgroupBarrier(); } } workgroupBarrier();", "switch group.x { case 1 { if id > 0 { return; } } default { workgroupBarrier(); } } «workgroupBarrier()»;",
        // Behind a loop, all are together again. In the loop, some may have gone to the next round or out of it.
        "loop { if id > 0 { break; } } workgroupBarrier();", "loop { if id > 0 { break; } «workgroupBarrier()»; }", "loop { «workgroupBarrier()»; if id > 0 { break; } }", "loop { if id > 0 { continue; } «workgroupBarrier()»; if group.x > 0 { break; } }", "loop { if group.x > 0 { continue; } workgroupBarrier(); if block.x > 0 { break; } }",
        "loop { «workgroupBarrier()»; if group.x > 0 { break; } if id > 0 { continue; } else { continue; } } storageBarrier();", "loop { if id > 0 { return; } if group.x > 0 { break; } } «workgroupBarrier()»;", "loop { if group.x > 0 { return; } if block.x > 0 { break; } workgroupBarrier(); } workgroupBarrier();",
        // If no way leads to a next round, there is none.
        "loop { workgroupBarrier(); if id > 0 { break; } break; } workgroupBarrier();", "loop { workgroupBarrier(); if id > 0 { break; } else { return; } } «storageBarrier()»;", "loop { if id > 0 { return; } break; } «workgroupBarrier()»;", "while subgroupAdd(id) > 1 { break; }", "while group.x > 0 { workgroupBarrier(); if id > 0 { break; } return; } «storageBarrier()»;",
        // The end of a loop, which is a part of each round.
        "loop { workgroupBarrier(); continuing { storageBarrier(); break if group.x > 0; } }", "loop { «workgroupBarrier()»; continuing { break if id > 0; } } storageBarrier();", "loop { continuing { «workgroupBarrier()»; break if id > 0; } }", "loop { if id > 0 { continue; } continuing { «workgroupBarrier()»; break if group.x > 0; } }",
        "loop { if id > 0 { break; } continuing { «workgroupBarrier()»; } }", "loop { if group.x > 0 { break; } continuing { if id > 0 { «workgroupBarrier()»; } } }",
        // The same with a head.
        "for (var i = 0u; i < id; i++) { } workgroupBarrier();", "for (var i = 0u; i < id; i++) { «workgroupBarrier()»; }", "for (var i = 0u; i < 4; i++) { workgroupBarrier(); }", "for (var i = 0u; i < 4; i++) { if id > i { continue; } } workgroupBarrier();", "for (var i = 0u; i < 4; i++) { if id > i { continue; } «workgroupBarrier()»; }",
        "for (var i = 0u; i < 4; «workgroupBarrier()») { if id > i { break; } i++; }", "for (var i = 0u; i < 4; workgroupBarrier()) { i++; }", "for (var i = id; i < 4; i++) { «workgroupBarrier()»; }", "for (var i = 0u; i < 4; i += id) { «workgroupBarrier()»; }", "for (;;) { if id > 0 { break; } } workgroupBarrier();",
        "while id > 0 { } workgroupBarrier();", "while id > 0 { «workgroupBarrier()»; }", "while group.x > 0 { workgroupBarrier(); }", "while group.x > 0 { workgroupBarrier(); if block.x > 0 { return; } } storageBarrier();", "while id > 0 { return; } «workgroupBarrier()»;",
        // Loops in loops.
        "loop { loop { if id > 0 { break; } } workgroupBarrier(); if group.x > 0 { break; } }", "loop { loop { if id > 0 { return; } break; } «workgroupBarrier()»; break; }", "loop { if group.x > 0 { break; } loop { if group.y > 0 { break; } «workgroupBarrier()»; } if id > 0 { break; } }",
        // A way that ends here does not count, and neither does what nobody gets to.
        "return; if id > 0 { workgroupBarrier(); }", "loop { break; if id > 0 { workgroupBarrier(); } }", "loop { break; continuing { if id > 0 { workgroupBarrier(); } } }", "if id > 0 { return; workgroupBarrier(); }", "loop { if group.x > 0 { break; } continue; continuing { if id > 0 { «workgroupBarrier()»; } } }");

    private static void VariablesDependOnAssignments()
    {
        CheckBodies(
            // A new value takes the place of the old one. This goes by the order of the statements.
            "var x = id; if x > 0 { «workgroupBarrier()»; }", "var x = id; x = 1; if x > 0 { workgroupBarrier(); }", "var x = 1u; if x > 0 { workgroupBarrier(); } x = id;", "var x = 1u; x = id; if x > 0 { «workgroupBarrier()»; } x = 1; if x > 0 { workgroupBarrier(); }", "var x : u32; if x > 0 { workgroupBarrier(); }",
            "let x = id; if x > 0 { «workgroupBarrier()»; }", "var x = id; let y = x; x = 0; if y > 0 { «workgroupBarrier()»; }", "var x = group.x; let y = x; x = id; if y > 0 { workgroupBarrier(); }", "var x = 1u; { var x = id; x++; } if x > 0 { workgroupBarrier(); }",
            "var x = 1u; if id > 0 { x++; } if x > 0 { «workgroupBarrier()»; }", "var x : array<u32, 4>; x[id]++; if x[0] > 0 { «workgroupBarrier()»; }", "let y = group.x; var x = 1u; if id > 0 { x = y; } if x > 0 { «workgroupBarrier()»; }",
            "var x = 1u; x += id; if x > 0 { «workgroupBarrier()»; }", "var x = id; x += 1; if x > 0 { «workgroupBarrier()»; }", "var x = id; x++; if x > 0 { «workgroupBarrier()»; }", "var x = 1u; x--; if x > 0 { workgroupBarrier(); }", "var x = id; _ = x; x = group.x; if x > 0 { workgroupBarrier(); }",
            // A new value for a part leaves the others, and only a whole variable is looked at.
            "var x = vec2u(id); x.x = 1; if x.x > 0 { «workgroupBarrier()»; }", "var x = vec2u(); x.y = id; if x.x > 0 { «workgroupBarrier()»; }", "var x = vec2u(id); x = vec2u(); if x.x > 0 { workgroupBarrier(); }", "var x = Pair(id, 1); x.a = 1; if x.b > 0 { «workgroupBarrier()»; }", "var x = Pair(); x.a = 1; if x.b > 0 { workgroupBarrier(); }",
            "var x : array<u32, 2>; x[0] = id; if x[1] > 0 { «workgroupBarrier()»; }", "var x : array<u32, 1>; x[0] = id; x[0] = 1; if x[0] > 0 { «workgroupBarrier()»; }", "var x = mat2x2f(); x[1][0] = f32(id); if x[0][0] > 0 { «workgroupBarrier()»; }",
            // Which part gets it can differ as well.
            "var x : array<u32, 4>; x[id] = 1; if x[0] > 0 { «workgroupBarrier()»; }", "var x : array<u32, 4>; if x[id] > 0 { «workgroupBarrier()»; }", "var x : array<u32, 4>; _ = x[id]; if x[0] > 0 { workgroupBarrier(); }", "var x : array<u32, 4>; x[group.x] = 1; if x[0] > 0 { workgroupBarrier(); }",
            // All components of a vector together are the whole one, in any order.
            "var x = vec2u(id); x.xy = vec2u(); if x.x > 0 { workgroupBarrier(); }", "var x = vec2u(id); x.yx = vec2u(); if x.x > 0 { workgroupBarrier(); }", "var x = vec3u(id); x.zxy = vec3u(); if x.x > 0 { workgroupBarrier(); }", "var x = vec3u(id); x.xy = vec2u(); if x.x > 0 { «workgroupBarrier()»; }",
            "var x = vec2u(id); x.yx.yx = vec2u(); if x.x > 0 { workgroupBarrier(); }", "var x = vec2u(id); x.xy.x = 1; if x.x > 0 { «workgroupBarrier()»; }", "var x = vec2u(id); x.yx += vec2u(); if x.x > 0 { «workgroupBarrier()»; }", "var x = array(vec2u(id)); x[0].xy = vec2u(); if x[0].x > 0 { «workgroupBarrier()»; }");
        CheckBodies(
            // Where ways come together, it counts what each of them has left. If only some take a way, its values can differ, whatever they are.
            "var x = 1u; if id > 0 { x = 2; } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; if id > 0 { _ = x; } if x > 0 { workgroupBarrier(); }", "var x = 1u; if group.x > 0 { x = 2; } if x > 0 { workgroupBarrier(); }", "var x = 1u; if group.x > 0 { x = id; } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; if group.x > 0 { } else { x = id; } if x > 0 { «workgroupBarrier()»; }",
            "var x = id; if group.x > 0 { x = 1; } if x > 0 { «workgroupBarrier()»; }", "var x = id; if group.x > 0 { x = 1; } else { x = 2; } if x > 0 { workgroupBarrier(); }", "var x = id; if group.x > 0 { x = 1; } else if group.y > 0 { x = 2; } if x > 0 { «workgroupBarrier()»; }",
            "var x = id; if group.x > 0 { x = 1; } else { return; } if x > 0 { workgroupBarrier(); }", "var x = 1u; if group.x > 0 { x = id; return; } if x > 0 { workgroupBarrier(); }", "var x = 1u; if id > 0 { x = 2; } x = 3; if x > 0 { workgroupBarrier(); }",
            "var x = 1u; var y = 1u; if group.x > 0 { x = id; } else { y = id; } if x > 0 { «workgroupBarrier()»; } if y > 0 { «workgroupBarrier()»; }", "var x = id; var y = id; if group.x > 0 { x = 1; y = 1; } else { y = 2; x = 2; } if x + y > 0 { workgroupBarrier(); }",
            "var x = 1u; switch group.x { case 1 { x = id; break; } default { } } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; switch group.x { case 1 { x = id; return; } default { } } if x > 0 { workgroupBarrier(); }", "var x = id; switch group.x { case 1 { x = 1; } default { x = 2; } } if x > 0 { workgroupBarrier(); }",
            "var x = id; switch group.x { case 1 { x = 1; } case 2 { break; } default { x = 2; } } if x > 0 { «workgroupBarrier()»; }", "var x = id; switch group.x { case 1 { x = 1; } default { if group.y > 0 { break; } x = 2; } } if x > 0 { «workgroupBarrier()»; }",
            // A round of a loop begins with what was there before, or with what the last one has left.
            "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } x = id; }", "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } continuing { x = id; } }", "var x = 1u; loop { x = 1; if x > 0 { workgroupBarrier(); } if group.x > 0 { break; } x = id; }",
            "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } if id > 0 { x++; } }", "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } if id > 0 { x += 1; } }",
            "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } loop { x = id; if group.y > 0 { break; } } }", "var x = 1u; loop { if x > 0 { workgroupBarrier(); } if group.x > 0 { continue; } x = id; break; }",
            "var x = 1u; loop { if group.x > 0 { break; } x = id; return; continuing { break if group.y > 0; } } if x > 0 { workgroupBarrier(); }",
            "var x = 1u; var y = 1u; var z = 1u; loop { if z > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } z = y; y = x; x = id; }", "var x = id; loop { if group.x > 0 { break; } x = 1; } if x > 0 { «workgroupBarrier()»; }", "var x = id; loop { x = 1; if group.x > 0 { break; } } if x > 0 { workgroupBarrier(); }",
            "loop { var x = 1u; if x > 0 { workgroupBarrier(); } x = id; if group.x > 0 { break; } }", "loop { var x : u32; if x > 0 { workgroupBarrier(); } x = id; if group.x > 0 { break; } }", "var x = 1u; loop { if group.x > 0 { x = id; continue; } if x > 0 { «workgroupBarrier()»; } if group.y > 0 { break; } }",
            // It leaves the loop with what it has at the break, and the end of a round counts only if it has one.
            "var x = id; loop { if group.x > 0 { x = 1; break; } } if x > 0 { workgroupBarrier(); }", "var x = 1u; loop { if group.x > 0 { x = id; break; } } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; loop { x = 1; if group.x > 0 { break; } continuing { x = id; } } if x > 0 { workgroupBarrier(); }",
            "var x = 1u; loop { x = 1; if group.x > 0 { break; } continuing { x = id; break if group.y > 0; } } if x > 0 { «workgroupBarrier()»; }", "var x = id; loop { x = 1; continuing { break if group.x > 0; } } if x > 0 { workgroupBarrier(); }", "var x = id; loop { if group.y > 0 { continue; } x = 1; continuing { break if group.x > 0; } } if x > 0 { «workgroupBarrier()»; }",
            "var x = 1u; loop { if id > 2 { x = 2; break; } if group.x > 0 { break; } } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; loop { if group.x > 0 { break; } x = 2; if group.y > 0 { break; } x = id; break; } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; loop { if group.x > 0 { break; } if group.y > 0 { x = id; return; } } if x > 0 { workgroupBarrier(); }",
            // What a round declares is still there behind 'continuing'.
            "loop { var x = 1u; x = id; continuing { break if x > 0; } } workgroupBarrier();", "loop { «workgroupBarrier()»; var x = 1u; x = id; continuing { break if x > 0; } }", "loop { var x = id; x = 1; continuing { if x > 0 { workgroupBarrier(); } break if group.x > 0; } }", "loop { var x = 1u; if group.x > 0 { x = id; continue; } continuing { if x > 0 { «workgroupBarrier()»; } break if group.y > 0; } }",
            "var x = 1u; for (x = id; x < 3; x++) { } if x > 2 { «workgroupBarrier()»; }", "var x = 1u; for (var i = 0u; i < 3; i++) { x = i; } if x > 2 { workgroupBarrier(); }", "var x = 1u; for (var i = 0u; i < 3; i++) { if id > i { x = i; break; } } if x > 2 { «workgroupBarrier()»; }", "for (var i = 0u; i < 3; i++) { if i > 1 { «workgroupBarrier()»; } i = id; }",
            "var x = id; while group.x > 1 { x = 1; } if x > 2 { «workgroupBarrier()»; }", "var x = 1u; while group.x > 1 { x = id; } if x > 2 { «workgroupBarrier()»; }", "var x = 1u; loop { loop { if id > 2 { break; } } x = 1; break; } if x > 2 { workgroupBarrier(); }", "var x = 1u; loop { loop { x = id; if group.x > 2 { break; } } if group.y > 2 { break; } x = 1; } if x > 2 { «workgroupBarrier()»; }");
    }

    private static void PointersLeadToVariables() => CheckBodies(
        "var x = 1u; let p = &x; *p = id; if x > 0 { «workgroupBarrier()»; }", "var x = id; let p = &x; *p = 1; if x > 0 { workgroupBarrier(); }", "var x = id; let p = &x; let q = &*p; *q = 1; if *p > 0 { workgroupBarrier(); }", "var x = 1u; let p = &x; x = id; if *p > 0 { «workgroupBarrier()»; }",
        "var x = Pair(); let p = &x.a; *p = id; if x.b > 0 { «workgroupBarrier()»; }", "var x = Pair(id, id); let p = &x.a; *p = 1; if x.a > 0 { «workgroupBarrier()»; }", "var x = vec2u(id); let p = &x; p.yx = vec2u(); if p.x > 0 { workgroupBarrier(); }", "var x = vec2u(id); let p = &x; (*p).x = 1; if p.x > 0 { «workgroupBarrier()»; }",
        "var x : array<u32, 4>; let p = &x; p[id] = 1; if x[0] > 0 { «workgroupBarrier()»; }", "var x : array<u32, 4>; let p = &x[0]; (*p)++; if x[1] > 0 { workgroupBarrier(); }",
        // A pointer keeps the place that it was made for. To make one changes nothing.
        "var x : array<u32, 4>; let p = &x[id]; if x[0] > 0 { workgroupBarrier(); }", "var x : array<u32, 4>; let p = &x[id]; if *p > 0 { «workgroupBarrier()»; }", "var x : array<u32, 4>; var i = group.x; let p = &x[i]; i = id; *p = 1; if x[0] > 0 { workgroupBarrier(); }",
        "var x : array<u32, 4>; var i = id; let p = &x[i]; i = 1; *p = 1; if x[0] > 0 { «workgroupBarrier()»; }", "if id > 0 { var x = 1u; let p = &x; if *p > 0 { «workgroupBarrier()»; } }",
        // A change in a loop counts for the next round, also if it goes through a pointer.
        "var x = 1u; let p = &x; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } *p = id; }", "var x = 1u; loop { let p = &x; if *p > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } *p = id; }",
        // Places outside of the function: what is there is the same or not, and so is the place.
        "if *bufferView<u32>(&bytes, 0) > 0 { workgroupBarrier(); }", "if *bufferView<u32>(&bytes, 4 * group.x) > 0 { workgroupBarrier(); }", "if *bufferView<u32>(&bytes, 4 * id) > 0 { «workgroupBarrier()»; }", "let p = bufferView<vec4u>(&bytes, 16 * id); if p.x > 0 { «workgroupBarrier()»; }",
        "if bufferLength(&bytes) > 0 { workgroupBarrier(); }", "_ = workgroupUniformLoad(bufferView<u32>(&more_bytes, 4 * group.x));", "_ = workgroupUniformLoad(«bufferView<u32>(&more_bytes, 4 * id)»);", "if *bufferView<u32>(&more_bytes, 0) > 0 { «workgroupBarrier()»; }",
        "let p = &fixed[0]; if *p > 0 { workgroupBarrier(); }", "let p = &fixed[id]; if *p > 0 { «workgroupBarrier()»; }", "let p = &open[0]; if *p > 0 { «workgroupBarrier()»; }", "let p = &own; *p = 1; if *p > 0 { «workgroupBarrier()»; }", "let p = &block; if p.x > 0 { workgroupBarrier(); }", "let p = &data; if p.x > 0 { workgroupBarrier(); }", "let p = &any_length; if arrayLength(p) > 0 { workgroupBarrier(); }",
        "let x = t; if textureLoad(x, vec2u(), 0).x > 0 { workgroupBarrier(); }", "let x = written; if textureLoad(x, vec2u()).x > 0 { «workgroupBarrier()»; }");

    private static void FunctionsHandOn()
    {
        // The way to a call and its arguments count for what the function needs, and the arguments for what it returns.
        CheckCalls("fn need() { «workgroupBarrier()»; }", "need(); if id > 0 { need(); }");
        CheckCalls("fn need() { workgroupBarrier(); }", "need(); if group.x > 0 { need(); } if id > 0 { } need();");
        CheckCalls("fn need() { if open[0] > 0 { «workgroupBarrier()»; } }", "", "if id > 0 { need(); }");
        CheckCalls("fn need(a : u32) { if a > 0 { «workgroupBarrier()»; } }", "need(id);", "need(1); need(group.x + id);", "let x = id; need(x);");
        CheckCalls("fn need(a : u32) { if a > 0 { workgroupBarrier(); } }", "", "need(1); need(group.x);", "if id > 0 { } need(fixed[1]);");
        CheckCalls("fn need(a : u32, b : u32) { if a > 0 { workgroupBarrier(); } if b > 0 { } }", "need(1, id);");
        CheckCalls("fn need(a : u32) { if a > 0 { return; } «workgroupBarrier()»; }", "need(id);");
        CheckCalls("fn pick(a : u32, b : u32) -> u32 { _ = b; return a; }", "if pick(id, 1) > 0 { «workgroupBarrier()»; }", "if pick(1, id) > 0 { workgroupBarrier(); }", "if id > 0 { _ = pick(1, 1); } if pick(1, 1) > 0 { workgroupBarrier(); }");
        CheckCalls("fn pick(a : u32) -> u32 { if a > 0 { return 1; } return 2; }", "if pick(id) > 0 { «workgroupBarrier()»; }", "if pick(group.x) > 0 { workgroupBarrier(); }");
        CheckCalls("fn pick(a : u32) -> u32 { if a > 0 { return 1; } else { return 1; } }", "if pick(id) > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn pick(a : u32, b : u32) -> u32 { if b > 0 { return a; } return 1; }", "if pick(id, 1) > 0 { «workgroupBarrier()»; }", "if pick(1, id) > 0 { «workgroupBarrier()»; }", "if pick(1, group.x) > 0 { workgroupBarrier(); }");
        CheckCalls("fn pick() -> u32 { return own; }", "if pick() > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn load(a : texture_storage_2d<r32uint, read_write>) -> u32 { return textureLoad(a, vec2u()).x; }", "if load(written) > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn leave(a : u32) { if a > 0 { return; } }", "leave(id); workgroupBarrier();");
        CheckCalls("fn first(a : u32) { second(a + 1); } fn second(a : u32) { third(1, a); } fn third(a : u32, b : u32) { if b > 0 { «workgroupBarrier()»; } }", "first(id);");
        CheckCalls("fn need(a : u32) -> u32 { if a > 0 { workgroupBarrier(); } return a; }", "_ = need(0) + need(need(group.x));");
        CheckCalls("fn need(a : u32) -> u32 { if a > 0 { «workgroupBarrier()»; } return a; }", "_ = id > 0 || need(0) > 0;", "let p = &open[need(id)];", "var x : array<u32, 4>; x[need(id)] = 1;", "switch need(id) { default { } }");

        // What a function returns can depend on what it gets itself, and only those that call it know that. Each input counts by itself, and there can be many.
        CheckCalls("fn pick(a : u32, b : u32) -> u32 { return a; } fn need(a : u32, b : u32) { if pick(a, b) > 0 { workgroupBarrier(); } }", "need(1, id);", "need(group.x, id);");
        CheckCalls("fn pick(a : u32, b : u32) -> u32 { return a; } fn need(a : u32, b : u32) { if pick(a, b) > 0 { «workgroupBarrier()»; } }", "need(id, 1);");
        CheckCalls("fn add(a : u32, b : u32) -> u32 { return a + b; } fn need(a : u32) { if add(a, 1) > 0 { «workgroupBarrier()»; } }", "need(id);");
        CheckCalls("fn add(a : u32, b : u32) -> u32 { return a + b; } fn need(a : u32) { if add(1, a) > 0 { «workgroupBarrier()»; } }", "need(id);");
        CheckCalls("fn add(a : u32, b : u32) -> u32 { return a + b; } fn need(a : u32) { if a > 0 { if add(1, 1) > 0 { «workgroupBarrier()»; } } }", "need(id);");
        CheckCalls("fn change(p : ptr<function, u32>, a : u32) { *p = a; } fn need(a : u32, b : u32) { var x = a; change(&x, b); if x > 0 { workgroupBarrier(); } }", "need(id, 1);");
        CheckCalls("fn change(p : ptr<function, u32>, a : u32) { *p = a; } fn need(a : u32, b : u32) { var x = a; change(&x, b); if x > 0 { «workgroupBarrier()»; } }", "need(1, id);");
        foreach (int number in new[] { 0, 61, 62, 63, 64, 125, 126, 127, 199 })
        {
            string parameters = string.Concat(Enumerable.Range(0, 200).Select(i => $"a{i} : u32, ")), pointers = string.Concat(Enumerable.Range(0, 200).Select(i => $"p{i} : ptr<function, u32>, "));
            string variables = string.Concat(Enumerable.Range(0, 200).Select(i => $"var x{i} = 1u; "));
            string WriteValues(int different) => string.Concat(Enumerable.Range(0, 200).Select(i => i == different ? "id, " : "1, "));
            string WritePointers(int different) => $"{variables}x{different} = id; need({string.Concat(Enumerable.Range(0, 200).Select(i => $"&x{i}, "))});";
            foreach (int other in new[] { number == 199 ? 198 : number + 1, (number + 64) % 200, (number + 128) % 200 })
            {
                CheckCalls($"fn need({parameters}) {{ if a{number} > 0 {{ workgroupBarrier(); }} }}", $"need({WriteValues(other)});");
                CheckCalls($"fn pick({parameters}) -> u32 {{ return a{number}; }}", $"if pick({WriteValues(other)}) > 0 {{ workgroupBarrier(); }}");
                CheckCalls($"fn need({pointers}) {{ if *p{number} > 0 {{ workgroupBarrier(); }} }}", WritePointers(other));
            }

            CheckCalls($"fn need({parameters}) {{ if a{number} > 0 {{ «workgroupBarrier()»; }} }}", $"need({WriteValues(number)});");
            CheckCalls($"fn pick({parameters}) -> u32 {{ return a{number}; }}", $"if pick({WriteValues(number)}) > 0 {{ «workgroupBarrier()»; }}");
            CheckCalls($"fn need({pointers}) {{ if *p{number} > 0 {{ «workgroupBarrier()»; }} }}", WritePointers(number));
        }

        // What is behind a pointer to a variable: what it has before the call counts for what the function needs, and the function can leave something else there.
        CheckCalls("fn need(p : ptr<function, u32>) { if *p > 0 { «workgroupBarrier()»; } *p = 1; }", "var x = id; need(&x);", "var x = Pair(id, 1); need(&x.b);", "var x : array<u32, 4>; need(&x[id]);");
        CheckCalls("fn need(p : ptr<function, u32>) { if *p > 0 { workgroupBarrier(); } *p = own; }", "var x = 1u; need(&x);", "var x = id; x = 1; need(&x);");
        CheckCalls("fn need(p : ptr<function, u32>) { if *p > 0 { «workgroupBarrier()»; } *p = own; }", "var x = 1u; need(&x); need(&x);");
        CheckCalls("fn need(p : ptr<function, u32>) { *p = 1; if *p > 0 { workgroupBarrier(); } }", "var x = id; need(&x); if x > 0 { storageBarrier(); }");
        CheckCalls("fn change(p : ptr<function, u32>) { *p = 1; }", "var x = id; change(&x); if x > 0 { workgroupBarrier(); }", "var x = Pair(id, id); change(&x.a); if x.a > 0 { «workgroupBarrier()»; }", "var x : array<u32, 4>; change(&x[id]); if x[0] > 0 { «workgroupBarrier()»; }", "var x = id; let p = &x; change(p); if x > 0 { workgroupBarrier(); }",
            "var x = 1u; if id > 0 { change(&x); } if x > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn keep(p : ptr<function, u32>) { _ = *p; }", "var x = id; keep(&x); if x > 0 { «workgroupBarrier()»; }", "var x = group.x; keep(&x); if x > 0 { workgroupBarrier(); }", "var x = 1u; if id > 0 { keep(&x); } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } if id > 0 { keep(&x); } }");
        CheckCalls("fn change(p : ptr<function, u32>, a : u32) { if a > 0 { *p = 1; } }", "var x = 1u; change(&x, id); if x > 0 { «workgroupBarrier()»; }", "var x = 1u; change(&x, group.x); if x > 0 { workgroupBarrier(); }", "var x = id; change(&x, group.x); if x > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn change(p : ptr<function, u32>, a : u32) { if a > 0 { return; } *p = 1; }", "var x = 1u; change(&x, id); if x > 0 { «workgroupBarrier()»; }", "var x = id; change(&x, 1); if x > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn swap(p : ptr<function, u32>, q : ptr<function, u32>) { let a = *p; *p = *q; *q = a; }", "var x = id; var y = 1u; swap(&x, &y); if x > 0 { workgroupBarrier(); } if y > 0 { «workgroupBarrier()»; }", "var x = 1u; var y : array<u32, 4>; swap(&x, &y[id]); if x > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn first(p : ptr<function, Pair>) { second(&p.a); } fn second(p : ptr<function, u32>) { *p = own; }", "var x = Pair(); first(&x); if x.b > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn first(p : ptr<function, u32>) { second(p); } fn second(p : ptr<function, u32>) { *p = 1; }", "var x = id; first(&x); if x > 0 { workgroupBarrier(); }");
        CheckCalls("fn look(p : ptr<function, vec2u>) -> u32 { return p.y; }", "var x = vec2u(id); if look(&x) > 0 { «workgroupBarrier()»; }", "var x = vec2u(); if look(&x) > 0 { workgroupBarrier(); }", "var x : array<vec2u, 4>; if look(&x[id]) > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn clear(p : ptr<function, vec2u>) { p.yx = vec2u(); }", "var x = vec2u(id); clear(&x); if x.y > 0 { workgroupBarrier(); }");

        // Everything goes from the left to the right. What a call changes counts for what comes behind it.
        CheckCalls("fn change(p : ptr<function, u32>) -> u32 { *p = own; return 1; }", "var x = 1u; let y = change(&x) + x; if y > 0 { «workgroupBarrier()»; }", "var x = 1u; let y = x + change(&x); if y > 0 { workgroupBarrier(); }", "var x = 1u; x += change(&x); if x > 0 { workgroupBarrier(); }", "var x = 1u; x = change(&x); if x > 0 { workgroupBarrier(); }",
            "var x = 1u; var y : array<u32, 4>; y[change(&x)] = x; if y[0] > 0 { «workgroupBarrier()»; }", "var x = Pair(); x.a = change(&x.b); if x.a > 0 { «workgroupBarrier()»; }", "var x = 1u; for (; change(&x) < 1; ) { } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; switch change(&x) { default { } } if x > 0 { «workgroupBarrier()»; }",
            "var x = 1u; loop { if x > 0 { «workgroupBarrier()»; } if group.x > 0 { break; } _ = 1 + max(change(&x), 2); }", "var x = 1u; if group.x > 0 { } else if change(&x) > 1 { } if x > 0 { «workgroupBarrier()»; }", "var x = 1u; if change(&x) > 1 { x = 1; } else { x = 2; } if x > 0 { workgroupBarrier(); }");
        // Such a call can be anywhere in a loop, and counts for the next round.
        foreach (string statement in new[]
                 {
                     "_ = $;", "change(&x);", "let y = $;", "var y = $;", "var y = 1u; y = $;", "var y = 1u; y += $;", "var y = array(1u, 2u); y[$ % 2] = 1;", "var y = array(1u, 2u); y[$ % 2]++;", "if $ > 1 { }", "if group.y > 1 { } else if $ > 1 { }", "if group.y > 1 { } else { _ = $; }",
                     "switch $ { default { } }", "switch 1 { default { _ = $; } }", "for (var y = $; y < 1; ) { }", "for (; $ < 1; ) { }", "for (; group.y < 1; _ = $) { }", "for (; group.y < 1; ) { _ = $; }", "while $ > 1 { }", "loop { _ = $; break; }", "loop { continuing { _ = $; break if true; } }",
                     "loop { continuing { break if $ > 1; } }", "{ { _ = $; } }", "_ = max(1, $) + 1;", "_ = Pair(1, $).a;", "_ = -i32($);", "_ = array(1u, 2u)[$ % 2];", "_ = group.y > 1 && $ > 1;",
                 })
        {
            CheckCalls("fn change(p : ptr<function, u32>) -> u32 { *p = own; return 1; }", $"var x = 1u; loop {{ if x > 0 {{ «workgroupBarrier()»; }} if group.x > 0 {{ break; }} {statement.Replace("$", "change(&x)")} }}");
        }

        // Right of && and ||, there is only perhaps a call.
        CheckCalls("fn clear(p : ptr<function, u32>) -> bool { *p = 1; return true; }", "var x = id; _ = clear(&x) && group.x > 0; if x > 0 { workgroupBarrier(); }", "var x = id; _ = group.x > 0 && clear(&x); if x > 0 { «workgroupBarrier()»; }", "var x = id; _ = group.x > 0 || clear(&x); if x > 0 { «workgroupBarrier()»; }",
            "var x = 1u; _ = id > 0 && clear(&x); if x > 0 { «workgroupBarrier()»; }", "var x = 1u; _ = group.x > 0 && clear(&x); if x > 0 { workgroupBarrier(); }");

        // Pointers to other memory: only the place counts, and what is there as for the variable itself.
        CheckCalls("fn look(p : ptr<storage, u32>) -> u32 { return *p; }", "if look(&fixed[0]) > 0 { workgroupBarrier(); }", "if look(&fixed[id]) > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn need(p : ptr<storage, u32>) { if *p > 0 { «workgroupBarrier()»; } }", "need(&fixed[id]);");
        CheckCalls("fn need(p : ptr<workgroup, u32>) { if *p > 0 { «workgroupBarrier()»; } }", "");
        CheckCalls("fn load(p : ptr<workgroup, u32>) -> u32 { return workgroupUniformLoad(p); }", "if load(&cells[1]) > 0 { workgroupBarrier(); }");
        CheckCalls("fn load(p : ptr<workgroup, u32>) -> u32 { return workgroupUniformLoad(«p»); }", "_ = load(&cells[id]);");
        CheckCalls("fn load(p : ptr<workgroup, array<u32, 4>>, i : u32) -> u32 { return workgroupUniformLoad(«&p[i]»); } fn more(i : u32) -> u32 { return load(&cells, i + 1); }", "_ = more(id);");
        // A pointer to memory that nobody can write to is the same after a call, even if only some invocations call the function.
        CheckCalls("fn look(p : ptr<storage, u32>) -> u32 { return *p; } fn twice(p : ptr<storage, u32>) { if own > 0 { _ = look(p); } if *p > 0 { workgroupBarrier(); } }", "twice(&fixed[0]);");
    }

    private static void SubgroupsAreLookedAtByThemselves()
    {
        CheckBodies("let x = subgroupAdd(1); if x > 0 { «workgroupBarrier()»; _ = subgroupElect(); }", "let x = subgroupAdd(1); if x > 0 { _ = subgroupElect(); «workgroupBarrier()»; }", "if subgroupAdd(1) > 0 { return; } _ = subgroupElect(); «workgroupBarrier()»;",
            "var x = 1; if subgroupAdd(1) > 0 { x = 2; } if x > 0 { _ = subgroupElect(); } if x > 1 { «workgroupBarrier()»; }", "loop { _ = subgroupElect(); «storageBarrier()»; if subgroupAdd(1) > 2 { break; } } workgroupBarrier();", "if subgroupAdd(1) > 0 { let x = subgroupAdd(1); if x > 0 { _ = subgroupElect(); } }",
            "if subgroupAdd(1) > 0 { if id > 0 { _ = «subgroupElect()»; } }", "if id > 0 { if «subgroupAdd(1)» > 0 { } }", "_ = subgroupShuffleUp(1, subgroupAdd(1u));", "_ = workgroupUniformLoad(«&cells[subgroupAdd(1u)]»);");

        // Functions hand on both.
        CheckCalls("fn need(a : u32) { if a > 0 { _ = subgroupElect(); } }", "need(subgroupAdd(1u)); need(group.x);");
        CheckCalls("fn need(a : u32) { if a > 0 { _ = «subgroupElect()»; } }", "need(subgroupAdd(id));");
        CheckCalls("fn need(a : u32) { if a > 0 { _ = subgroupElect(); «workgroupBarrier()»; } }", "need(subgroupAdd(1u));");
        CheckCalls("fn pick() -> u32 { return subgroupAdd(1u); }", "if pick() > 0 { _ = subgroupElect(); }", "if pick() > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn change(p : ptr<function, u32>) { *p = subgroupAdd(1u); }", "var x = 1u; change(&x); if x > 0 { _ = subgroupElect(); }", "var x = 1u; change(&x); if x > 0 { «workgroupBarrier()»; }");
        CheckCalls("fn need(p : ptr<function, u32>) { if *p > 0 { _ = subgroupElect(); } }", "var x = subgroupAdd(1u); need(&x);");
        CheckCalls("fn need(p : ptr<function, u32>) { if *p > 0 { «workgroupBarrier()»; } }", "var x = subgroupAdd(1u); need(&x);");
    }

    private static void FiltersHaveTheirPlaces()
    {
        // $ is a filter, and « and » are around what is still an error with it. Without the filter, every call of dpdx would be one. All of them have the same reason, and so
        // only the first would be told. That is why there is only one of them at a time.
        const string call = @"«?dpdx\(1\.\)»?";
        string[] bodies =
        [
            "$ { _ = dpdx(1.); } _ = «dpdx(1.)»;", "$ if dpdx(1.) > 0 { _ = dpdx(1.); } else if dpdx(1.) > 1 { } else { _ = dpdx(1.); }", "if «dpdx(1.)» > 0 $ { _ = dpdx(1.); } else if «dpdx(1.)» > 1 { }", "if block.x > 0 { } else $ { _ = dpdx(1.); }", "if block.x > 0 $ { } else { _ = «dpdx(1.)»; }",
            "$ switch i32(dpdx(1.)) { default { _ = dpdx(1.); } }", "switch i32(«dpdx(1.)») $ { default { _ = dpdx(1.); } }", "switch 1 { case 1 $ { _ = dpdx(1.); } default { _ = «dpdx(1.)»; } }",
            "$ loop { _ = dpdx(1.); continuing { _ = dpdx(1.); break if dpdx(1.) > 0; } }", "loop $ { _ = dpdx(1.); continuing { _ = dpdx(1.); break if dpdx(1.) > 0; } }", "loop { continuing $ { _ = dpdx(1.); break if dpdx(1.) > 0; } }", "loop { _ = «dpdx(1.)»; continuing $ { break if block.x > 0; } }",
            "$ for (var i = dpdx(1.); dpdx(1.) > i; i += dpdx(1.)) { _ = dpdx(1.); }", "for (var i = 1.; i < 4; i += 1) $ { _ = dpdx(1.); }", "for (var i = 1.; i < 4; i += «dpdx(1.)») $ { _ = dpdx(1.); }", "for (; «dpdx(1.)» < 4; ) $ { _ = dpdx(1.); }", "$ while dpdx(1.) > 0 { _ = dpdx(1.); }", "while «dpdx(1.)» > 0 $ { _ = dpdx(1.); }",
            "$ { { { if block.x > 0 { _ = dpdx(1.); } } } }", "$ { @diagnostic(error, derivative_uniformity) { _ = «dpdx(1.)»; } _ = dpdx(1.); }", "@diagnostic(error, derivative_uniformity) { $ { _ = dpdx(1.); } _ = «dpdx(1.)»; }",
        ];
        foreach (string severity in new[] { "off", "info", "warning" })
        {
            string filter = $"@diagnostic({severity}, derivative_uniformity)";
            foreach (string body in bodies)
            {
                for (int only = Regex.Count(body, call) - 1; only >= 0; only--)
                {
                    int number = 0;
                    string one = Regex.Replace(body, call, match => number++ == only ? match.Value : "1.");
                    CheckPlaces([WriteFragment($"if place.x > 0 {{ {one.Replace("$", filter)} }}")]);
                }
            }

            // In front of a function, it is for all that the function calls itself, and not for what these call. For those, the place of the built-in function counts.
            CheckPlaces(
            [
                WriteFragment("if place.x > 0 { sample(); }", $"{filter} fn sample() {{ _ = dpdx(1.); }}"), WriteFragment($"{filter} if place.x > 0 {{ sample(); }}", "fn sample() { _ = «dpdx(1.)»; }"), WriteFragment("sample(place.x);", $"{filter} fn sample(a : f32) {{ if a > 0 {{ _ = dpdx(1.); }} }}"),
                WriteFragment("sample(place.x);", $"fn sample(a : f32) {{ {filter} if a > 0 {{ _ = dpdx(1.); }} if a > 1 {{ _ = «dpdx(1.)»; }} }}"), WriteFragment("if place.x > 0 { first(); }", $"{filter} fn first() {{ second(); }} fn second() {{ _ = «dpdx(1.)»; }}"),
                $"diagnostic({severity}, derivative_uniformity); {WriteFragment("if place.x > 0 { _ = dpdx(1.); @diagnostic(error, derivative_uniformity) { _ = «dpdx(1.)»; } }")}",
            ]);

            // Each rule has its own filter, and there is none for barriers.
            CheckPlaces([WriteFragment($"{filter} if place.x > 0 {{ _ = «subgroupElect()»; }}"), WriteFragment($"@diagnostic({severity}, subgroup_uniformity) if place.x > 0 {{ _ = subgroupElect(); _ = subgroupShuffleUp(1, u32(place.x)); }}"), WriteFragment($"@diagnostic({severity}, subgroup_uniformity) if place.x > 0 {{ _ = «dpdx(1.)»; }}"),
                WriteFragment($"@diagnostic({severity}, subgroup_uniformity) {{ _ = subgroupShuffleUp(1, u32(place.x)); }}")]);
            CheckPlaces([WriteCompute($"{filter} @diagnostic({severity}, subgroup_uniformity) if id > 0 {{ «workgroupBarrier()»; _ = subgroupElect(); }}")]);
        }

        // What is no error is still told, as what it is. Only 'off' silences it.
        foreach ((string severity, string expected) in new[] { ("off", ""), ("info", "Info"), ("warning", "Warning"), ("error", "Error") })
        {
            foreach (string source in new[]
                     {
                         WriteFragment($"if place.x > 0 {{ @diagnostic({severity}, derivative_uniformity) {{ _ = dpdx(1.); }} }}"), WriteFragment("sample(place.x);", $"@diagnostic({severity}, derivative_uniformity) fn sample(a : f32) {{ if a > 0 {{ _ = dpdx(1.); }} }}"),
                         WriteFragment($"@diagnostic({severity}, subgroup_uniformity) {{ _ = subgroupShuffleUp(1, u32(place.x)); }}"),
                     })
            {
                Check.Equal(expected, string.Join(" ", WgslFlowTests.FindProblems(source).Problems.Select(problem => problem.Severity)), $"How bad the finding is in {source}");
            }
        }
    }

    private static void UnknownRulesGiveWarnings()
    {
        const string rules = "These are 'derivative_uniformity' and 'subgroup_uniformity'.";
        foreach (string severity in new[] { "off", "info", "warning", "error" })
        {
            CheckReading($"diagnostic({severity}, «derivative»);", $"Warning: There is no rule 'derivative'. {rules}");
            CheckReading($"@diagnostic({severity}, «foo») fn f() {{ @diagnostic({severity}, «foo») {{ }} if true @diagnostic({severity}, «Subgroup_uniformity») {{ }} }}", $"Warning: There is no rule 'foo'. {rules}", $"Warning: There is no rule 'foo'. {rules}", $"Warning: There is no rule 'Subgroup_uniformity'. {rules}");

            // Names with a point are for the rules of somebody else.
            CheckReading($"diagnostic({severity}, derivative_uniformity); diagnostic({severity}, subgroup_uniformity,); diagnostic({severity}, chromium.unreachable_code); diagnostic({severity}, foo.derivative_uniformity); @diagnostic({severity}, foo.bar) fn f() {{ }}");
        }

        string name = new('a', 50);
        CheckReading($"diagnostic(off, «{name}»);", $"Warning: There is no rule '{name[..40]}…'. {rules}");

        // A mistake in the same filter is told as well, and only a filter that is complete has a rule.
        CheckReading("diagnostic(«no», «derivative»);", "'no' is no severity. These are 'error', 'warning', 'info' and 'off'.", $"Warning: There is no rule 'derivative'. {rules}");
        CheckReading("diagnostic(off, derivative «uniformity»);", "Expected ')', and found 'uniformity'.");

        // A module with a warning is checked like any other.
        WgslFlowTests.CheckProblems($"@diagnostic(off, «foo») fn f() {{ }} {WriteCompute("if ‹id > 0 { «workgroupBarrier()»; }")[Header.Length..]}", $"Warning: There is no rule 'foo'. {rules}",
            "All invocations of a workgroup have to call 'workgroupBarrier' together. The value in {0} decides about this, and it depends on 'id', which can be different in each of them.");

        // Warnings do not keep the module from being read. There is space for as many of them as for errors, and none of them takes that of an error.
        var list = new ProblemList();
        Check.True(Parser.Read(string.Concat(Enumerable.Range(0, 300).Select(i => $"diagnostic(off, a{i}); ")) + "@diagnostic(off, b) fn f() { }", default, list) is { Declarations.Length: 1 } && !list.HasErrors && !list.IsFull, "A module with many warnings is read");
        Check.Equal($"{ProblemList.Most}", $"{list.Problems.Count}", "How many warnings are kept");
        for (int i = 0; i < 2 * ProblemList.Most; i++)
            list.Add(i, 1, "x");
        Check.Equal((2 * ProblemList.Most, true, true, false, false), (list.Problems.Count, list.HasErrors, list.IsFull, list.CanTake(Severity.Warning), list.CanTake(Severity.Error)), "What the list has then");

        static void CheckReading(string marked, params string[] messages)
        {
            var source = new MarkedSource(marked);
            var problems = new ProblemList();
            Module? module = Parser.Read(source.Text, default, problems);
            source.CheckProblems(problems.Problems, messages);
            Check.Equal(!messages.Any(message => message.StartsWith("Expected", StringComparison.Ordinal)), module is not null, $"Whether \"{source.Text}\" can be read");
        }
    }

    private static void MessagesSayTheReason()
    {
        const string barrier = "All invocations of a workgroup have to call 'workgroupBarrier' together.", different = "which can be different in each of them.";
        static string Decide(string place = "{0}") => $"The value in {place} decides about this, and it depends on";

        // The value that decides can be in a condition, in a selector, at the end of a loop, or left of && and ||. It is the one that makes the first difference.
        foreach (string body in new[]
                 {
                     "if ‹id > 0 { «workgroupBarrier()»; }", "if ‹id > 0 { if group.x > 0 { «workgroupBarrier()»; } }", "if group.x > 0 { if ‹id > 0 { «workgroupBarrier()»; } }", "switch ‹id { default { «workgroupBarrier()»; } }", "loop { «workgroupBarrier()»; continuing { break if ‹id > 0; } }",
                     "for (var i = 0u; ‹i < id; i++) { «workgroupBarrier()»; }", "while ‹id > 0 { «workgroupBarrier()»; }", "loop { if group.x > 0 { break; } if ‹id > 0 { continue; } «workgroupBarrier()»; }", "if ‹id > 0 { return; } «workgroupBarrier()»;", "var x = group.x; if id > 0 { x = 1; } if ‹x > 0 { «workgroupBarrier()»; }",
                     "let x = 1 + id; var y = x * 2; if ‹y > 0 { «workgroupBarrier()»; }", "if group.x > 0 {\n\n  if\n ‹id > 0 { «workgroupBarrier()»; } }",
                 })
        {
            WgslFlowTests.CheckProblems(WriteCompute(body), $"{barrier} {Decide()} 'id', {different}");
        }

        WgslFlowTests.CheckProblems(WriteCompute("_ = ‹id > 0 && «subgroupAny(true)»;"), $"All invocations of a subgroup have to call 'subgroupAny' together. {Decide()} 'id', {different} The rule for this is 'subgroup_uniformity'.");
        WgslFlowTests.CheckProblems(WriteFragment("if ‹place.x > 0 { _ = «dpdx(1.)»; }"), $"All invocations of a draw have to call 'dpdx' together. {Decide()} 'place', {different} The rule for this is 'derivative_uniformity'.");

        // What can differ: memory, what functions give back, and inputs.
        foreach ((string body, string source) in new[]
                 {
                     ("if ‹own > 0 { «workgroupBarrier()»; }", "'own'"), ("if ‹open[2] > 0 { «workgroupBarrier()»; }", "'open'"), ("let p = &cells; if ‹p[1] > 0 { «workgroupBarrier()»; }", "'p'"), ("if ‹atomicLoad(&counter) > 0 { «workgroupBarrier()»; }", "what 'atomicLoad' gives back"),
                     ("if ‹textureLoad(written, vec2u()).x > 0 { «workgroupBarrier()»; }", "what 'textureLoad' gives back"), ("if ‹subgroupAdd(1) > 0 { «workgroupBarrier()»; }", "what 'subgroupAdd' gives back"), ("if ‹pick() > 0 { «workgroupBarrier()»; }", "what 'pick' gives back"), ("var x = 1u; change(&x); if ‹x > 0 { «workgroupBarrier()»; }", "what 'change' gives back"),
                 })
        {
            WgslFlowTests.CheckProblems(WriteCompute(body, "fn pick() -> u32 { return own; } fn change(p : ptr<function, u32>) { *p = own; }"), $"{barrier} {Decide()} {source}, {different}");
        }

        WgslFlowTests.CheckProblems("enable subgroups; struct In { @builtin(workgroup_id) a : vec3u, @builtin(subgroup_id) b : u32, @builtin(local_invocation_index) c : u32 } @compute @workgroup_size(1) fn main(in : In) { if ‹in.a.x > 0 { «workgroupBarrier()»; } }",
            $"{barrier} {Decide()} 'in' with its member 'c', {different}");

        // For a subgroup, only what can differ in it is a reason.
        WgslFlowTests.CheckProblems(WriteCompute("var x = subgroupAdd(1u); var y = id; loop { if ‹x > 0 { _ = «subgroupAny(true)»; } if group.x > 0 { break; } x = y; }"), $"All invocations of a subgroup have to call 'subgroupAny' together. {Decide()} 'id', {different} The rule for this is 'subgroup_uniformity'.");
        WgslFlowTests.CheckProblems(WriteCompute("var x = id; var y = subgroupAdd(1u); loop { y = subgroupAdd(1u); if group.x > 0 { break; } if ‹y + x > 0 { _ = «subgroupAny(true)»; } x = y; }"), $"All invocations of a subgroup have to call 'subgroupAny' together. {Decide()} 'id', {different} The rule for this is 'subgroup_uniformity'.");

        // An argument has to be the same by itself. It is what decides, whatever has made it so.
        WgslFlowTests.CheckProblems(WriteCompute("var x = 1u; if id > 0 { x = 2; } _ = subgroupShuffleUp(1, «x»);"), $"'subgroupShuffleUp' needs the same value here in all invocations of a subgroup. It depends on 'id', {different} The rule for this is 'subgroup_uniformity'.");
        WgslFlowTests.CheckProblems(WriteCompute("var x = 1u; if id > 0 { x = 2; } need(‹x);", "fn need(a : u32) { if a > 0 { «workgroupBarrier()»; } }"), $"{barrier} {Decide()} 'id', {different}");
        WgslFlowTests.CheckProblems(WriteCompute("_ = workgroupUniformLoad(«&cells[id]»); _ = subgroupShuffleUp(1, «id + 1»);"), $"'workgroupUniformLoad' needs the same pointer here in all invocations of a workgroup. It depends on 'id', {different}",
            $"'subgroupShuffleUp' needs the same value here in all invocations of a subgroup. It depends on 'id', {different} The rule for this is 'subgroup_uniformity'.");

        // If a function is between both, the place is still that of the built-in function, and the message has that of the call.
        WgslFlowTests.CheckProblems(WriteCompute("\n if ‹id > 0 { need(); }", "fn need() { «workgroupBarrier()»; }\n"), $"{barrier} {Decide()} 'id', {different}");
        WgslFlowTests.CheckProblems(WriteCompute("\n more(‹id + 1);", "fn need(a : u32, b : u32) { if b > 0 { «workgroupBarrier()»; } }\n fn more(b : u32) { need(1, b); }"), $"{barrier} {Decide()} 'id', {different}");
        WgslFlowTests.CheckProblems(WriteCompute("\n var x = id; need(‹&x);", "fn need(p : ptr<function, u32>) { if *p > 0 { «workgroupBarrier()»; } }\n"), $"{barrier} {Decide()} 'id', {different}");
        WgslFlowTests.CheckProblems(WriteCompute("\n _ = load(‹id);", "fn load(i : u32) -> u32 { return workgroupUniformLoad(«&cells[i]»); }\n"), $"'workgroupUniformLoad' needs the same pointer here in all invocations of a workgroup. {Decide()} 'id', {different}");
    }

    private static void EachValueMakesOneProblem()
    {
        CheckBodies("if id > 0 { «workgroupBarrier()»; storageBarrier(); if group.x > 0 { textureBarrier(); } _ = subgroupElect(); }", "if id > 0 { «workgroupBarrier()»; } if id > 0 { «workgroupBarrier()»; }", "if id > 0 { if id > 1 { «workgroupBarrier()»; } storageBarrier(); }",
            "loop { «workgroupBarrier()»; storageBarrier(); if id > 0 { break; } textureBarrier(); }", "if id > 0 { _ = «workgroupUniformLoad(&cells[id])»; }", "_ = workgroupUniformLoad(«&cells[id]»); workgroupBarrier();");
        CheckCalls("fn need() { «workgroupBarrier()»; storageBarrier(); }", "if id > 0 { need(); need(); }");

        // An error is told even if a warning about the same value comes before it in the source, and then the warning is not told any more.
        foreach (string body in new[]
                 {
                     "if id > 0 { @diagnostic(warning, subgroup_uniformity) { _ = subgroupElect(); } «workgroupBarrier()»; }", "@diagnostic(info, subgroup_uniformity) if id > 0 { _ = subgroupElect(); «workgroupBarrier()»; }",
                     "if id > 0 { @diagnostic(info, subgroup_uniformity) { _ = subgroupElect(); } @diagnostic(warning, subgroup_uniformity) { _ = subgroupElect(); } @diagnostic(error, subgroup_uniformity) { _ = «subgroupElect()»; } }",
                 })
        {
            CheckBodies(body);
            Check.Equal(1, WgslFlowTests.FindProblems(new MarkedSource(WriteCompute(body)).Text).Problems.Count, $"How many problems there are in {body}");
        }

        // The same if the function with the barrier is called, because it needs something for both.
        CheckCalls("fn need() { @diagnostic(warning, subgroup_uniformity) { _ = subgroupElect(); } _ = «subgroupElect()»; }", "if id > 0 { need(); }");
        CheckCalls("fn need(a : u32) { @diagnostic(warning, subgroup_uniformity) if a > 0 { _ = subgroupElect(); } if a > 1 { _ = «subgroupElect()»; } }", "need(id);");

        // If a module has other errors, nobody can say anything about this yet.
        CheckPlaces([WriteCompute("if id > 0 { workgroupBarrier(); } _ = «1 + true»;")]);
    }

    private static void ModelFindsTheSame()
    {
        var random = new Random(8);
        (int right, int wrong, int others) = (0, 0, 0);
        for (int i = 0; i < 2_000; i++)
        {
            string source = new RandomModule(random).Write();
            (Module module, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source);
            if (problems.Any(problem => !problem.Message.Contains(" together.", StringComparison.Ordinal)))
            {
                // It has another mistake, such as a loop that never ends.
                others++;
                continue;
            }

            var model = new UniformityModel();
            foreach (FunctionDeclaration function in module.Declarations.OfType<FunctionDeclaration>())
                model.Visit(function);
            HashSet<int> expected = [.. model.Wrong.Select(call => call.Start)];
            Check.True(problems.Count > 0 == expected.Count > 0 && problems.All(problem => expected.Contains(problem.Start)),
                $"The model finds something at {string.Join(", ", expected.Order())}, and the compiler at {string.Join(", ", problems.Select(problem => problem.Start).Order())}, in \"{source}\"");
            (right, wrong) = problems.Count == 0 ? (right + 1, wrong) : (right, wrong + 1);
        }

        Check.True(right > 500 && wrong > 500, $"There is enough of both: {right} right modules, {wrong} wrong ones, and {others} with other mistakes.");
    }

    private static void LongFunctionsAreChecked()
    {
        const int length = 5_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        string variables = Write(length, i => $"var x{i} = group.x; ");
        var watch = Stopwatch.StartNew();
        (string Source, int Count)[] sources =
        [
            // Many variables and many ways. Each way changes another variable.
            (WriteCompute($"{variables} {Write(length, i => $"if group.y > {i} {{ x{i} = id; }} ")} if x0 > 1 {{ workgroupBarrier(); }}"), 1), (WriteCompute($"{variables} if id > 0 {{ }} {Write(length, i => $"else if group.y > {i} {{ x{i} = 1; }} ")}"), 0),
            (WriteCompute($"{variables} loop {{ {Write(length, i => $"if group.y > {i} {{ x{i} = id; {(i % 3 == 0 ? "break" : i % 3 == 1 ? "continue" : "return")}; }} ")} }} if x0 > 1 {{ workgroupBarrier(); }}"), 1),
            (WriteCompute($"{variables} switch group.x {{ default {{ }} {Write(length, i => $"case {i} {{ x{i} = id; }} ")} }} if x{length - 1} > 1 {{ workgroupBarrier(); }}"), 1),
            // Loops in each other, in which all variables change.
            (WriteCompute($"{variables} {Write(100, _ => "loop { if group.x > 1 { break; } ")} {Write(length, i => $"x{i}++; ")} {new string('}', 100)} if x1 > 1 {{ workgroupBarrier(); }}"), 0),
            // It takes as many rounds as there are variables until the last one differs.
            (WriteCompute($"{variables} loop {{ if x0 > 1 {{ workgroupBarrier(); }} if group.x > 1 {{ break; }} {Write(length - 1, i => $"x{i} = x{i + 1}; ")} x{length - 1} = id; }}"), 1),
            // Many barriers that one value keeps from being right, and as many with a value for each.
            (WriteCompute($"loop {{ {Write(length, i => $"if group.x > {i} {{ continue; }} workgroupBarrier(); ")} if id > 1 {{ continue; }} if group.y > 1 {{ break; }} }}"), 1), (WriteCompute(Write(length, i => $"if id > {i} {{ workgroupBarrier(); }} ")), ProblemList.Most),
            ($"diagnostic(warning, subgroup_uniformity); {WriteCompute(Write(length, i => $"if id > {i} {{ _ = subgroupElect(); }} "))}", ProblemList.Most),
            // Many functions in a row, and functions with very many pointers.
            (WriteCompute($"call{length}(id);", $"fn call0(a : u32) {{ if a > 0 {{ workgroupBarrier(); }} }} {Write(length, i => $"fn call{i + 1}(a : u32) {{ call{i}(a); call{i}(a); }} ")}"), 1),
            (WriteCompute($"{Write(250, i => $"var y{i} = {(i == 249 ? "id" : "1u")}; ")} {Write(50, _ => $"change({Write(250, i => $"&y{i}, ")}); ")} if y0 > 1 {{ workgroupBarrier(); }}",
                $"fn change({Write(250, i => $"p{i} : ptr<function, u32>, ")}) {{ let sum = 0 {Write(250, i => $"+ *p{i}")}; {Write(250, i => $"*p{i} = sum; ")} }}"), 1),
        ];
        foreach ((string source, int count) in sources)
        {
            (_, IReadOnlyList<Problem> problems) = WgslFlowTests.FindProblems(source);
            Check.Equal((count, 0), (problems.Count, problems.Count(problem => !problem.Message.Contains(" together.", StringComparison.Ordinal))), $"How many problems there are, and how many of them are about something else, with \"{source[Header.Length..(Header.Length + 200)]}…\"");
        }

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
    }
}
