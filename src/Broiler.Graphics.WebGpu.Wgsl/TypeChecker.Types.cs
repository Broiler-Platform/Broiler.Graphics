using System;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

internal sealed partial class TypeChecker
{
    /// <summary>How many arrays and structures can be in each other. The specification asks for 15, and Chrome has this limit.</summary>
    private const int MostDepth = 255;

    /// <summary>Finds the type that an expression stands for.</summary>
    /// <returns>The type, or null if something is wrong. Then a problem says what.</returns>
    private WgslType? ReadType(Expression expression)
    {
        if (expression is not NameExpression name)
        {
            _problems.Add(expression, "This is a value, and there has to be a type here.");
            return null;
        }

        string text = name.Name.Text;
        switch (name.Declaration)
        {
            case AliasDeclaration or StructDeclaration:
                return CheckTemplateList(name, 0, 0) ? name.Declaration.ResolvedType : null;
            case not null:
                _problems.Add(name, $"{ProblemList.Quote(text)} is {Describe(name.Declaration)}, and there has to be a type here.");
                return null;
        }

        PredeclaredKind kind = Predeclared.Find(text);
        switch (kind)
        {
            case PredeclaredKind.None:
                return null;
            case PredeclaredKind.TypeGenerator:
                return MakeType(name);
            case PredeclaredKind.Type or PredeclaredKind.TypeAlias:
                WgslType type = FindType(text);
                return CheckTemplateList(name, 0, 0) && CheckExtension(name, text, type.Scalar == Scalars.F16 ? Extensions.F16 : Extensions.None) ? type : null;
            default:
                _problems.Add(name, $"{ProblemList.Quote(text)} is {Describe(kind)}, and there has to be a type here.");
                return null;
        }
    }

    /// <summary>A type that WGSL declares itself, and that needs no template list.</summary>
    private static WgslType FindType(string name) => name switch
    {
        "bool" => ScalarType.Bool,
        "i32" => new ScalarType(Scalars.I32),
        "u32" => new ScalarType(Scalars.U32),
        "f32" => new ScalarType(Scalars.F32),
        "f16" => new ScalarType(Scalars.F16),
        "sampler" => new SamplerType(IsComparison: false),
        "sampler_comparison" => new SamplerType(IsComparison: true),
        ['v', 'e', 'c', var size, var scalar] => new VectorType(size - '0', FindScalar(scalar)),
        ['m', 'a', 't', var columns, 'x', var rows, var scalar] => new MatrixType(columns - '0', rows - '0', FindScalar(scalar)),
        _ => new TextureType(name),
    };

    /// <summary>What the last letter stands for in names such as <c>vec2f</c>.</summary>
    private static Scalars FindScalar(char letter) => letter switch
    {
        'i' => Scalars.I32,
        'u' => Scalars.U32,
        'f' => Scalars.F32,
        _ => Scalars.F16,
    };

    /// <summary>Makes a type out of a name and its template list.</summary>
    private WgslType? MakeType(NameExpression name)
    {
        string text = name.Name.Text;
        Expression[] arguments = name.TemplateArguments;
        bool isStorageTexture = text.StartsWith("texture_storage_", StringComparison.Ordinal);
        (int least, int most) = text switch
        {
            "array" => (1, 2),
            "ptr" => (2, 3),
            "buffer" => (0, 1),
            _ when isStorageTexture => (2, 2),
            _ => (1, 1),
        };
        if (!CheckTemplateList(name, least, most))
            return null;

        switch (text)
        {
            case "array":
                return MakeArray(name);
            case "ptr":
                return MakePointer(name);
            case "buffer":
                return MakeBuffer(arguments);
            case "atomic":
                return ReadType(arguments[0]) is { } content && CheckAtomic(arguments[0], content) ? new AtomicType(content) : null;
            case ['v', 'e', 'c', var size]:
                return ReadScalar(name, Scalars.All) is { } component ? new VectorType(size - '0', component) : null;
            case ['m', 'a', 't', var columns, 'x', var rows]:
                return ReadScalar(name, Scalars.Floats) is { } element ? new MatrixType(columns - '0', rows - '0', element) : null;
            case var _ when isStorageTexture:
                string? format = ReadEnumerant(arguments[0], PredeclaredKind.TexelFormat);
                string? access = ReadEnumerant(arguments[1], PredeclaredKind.AccessMode);
                return format is null || access is null ? null : new TextureType(text, FindChannel(format), format, FindAccess(access));
            default:
                return ReadScalar(name, Scalars.F32 | Scalars.I32 | Scalars.U32) is { } channel ? new TextureType(text, channel) : null;
        }
    }

