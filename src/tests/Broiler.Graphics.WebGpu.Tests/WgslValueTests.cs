using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;
using static System.FormattableString;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The values that are known when a module is created, and the mistakes that only a value shows.</summary>
internal static class WgslValueTests
{
    // Every function that can be calculated when a module is created, somewhere in its range and at the edges of it. Numbers without a letter have 64 bits here, those
    // with an f have 32, and those with an h have 16.
    private static readonly string[] Functions =
    [
        // Whole numbers and their bits.
        "abs(-5) = 5", "abs(-9223372036854775807 - 1) = -9223372036854775808", "abs(i32(-2147483648)) = -2147483648", "abs(4294967295u) = 4294967295", "abs(-2.5) = 2.5", "abs(-65504h) = 65504",
        "clamp(5, 1, 3) = 3", "clamp(-5i, -1i, 3i) = -1", "clamp(2u, 1u, 3u) = 2", "clamp(0.5, 1, 1) = 1", "countLeadingZeros(0) = 32", "countLeadingZeros(1) = 31", "countLeadingZeros(-1) = 0", "countLeadingZeros(65536u) = 15",
        "countOneBits(0) = 0", "countOneBits(-1) = 32", "countOneBits(0x80000001u) = 2", "countTrailingZeros(0) = 32", "countTrailingZeros(8) = 3", "countTrailingZeros(i32(-2147483648)) = 31",
        "extractBits(0x12345678, 8, 8) = 86", "extractBits(-256, 4, 8) = -16", "extractBits(4294967295u, 0, 32) = 4294967295", "extractBits(5, 32, 0) = 0", "extractBits(0x80000000u, 31, 1) = 1", "extractBits(i32(-2147483648), 31, 1) = -1",
        "insertBits(0, 255, 4, 8) = 4080", "insertBits(0, -1, 4, 4) = 240", "insertBits(-1, 5, 0, 32) = 5", "insertBits(7u, 0, 32, 0) = 7", "insertBits(4294967295u, 0, 31, 1) = 2147483647", "insertBits(0i, -1, 28, 4) = -268435456",
        "firstLeadingBit(0) = -1", "firstLeadingBit(-1) = -1", "firstLeadingBit(-2) = 0", "firstLeadingBit(1) = 0", "firstLeadingBit(i32(-2147483648)) = 30", "firstLeadingBit(0u) = 4294967295", "firstLeadingBit(2147483648u) = 31",
        "firstTrailingBit(0) = -1", "firstTrailingBit(0u) = 4294967295", "firstTrailingBit(-8) = 3", "reverseBits(1) = -2147483648", "reverseBits(1u) = 2147483648", "reverseBits(0x0f0f0f0fu) = 4042322160",
        "max(-1, 2) = 2", "max(1u, 4294967295u) = 4294967295", "max(-1.5f, -2f) = -1.5", "max(2.5, 2) = 2.5", "min(-1, 2) = -1", "min(1u, 4294967295u) = 1", "min(-1.5f, -2f) = -2", "min(2.5, 2) = 2",
        "sign(-9223372036854775807) = -1", "sign(0i) = 0", "sign(1e-300) = 1", "sign(-5h) = -1", "select(1, 2, true) = 2", "select(1, 2, false) = 1", "select(vec2(1, 2), vec2(3, 4), vec2(false, true)) = (1, 4)", "select(vec2(1, 2), vec2(3, 4), true) = (3, 4)",
        "all(vec2(true)) = true", "all(vec3(true, false, true)) = false", "all(false) = false", "any(vec3(false, false, true)) = true", "any(vec2(false)) = false", "any(true) = true",

        // Numbers with a point.
        "acos(1) = 0", "acos(-1) = 3.141592653589793", "acos(0.5f) = 1.0471976", "acosh(1) = 0", "acosh(2) = 1.3169578969248166", "acosh(1e300) = 691.468675078774", "asin(-1) = -1.5707963267948966", "asin(1f) = 1.5707964", "asinh(-1e300) = -691.468675078774", "asinh(1f) = 0.8813736",
        "atan(1e300) = 1.5707963267948966", "atan(-1f) = -0.7853982", "atan2(1, -1) = 2.356194490192345", "atan2(-1f, 0f) = -1.5707964", "atan2(0, -1) = 3.141592653589793", "atanh(0.5) = 0.5493061443340549", "atanh(-0.99999994f) = -8.66434",
        "ceil(1.1) = 2", "ceil(-1.9f) = -1", "floor(-0.5) = -1", "floor(2.9f) = 2", "round(0.5) = 0", "round(1.5) = 2", "round(2.5f) = 2", "round(-3.5h) = -4", "trunc(-1.9) = -1", "trunc(1e300) = 1e+300", "fract(1.25) = 0.25", "fract(-1.25) = 0.75", "fract(-1e-20) = 1",
        "cos(0) = 1", "cos(3) = -0.9899924966004454", "cos(1f) = 0.5403023", "sin(1) = 0.8414709848078965", "sin(-0.5f) = -0.47942555", "tan(1) = 1.5574077246549023", "tan(-1f) = -1.5574077", "cosh(1) = 1.5430806348152437", "cosh(-89f) = 2.2448064e+38",
        "sinh(-1) = -1.1752011936438014", "sinh(89f) = 2.2448064e+38", "tanh(0.5) = 0.46211715726000973", "tanh(-100) = -1", "degrees(-3.141592653589793) = -180", "degrees(1f) = 57.29578", "radians(180) = 3.141592653589793", "radians(-90f) = -1.5707964",
        "exp(1) = 2.718281828459045", "exp(709) = 8.218407461554972e+307", "exp(-800) = 0", "exp(88f) = 1.6516363e+38", "exp(11h) = 59872", "exp2(-1) = 0.5", "exp2(1023) = 8.98846567431158e+307", "exp2(127f) = 1.7014118e+38", "exp2(15h) = 32768",
        "log(1) = 0", "log(5e-324) = -744.4400719213812", "log(1.7976931348623157e308) = 709.782712893384", "log(10f) = 2.3025851", "log2(8) = 3", "log2(5e-324) = -1074", "log2(1.1754944e-38f) = -126", "sqrt(2) = 1.4142135623730951", "sqrt(0f) = 0", "sqrt(65504h) = 255.875",
        "inverseSqrt(4) = 0.5", "inverseSqrt(0.25f) = 2", "pow(2, 0.5) = 1.4142135623730951", "pow(2, 1023) = 8.98846567431158e+307", "pow(0, 2) = 0", "pow(1e-200, 2) = 0", "pow(1.5f, 2f) = 2.25", "pow(2, -1074) = 5e-324",
        "fma(2, 3, 4) = 10", "fma(1.5f, -2f, 0.25f) = -2.75", "mix(1, 3, 0.25) = 1.5", "mix(1f, 3f, 2f) = 5", "mix(vec2(0, 10), vec2(10, 0), 0.25) = (2.5, 7.5)", "mix(vec2(1f), vec2(3f), vec2(0f, 2f)) = (1, 5)",
        "saturate(-1) = 0", "saturate(0.25) = 0.25", "saturate(1e300) = 1", "smoothstep(0, 4, 1) = 0.15625", "smoothstep(4, 0, 1) = 0.84375", "smoothstep(0, 1, 5) = 1", "smoothstep(0f, 1f, -5f) = 0", "step(1, 1) = 1", "step(1, 0.5) = 0", "step(vec2(0f, 2f), vec2(1f)) = (1, 0)",
        "frexp(6).fract = 0.75", "frexp(6).exp = 3", "frexp(0).fract = 0", "frexp(0).exp = 0", "frexp(-0.1f).fract = -0.8", "frexp(-0.1f).exp = -3", "frexp(1.7976931348623157e308).exp = 1024", "frexp(vec2(1h, 0.25h)).exp = (1, -1)",
        "modf(-1.25).fract = -0.25", "modf(-1.25).whole = -1", "modf(1e300).fract = 0", "modf(vec2(1.5f, -2.25f)).fract = (0.5, -0.25)",
        "ldexp(0.75, 3) = 6", "ldexp(0.5, 1024) = 8.98846567431158e+307", "ldexp(0.5f, 128) = 1.7014118e+38", "ldexp(0.5h, 16) = 32768", "ldexp(1, -4294967295) = 0", "ldexp(1.5, 2i) = 6", "ldexp(vec2(1f, 2f), vec2(1, -1)) = (2, 1)",
        "quantizeToF16(0.1) = 0.099975586", "quantizeToF16(65504) = 65504", "quantizeToF16(1e-8) = 0", "quantizeToF16(1.0001) = 1",

        // Vectors and matrices.
        "cross(vec3(1, 2, 3), vec3(4, 5, 6)) = (-3, 6, -3)", "distance(vec2(0, 3), vec2(4, 0)) = 5", "distance(-1.5f, 2f) = 3.5", "length(vec2(3, -4)) = 5", "length(-1e300) = 1e+300", "length(vec4(1h)) = 2", "normalize(vec2(3, -4)) = (0.6, -0.8)", "normalize(vec3(0f, 5f, 0f)) = (0, 1, 0)",
        "dot(vec3(1, 2, 3), vec3(4, 5, 6)) = 32", "dot(vec2(65536i), vec2(65537i)) = 131072", "dot(vec2(4294967295u, 1), vec2(2, 1)) = 4294967295", "dot(vec4(0.5f), vec4(1f, 2f, 3f, 4f)) = 5", "dot(vec2(-9223372036854775807, 1), vec2(1, -1)) = -9223372036854775808",
        "faceForward(vec2(1, 2), vec2(1, 0), vec2(-1, 0)) = (1, 2)", "faceForward(vec2(1, 2), vec2(1, 0), vec2(1, 0)) = (-1, -2)", "faceForward(vec2(1, 2), vec2(1, 0), vec2(0, 1)) = (-1, -2)",
        "reflect(vec2(1, -1), vec2(0, 1)) = (1, 1)", "reflect(vec3(1f, 2f, 3f), vec3(1f, 0f, 2f)) = (-13, 2, -25)", "refract(vec2(0.5, -1), vec2(0, 1), 0.5) = (0.25, -1)", "refract(vec2(1, 0), vec2(0, 1), 2) = (0, 0)",
        "determinant(mat2x2(1, 2, 3, 4)) = -2", "determinant(mat3x3(2, 0, 1, 1, 3, 2, 1, 1, 4)) = 18", "determinant(mat4x4(0f, 2f, 0f, 0f, 3f, 7f, 1f, 9f, 5f, 8f, 4f, 0f, 6f, 1f, 2f, 5f)) = 182", "transpose(mat2x3(1, 2, 3, 4, 5, 6)) = ((1, 4), (2, 5), (3, 6))",

        // Several numbers in the same 32 bits.
        "dot4I8Packed(0x80808080, 0x80808080) = 65536", "dot4I8Packed(0x7f7f7f7f, 0x80808080) = -65024", "dot4U8Packed(0xffffffff, 0xffffffff) = 260100", "dot4U8Packed(0x01020304, 0x05060708) = 70",
        "pack2x16float(vec2(1, -2)) = 3221240832", "pack2x16float(vec2(65504, 0)) = 31743", "pack2x16snorm(vec2(1, -1)) = 2147581951", "pack2x16snorm(vec2(2, 0.5)) = 1073774591", "pack2x16unorm(vec2(1, -1)) = 65535", "pack2x16unorm(vec2(0.5, 1)) = 4294934528",
        "pack4x8snorm(vec4(1, -1, 0, 0.5)) = 1073774975", "pack4x8unorm(vec4(1, 0, 0.5, 2)) = 4286578943", "pack4xI8(vec4(-1, 127, 128, 1)) = 25198591", "pack4xI8Clamp(vec4(-1, 127, 128, -129)) = 2155839487", "pack4xU8(vec4(1, 255, 256, 257)) = 16842497", "pack4xU8Clamp(vec4(1, 255, 256, 257)) = 4294967041",
        "unpack2x16float(0xc0003c00) = (1, -2)", "unpack2x16snorm(0x80007fff) = (1, -1)", "unpack2x16unorm(0xffff8000) = (0.5000076, 1)", "unpack4x8snorm(0x8081407f) = (1, 0.503937, -1, -1)", "unpack4x8unorm(0xff0080ff) = (1, 0.5019608, 0, 1)", "unpack4xI8(0x80ff7f01) = (1, 127, -1, -128)", "unpack4xU8(0x80ff7f01) = (1, 127, 255, 128)",
        "bitcast<f32>(0x3f800000) = 1", "bitcast<i32>(4294967295u) = -1", "bitcast<u32>(-1i) = 4294967295", "bitcast<u32>(4294967295) = 4294967295", "bitcast<u32>(1.5f) = 1069547520", "bitcast<vec2i>(vec2(1f, -1f)) = (1065353216, -1082130432)", "bitcast<vec2u>(vec2(0, 4294967295)) = (0, 4294967295)", "bitcast<i32>(-7i) = -7",
        "bitcast<vec2h>(0xc0003c00u) = (1, -2)", "bitcast<u32>(vec2(1h, -2h)) = 3221240832", "bitcast<vec2u>(vec4(1h, -2h, 0h, 0.5h)) = (3221240832, 939524096)", "bitcast<vec4h>(vec2(1i, -1073741824i)) = (5.9604645e-08, 0, 0, -2)",
    ];

