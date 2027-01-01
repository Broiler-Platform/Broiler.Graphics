using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;
using static System.FormattableString;

namespace Broiler.Graphics.WebGpu.Wgsl.Constants;

/// <summary>Finds the values that are known before a shader runs, and the mistakes that only a value shows. All types are known before.</summary>
/// <remarks>What has no value because something is wrong with it has null. Whatever uses it then gets none either, so that one mistake makes one problem.</remarks>
/// <param name="now">What is known by now. When a module is created, the overrides have no values yet. When a pipeline is created, they have.</param>
internal sealed partial class Evaluator(ProblemList problems, Phase now)
{
    private const int Bits = 32;

    // What the numbers in an array have become, or which one did not fit. The same array can be in many others, and nobody should go through it once more for
    // each of them.
    private readonly Dictionary<(Constant Value, Scalars Target), (Constant? Result, ScalarConstant[]? Failed)> _converted = [];

    // The numbers for which the last calculation had no result. It stays null if there are too many to show them.
    private ScalarConstant[]? _failed;

    /// <summary>
    /// Whether nobody needs the value of what comes now. In <c>false &amp;&amp; a</c>, this is so for <c>a</c>. Then it gets none, and so none can be wrong.
    /// </summary>
    public bool IsSkipping { get; set; }

    /// <summary>Whether the left side of <c>&amp;&amp;</c> or <c>||</c> is enough to know the result.</summary>
    public static bool IsDecided(TokenKind sign, Expression left) =>
        left.Value is ScalarConstant { IsTrue: var isTrue } && sign == (isTrue ? TokenKind.OrOr : TokenKind.AndAnd);

    /// <summary>Finds the value of an expression, if it has one. Its parts have theirs already.</summary>
    public void Evaluate(Expression expression)
    {
        expression.Value = expression switch
        {
            LiteralExpression literal when !IsSkipping => Read(literal),
            NameExpression { Declaration: VariableDeclaration { Value: var value } } when !IsSkipping => value,
            CallExpression call => Call(call),
            UnaryExpression { Operand.Value: { } operand } unary => Apply(unary, operand),
            BinaryExpression binary => Apply(binary, binary.Sign, binary.Left, binary.Right, binary.Type!),
            IndexExpression index => TakePart(index),
            MemberExpression { Container.Value: { } container } member => TakeMember(member, container),
            _ => null,
        };
        if (expression.Value is null)
            return;

        // From here on, only the value of the whole matters. Those of its parts can take much more memory than the source.
        foreach (Expression part in expression.GetParts())
            part.Value = null;
    }

    /// <summary>Gives an expression the type that it gets where it is used, and its value as well. That this is possible is known, but a number can be too large.</summary>
    public void Convert(Expression expression, WgslType target)
    {
        expression.TargetType = target;
        if (expression.Value is not { } value)
            return;
        expression.Value = Convert(value, target);
        if (expression.Value is null)
            AddMisfit(expression, target);
    }

    /// <summary>Finds what a sign makes of two values, and checks the right one even if nobody knows the left one yet.</summary>
    /// <param name="place">Where a problem is, if there is one.</param>
    /// <param name="type">The type of the result.</param>
    public Constant? Apply(SyntaxNode place, TokenKind sign, Expression left, Expression right, WgslType type)
    {
        if (sign is TokenKind.AndAnd or TokenKind.OrOr)
            return IsDecided(sign, left) ? left.Value : left.Value is null ? null : right.Value;
        if (right.Value is not { } second || !CheckRight(sign, left.TargetType!, right, second) || left.Value is not { } first)
            return null;

        bool hasMatrix = first.Type is MatrixType || second.Type is MatrixType;
        _failed = null;
        Constant? value = sign == TokenKind.Star && hasMatrix && first is not ScalarConstant && second is not ScalarConstant
            ? MultiplyMatrices(type, first, second)
            : Calculate(type, [first, second], operands => Calculate(sign, operands[0], operands[1]));
        if (value is null)
            AddMissingResult(place, type, _failed is [var a, var b] ? $"{a} {Vocabulary.GetText(sign)} {b}" : $"'{Vocabulary.GetText(sign)}'");
        return value;
    }