    private ArrayType? MakeArray(NameExpression name)
    {
        WgslType? element = ReadType(name.TemplateArguments[0]);
        Count? count = null;
        if (name.TemplateArguments is [_, var size])
        {
            count = ReadCount(size);
            if (count is null)
                return null;
        }

        if (element is null)
            return null;
        if (!CanBePart(element))
        {
            _problems.Add(name.TemplateArguments[0], $"An array cannot have elements of the type {Quote(element)}.");
            return null;
        }

        return CheckDepth(name, new ArrayType(element, count));
    }

    private BufferType? MakeBuffer(Expression[] arguments)
    {
        if (arguments is not [var size])
            return new BufferType(null);
        if (ReadCount(size) is not { } count)
            return null;
        int unit = (_extensions & Extensions.F16) != 0 ? 2 : 4;
        if (count.Value % unit == 0)
            return new BufferType(count);
        _problems.Add(size, $"The size of a buffer has to be a multiple of {unit}.");
        return null;
    }

    private PointerType? MakePointer(NameExpression name)
    {
        AddressSpace space = ReadAddressSpace(name.TemplateArguments[0]);
        WgslType? store = ReadType(name.TemplateArguments[1]);
        Access access = ReadAccess(space, name.TemplateArguments.ElementAtOrDefault(2));
        if (space == AddressSpace.None || access == Access.None || store is null)
            return null;
        if (FindStoreProblem(space, access, store, isPointer: true) is not { } problem)
            return new PointerType(space, store, access);
        _problems.Add(name.TemplateArguments[1], problem);
        return null;
    }

    private StructType? MakeStruct(StructDeclaration structure)
    {
        var members = new (string Name, WgslType Type)[structure.Members.Length];
        bool isRight = true;
        for (int i = 0; i < members.Length; i++)
        {
            StructMember member = structure.Members[i];
            Visit(member.Attributes);
            WgslType? type = ReadType(member.Type);
            if (type is not null && !CanBePart(type) && (i < members.Length - 1 || type is not ArrayType { Count: null }))
            {
                _problems.Add(member.Type, type is ArrayType { Count: null } ? "Only the last member can be an array without a size." : $"A member cannot have the type {Quote(type)}.");
                type = null;
            }

            isRight &= type is not null;
            if (type is not null)
                members[i] = (member.Name.Text, type);
        }

        return isRight ? CheckDepth(structure.Name, new StructType(structure.Name.Text, members)) : null;
    }

    /// <summary>Whether arrays and structures can have a type in them.</summary>
    private static bool CanBePart(WgslType type) => type is { Footprint: Phase.Module } and not BufferType;

    private T? CheckDepth<T>(NameExpression place, T type)
        where T : WgslType => CheckDepth(place.Name, type);

    private T? CheckDepth<T>(Name place, T type)
        where T : WgslType
    {
        if (type.Depth <= MostDepth)
            return type;
        _problems.Add(place, $"Too many types are in each other here. There can be {MostDepth}.");
        return null;
    }

    /// <summary>Reads the only template argument of a type, which is a scalar type.</summary>
    /// <param name="possible">What it can be.</param>
    private Scalars? ReadScalar(NameExpression name, Scalars possible)
    {
        WgslType? type = ReadType(name.TemplateArguments[0]);
        if (type is ScalarType { Kind: var kind } && (kind & possible) != 0)
            return kind;
        if (type is not null)
            _problems.Add(name.TemplateArguments[0], $"There is no {ProblemList.Quote(name.Name.Text)} of {Quote(type)}.");
        return null;
    }

    private bool CheckAtomic(Expression place, WgslType content)
    {
        if (content is ScalarType { Kind: Scalars.I32 or Scalars.U32 })
            return true;
        if (content is VectorType { Size: 2, Component: Scalars.U32 })
            return CheckExtension(place, $"atomic<{content}>", Extensions.AtomicVec2uMinMax);
        _problems.Add(place, $"There is no 'atomic' of {Quote(content)}.");
        return false;
    }

