using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The constants that a pipeline sets, and the checks of a shader that had to wait for them.</summary>
internal static class WgslConstantTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a number of the API becomes one of the type that a constant has", NumbersBecomeTypes));
        tests.Add(("a pipeline calls a constant by its number, and only by its name if it has none", ConstantsHaveKeys));
        tests.Add(("a constant without a value needs one as soon as the shader needs the constant", MissingValuesAreTold));
        tests.Add(("constants can be made of others, unless the pipeline sets them", ConstantsAreMadeOfOthers));
        tests.Add(("whatever depends on a constant is checked when a pipeline sets it", ValuesAreChecked));
        tests.Add(("only what an entry point needs can be wrong for a pipeline", OnlyNeededPartsCount));
        tests.Add(("the device decides how large a workgroup can be", DevicesDecideAboutWorkgroups));
        tests.Add(("a message names the constants from which it comes", MessagesNameConstants));
        tests.Add(("several pipelines can use a module at the same time", PipelinesDoNotMeet));
        tests.Add(("constants of a pipeline do the same as those of a module with the same values", ConstantsAreLikeThoseOfTheModule));
        tests.Add(("the deepest and the longest modules can have constants too", LargeModulesCanHaveConstants));
    }

    /// <summary>Builds the program of the first entry point. The module is right by itself.</summary>
    /// <param name="constants">What the pipeline sets: <c>a=1 b=2.5</c>.</param>
    private static ShaderProgram Build(string source, string constants = "", ShaderLimits? limits = null)
    {
        TestModules.Add(source);
        ShaderModule module = ShaderModule.Read(source, (Extensions)~0);
        Check.Equal("", string.Join(" ", module.Problems), $"What is wrong with {source} before there is a pipeline");
        return module.EntryPoints[0].Build(constants.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(constant => constant.Split('=')).ToDictionary(pair => pair[0], pair => double.Parse(pair[1], CultureInfo.InvariantCulture)), limits ?? new ShaderLimits());
    }

    /// <summary>Checks what is wrong with a program. In the source, the place of each problem is between « and ».</summary>
    private static void CheckProgram(string marked, string constants, params string[] messages) => CheckProgram(marked, constants, null, messages);

    private static void CheckProgram(string marked, string constants, ShaderLimits? limits, params string[] messages)
    {
        var source = new MarkedSource(marked);
        ShaderProgram program = Build(source.Text, constants, limits);
        source.CheckProblems([.. program.Problems.OrderBy(problem => problem.Start)], messages);
        Check.Equal(messages.Length == 0, program.IsValid, $"Whether a pipeline can use {source.Text} with {constants}");
    }

    private static void NumbersBecomeTypes()
    {
        foreach ((string type, double number, string? expected) in new (string, double, string?)[]
                 {
                     ("bool", 0, "false"), ("bool", -0.0, "false"), ("bool", 1, "true"), ("bool", -1, "true"), ("bool", 0.5, "true"), ("bool", double.Epsilon, "true"), ("bool", double.MaxValue, "true"),

                     // What is behind the point gets lost, and only then the number has to fit.
                     ("i32", 0, "0"), ("i32", -0.9, "0"), ("i32", 2.9, "2"), ("i32", -2.9, "-2"), ("i32", 2147483647, "2147483647"), ("i32", 2147483647.9, "2147483647"), ("i32", 2147483648, null), ("i32", -2147483648.9, "-2147483648"), ("i32", -2147483649, null), ("i32", 1e300, null), ("i32", -1e300, null),
                     ("u32", 0, "0"), ("u32", -0.9, "0"), ("u32", -1, null), ("u32", 4294967295, "4294967295"), ("u32", 4294967295.9, "4294967295"), ("u32", 4294967296, null), ("u32", 1e300, null),

                     // These are rounded to the nearest one. Between the largest one and infinity, that is so as well.
                     ("f32", 0.1, "0.1"), ("f32", -2.5, "-2.5"), ("f32", 1e-50, "0"), ("f32", float.MaxValue, "3.4028235e+38"), ("f32", 3.4028235677973362e38, "3.4028235e+38"), ("f32", 3.4028235677973366e38, null), ("f32", -1e39, null), ("f32", double.MaxValue, null),
                     ("f16", 0.1, "0.099975586"), ("f16", 65504, "65504"), ("f16", -65504, "-65504"), ("f16", 65505, null), ("f16", 65536, null), ("f16", 1e39, null),
                 })
        {
            // The message shows the value, because there is no such part whatever it is.
            string source = $"enable f16; override «o» : {type}; @fragment fn main() {{ let x = array(1, 2)[10 + 0 * i32(o)]; }}";
            string shown = number.ToString(CultureInfo.InvariantCulture).ToLowerInvariant();
            var marked = new MarkedSource(source);
            Check.Equal(expected is null ? $"'o' has the type '{type}', and the pipeline sets it to {shown}. That does not fit." : $"'array<i32, 2>' has no part 10. The last one is 1. Here, 'o' is {expected}.",
                string.Join(" ", ShaderModule.Read(marked.Text, (Extensions)~0).EntryPoints[0].Build(new Dictionary<string, double> { ["o"] = number }, new ShaderLimits()).Problems.Select(problem => problem.Message)), $"What becomes of {shown} as {type}");
            if (expected is null)
                marked.CheckProblems(ShaderModule.Read(marked.Text, (Extensions)~0).EntryPoints[0].Build(new Dictionary<string, double> { ["o"] = number }, new ShaderLimits()).Problems, $"'o' has the type '{type}', and the pipeline sets it to {shown}. That does not fit.");
        }

        // The API has no such numbers. But nobody can rely on that here.
        foreach (double number in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            foreach (string type in new[] { "bool", "i32", "u32", "f32", "f16" })
                Check.True(!ShaderModule.Read($"enable f16; override o : {type}; @fragment fn main() {{ _ = o; }}", (Extensions)~0).EntryPoints[0].Build(new Dictionary<string, double> { ["o"] = number }, new ShaderLimits()).IsValid, $"{number} does not fit into {type}.");
        }
    }

    private static void ConstantsHaveKeys()
    {
        const string source = "@id(7) override a = 1u; override b = 2u; override 数 = 3u; @id(0) override d = 4u; override never = 5u; @compute @workgroup_size(a, b, 数) fn main() { _ = d; }";
        foreach ((string constants, uint a, uint b, uint c) in new[] { ("", 1u, 2u, 3u), ("7=9", 9u, 2u, 3u), ("b=9", 1u, 9u, 3u), ("数=9 b=8 7=7 0=6", 7u, 8u, 9u), ("never=9", 1u, 2u, 3u) })
            Check.Equal((a, b, c), Build(source, constants).WorkgroupSize, $"What a pipeline gets that sets {constants}");

        foreach (string key in new[] { "x", "07", "1", "B", "数数", "main", "b\0" })
            CheckProgram($"«»{source}", $"{key}=1", $"There is no constant '{key}' that a pipeline could set.");
        CheckProgram($"«»«»{source}", "a=1 d=1", "There is no constant 'a' that a pipeline could set. It has to use the number 7 for this one.", "There is no constant 'd' that a pipeline could set. It has to use the number 0 for this one.");

        // Two names are the same only if they have the same characters, and not if they only look the same.
        CheckProgram("«»override s\u00E9 = 1; @fragment fn main() { _ = s\u00E9; }", "se\u0301=1", "There is no constant 'se\u0301' that a pipeline could set.");

        // A value has to fit even if nobody needs it.
        CheckProgram("override «never» = 1u; @fragment fn main() { }", "never=-1", "'never' has the type 'u32', and the pipeline sets it to -1. That does not fit.");

        // There is an end to the list of problems.
        var many = Enumerable.Range(0, 1000).ToDictionary(i => $"x{i}", _ => 1.0);
        Check.Equal(ProblemList.Most, ShaderModule.Read(source, []).EntryPoints[0].Build(many, new ShaderLimits()).Problems.Count, "How many problems there are with 1000 unknown constants");
        Check.Throws<ArgumentNullException>(() => ShaderModule.Read(source, []).EntryPoints[0].Build(null!, new ShaderLimits()), "No constants at all");
        Check.Throws<ArgumentNullException>(() => ShaderModule.Read(source, []).EntryPoints[0].Build(many, null!), "No limits at all");
    }

    private static void MissingValuesAreTold()
    {
        static string Missing(string name) => $"'{name}' has no value in the module. So the pipeline has to set it.";
        const string main = "@fragment fn main()";
        foreach (string marked in new[]
                 {
                     $"override «a» : i32; {main} {{ _ = a; }}", $"@id(5) override «a» : bool; {main} {{ _ = a; }}", $"override «a» : i32; fn f() {{ _ = a; }} {main} {{ f(); }}", $"override «a» : i32; var<private> p = a; {main} {{ p = 1; }}",

                     // It does not matter whether the shader gets there.
                     $"override «a» : i32; {main} {{ if false {{ _ = a; }} }}", $"override «a» : bool; {main} {{ _ = true || a; }}", $"override «a» : i32; {main} {{ return; _ = a; }}",

                     // Types and attributes need constants as well.
                     "override «a» : i32; @compute @workgroup_size(a) fn main() { }", "override «a» : i32; var<workgroup> w : array<i32, a>; @compute @workgroup_size(1) fn main() { _ = &w; }", "override «a» : i32; alias t = array<i32, a + 1>; var<workgroup> w : t; @compute @workgroup_size(1) fn main() { _ = &w; }",
                 })
        {
            CheckProgram(marked, "", Missing("a"));
            CheckProgram(marked.Replace("«", "").Replace("»", ""), marked.Contains("@id(5)") ? "5=1" : "a=1");
        }

        // One that is made of another needs this one too, even if the pipeline sets its value.
        CheckProgram($"override «a» : i32; override b = a; {main} {{ _ = b; }}", "", Missing("a"));
        CheckProgram($"override «a» : i32; override b = a; {main} {{ _ = b; }}", "b=1", Missing("a"));
        CheckProgram($"override «a» : i32; override «b» : i32; override c : i32; {main} {{ _ = a + b; }}", "", Missing("a"), Missing("b"));
        foreach (string right in new[] { $"override a : i32; {main} {{ }}", $"override a : i32; fn f() {{ _ = a; }} {main} {{ }}", $"override a : i32; override b = a; {main} {{ }}", $"override a : i32; var<private> p = a; {main} {{ }}", $"override a : i32; alias t = array<i32, a>; var<workgroup> w : t; {main} {{ }}", $"override a = 1; {main} {{ _ = a; }}" })
            CheckProgram(right, "");

        // If the value does not fit, this is the only problem. The one of the module does not take its place.
        CheckProgram($"override «a» : u32; {main} {{ _ = a; }}", "a=-1", "'a' has the type 'u32', and the pipeline sets it to -1. That does not fit.");
        CheckProgram($"override «a» = 0u; {main} {{ _ = 1 / a; }}", "a=-1", "'a' has the type 'u32', and the pipeline sets it to -1. That does not fit.");
    }

    private static void ConstantsAreMadeOfOthers()
    {
        // The order in the source does not matter.
        const string source = "override c = a + b; override b = a * 3u; override a = 2u; @compute @workgroup_size(a, b, c) fn main() { }";
        foreach ((string constants, uint a, uint b, uint c) in new[] { ("", 2u, 6u, 8u), ("a=3", 3u, 9u, 12u), ("b=1", 2u, 1u, 3u), ("c=5", 2u, 6u, 5u), ("a=1 c=7", 1u, 3u, 7u), ("a=7 b=8 c=9", 7u, 8u, 9u) })
            Check.Equal((a, b, c), Build(source, constants).WorkgroupSize, $"What a pipeline gets that sets {constants}");

        // The example of the specification. If the pipeline sets a constant, nobody calculates the value that it has in the module.
        const string example = "override a : i32 = 0; override b = 1 / «a»; @fragment fn frag1() { _ = b; } @fragment fn frag2() { }";
        string right = new MarkedSource(example).Text;
        CheckProgram(example, "", "A whole number cannot be divided by 0. Here, 'a' is 0.");
        CheckProgram(right, "a=1");
        CheckProgram(right, "b=1");
        CheckProgram(right, "a=0 b=0");
        Check.True(ShaderModule.Read(right, []).EntryPoints[1].Build(new Dictionary<string, double>(), new ShaderLimits()).IsValid, "What is wrong with a constant does not matter for an entry point that does not use it.");

        // But those of which it is made are still there, with their own mistakes.
        CheckProgram("override a = 0; override b = 1 / «a»; override c = b; @fragment fn main() { _ = c; }", "c=1", "A whole number cannot be divided by 0. Here, 'a' is 0.");

        // One mistake makes one problem, also if others use what is wrong.
        CheckProgram("override a = 0; override b = 1 / «a»; override c = b; var<workgroup> w : array<u32, c>; @compute @workgroup_size(b) fn main() { _ = w[c]; _ = 1 / b; }", "", "A whole number cannot be divided by 0. Here, 'a' is 0.");
    }

    private static void ValuesAreChecked()
    {
        const string zero = "A whole number cannot be divided by 0.", main = "@compute @workgroup_size(1) fn main()", raw = "@group(0) @binding(0) var<storage> raw : buffer;";
        static string Part(string type, long position, long last) => $"'{type}' has no part {position}. The last one is {last}.";
        static string TooLarge(string calculation, string type = "f32") => $"{calculation} has no result that '{type}' can hold.";
        (string Type, string Marked, double Right, double Wrong, string Message)[] cases =
        [
            // Signs. What is on the left can be known only while the shader runs.
            ("i32", $"{main} {{ _ = 1 / «o»; }}", 1, 0, zero), ("u32", $"{main} {{ _ = 1 % «o»; }}", 1, 0, zero), ("i32", $"{main} {{ _ = vec2(1) / «vec2(1, o)»; }}", 1, 0, zero), ("i32", $"{main} {{ var x = 1; x = x / «o»; }}", 1, 0, zero), ("i32", $"{main} {{ var x = 1; x %= «o»; }}", 1, 0, zero), ("i32", $"{main} {{ var x = 1; x = x / («1 - o»); }}", 0, 1, zero),
            ("i32", $"const least = i32(-2147483648); {main} {{ _ = «least / o»; }}", 1, -1, TooLarge("-2147483648 / -1", "i32")), ("f32", $"{main} {{ _ = «1 / o»; }}", 0.5, 0, TooLarge("1 / 0")), ("f32", $"{main} {{ _ = «o * 2»; }}", 1e38, 3e38, TooLarge("3e+38 * 2")), ("f32", $"{main} {{ let x = 1 + «-o * o»; }}", 1e18, 1e20, TooLarge("-1e+20 * 1e+20")),
            ("u32", $"{main} {{ var x = 1; x = x << «o»; }}", 31, 32, "A number with 32 bits cannot be shifted by 32."), ("u32", $"{main} {{ var x = 1u; x >>= «o»; }}", 0, 40, "A number with 32 bits cannot be shifted by 40."), ("u32", $"{main} {{ _ = «o << 31»; }}", 1, 2, TooLarge("2 << 31", "u32")), ("u32", $"{main} {{ _ = «1i << o»; }}", 30, 31, TooLarge("1 << 31", "i32")),

            // Parts with numbers.
            ("i32", $"{main} {{ _ = vec3(1)[«o»]; }}", 2, 3, Part("vec3<i32>", 3, 2)), ("i32", $"{main} {{ var x : vec2f; x[«o»] = 1; }}", 1, -1, "An index cannot be negative, and this one is -1."), ("u32", $"{main} {{ var x : mat2x4f; _ = x[«o»].y; }}", 1, 2, Part("mat2x4<f32>", 2, 1)), ("u32", $"{main} {{ var x : mat2x4f; _ = x[1][«o»]; }}", 3, 4, Part("vec4<f32>", 4, 3)),
            ("i32", $"{main} {{ let x = array(1, 2, 3); let y = x[«o + 1»]; }}", 1, 2, Part("array<i32, 3>", 3, 2)), ("i32", $"{main} {{ var x = array(1, 2); let p = &x; p[«o»] += 1; }}", 1, 2, Part("array<i32, 2>", 2, 1)), ("i32", $"@group(0) @binding(0) var<storage> x : array<f32>; {main} {{ _ = x[«o»]; }}", 1e9, -1, "An index cannot be negative, and this one is -1."),

            // Functions.
            ("f32", $"{main} {{ var x = 1f; x = «clamp(x, o, 1)»; }}", 1, 2, "The lower end of 'clamp' is 2, and the upper one is only 1."), ("i32", $"{main} {{ let x = «clamp(vec2(1), vec2(0, o), vec2(5))»; }}", 5, 6, "The lower end of 'clamp' is 6, and the upper one is only 5."), ("f32", $"{main} {{ var x = 1f; x = «smoothstep(o, 1, x)»; }}", 2, 1, "The two edges of 'smoothstep' have to differ, and both are 1."),
            ("u32", $"{main} {{ var x = 1; x = «extractBits(x, 8, o)»; }}", 24, 25, "There are only 32 bits, and the offset 8 with the count 25 goes beyond them."), ("u32", $"{main} {{ var x = 1; x = «insertBits(x, x, o, 2)»; }}", 30, 31, "There are only 32 bits, and the offset 31 with the count 2 goes beyond them."), ("i32", $"{main} {{ var x = 1f; x = ldexp(x, «o»); }}", 128, 129, "This can be at most 128, and not 129."),
            ("f32", $"{main} {{ _ = «sqrt(o)»; }}", 0, -1, TooLarge("sqrt(-1)")), ("f32", $"{main} {{ _ = «log(o)»; }}", 1, 0, TooLarge("log(0)")), ("f32", $"{main} {{ _ = pack2x16float(«vec2(1, o)»); }}", 65504, 70000, "70000 does not fit into 'f16'."), ("f32", $"{main} {{ _ = quantizeToF16(«o»); }}", 65504, -70000, "-70000 does not fit into 'f16'."), ("u32", $"{main} {{ _ = «bitcast<f32>(o)»; }}", 0, 0x7F800000, TooLarge("'bitcast'")),
            ("f32", $"{main} {{ let x = «f16(o)»; }}", 65504, 70000, "70000 does not fit into 'f16'."), ("u32", $"{main} {{ _ = subgroupShuffle(1, «o»); }}", 127, 128, "This can be at most 127, and not 128."), ("i32", $"{main} {{ var x = 1; _ = subgroupShuffleUp(x, «u32(o)»); }}", 127, 128, "This can be at most 127, and not 128."),

            // Sizes. Then even a number that the module knows can be too large.
            ("i32", $"var<workgroup> w : array<u32, «o»>; {main} {{ _ = &w; }}", 1, 0, "A size has to be at least 1, and not 0."), ("i32", $"var<workgroup> w : array<u32, «o - 2»>; {main} {{ _ = &w; }}", 3, 1, "A size has to be at least 1, and not -1."), ("u32", $"alias t = array<u32, «o»>; var<workgroup> w : t; {main} {{ _ = &w; }}", 1, 0, "A size has to be at least 1, and not 0."),
            ("i32", $"var<workgroup> w : «array»<vec4f, o>; {main} {{ _ = &w; }}", 1, 2147483647, "This would have more than 4294967295 bytes, and that is too much for any type."), ("i32", $"var<workgroup> w : «array<u32, o>»; {main} {{ _ = &w; }}", 1, 65536, "'array<u32, 65536>' cannot be in the address space 'workgroup'. Only in 'storage', an array can have more than 65535 elements."),
            ("i32", $"var<workgroup> w : array<u32, o>; {main} {{ _ = w[«2»]; }}", 3, 2, Part("array<u32, 2>", 2, 1)), ("i32", $"var<workgroup> w : array<u32, o>; fn f(p : ptr<workgroup, array<u32, o>>) {{ p[«2»] = 1; }} {main} {{ f(&w); }}", 3, 2, Part("array<u32, 2>", 2, 1)),
            ("i32", $"var<workgroup> w : buffer<«o»>; {main} {{ _ = &w; }}", 6, 7, "The size of a buffer has to be a multiple of 2."), ("i32", $"var<workgroup> w : buffer<«o»>; {main} {{ _ = &w; }}", 8, -8, "A size has to be at least 1, and not -8."),

            // Views of buffers.
            ("i32", $"{raw} {main} {{ _ = bufferView<vec2f>(&raw, «o»); }}", 8, 4, "A view of 'vec2<f32>' can only begin at a multiple of 8, and not at 4."), ("i32", $"{raw} {main} {{ _ = bufferView<u32>(&raw, «o»); }}", 0, -4, "This has to be at least 0, and not -4."), ("u32", $"{raw} {main} {{ _ = bufferArrayView<array<vec2f>>(&raw, 0, «o»); }}", 16, 12, "Each element of the array has 8 bytes here. So the view cannot end at 12."),
            ("u32", $"{raw} {main} {{ _ = bufferArrayView<array<vec2f>>(&raw, 0, «o»); }}", 8, 4, "'array<vec2<f32>>' needs at least 8 bytes, and not 4."), ("u32", $"var<workgroup> w : buffer<16>; {main} {{ _ = «bufferView<u32>(&w, o)»; }}", 12, 16, "This view needs 20 bytes, and the buffer has 16."), ("u32", $"var<workgroup> w : buffer<o>; {main} {{ var i = 0; _ = «bufferView<vec4f>(&w, i)»; }}", 16, 8, "This view needs 16 bytes, and the buffer has 8."),
            ("u32", $"var<workgroup> w : buffer<o>; fn f(p : ptr<workgroup, buffer>) {{ _ = bufferView<vec4f>(p, 16); }} fn g(p : ptr<workgroup, buffer>) {{ f(p); }} {main} {{ g(«&w»); }}", 32, 16, "'g' needs 32 bytes for its views of this buffer, and it has 16."), ("u32", $"var<workgroup> w : buffer<32>; fn f(p : ptr<workgroup, buffer>) {{ _ = bufferView<vec4f>(p, o); }} {main} {{ f(«&w»); }}", 16, 32, "'f' needs 48 bytes for its views of this buffer, and it has 32."),

            // Attributes and variables.
            ("i32", "@compute @workgroup_size(«o») fn main() { }", 1, 0, "This has to be at least 1, and not 0."), ("i32", "@compute @workgroup_size(1, 1, «o - 5») fn main() { }", 6, 2, "This has to be at least 1, and not -3."), ("u32", "@compute @workgroup_size(16) @subgroup_size(«o») fn main() { }", 8, 12, "This has to be a power of two, and not 12."), ("u32", "@compute @workgroup_size(16) @subgroup_size(«o») fn main() { }", 8, 0, "This has to be at least 1, and not 0."),
            ("i32", $"var<private> p = vec2(1, 2 / «o»); {main} {{ p.x = 1; }}", 1, 0, zero), ("i32", $"fn f(x : i32) -> i32 {{ return x / «o»; }} {main} {{ loop {{ if f(1) == 1 {{ break; }} }} }}", 1, 0, zero),
        ];
        foreach ((string type, string marked, double right, double wrong, string message) in cases)
        {
            string header = $"enable f16; enable subgroups; enable subgroup_size_control; override o : {type};", source = $"{header} {marked}";
            CheckProgram(new MarkedSource(source).Text, FormattableString.Invariant($"o={right}"));
            CheckProgram(source, FormattableString.Invariant($"o={wrong}"), $"{message} Here, 'o' is {wrong.ToString(CultureInfo.InvariantCulture).ToLowerInvariant()}.");

            // It is the same if the value is that of the module.
            CheckProgram(source.Replace($"override o : {type};", FormattableString.Invariant($"override o : {type} = {type}({wrong});")), "", $"{message} Here, 'o' is {wrong.ToString(CultureInfo.InvariantCulture).ToLowerInvariant()}.");
        }

        // Without 'f16', a buffer has whole numbers of 32 bits.
        CheckProgram("override o = 6; var<workgroup> w : buffer<«o»>; @compute @workgroup_size(1) fn main() { _ = &w; }", "", "The size of a buffer has to be a multiple of 4. Here, 'o' is 6.");

        // What a constant is stored in does not know it any more. So nothing is wrong before the shader runs.
        CheckProgram("override o = 0; var<private> p = o; @fragment fn main() { let x = o; var y = o; _ = 1 / x; _ = 1 / y; _ = 1 / p; }", "");
    }

    private static void OnlyNeededPartsCount()
    {
        const string zero = "A whole number cannot be divided by 0. Here, 'o' is 0.";
        foreach (string right in new[]
                 {
                     "fn f() { _ = 1 / o; } @fragment fn main() { _ = o; }", "override p = 1 / o; @fragment fn main() { _ = o; }", "var<private> p = 1 / o; @fragment fn main() { _ = o; }", "var<workgroup> w : array<u32, o>; fn f() { _ = &w; } @compute @workgroup_size(1) fn main() { _ = o; }", "alias t = array<u32, o>; @fragment fn main() { _ = o; }",
                     "@fragment fn main() { _ = o; } @compute @workgroup_size(o) fn other() { _ = 1 / o; }",

                     // If the left side decides, nobody needs the right one.
                     "@fragment fn main() { _ = o != 0 && 1 / o == 1; }", "@fragment fn main() { _ = o == 0 || 1 / o == 1; }", "@fragment fn main() { var x = 1; _ = o != 0 && x / o == 1; }", "@fragment fn main() { _ = (o != 0 && o > 5) && array(1, 2)[o - 1] == 1; }", "@fragment fn main() { _ = false && 1 / o == 1; }",
                 })
        {
            CheckProgram($"override o = 0; {right}", "");
        }

        foreach (string wrong in new[]
                 {
                     // It does not matter whether the shader gets there.
                     "@fragment fn main() { if false { _ = 1 / «o»; } }", "@fragment fn main() { if o != 0 { _ = 1 / «o»; } }", "@fragment fn main() { return; _ = 1 / «o»; }", "@fragment fn main() { _ = select(1, 1 / «o», false); }", "fn f() { _ = 1 / «o»; } @fragment fn main() { while false { f(); } }",
                     "@fragment fn main() { _ = o == 0 && 1 / «o» == 1; }", "@fragment fn main() { _ = o != 0 || 1 / «o» == 1; }", "@fragment fn main() { var x = true; _ = x && 1 / «o» == 1; }",
                 })
        {
            CheckProgram($"override o = 0; {wrong}", "", zero);
        }

        // What depends on a constant waits for the pipeline, even if its value does not matter.
        CheckProgram("override o = true; fn f() { _ = array(1, 2)[5 + i32(false && o)]; } @fragment fn main() { _ = o; }", "");
        CheckProgram("override o = true; @fragment fn main() { _ = array(1, 2)[«5 + i32(false && o)»]; }", "", "'array<i32, 2>' has no part 5. The last one is 1. Here, 'o' is true.");

        // Each entry point has its own verdict.
        ShaderModule module = ShaderModule.Read("override o = 0; @fragment fn first() { _ = o; } @fragment fn second() { _ = 1 / o; } @fragment fn third() { }", []);
        Check.Equal("True False True", string.Join(" ", module.EntryPoints.Select(entry => entry.Build(new Dictionary<string, double>(), new ShaderLimits()).IsValid)), "Whether pipelines can use the three entry points");
    }

    private static void DevicesDecideAboutWorkgroups()
    {
        var limits = new ShaderLimits { MaxComputeWorkgroupSizeX = 10, MaxComputeWorkgroupSizeY = 20, MaxComputeWorkgroupSizeZ = 30, MaxComputeInvocationsPerWorkgroup = 100, MaxComputeWorkgroupStorageSize = 64, SubgroupMinSize = 2, SubgroupMaxSize = 8 };
        string source = "@id(1) override x = 1u; override y = 1u; override z = 1u; @compute «@workgroup_size(x, y, z)» fn main() { }", right = new MarkedSource(source).Text;
        foreach ((string constants, uint x, uint y, uint z) in new[] { ("", 1u, 1u, 1u), ("1=10", 10u, 1u, 1u), ("y=20", 1u, 20u, 1u), ("z=30", 1u, 1u, 30u), ("1=10 y=10", 10u, 10u, 1u), ("1=5 y=4 z=5", 5u, 4u, 5u) })
        {
            ShaderProgram program = Build(right, constants, limits);
            Check.Equal((true, (x, y, z), (uint?)null), (program.IsValid, program.WorkgroupSize, program.SubgroupSize), $"What a pipeline gets with {constants}");
        }

        // The size is the one of the specification if the shader does not say more.
        Check.Equal((7u, 1u, 1u), Build("@compute @workgroup_size(7) fn main() { }").WorkgroupSize, "A workgroup with one dimension");
        Check.Equal((7u, 3u, 1u), Build("@compute @workgroup_size(7, 3) fn main() { }").WorkgroupSize, "A workgroup with two dimensions");
        Check.Equal((0u, 0u, 0u), Build("@fragment fn main() { }").WorkgroupSize, "A shader without workgroups");

        static string TooMany(uint count, string dimension, char letter, uint most, string constant) => $"A workgroup of 'main' has {count} invocations in the {dimension} dimension, and maxComputeWorkgroupSize{letter} is {most}.{(constant == "" ? "" : $" Here, '{constant}' is {count}.")}";
        CheckProgram(source.Replace("«@workgroup_size(x, y, z)»", "@workgroup_size(«x», y, z)"), "1=11", limits, TooMany(11, "first", 'X', 10, "x"));
        CheckProgram(source.Replace("«@workgroup_size(x, y, z)»", "@workgroup_size(x, «y», z)"), "y=21", limits, TooMany(21, "second", 'Y', 20, "y"));
        CheckProgram(source.Replace("«@workgroup_size(x, y, z)»", "@workgroup_size(x, y, «z»)"), "z=31", limits, TooMany(31, "third", 'Z', 30, "z"));
        CheckProgram(source.Replace("«@workgroup_size(x, y, z)»", "@workgroup_size(«x», y, «z»)"), "1=1000 z=4294967295", limits, TooMany(1000, "first", 'X', 10, "x"), TooMany(4294967295, "third", 'Z', 30, "z"));
        CheckProgram(source, "1=10 y=11", limits, "A workgroup of 'main' has 10 * 11 * 1 = 110 invocations, and maxComputeInvocationsPerWorkgroup is 100. Here, 'x' is 10, 'y' is 11 and 'z' is 1.");
        CheckProgram(source, "1=4294967295 y=4294967295 z=4294967295", limits with { MaxComputeWorkgroupSizeX = uint.MaxValue, MaxComputeWorkgroupSizeY = uint.MaxValue, MaxComputeWorkgroupSizeZ = uint.MaxValue },
            "A workgroup of 'main' has 4294967295 * 4294967295 * 4294967295 = 79228162458924105385300197375 invocations, and maxComputeInvocationsPerWorkgroup is 100. Here, 'x' is 4294967295, 'y' is 4294967295 and 'z' is 4294967295.");

        // Without constants, this waits for the pipeline as well.
        CheckProgram("@compute @workgroup_size(«11», 1) fn main() { }", "", limits, TooMany(11, "first", 'X', 10, ""));
        CheckProgram("@compute «@workgroup_size(6, 20)» fn main() { }", "", limits, "A workgroup of 'main' has 6 * 20 * 1 = 120 invocations, and maxComputeInvocationsPerWorkgroup is 100.");
        CheckProgram("@compute @workgroup_size(257, 1) fn main() { }".Replace("257", "«257»"), "", TooMany(257, "first", 'X', 256, ""));

        // Each variable takes a multiple of 16 bytes. Those that the entry point does not use do not count.
        static string TooLarge(int bytes, string constants = "") => $"The variables of 'main' in the address space 'workgroup' need {bytes} bytes, and maxComputeWorkgroupStorageSize is 64.{constants}";
        foreach ((string body, string constants, int bytes, string named) in new[]
                 {
                     ("_ = &a;", "", 16, ""), ("_ = &a; _ = &b; _ = &c; _ = &d;", "", 64, ""), ("_ = &e;", "n=16", 64, ""), ("_ = &e;", "n=17", 80, " Here, 'n' is 17."), ("_ = &e; _ = &a;", "n=12", 64, ""), ("_ = &e; _ = &a;", "n=13", 80, " Here, 'n' is 13."), ("f();", "n=17", 80, " Here, 'n' is 17."), ("_ = &g;", "", 80, ""), ("_ = &h;", "n=16", 64, ""), ("_ = &h; _ = &h; _ = &a;", "n=16", 80, " Here, 'n' is 16."), ("_ = own[0]; _ = &d;", "", 16, ""),
                 })
        {
            string module = $"override n = 1; var<workgroup> a : bool; var<workgroup> b : atomic<u32>; var<workgroup> c : vec3f; var<workgroup> d : array<u32, 3>; var<workgroup> e : array<u32, n>; var<workgroup> g : array<vec3f, 5>; var<workgroup> h : buffer<4 * n>; var<private> own : array<u32, 100>; fn f() {{ _ = &e; }} @compute @workgroup_size(1) fn «main»() {{ {body} }}";
            if (bytes <= 64)
                CheckProgram(new MarkedSource(module).Text, constants, limits);
            else
                CheckProgram(module, constants, limits, TooLarge(bytes, named));
        }

        // A subgroup fits into a workgroup without a rest.
        foreach ((uint width, uint size, string message) in new[]
                 {
                     (8u, 8u, ""), (8u, 2u, ""), (6u, 2u, ""), (2u, 2u, ""), (8u, 1u, "There are no subgroups with 1 invocations. subgroupMinSize is 2, and subgroupMaxSize is 8."), (8u, 16u, "There are no subgroups with 16 invocations. subgroupMinSize is 2, and subgroupMaxSize is 8."),
                     (6u, 4u, "A workgroup has 6 invocations in the first dimension. That has to be a multiple of those in a subgroup, and there are 4 of them."), (4u, 8u, "A workgroup has 4 invocations in the first dimension. That has to be a multiple of those in a subgroup, and there are 8 of them."),
                 })
        {
            string known = $"enable subgroup_size_control; @compute @workgroup_size({width}, 8) @subgroup_size(«{size}») fn main() {{ }}", open = "enable subgroup_size_control; override w = 1; override s = 1; @compute @workgroup_size(w, 8) @subgroup_size(«s») fn main() { }";
            if (message == "")
            {
                ShaderProgram first = Build(new MarkedSource(known).Text, "", limits), second = Build(new MarkedSource(open).Text, $"w={width} s={size}", limits);
                Check.Equal((true, size, true, size), (first.IsValid, first.SubgroupSize, second.IsValid, second.SubgroupSize), $"A subgroup with {size} of {width} invocations, by itself and with a pipeline that sets this");
                continue;
            }

            CheckProgram(known, "", limits, message);
            CheckProgram(open, $"w={width} s={size}", limits, $"{message} Here, 's' is {size}.");
        }
    }

    private static void MessagesNameConstants()
    {
        const string header = "override a = 1; override b = 2; override c = 3; override d = 4; override unused = 5; alias t = array<u32, a + b>; var<workgroup> w : t; var<workgroup> v : array<u32, d>; var<workgroup> bytes : buffer<4 * a>;";
        foreach ((string body, string named) in new[]
                 {
                     // All those that are in the place of the problem, each of them once, and no more than three.
                     ("_ = 1 / (a - 1);", "'a' is 1"), ("_ = 1 / (a + a - b);", "'a' is 1 and 'b' is 2"), ("_ = 1 / (b - a - a);", "'b' is 2 and 'a' is 1"), ("_ = 1 / (a + b - c);", "'a' is 1, 'b' is 2 and 'c' is 3"), ("_ = 1 / (d - c + a - b);", "'d' is 4, 'c' is 3, 'a' is 1, and so on"), ("_ = d / (1 - a) + c;", "'a' is 1"), ("_ = 1 / dot(vec2(a, 0), vec2(0, b));", "'a' is 1 and 'b' is 2"),

                     // Types have their sizes from constants, and pointers have types.
                     ("_ = w[3];", "'a' is 1 and 'b' is 2"), ("_ = w[c];", "'a' is 1, 'b' is 2 and 'c' is 3"), ("let p = &w; _ = p[3];", "'a' is 1 and 'b' is 2"), ("_ = v[d];", "'d' is 4"), ("_ = bufferView<vec2u>(&bytes, 0);", "'a' is 1"), ("_ = bufferView<u32>(&bytes, 4 * (b - 1));", "'a' is 1 and 'b' is 2"), ("f(&w);", "'a' is 1 and 'b' is 2"), ("g(&bytes);", "'a' is 1 and 'c' is 3"),

                     // A value does not show any more what it is made of.
                     ("let x = a; _ = array(1, 2)[b * 0 + 2] + x;", "'b' is 2"), ("let x = a; _ = clamp(x, b, a);", "'b' is 2 and 'a' is 1"),
                 })
        {
            string functions = body switch { ['f', ..] => "fn f(p : ptr<workgroup, t>) { p[3] = 1; }", ['g', ..] => "fn g(p : ptr<workgroup, buffer>) { _ = bufferView<u32>(p, 4 * c); }", _ => "" };
            IReadOnlyList<Problem> problems = Build($"{header} {functions} @compute @workgroup_size(1) fn main() {{ {body} }}").Problems;
            Check.Equal($"1 Here, {named}.", $"{problems.Count} {problems[0].Message[problems[0].Message.IndexOf("Here, ", StringComparison.Ordinal)..]}", $"How many problems there are, and what the first one says of the constants in {body}");
        }

        // A value is written like in a module.
        foreach ((string type, string value, string condition) in new[] { ("bool", "true", "u32(o) - 1"), ("f32", "1.5", "u32(o) - 1"), ("i32", "-1", "o + 1"), ("u32", "4294967295", "o + 1") })
            CheckProgram($"override o : {type} = {value}; @fragment fn main() {{ _ = 1 / («{condition}»); }}", "", $"A whole number cannot be divided by 0. Here, 'o' is {value}.");
    }

    private static void PipelinesDoNotMeet()
    {
        // What one pipeline sets does not stay for the next one, and no thread sees the values of another one.
        ShaderModule module = ShaderModule.Read("override x = 1u; override y = x + 1; var<workgroup> w : array<u32, x>; @compute @workgroup_size(x, y) fn main() { _ = w[50]; _ = 100 / (x - 60); }", []);
        Parallel.For(0, 200, i =>
        {
            uint x = (uint)(i % 100) + 1;
            ShaderProgram program = module.EntryPoints[0].Build(new Dictionary<string, double> { ["x"] = x }, new ShaderLimits { MaxComputeInvocationsPerWorkgroup = uint.MaxValue });
            string expected = x switch { <= 50 => $"'array<u32, {x}>' has no part 50. The last one is {x - 1}. Here, 'x' is {x}.", 60 => "A whole number cannot be divided by 0. Here, 'x' is 60.", _ => "" };
            Check.Equal(expected, string.Join(" ", program.Problems.Select(problem => problem.Message)), $"What is wrong if x is {x}");
            if (expected == "")
                Check.Equal((x, x + 1, 1u), program.WorkgroupSize, $"The workgroup if x is {x}");
        });
        Check.Equal(0, module.Problems.Count, "What is wrong with the module after that");
    }

    private static void ConstantsAreLikeThoseOfTheModule()
    {
        var limits = new ShaderLimits();
        int right = 0, wrong = 0;
        for (int seed = 0; seed < 2000; seed++)
        {
            var model = new ConstantModel(new Random(seed));
            ShaderModule open = ShaderModule.Read(model.Open, []), closed = ShaderModule.Read(model.Closed, []);

            // Some are wrong without any constant. This is not about them.
            if (!open.IsValid)
                continue;
            IReadOnlyList<Problem> found = open.EntryPoints[0].Build(model.Constants, limits).Problems, expected = closed.IsValid ? closed.EntryPoints[0].Build(new Dictionary<string, double>(), limits).Problems : closed.Problems;
            Check.Equal(string.Join("\n", expected), string.Join("\n", found.Select(problem => problem with { Message = problem.Message.Split(" Here, ")[0] })), $"What is wrong with {string.Join(" ", model.Constants)} in {model.Open}");
            _ = expected.Count == 0 ? right++ : wrong++;
        }

        Check.True(right > 200 && wrong > 200, $"There are many modules of both kinds: {right} right and {wrong} wrong ones.");
    }

    private static void LargeModulesCanHaveConstants()
    {
        // As deep as a module can be, in several ways. A thread with a small stack is enough.
        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
        string[] deepest =
        [
            $"{Repeat("if o == 1 { ", 127)}_ = o{Repeat(" + o", 511)};{Repeat("} ", 127)}", $"_ = {Repeat("-(", 63)}1 / o{Repeat(")", 63)};", $"_ = {Repeat("vec2(", 126)}o{Repeat(", o).x", 126)};", $"_ = {Repeat("(o == 1 && ", 126)}o == 1{Repeat(")", 126)};",
        ];
        foreach (string body in deepest)
        {
            ShaderEntryPoint entry = ShaderModule.Read($"override o = 1; @fragment fn main() {{ {body} }}", []).EntryPoints[0];
            string found = "nothing";
            var thread = new Thread(() => found = string.Join(" ", entry.Build(new Dictionary<string, double>(), new ShaderLimits()).Problems), maxStackSize: 512 << 10);
            thread.Start();
            thread.Join();
            Check.Equal("", found, $"What is wrong with \"{body[..40]}…\"");
        }

        const int length = 5_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = Stopwatch.StartNew();
        (string Source, int Problems)[] sources =
        [
            ($"override o0 = 1; {Write(length, i => $"override o{i + 1} = o{i} + o{i} - o{i};")} @fragment fn main() {{ _ = o{length}; }}", 0),
            ($"override o = 1; var<private> x = 1; {Write(length, i => $"fn g{i}() {{ x += x / o; }}")} @fragment fn main() {{ {Write(length, i => $"g{i}();")} }}", 0),
            ($"override o = 0; var<private> x = 1; {Write(length, i => $"fn g{i}() {{ x += x / o; }}")} @fragment fn main() {{ {Write(length, i => $"g{i}();")} }}", ProblemList.Most),
            ($"{Write(length, i => $"override o{i} : f32;")} @fragment fn main() {{ {Write(length, i => $"_ = o{i};")} }}", ProblemList.Most),
            ($"override o = 1; {Write(length, i => $"var<workgroup> w{i} : array<u32, o>;")} @compute @workgroup_size(1) fn main() {{ {Write(length, i => $"_ = &w{i};")} }}", 1),
        ];
        foreach ((string source, int problems) in sources)
            Check.Equal(problems, Build(source).Problems.Count, $"How many problems there are with \"{source[..60]}…\"");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
    }
}
