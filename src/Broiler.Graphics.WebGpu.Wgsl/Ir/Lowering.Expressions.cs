using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Expressions. What is written first is found first, and a value comes from memory at the moment when it is its turn.
internal sealed partial class Lowering
{
    private static readonly Dictionary<string, BuiltInFunction> Functions = Enum.GetValues<BuiltInFunction>().ToDictionary(IrWriter.GetName);

    /// <summary>Finds the value of an expression, as the one needs it who uses it. For a pointer, this is the pointer.</summary>
    private IrValue Evaluate(Expression expression)
    {
        if (expression.Value is { } known)
            return Make(known);
        switch (expression.Type)
        {
            case ReferenceType:
                return Load(Locate(expression));
            case SwizzleType view:
                return Swizzle(Load(LocateVector(expression)), view.Components);
            case PointerType:
                // Behind a pointer to a vector that cannot be changed, several letters take the whole vector from there.
                return expression.TargetType is PointerType ? Locate(expression) : Load(Locate(expression));
        }

        return expression switch
        {
            NameExpression name => _values[name.Declaration!],
            UnaryExpression unary => Apply(unary.Sign, Evaluate(unary.Operand)),
            BinaryExpression { Sign: TokenKind.AndAnd or TokenKind.OrOr } binary => EvaluateLogical(binary),
            BinaryExpression binary => Apply(_types.Get(binary.Type), binary.Sign, Evaluate(binary.Left), Evaluate(binary.Right)),
            IndexExpression index => Extract(Evaluate(index.Container), Evaluate(index.Index)),
            MemberExpression member => EvaluateMember(member),
            _ => Call((CallExpression)expression),
        };
    }

    /// <summary>Finds the place that an expression stands for. For a pointer, this is the place behind it.</summary>
    private IrValue Locate(Expression expression)
    {
        switch (expression)
        {
            case NameExpression name:
                return _values[name.Declaration!];
            case UnaryExpression { Operand: var operand }:
                // Between a pointer and what is behind it, only the source makes a difference.
                return Locate(operand);
            case IndexExpression { Container: { Type: SwizzleType view } container, Index: var index }:
                IrValue vector = LocateVector(container);
                var numbers = new IrCompositeConstant(new IrVectorType(view.Components.Length, ShaderScalar.U32), [.. view.Components.Select(component => MakeIndex(component))]);
                return PointTo(vector, Extract(numbers, Evaluate(index)));
            case IndexExpression { Container: var container, Index: var index }:
                IrValue whole = Locate(container);
                return PointTo(whole, Evaluate(index));
            case MemberExpression { Container: { Type: SwizzleType view } container } member:
                return PointTo(LocateVector(container), MakeIndex(view.Components[FindComponents(member)[0]]));
            case MemberExpression { Container: var container } member:
                WgslType store = container.Type is PointerType pointer ? pointer.Store : ((ReferenceType)container.Type!).Store;
                return PointTo(Locate(container), MakeIndex(store.FindMember(member.Member.Text) ?? FindComponents(member)[0]));
            default:
                // Of all calls, only a view of a buffer gives a pointer.
                return Call((CallExpression)expression);
        }
    }

    /// <summary>Finds the vector from which an expression takes some components. These can be components of components.</summary>
    private IrValue LocateVector(Expression view)
    {
        while (view.Type is SwizzleType)
            view = ((MemberExpression)view).Container;
        return Locate(view);
    }

    /// <summary>The numbers of the components for which the letters behind a point stand.</summary>
    private static int[] FindComponents(MemberExpression member) => [.. member.Member.Text.Select(letter => "xyzwrgba".IndexOf(letter) % 4)];

    private IrValue EvaluateMember(MemberExpression member)
    {
        IrValue container = Evaluate(member.Container);
        if (container.Type is IrStructType)
            return Extract(container, (uint)member.Container.Type!.FindMember(member.Member.Text)!.Value);
        int[] components = FindComponents(member);
        return components.Length == 1 ? Extract(container, (uint)components[0]) : Swizzle(container, components);
    }

    private IrValue Swizzle(IrValue vector, int[] components)
    {
        var type = new IrVectorType(components.Length, vector.Type.Scalar!.Value);
        return vector is IrConstant or IrConstruct ? Construct(type, [.. components.Select(component => Extract(vector, (uint)component))]) : Add(new IrSwizzle(type, vector, components));
    }