    /// <summary>Reads how many elements an array has, or how many bytes a buffer.</summary>
    /// <returns>The number, or null if something is wrong with it.</returns>
    private Count? ReadCount(Expression expression)
    {
        if (VisitValue(expression) is not { } type)
            return null;
        if (type is not ScalarType { Kind: Scalars.AbstractInt or Scalars.I32 or Scalars.U32 })
        {
            _problems.Add(expression, $"A size has to be a whole number, and not {Quote(type)}.");
            return null;
        }

        expression.TargetType = Conversion.MakeConcrete(type);
        CheckPhase(expression, Phase.Pipeline);
        switch (expression.Phase)
        {
            case Phase.Module when FindInteger(expression, type) is { } value:
                if (value > 0)
                    return new Count(value, null);
                _problems.Add(expression, $"A size has to be at least 1, and not {value}.");
                return null;
            case Phase.Pipeline:
                return new Count(0, expression is NameExpression { HasParentheses: false } name ? name.Declaration : expression);
            default:
                return null;
        }
    }

    private AddressSpace ReadAddressSpace(Expression expression) => ReadEnumerant(expression, PredeclaredKind.AddressSpace) switch
    {
        "function" => AddressSpace.Function,
        "private" => AddressSpace.Private,
        "workgroup" => AddressSpace.Workgroup,
        "uniform" => AddressSpace.Uniform,
        "storage" => AddressSpace.Storage,
        "immediate" => AddressSpace.Immediate,
        _ => AddressSpace.None,
    };

    /// <summary>Reads how memory can be accessed. Only for the address space storage, a module can say that.</summary>
    /// <param name="expression">What it says, or null if it says nothing.</param>
    private Access ReadAccess(AddressSpace space, Expression? expression)
    {
        if (expression is null)
            return (space & (AddressSpace.Function | AddressSpace.Private | AddressSpace.Workgroup)) != 0 ? Access.ReadWrite : Access.Read;
        if (ReadEnumerant(expression, PredeclaredKind.AccessMode) is not { } name || space == AddressSpace.None)
            return Access.None;
        Access access = FindAccess(name);
        if (space == AddressSpace.Storage && access != Access.Write)
            return access;
        _problems.Add(expression, space == AddressSpace.Storage ? "Memory in the address space 'storage' is either 'read' or 'read_write'." : $"Only the address space 'storage' can have an access mode, and not {Quote(space)}.");
        return Access.None;
    }

    private static Access FindAccess(string name) => name switch
    {
        "read" => Access.Read,
        "write" => Access.Write,
        _ => Access.ReadWrite,
    };

    /// <summary>What a shader gets for each channel of a texel.</summary>
    private static Scalars FindChannel(string format) => format switch
    {
        [.., 'u', 'i', 'n', 't'] => Scalars.U32,
        [.., 's', 'i', 'n', 't'] => Scalars.I32,
        _ => Scalars.F32,
    };

    /// <summary>Reads one of the names that mean something only in a template list, such as <c>read</c>.</summary>
    private string? ReadEnumerant(Expression expression, PredeclaredKind kind)
    {
        if (expression is NameExpression { Declaration: null, TemplateArguments: [], Name.Text: var text })
        {
            PredeclaredKind found = Predeclared.Find(text);
            if (found == kind)
                return text;
            if (found == PredeclaredKind.None)
                return null;
        }

        _problems.Add(expression, $"There has to be {Describe(kind)} here.");
        return null;
    }