    private static ScalarConstant? Read(LiteralExpression literal) => literal.Type!.Scalar switch
    {
        Scalars.Bool => ScalarConstant.From(literal.Token.Kind == TokenKind.True),
        Scalars.AbstractInt or Scalars.I32 or Scalars.U32 => ScalarConstant.From(literal.Type.Scalar, (Int128)literal.Token.Integer),
        _ => ScalarConstant.From(literal.Type.Scalar, literal.Token.Float),
    };

    private Constant? Apply(UnaryExpression unary, Constant operand) => Calculate(unary.Type!, [operand], operands => unary.Sign switch
    {
        TokenKind.Minus => -operands[0],
        TokenKind.Bang => ScalarConstant.From(!operands[0].IsTrue),
        _ => ScalarConstant.Wrap(operands[0].Kind, ~operands[0].Integer),
    });

    private static ScalarConstant? Calculate(TokenKind sign, ScalarConstant left, ScalarConstant right)
    {
        // A number can be shifted to the left only if nothing gets lost. Beyond 64 bits, nothing changes any more.
        int distance = (int)Math.Min(right.Integer, 64);
        return sign switch
        {
            TokenKind.Plus => left + right,
            TokenKind.Minus => left - right,
            TokenKind.Star => left * right,
            TokenKind.ForwardSlash => left / right,
            TokenKind.Modulo => left % right,
            TokenKind.And => ScalarConstant.From(left.Kind, (Int128)(left.Integer & right.Integer)),
            TokenKind.Or => ScalarConstant.From(left.Kind, (Int128)(left.Integer | right.Integer)),
            TokenKind.Xor => ScalarConstant.From(left.Kind, (Int128)(left.Integer ^ right.Integer)),
            TokenKind.ShiftLeft => ScalarConstant.From(left.Kind, (Int128)left.Integer << distance),
            TokenKind.ShiftRight => ScalarConstant.From(left.Kind, (Int128)left.Integer >> distance),
            TokenKind.EqualEqual => ScalarConstant.From(left.CompareTo(right) == 0),
            TokenKind.NotEqual => ScalarConstant.From(left.CompareTo(right) != 0),
            TokenKind.LessThan => ScalarConstant.From(left.CompareTo(right) < 0),
            TokenKind.LessThanEqual => ScalarConstant.From(left.CompareTo(right) <= 0),
            TokenKind.GreaterThan => ScalarConstant.From(left.CompareTo(right) > 0),
            TokenKind.GreaterThanEqual => ScalarConstant.From(left.CompareTo(right) >= 0),
            _ => throw new ArgumentOutOfRangeException(nameof(sign), sign, null),
        };
    }

    /// <summary>Checks the right side of a division or a shift of whole numbers. Some values of it are wrong whatever is on the left.</summary>
    private bool CheckRight(TokenKind sign, WgslType left, Expression place, Constant right)
    {
        if (sign is TokenKind.ForwardSlash or TokenKind.Modulo && (right.Type.Scalar & Scalars.Integers) != 0 && GetScalars(right).Any(number => number.Integer == 0))
        {
            problems.Add(place, "A whole number cannot be divided by 0.");
            return false;
        }

        if (sign is TokenKind.ShiftLeft or TokenKind.ShiftRight && !left.IsAbstract && GetScalars(right).FirstOrDefault(number => number.Integer >= Bits) is { } distance)
        {
            problems.Add(place, $"A number with {Bits} bits cannot be shifted by {distance}.");
            return false;
        }

        return true;
    }

    private Constant? TakePart(IndexExpression index)
    {
        if (index.Index.Value is not ScalarConstant { Integer: var number } position)
            return null;
        WgslType container = index.Container.TargetType switch
        {
            ReferenceType reference => reference.Store,
            PointerType pointer => pointer.Store,
            SwizzleType view => view.Value,
            var type => type!,
        };
        if (number >= 0 && (container.PartCount is not { } count || number < count))
            return index.Container.Value?.GetPart((int)number);
        problems.Add(index.Index, number < 0
            ? $"An index cannot be negative, and this one is {position}."
            : $"{ProblemList.Quote(container.ToString(), 100)} has no part {position}. The last one is {container.PartCount - 1}.", about: [index]);
        return null;
    }

