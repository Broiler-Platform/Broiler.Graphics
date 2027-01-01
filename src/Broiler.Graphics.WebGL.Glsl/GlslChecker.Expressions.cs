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
            case GlslLengthExpression length: CheckLength(length); break;
            case GlslUnaryExpression unary: CheckUnary(unary); break;
            case GlslBinaryExpression { Sign: >= GlslTokenKind.Assign and <= GlslTokenKind.XorAssign } assignment: CheckAssignment(assignment); break;
            case GlslBinaryExpression binary: CheckBinary(binary); break;
            case GlslConditionalExpression choice: CheckChoice(choice); break;
            case GlslSequenceExpression sequence: CheckSequence(sequence); break;
        }
    }

    /// <summary>
    /// Whether a value can go where something of <paramref name="type"/> is wanted, with a message if
    /// not. GLSL ES converts nothing by itself, not even a whole number.
    /// </summary>
    private bool CheckFits(GlslType type, GlslExpression value, GlslNode place, string subject)
    {
        if (type.IsUnknown || value.Type.IsUnknown)
            return true;
        if (type != value.Type)
            Error(place, subject, $"needs a value of type '{type}' and got '{value.Type}'");
        else if (type.ContainsSampler || type.IsBlock || (type.ContainsArray && !IsEs300))
            Error(place, subject, IsEs300 ? "samplers and structures that contain them cannot be assigned" : "arrays and samplers, and structures that contain them, cannot be assigned");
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
                    // This is an error in GLSL ES 3.00 (4.1.3), and the specification of GLSL ES 1.00 does not say.
                    if (IsEs300)
                        Error(literal, literal.Text, "number needs more than 32 bits");
                    else
                        _diagnostics.Warning(literal.Position, literal.Text, "number needs more than 32 bits");
                    whole = uint.MaxValue;
                }

                literal.Value = literal.Text[^1] is 'u' or 'U' ? GlslConstant.From(whole) : GlslConstant.From(unchecked((int)whole));
                break;
            case GlslTokenKind.FloatLiteral:
                float number = float.Parse(literal.Text.AsSpan().TrimEnd("fF"), NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture);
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
            Error(name, name.Name, symbol switch
            {
                null => "name is not declared",
                GlslStructure => "is a type and not a value",
                GlslBlockName => "is what the page calls a block of uniforms, and not a value",
                _ => "is a function and not a value",
            });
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
        if (!index.Type.IsScalar || !index.Type.IsWhole || (!IsEs300 && index.Type != GlslType.Int))
        {
            Error(expression, "[]", $"an index has to be of type 'int'{(IsEs300 ? " or 'uint'" : "")} and not '{index.Type}'");
        }
        else if (index.Value is null)
        {
            if (ProblemWithOpenIndex(expression) is { } problem)
                Error(expression, "[]", problem);
        }
        else if (index.Value.UInt(0) >= (uint)type.IndexCount)
        {
            string number = index.Type == GlslType.Int ? index.Value.Int(0).ToString(CultureInfo.InvariantCulture) : index.Value.UInt(0).ToString(CultureInfo.InvariantCulture);
            Error(expression, "[]", $"index {number} is outside of '{type}'");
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

    /// <summary>Why an index has to be constant, or null if it does not have to be.</summary>
    private string? ProblemWithOpenIndex(GlslIndexExpression expression)
    {
        if (!IsEs300)
        {
            return _resources.IsWebGL2 && expression.Operand is GlslNameExpression { Name: "gl_FragData" } ? "WebGL 2 only allows a constant 0 here"
                : (expression.Index.Sources & ~GlslSources.LoopIndex) != 0 && !IsFreelyIndexed(expression.Operand)
                ? "WebGL 1 only allows an index made of constants and counters of loops here"
                : null;
        }

        // GLSL ES 3.00, 4.1.7.1, 4.3.6 and 4.3.7.
        GlslType type = expression.Operand.Type;
        return type.IsSampler ? "an array of samplers needs a constant index"
            : type.IsBlock ? "an array of blocks needs a constant index"
            : type.IsArray && expression.Operand is GlslNameExpression { Variable.Kind: GlslVariableKind.Output } ? "an array of outputs needs a constant index"
            : null;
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
        if (type.IsStructure || (type.IsBlock && !type.IsArray))
        {
            if (type.Structure!.Find(expression.Field) is not { } field)
            {
                Error(expression, expression.Field, $"{(type.IsBlock ? "block" : "structure")} '{type.Structure.Name}' has no field of this name");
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

    /// <summary>
    /// The size of an array is constant, whatever is in it. But if it takes a call to get the array, that has to happen
    /// (GLSL ES 3.00, 4.1.9).
    /// </summary>
    private void CheckLength(GlslLengthExpression expression)
    {
        CheckExpression(expression.Operand);
        GlslType type = expression.Operand.Type;
        expression.Sources = expression.Operand.Sources;
        if (type.IsUnknown)
            return;
        if (!type.IsArray)
        {
            Error(expression, "length", $"only an array has this method, and not '{type}'");
            return;
        }

        expression.Type = GlslType.Int;
        if (!GlslPruner.HasEffects(expression.Operand))
            expression.Value = GlslConstant.From(type.ArraySize);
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

        // The parser has reported the one sign that GLSL ES 1.00 keeps for later.
        if (type.IsUnknown || (expression.Sign == GlslTokenKind.Tilde && !IsEs300))
            return;
        bool fits = expression.Sign switch
        {
            GlslTokenKind.Not => type == GlslType.Bool,
            GlslTokenKind.Tilde => type.IsWhole,
            _ => type.IsNumeric,
        };
        if (!fits)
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
        if (left.IsUnknown || right.IsUnknown || (!IsEs300 && IsForWholeNumbers(expression.Sign)))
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
            GlslTokenKind.Assign => null,
            _ when !IsEs300 => null,
            GlslTokenKind.RemainderAssign => GlslTokenKind.Percent,
            GlslTokenKind.ShiftLeftAssign => GlslTokenKind.ShiftLeft,
            GlslTokenKind.ShiftRightAssign => GlslTokenKind.ShiftRight,
            GlslTokenKind.AndAssign => GlslTokenKind.And,
            GlslTokenKind.OrAssign => GlslTokenKind.Or,
            _ => GlslTokenKind.Xor,
        };
        if (expression.Sign == GlslTokenKind.Assign)
        {
            if (CheckFits(left, expression.Right, expression, sign))
                expression.Type = left;
        }
        else if (calculation is not null)
        {
            // In GLSL ES 1.00, the parser has said about the others, such as %=, that they are kept for later versions.
            if (ResultOf(calculation.Value, left, right) == left)
                expression.Type = left;
            else
                Error(expression, sign, $"cannot be applied to '{left}' and '{right}'");
        }
    }

    /// <summary>Operators that GLSL ES 1.00 lists but does not have. There, the parser has reported them.</summary>
    private static bool IsForWholeNumbers(GlslTokenKind sign) => sign is GlslTokenKind.Percent or GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight
        or GlslTokenKind.And or GlslTokenKind.Or or GlslTokenKind.Xor;

    /// <summary>The type that an operator gives, or null if it does not take these operands (GLSL ES 1.00 and 3.00, 5.9).</summary>
    private GlslType? ResultOf(GlslTokenKind sign, GlslType left, GlslType right)
    {
        switch (sign)
        {
            case GlslTokenKind.LogicalAnd or GlslTokenKind.LogicalOr or GlslTokenKind.LogicalXor:
                return left == GlslType.Bool && right == GlslType.Bool ? GlslType.Bool : null;
            case GlslTokenKind.EqualTo or GlslTokenKind.NotEqualTo:
                return left == right && !left.IsVoid && !left.IsBlock && !left.ContainsSampler && (IsEs300 || !left.ContainsArray) ? GlslType.Bool : null;
            case GlslTokenKind.Less or GlslTokenKind.Greater or GlslTokenKind.LessOrEqual or GlslTokenKind.GreaterOrEqual:
                return left == right && left.IsScalar && left.IsNumeric ? GlslType.Bool : null;
            case GlslTokenKind.ShiftLeft or GlslTokenKind.ShiftRight:
                // One side can have a sign while the other has none.
                return left.IsWhole && right.IsWhole && (right.IsScalar || left.Rows == right.Rows) ? left : null;
            case var _ when IsForWholeNumbers(sign) && !(left.IsWhole && right.IsWhole):
                return null;
        }

        if (!left.IsNumeric || !right.IsNumeric || left.Basic != right.Basic)
            return null;
        bool multipliesAsMatrices = sign == GlslTokenKind.Star && left.IsMatrix && right.IsMatrix;
        if ((left == right && !multipliesAsMatrices) || right.IsScalar)
            return left;
        if (left.IsScalar)
            return right;
        if (sign == GlslTokenKind.Star && left.IsMatrix && right.IsVector && left.Columns == right.Rows)
            return GlslType.Vector(left.Basic, left.Rows);
        if (sign == GlslTokenKind.Star && left.IsVector && right.IsMatrix && left.Rows == right.Rows)
            return GlslType.Vector(left.Basic, right.Columns);
        if (sign == GlslTokenKind.Star && left.IsMatrix && right.IsMatrix && left.Columns == right.Rows)
            return GlslType.Matrix(right.Columns, left.Rows);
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
        else if (!CanBeChosen(type))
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

    /// <summary>GLSL ES 3.00 leaves it to drivers whether void or arrays can be chosen, so WebGL forbids both (2.0, 6.26).</summary>
    private bool CanBeChosen(GlslType type) => type.IsPlain || (IsEs300
        ? type.IsStructure && !type.ContainsArray && !type.ContainsSampler
        : type.IsVoid);

    private void CheckSequence(GlslSequenceExpression expression)
    {
        foreach (GlslExpression item in expression.Items)
        {
            CheckExpression(item);
            expression.Sources |= item.Sources;

            // Arrays and samplers cannot be operands (GLSL ES 1.00, 4.1.7 and 5.9; GLSL ES 3.00, 4.1.7). Browsers let
            // some of this pass. In GLSL ES 3.00, WebGL also forbids void here and structures with an array (2.0, 6.26).
            if (item.Type.IsArray || item.Type.ContainsSampler || (IsEs300 && (item.Type.ContainsArray || item.Type.IsVoid || item.Type.IsBlock)))
            {
                Error(item, ",", $"'{item.Type}' cannot be part of an expression with commas");
                return;
            }
        }

        GlslExpression last = expression.Items[^1];
        expression.Type = last.Type;

        // In GLSL ES 3.00, commas do not make a constant expression (4.3.3).
        if (!IsEs300 && expression.Items.All(item => item.Value is not null))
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
                    variable.IsWritten = true;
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
        GlslVariableKind.Ordinary when variable.Type.ContainsSampler => "it is a sampler",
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

        GlslSymbol? symbol = call.Callee == GlslTokenKind.Identifier ? _scopes.Find(call.Name) : null;
        if (call.Callee != GlslTokenKind.Identifier)
            CheckConstructor(call, GlslType.Of(call.Callee), isKnown);
        else if (symbol is GlslStructure structure)
            CheckConstructor(call, new GlslType(GlslBasicType.Structure, Structure: structure), isKnown);
        else if (symbol is GlslVariable or GlslBlockName || call.Array is not null)
            Error(call, call.Name, symbol is GlslVariable ? "is a variable and cannot be called" : call.Array is null ? "cannot be called" : "is not a type here");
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
        else if (GlslBuiltIns.Find(signature, _stage, _shader.Version, _shader.Extensions.Available) is { } builtIn)
        {
            CheckExtension(builtIn.Extension, call);
            call.Type = builtIn.ReturnType;
            if (builtIn.OffsetArgument >= 0)
                CheckOffset(call, call.Arguments[builtIn.OffsetArgument]);
            if (builtIn.OutputArgument >= 0)
            {
                CheckWritable(call.Arguments[builtIn.OutputArgument], call, call.Name);
                call.HasOutput = true;
                call.Sources |= GlslSources.Other;
            }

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

    /// <summary>
    /// How far a function moves from a place in a texture has to be constant (GLSL ES 3.00, 8.8), and WebGL has an error for
    /// what is too far (2.0, 6.10).
    /// </summary>
    private void CheckOffset(GlslCallExpression call, GlslExpression offset)
    {
        if (offset.Value is not { } value)
            Error(offset, call.Name, "the offset has to be constant");
        else if (value.Bits.ContainsAnyExceptInRange(_resources.MinTexelOffset, _resources.MaxTexelOffset))
            Error(offset, call.Name, string.Create(CultureInfo.InvariantCulture, $"the offset has to be between {_resources.MinTexelOffset} and {_resources.MaxTexelOffset}"));
    }

    /// <summary>
    /// Checks what makes a value from others: <c>vec4(position, 1.0)</c>, <c>Light(color, 0.5)</c>, <c>float[](a, b)</c>
    /// (GLSL ES 1.00 and 3.00, 5.4).
    /// </summary>
    private void CheckConstructor(GlslCallExpression call, GlslType type, bool isKnown)
    {
        // The type would be clear even with a wrong argument, but not whether the value is constant.
        if (call.Array is not null)
            type = WithArray(type, call.Array, call);
        if (!isKnown || type.IsUnknown || type.Structure is { ContainsUnknown: true })
            return;
        if (type.IsOpen && call.Arguments.Count > 0)
            type = type.ArrayOf(call.Arguments.Count);
        call.IsConstructor = true;
        call.Type = type;
        string? problem = type.IsArray ? ProblemWithElements(type, call.Arguments)
            : type.IsStructure ? ProblemWithFields(type, call.Arguments)
            : ProblemWithComponents(type, call.Arguments);
        if (problem is not null)
        {
            Error(call, call.Name, problem);
            call.Type = type.IsOpen ? GlslType.Unknown : type;
            return;
        }

        if (ValuesOf(call.Arguments) is { } values)
        {
            CountConstants(type.Size, call);
            call.Value = type.IsPlain ? GlslArithmetic.Construct(type, values) : GlslArithmetic.Combine(type, values);
        }
    }

    private static string? ProblemWithElements(GlslType type, IReadOnlyList<GlslExpression> arguments)
    {
        if (type.ContainsSampler)
            return "cannot make an array that contains a sampler";
        if (arguments.Count != type.ArraySize)
            return type.IsOpen ? "needs at least one value" : string.Create(CultureInfo.InvariantCulture, $"needs {type.ArraySize} values, one for each element, and got {arguments.Count}");
        foreach (GlslExpression argument in arguments)
        {
            if (argument.Type != type.Element)
                return $"needs values of type '{type.Element}' and got '{argument.Type}'";
        }

        return null;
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
