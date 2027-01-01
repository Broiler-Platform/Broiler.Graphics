using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Conformance;

// There is a namespace Broiler.Regex, which would come first.
using Match = System.Text.RegularExpressions.Match;
using Regex = System.Text.RegularExpressions.Regex;
using RegexOptions = System.Text.RegularExpressions.RegexOptions;

/// <summary>
/// Has the front end of the compiler judge the examples in the specification of WGSL. All of them have to fit the grammar, also those with a mistake on purpose. And each of them
/// has to get the verdict that the text gives it: what is wrong, and in which lines.
/// </summary>
internal static class ExampleCheck
{
    /// <summary>The examples that are a part of a function, although nothing says so.</summary>
    private static readonly string[] Unmarked = ["Type inference for literals"];

    /// <summary>The examples that are no modules, but one expression per line.</summary>
    private static readonly string[] Expressions = ["Zero-valued vectors", "Zero-valued arrays"];

    private const string Texture = "@group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var s : sampler;", Generate = "fn generateValue() -> i32 { return 1; }";

    /// <summary>What a reader sees, and a compiler does not. In all other examples, everything is there, and everything is right.</summary>
    private static readonly Example[] Examples =
    [
        // They say themselves what is wrong, or the markup does.
        new("Invalid swizzle views", 6, 9, 10, 13, 18),
        new("Shader-creation errors from override-expressions", 3),
        new("WGSL Invalid loop break from a continuing clause", 13),
        new("Invalid continue bypasses declaration", 5),
        new("Obviously infinite loops", 3),
        new("Discard will not terminate a loop", 3),
        new("return required in functions that have a return type", 7),
        new("continue must be in a loop", 5),
        new("Static assertion examples", 11),
        new("Alias analysis", 14, 37),
        new("workgroup_size Attribute", 14),
        new("WGSL invalid textureSample", 9),
        new("WGSL using function variable", 11),
        new("Invalid composite value WGSL", 14),
        new("Loop uniformity WGSL", 5),
        new("User-defined function call uniformity WGSL", 14),

        // Nobody has these extensions.
        new("Using hypothetical enable-extensions", 3, 4, 7, 15, 16),

        // They take something for granted.
        new("Range diagnostic filter on texture sampling") { Declarations = Texture },
        new("Global diagnostic filter for derivative uniformity") { Declarations = Texture },
        new("decimal floating point literals") { Directives = "enable f16;" },
        new("hexadecimal floating point literals") { Directives = "enable f16;" },
        new("Component-wise addition") { Declarations = "var<private> a : vec3f; var<private> b : vec3f;" },
        new("Access modes for buffers") { Declarations = "struct Buffer { a : f32 }" },
        new("WGSL Switch") { Declarations = Generate },
        new("WGSL Switch with default combined") { Declarations = Generate },

        // Here it is only about parentheses. There are no types with which the last three lines would be right.
        new("Operator precedence corner cases", 3, 4, 5) { Declarations = "var<private> x : i32; var<private> y : i32; var<private> z : i32; var<private> w : i32;" },

        // They leave something out.
        new("Declaring built-in values") { Directives = "enable clip_distances;", Changes = [("-> VertexOutput {}", "-> VertexOutput { return VertexOutput(); }"), ("-> FragmentOutput {}", "-> FragmentOutput { return FragmentOutput(); }")] },
        new("Applying location attributes") { Changes = [("// ...", "return vec4f();")] },
        new("Mixing builtins and user-defined IO") { Changes = [("// ...", "return MyOutputs();")] },
        new("Runtime-sized array layout examples") { Changes = [("var<storage> directions", "@group(0) @binding(1) var<storage> directions")] },

        // The function in line 33 has no body, and so it returns nothing in line 37. Line 14 says that a structure with a location cannot be in another one. But that is only an
        // error if an entry point has such a structure, and here none has.
        new("Invalid location assignments", 5, 23, 29, 35, 37),

        // The example has the same names again further down.
        new("Component reference from a composite reference", 140, 155, 171),

        // The same holds for line 92 here. Line 43 says that f32 does not have this number. But without a suffix, the number is rounded.
        new("Type inference for literals", 12, 31, 38, 39, 41, 42, 52, 82, 85, 92, 94, 97, 103),

        // Line 39 says that the body of a loop cannot have a variable with the name of the loop's own one. But a test of the official suite needs that, and all browsers take it.
        new("Valid and invalid declarations", 17, 20, 34, 44, 51, 54),

        // Here the example itself breaks a rule that the specification has elsewhere: there are no pointers to a component of a vector, atomics in storage need read_write, comparing
        // needs another kind of sampler, and two resources of an entry point cannot have the same binding.
        new("Assignments", 17),
        new("Using phony-assignment to occupy bindings without using them", 6),
        new("Gather depth comparison") { Changes = [("var s: sampler;", "var s: sampler_comparison;")] },
        new("bufferLength values") { Changes = [("@group(0) @binding(0) var<storage> b2", "@group(0) @binding(1) var<storage> b2")] },

        // The two private variables lack their address space, one has the members of the other, and the last one has another type than the function takes.
        new("Valid and invalid pointer arguments", 52, 60)
        {
            Changes =
            [
                ("var usable_priv", "var<private> usable_priv"), ("var unusable_priv", "var<private> unusable_priv"), ("unusable_priv.x", "unusable_priv[0]"), ("(*b_func)[0]", "(*b_func).x"), ("x : i32", "x : f32"),
            ],
        },

        // These are no modules. They tell in the words of WGSL what a built-in function does, for any address space AS and any type T.
        .. ((string[])["addition", "subtraction", "maximum", "minimum", "bitwise and", "bitwise or", "bitwise xor", "exchange"]).Select(static operation => new Example($"Operation of atomic {operation} as a function", 3)),
        new("Operation of atomic compare exchange as a function", 3, 4),
    ];

