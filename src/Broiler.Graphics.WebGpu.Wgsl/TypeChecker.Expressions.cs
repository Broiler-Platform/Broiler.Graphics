using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

internal sealed partial class TypeChecker
{
    /// <summary>Finds the type of the value that an expression gives. If it stands for a place in memory, this is what is stored there.</summary>
    private WgslType? VisitValue(Expression expression)
    {
        expression.TargetType = Visit(expression) switch
        {
            ReferenceType reference => reference.Store,
            SwizzleType view => view.Value,
            var type => type,
        };
        return expression.TargetType;
    }

    /// <summary>Finds the type of what an expression stands for. This can be a place in memory.</summary>
    private WgslType? Visit(Expression expression)
    {
        expression.Type = expression switch
        {
            LiteralExpression literal => VisitLiteral(literal),
            NameExpression name => VisitName(name),
            CallExpression call => VisitCall(call, needsResult: true),
            UnaryExpression unary => VisitUnary(unary),
            BinaryExpression binary => VisitBinary(binary),
            IndexExpression index => VisitIndex(index),
            MemberExpression member => VisitMember(member),
            _ => null,
        };
        if (expression.Type is not null)
            _evaluator.Evaluate(expression);
        return expression.Type;
    }

    private ScalarType? VisitLiteral(LiteralExpression literal)
    {
        Scalars scalar = literal.Token.Kind switch
        {
            TokenKind.AbstractIntLiteral => Scalars.AbstractInt,
            TokenKind.AbstractFloatLiteral => Scalars.AbstractFloat,
            TokenKind.I32Literal => Scalars.I32,
            TokenKind.U32Literal => Scalars.U32,
            TokenKind.F32Literal => Scalars.F32,
            TokenKind.F16Literal => Scalars.F16,
            _ => Scalars.Bool,
        };
        return CheckExtension(literal, "f16", scalar == Scalars.F16 ? Extensions.F16 : Extensions.None) ? new ScalarType(scalar) : null;
    }

    private WgslType? VisitName(NameExpression name)
    {
        string text = name.Name.Text;
        switch (name.Declaration)
        {
            case VariableDeclaration or Parameter:
                name.Phase = name.Declaration switch
                {
                    VariableDeclaration { Kind: VariableKind.Const } => Phase.Module,
                    VariableDeclaration { Kind: VariableKind.Override } => Phase.Pipeline,
                    _ => Phase.Run,
                };
                return CheckTemplateList(name, 0, 0) ? name.Declaration.ResolvedType : null;
            case not null:
                _problems.Add(name, $"{ProblemList.Quote(text)} is {Describe(name.Declaration)}, and there has to be a value here.");
                return null;
        }

        if (Predeclared.Find(text) is not PredeclaredKind.None and var kind)
            _problems.Add(name, $"{ProblemList.Quote(text)} is {Describe(kind)}, and there has to be a value here.");
        return null;
    }

    private WgslType? VisitUnary(UnaryExpression unary)
    {
        // Only for a pointer, the place itself matters, and not what is there.
        WgslType? operand = unary.Sign == TokenKind.And ? unary.Operand.TargetType = Visit(unary.Operand) : VisitValue(unary.Operand);
        unary.Phase = unary.Operand.Phase;
        switch (unary.Sign)
        {
            case TokenKind.And:
                return MakePointer(unary, operand);
            case TokenKind.Star when operand is null or PointerType:
                return Follow(operand);
            case TokenKind.Star:
                _problems.Add(unary, $"Only a pointer can be followed, and not {Quote(operand)}.");
                return null;
            default:
                return ApplyOperator(unary, unary.Sign, Operators.FindUnary(unary.Sign), [unary.Operand]);
        }
    }

    private PointerType? MakePointer(UnaryExpression unary, WgslType? operand)
    {
        switch (operand)
        {
            case null:
                return null;
            case ReferenceType { Space: AddressSpace.Handle }:
                _problems.Add(unary, "There are no pointers to textures and samplers.");
                return null;
            case ReferenceType { IsComponent: true } or SwizzleType:
                _problems.Add(unary, "There are no pointers to components of a vector.");
                return null;
            case ReferenceType reference:
                return new PointerType(reference.Space, reference.Store, reference.Access);
            default:
                _problems.Add(unary, "There are only pointers to variables, and to parts of them. This is a value.");
                return null;
        }
    }

