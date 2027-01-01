using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The built-in functions and the signs with all their versions, and the choice between these.</summary>
internal static class WgslFunctionTests
{
    // What takes the place of a right argument, to make a call wrong, or to make it one of another version.
    private static readonly string[] OtherTypes =
    [
        "bool", "AbstractInt", "AbstractFloat", "i32", "u32", "f32", "f16", "vec2<AbstractInt>", "vec3<AbstractFloat>", "vec3<f32>", "vec4<i32>", "mat2x2<f32>", "array<f32, 2>",
        "texture_2d<f32>", "sampler", "sampler_comparison", "ptr<function, f32>", "texture_storage_2d<rgba8unorm, read>", "texture_storage_2d<rgba8unorm, write>", "ptr<storage, array<f32, 2>, read>",
    ];

    // What the specification says in its tables about the signs, in the form that it has for functions.
    private const string Numbers = "AbstractInt, AbstractFloat, i32, u32, f32, or f16", Floats = "AbstractFloat, f32, or f16", Integers = "AbstractInt, i32, or u32";

    private static readonly Signature[] Arithmetic =
        [Define("(e1: T, e2: T) -> T", $"S is {Numbers}; T is S or vecN<S>"), Define("(ev: vecN<S>, es: S) -> vecN<S>", $"S is {Numbers}"), Define("(es: S, ev: vecN<S>) -> vecN<S>", $"S is {Numbers}")];