    // Just beyond the edges. The specification says that there is no result, or it would be larger than the largest number.
    private static readonly string[] FunctionsWithoutResult =
    [
        "acos(1.0000000000000002)", "acos(-1.0000001f)", "acosh(0.9999999999999999)", "acosh(0.99999994f)", "asin(2h)", "asin(-2)", "atanh(1)", "atanh(-1f)", "cosh(711)", "cosh(90f)", "sinh(711)", "sinh(-90f)", "degrees(1e+308)", "degrees(6e+36f)", "exp(710)", "exp(89f)", "exp(12h)",
        "exp2(1024)", "exp2(128f)", "exp2(16h)", "fma(1e+200, 1e+200, 0)", "inverseSqrt(0)", "inverseSqrt(-1f)", "ldexp(1, 1024)", "ldexp(1f, 128)", "ldexp(-1h, 16)", "log(0)", "log(-1f)", "log2(0f)", "log2(-1)", "mix(0, 1e+200, 1e+200)", "pow(-2, 2)", "pow(0, 0)", "pow(0f, -1f)", "pow(2f, 128f)", "sqrt(-1)", "sqrt(-1e-45f)",
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the signs calculate as a processor does it, with the numbers at the edges of each type", SignsCalculate));
        tests.Add(("a number can be shifted as long as nothing gets lost on the left", NumbersAreShifted));
        tests.Add(("each function has the results that the specification asks for, up to the edges of its range", FunctionsCalculate));
        tests.Add(("beyond these edges there is no result, and the message shows the calculation", FunctionsHaveEdges));
        tests.Add(("a function looks at each step of its formula, and not only at the result", StepsHaveToFit));
        tests.Add(("a number becomes one of another type, or the nearest one", NumbersChangeTheirType));
        tests.Add(("vectors and matrices are calculated component by component, and matrices also with each other", ComponentsAreCalculated));
        tests.Add(("values are made of parts, and parts are taken out of them", ValuesHaveParts));
        tests.Add(("a number has to fit into the type that it gets in its place", NumbersHaveToFit));
        tests.Add(("some values are wrong even if nobody knows the others yet", SomeValuesAreAlwaysWrong));
        tests.Add(("arguments have limits", ArgumentsHaveLimits));
        tests.Add(("what does not matter for the result is not calculated, except for types", SomeValuesDoNotMatter));
        tests.Add(("an assertion has to be true", AssertionsAreTrue));
        tests.Add(("one wrong value makes one problem", OneMistakeMakesOneProblem));
        tests.Add(("constants can share their parts, be larger than any memory, and have deep expressions", ConstantsCanBeLarge));
        tests.Add(("the time for values grows with the length of a module, and not faster", TimeGrowsWithLength));
    }