    /// <param name="specification">The source of the specification.</param>
    public static bool Run(string specification)
    {
        Match[] examples = Regex.Matches(specification, @"<div class=['""]?example([^'"">]*)['""]?([^>]*)>\s*(?:<span[^>]*></span>\s*)?<xmp[^>]*>(.*?)</xmp>", RegexOptions.Singleline).ToArray();
        var problems = new List<string>();
        Dictionary<string, Example> known = Examples.ToDictionary(static example => example.Heading);
        int right = 0;
        foreach (Match found in examples)
        {
            string kind = found.Groups[1].Value, heading = Regex.Match(found.Groups[2].Value, @"heading=(['""])(.*?)\1").Groups[2].Value, module = ToModule(kind, heading, found.Groups[3].Value.ReplaceLineEndings("\n"));
            var list = new ProblemList();
            if (Parser.Read(module, (Extensions)~0, list) is null)
                problems.Add($"\"{heading}\" ({kind.Trim()}) does not fit the grammar: {string.Join(" ", list.Problems.Select(static problem => problem.Message))}");

            known.Remove(heading, out Example? example);
            example ??= new Example(heading);
            foreach ((string old, string other) in example.Changes)
            {
                if (!module.Contains(old, StringComparison.Ordinal))
                    problems.Add($"\"{heading}\" does not have this any more: {old}");
                module = module.Replace(old, other, StringComparison.Ordinal);
            }

            ShaderModule judged = ShaderModule.Read($"{example.Directives}{module}{example.Declarations}", (Extensions)~0);
            (int Line, string Message)[] errors = [.. judged.Problems.Where(static problem => problem.Severity == Severity.Error).Select(problem => (judged.FindPlace(problem.Start).Line, problem.Message)).Order()];
            if (!errors.Select(static error => error.Line).Distinct().SequenceEqual(example.Wrong))
                problems.Add($"\"{heading}\" should be wrong in the lines [{string.Join(", ", example.Wrong)}], and it is: {string.Join(" ", errors.Select(static error => $"{error.Line}: {error.Message}"))}");
            else if (errors.Length == 0)
                right++;
        }

        problems.AddRange(known.Keys.Select(static heading => $"\"{heading}\" is not there any more."));
        Console.WriteLine($"examples: {examples.Length} in the specification, {right} of them right, {problems.Count} are judged in another way than it says");
        foreach (string problem in problems)
            Console.WriteLine($"  {problem}");
        return problems.Count == 0;
    }

    /// <summary>Puts a module around an example that is only a part of one. Its first line stays the first one.</summary>
    private static string ToModule(string kind, string heading, string code)
    {
        int number = 0;
        return kind.Contains("function-scope", StringComparison.Ordinal) || Unmarked.Contains(heading) ? $"fn example() {{{code}}}"
            : kind.Contains("type-scope", StringComparison.Ordinal) ? $"alias example = {code};"
            : Expressions.Contains(heading) ? Regex.Replace(code, @"^\s*(\S.*?)\s*(//.*)?$", line => $"const example{number++} = {line.Groups[1].Value};", RegexOptions.Multiline)
            : code;
    }

    /// <summary>An example that not everybody can judge as it is.</summary>
    /// <param name="Heading">What stands above it.</param>
    /// <param name="Wrong">The lines in which something is wrong. If it is only a part of a module, they count from what is put around it.</param>
    private sealed record Example(string Heading, params int[] Wrong)
    {
        /// <summary>Directives that it takes for granted. They come in front of it, in the same line.</summary>
        public string Directives { get; init; } = "";

        /// <summary>Declarations that it takes for granted. They come behind it, so that its lines keep their numbers.</summary>
        public string Declarations { get; init; } = "";

        /// <summary>What it should have, where it leaves something out or has a slip.</summary>
        public (string Old, string New)[] Changes { get; init; } = [];
    }
}
