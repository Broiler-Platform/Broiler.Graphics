using System;
using System.Collections.Generic;
using System.Globalization;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>What the components of a value are.</summary>
internal enum GlslBasicType : byte
{
    /// <summary>
    /// The type could not be worked out, and there is a message about it. Such a type fits everywhere,
    /// so that one mistake does not lead to ten messages.
    /// </summary>
    Unknown,
    Void,
    Float,
    Int,
    Bool,
    Sampler2D,
    SamplerCube,
    Structure,
}

/// <summary>
/// The type of a value. Precision is not part of it, because it never decides whether two types are
/// the same (GLSL ES 1.00, 4.5.2). Two structures are the same type only if they are the same definition.
/// </summary>
/// <param name="Columns">Columns of a matrix, or 1.</param>
/// <param name="Rows">Components of a vector or of a column of a matrix, or 1.</param>
/// <param name="Structure">The definition, if this is a structure or an array of them.</param>
/// <param name="ArraySize">Elements of an array, or 0 if it is none.</param>
internal readonly record struct GlslType(GlslBasicType Basic, int Columns = 1, int Rows = 1, GlslStructure? Structure = null, int ArraySize = 0)
{
    public static GlslType Unknown => default;

    public static GlslType Void { get; } = new(GlslBasicType.Void);

    public static GlslType Float { get; } = new(GlslBasicType.Float);

    public static GlslType Int { get; } = new(GlslBasicType.Int);

    public static GlslType Bool { get; } = new(GlslBasicType.Bool);

    public static GlslType Vector(GlslBasicType basic, int size) => new(basic, Rows: size);

    public static GlslType Matrix(int size) => new(GlslBasicType.Float, size, size);

    /// <summary>The type that a keyword stands for.</summary>
    public static GlslType Of(GlslTokenKind keyword) => keyword switch
    {
        GlslTokenKind.Void => Void,
        GlslTokenKind.Float => Float,
        GlslTokenKind.Int => Int,
        GlslTokenKind.Bool => Bool,
        GlslTokenKind.Vec2 => Vector(GlslBasicType.Float, 2),
        GlslTokenKind.Vec3 => Vector(GlslBasicType.Float, 3),
        GlslTokenKind.Vec4 => Vector(GlslBasicType.Float, 4),
        GlslTokenKind.IVec2 => Vector(GlslBasicType.Int, 2),
        GlslTokenKind.IVec3 => Vector(GlslBasicType.Int, 3),
        GlslTokenKind.IVec4 => Vector(GlslBasicType.Int, 4),
        GlslTokenKind.BVec2 => Vector(GlslBasicType.Bool, 2),
        GlslTokenKind.BVec3 => Vector(GlslBasicType.Bool, 3),
        GlslTokenKind.BVec4 => Vector(GlslBasicType.Bool, 4),
        GlslTokenKind.Mat2 => Matrix(2),
        GlslTokenKind.Mat3 => Matrix(3),
        GlslTokenKind.Mat4 => Matrix(4),
        GlslTokenKind.Sampler2D => new(GlslBasicType.Sampler2D),
        GlslTokenKind.SamplerCube => new(GlslBasicType.SamplerCube),
        _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, "This is not the name of a type."),
    };

    public bool IsUnknown => Basic == GlslBasicType.Unknown;

    public bool IsVoid => Basic == GlslBasicType.Void;

    public bool IsArray => ArraySize > 0;

    public bool IsStructure => Basic == GlslBasicType.Structure && !IsArray;

    public bool IsSampler => Basic is GlslBasicType.Sampler2D or GlslBasicType.SamplerCube;

    /// <summary>Numbers or truth values: a scalar, a vector or a matrix.</summary>
    public bool IsPlain => Basic is GlslBasicType.Float or GlslBasicType.Int or GlslBasicType.Bool && !IsArray;

    public bool IsScalar => IsPlain && Rows == 1;

    public bool IsVector => IsPlain && Rows > 1 && Columns == 1;

    public bool IsMatrix => IsPlain && Columns > 1;

    /// <summary>Something that one can calculate with.</summary>
    public bool IsNumeric => IsPlain && Basic != GlslBasicType.Bool;

    public bool ContainsArray => IsArray || (Structure?.ContainsArray ?? false);

    public bool ContainsSampler => SamplerCount > 0;

    /// <summary>
    /// How many numbers or truth values it takes. A few nested arrays can ask for more than any number
    /// type holds, so this stops growing at <see cref="GlslStructure.LargestSize"/>.
    /// </summary>
    public long Size => ForAllElements(Structure?.Size ?? (IsUnknown || IsVoid ? 0 : Columns * Rows));

    /// <summary>How many samplers there are in it, with the same limit.</summary>
    public long SamplerCount => ForAllElements(Structure?.SamplerCount ?? (IsSampler ? 1 : 0));

    /// <summary>The number of things that <c>[]</c> chooses from, or 0 if it cannot be used.</summary>
    public int IndexCount => IsArray ? ArraySize : IsMatrix ? Columns : IsVector ? Rows : 0;

    /// <summary>What <c>[]</c> gives: an element of an array, a column of a matrix, a component of a vector.</summary>
    public GlslType Element => IsArray ? this with { ArraySize = 0 } : IsMatrix ? this with { Columns = 1 } : new(Basic);

    public GlslType ArrayOf(int size) => this with { ArraySize = size };

    private long ForAllElements(long count) => IsArray ? Math.Min(count, GlslStructure.LargestSize / ArraySize) * ArraySize : count;

    /// <summary>The name as a shader writes it, such as <c>vec3</c> or <c>float[4]</c>.</summary>
    public override string ToString()
    {
        string name = Basic switch
        {
            GlslBasicType.Unknown => "unknown",
            GlslBasicType.Void => "void",
            GlslBasicType.Structure => Structure!.Name.Length > 0 ? Structure.Name : "struct",
            GlslBasicType.Sampler2D => "sampler2D",
            GlslBasicType.SamplerCube => "samplerCube",
            _ when Columns > 1 => Columns == Rows ? $"mat{Columns}" : $"mat{Columns}x{Rows}",
            GlslBasicType.Float => Rows > 1 ? $"vec{Rows}" : "float",
            GlslBasicType.Int => Rows > 1 ? $"ivec{Rows}" : "int",
            _ => Rows > 1 ? $"bvec{Rows}" : "bool",
        };
        return IsArray ? string.Create(CultureInfo.InvariantCulture, $"{name}[{ArraySize}]") : name;
    }
}