    /// <summary>Says why memory cannot have a type, or returns null if it can.</summary>
    /// <param name="isPointer">Whether this is about a pointer. It can also be to a part of a buffer, and how large that is shows only when the shader runs.</param>
    private static string? FindStoreProblem(AddressSpace space, Access access, WgslType type, bool isPointer)
    {
        if (space == AddressSpace.Handle)
            return type is TextureType or SamplerType ? null : $"Only textures and samplers need no address space. {Quote(type)} needs one, such as 'private'.";

        string? reason = type switch
        {
            TextureType or SamplerType => "Textures and samplers have none",
            PointerType => "Pointers have none",
            _ when (space & (AddressSpace.Function | AddressSpace.Private | AddressSpace.Immediate)) != 0 && !type.IsConstructible => "It is not constructible",
            _ when (space & (AddressSpace.Uniform | AddressSpace.Storage | AddressSpace.Immediate)) != 0 && !type.IsHostShareable => "It is not host-shareable",
            _ when space == AddressSpace.Immediate && (type.Contents & Contents.Arrays) != 0 => "There can be no arrays",
            _ when space == AddressSpace.Uniform && (type.Contents & Contents.Atomics) != 0 => "There can be no atomics",
            _ when space == AddressSpace.Storage && (type.Contents & Contents.Atomics) != 0 && access != Access.ReadWrite => "Atomics need the access mode 'read_write'",
            _ when space == AddressSpace.Workgroup && (type.Contents & Contents.LongAtomics) != 0 => "Atomics with 64 bits can only be in 'storage'",
            _ when (space & (AddressSpace.Uniform | AddressSpace.Workgroup)) != 0 && type.Footprint == Phase.Run && !isPointer => "Its size is not known",
            _ => null,
        };
        return reason is null ? null : $"{Quote(type)} cannot be in the address space {Quote(space)}. {reason}.";
    }

    /// <summary>Checks how long the template list behind a name is.</summary>
    private bool CheckTemplateList(NameExpression name, int least, int most)
    {
        int length = name.TemplateArguments.Length;
        if (length >= least && length <= most)
            return true;
        string text = ProblemList.Quote(name.Name.Text);
        string needed = least == most ? $"{most}" : $"{least} or {most}";
        _problems.Add(name, most == 0 ? $"{text} cannot have a template list." : $"{text} needs a template list with {needed} {(most == 1 ? "part" : "parts")}, and this one has {length}.");
        return false;
    }

    /// <summary>Checks that the module enables what it needs for something.</summary>
    private bool CheckExtension(Expression place, string name, Extensions needed)
    {
        if ((needed & ~_extensions) == 0)
            return true;
        _problems.Add(place, $"{ProblemList.Quote(name)} needs 'enable {ExtensionTable.All.First(extension => extension.Extension == needed).Name};'.");
        return false;
    }

    /// <summary>Finds the value of a whole number that is known when the module is created, as far as it is made of other whole numbers.</summary>
    /// <param name="type">The type that the value gets.</param>
    /// <returns>The value, or null if this method cannot find it, or if it does not fit its type.</returns>
    private long? FindInteger(Expression expression, WgslType? type)
    {
        if (expression.Phase != Phase.Module || type is not ScalarType { Kind: var kind })
            return null;
        long? value = expression switch
        {
            LiteralExpression { Type: ScalarType { Kind: Scalars.AbstractInt or Scalars.I32 or Scalars.U32 } } literal => literal.Token.Integer,
            NameExpression { Declaration: { } declaration } when _integers.TryGetValue(declaration, out long known) => known,
            UnaryExpression { Sign: TokenKind.Minus } unary when FindInteger(unary.Operand, unary.Type) is { } operand and not long.MinValue => -operand,
            CallExpression { Callee.Name.Text: "i32" or "u32", Arguments: [var argument] } => FindInteger(argument, argument.Type),
            BinaryExpression binary when FindInteger(binary.Left, binary.Type) is { } left && FindInteger(binary.Right, binary.Type) is { } right => Calculate(binary.Sign, left, right),
            _ => null,
        };
        return kind switch
        {
            Scalars.AbstractInt => value,
            Scalars.I32 when value is >= int.MinValue and <= int.MaxValue => value,
            Scalars.U32 when value is >= 0 and <= uint.MaxValue => value,
            _ => null,
        };
    }

    private static long? Calculate(TokenKind sign, long left, long right)
    {
        try
        {
            return sign switch
            {
                TokenKind.Plus => checked(left + right),
                TokenKind.Minus => checked(left - right),
                TokenKind.Star => checked(left * right),
                TokenKind.ForwardSlash => left / right,
                TokenKind.Modulo => left % right,
                _ => null,
            };
        }
        catch (ArithmeticException)
        {
            return null;
        }
    }
}