    private WgslType? VisitBinary(BinaryExpression binary)
    {
        VisitValue(binary.Left);
        bool wasSkipping = _evaluator.IsSkipping;
        _evaluator.IsSkipping |= Evaluator.IsDecided(binary.Sign, binary.Left);
        VisitValue(binary.Right);
        _evaluator.IsSkipping = wasSkipping;
        binary.Phase = FindPhase([binary.Left, binary.Right]);
        return ApplyOperator(binary, binary.Sign, Operators.FindBinary(binary.Sign), [binary.Left, binary.Right]);
    }

    /// <summary>Finds what a sign makes of values. Their types are known.</summary>
    private WgslType? ApplyOperator(SyntaxNode place, TokenKind sign, Signature[] signatures, Expression[] operands)
    {
        if (Choose(signatures, null, operands, out WgslType[]? types) is { } choice)
            return choice.Result;
        if (types is not null)
            _problems.Add(place, $"'{Vocabulary.GetText(sign)}' does not work with {string.Join(" and ", types.Select(Quote))}.");
        return null;
    }

    /// <summary>Chooses between versions, and gives the arguments the types that they need there.</summary>
    /// <param name="types">The types of the arguments, or null if one of them has none because something is wrong with it.</param>
    private Choice? Choose(Signature[] signatures, WgslType? template, Expression[] arguments, out WgslType[]? types)
    {
        types = [.. arguments.Select(argument => argument.TargetType).OfType<WgslType>()];
        if (types.Length < arguments.Length)
        {
            types = null;
            return null;
        }

        Choice? choice = OverloadResolver.Choose(signatures, template, types, FindPossible(arguments));
        for (int i = 0; choice is not null && i < arguments.Length; i++)
            _evaluator.Convert(arguments[i], choice.Parameters[i]);
        return choice;
    }

    /// <summary>The scalar types that arguments can become. As soon as one value is known only later, all numbers have to have a type of their own.</summary>
    private Scalars FindPossible(Expression[] arguments)
    {
        Scalars possible = Scalars.All;
        if (FindPhase(arguments) != Phase.Module)
            possible &= ~Scalars.Abstract;
        if ((_extensions & Extensions.F16) == 0)
            possible &= ~Scalars.F16;
        return possible;
    }

    private static Phase FindPhase(Expression[] expressions)
    {
        var latest = Phase.Module;
        foreach (Expression expression in expressions)
            latest = expression.Phase > latest ? expression.Phase : latest;
        return latest;
    }

    /// <summary>What is behind a pointer. An index or a point goes there by itself.</summary>
    private static WgslType? Follow(WgslType? type) => type is PointerType pointer ? new ReferenceType(pointer.Space, pointer.Store, pointer.Access) : type;

    private WgslType? VisitIndex(IndexExpression index)
    {
        WgslType? container = Visit(index.Container);
        index.Container.TargetType = container;
        WgslType? position = VisitValue(index.Index);
        index.Phase = FindPhase([index.Container, index.Index]);
        if (position is ScalarType { Kind: Scalars.AbstractInt or Scalars.I32 or Scalars.U32 })
        {
            _evaluator.Convert(index.Index, Conversion.MakeConcrete(position));
        }
        else if (position is not null)
        {
            _problems.Add(index.Index, $"An index has to be a whole number, and not {Quote(position)}.");
            return null;
        }

        switch (Follow(container))
        {
            case null:
                return null;
            case SwizzleType view:
                return new ReferenceType(view.Space, new ScalarType(view.Vector.Component), Access.ReadWrite, IsComponent: true);
            case ReferenceType reference:
                return FindElement(index, reference.Store) is { } part ? reference with { Store = part, IsComponent = reference.Store is VectorType } : null;
            case var value:
                // Which number it is shows only later, and then it needs a type of its own.
                if (index.Index.Phase != Phase.Module)
                    _evaluator.Convert(index.Container, value = Conversion.MakeConcrete(value));
                return FindElement(index, value);
        }
    }