    private static readonly (string Signs, Signature[] Signatures)[] Signs =
    [
        ("+ -", [.. Arithmetic, Define("(e1: matCxR<T>, e2: matCxR<T>) -> matCxR<T>", $"T is {Floats}")]),
        ("*",
        [
            .. Arithmetic, Define("(m: matCxR<T>, s: T) -> matCxR<T>", $"T is {Floats}"), Define("(s: T, m: matCxR<T>) -> matCxR<T>", $"T is {Floats}"),
            Define("(m: matCxR<T>, v: vecC<T>) -> vecR<T>", $"T is {Floats}"), Define("(v: vecR<T>, m: matCxR<T>) -> vecC<T>", $"T is {Floats}"),
            Define("(e1: matKxR<T>, e2: matCxK<T>) -> matCxR<T>", $"T is {Floats}"),
        ]),
        ("/ %", Arithmetic),
        ("== !=", [Define("(e1: S, e2: S) -> bool", "S is scalar"), Define("(e1: vecN<S>, e2: vecN<S>) -> vecN<bool>", "S is scalar")]),
        ("< <= > >=", [Define("(e1: S, e2: S) -> bool", $"S is {Numbers}"), Define("(e1: vecN<S>, e2: vecN<S>) -> vecN<bool>", $"S is {Numbers}")]),
        ("& |", [Define("(e1: T, e2: T) -> T", $"S is {Integers}; T is S or vecN<S>"), Define("(e1: T, e2: T) -> T", "T is bool or vecN<bool>")]),
        ("^", [Define("(e1: T, e2: T) -> T", $"S is {Integers}; T is S or vecN<S>")]),
        ("<< >>", [Define("(e1: S, e2: u32) -> S", $"S is {Integers}"), Define("(e1: vecN<S>, e2: vecN<u32>) -> vecN<S>", $"S is {Integers}")]),
        ("&& ||", [Define("(e1: bool, e2: bool) -> bool", "")]),
        ("-", [Define("(e: T) -> T", "S is AbstractInt, AbstractFloat, i32, f32, or f16; T is S or vecN<S>")]),
        ("!", [Define("(e: T) -> T", "T is bool or vecN<bool>")]),
        ("~", [Define("(e: T) -> T", $"S is {Integers}; T is S or vecN<S>")]),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("each version of each built-in function is called, rightly and wrongly", EveryVersionIsCalled));
        tests.Add(("a wrong call gets to know which versions are the closest", MessagesNameTheClosestVersions));
        tests.Add(("some functions, types and numbers have to be enabled", SomeFunctionsHaveToBeEnabled));
        tests.Add(("some arguments have to be known when the module is created", SomeArgumentsAreConstant));
        tests.Add(("what returns nothing cannot be used as a value", SomeFunctionsReturnNothing));
        tests.Add(("the signs work with the types for which the specification has a rule, and with no others", SignsHaveTheirTypes));
    }

    private static Signature Define(string text, string where) => new(FunctionAttributes.None, $"sign{text}", where, []);

    /// <summary>Every function, and for each of its versions all combinations of types.</summary>
    private static IEnumerable<(string Name, FunctionVersion[] Versions)> FindFunctions()
    {
        foreach (var method in typeof(BuiltInFunctions).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Where(method => method.ReturnType == typeof(Signature[])))
        {
            var signatures = (Signature[])method.Invoke(null, null)!;
            string name = Regex.Match(signatures[0].Text, @"^\w+").Value;
            FunctionVersion[] versions = [.. signatures.SelectMany(FunctionModel.Expand)];
            // Every type has a zero value, such as vec2<f32>(). The specification says that once for all of them.
            if (Predeclared.Find(name) != PredeclaredKind.Function)
            {
                versions = [.. versions, .. versions.Where(version => !version.Result.Contains("Abstract") && (version.Template != "" || version.Result == name)).DistinctBy(version => version.Result)
                    .Select(version => version with { Parameters = [] })];
            }

            yield return (name, versions);
        }
    }

    private static void EveryVersionIsCalled()
    {
        int turn = 0;
        foreach ((string name, FunctionVersion[] versions) in FindFunctions())
        {
            var calls = new List<(string Template, string[] Types)>();
            foreach ((_, string template, string[] types, _) in versions)
            {
                // The right ones, then those with one argument too many or one missing, and those with something else in one place.
                calls.Add((template, types));
                calls.Add((template, [.. types, "f32"]));
                if (types.Length > 0)
                    calls.Add((template, types[1..]));
                for (int i = 0; i < 2 * types.Length; i++)
                    calls.Add((template, [.. types[..(i / 2)], OtherTypes[turn++ % OtherTypes.Length], .. types[(i / 2 + 1)..]]));
            }

            // Two arguments can be too late at once, and the list of problems has to hold all of them.
            foreach ((string Template, string[] Types)[] chunk in calls.Chunk(ProblemList.Most / 2))
            {
                CheckCalls(name, versions, chunk, areConstant: true);
                CheckCalls(name, versions, chunk, areConstant: false);
            }
        }
    }

    /// <summary>Lets the compiler check calls of a function, and compares what it finds with the model.</summary>
    /// <param name="areConstant">Whether values are written as such. If not, they come from parameters, and nobody knows them before the shader runs.</param>
    private static void CheckCalls(string name, FunctionVersion[] versions, (string Template, string[] Types)[] calls, bool areConstant)
    {
        var writer = new ValueWriter(areConstant);
        var texts = new List<string>();
        var expected = new List<(FunctionVersion? Version, bool IsTooLate)>();
        foreach ((string template, string[] types) in calls)
        {
            // Almost all functions have a result if each number is 1. This is about types, and not about values.
            bool startsWithZero = name is "atanh" or "smoothstep";
            (string Text, bool IsConstant)[] arguments = [.. types.Select((type, i) => writer.Write(type, i == 0 && startsWithZero ? '0' : '1'))];
            FunctionVersion? version = FunctionModel.Choose(versions, template, types, arguments.All(argument => argument.IsConstant));
            expected.Add((version, version?.Signature.Limits?.Any(limit => limit.IsConstant && !arguments[limit.Argument].IsConstant) ?? false));
            texts.Add($"{(version is { Result: not "" } ? "_ = " : "")}{name}{(template == "" ? "" : $"<{template}>")}({string.Join(", ", arguments.Select(argument => argument.Text))});");
        }

        (Module module, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes(writer.WriteFunction(texts));
        for (int i = 0; i < calls.Length; i++)
        {
            CallExpression call = ((FunctionDeclaration)module.Declarations[0]).Body.Statements[i] switch
            {
                AssignmentStatement assignment => (CallExpression)assignment.Value,
                var statement => ((CallStatement)statement).Call,
            };
            string text = $"{texts[i]} ({string.Join(", ", writer.Parameters)})";
            Problem[] found = [.. problems.Where(problem => problem.Start >= call.Start && problem.Start < call.End)];
            (FunctionVersion? version, bool isTooLate) = expected[i];
            Check.Equal(version is null || isTooLate, found.Length > 0, $"Whether there is something wrong with {text}");
            Check.Equal(version?.Result ?? "", $"{call.Type}", $"The type of {text}");
            if (version is not null)
            {
                Check.Equal(string.Join(", ", version.Parameters), string.Join(", ", call.Arguments.Select(argument => argument.TargetType)), $"What becomes of the arguments in {text}");
                continue;
            }

            string[] lines = found.Single().Message.Split("\n  ");
            string arguments = string.Join(", ", calls[i].Types.Take(16)) + (calls[i].Types.Length > 16 ? ", …" : "");
            Check.True(lines[0].EndsWith($" for ({arguments}). What comes closest:"), $"The message is about the call {text}: {lines[0]}");
            Check.True(lines.Length is > 1 and <= 4 && lines[1..].All(line => versions.Any(one => one.Signature.ToString() == line)), $"The message lists versions of this function: {found[0].Message}");
        }
    }

    private static void MessagesNameTheClosestVersions()
    {
        const string sample = "textureSample(t: texture_2d<f32>, s: sampler, coords: vec2<f32>";
        CheckMessage("clamp(1u, true, 1u)", "There is no 'clamp' for (u32, bool, u32)", "clamp(e: T, low: T, high: T) -> T, where S is AbstractInt, AbstractFloat, i32, u32, f32, or f16; T is S or vecN<S>");
        // All the arguments fit, but one is missing, or there is one too many.
        CheckMessage("textureSample(t, s)", "There is no 'textureSample' for (texture_2d<f32>, sampler)", $"{sample}) -> vec4<f32>");
        CheckMessage("textureSample(t, s, vec2f(), vec2i(), 1)", "There is no 'textureSample' for (texture_2d<f32>, sampler, vec2<f32>, vec2<i32>, AbstractInt)", $"{sample}, offset: vec2<i32>) -> vec4<f32>");
        // All versions are equally far away. Three of them are enough.
        CheckMessage("textureSample(1, s, vec2(1), 2)", "There is no 'textureSample' for (AbstractInt, sampler, vec2<AbstractInt>, AbstractInt)",
            "textureSample(t: texture_2d_array<f32>, s: sampler, coords: vec2<f32>, array_index: A) -> vec4<f32>, where A is i32 or u32",
            "textureSample(t: texture_depth_2d_array, s: sampler, coords: vec2<f32>, array_index: A) -> f32, where A is i32 or u32");
        CheckMessage("textureNumLayers(1, 2, 3)", "There is no 'textureNumLayers' for (AbstractInt, AbstractInt, AbstractInt)", $"{BuiltInFunctions.Find("textureNumLayers").Single()}");
        // Functions that make a value of a type are listed by the name of the type, and the message has the type that the module wants.
        CheckMessage("vec3f(1, 2)", "There is no 'vec3<f32>' for (AbstractInt, AbstractInt)", "vec3<T>(e1: T, e2: T, e3: T) -> vec3<T>, where T is scalar", "vec3<T>(v1: vec2<T>, e1: T) -> vec3<T>, where T is scalar",
            "vec3<T>(e1: T, v1: vec2<T>) -> vec3<T>, where T is scalar");
        CheckMessage("vec2(1, 2, 3)", "There is no 'vec2' for (AbstractInt, AbstractInt, AbstractInt)", "vec2(e1: T, e2: T) -> vec2<T>, where T is scalar");
        CheckMessage("bitcast<f32>(true)", "There is no 'bitcast' for (bool)", "bitcast<T>(e: T) -> T, where T is concrete numeric scalar or concrete numeric vector",
            "bitcast<T>(e: S) -> T, where S is i32, u32, or f32; T is not S and is i32, u32, or f32", "bitcast<vecN<T>>(e: vecN<S>) -> vecN<T>, where S is i32, u32, or f32; T is not S and is i32, u32, or f32");

        static void CheckMessage(string call, string beginning, params string[] versions)
        {
            (_, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes($"@group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var s : sampler; fn f() {{ _ = {call}; }}");
            Check.Equal($"{beginning}. What comes closest:\n  {string.Join("\n  ", versions)}", problems.Single().Message, $"The message for {call}");
        }
    }

    private static void SomeFunctionsHaveToBeEnabled()
    {
        foreach ((string call, string extension) in new[] { ("subgroupAdd(1)", "subgroups"), ("quadSwapX(1f)", "subgroups"), ("subgroupElect()", "subgroups") })
        {
            string name = call[..call.IndexOf('(')];
            CheckEnabled($"fn f() {{ _ = «{call}»; }}", extension, name);
            // Whoever has a function with this name needs nothing.
            WgslTypeTests.CheckProblems($"fn {name}(a : i32) -> i32 {{ return a; }} fn f() {{ _ = {name}(1); }}");
        }

        CheckEnabled("@group(0) @binding(0) var<storage, read_write> a : atomic<«vec2u»>;", "atomic_vec2u_min_max", "atomic<vec2<u32>>");
        CheckEnabled("fn f(a : ptr<storage, atomic<u32>, read_write>) { «atomicStoreMin(a, 1)»; }", "atomic_vec2u_min_max", "atomicStoreMin", "There is no 'atomicStoreMin'");
        foreach (string source in new[] { "alias a = «f16»;", "alias a = vec2<«f16»>;", "var<private> a : «vec3h»;", "struct a { a : «mat2x3h» }", "const a = «f16»(1);", "const a = «vec2h»();" })
            CheckEnabled(source, "f16", Regex.Match(source, "«(.*)»").Groups[1].Value);
        CheckEnabled("const a = vec2(1, «2h»);", "f16", "f16");

        // Without f16, no number becomes one, not even if nothing else fits.
        WgslTypeTests.CheckType("bitcast<f32>(vec2(1.0, 2.0))", "f32", "enable f16;");
        (_, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes("const a = bitcast<f32>(vec2(1.0, 2.0));");
        Check.True(problems.Single().Message.StartsWith("There is no 'bitcast' for (vec2<AbstractFloat>)."), $"The problem is the call: {problems[0].Message}");

        static void CheckEnabled(string marked, string extension, string name, string? otherwise = null)
        {
            WgslTypeTests.CheckProblems(marked, $"'{name}' needs 'enable {extension};'.");
            (_, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes($"enable {extension}; {new MarkedSource(marked).Text}");
            Check.True(otherwise is null ? problems.Count == 0 : problems.Single().Message.StartsWith(otherwise), $"With the extension, this is right, or at least there is such a function: {marked}");
        }
    }

    private static void SomeArgumentsAreConstant()
    {
        // This list is by hand. What the specification says about it is not in its tables.
        string[] calls =
        [
            "textureGather(«», t, s, vec2f())", "textureGather(0, t, s, vec2f(), «»)", "textureGather(d, s, vec2f(), «»)", "textureGatherCompare(d, c, vec2f(), 0, «»)", "textureSample(t, s, vec2f(), «»)",
            "textureSampleBias(t, s, vec2f(), 0, «»)", "textureSampleCompare(d, c, vec2f(), 0, «»)", "textureSampleCompareLevel(d, c, vec2f(), 0, «»)",
            "textureSampleGrad(t, s, vec2f(), vec2f(), vec2f(), «»)", "textureSampleLevel(t, s, vec2f(), 0, «»)", "subgroupBroadcast(1, «»)", "quadBroadcast(1, «»)",
        ];
        const string header = "enable subgroups; @group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var d : texture_depth_2d; @group(0) @binding(2) var s : sampler; @group(0) @binding(3) var c : sampler_comparison; override o : i32;";
        foreach (string call in calls)
        {
            bool isOffset = call.Contains("vec2f()") && !call.Contains("(«");
            foreach ((string value, string? late) in new[] { ("1", null), ("n", null), ("o", "'o' is not known"), ("a", "'a' is not known") })
            {
                string written = isOffset ? $"vec2({(late is null ? value : $"«{value}»")}, 1)" : late is null ? value : $"«{value}»";
                string marked = $"{header} const n = 1; fn f(a : i32) {{ _ = {call.Replace("«»", written)}; }}";
                WgslTypeTests.CheckProblems(marked, late is null ? [] : [$"{late} when the module is created, and that is necessary here."]);
            }
        }

        // Others with such a name can have any value.
        WgslTypeTests.CheckProblems("fn f(a : u32) { _ = extractBits(a, a, a); _ = insertBits(a, a, a, a); } fn g(a : u32, b : ptr<storage, buffer>) { _ = bufferView<f32>(b, a); }");
    }

    private static void SomeFunctionsReturnNothing()
    {
        const string header = "@group(0) @binding(0) var t : texture_storage_2d<rgba8unorm, write>; var<workgroup> a : atomic<u32>; fn g() { } ";
        foreach (string call in new[] { "storageBarrier()", "workgroupBarrier()", "textureBarrier()", "textureStore(t, vec2(), vec4f())", "atomicStore(&a, 1)", "g()" })
        {
            string message = $"'{call[..call.IndexOf('(')]}' returns nothing, and there has to be a value here.";
            WgslTypeTests.CheckProblems($"{header} fn f() {{ {call}; }}");
            WgslTypeTests.CheckProblems($"{header} fn f() {{ _ = «{call}»; let b = «{call}»; if «{call}» {{ }} }}", message, message, message);
        }
    }

    private static void SignsHaveTheirTypes()
    {
        string[] scalars = ["bool", "AbstractInt", "AbstractFloat", "i32", "u32", "f32", "f16"];
        string[] types =
        [
            .. scalars, .. scalars.Select(scalar => $"vec2<{scalar}>"), .. scalars.Select(scalar => $"vec3<{scalar}>"), "mat2x2<AbstractFloat>", "mat2x2<f32>", "mat2x2<f16>", "mat2x3<f32>",
            "mat3x2<AbstractFloat>", "mat3x2<f32>", "mat3x3<f32>", "array<f32, 2>", "texture_2d<f32>", "ptr<function, f32>",
        ];
        foreach ((string signs, Signature[] signatures) in Signs)
        {
            FunctionVersion[] versions = [.. signatures.SelectMany(FunctionModel.Expand)];
            bool isUnary = versions[0].Parameters.Length == 1;
            string[][] operands = isUnary ? [.. types.Select(type => new[] { type })] : [.. types.SelectMany(left => types.Select(right => new[] { left, right }))];
            foreach (string sign in signs.Split(' '))
            {
                foreach (string[][] chunk in operands.Chunk(ProblemList.Most))
                {
                    foreach (bool areConstant in new[] { true, false })
                        CheckSigns(sign, versions, chunk, areConstant);
                }
            }
        }
    }

    private static void CheckSigns(string sign, FunctionVersion[] versions, string[][] operands, bool areConstant)
    {
        var writer = new ValueWriter(areConstant);
        (string Text, bool IsConstant)[][] values = [.. operands.Select(types => types.Select(type => writer.Write(type)).ToArray())];
        string[] texts = [.. values.Select(value => value.Length == 1 ? $"_ = {sign}{value[0].Text};" : $"_ = {value[0].Text} {sign} {value[1].Text};")];
        (Module module, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes(writer.WriteFunction(texts));
        for (int i = 0; i < operands.Length; i++)
        {
            Expression found = ((AssignmentStatement)((FunctionDeclaration)module.Declarations[0]).Body.Statements[i]).Value;
            FunctionVersion? version = FunctionModel.Choose(versions, "", operands[i], values[i].All(value => value.IsConstant));
            string text = $"{texts[i]} ({string.Join(", ", writer.Parameters)})";
            string expected = version is not null ? "" : operands[i].Length == 1 ? $"'{sign}' does not work with '{operands[i][0]}'." : $"'{sign}' does not work with '{operands[i][0]}' and '{operands[i][1]}'.";
            Check.Equal(expected, string.Join(" ", problems.Where(problem => problem.Start >= found.Start && problem.Start < found.End).Select(problem => problem.Message)), $"What is wrong with {text}");
            Check.Equal(version?.Result ?? "", $"{found.Type}", $"The type of {text}");
            Expression[] parts = found is BinaryExpression { Left: var left, Right: var right } ? [left, right] : [((UnaryExpression)found).Operand];
            if (version is not null)
                Check.Equal(string.Join(", ", version.Parameters), string.Join(", ", parts.Select(part => part.TargetType)), $"What becomes of the values in {text}");
        }
    }

    /// <summary>Writes values of any type.</summary>
    /// <param name="areConstant">Whether they are known when the module is created, if there is such a value of the type. Others are parameters of a function.</param>
    private sealed class ValueWriter(bool areConstant)
    {
        public List<string> Parameters { get; } = [];

        /// <param name="digit">What each number is in it, if it is a constant.</param>
        public (string Text, bool IsConstant) Write(string type, char digit = '1')
        {
            if ((areConstant || type.Contains("Abstract")) && WriteConstant(type, digit) is { } constant)
                return (constant, true);
            int index = Parameters.FindIndex(parameter => parameter.EndsWith($": {type}"));
            if (index < 0)
            {
                index = Parameters.Count;
                Parameters.Add($"p{index}: {type}");
            }

            return ($"p{index}", false);
        }

        public string WriteFunction(IEnumerable<string> statements) =>
            $"enable f16; enable subgroups; enable atomic_vec2u_min_max; fn test({string.Join(", ", Parameters)}) {{\n{string.Join("\n", statements)}\n}}";

        /// <returns>A value, or null if there is none that is known when the module is created.</returns>
        private static string? WriteConstant(string type, char digit) => type switch
        {
            "bool" => "true",
            "AbstractInt" => $"{digit}",
            "AbstractFloat" => $"{digit}.0",
            "i32" => $"{digit}i",
            "u32" => $"{digit}u",
            "f32" => $"{digit}f",
            "f16" => $"{digit}h",
            _ when type.StartsWith("vec") => $"{type[..4]}({WriteConstant(type[5..^1], digit)})",
            _ when type.StartsWith("mat") => $"{type[..6]}({string.Join(", ", Enumerable.Repeat(WriteConstant(type[7..^1], digit), (type[3] - '0') * (type[5] - '0')))})",
            _ when type.StartsWith("array<") && type.Contains(", ") => $"{type}()",
            _ => null,
        };
    }
}
