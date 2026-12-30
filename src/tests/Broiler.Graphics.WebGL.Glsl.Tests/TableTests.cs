using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Compares complete tables with Chromium (roadmap M4-4): every operator, constructor and built-in function
/// with every combination of a list of types, and the values of constant expressions. The file names what
/// is allowed, so everything that it does not name has to be refused.
/// </summary>
internal static class TableTests
{
    // Statements in one shader. More would run into the limits of the front end.
    private const int LinesPerShader = 1000;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("tables: operators take and give the same types as in Chromium", OperatorsAreTheSame));
        tests.Add(("tables: constructors take the same types as in Chromium", ConstructorsAreTheSame));
        tests.Add(("tables: functions of a vertex shader take and give the same types as in Chromium", () => FunctionsAreTheSame("vertex", GlslStage.Vertex)));
        tests.Add(("tables: functions of a fragment shader take and give the same types as in Chromium", () => FunctionsAreTheSame("fragment", GlslStage.Fragment)));
        tests.Add(("tables: whole numbers come to the same as in Chromium", WholeNumbersAreTheSame));
        tests.Add(("tables: floating point numbers come to the same as in Chromium", FloatingPointNumbersAreTheSame));
    }

    private static void OperatorsAreTheSame()
    {
        IReadOnlyList<string> types = Texts("types");
        Compare("operators", "fragment", GlslStage.Fragment, withTypes: true,
            from sign in Texts("operatorNames") from left in types from right in types
            select ($"{left} {sign} {right}", $"{Operand(left, 'x')} {sign} {Operand(right, 'y')}"));
    }

    private static void ConstructorsAreTheSame() => Compare("constructors", "fragment", GlslStage.Fragment, withTypes: false, Calls(Texts("constructorNames")));

    private static void FunctionsAreTheSame(string stage, GlslStage glslStage) => Compare(stage + "Functions", stage, glslStage, withTypes: true, Calls(Texts("functionNames")));

    private static void Compare(string table, string stage, GlslStage glslStage, bool withTypes, IEnumerable<(string Name, string Text)> expressions)
    {
        var allowed = new HashSet<string>(Texts(table), StringComparer.Ordinal);
        var wrong = new List<string>();
        int found = 0;
        foreach ((string Name, string Text)[] part in expressions.Chunk(LinesPerShader))
        {
            foreach (((string name, _), GlslExpression expression, GlslDiagnostic? error) in part.Zip(Judge(stage, glslStage, part.Select(item => item.Text)), (item, result) => (item, result.Expression, result.Error)))
            {
                // Chromium's way to tell the type of a result does not work for one with an array in it.
                string type = expression.Type.ContainsArray ? "?" : expression.Type.ToString();
                string line = withTypes ? $"{name} = {type}" : name;
                if (error is null && allowed.Contains(line))
                    found++;
                else if (error is null)
                    wrong.Add($"{line} is accepted");
                else if (allowed.Contains(line))
                    wrong.Add($"{line} is refused: {error}");
            }
        }

        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "combinations are judged differently"));
        AssertEx.AreEqual(allowed.Count, found, "Some of the allowed combinations are refused.");
    }

    /// <summary>Checks expressions as the statements of one shader, one on each line, like the recorder does.</summary>
    private static IEnumerable<(GlslExpression Expression, GlslDiagnostic? Error)> Judge(string stage, GlslStage glslStage, IEnumerable<string> expressions)
    {
        JsonElement frame = ShaderCorpus.Tables.GetProperty("frames").GetProperty(stage);
        string before = frame.GetProperty("before").GetString()!;
        string source = before + string.Join('\n', expressions.Select(text => text + ";")) + frame.GetProperty("after").GetString();
        GlslExtensions extensions = stage == "fragment" ? GlslExtensions.StandardDerivatives | GlslExtensions.ShaderTextureLod : GlslExtensions.None;
        (GlslShader checkedShader, GlslDiagnostics diagnostics) = Reading.Check(glslStage, source, extensions, GlslLimits.Default with { Diagnostics = int.MaxValue });
        GlslShaderSyntax shader = checkedShader.Syntax;
        AssertEx.IsTrue(shader.IsComplete, $"The shader cannot be read: {Reading.FirstError(diagnostics)}");

        Dictionary<int, GlslDiagnostic> errors = diagnostics.Items.Where(item => item.Severity == GlslSeverity.Error)
            .GroupBy(item => item.Position.Line).ToDictionary(line => line.Key, line => line.First());
        int firstLine = before.Count(c => c == '\n') + 1;
        var main = (GlslFunctionDeclaration)shader.Declarations[^1];
        return from statement in main.Body!.Statements.OfType<GlslExpressionStatement>()
               where statement.Position.Line >= firstLine && statement.Expression is not GlslBinaryExpression { Left: GlslNameExpression { Name: "gl_Position" or "gl_FragColor" } }
               select (statement.Expression!, errors.TryGetValue(statement.Position.Line, out GlslDiagnostic error) ? error : (GlslDiagnostic?)null);
    }

    private static IEnumerable<(string Name, string Text)> Calls(IReadOnlyList<string> names)
    {
        IReadOnlyList<string> types = Texts("types");
        IReadOnlyList<string> few = Texts("fewTypes");
        return from name in names
               from arguments in Combinations(types, 0).Concat(Combinations(types, 1)).Concat(Combinations(types, 2)).Concat(Combinations(few, 3))
                   .Concat(name.EndsWith("GradEXT", StringComparison.Ordinal) ? Combinations(few, 4) : [])
               select ($"{name}({string.Join(", ", arguments)})", $"{name}({string.Join(", ", arguments.Select(type => Operand(type, 'x')))})");
    }

    private static IEnumerable<string[]> Combinations(IReadOnlyList<string> types, int length) =>
        length == 0 ? [[]] : from start in Combinations(types, length - 1) from type in types select (string[])[.. start, type];

    private static string Operand(string type, char side) => type == "void" ? "nothing()" : $"{side}_{type}";

    private static void WholeNumbersAreTheSame()
    {
        CompareValues("wholeNumbers", (expression, value, expected) => value.Type == GlslType.Int && value.Int(0) == expected.GetInt32() ? null : $"{expression} is {value.Int(0)} and not {expected}");
    }

    private static void FloatingPointNumbersAreTheSame()
    {
        CompareValues("floatingPointNumbers", (expression, value, expected) =>
        {
            float number = BitConverter.UInt32BitsToSingle(uint.Parse(expected.GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return value.Type == GlslType.Float && IsNearly(value.Float(0), number) ? null : $"{expression} is {value.Float(0)} and not {number}";
        });
    }

    /// <summary>The last few bits of a sine or a logarithm depend on the system that calculates it.</summary>
    private static bool IsNearly(float value, float expected) =>
        value.Equals(expected) || (float.IsFinite(value) && float.IsFinite(expected) && MathF.Abs(value - expected) <= 1e-6f * MathF.Max(1, MathF.Abs(expected)));

    private static void CompareValues(string table, Func<string, GlslConstant, JsonElement, string?> compare)
    {
        JsonProperty[] constants = [.. ShaderCorpus.Tables.GetProperty(table).EnumerateObject()];
        var wrong = new List<string>();
        foreach (JsonProperty[] part in constants.Chunk(LinesPerShader))
        {
            foreach ((JsonProperty constant, (GlslExpression expression, GlslDiagnostic? error)) in part.Zip(Judge("fragment", GlslStage.Fragment, part.Select(constant => constant.Name))))
            {
                string? problem = expression.Value is null ? $"{constant.Name} is not constant. {error}" : compare(constant.Name, expression.Value, constant.Value);
                if (problem is not null)
                    wrong.Add(problem);
            }
        }

        AssertEx.IsTrue(wrong.Count == 0, CorpusTests.Describe(wrong, "constants have another value"));
    }

    private static IReadOnlyList<string> Texts(string property) => ShaderCorpus.Texts(ShaderCorpus.Tables.GetProperty(property));
}