    private WgslType? FindElement(IndexExpression place, WgslType container)
    {
        switch (container)
        {
            case VectorType vector:
                return new ScalarType(vector.Component);
            case MatrixType matrix:
                return matrix.GetPart(0);
            case ArrayType array:
                return array.Element;
            default:
                _problems.Add(place.Container, $"{Quote(container)} has no parts with numbers.");
                return null;
        }
    }

    private WgslType? VisitMember(MemberExpression member)
    {
        WgslType? container = Visit(member.Container);
        member.Container.TargetType = container;
        member.Phase = member.Container.Phase;
        switch (Follow(container))
        {
            case null:
                return null;
            case ReferenceType { Store: VectorType vector } reference:
                return SelectComponents(member, reference.Space, vector, [.. Enumerable.Range(0, vector.Size)], reference.Access);
            case ReferenceType reference:
                return FindMember(member, reference.Store) is { } type ? reference with { Store = type } : null;
            case SwizzleType view:
                // These are components of components.
                return SelectComponents(member, view.Space, view.Vector, view.Components, Access.ReadWrite);
            case VectorType vector:
                return FindComponents(member, vector) is { } components ? MakeComponents(vector, components.Length) : null;
            case var value:
                return FindMember(member, value);
        }
    }

    /// <summary>Takes some components out of a vector in memory, or out of some components that have been taken out of it.</summary>
    /// <param name="all">Which components there are to choose from. One of them can be there more than once.</param>
    private WgslType? SelectComponents(MemberExpression member, AddressSpace space, VectorType vector, int[] all, Access access)
    {
        if (FindComponents(member, vector with { Size = all.Length }) is not { } components)
            return null;
        if (components.Length == 1)
            return new ReferenceType(space, new ScalarType(vector.Component), access, IsComponent: true);
        if (access == Access.ReadWrite)
            return new SwizzleType(space, vector, [.. components.Select(component => all[component])]);

        // Where nothing can be stored, there is no place for several components at once. So these are a value.
        member.Container.TargetType = vector;
        return MakeComponents(vector, components.Length);
    }

    private static WgslType MakeComponents(VectorType vector, int count) => count == 1 ? new ScalarType(vector.Component) : vector with { Size = count };

    private WgslType? FindMember(MemberExpression member, WgslType container)
    {
        if (container.FindMember(member.Member.Text) is { } number)
            return container.GetPart(number);
        _problems.Add(member.Member, $"{Quote(container)} has no {ProblemList.Quote(member.Member.Text)}.");
        return null;
    }

    /// <summary>Finds which components of a vector the letters behind a point stand for.</summary>
    private int[]? FindComponents(MemberExpression member, VectorType vector)
    {
        string letters = member.Member.Text;
        foreach (string names in new[] { "xyzw"[..vector.Size], "rgba"[..vector.Size] })
        {
            if (letters.Length <= 4 && letters.All(names.Contains))
                return [.. letters.Select(letter => names.IndexOf(letter))];
        }

        string first = string.Join(", ", "xyzw"[..vector.Size].ToCharArray()), second = string.Join(", ", "rgba"[..vector.Size].ToCharArray());
        _problems.Add(member.Member, $"{Quote(vector)} has no {ProblemList.Quote(letters)}. There are {first}, or else {second}, and up to four of them can be taken at once.");
        return null;
    }

    private static string Describe(Declaration declaration) => declaration switch
    {
        FunctionDeclaration => "a function",
        StructDeclaration or AliasDeclaration => "a type",
        Parameter => "a parameter",
        VariableDeclaration { Kind: VariableKind.Var } => "a variable",
        _ => "a constant",
    };

    private static string Describe(PredeclaredKind kind) => kind switch
    {
        PredeclaredKind.Function => "a built-in function",
        PredeclaredKind.AccessMode => "an access mode",
        PredeclaredKind.AddressSpace => "an address space",
        PredeclaredKind.TexelFormat => "a texel format",
        _ => "a type",
    };
}