    /// <summary>Finds the value of <c>a &amp;&amp; b</c> or <c>a || b</c>. Nobody looks at the right side if the left one decides.</summary>
    private IrValue EvaluateLogical(BinaryExpression binary)
    {
        // If it is a constant, it does not decide, because then there would be a value already.
        if (binary.Left.Value is not null)
            return Evaluate(binary.Right);
        IrValue left = Evaluate(binary.Left);
        IrLocal result = AddLocal(left);
        IrIf choice = Add(new IrIf(left, new IrBlock(), new IrBlock()));
        (IrBlock outer, int depth) = (_block, _depth);
        Enter(binary.Sign == TokenKind.AndAnd ? choice.Then : choice.Else);
        Store(result, Evaluate(binary.Right));
        (_block, _depth) = (outer, depth);
        return Load(result);
    }

    private IrUnary Apply(TokenKind sign, IrValue operand) => Add(new IrUnary(operand.Type, sign switch
    {
        TokenKind.Minus => IrOperator.Negate,
        TokenKind.Bang => IrOperator.Not,
        _ => IrOperator.Complement,
    }, operand));

    /// <summary>Joins two values with a sign.</summary>
    private IrBinary Apply(IrType type, TokenKind sign, IrValue left, IrValue right)
    {
        // A single number goes with each component of a vector. Next to a matrix, it is on the right.
        if (left.Type is IrScalarType && right.Type is IrMatrixType)
            (left, right) = (right, left);
        else if (left.Type is IrVectorType && right.Type is IrScalarType)
            right = Spread(right, left.Type);
        else if (left.Type is IrScalarType && right.Type is IrVectorType)
            left = Spread(left, right.Type);
        return Add(new IrBinary(type, FindOperator(sign), left, right));
    }

    private static IrOperator FindOperator(TokenKind sign) => sign switch
    {
        TokenKind.Plus => IrOperator.Add,
        TokenKind.Minus => IrOperator.Subtract,
        TokenKind.Star => IrOperator.Multiply,
        TokenKind.ForwardSlash => IrOperator.Divide,
        TokenKind.Modulo => IrOperator.Remainder,
        TokenKind.And => IrOperator.And,
        TokenKind.Or => IrOperator.Or,
        TokenKind.Xor => IrOperator.Xor,
        TokenKind.ShiftLeft => IrOperator.ShiftLeft,
        TokenKind.ShiftRight => IrOperator.ShiftRight,
        TokenKind.EqualEqual => IrOperator.Equal,
        TokenKind.NotEqual => IrOperator.NotEqual,
        TokenKind.LessThan => IrOperator.Less,
        TokenKind.LessThanEqual => IrOperator.LessOrEqual,
        TokenKind.GreaterThan => IrOperator.Greater,
        TokenKind.GreaterThanEqual => IrOperator.GreaterOrEqual,
        _ => throw new ArgumentOutOfRangeException(nameof(sign), sign, null),
    };

    /// <summary>Makes a vector with the same value in each component, if a value has to go with a vector.</summary>
    /// <param name="partner">The type with whose components it goes.</param>
    private IrValue Spread(IrValue value, IrType partner) => partner is IrVectorType { Count: var count } && value.Type is IrScalarType
        ? Construct(new IrVectorType(count, value.Type.Scalar!.Value), [.. Enumerable.Repeat(value, count)])
        : value;

    private IrValue Call(CallExpression call)
    {
        IrValue[] arguments = [.. call.Arguments.Select(Evaluate)];
        if (call.Callee.Declaration is FunctionDeclaration function)
            return Add(new IrCall(_functions[function].Result, _functions[function], arguments));
        IrType type = _types.Get(call.Type);
        return call.Signature is null ? MakeValue(type, arguments) : CallBuiltIn(call, type, arguments);
    }

    private IrValue CallBuiltIn(CallExpression call, IrType type, IrValue[] arguments)
    {
        string name = call.Callee.Name.Text;
        switch (name)
        {
            case "bitcast":
                return arguments[0].Type == type ? arguments[0] : Add(new IrBitcast(type, arguments[0]));
            case "select" or "mix":
                arguments[2] = Spread(arguments[2], type);
                break;
            case "textureLoad" when call.Arguments[0].TargetType is TextureType { Name: "texture_external" }:
                // For a shader, this has no levels. As a 2D texture, it has exactly one.
                arguments = [.. arguments, MakeIndex(0)];
                break;
            case "textureSampleBaseClampToEdge":
                return SampleInside(arguments[0], arguments[1], arguments[2]);
            case "workgroupUniformLoad":
                return LoadTogether(arguments[0], type);
        }

        return CallBuiltIn(type, Functions[name], arguments);
    }

