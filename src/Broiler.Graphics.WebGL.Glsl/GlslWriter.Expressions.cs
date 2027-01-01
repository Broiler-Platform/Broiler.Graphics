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
    private const int Adding = 13;
    private const int Multiplying = 14;
    private const int Unary = 15;
    private const int Postfix = 16;

    /// <summary>Functions that this class had to make, by everything but their name.</summary>
    private readonly Dictionary<string, string> _helpers = new(StringComparer.Ordinal);

    private string Written(GlslExpression expression, int weakest = Assigning)
    {
        var text = new StringBuilder();
        Write(text, expression, weakest);
        return text.ToString();
    }

    /// <summary>
    /// Whether Mesa 25 can get this matrix wrong if it is constant. For a number, mat4x2 has it in the last column as well.
    /// If it is made from a matrix of another size, a 1 can be missing on its diagonal, or be at the wrong place.
    /// </summary>
    private static bool IsRiskyMatrix(GlslExpression expression) => expression is GlslCallExpression { Type: { IsMatrix: true } type, Arguments: [{ Type: var from }] }
        && (from.IsMatrix || (from.IsScalar && type is { Columns: 4, Rows: 2 }));

    /// <summary>Writes an expression that has a value.</summary>
    /// <param name="weakest">What binds weaker than this needs parentheses here.</param>
    /// <param name="isPlace">A function writes to this.</param>
    private void Write(StringBuilder text, GlslExpression expression, int weakest, bool isPlace = false)
    {
        _diagnostics.EnsureStack(expression);

        // The value has been calculated, so there is nothing left to do for the driver. Names of constants
        // stay, and so do constructors, because their numbers can be many.
        expression = GlslPruner.ActivePart(expression);
        bool staysAsItIs = expression is GlslNameExpression or GlslCallExpression { IsConstructor: true } && !IsRiskyMatrix(expression);
        if (expression.Value is { Type.IsPlain: true } value && !staysAsItIs)
        {
            WriteValue(text, value, weakest);
            return;
        }

        if (expression.HidesIndex && !isPlace && expression.Type.HasElements && !GlslArrayCopies.HasIndex(expression))
        {
            text.Append(CopyHelperFor(expression.Type)).Append('(');
            Write(text, expression, Assigning, isPlace: true);
            text.Append(')');
            return;
        }

        bool before = _hidesIndex;
        if (expression.HidesIndex)
            _hidesIndex = true;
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
                WriteField(text, field, copiesArray: field.Type.IsArray);
                break;
            case GlslLengthExpression length:
                Write(text, length.Operand, Postfix);
                text.Append(".length()");
                break;
            case GlslIndexExpression index:
                if (GlslPruner.ActivePart(index.Operand) is GlslFieldExpression list)
                    WriteField(text, list, copiesArray: false);
                else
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
                text.Append(binary.Sign is GlslTokenKind.Slash or GlslTokenKind.DivideAssign ? " / " : " % ");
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
        if (expression.HidesIndex)
            _hidesIndex = before;
    }

    /// <summary>The next index that is written has to be hidden from the driver (<see cref="GlslArrayCopies"/>). One on the way to an element is enough.</summary>
    private bool _hidesIndex;

    /// <summary>
    /// The array at the end of what is being written is copied as a whole, as in <c>a = list[i].values</c>. Mesa 25 ends the
    /// process for that if <c>i</c> is a variable with fewer bits than <c>highp</c>, and the numbers in the array have
    /// fewer as well.
    /// </summary>
    private bool _copiesArray;

    private void WriteField(StringBuilder text, GlslFieldExpression field, bool copiesArray)
    {
        bool before = _copiesArray;
        _copiesArray |= copiesArray;
        Write(text, field.Operand, Postfix);
        _copiesArray = before;
        text.Append('.').Append(field.Operand.Type.Structure is not null ? NameOfField(field) : field.Field);
    }

    /// <summary>
    /// Whether this divides whole numbers, and the result may not fit. That is so for the smallest one divided
    /// by -1. A processor ends the process for it, even if only the remainder is wanted. Mesa's drivers calculate
    /// constants with the processor, and the software driver everything. It takes -1 in place of 0, too, because dividing
    /// by 0 does the same.
    /// </summary>
    private static bool CanOverflow(GlslBinaryExpression binary)
    {
        static bool CanBe(GlslExpression number, params ReadOnlySpan<int> values) => number.Value is not { } value || value.Bits.ContainsAny(values);
        return binary.Sign is GlslTokenKind.Slash or GlslTokenKind.DivideAssign or GlslTokenKind.Percent or GlslTokenKind.RemainderAssign
            && binary.Left.Type.Basic == GlslBasicType.Int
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
            GlslTokenKind.Or => 7,
            GlslTokenKind.Xor => 8,
            GlslTokenKind.And => 9,
            GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo => 10,
            GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual => 11,
            GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight => 12,
            GlslTokenKind.Plus or GlslTokenKind.Minus => Adding,
            GlslTokenKind.Star or GlslTokenKind.Slash or GlslTokenKind.Percent => Multiplying,
            _ => Assigning,
        },
        _ => Postfix,
    };

    private void WriteName(StringBuilder text, GlslVariable variable)
    {
        if (!variable.IsBuiltIn)
            text.Append(NameOf(variable));
        else if (variable.Value is not null)
            WriteValue(text, variable.Value, Postfix);
        else
            text.Append(variable.Name switch
            {
                "gl_FragColor" => IsColorCopied ? "color" : "color0",
                "gl_FragData" => "colors",
                "gl_FragDepthEXT" or "gl_FragDepth" => variable.IsWritten ? "gl_FragDepth" : "depth",
                GlslBuiltIns.DrawNumberName => OwnUniform(DrawNumber),
                _ => variable.Name,
            });
    }

    private string NameOf(GlslVariable variable) => _newNames.GetValueOrDefault(variable) ?? GlslNames.ForDriver(variable);

    /// <summary>Fields of <c>gl_DepthRange</c> keep their names.</summary>
    private static string NameOfField(GlslFieldExpression field) =>
        field.Operand.Type.Structure!.Name.StartsWith("gl_", StringComparison.Ordinal) ? field.Field : GlslNames.ForDriver(field.Field);

    /// <summary>
    /// The number of an element that exists, whatever the page's index comes to. A constant has been
    /// compared with the size already.
    /// </summary>
    private void WriteIndex(StringBuilder text, GlslIndexExpression expression)
    {
        bool isHidden = _hidesIndex && !expression.Operand.Type.IsVector;
        _hidesIndex = false;
        if (expression.Index.Value is { } value)
        {
            int number = value.Int(0);
            text.Append(isHidden ? HiddenIndex(number == 0 ? "" : number.ToString(CultureInfo.InvariantCulture)) : number.ToString(CultureInfo.InvariantCulture));
            return;
        }

        bool copiesArray = _copiesArray;
        _copiesArray = false;
        string last = (expression.Operand.Type.IndexCount - 1).ToString(CultureInfo.InvariantCulture);
        (string start, string end) = expression.Index.Type.Basic == GlslBasicType.UInt ? ("min(", $", {last}u)") : ("clamp(", $", 0, {last})");
        if (copiesArray)
        {
            WriteWithHighp(text, expression.Index, $"{start}a1{end}");
        }
        else
        {
            text.Append(start);
            Write(text, expression.Index, Assigning);
            text.Append(end);
        }

        if (isHidden)
            text.Append(expression.Index.Type.Basic == GlslBasicType.UInt ? $" + uint({Zero()})" : $" + {Zero()}");
        _copiesArray = copiesArray;
    }

    /// <summary>An index that the driver does not know. An empty text is the first one.</summary>
    private string HiddenIndex(string number) => number.Length == 0 ? Zero() : $"{number} + {Zero()}";

    /// <summary>Finds or writes a function that copies something without the driver knowing that (<see cref="GlslArrayCopies"/>).</summary>
    private string CopyHelperFor(GlslType type)
    {
        string name = NameOf(type), precision = type.IsNumeric || type is { IsArray: true, Element.IsNumeric: true } ? "highp " : "";
        string copy;
        if (type.IsArray)
        {
            string size = SizeOf(type);
            copy = $"{precision}{name} a2{size}; for (int i = 0; i < {type.ArraySize}; i++) a2[i] = a1[{HiddenIndex("i")}]; return a2;";
        }
        else
        {
            IEnumerable<string> parts = type.IsMatrix
                ? Enumerable.Range(0, type.Columns).Select(column => $"a1[{HiddenIndex(column == 0 ? "" : column.ToString(CultureInfo.InvariantCulture))}]")
                : type.Structure!.Fields.Select(field => (Name: $"a1.{GlslNames.ForDriver(field.Name)}", field.Type)).Select(field => field.Type.HasElements ? $"{CopyHelperFor(field.Type)}({field.Name})" : field.Name);
            copy = $"return {name}({string.Join(", ", parts)});";
        }

        return HelperFor($"{precision}{name}{SizeOf(type)}", $"{precision}{name} a1{SizeOf(type)}", copy, []);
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
                GlslBasicType.UInt => value.UInt(i).ToString(CultureInfo.InvariantCulture) + "u",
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
            WriteCall(text, call.IsConstructor ? NameOf(call.Type) + SizeOf(call.Type) : NameOfFunction(call), call.Arguments, ClampsCoordinates(call), [.. call.Arguments.Where((_, i) => DirectionOf(call, i) != GlslDirection.In)]);
    }

    /// <summary>Whether the function that is called reads an argument, writes to it, or both.</summary>
    private static GlslDirection DirectionOf(GlslCallExpression call, int argument) => call.Function?.Parameters[argument].Direction ?? GlslDirection.In;

    /// <param name="clampsSecond">The second argument has the coordinates for a texture, and they need a clamp.</param>
    /// <param name="places">The arguments that the function writes to.</param>
    private void WriteCall(StringBuilder text, string name, IReadOnlyList<GlslExpression> arguments, bool clampsSecond, IReadOnlyList<GlslExpression> places)
    {
        text.Append(name).Append('(');
        for (int i = 0; i < arguments.Count; i++)
        {
            text.Append(i == 0 ? "" : ", ");
            if (i == 1 && clampsSecond)
                WriteWithHighp(text, arguments[i], Clamped("a1"));
            else
                Write(text, arguments[i], Assigning, isPlace: places.Contains(arguments[i]));
        }

        text.Append(')');
    }

    /// <summary>
    /// A clamp gives one of its limits for what is not a number. These are so far away that nothing else changes.
    /// </summary>
    private static string Clamped(string coordinates) => $"clamp({coordinates}, -1e30, 1e30)";

    /// <summary>
    /// Whether this reads a texture, and the driver must not get everything as coordinates. Whole numbers are not meant.
    /// Those come from <c>texelFetch</c> and <c>textureSize</c>.
    /// </summary>
    private bool ClampsCoordinates(GlslCallExpression call) =>
        _resources.ClampsCoordinates && call.Function is null && call.Arguments is [{ Type.IsSampler: true }, { Type.Basic: GlslBasicType.Float }, ..];

    /// <summary>
    /// Whether the coordinates are still to be divided by their last number. A driver that must not get everything
    /// gets the result, because the division can also give something that is not a number.
    /// </summary>
    private bool DividesCoordinates(GlslCallExpression call) => ClampsCoordinates(call) && call.Name.Contains("Proj", StringComparison.Ordinal);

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
        var places = new List<GlslExpression>();
        var arguments = new List<string>();
        var counts = new List<(int Values, string Suffix)>();
        for (int i = 0; i < call.Arguments.Count; i++)
        {
            GlslExpression argument = call.Arguments[i];
            if (argument.Type.ContainsSampler)
            {
                arguments.Add(PathTo(argument, parameters, passed, counts));
                continue;
            }

            // This has to be constant, and a parameter is not.
            if (argument.Value is { Type.IsWhole: true } offset && call.Function is null && call.Name.Contains("Offset", StringComparison.Ordinal))
            {
                var constant = new StringBuilder();
                WriteValue(constant, offset, Assigning);
                arguments.Add(constant.ToString());
                continue;
            }

            GlslDirection direction = DirectionOf(call, i);
            if (direction != GlslDirection.In)
                places.Add(argument);
            string precision = argument.Type.IsNumeric || argument.Type is { IsArray: true, Element.IsNumeric: true } ? "highp " : "";
            parameters.Add(Invariant($"{DirectionOf(direction)}{precision}{NameOf(argument.Type)} a{i}{SizeOf(argument.Type)}"));
            passed.Add(argument);
            bool isCoordinate = i == 1 && ClampsCoordinates(call);
            string divided = !DividesCoordinates(call) ? ""
                : argument.Type.Rows == 3 ? ".xy / a1.z"
                : call.Arguments[0].Type.Basic is GlslBasicType.Sampler2D or GlslBasicType.ISampler2D or GlslBasicType.USampler2D ? ".xy / a1.w" : ".xyz / a1.w";
            arguments.Add(isCoordinate ? Clamped("a1" + divided) : Invariant($"a{i}"));
        }

        string name = DividesCoordinates(call) ? NameOfFunction(call).Replace("Proj", "", StringComparison.Ordinal) : NameOfFunction(call);
        string made = $"{name}({string.Join(", ", arguments)})";
        string type = !call.Type.IsVoid ? (call.Type.Basic is GlslBasicType.Float or GlslBasicType.Int or GlslBasicType.UInt ? "highp " : "") + NameOf(call.Type) + SizeOf(call.Type)
            : needsValue ? "bool" : "void";
        string perform = !call.Type.IsVoid ? $"return {made};" : needsValue ? $"{made}; return true;" : $"{made}; return;";
        WriteCall(text, HelperFor(type, string.Join(", ", parameters), perform, counts), passed, clampsSecond: false, places);
    }

    /// <summary>
    /// The way to a sampler from inside a helper. Uniforms can be reached from there, but parameters have
    /// to be handed on, and so do open indices. Those stand as <c>{0}</c>, <c>{1}</c> and so on in the result.
    /// </summary>
    private string PathTo(GlslExpression sampler, List<string> parameters, List<GlslExpression> passed, List<(int Values, string Suffix)> counts)
    {
        switch (sampler)
        {
            case GlslFieldExpression field:
                return $"{PathTo(field.Operand, parameters, passed, counts)}.{GlslNames.ForDriver(field.Field)}";
            case GlslIndexExpression { Index.Value: { } value } index:
                return Invariant($"{PathTo(index.Operand, parameters, passed, counts)}[{value.Int(0)}]");
            case GlslIndexExpression index:
                string path = PathTo(index.Operand, parameters, passed, counts);
                parameters.Add(Invariant($"highp {index.Index.Type} i{counts.Count}"));
                passed.Add(index.Index);
                counts.Add((ElementsFor(index, _resources), index.Index.Type.Basic == GlslBasicType.UInt ? "u" : ""));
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
    /// <param name="counts">How many values each open index can have, and what stands after a number of its type.</param>
    private string HelperFor(string type, string parameters, string perform, List<(int Values, string Suffix)> counts)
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
    private void WriteCases(string perform, List<(int Values, string Suffix)> counts, int index)
    {
        if (index == counts.Count)
        {
            WriteLine(perform);
            return;
        }

        (int values, string suffix) = counts[index];
        for (int value = 0; value < values; value++)
        {
            string chosen = perform.Replace(Invariant($"{{{index}}}"), value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            WriteLine(value == values - 1 ? "{" : Invariant($"if (i{index} <= {value}{suffix}) {{"));
            _indent++;
            WriteCases(chosen, counts, index + 1);
            _indent--;
            WriteLine("}");
        }
    }
}
