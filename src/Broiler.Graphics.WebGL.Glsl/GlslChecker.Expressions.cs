using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslChecker
{
    /// <summary>The three ways to name the components of a vector. They cannot be mixed.</summary>
    private static readonly string[] ComponentNames = ["xyzw", "rgba", "stpq"];

    /// <summary>
    /// Works out the type of an expression, its value if it is constant, and what it is made from. If
    /// something is wrong, the type is <see cref="GlslType.Unknown"/> and there is a message.
    /// </summary>
    private void CheckExpression(GlslExpression expression)
    {
        _diagnostics.EnsureStack(expression);
        switch (expression)
        {
            case GlslLiteral literal: CheckLiteral(literal); break;
            case GlslNameExpression name: CheckVariableName(name); break;
            case GlslCallExpression call: CheckCall(call); break;
            case GlslIndexExpression index: CheckIndex(index); break;
            case GlslFieldExpression field: CheckField(field); break;
            case GlslUnaryExpression unary: CheckUnary(unary); break;
            case GlslBinaryExpression { Sign: >= GlslTokenKind.Assign and <= GlslTokenKind.XorAssign } assignment: CheckAssignment(assignment); break;
            case GlslBinaryExpression binary: CheckBinary(binary); break;
            case GlslConditionalExpression choice: CheckChoice(choice); break;
            case GlslSequenceExpression sequence: CheckSequence(sequence); break;
        }
    }

    /// <summary>
    /// Whether a value can go where something of <paramref name="type"/> is wanted, with a message if
    /// not. GLSL ES 1.00 converts nothing by itself, not even a whole number.
    /// </summary>
    private bool CheckFits(GlslType type, GlslExpression value, GlslNode place, string subject)
    {
        if (type.IsUnknown || value.Type.IsUnknown)
            return true;
        if (type != value.Type)
            Error(place, subject, $"needs a value of type '{type}' and got '{value.Type}'");
        else if (type.ContainsArray || type.ContainsSampler)
            Error(place, subject, "arrays and samplers, and structures that contain them, cannot be assigned");
        else
            return true;
        return false;
    }

    /// <summary>Counts numbers that are about to be calculated, so that a shader cannot ask for billions of them.</summary>
    private void CountConstants(long components, GlslNode place)
    {
        _constantComponents += components;
        if (_constantComponents > _limits.ConstantComponents)
            throw Stop(place.Position, "", "constants of this shader are too large");
    }

    // ---- operands ----------------------------------------------------------------------------------

    private void CheckLiteral(GlslLiteral literal)
    {
        switch (literal.Kind)
        {
            case GlslTokenKind.IntegerLiteral:
                if (!GlslNumbers.TryReadInteger(literal.Text, out uint whole))
                {
                    _diagnostics.Warning(literal.Position, literal.Text, "number needs more than 32 bits");
                    whole = uint.MaxValue;
                }

                literal.Value = GlslConstant.From(unchecked((int)whole));
                break;
            case GlslTokenKind.FloatLiteral:
                float number = float.Parse(literal.Text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture);
                if (float.IsInfinity(number))
                    _diagnostics.Warning(literal.Position, literal.Text, "number is too large");
                literal.Value = GlslConstant.From(number);
                break;
            default:
                literal.Value = GlslConstant.From(literal.Kind == GlslTokenKind.True);
                break;
        }

        literal.Type = literal.Value.Type;
    }

    private void CheckVariableName(GlslNameExpression name)
    {
        GlslSymbol? symbol = _scopes.Find(name.Name);
        if (symbol is not GlslVariable variable)
        {
            Error(name, name.Name, symbol is null ? "name is not declared" : symbol is GlslStructure ? "is a type and not a value" : "is a function and not a value");
            return;
        }

        CheckExtension(variable.Extension, name);
        if (name.Name is "gl_FragColor" or "gl_FragData")
            CheckOutputs(name);
        variable.IsStaticallyUsed = true;
        name.Variable = variable;
        name.Type = variable.Type;
        name.Value = variable.Value;
        name.Sources = variable.Kind switch
        {
            GlslVariableKind.Constant => GlslSources.None,
            GlslVariableKind.Uniform => GlslSources.Global,
            GlslVariableKind.Ordinary when variable.IsGlobal => GlslSources.Global,
            GlslVariableKind.Ordinary when variable.IsLoopIndex => GlslSources.LoopIndex,
            _ => GlslSources.Other,
        };
    }

    /// <summary>What an extension brings can only be used if the shader has asked for it too.</summary>
    private void CheckExtension(GlslExtensions extension, GlslNode place)
    {
        if (extension != GlslExtensions.None && _shader.Extensions[extension] == GlslExtensionBehavior.Disable)
        {
            string name = GlslExtensionSet.NameOf(extension);
            Error(place, name, $"extension is not enabled; put \"#extension {name} : enable\" at the top");
        }
    }

    /// <summary>A shader decides for one of the two outputs, even if a branch is never taken (GLSL ES 1.00, 7.2).</summary>
    private void CheckOutputs(GlslNameExpression name)
    {
        _output ??= name.Name;
        if (_output.Length > 0 && _output != name.Name)
        {
            Error(name, name.Name, $"cannot be used together with '{_output}'");
            _output = "";
        }
    }

    private void CheckIndex(GlslIndexExpression expression)
    {
        CheckExpression(expression.Operand);
        CheckExpression(expression.Index);
        GlslType type = expression.Operand.Type;
        GlslExpression index = expression.Index;
        expression.Sources = expression.Operand.Sources | index.Sources;
        if (type.IsUnknown)
            return;
        if (type.IndexCount == 0)
        {
            Error(expression, "[]", $"only arrays, matrices and vectors have elements, and not '{type}'");
            return;
        }

        expression.Type = type.Element;
        if (index.Type.IsUnknown)
            return;
        if (index.Type != GlslType.Int)
        {
            Error(expression, "[]", $"an index has to be of type 'int' and not '{index.Type}'");
        }
        else if (index.Value is null)
        {
            if ((index.Sources & ~GlslSources.LoopIndex) != 0 && !IsFreelyIndexed(expression.Operand))
                Error(expression, "[]", "WebGL 1 only allows an index made of constants and counters of loops here");
        }
        else if (index.Value.Int(0) < 0 || index.Value.Int(0) >= type.IndexCount)
        {
            Error(expression, "[]", string.Create(CultureInfo.InvariantCulture, $"index {index.Value.Int(0)} is outside of '{type}'"));
        }
        else
        {
            if (index.Value.Int(0) > 0 && expression.Operand is GlslNameExpression { Name: "gl_FragData" })
                CheckExtension(GlslExtensions.DrawBuffers, expression);
            if (expression.Operand.Value is { } value)
            {
                CountConstants(type.Element.Size, expression);
                expression.Value = value.Part(type.Element, (int)(index.Value.Int(0) * type.Element.Size));
            }
        }
    }

    /// <summary>Only the uniforms of a vertex shader can take any index (GLSL ES 1.00, Appendix A, 5).</summary>
    private bool IsFreelyIndexed(GlslExpression operand)
    {
        while (true)
        {
            switch (operand)
            {
                case GlslIndexExpression index: operand = index.Operand; break;
                case GlslFieldExpression field: operand = field.Operand; break;
                default: return _stage == GlslStage.Vertex && operand is GlslNameExpression { Variable.Kind: GlslVariableKind.Uniform };
            }
        }
    }

    private void CheckField(GlslFieldExpression expression)
    {
        CheckExpression(expression.Operand);
        GlslType type = expression.Operand.Type;
        expression.Sources = expression.Operand.Sources;
        if (type.IsUnknown)
            return;
        if (type.IsStructure)
        {
            if (type.Structure!.Find(expression.Field) is not { } field)
            {
                Error(expression, expression.Field, $"structure '{type}' has no field of this name");
                return;
            }

            expression.Type = field.Type;
            if (expression.Operand.Value is { } value)
            {
                CountConstants(field.Type.Size, expression);
                expression.Value = value.Part(field.Type, (int)field.Offset);
            }
        }
        else if (type.IsVector)
        {
            CheckComponents(expression, type);
        }
        else
        {
            Error(expression, expression.Field, $"only structures and vectors have fields, and not '{type}'");
        }
    }

    /// <summary>Takes components out of a vector: <c>v.x</c>, <c>v.bgr</c>, <c>v.xxxx</c> (GLSL ES 1.00, 5.5).</summary>
    private void CheckComponents(GlslFieldExpression expression, GlslType type)
    {
        string field = expression.Field;
        string? names = Array.Find(ComponentNames, names => names.Contains(field[0], StringComparison.Ordinal));
        if (names is null || field.Length > 4 || !field.All(names.Contains))
        {
            Error(expression, field, "are no components; there are xyzw, rgba and stpq, up to four at a time and not mixed");
            return;
        }

        if (field.Any(name => names.IndexOf(name, StringComparison.Ordinal) >= type.Rows))
        {
            Error(expression, field, $"'{type}' has only {type.Rows} components");
            return;
        }

        expression.Type = GlslType.Vector(type.Basic, field.Length);
        if (expression.Operand.Value is { } value)
        {
            CountConstants(field.Length, expression);
            expression.Value = new GlslConstant(expression.Type, [.. field.Select(name => value.Int(names.IndexOf(name, StringComparison.Ordinal)))]);
        }
    }

    // ---- operators ---------------------------------------------------------------------------------

    private void CheckUnary(GlslUnaryExpression expression)
    {
        CheckExpression(expression.Operand);
        GlslType type = expression.Operand.Type;
        bool changes = expression.Sign is GlslTokenKind.Increment or GlslTokenKind.Decrement;
        expression.Sources = expression.Operand.Sources | (changes ? GlslSources.Other : GlslSources.None);

        // The parser has reported the one sign that the language keeps for later.
        if (type.IsUnknown || expression.Sign == GlslTokenKind.Tilde)
            return;
        if (expression.Sign == GlslTokenKind.Not ? type != GlslType.Bool : !type.IsNumeric)
        {
            Error(expression, GlslWords.SignOf(expression.Sign), $"cannot be applied to '{type}'");
            return;
        }

        expression.Type = type;
        if (changes)
        {
            CheckWritable(expression.Operand, expression, GlslWords.SignOf(expression.Sign));
        }
        else if (expression.Operand.Value is { } value)
        {
            CountConstants(type.Size, expression);
            expression.Value = GlslArithmetic.Apply(expression.Sign, value);
        }
    }

    private void CheckBinary(GlslBinaryExpression expression)
    {
        CheckExpression(expression.Left);
        CheckExpression(expression.Right);
        GlslType left = expression.Left.Type;
        GlslType right = expression.Right.Type;
        expression.Sources = expression.Left.Sources | expression.Right.Sources;
        if (left.IsUnknown || right.IsUnknown || IsReserved(expression.Sign))
            return;
        if (ResultOf(expression.Sign, left, right) is not { } type)
        {
            Error(expression, GlslWords.SignOf(expression.Sign), $"cannot be applied to '{left}' and '{right}'");
            return;
        }

        expression.Type = type;
        if (expression.Left.Value is { } leftValue && expression.Right.Value is { } rightValue)
        {
            CountConstants(Math.Max(type.Size, left.Size), expression);
            expression.Value = GlslArithmetic.Apply(expression.Sign, type, leftValue, rightValue);
        }
    }

    private void CheckAssignment(GlslBinaryExpression expression)
    {
        CheckExpression(expression.Left);
        CheckExpression(expression.Right);
        GlslType left = expression.Left.Type;
        GlslType right = expression.Right.Type;
        expression.Sources = expression.Left.Sources | expression.Right.Sources | GlslSources.Other;
        string sign = GlslWords.SignOf(expression.Sign);
        CheckWritable(expression.Left, expression, sign);
        if (left.IsUnknown || right.IsUnknown)
            return;

        GlslTokenKind? calculation = expression.Sign switch
        {
            GlslTokenKind.AddAssign => GlslTokenKind.Plus,
            GlslTokenKind.SubtractAssign => GlslTokenKind.Minus,
            GlslTokenKind.MultiplyAssign => GlslTokenKind.Star,
            GlslTokenKind.DivideAssign => GlslTokenKind.Slash,
            _ => null,
        };
        if (expression.Sign == GlslTokenKind.Assign)
        {
            if (CheckFits(left, expression.Right, expression, sign))
                expression.Type = left;
        }
        else if (calculation is not null)
        {
            // For the others, such as %=, the parser has said that they are kept for later versions.
            if (ResultOf(calculation.Value, left, right) == left)
                expression.Type = left;
            else
                Error(expression, sign, $"cannot be applied to '{left}' and '{right}'");
        }
    }

    /// <summary>Operators that GLSL ES 1.00 lists but does not have. The parser has reported them.</summary>
    private static bool IsReserved(GlslTokenKind sign) => sign is GlslTokenKind.Percent or GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight
        or GlslTokenKind.And or GlslTokenKind.Or or GlslTokenKind.Xor;

    /// <summary>The type that an operator gives, or null if it does not take these operands (GLSL ES 1.00, 5.9).</summary>
    private static GlslType? ResultOf(GlslTokenKind sign, GlslType left, GlslType right)
    {
        switch (sign)
        {
            case GlslTokenKind.LogicalAnd or GlslTokenKind.LogicalOr or GlslTokenKind.LogicalXor:
                return left == GlslType.Bool && right == GlslType.Bool ? GlslType.Bool : null;
            case GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo:
                return left == right && !left.IsVoid && !left.ContainsArray && !left.ContainsSampler ? GlslType.Bool : null;
            case GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual:
                return left == right && left.IsScalar && left.IsNumeric ? GlslType.Bool : null;
        }

        if (!left.IsNumeric || !right.IsNumeric || left.Basic != right.Basic)
            return null;
        if (left == right || right.IsScalar)
            return left;
        if (left.IsScalar)
            return right;
        if (sign == GlslTokenKind.Star && left.IsMatrix && right.IsVector && left.Columns == right.Rows)
            return GlslType.Vector(left.Basic, left.Rows);
        if (sign == GlslTokenKind.Star && left.IsVector && right.IsMatrix && left.Rows == right.Rows)
            return GlslType.Vector(left.Basic, right.Columns);
        return null;
    }

    private void CheckChoice(GlslConditionalExpression expression)
    {
        CheckCondition(expression.Condition);
        CheckExpression(expression.WhenTrue);
        CheckExpression(expression.WhenFalse);
        GlslType type = expression.WhenTrue.Type;
        GlslType other = expression.WhenFalse.Type;
        expression.Sources = expression.Condition.Sources | expression.WhenTrue.Sources | expression.WhenFalse.Sources;
        if (type.IsUnknown || other.IsUnknown)
            return;
        if (type != other)
        {
            Error(expression, "?:", $"both values have to be of the same type, and not '{type}' and '{other}'");
        }
        else if (!type.IsPlain && !type.IsVoid)
        {
            Error(expression, "?:", $"cannot choose between values of type '{type}'");
        }
        else
        {
            expression.Type = type;
            if (expression.Condition.Value is { } condition && expression.WhenTrue.Value is { } whenTrue && expression.WhenFalse.Value is { } whenFalse && condition.Type == GlslType.Bool)
                expression.Value = condition.Bool(0) ? whenTrue : whenFalse;
        }
    }

    private void CheckSequence(GlslSequenceExpression expression)
    {
        foreach (GlslExpression item in expression.Items)
        {
            CheckExpression(item);
            expression.Sources |= item.Sources;

            // Neither can be an operand (GLSL ES 1.00, 4.1.7 and 5.9). Browsers let this pass.
            if (item.Type.IsArray || item.Type.ContainsSampler)
            {
                Error(item, ",", $"'{item.Type}' cannot be part of an expression with commas");
                return;
            }
        }

        GlslExpression last = expression.Items[^1];
        expression.Type = last.Type;
        if (expression.Items.All(item => item.Value is not null))
            expression.Value = last.Value;
    }

    /// <summary>Checks that something can be written to: a variable or a part of one (GLSL ES 1.00, 5.8).</summary>
    /// <param name="place">What writes to it.</param>
    private void CheckWritable(GlslExpression target, GlslNode place, string sign)
    {
        while (true)
        {
            switch (target)
            {
                case GlslIndexExpression index:
                    target = index.Operand;
                    break;
                case GlslFieldExpression field:
                    if (field.Operand.Type.IsVector && field.Field.Distinct().Count() < field.Field.Length)
                    {
                        Error(place, sign, $"cannot write to '{field.Field}', where a component comes twice");
                        return;
                    }

                    target = field.Operand;
                    break;
                case GlslNameExpression { Variable: { } variable }:
                    if (WhyReadOnly(variable) is { } reason)
                        Error(place, sign, $"cannot write to '{variable.Name}', because {reason}");
                    return;
                default:
                    // Without a type, there is a message about it already.
                    if (!target.Type.IsUnknown)
                        Error(place, sign, "can only write to a variable or a part of one");
                    return;
            }
        }
    }

    private string? WhyReadOnly(GlslVariable variable) => variable.Kind switch
    {
        _ when variable.IsLoopIndex => "it counts the loop that is running",
        GlslVariableKind.Constant or GlslVariableKind.ConstantParameter => "it is constant",
        GlslVariableKind.Attribute => "it is an attribute",
        GlslVariableKind.Uniform => "it is a uniform",
        GlslVariableKind.Varying when _stage == GlslStage.Fragment => "a fragment shader can only read a varying",
        GlslVariableKind.BuiltInInput => "a shader can only read it",
        _ => null,
    };

    // ---- calls -------------------------------------------------------------------------------------

    private void CheckCall(GlslCallExpression call)
    {
        bool isKnown = true;
        foreach (GlslExpression argument in call.Arguments)
        {
            CheckExpression(argument);
            call.Sources |= argument.Sources;
            isKnown &= !argument.Type.IsUnknown;
        }

        if (call.Callee != GlslTokenKind.Identifier)
        {
            CheckConstructor(call, GlslType.Of(call.Callee), isKnown);
            return;
        }

        GlslSymbol? symbol = _scopes.Find(call.Name);
        if (symbol is GlslStructure structure)
            CheckConstructor(call, new GlslType(GlslBasicType.Structure, Structure: structure), isKnown);
        else if (symbol is GlslVariable)
            Error(call, call.Name, "is a variable and cannot be called");
        else if (isKnown)
            CheckFunctionCall(call, symbol as GlslFunctionName);
    }

    private void CheckFunctionCall(GlslCallExpression call, GlslFunctionName? name)
    {
        var signature = new GlslSignature(call.Name, [.. call.Arguments.Select(argument => argument.Type)]);
        if (_functions.TryGetValue(signature, out GlslFunction? function))
        {
            call.Function = function;
            call.Type = function.ReturnType;
            call.Sources = GlslSources.Other;
            _function?.Calls.Add((function, call.Position));
            for (int i = 0; i < call.Arguments.Count; i++)
            {
                if (function.Parameters[i].Direction != GlslDirection.In)
                    CheckWritable(call.Arguments[i], call, call.Name);
            }
        }
        else if (GlslBuiltIns.Find(signature, _stage, _shader.Extensions.Available) is { } builtIn)
        {
            CheckExtension(builtIn.Extension, call);
            call.Type = builtIn.ReturnType;

            // What a texture holds is not known in advance.
            if (call.Arguments.Any(argument => argument.Type.IsSampler))
                call.Sources |= GlslSources.Other;
            if (builtIn.Evaluate is not null && ValuesOf(call.Arguments) is { } values)
                call.Value = builtIn.Evaluate(values);
        }
        else if (name is not { HasUnknownTypes: true })
        {
            Error(call, call.Name, $"there is no function {signature}");
        }
    }

    /// <summary>Checks what makes a value from others: <c>vec4(position, 1.0)</c>, <c>Light(color, 0.5)</c> (GLSL ES 1.00, 5.4).</summary>
    private void CheckConstructor(GlslCallExpression call, GlslType type, bool isKnown)
    {
        // The type would be clear even with a wrong argument, but not whether the value is constant.
        if (!isKnown || type.Structure is { ContainsUnknown: true })
            return;
        call.IsConstructor = true;
        call.Type = type;
        if ((type.IsStructure ? ProblemWithFields(type, call.Arguments) : ProblemWithComponents(type, call.Arguments)) is { } problem)
        {
            Error(call, call.Name, problem);
            return;
        }

        if (ValuesOf(call.Arguments) is { } values)
        {
            CountConstants(type.Size, call);
            call.Value = type.IsStructure ? GlslArithmetic.ConstructStructure(type, values) : GlslArithmetic.Construct(type, values);
        }
    }

    private static string? ProblemWithFields(GlslType type, IReadOnlyList<GlslExpression> arguments)
    {
        IReadOnlyList<GlslField> fields = type.Structure!.Fields;
        if (type.ContainsSampler)
            return "cannot make a structure that contains a sampler";
        if (arguments.Count != fields.Count)
            return string.Create(CultureInfo.InvariantCulture, $"needs {fields.Count} values, one for each field, and got {arguments.Count}");
        for (int i = 0; i < arguments.Count; i++)
        {
            if (arguments[i].Type != fields[i].Type)
                return $"field '{fields[i].Name}' needs a value of type '{fields[i].Type}' and got '{arguments[i].Type}'";
        }

        return null;
    }

    private static string? ProblemWithComponents(GlslType type, IReadOnlyList<GlslExpression> arguments)
    {
        if (arguments.Count == 0)
            return "needs at least one value";
        long filled = 0;
        foreach (GlslExpression argument in arguments)
        {
            if (!argument.Type.IsPlain)
                return $"cannot be made from '{argument.Type}'";
            if (type.IsMatrix && argument.Type.IsMatrix)
                return arguments.Count == 1 ? null : "a matrix can only be made from another one if there is nothing else";
            if (filled >= type.Size)
                return "has more values than it can take";
            filled += argument.Type.Size;
        }

        // One number is enough for everything.
        return filled >= type.Size || (arguments.Count == 1 && filled == 1)
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"needs {type.Size} numbers and got only {filled}");
    }

    private static GlslConstant[]? ValuesOf(IReadOnlyList<GlslExpression> arguments)
    {
        var values = new GlslConstant[arguments.Count];
        for (int i = 0; i < values.Length; i++)
        {
            if (arguments[i].Value is not { } value)
                return null;
            values[i] = value;
        }

        return values;
    }
}