    /// <summary>Calculates expressions, and checks that nothing is wrong with them.</summary>
    private static Constant[] Calculate(IReadOnlyCollection<string> expressions, string header = "")
    {
        string source = $"enable f16; {header} {string.Concat(expressions.Select((expression, i) => $"const value{i} = {expression};\n"))}";
        (Module module, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes(source);
        Check.Equal("", string.Join(" ", problems.Select(problem => $"{source.AsSpan(problem.Start, problem.Length)}: {problem.Message}")), "What is wrong with the values");
        return [.. module.Declarations.OfType<VariableDeclaration>().TakeLast(expressions.Count).Select(declaration =>
        {
            Constant value = declaration.Initializer!.Value!;
            Check.Equal(declaration.ResolvedType, value.Type, $"The type of the value of {declaration.Name.Text}");
            return value;
        })];
    }

    /// <summary>Checks lines such as <c>1 + 2 = 3</c>.</summary>
    private static void CheckValues(IReadOnlyCollection<string> lines, string header = "")
    {
        (string Expression, string Value)[] pairs = [.. lines.Select(line => (line[..line.LastIndexOf(" = ")], line[(line.LastIndexOf(" = ") + 3)..]))];
        Constant[] values = Calculate([.. pairs.Select(pair => pair.Expression)], header);
        foreach (((string expression, string expected), Constant value) in pairs.Zip(values))
        {
            // Each system has its own sine, and the last of 64 bits can differ.
            if (value is ScalarConstant { Kind: Scalars.AbstractFloat, Number: var number })
                Check.True(Math.Abs(number - double.Parse(expected, CultureInfo.InvariantCulture)) <= Math.Abs(number) * 1e-15, $"The value of {expression} is {expected}: {Show(value)}");
            else
                Check.Equal(expected, Show(value), $"The value of {expression}");
        }
    }

    private static string Show(Constant value) =>
        value is ScalarConstant ? $"{value}" : $"({string.Join(", ", Enumerable.Range(0, (int)value.Type.PartCount!.Value).Select(i => Show(value.GetPart(i))))})";

    /// <summary>Checks that an expression has no result, and that the message shows the calculation, but without the letters for the types of numbers.</summary>
    private static void CheckWithoutResult(string expression, string type) =>
        WgslTypeTests.CheckProblems($"enable f16; const a = «{expression}»;", $"{Regex.Replace(expression, @"(?<=\d)[fhiu]\b", "")} has no result that '{type}' can hold.");

    private static void SignsCalculate()
    {
        long[] wholes = [0, 1, -1, 2, -3, 7, 46341, int.MaxValue, int.MinValue, uint.MaxValue, 4294967296, 3037000500, long.MaxValue, long.MinValue];
        double[] numbers = [0, 1, -1, 0.5, 2.5, -3, 0.1, 1e-5, 1e30, -3.4e38, 1e300, double.MaxValue, double.MinValue, 2.2250738585072014e-308, 5e-324];
        var expected = new List<(string Expression, string? Value)>();

        // C# has the same rules for its numbers: whole ones go around at the end if nobody checks them, and the others are rounded to the nearest one.
        Add("i", wholes.Where(number => number is >= int.MinValue and <= int.MaxValue).Select(number => (int)number), number => number == int.MinValue ? "(-2147483647i - 1i)" : Invariant($"{number}i"),
            (a, b) => a + b, (a, b) => a - b, (a, b) => a * b, (a, b) => b == 0 || (a == int.MinValue && b == -1) ? null : a / b, (a, b) => b == 0 || (a == int.MinValue && b == -1) ? null : a % b);
        Add("u", wholes.Where(number => number is >= 0 and <= uint.MaxValue).Select(number => (uint)number), number => Invariant($"{number}u"),
            (a, b) => a + b, (a, b) => a - b, (a, b) => a * b, (a, b) => b == 0 ? null : a / b, (a, b) => b == 0 ? null : a % b);
        Add("", wholes, number => number == long.MinValue ? "(-9223372036854775807 - 1)" : Invariant($"{number}"),
            (a, b) => TryCheck(() => checked(a + b)), (a, b) => TryCheck(() => checked(a - b)), (a, b) => TryCheck(() => checked(a * b)), (a, b) => TryCheck(() => a / b), (a, b) => b == 0 || (a == long.MinValue && b == -1) ? null : a % b);
        Add("f", numbers.Where(number => Math.Abs(number) < 3.5e38).Select(number => (float)number), number => Invariant($"{number:E9}f"),
            (a, b) => Keep(a + b), (a, b) => Keep(a - b), (a, b) => Keep(a * b), (a, b) => Keep(a / b), (a, b) => Keep(a % b));
        Add("h", numbers.Append(65504).Where(number => Math.Abs(number) <= 65504).Select(number => (Half)number), number => Invariant($"{(float)number:E9}h"),
            (a, b) => Keep(a + b), (a, b) => Keep(a - b), (a, b) => Keep(a * b), (a, b) => Keep(a / b), (a, b) => Keep(a % b));
        Add("", numbers, number => Invariant($"{number:E17}"),
            (a, b) => Keep(a + b), (a, b) => Keep(a - b), (a, b) => Keep(a * b), (a, b) => Keep(a / b), (a, b) => Keep(a % b));
        foreach ((bool a, bool b) in new[] { (false, false), (false, true), (true, false), (true, true) })
        {
            expected.Add(($"!{a}".ToLowerInvariant(), $"{!a}"));
            foreach ((string sign, bool value) in new[] { ("&", a && b), ("|", a || b), ("&&", a && b), ("||", a || b), ("==", a == b), ("!=", a != b) })
                expected.Add(($"{a} {sign} {b}".ToLowerInvariant(), $"{value}"));
        }

        Constant[] values = Calculate([.. expected.Where(line => line.Value is not null).Select(line => line.Expression)]);
        foreach (((string expression, string? value), Constant found) in expected.Where(line => line.Value is not null).Zip(values))
            Check.Equal(value!.ToLowerInvariant(), $"{found}", $"The value of {expression}");

        // Without a result, there is a message. That for a division of whole numbers by zero is another one.
        string[] wrong = [.. expected.Where(line => line.Value is null).Select(line => line.Expression)];
        Check.True(wrong.Length > 200, "There are many calculations without a result.");
        foreach (string expression in wrong)
        {
            (_, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes($"enable f16; const a = {expression};");
            Check.True(problems.Count == 1 && Regex.IsMatch(problems[0].Message, "^A whole number cannot be divided by 0|has no result that '(AbstractInt|AbstractFloat|i32|f32|f16)' can hold"), $"There is a problem with {expression}: {string.Join(" ", problems)}");
        }

        foreach ((string expression, string type) in new[]
        {
            ("9223372036854775807 + 1", "AbstractInt"), ("-9223372036854775807 - 2", "AbstractInt"), ("4294967296 * 2147483648", "AbstractInt"), ("1e+308 * 10", "AbstractFloat"), ("2.5 / 0", "AbstractFloat"), ("3e+38f + 3e+38f", "f32"), ("65504h * 2h", "f16"), ("1f % 0f", "f32"),
        })
            CheckWithoutResult(expression, type);

        // Each pair of numbers with each sign. Where one of the functions gives null, there is no result.
        void Add<T>(string letter, IEnumerable<T> all, Func<T, string> write, Func<T, T, T?> sum, Func<T, T, T?> difference, Func<T, T, T?> product, Func<T, T, T?> quotient, Func<T, T, T?> remainder)
            where T : struct, INumber<T>
        {
            T[] operands = [.. all.Distinct()];
            foreach (T a in operands)
            {
                foreach (T b in operands)
                {
                    foreach ((string sign, T? value) in new[] { ("+", sum(a, b)), ("-", difference(a, b)), ("*", product(a, b)), ("/", quotient(a, b)), ("%", remainder(a, b)) })
                        expected.Add(($"{write(a)} {sign} {write(b)}", value is { } result ? Write(result) : null));
                    foreach ((string sign, bool value) in new[] { ("==", a == b), ("!=", a != b), ("<", a < b), ("<=", a <= b), (">", a > b), (">=", a >= b) })
                        expected.Add(($"{write(a)} {sign} {write(b)}", $"{value}"));
                    if (a is int or uint or long)
                    {
                        (BigInteger x, BigInteger y) = (BigInteger.CreateTruncating(a), BigInteger.CreateTruncating(b));
                        foreach ((string sign, BigInteger value) in new[] { ("&", x & y), ("|", x | y), ("^", x ^ y) })
                            expected.Add(($"{write(a)} {sign} {write(b)}", Write(value)));
                    }
                }

                // The smallest whole number has no negative, and stays as it is.
                if (letter != "u")
                    expected.Add(($"-({write(a)})", Write(-a)));
            }
        }

        static string Write<T>(T value) => Invariant($"{(value is Half half ? (float)half : value)}");

        static long? TryCheck(Func<long> calculate)
        {
            try
            {
                return calculate();
            }
            catch (ArithmeticException)
            {
                return null;
            }
        }

        static T? Keep<T>(T value)
            where T : struct, IFloatingPointIeee754<T> => T.IsFinite(value) ? value : null;
    }

    private static void NumbersAreShifted()
    {
        // A number without a type of its own has 64 bits, and there is no limit to the distance. Of the others, no bit that matters may get lost.
        foreach ((string letter, int bits, BigInteger least, BigInteger most) in new (string, int, BigInteger, BigInteger)[] { ("i", 32, int.MinValue, int.MaxValue), ("u", 32, 0, uint.MaxValue), ("", 64, long.MinValue, long.MaxValue) })
        {
            BigInteger[] numbers = [.. new BigInteger[] { 0, 1, 3, -1, -5, least + 1, least, most, most / 2, most / 2 + 1 }.Where(number => number >= least).Distinct()];
            var lines = new List<string>();
            foreach (BigInteger number in numbers)
            {
                string left = number == least && number < 0 ? $"({number + 1}{letter} - 1{letter})" : $"({number}{letter})";
                foreach (int distance in new[] { 0, 1, 2, 30, 31, 32, 33, 62, 63, 64, 100 })
                {
                    BigInteger shifted = number << distance;
                    if (letter != "" && distance >= bits)
                        WgslTypeTests.CheckProblems($"const a = {left} << «{distance}»; const b = {left} >> «{distance}»;", $"A number with 32 bits cannot be shifted by {distance}.", $"A number with 32 bits cannot be shifted by {distance}.");
                    else
                        lines.Add($"{left} >> {distance} = {number >> distance}");
                    if (shifted >= least && shifted <= most && (letter == "" || distance < bits))
                        lines.Add($"{left} << {distance} = {shifted}");
                    else if (letter == "" || distance < bits)
                        WgslTypeTests.CheckProblems($"const a = «{left} << {distance}»;", $"{number} << {distance} has no result that '{(letter == "i" ? "i32" : letter == "u" ? "u32" : "AbstractInt")}' can hold.");
                }

                lines.Add($"~{left} = {(letter == "u" ? most - number : -number - 1)}");
            }

            CheckValues(lines);
        }

        CheckValues(["vec3(1, 2, 3) << vec3(3, 2, 1) = (8, 8, 6)", "vec2(-8i) >> vec2(1, 31) = (-4, -1)", "1 >> 4294967295 = 0", "-1 >> 4294967295 = -1", "0 << 4294967295 = 0"]);
    }

    private static void FunctionsCalculate()
    {
        CheckValues(Functions);

        // No function is missing here.
        string[] used = [.. Functions.Select(line => Regex.Match(line, @"^\w+").Value)];
        string[] known = [.. typeof(BuiltInFunctions).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Where(method => method.ReturnType == typeof(Signature[]))
            .Select(method => ((Signature[])method.Invoke(null, null)!)[0]).Where(signature => (signature.Attributes & FunctionAttributes.Const) != 0).Select(signature => Regex.Match(signature.Text, @"^\w+").Value)
            .Where(name => Predeclared.Find(name) == PredeclaredKind.Function)];
        Check.Equal("", string.Join(" ", known.Except(used)), "The functions without a result in this test");
        Check.Equal(known.Length, used.Distinct().Count(), "How many functions there are");

        // A function that has one argument, or several of the same kind, looks at each component for itself.
        foreach (string line in Functions.Where(line => Regex.IsMatch(line, @"^\w+\(-?[\d.e]+[fhiu]?(, -?[\d.e]+[fhiu]?)*\) = -?[\d.]+$") && !Regex.IsMatch(line, "length|distance|[Pp]ack|ldexp")))
        {
            string vectors = Regex.Replace(line[..line.LastIndexOf(" = ")], @"(?<=[( ])-?[\d.e]+[fhiu]?(?=[,)])", number => $"vec2({number}, {number})");
            // Where the bits are in a number is the same for all components.
            if (line.StartsWith("extractBits") || line.StartsWith("insertBits"))
                vectors = Regex.Replace(vectors, @"vec2\((\d+), \d+\), vec2\((\d+), \d+\)\)$", "$1, $2)");
            Constant value = Calculate([vectors])[0], single = Calculate([line[..line.LastIndexOf(" = ")]])[0];
            Check.Equal($"({Show(single)}, {Show(single)})", Show(value), $"The value of {vectors}");
        }
    }

    private static void FunctionsHaveEdges()
    {
        foreach (string call in FunctionsWithoutResult)
            CheckWithoutResult(call, Regex.Match(call, @"\d([fh])\b").Groups[1].Value switch { "f" => "f32", "h" => "f16", _ => "AbstractFloat" });

        // For these, there are no single numbers that one could show.
        foreach ((string call, string type) in new[]
        {
            ("determinant(mat2x2(1e200, 0, 0, 1e200))", "AbstractFloat"), ("length(vec2(1e200, 0))", "AbstractFloat"), ("normalize(vec2(0))", "AbstractFloat"), ("normalize(vec2(1e200))", "AbstractFloat"), ("distance(vec2f(1e30), vec2f())", "f32"),
            ("dot(vec2(4294967296), vec2(2147483648))", "AbstractInt"), ("dot(vec2f(1e30), vec2f(1e30))", "f32"), ("cross(vec3f(1e30), vec3f(1e30, 1, 1))", "f32"), ("faceForward(vec2(1), vec2(1e200), vec2(1e200))", "AbstractFloat"),
            ("reflect(vec2(1e200), vec2(1e200))", "AbstractFloat"), ("refract(vec2f(1e30), vec2f(1e30), 1)", "f32"), ("bitcast<f32>(0x7f800000)", "f32"), ("bitcast<vec2f>(vec2(1, -1))", "f32"), ("bitcast<vec2h>(0x7c00u)", "f16"), ("unpack2x16float(0x7c00)", "f32"), ("unpack2x16float(0xfe000000)", "f32"),
        })
            WgslTypeTests.CheckProblems($"enable f16; const a = «{call}»;", $"'{call[..call.IndexOfAny(['(', '<'])]}' has no result that '{type}' can hold.");

        WgslTypeTests.CheckProblems("const a = «bitcast<u32>(-1)»; const b = pack2x16float(«vec2(1, 65505)»); const c = quantizeToF16(«-1e38»); const d = acos(vec3(0.5, 1, 0)); const e = «acos(vec3(0.5, 1.5, 2.5))»; fn f(a : vec2f) { _ = pack2x16float(a); _ = quantizeToF16(a); }",
            "bitcast(-1) has no result that 'u32' can hold.", "65505 does not fit into 'f16'.", "-1e+38 does not fit into 'f16'.", "acos(1.5) has no result that 'AbstractFloat' can hold.");
        WgslTypeTests.CheckProblems("const m = mat2x2(1e200, 0, 0, 1e200); const a = «1e200 * 1e200»; const b = «m * m»; const c = «sqrt(-1)»; const d = «length(vec2(1e200))»; const e = «mat2x2f(1e30, 0, 0, 1) * vec2f(1e30, 1)»;",
            "1e+200 * 1e+200 has no result that 'AbstractFloat' can hold.", "'*' has no result that 'AbstractFloat' can hold.", "sqrt(-1) has no result that 'AbstractFloat' can hold.", "'length' has no result that 'AbstractFloat' can hold.", "'*' has no result that 'f32' can hold.");
    }

    private static void StepsHaveToFit()
    {
        // The results of these would fit, but something on the way to them does not. In 64 bits, all of it would.
        WgslTypeTests.CheckProblems("const a = «mix(3e38f, -3e38f, -1f)»; const b = «length(vec2f(1e20))»; const c = «smoothstep(-3e38f, 3e38f, 0f)»; const d = «refract(vec2f(0), vec2f(0, 1), 1e20)»; const e = «distance(vec2f(3e38, 0), vec2f(-3e38, 0))»; const f = «dot(vec3f(1e20), vec3f(1e20, -1e20, 0))»;",
            "mix(3e+38, -3e+38, -1) has no result that 'f32' can hold.", "'length' has no result that 'f32' can hold.", "smoothstep(-3e+38, 3e+38, 0) has no result that 'f32' can hold.", "'refract' has no result that 'f32' can hold.", "'distance' has no result that 'f32' can hold.", "'dot' has no result that 'f32' can hold.");

        // Each step is rounded to its type. So numbers can disappear that are too small for the others.
        CheckValues(["fma(1f, 16777216f, 1f) = 16777216", "dot(vec3f(16777216, 1, -16777216), vec3f(1)) = 0", "dot(vec3(16777216, 1, -16777216), vec3(1)) = 1", "(16777216f + 1f) - 16777216f = 0", "(16777216.0 + 1) - 16777216 = 1", "fma(1h, 2048h, 1h) = 2048"]);
    }

    private static void NumbersChangeTheirType()
    {
        CheckValues(
        [
            // To whole numbers. Those with a point lose what is behind it, and if they are too large, they become the largest number that both types have.
            "i32(-5) = -5", "i32(4294967295u) = -1", "i32(2147483648u) = -2147483648", "i32(true) = 1", "i32(false) = 0", "i32(3.9) = 3", "i32(-3.9f) = -3", "i32(1e300) = 2147483647", "i32(-1e300) = -2147483648", "i32(1e20f) = 2147483520", "i32(-1e20f) = -2147483648", "i32(65504h) = 65504",
            "u32(5) = 5", "u32(4294967295) = 4294967295", "u32(-1i) = 4294967295", "u32(true) = 1", "u32(3.9f) = 3", "u32(-3.9) = 0", "u32(-65504h) = 0", "u32(1e300) = 4294967295", "u32(1e20f) = 4294967040", "u32(7u) = 7",
            // To numbers with a point.
            "f32(5000000000) = 5e+09", "f32(-9223372036854775807) = -9.223372e+18", "f32(16777217) = 16777216", "f32(4294967295u) = 4.2949673e+09", "f32(0.1) = 0.1", "f32(0.1h) = 0.099975586", "f32(true) = 1", "f32(1e-50) = 0",
            "f16(0.1) = 0.099975586", "f16(65504i) = 65504", "f16(2049u) = 2048", "f16(1e-5f) = 1.001358e-05", "f16(false) = 0", "f16(-65504.0) = -65504",
            "bool(0) = false", "bool(-1) = true", "bool(0.0) = false", "bool(-0.0f) = false", "bool(1e-300) = true", "bool(5u) = true", "bool(true) = true",
            // In vectors and matrices.
            "vec2u(vec2(1.5, -1.5)) = (1, 0)", "vec3<bool>(vec3(0, 1, 2)) = (false, true, true)", "vec2f(vec2(true, false)) = (1, 0)", "mat2x2h(mat2x2(0.1, 1, 2, 3)) = ((0.099975586, 1), (2, 3))", "mat2x2f(mat2x2h(0.1, 1, 2, 3)) = ((0.099975586, 1), (2, 3))",
        ]);
        foreach ((string expression, string number, string type) in new[]
        {
            ("i32(2147483648)", "2147483648", "i32"), ("i32(-2147483649)", "-2147483649", "i32"), ("u32(4294967296)", "4294967296", "u32"), ("u32(-1)", "-1", "u32"), ("f32(3.5e38)", "3.5e+38", "f32"), ("f32(3.4028235e38)", "3.4028235e+38", "f32"), ("f16(65505)", "65505", "f16"),
            ("f16(65505i)", "65505", "f16"), ("f16(-65505)", "-65505", "f16"), ("f16(-1e5f)", "-100000", "f16"), ("f16(70000u)", "70000", "f16"), ("vec3<i32>(vec3(1, 2, 5000000000))", "5000000000", "i32"), ("mat2x2h(mat2x2f(1, 2, 3, 1e5))", "100000", "f16"),
        })
            WgslTypeTests.CheckProblems($"enable f16; const a = «{expression}»;", $"{number} does not fit into '{type}'.");
    }

    private static void ComponentsAreCalculated()
    {
        CheckValues(
        [
            "vec3(1, 2, 3) + vec3(4, 5, 6) = (5, 7, 9)", "vec2(1, 2) - 3 = (-2, -1)", "3 - vec2(1, 2) = (2, 1)", "2 * vec2(1.5, 2) = (3, 4)", "vec2(7i) / vec2(2, -2) = (3, -3)", "-vec2(1, -2) = (-1, 2)", "!vec2(true, false) = (false, true)", "~vec2(0u, 1u) = (4294967295, 4294967294)",
            "vec2(1, 2) < vec2(2, 2) = (true, false)", "vec2(1f, 2f) == vec2(1f, 3f) = (true, false)", "vec2(true, false) | vec2(false) = (true, false)", "vec2(5, 6) & vec2(3) = (1, 2)", "vec2(5, 6) ^ vec2(3) = (6, 5)",
            "mat2x3(1, 2, 3, 4, 5, 6) + mat2x3(1, 1, 1, 2, 2, 2) = ((2, 3, 4), (6, 7, 8))", "mat2x2(1, 2, 3, 4) - mat2x2(4, 3, 2, 1) = ((-3, -1), (1, 3))", "mat2x2(1, 2, 3, 4) * 2 = ((2, 4), (6, 8))", "0.5 * mat2x2(1, 2, 3, 4) = ((0.5, 1), (1.5, 2))",
            // A row of the left side times a column of the right one. Each column is written together.
            "mat3x2(1, 2, 3, 4, 5, 6) * vec3(1, 10, 100) = (531, 642)", "vec2(1, 10) * mat3x2(1, 2, 3, 4, 5, 6) = (21, 43, 65)", "mat2x2(1, 2, 3, 4) * mat2x2(5, 6, 7, 8) = ((23, 34), (31, 46))",
            "mat3x2(1, 2, 3, 4, 5, 6) * mat2x3(1, 0, 0, 1, 1, 1) = ((1, 2), (9, 12))", "mat2x3(1, 0, 0, 1, 1, 1) * mat3x2(1, 2, 3, 4, 5, 6) = ((3, 2, 2), (7, 4, 4), (11, 6, 6))", "mat2x2f(1, 2, 3, 4) * vec2f(1, 1) = (4, 6)",
        ]);
        // The message is about the component that has no result.
        WgslTypeTests.CheckProblems("const a = «vec3(1, 2, 9223372036854775807) + 1»; const b = «vec2(1.0, 2.0) / vec2(1, 0)»; const c = vec3(1, 2, 3) / «vec3(1, 0, 1)»; const d = «1f * mat2x2f(1, 2, 3e38, 4) * 2»;",
            "9223372036854775807 + 1 has no result that 'AbstractInt' can hold.", "2 / 0 has no result that 'AbstractFloat' can hold.", "A whole number cannot be divided by 0.", "3e+38 * 2 has no result that 'f32' can hold.");
    }

    private static void ValuesHaveParts()
    {
        const string header = "struct inner { a : i32, b : vec2f } struct outer { c : inner, d : array<u32, 3>, e : bool } alias list = array<vec2i, 2>; const o = outer(inner(1, vec2f(2, 3)), array(4, 5, 6), true); const l = list(vec2(1, 2), vec2(3, 4)); const m = mat2x3(1, 2, 3, 4, 5, 6);";
        CheckValues(
        [
            "vec4(1, vec2(2, 3), 4) = (1, 2, 3, 4)", "vec3(5) = (5, 5, 5)", "vec3() = (0, 0, 0)", "vec2<bool>() = (false, false)", "mat2x3(1, 2, 3, 4, 5, 6) = ((1, 2, 3), (4, 5, 6))", "mat2x2(vec2(1, 2), vec2(3, 4)) = ((1, 2), (3, 4))", "mat3x2f() = ((0, 0), (0, 0), (0, 0))", "i32() = 0", "bool() = false",
            "o = ((1, (2, 3)), (4, 5, 6), true)", "outer() = ((0, (0, 0)), (0, 0, 0), false)", "o.c.b.y = 3", "o.d[1] = 5", "o.e = true", "outer().c.b = (0, 0)", "outer().d[2] = 0", "l = ((1, 2), (3, 4))", "l[1].x = 3", "list()[1] = (0, 0)", "array(1, 2.5) = (1, 2.5)", "array(array(1, 2), array(3, 4))[1][0] = 3",
            "m[1] = (4, 5, 6)", "m[1][2] = 6", "m[0].zyx = (3, 2, 1)", "vec4(1, 2, 3, 4).x = 1", "vec4(1, 2, 3, 4).a = 4", "vec4(1, 2, 3, 4).bgra = (3, 2, 1, 4)", "vec2(1, 2).yyxx = (2, 2, 1, 1)", "vec4(1, 2, 3, 4).zw.yx.x = 4", "vec3(1, 2, 3)[2u] = 3", "vec2f()[1] = 0", "mat2x2f()[1] = (0, 0)",
        ], header);

        // Only the whole expression keeps its value. All the others together could take much more memory than the source.
        (Module module, _) = WgslTypeTests.FindTypes("const a = (1 + 2) * max(3, -4) - array(5, 6)[vec2(1).x];");
        Check.Equal("3", string.Join(" ", WgslParserTests.FindParts(module.Declarations).OfType<Expression>().Select(part => part.Value).OfType<Constant>().Select(Show)), "The values in the tree");

        // There has to be such a part, whether the value is known or not.
        foreach ((string expression, string message) in new[]
        {
            ("l[«2»]", "'array<vec2<i32>, 2>' has no part 2. The last one is 1."), ("l[«-1»]", "An index cannot be negative, and this one is -1."), ("m[«2»]", "'mat2x3<AbstractFloat>' has no part 2. The last one is 1."), ("m[1][«3»]", "'vec3<AbstractFloat>' has no part 3. The last one is 2."), ("vec2(1)[«1 + 1»]", "'vec2<AbstractInt>' has no part 2. The last one is 1."),
            ("v[«4»]", "'vec4<f32>' has no part 4. The last one is 3."), ("v.xy[«2»]", "'vec2<f32>' has no part 2. The last one is 1."), ("p[«4»]", "'vec4<f32>' has no part 4. The last one is 3."), ("(*p)[«4»]", "'vec4<f32>' has no part 4. The last one is 3."), ("x[«2»]", "'mat2x2<f32>' has no part 2. The last one is 1."), ("x[1][«2»]", "'vec2<f32>' has no part 2. The last one is 1."),
            ("i[«3»]", "'vec3<f32>' has no part 3. The last one is 2."), ("s.b[«5»]", "'array<i32, 5>' has no part 5. The last one is 4."), ("s.b[«-1i»]", "An index cannot be negative, and this one is -1."), ("r[«-1»]", "An index cannot be negative, and this one is -1."), ("w[«-1»]", "An index cannot be negative, and this one is -1."), ("v[«5000000000»]", "5000000000 does not fit into 'i32'."),
        })
            WgslTypeTests.CheckProblems($"{header} struct t {{ b : array<i32, 5> }} override n = 1; var<private> v : vec4f; var<private> x : mat2x2f; var<private> s : t; @group(0) @binding(0) var<storage> r : array<i32>; var<workgroup> w : array<i32, n>; fn f(i : vec3f, j : i32) {{ let p = &v; _ = {expression}; }}", message);

        // How many parts there are can be known too late, and then anything from 0 on is right. So is every index that is not known yet.
        WgslTypeTests.CheckProblems("override n = 1; @group(0) @binding(0) var<storage> r : array<i32>; var<workgroup> w : array<i32, n>; fn f(i : vec3f, j : i32) { _ = r[1000000]; _ = w[1000000]; _ = i[j]; _ = i[n]; _ = vec2(1)[j]; _ = i[2]; }");
    }

    private static void NumbersHaveToFit()
    {
        const string tooLarge = "5000000000 does not fit into 'i32'.";
        foreach (string source in new[]
        {
            "const a : i32 = «5000000000»;", "override a = «5000000000»;", "override a : i32 = «5000000000»;", "var<private> a = «5000000000»;", "fn f() { let a = «5000000000»; }", "fn f() { var a = «5000000000»; }", "fn f() { var a : i32; a = «5000000000»; }", "fn f() { var a : i32; a += «5000000000»; }",
            "fn f() -> i32 { return «5000000000»; }", "fn f(a : i32) { } fn g() { f(«5000000000»); }", "const a = array<i32, 2>(1, «5000000000»);", "const a = array(1i, «5000000000»);", "struct s { a : i32 } const a = s(«5000000000»);", "fn f() { switch «5000000000» { default { } } }", "fn f() { switch 1 { case «5000000000» { } default { } } }",
            "fn f(a : i32) { _ = a + «5000000000»; }", "fn f(a : i32) { _ = max(«5000000000», a); }", "fn f(a : i32) { _ = «vec2(1, 5000000000)»[a]; }", "fn f(a : i32) { _ = «array(array(1), array(5000000000))»[a]; }", "struct s { @align(«5000000000») a : i32 }", "const a = 5000000000; fn f() { let b = «a»; }",
            "const a = array(1, 5000000000); var<private> b : array<i32, 2> = «a»;",
        })
            WgslTypeTests.CheckProblems(source, tooLarge);
        WgslTypeTests.CheckProblems("const a : f32 = «1e39»; const b : u32 = «-1»; const c : vec2f = «vec2(1, 1e39)»; const d : mat2x2f = «mat2x2(1, 2, 3, 1e39)»; fn f() { let a = frexp(1e300); let b = «modf(1e300)»; }",
            "1e+39 does not fit into 'f32'.", "-1 does not fit into 'u32'.", "1e+39 does not fit into 'f32'.", "1e+39 does not fit into 'f32'.", "1e+300 does not fit into 'f32'.");

        // The message has the right number, whatever has been calculated since the same array did not fit for the first time.
        WgslTypeTests.CheckProblems("const a = array(1, 5000000000); const b = array(6000000000); fn f() { let c = «a»; let d = 1 + 1; let e = «a»; let f = «b»; let g = «a»; }", tooLarge, tooLarge, tooLarge.Replace('5', '6'), tooLarge);

        // As long as it has no type of its own, a number can be larger. And what a value becomes is rounded.
        WgslTypeTests.CheckProblems("const a = 5000000000; const b = a - 4999999999; const c : i32 = b; const d : i32 = a / 5; const e = 1e300; const f : f32 = e / e; fn g() { _ = a; _ = array(a); let x = vec2(a, b)[1]; const y = a; }");
        Check.Equal("(1, 0.1)", Show(FindValue("const a : vec2f = vec2(1, 0.1);")), "What becomes of the numbers in a vector");
        Check.Equal("((1, 2), (3, 4))", Show(FindValue("const a = array(array(1, 2), array(3, 4)); var<private> b : array<array<f32, 2>, 2> = a;")), "What becomes of the numbers in an array");
        Check.Equal("(0.5, 1)", Show(FindValue("var<private> a = frexp(1);")), "What becomes of the numbers in the result of a function");
        Check.Equal("(0, 0, 0)", Show(FindValue("var<private> a : vec3f = vec3();")), "What becomes of a vector that is zero");
    }

    /// <summary>The value of the last declaration, with the type that it has there.</summary>
    private static Constant FindValue(string source)
    {
        (Module module, IReadOnlyList<Problem> problems) = WgslTypeTests.FindTypes(source);
        Check.Equal("", string.Join(" ", problems), $"What is wrong with {source}");
        Expression last = ((VariableDeclaration)module.Declarations[^1]).Initializer!;
        Check.Equal(last.TargetType, last.Value!.Type, $"The type of the value in {source}");
        Check.True(!last.Value.Type.IsAbstract || source.StartsWith("const"), $"A variable has a type of its own: {source}");
        return last.Value;
    }

    private static void SomeValuesAreAlwaysWrong()
    {
        const string zero = "A whole number cannot be divided by 0.";
        foreach ((string statement, string message) in new[]
        {
            ("_ = i / «0»", zero), ("_ = i % «0»", zero), ("_ = u / «0u»", zero), ("_ = v / «0»", zero), ("_ = v / «vec2(1, 0)»", zero), ("_ = i / «vec2(1, 0)»", zero), ("a /= «0»", zero), ("a %= «1 - 1»", zero), ("_ = o / «0»", zero),
            ("_ = i << «32»", "A number with 32 bits cannot be shifted by 32."), ("_ = u >> «33»", "A number with 32 bits cannot be shifted by 33."), ("_ = v << «vec2(1, 32)»", "A number with 32 bits cannot be shifted by 32."), ("a <<= «40»", "A number with 32 bits cannot be shifted by 40."), ("a >>= «32u»", "A number with 32 bits cannot be shifted by 32."),
            ("_ = o >> «32»", "A number with 32 bits cannot be shifted by 32."), ("_ = «clamp(i, 2, 1)»", "The lower end of 'clamp' is 2, and the upper one is only 1."), ("_ = «clamp(f, 0.5, -0.5)»", "The lower end of 'clamp' is 0.5, and the upper one is only -0.5."), ("_ = «clamp(v, vec2(1, 2), vec2(1))»", "The lower end of 'clamp' is 2, and the upper one is only 1."),
            ("_ = «smoothstep(1, 1, f)»", "The two edges of 'smoothstep' have to differ, and both are 1."), ("_ = «smoothstep(vec2(0, 2), vec2(1, 2), w)»", "The two edges of 'smoothstep' have to differ, and both are 2."),
            ("_ = «extractBits(i, 30, 3)»", "There are only 32 bits, and the offset 30 with the count 3 goes beyond them."), ("_ = «extractBits(v, 33, 0)»", "There are only 32 bits, and the offset 33 with the count 0 goes beyond them."), ("_ = «insertBits(u, u, 4294967295, 4294967295)»", "There are only 32 bits, and the offset 4294967295 with the count 4294967295 goes beyond them."),
            ("_ = ldexp(f, «129»)", "This can be at most 128, and not 129."), ("_ = ldexp(h, «17»)", "This can be at most 16, and not 17."), ("_ = ldexp(w, «vec2(128, 129)»)", "This can be at most 128, and not 129."),
        })
        {
            WgslTypeTests.CheckProblems($"enable f16; override o = 1; fn f(i : i32, u : u32, f : f32, h : f16, v : vec2i, w : vec2f) {{ var a = 1; {statement}; }}", message);
        }

        // If all of it is known, the message is the same. And for numbers without a type of their own, the largest exponent is another one.
        WgslTypeTests.CheckProblems("const a = 1 / «0»; const b = «clamp(5, 3, 1)»; const c = «smoothstep(1, 1, 0.5)»; const d = «extractBits(1, 16, 17)»; const e = ldexp(1.0, «1025»); const f = 1 % «vec2(1, 0)»; const g = 1u << «32»;",
            zero, "The lower end of 'clamp' is 3, and the upper one is only 1.", "The two edges of 'smoothstep' have to differ, and both are 1.", "There are only 32 bits, and the offset 16 with the count 17 goes beyond them.", "This can be at most 1024, and not 1025.", zero, "A number with 32 bits cannot be shifted by 32.");

        // These are right, or nobody knows yet.
        WgslTypeTests.CheckProblems("""
            override o = 0;
            fn f(i : i32, u : u32, f : f32, v : vec2i) {
                var a = 1; a <<= 31; a = 1 / i; a = i / o; a = i << u; a = i << 31; a = clamp(1, i, 0); a = clamp(i, 1, 1); a = extractBits(i, 16, 16); a = extractBits(i, 32, 0); a = extractBits(i, 33, u); a = extractBits(i, u, 33);
                let n = 0; a = 1 / n; a = i % n; let c = clamp(1, i, n); _ = vec2(1)[n + 5]; _ = f / 0; _ = f % 0; _ = v / vec2(i, 0); _ = v << vec2(u, 32); _ = ldexp(f, 128); _ = ldexp(f, -1000); _ = ldexp(f, i); _ = smoothstep(1, f, 1); _ = smoothstep(f, 1, 1); _ = 0 / v; a <<= u; _ = clamp(v, vec2(1, i), vec2(0));
            }
            """);
    }

    private static void ArgumentsHaveLimits()
    {
        const string header = """
            enable subgroups; @group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var d : texture_depth_2d; @group(0) @binding(2) var s : sampler; @group(0) @binding(3) var c : sampler_comparison;
            @group(0) @binding(4) var l : texture_3d<f32>; var<workgroup> b : buffer<64>;
            """;
        foreach ((string call, long least, long most) in new[]
        {
            ("textureGather(«», t, s, vec2f())", 0L, 3L), ("textureGather(0, t, s, vec2f(), «»)", -8, 7), ("textureGather(d, s, vec2f(), «»)", -8, 7), ("textureGatherCompare(d, c, vec2f(), 0, «»)", -8, 7), ("textureSample(t, s, vec2f(), «»)", -8, 7), ("textureSample(l, s, vec3f(), «»)", -8, 7),
            ("textureSampleBias(t, s, vec2f(), 0, «»)", -8, 7), ("textureSampleCompare(d, c, vec2f(), 0, «»)", -8, 7), ("textureSampleCompareLevel(d, c, vec2f(), 0, «»)", -8, 7), ("textureSampleGrad(t, s, vec2f(), vec2f(), vec2f(), «»)", -8, 7), ("textureSampleLevel(t, s, vec2f(), 0, «»)", -8, 7),
            ("subgroupBroadcast(1, «»)", 0, 127), ("quadBroadcast(1, «»)", 0, 3), ("subgroupShuffle(1, «»)", 0, 127), ("subgroupShuffleUp(1, «»)", 0, 127), ("subgroupShuffleDown(1, «»)", 0, 127), ("subgroupShuffleXor(1, «»)", 0, 127),
        })
        {
            // An offset is a vector, and each component has the same limits.
            int size = !call.Contains("vec2f()") && !call.Contains("vec3f()") || call.Contains("(«") ? 1 : call.Contains("vec3f()") ? 3 : 2;
            foreach (long value in new[] { least, most, least - 1, most + 1 })
            {
                string number = size == 1 ? $"«{value}»" : $"«vec{size}({string.Join(", ", Enumerable.Repeat("1", size - 1).Append($"{value}"))})»";
                string marked = $"{header} fn f() {{ _ = {call.Replace("«»", number)}; }}";
                if (value >= least && value <= most)
                {
                    WgslTypeTests.CheckProblems(marked.Replace("«", "").Replace("»", ""));
                    continue;
                }

                // These take only u32. So a negative number already has the wrong type.
                bool isUnsigned = Regex.IsMatch(call, "subgroupShuffle(Up|Down|Xor)");
                WgslTypeTests.CheckProblems(marked, value > most ? $"This can be at most {most}, and not {value}." : isUnsigned ? $"{value} does not fit into 'u32'." : $"This has to be at least {least}, and not {value}.");
            }
        }

        // The messages are the same in every language, although some have a minus sign of their own. Otherwise, a page could find out which one it is.
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("") { NumberFormat = { NegativeSign = "~", NumberDecimalSeparator = "," } };
        try
        {
            WgslTypeTests.CheckProblems($"{header} const v = «sqrt(-1.5)»; const w = vec2(1)[«-1»]; const x = array<i32, «-1»>(); const y = «u32(-1)»; fn f() {{ _ = textureSample(t, s, vec2f(), «vec2(-9)»); }}",
                "sqrt(-1.5) has no result that 'AbstractFloat' can hold.", "An index cannot be negative, and this one is -1.", "A size has to be at least 1, and not -1.", "-1 does not fit into 'u32'.", "This has to be at least -8, and not -9.");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        // No view of a buffer can begin before it, or have fewer bytes than none.
        foreach (string call in new[] { "bufferView<u32>(&b, «-1»)", "bufferArrayView<array<u32>>(&b, «-1», 16)", "bufferArrayView<array<u32>>(&b, 0, «-1»)" })
            WgslTypeTests.CheckProblems($"{header} fn f() {{ _ = {call}; }}", "This has to be at least 0, and not -1.");

        // A value that nobody knows yet can be anything, unless it has to be known.
        WgslTypeTests.CheckProblems($"{header} override o = -1; fn f(a : i32, u : u32) {{ _ = subgroupShuffle(1, a); _ = subgroupShuffle(1, o); _ = subgroupShuffleUp(1, u); _ = bufferView<u32>(&b, a); _ = bufferArrayView<array<u32>>(&b, o, a); }}");
    }

    private static void SomeValuesDoNotMatter()
    {
        // The right side does not matter if the left one decides. Then nothing in it can be wrong, as long as it is only a value.
        const string header = "const one = 1; const zero = 0; fn f(p : i32, q : bool) {";
        foreach (string wrong in new[]
        {
            "1 / 0 == 0", "one / zero == 0", "any(vec2i() / vec2i() == vec2i())", "sqrt(-1) == 0", "i32(5000000000) == 0", "vec2(1)[2] == 0", "(1 << 64) == 0", "clamp(1, 3, 2) == 0", "all(vec2(1, 2) / 0 == vec2())", "array(1, 2 / 0)[0] == 0", "true && 1 / 0 == 0", "array<i32, 2>()[2] == 0", "(true || q) && 1 / 0 == 0", "p / 0 == 0", "p << 32 == 0",
            "ldexp(f32(p), 200) == 0",
        })
        {
            foreach (string left in new[] { "false &&", "true ||", "(false && true) &&", "(1 == 1) ||" })
                WgslTypeTests.CheckProblems($"{header} _ = {left} ({wrong}); }}");
            foreach (string left in new[] { "true &&", "false ||", "q &&", "q ||", "(q && true) ||", "(q || false) &&", "false |", "true &", "false ==" })
                Check.Equal(1, WgslTypeTests.FindTypes($"{header} _ = {left} ({wrong}); }}").Problems.Count, $"Here the right side matters: {left} ({wrong})");
        }

        // The size of an array is a part of a type, and a type always matters.
        WgslTypeTests.CheckProblems("const a = false && array<bool, «1 - 1»>()[0]; const b = true || array<bool, 1 / «0»>()[0]; const c = true || array<bool, 1 + array<i32, «0»>()[0]>()[0]; const d = false && array<bool, 1 + 1>()[0];",
            "A size has to be at least 1, and not 0.", "A whole number cannot be divided by 0.", "A size has to be at least 1, and not 0.");
        WgslTypeTests.CheckProblems("const a = false && array<bool, 1 + 1>()[1 / 0]; const b = false && array<bool, select(1, 2, false && 1 / 0 == 0)>()[1 / 0];");

        CheckValues(["false && 1 / 0 == 0 = false", "true || 1 / 0 == 0 = true", "true && (false || true) = true", "false || (true && false) = false", "false && array<bool, 2>()[5] = false"]);

        // Everything else is calculated, whether it has an effect or not.
        WgslTypeTests.CheckProblems("const a = select(1, 1 / «0», false); fn f() { if false { _ = 1 / «0»; } return; } fn g() { f(); while false { const a = 1 / «0»; } }", [.. Enumerable.Repeat("A whole number cannot be divided by 0.", 3)]);
    }

    private static void AssertionsAreTrue()
    {
        WgslTypeTests.CheckProblems("const a = 5; const_assert a == 5; const_assert true || 1 / 0 == 0; const_assert all(vec2(1, 2) < vec2(2, 3)); fn f() { const b = a * 2; const_assert b == 10; const_assert (b > 9); }");
        WgslTypeTests.CheckProblems("const a = 5; const_assert «a != 5»; const_assert «false && 1 / 0 == 0»; fn f() { const b = a * 2; const_assert «b < 10»; if false { const_assert «false»; } }", [.. Enumerable.Repeat("This assertion is false.", 4)]);
        WgslTypeTests.CheckProblems("const_assert «0»; const_assert 1 / «0» == 0; override o = true; const_assert «o»;",
            "A condition has to be 'bool', and not 'AbstractInt'.", "A whole number cannot be divided by 0.", "'o' is not known when the module is created, and that is necessary here.");
    }

    private static void OneMistakeMakesOneProblem()
    {
        // Whatever needs a value that is wrong has none, and nothing is said about that.
        WgslTypeTests.CheckProblems("""
            const a = 1 / «0»; const b = a + 1; const c = 1 / a; const d = vec2(a, 1)[5 - 5]; const e : i32 = a; const f = array(a, 5000000000); const g = clamp(a, a, 0); const h = f32(a); const_assert a == 0;
            alias i = array<i32, a>; var<private> j : i = vec2f(); fn k(l : i) -> i { let m = a; let n = l / a; let o = l << a; return o; } struct p { @size(a) q : i } const r = false || a == 1; const s = b / «0»;
            """, "A whole number cannot be divided by 0.", "A whole number cannot be divided by 0.");
        // Two mistakes that have nothing to do with each other are two problems.
        WgslTypeTests.CheckProblems("const a = vec2(1 / «0», 2 / «0»); const b = «sqrt(-1)» + «sqrt(-2)»;", "A whole number cannot be divided by 0.", "A whole number cannot be divided by 0.", "sqrt(-1) has no result that 'AbstractFloat' can hold.", "sqrt(-2) has no result that 'AbstractFloat' can hold.");
    }

    private static void ConstantsCanBeLarge()
    {
        // An array that is zero needs no memory for its elements, and there are more in this one than in any computer.
        CheckValues(["a()[1999999999][1999999999] = 0", "array<vec2f, 4294967295u>()[4294967294u] = (0, 0)"], "alias a = array<array<i32, 2000000000>, 2000000000>;");

        // Here, each array has the one before twice. All numbers in the last one have to become i32, and there are 2 to the power of 201 of them.
        string nested = $"const a0 = array(1, 1); {string.Concat(Enumerable.Range(1, 200).Select(i => $"const a{i} = array(a{i - 1}, a{i - 1}); "))}";
        WgslTypeTests.CheckProblems($"{nested} fn f() {{ var a = a200; let b = a200; var c = a199; }}");
        WgslTypeTests.CheckProblems($"{nested.Replace("1, 1", "1, 5000000000")} fn f() {{ var a = «a200»; let b = «a200»; var c = «a199»; }}", [.. Enumerable.Repeat("5000000000 does not fit into 'i32'.", 3)]);

        // As deep as an expression can be, in several ways. A thread with a small stack is enough.
        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
        string[] lines =
        [
            $"1{Repeat(" + 1", 511)} = 512", $"{Repeat("-", 126)}1 = 1", $"{Repeat("abs(", 126)}-1{Repeat(")", 126)} = 1", $"(m{Repeat(" * m", 500)})[0] = (1, 0)", $"vec2(1, 2){Repeat(".yx", 509)}.x = 2", $"{Repeat("!(", 60)}true{Repeat(")", 60)} = true",
            $"{Repeat("array(", 100)}5{Repeat(")", 100)}{Repeat("[0]", 100)} = 5", $"true{Repeat(" && true", 500)} = true",
        ];
        Exception? exception = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    CheckValues(lines, "const m = mat2x2(1, 0, 0, 1);");
                }
                catch (Exception caught)
                {
                    exception = caught;
                }
            },
            512 * 1024);
        thread.Start();
        thread.Join();
        Check.Equal(null, exception, "What goes wrong with a small stack");
    }

