using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslWriter
{
    // How strongly things bind, from commas to names (GLSL ES 3.00, 5.1).
    private const int Comma = 1;
    private const int Assigning = 2;
    private const int Choosing = 3;
    private const int Excluding = 5;
    private const int Multiplying = 10;
    private const int Unary = 12;
    private const int Postfix = 13;

    /// <summary>Functions that this class had to make, by everything but their name.</summary>
    private readonly Dictionary<string, string> _helpers = new(StringComparer.Ordinal);

    private string Written(GlslExpression expression, int weakest = Assigning)
    {
        var text = new StringBuilder();
        Write(text, expression, weakest);
        return text.ToString();
    }

    /// <summary>Writes an expression that has a value.</summary>
    /// <param name="weakest">What binds weaker than this needs parentheses here.</param>
    private void Write(StringBuilder text, GlslExpression expression, int weakest)
    {
        _diagnostics.EnsureStack(expression);

        // The value has been calculated, so there is nothing left to do for the driver. Names of constants
        // stay, and so do constructors, because their numbers can be many.
        expression = GlslPruner.ActivePart(expression);
        if (expression.Value is { Type.IsPlain: true } value && expression is not (GlslNameExpression or GlslCallExpression { IsConstructor: true }))
        {
            WriteValue(text, value, weakest);
            return;
        }

        int strength = StrengthOf(expression);
        if (strength < weakest)
            text.Append('(');
        switch (expression)
        {
            case GlslNameExpression name:
                WriteName(text, name.Variable!);
                break;
            case GlslCallExpression call:
                WriteCall(text, call, needsValue: true);
                break;
            case GlslFieldExpression field:
                Write(text, field.Operand, Postfix);
                text.Append('.').Append(field.Operand.Type.IsStructure ? NameOfField(field) : field.Field);
                break;
            case GlslIndexExpression index:
                Write(text, index.Operand, Postfix);
                text.Append('[');
                WriteIndex(text, index);
                text.Append(']');
                break;
            case GlslUnaryExpression { IsPostfix: true } unary:
                Write(text, unary.Operand, Postfix);
                text.Append(GlslWords.SignOf(unary.Sign));
                break;
            case GlslUnaryExpression unary:
                // Two signs in a row could read as another one.
                bool isSignNext = GlslPruner.ActivePart(unary.Operand) is GlslUnaryExpression { IsPostfix: false };
                text.Append(GlslWords.SignOf(unary.Sign));
                Write(text, unary.Operand, isSignNext ? Postfix : Unary);
                break;
            case GlslBinaryExpression binary when CanOverflow(binary):
                if (strength == Assigning)
                    text.Append(Written(binary.Left, Unary)).Append(" = ");
                WriteWithHighp(text, binary.Left, "max(a1, -2147483647)");
                text.Append(" / ");
                Write(text, binary.Right, Multiplying + 1);
                break;
            case GlslBinaryExpression binary:
                // Assignments go from right to left, everything else from left to right.
                bool isAssignment = strength == Assigning;
                Write(text, binary.Left, isAssignment ? Unary : strength);
                text.Append(' ').Append(GlslWords.SignOf(binary.Sign)).Append(' ');
                Write(text, binary.Right, isAssignment ? strength : strength + 1);
                break;
            case GlslConditionalExpression choice:
                Write(text, choice.Condition, Choosing + 1);
                text.Append(" ? ");
                Write(text, choice.WhenTrue, Assigning);
                text.Append(" : ");
                Write(text, choice.WhenFalse, Assigning);
                break;
            case GlslSequenceExpression sequence:
                IReadOnlyList<GlslExpression> items = GlslPruner.ActiveItems(sequence);
                for (int i = 0; i < items.Count; i++)
                {
                    text.Append(i == 0 ? "" : ", ");
                    Write(text, items[i], Assigning);
                }

                break;
        }

        if (strength < weakest)
            text.Append(')');
    }

    /// <summary>
    /// Whether this divides whole numbers, and the result may not fit. That is so for the smallest one divided
    /// by -1. A processor ends the process for it. Mesa's drivers calculate constants with the processor, and
    /// the software driver everything. It takes -1 in place of 0, too, because dividing by 0 does the same.
    /// </summary>
    private static bool CanOverflow(GlslBinaryExpression binary)
    {
        static bool CanBe(GlslExpression number, params ReadOnlySpan<int> values) => number.Value is not { } value || value.Bits.ContainsAny(values);
        return binary.Sign is GlslTokenKind.Slash or GlslTokenKind.DivideAssign && binary.Left.Type.Basic == GlslBasicType.Int
            && CanBe(binary.Left, int.MinValue) && CanBe(binary.Right, 0, -1);
    }

    /// <summary>
    /// Changes a value a little. This becomes a function because its parameter is <c>highp</c>. The value can have
    /// fewer bits, and the numbers in the change would not fit into them.
    /// </summary>
    /// <param name="change">What to do with <c>a1</c>.</param>
    private void WriteWithHighp(StringBuilder text, GlslExpression value, string change)
    {
        string type = $"highp {value.Type}";
        text.Append(HelperFor(type, $"{type} a1", $"return {change};", [])).Append('(');
        Write(text, value, Assigning);
        text.Append(')');
    }

    private static int StrengthOf(GlslExpression expression) => expression switch
    {
        GlslSequenceExpression => Comma,
        GlslConditionalExpression => Choosing,
        GlslUnaryExpression { IsPostfix: false } => Unary,
        GlslBinaryExpression { Sign: var sign } => sign switch
        {
            GlslTokenKind.LogicalOr => 4,
            GlslTokenKind.LogicalXor => Excluding,
            GlslTokenKind.LogicalAnd => 6,
            GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo => 7,
            GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual => 8,
            GlslTokenKind.Plus or GlslTokenKind.Minus => 9,
            GlslTokenKind.Star or GlslTokenKind.Slash => Multiplying,
            _ => Assigning,
        },
        _ => Postfix,
    };

    private void WriteName(StringBuilder text, GlslVariable variable)
    {
        if (!variable.IsBuiltIn)
            text.Append(GlslNames.ForDriver(variable));
        else if (variable.Value is not null)
            WriteValue(text, variable.Value, Postfix);
        else
            text.Append(variable.Name switch
            {
                "gl_FragColor" => IsColorCopied ? "color" : "color0",
                "gl_FragData" => "colors",
                "gl_FragDepthEXT" => "gl_FragDepth",
                _ => variable.Name,
            });
    }

    /// <summary>Fields of <c>gl_DepthRange</c> keep their names.</summary>
    private static string NameOfField(GlslFieldExpression field) =>
        field.Operand.Type.Structure!.Name.StartsWith("gl_", StringComparison.Ordinal) ? field.Field : GlslNames.ForDriver(field.Field);

    /// <summary>
    /// The number of an element that exists, whatever the page's index comes to. A constant has been
    /// compared with the size already.
    /// </summary>
    private void WriteIndex(StringBuilder text, GlslIndexExpression expression)
    {
        if (expression.Index.Value is { } value)
        {
            text.Append(CultureInfo.InvariantCulture, $"{value.Int(0)}");
            return;
        }

        text.Append("clamp(");
        Write(text, expression.Index, Assigning);
        text.Append(CultureInfo.InvariantCulture, $", 0, {expression.Operand.Type.IndexCount - 1})");
    }

    // ---- values ------------------------------------------------------------------------------------

    private static void WriteValue(StringBuilder text, GlslConstant value, int weakest)
    {
        if (!value.Type.IsScalar)
            text.Append(value.Type).Append('(');
        for (int i = 0; i < value.Count; i++)
        {
            string number = value.Type.Basic switch
            {
                GlslBasicType.Float => NumberOf(value.Float(i)),
                GlslBasicType.Int => NumberOf(value.Int(i)),
                _ => value.Bool(i) ? "true" : "false",
            };
            bool needsParentheses = number[0] == '-' && value.Type.IsScalar && weakest > Choosing;
            text.Append(i == 0 ? "" : ", ").Append(needsParentheses ? $"({number})" : number);
        }

        if (!value.Type.IsScalar)
            text.Append(')');
    }

    private static string NumberOf(int value) => value == int.MinValue
        ? "(-2147483647 - 1)" // The number without its sign would be too large.
        : value.ToString(CultureInfo.InvariantCulture);

    private static string NumberOf(float value)
    {
        // There is no way to write down infinity, or what is not a number, but these are constant for every compiler.
        if (!float.IsFinite(value))
            return float.IsNaN(value) ? "(0.0 / 0.0)" : value > 0 ? "(1.0 / 0.0)" : "(-1.0 / 0.0)";
        string number = value.ToString("R", CultureInfo.InvariantCulture);
        return number.Contains('.', StringComparison.Ordinal) || number.Contains('E', StringComparison.Ordinal) ? number : number + ".0";
    }

    // ---- calls -------------------------------------------------------------------------------------

    /// <summary>Writes a call of a function or a constructor.</summary>
    /// <param name="needsValue">The call is part of an expression, so it has to have a value even if the
    /// function has none.</param>
    private void WriteCall(StringBuilder text, GlslCallExpression call, bool needsValue)
    {
        if ((call.Type.IsVoid && needsValue) || DividesCoordinates(call) || call.Arguments.Any(argument => argument.Type.ContainsSampler && HasOpenIndex(argument)))
            WriteHelperCall(text, call, needsValue);
        else
            WriteCall(text, call.IsConstructor ? NameOf(call.Type) : NameOfFunction(call), call.Arguments, ClampsCoordinates(call));
    }

    /// <param name="clampsSecond">The second argument has the coordinates for a texture, and they need a clamp.</param>
    private void WriteCall(StringBuilder text, string name, IReadOnlyList<GlslExpression> arguments, bool clampsSecond = false)
    {
        text.Append(name).Append('(');
        for (int i = 0; i < arguments.Count; i++)
        {
            text.Append(i == 0 ? "" : ", ");
            if (i == 1 && clampsSecond)
                WriteWithHighp(text, arguments[i], Clamped("a1"));
            else
                Write(text, arguments[i], Assigning);
        }

        text.Append(')');
    }

    /// <summary>
    /// A clamp gives one of its limits for what is not a number. These are so far away that nothing else changes.
    /// </summary>
    private static string Clamped(string coordinates) => $"clamp({coordinates}, -1e30, 1e30)";

    /// <summary>Whether this reads a texture, and the driver must not get everything as coordinates.</summary>
    private bool ClampsCoordinates(GlslCallExpression call) => _resources.ClampsCoordinates && call.Function is null && call.Arguments.Any(argument => argument.Type.IsSampler);

    /// <summary>
    /// Whether the coordinates are still to be divided by their last number. A driver that must not get everything
    /// gets the result, because the division can also give something that is not a number.
    /// </summary>
    private bool DividesCoordinates(GlslCallExpression call) => ClampsCoordinates(call) && call.Name.StartsWith("texture2DProj", StringComparison.Ordinal);

    /// <summary>GLSL ES 3.00 has fewer names for reading a texture, and they fit every kind of sampler (8.8).</summary>
    private static string NameOfFunction(GlslCallExpression call) => call.Function is not null ? GlslNames.ForDriver(call.Name) : call.Name switch
    {
        "texture2D" or "textureCube" => "texture",
        "texture2DProj" => "textureProj",
        "texture2DLod" or "textureCubeLod" or "texture2DLodEXT" or "textureCubeLodEXT" => "textureLod",
        "texture2DProjLod" or "texture2DProjLodEXT" => "textureProjLod",
        "texture2DGradEXT" or "textureCubeGradEXT" => "textureGrad",
        "texture2DProjGradEXT" => "textureProjGrad",
        _ => call.Name,
    };

    /// <summary>Whether an index on the way to a sampler is not constant.</summary>
    private static bool HasOpenIndex(GlslExpression sampler) => sampler switch
    {
        GlslIndexExpression index => index.Index.Value is null || HasOpenIndex(index.Operand),
        GlslFieldExpression field => HasOpenIndex(field.Operand),
        _ => false,
    };

    /// <summary>How many elements an array of samplers can give for an index that is not constant, or 1 without one.</summary>
    public static long BranchesFor(GlslExpression sampler, GlslResources resources) => sampler switch
    {
        GlslIndexExpression { Index.Value: null } index => ElementsFor(index, resources) * BranchesFor(index.Operand, resources),
        GlslIndexExpression index => BranchesFor(index.Operand, resources),
        GlslFieldExpression field => BranchesFor(field.Operand, resources),
        _ => 1,
    };

    /// <summary>Elements beyond what a program can use at all are not worth a branch.</summary>
    private static int ElementsFor(GlslIndexExpression index, GlslResources resources) =>
        Math.Min(index.Operand.Type.IndexCount, Math.Max(resources.CombinedTextureImageUnits, 1));

    /// <summary>
    /// Writes a call that cannot be written as it is, and a function that makes it instead. There are three
    /// reasons for this. An array of samplers needs a constant index (GLSL ES 3.00, 4.1.7.1), while WebGL 1
    /// also allows the counter of a loop. The function then has one call for each element. A function
    /// without a value cannot be part of an expression everywhere (5.9), so the new one gives <c>true</c>. And
    /// for some drivers, coordinates have to be divided first, which needs them twice.
    /// </summary>
    private void WriteHelperCall(StringBuilder text, GlslCallExpression call, bool needsValue)
    {
        var parameters = new List<string>();
        var passed = new List<GlslExpression>();
        var arguments = new List<string>();
        var counts = new List<int>();
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            GlslExpression argument = call.Arguments[i];
            if (argument.Type.ContainsSampler)
            {
                arguments.Add(PathTo(argument, parameters, passed, counts));
                continue;
            }

            GlslDirection direction = call.Function?.Parameters[i].Direction ?? GlslDirection.In;
            string precision = argument.Type.Basic is GlslBasicType.Float or GlslBasicType.Int ? "highp " : "";
            parameters.Add(Invariant($"{DirectionOf(direction)}{precision}{NameOf(argument.Type)} a{i}{SizeOf(argument.Type)}"));
            passed.Add(argument);
            bool isCoordinate = i == 1 && ClampsCoordinates(call);
            string divided = DividesCoordinates(call) ? argument.Type.Rows == 3 ? ".xy / a1.z" : ".xy / a1.w" : "";
            arguments.Add(isCoordinate ? Clamped("a1" + divided) : Invariant($"a{i}"));
        }

        string name = DividesCoordinates(call) ? NameOfFunction(call).Replace("Proj", "", StringComparison.Ordinal) : NameOfFunction(call);
        string made = $"{name}({string.Join(", ", arguments)})";
        string type = !call.Type.IsVoid ? (call.Type.Basic is GlslBasicType.Float or GlslBasicType.Int ? "highp " : "") + NameOf(call.Type) : needsValue ? "bool" : "void";
        string perform = !call.Type.IsVoid ? $"return {made};" : needsValue ? $"{made}; return true;" : $"{made}; return;";
        WriteCall(text, HelperFor(type, string.Join(", ", parameters), perform, counts), passed);
    }

    /// <summary>
    /// The way to a sampler from inside a helper. Uniforms can be reached from there, but parameters have
    /// to be handed on, and so do open indices. Those stand as <c>{0}</c>, <c>{1}</c> and so on in the result.
    /// </summary>
    private string PathTo(GlslExpression sampler, List<string> parameters, List<GlslExpression> passed, List<int> counts)
    {
        switch (sampler)
        {
            case GlslFieldExpression field:
                return $"{PathTo(field.Operand, parameters, passed, counts)}.{GlslNames.ForDriver(field.Field)}";
            case GlslIndexExpression { Index.Value: { } value } index:
                return Invariant($"{PathTo(index.Operand, parameters, passed, counts)}[{value.Int(0)}]");
            case GlslIndexExpression index:
                string path = PathTo(index.Operand, parameters, passed, counts);
                parameters.Add(Invariant($"highp int i{counts.Count}"));
                passed.Add(index.Index);
                counts.Add(ElementsFor(index, _resources));
                return Invariant($"{path}[{{{counts.Count - 1}}}]");
            default:
                GlslVariable variable = ((GlslNameExpression)sampler).Variable!;
                string name = GlslNames.ForDriver(variable);
                if (variable.Kind != GlslVariableKind.Uniform)
                {
                    parameters.Add(Declare(variable, name));
                    passed.Add(sampler);
                }

                return name;
        }
    }

    /// <summary>Finds a helper that does the same, or writes a new one.</summary>
    /// <param name="perform">What it does, with a place for each open index.</param>
    /// <param name="counts">How many values each open index can have.</param>
    private string HelperFor(string type, string parameters, string perform, List<int> counts)
    {
        string key = $"{type} {parameters} {perform}";
        if (_helpers.TryGetValue(key, out string? name))
            return name;

        name = $"call{MakeUpNumber()}";
        _helpers.Add(key, name);
        (StringBuilder text, int indent) = (_text, _indent);
        (_text, _indent) = (_shaderText, 0);
        WriteLine($"{type} {name}({parameters}) {{");
        _indent++;
        WriteCases(perform, counts, 0);
        _indent--;
        WriteLine("}");
        (_text, _indent) = (text, indent);
        return name;
    }

    /// <summary>One branch for each value of an index. The first and the last also take what lies outside.</summary>
    private void WriteCases(string perform, List<int> counts, int index)
    {
        if (index == counts.Count)
        {
            WriteLine(perform);
            return;
        }

        for (int value = 0; value < counts[index]; value++)
        {
            string chosen = perform.Replace(Invariant($"{{{index}}}"), value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            WriteLine(value == counts[index] - 1 ? "{" : Invariant($"if (i{index} <= {value}) {{"));
            _indent++;
            WriteCases(chosen, counts, index + 1);
            _indent--;
            WriteLine("}");
        }
    }
}