    private IrBuiltInCall CallBuiltIn(IrType type, BuiltInFunction function, params IrValue[] arguments) => Add(new IrBuiltInCall(type, function, arguments));

    /// <summary>Samples the first level of a texture at least half a texel away from its edges. So no texel from the other side gets in.</summary>
    private IrBuiltInCall SampleInside(IrValue texture, IrValue sampler, IrValue place)
    {
        IrType type = place.Type;
        IrValue size = Convert(CallBuiltIn(new IrVectorType(2, ShaderScalar.U32), BuiltInFunction.TextureDimensions, texture), type);
        IrValue half = Apply(type, TokenKind.ForwardSlash, IrScalarConstant.From(ShaderScalar.F32, 0.5), size), end = Apply(type, TokenKind.Minus, IrScalarConstant.From(ShaderScalar.F32, 1), half);
        IrValue inside = CallBuiltIn(type, BuiltInFunction.Clamp, place, half, end);
        return CallBuiltIn(new IrVectorType(4, ShaderScalar.F32), BuiltInFunction.TextureSampleLevel, texture, sampler, inside, IrScalarConstant.From(ShaderScalar.F32, 0));
    }

    /// <summary>Reads memory of a workgroup so that all of its invocations get the same value: none of them can write between two barriers.</summary>
    private IrInstruction LoadTogether(IrValue pointer, IrType type)
    {
        CallBuiltIn(IrType.None, BuiltInFunction.WorkgroupBarrier);
        IrInstruction value = pointer.Type is IrPointerType { Target: IrAtomicType } ? CallBuiltIn(type, BuiltInFunction.AtomicLoad, pointer) : Load(pointer);
        CallBuiltIn(IrType.None, BuiltInFunction.WorkgroupBarrier);
        return value;
    }

    /// <summary>Makes a value of a type out of its parts, or out of a value of another type.</summary>
    private IrValue MakeValue(IrType type, IrValue[] arguments)
    {
        switch (type)
        {
            case IrArrayType or IrStructType:
                return Construct(type, arguments);
            case IrVectorType when arguments is [{ Type: IrScalarType } scalar]:
                return Spread(scalar, type);
            case var _ when arguments is [var value]:
                return Convert(value, type);
        }

        // Some components can come together in vectors.
        IrValue[] scalars = [.. arguments.SelectMany(argument => argument.Type is IrScalarType ? [argument] : Enumerable.Range(0, (int)argument.Type.PartCount!.Value).Select(i => Extract(argument, (uint)i)))];
        return type is not IrMatrixType matrix ? Construct(type, scalars)
            : arguments[0].Type is IrVectorType ? Construct(type, arguments)
            : Construct(type, [.. scalars.Chunk(matrix.Rows).Select(column => Construct(matrix.Column, column))]);
    }

    /// <summary>Gives the components of a value another type.</summary>
    private IrValue Convert(IrValue value, IrType type)
    {
        (ShaderScalar from, ShaderScalar to) = (value.Type.Scalar!.Value, type.Scalar!.Value);
        if (from == to)
            return value;
        if (type is IrMatrixType { Columns: var columns, Column: var column })
            return Construct(type, [.. Enumerable.Range(0, columns).Select(i => Convert(Extract(value, (uint)i), column))]);
        if (to == ShaderScalar.Bool)
            return Add(new IrBinary(type, IrOperator.NotEqual, value, IrConstant.MakeZero(value.Type)));
        if (from == ShaderScalar.Bool)
            return CallBuiltIn(type, BuiltInFunction.Select, IrConstant.MakeZero(type), Spread(IrScalarConstant.From(to, 1), type), value);

        // Between whole numbers, only what the highest bit means is another thing.
        bool isWhole = from is ShaderScalar.I32 or ShaderScalar.U32 && to is ShaderScalar.I32 or ShaderScalar.U32;
        return isWhole ? Add(new IrBitcast(type, value)) : Add(new IrConvert(type, value));
    }
}