    private static void TimeGrowsWithLength()
    {
        const int count = 50_000;
        static string Write(int count, Func<int, string> write) => string.Concat(Enumerable.Range(0, count).Select(write));
        var watch = Stopwatch.StartNew();
        // Each constant needs the one before. Nobody may go through all of them with a method that calls itself.
        Check.Equal($"{count}", Show(FindValue($"const a0 = 0; {Write(count, i => $"const a{i + 1} = a{i} + 1;")}")), "The end of a long chain");
        foreach ((string source, int problems) in new[]
        {
            // A long array becomes one of i32 again and again, and sometimes that is not possible.
            ($"const a = array({Write(count, _ => "1,")}); fn f() {{ {Write(count, i => $"var b{i} = a;")} }}", 0), ($"const a = array({Write(count, _ => "1,")} 5000000000); fn f() {{ {Write(count, i => $"var b{i} = a;")} }}", ProblemList.Most),
            ($"const m = mat4x4f(); {Write(count / 400, i => $"const a{i} = {Write(400, _ => "m * ")} m;")}", 0), (Write(count, i => $"const a{i} = 1 / 0;"), ProblemList.Most),
        })
            Check.Equal(problems, WgslTypeTests.FindTypes(source).Problems.Count, $"How many problems there are with \"{source[..60]}…\"");

        // It takes about a second. If the time grew faster than the length, it would be minutes.
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"All of this took {watch.Elapsed}.");
    }
}