    private static Constant? TakeMember(MemberExpression member, Constant container)
    {
        string name = member.Member.Text;
        return container.Type is VectorType
            ? Build(member.Type!, i => (ScalarConstant)container.GetPart("xyzwrgba".IndexOf(name[i]) % 4))
            : container.GetPart(container.Type.FindMember(name)!.Value);
    }

    /// <summary>Finds the result of a call, and checks the arguments even if nobody knows all of them yet.</summary>
    private Constant? Call(CallExpression call)
    {
        string name = call.Callee.Name.Text;
        if (call.Signature is { } signature && !CheckArguments(call, name, signature))
            return null;
        if (call.Phase > now || IsSkipping || call.Type is not { } type)
            return null;
        Constant[] arguments = [.. call.Arguments.Select(argument => argument.Value).OfType<Constant>()];
        if (arguments.Length < call.Arguments.Length)
            return null;

        _failed = null;
        Constant? value = call.Signature is null ? Make(type, arguments) : Call(name, type, arguments);
        if (value is null && call.Signature is null)
            AddMisfit(call, type);
        else if (value is null)
            AddMissingResult(call, type, _failed is null ? $"'{name}'" : $"{name}({string.Join(", ", _failed.AsEnumerable())})");
        return value;
    }

    /// <summary>Checks the arguments of a built-in function, as far as they are known. Some are wrong whatever the others are.</summary>
    private bool CheckArguments(CallExpression call, string name, Signature signature)
    {
        Expression[] arguments = call.Arguments;
        foreach (Limit limit in signature.Limits ?? [])
        {
            if (!CheckRange(arguments[limit.Argument], limit.Least, limit.Most))
                return false;
        }

        switch (name)
        {
            case "clamp" when Find(arguments[1], arguments[2], (low, high) => low.CompareTo(high) > 0) is [var low, var high]:
                problems.Add(call, $"The lower end of 'clamp' is {low}, and the upper one is only {high}.");
                return false;
            case "smoothstep" when Find(arguments[0], arguments[1], (low, high) => low.CompareTo(high) == 0) is [var edge, _]:
                problems.Add(call, $"The two edges of 'smoothstep' have to differ, and both are {edge}.");
                return false;
            case "extractBits" or "insertBits" when Find(arguments[^2], arguments[^1], (offset, count) => offset.Integer + count.Integer > Bits) is [var offset, var count]:
                problems.Add(call, $"There are only {Bits} bits, and the offset {offset} with the count {count} goes beyond them.");
                return false;
            case "ldexp":
                // The smallest exponent does not matter, because the result may become zero.
                return CheckRange(arguments[1], long.MinValue, arguments[0].TargetType!.Scalar switch
                {
                    Scalars.F32 => 128,
                    Scalars.F16 => 16,
                    _ => 1024,
                });
            case "pack2x16float" or "quantizeToF16" when arguments[0].Value is { } value && GetScalars(value).FirstOrDefault(number => number.Convert(Scalars.F16) is null) is { } number:
                problems.Add(arguments[0], $"{number} does not fit into 'f16'.");
                return false;
            default:
                return true;
        }
    }

    /// <summary>Checks that all components of a value are in a range, if it is known.</summary>
    public bool CheckRange(Expression expression, long least, long most)
    {
        if (expression.Value is not { } value || GetScalars(value).FirstOrDefault(number => number.Integer < least || number.Integer > most) is not { } wrong)
            return true;
        // Some languages have a minus sign of their own. Messages are the same everywhere.
        problems.Add(expression, wrong.Integer < least ? Invariant($"This has to be at least {least}, and not {wrong}.") : Invariant($"This can be at most {most}, and not {wrong}."));
        return false;
    }

    /// <summary>Finds the first components of two values that belong together and have something wrong with them, if both values are known.</summary>
    private static ScalarConstant[]? Find(Expression left, Expression right, Func<ScalarConstant, ScalarConstant, bool> isWrong) => left.Value is null || right.Value is null
        ? null
        : GetScalars(left.Value).Zip(GetScalars(right.Value), (a, b) => new[] { a, b }).FirstOrDefault(pair => isWrong(pair[0], pair[1]));