/// <summary>A field of a structure.</summary>
/// <param name="Offset">How many components of the structure come before this field.</param>
internal sealed record GlslField(string Name, GlslType Type, GlslPrecision Precision, int Index, long Offset);

/// <summary>A structure that the shader defines, or <c>gl_DepthRangeParameters</c>.</summary>
/// <param name="name">Empty if it has none.</param>
/// <param name="isLocal">Defined inside of a function, so there can be others with the same name.</param>
internal sealed class GlslStructure(string name, bool isLocal = false) : GlslSymbol(name)
{
    /// <summary>More components than any shader can use, and few enough to calculate with.</summary>
    public const long LargestSize = 1L << 40;

    private readonly List<GlslField> _fields = [];
    private readonly Dictionary<string, GlslField> _byName = new(StringComparer.Ordinal);

    public bool IsLocal { get; } = isLocal;

    public IReadOnlyList<GlslField> Fields => _fields;

    public bool ContainsArray { get; private set; }

    public long SamplerCount { get; private set; }

    /// <summary>The type of a field could not be worked out, so the size is not right either.</summary>
    public bool ContainsUnknown { get; private set; }

    /// <summary>1 if no field is a structure, else one more than the deepest of them.</summary>
    public int Nesting { get; private set; } = 1;

    /// <summary>Components of all fields together, up to <see cref="LargestSize"/>.</summary>
    public long Size { get; private set; }

    public GlslField? Find(string field) => _byName.GetValueOrDefault(field);

    /// <summary>Adds a field. Answers false if there is one of that name already.</summary>
    public bool TryAdd(string field, GlslType type, GlslPrecision precision)
    {
        var added = new GlslField(field, type, precision, _fields.Count, Size);
        if (!_byName.TryAdd(field, added))
            return false;
        _fields.Add(added);
        ContainsArray |= type.ContainsArray;
        SamplerCount = Math.Min(SamplerCount + type.SamplerCount, LargestSize);
        ContainsUnknown |= type.IsUnknown || (type.Structure?.ContainsUnknown ?? false);
        Nesting = Math.Max(Nesting, (type.Structure?.Nesting ?? 0) + 1);
        Size = Math.Min(Size + type.Size, LargestSize);
        return true;
    }
}