    private Constant? Convert(Constant value, WgslType target)
    {
        if (value.Type == target)
            return value;
        switch (value)
        {
            case ScalarConstant scalar:
                return Convert(scalar, target.Scalar);
            case ZeroConstant:
                return new ZeroConstant(target);
        }

        if (!_converted.TryGetValue((value, target.Scalar), out (Constant? Result, ScalarConstant[]? Failed) known))
            _converted.Add((value, target.Scalar), known = (Combine(target, i => Convert(value.GetPart(i), target.GetPart(i))), _failed));
        _failed = known.Failed;
        return known.Result;
    }

    private ScalarConstant? Convert(ScalarConstant value, Scalars target)
    {
        ScalarConstant? result = value.Convert(target);
        if (result is null)
            _failed = [value];
        return result;
    }

    /// <summary>Makes a value of a type out of its parts, or out of a value of another type.</summary>
    private Constant? Make(WgslType type, Constant[] arguments)
    {
        if (arguments.Length == 0)
            return Constant.MakeZero(type);
        if (type is ArrayType or StructType)
            return new CompositeConstant(type, arguments);

        // A single number is enough for a vector. Then it is in each component.
        ScalarConstant?[] scalars = [.. arguments.SelectMany(GetScalars).Select(scalar => Convert(scalar, type.Scalar))];
        return Build(type, i => scalars.Length == 1 ? scalars[0] : scalars[i]);
    }

    /// <summary>Calculates each component for itself. A scalar goes with all components of the others.</summary>
    private Constant? Calculate(WgslType type, Constant[] operands, Func<ScalarConstant[], ScalarConstant?> function)
    {
        if (type is not ScalarType)
            return Combine(type, i => Calculate(type.GetPart(i), Array.ConvertAll(operands, operand => operand is ScalarConstant ? operand : operand.GetPart(i)), function));
        ScalarConstant[] scalars = Array.ConvertAll(operands, operand => (ScalarConstant)operand);
        ScalarConstant? result = function(scalars);
        if (result is null)
            _failed = scalars;
        return result;
    }

    /// <summary>Makes a scalar, a vector or a matrix out of scalars. Those of a matrix are numbered column by column.</summary>
    /// <returns>It, or null if one of the scalars is null.</returns>
    private static Constant? Build(WgslType type, Func<int, ScalarConstant?> getScalar) => type switch
    {
        ScalarType => getScalar(0),
        MatrixType { Rows: var rows } => Combine(type, column => Build(type.GetPart(column), row => getScalar(column * rows + row))),
        _ => Combine(type, getScalar),
    };

    /// <summary>Makes a value out of its parts.</summary>
    /// <returns>It, or null if one of the parts is null.</returns>
    private static CompositeConstant? Combine(WgslType type, Func<int, Constant?> getPart)
    {
        var parts = new Constant[(int)type.PartCount!.Value];
        for (int i = 0; i < parts.Length; i++)
        {
            if (getPart(i) is not { } part)
                return null;
            parts[i] = part;
        }

        return new CompositeConstant(type, parts);
    }

    /// <summary>All scalars in a scalar, a vector or a matrix, column by column.</summary>
    private static ScalarConstant[] GetScalars(Constant value)
    {
        if (value is ScalarConstant scalar)
            return [scalar];
        int count = (int)value.Type.PartCount!.Value, rows = value.Type is MatrixType matrix ? matrix.Rows : 1;
        var scalars = new ScalarConstant[count * rows];
        for (int i = 0; i < scalars.Length; i++)
            scalars[i] = (ScalarConstant)(rows == 1 ? value.GetPart(i) : value.GetPart(i / rows).GetPart(i % rows));
        return scalars;
    }

    /// <summary>Reports that a number is too large for a type that it has to get.</summary>
    private void AddMisfit(SyntaxNode place, WgslType type) => problems.Add(place, $"{_failed![0]} does not fit into '{ScalarType.Get(type.Scalar)}'.");

    /// <summary>Reports that a calculation has no result: it is not defined, or its type cannot hold what would come out.</summary>
    private void AddMissingResult(SyntaxNode place, WgslType type, string calculation) =>
        problems.Add(place, $"{calculation} has no result that '{ScalarType.Get(type.Scalar)}' can hold.");
}
