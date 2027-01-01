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
    UInt,
    Bool,

    // Samplers, from the first to the last, in the same order as their keywords.
    Sampler2D,
    SamplerCube,
    Sampler3D,
    Sampler2DArray,
    Sampler2DShadow,
    SamplerCubeShadow,
    Sampler2DArrayShadow,
    ISampler2D,
    ISamplerCube,
    ISampler3D,
    ISampler2DArray,
    USampler2D,
    USamplerCube,
    USampler3D,
    USampler2DArray,
    Structure,

    /// <summary>A block of uniforms, under the name that it has in the shader. Only its fields can be used.</summary>
    Block,
}

/// <summary>
/// The type of a value. Precision is not part of it, because it never decides whether two types are
/// the same (GLSL ES 1.00, 4.5.2). Two structures are the same type only if they are the same definition.
/// </summary>
/// <param name="Columns">Columns of a matrix, or 1.</param>
/// <param name="Rows">Components of a vector or of a column of a matrix, or 1.</param>
/// <param name="Structure">The definition, if this is a structure or a block, or an array of them.</param>
/// <param name="ArraySize">Elements of an array, 0 if it is none, or <see cref="Open"/>.</param>
internal readonly record struct GlslType(GlslBasicType Basic, int Columns = 1, int Rows = 1, GlslStructure? Structure = null, int ArraySize = 0)
{
    /// <summary>The size of an array in <c>float[] a</c>, before its first value says how many elements there are.</summary>
    public const int Open = -1;

    private static readonly string[] SamplerNames =
    [
        "sampler2D", "samplerCube", "sampler3D", "sampler2DArray", "sampler2DShadow", "samplerCubeShadow", "sampler2DArrayShadow",
        "isampler2D", "isamplerCube", "isampler3D", "isampler2DArray", "usampler2D", "usamplerCube", "usampler3D", "usampler2DArray",
    ];

    public static GlslType Unknown => default;

    public static GlslType Void { get; } = new(GlslBasicType.Void);

    public static GlslType Float { get; } = new(GlslBasicType.Float);

    public static GlslType Int { get; } = new(GlslBasicType.Int);

    public static GlslType UInt { get; } = new(GlslBasicType.UInt);

    public static GlslType Bool { get; } = new(GlslBasicType.Bool);

    public static GlslType Vector(GlslBasicType basic, int size) => new(basic, Rows: size);

    public static GlslType Matrix(int columns, int rows) => new(GlslBasicType.Float, columns, rows);

    /// <summary>The type that a keyword stands for.</summary>
    public static GlslType Of(GlslTokenKind keyword) => keyword switch
    {
        GlslTokenKind.Void => Void,
        GlslTokenKind.Float => Float,
        GlslTokenKind.Int => Int,
        GlslTokenKind.UInt => UInt,
        GlslTokenKind.Bool => Bool,
        GlslTokenKind.Vec2 => Vector(GlslBasicType.Float, 2),
        GlslTokenKind.Vec3 => Vector(GlslBasicType.Float, 3),
        GlslTokenKind.Vec4 => Vector(GlslBasicType.Float, 4),
        GlslTokenKind.IVec2 => Vector(GlslBasicType.Int, 2),
        GlslTokenKind.IVec3 => Vector(GlslBasicType.Int, 3),
        GlslTokenKind.IVec4 => Vector(GlslBasicType.Int, 4),
        GlslTokenKind.UVec2 => Vector(GlslBasicType.UInt, 2),
        GlslTokenKind.UVec3 => Vector(GlslBasicType.UInt, 3),
        GlslTokenKind.UVec4 => Vector(GlslBasicType.UInt, 4),
        GlslTokenKind.BVec2 => Vector(GlslBasicType.Bool, 2),
        GlslTokenKind.BVec3 => Vector(GlslBasicType.Bool, 3),
        GlslTokenKind.BVec4 => Vector(GlslBasicType.Bool, 4),
        GlslTokenKind.Mat2 => Matrix(2, 2),
        GlslTokenKind.Mat2x3 => Matrix(2, 3),
        GlslTokenKind.Mat2x4 => Matrix(2, 4),
        GlslTokenKind.Mat3x2 => Matrix(3, 2),
        GlslTokenKind.Mat3 => Matrix(3, 3),
        GlslTokenKind.Mat3x4 => Matrix(3, 4),
        GlslTokenKind.Mat4x2 => Matrix(4, 2),
        GlslTokenKind.Mat4x3 => Matrix(4, 3),
        GlslTokenKind.Mat4 => Matrix(4, 4),
        >= GlslTokenKind.Sampler2D and <= GlslTokenKind.USampler2DArray => new(GlslBasicType.Sampler2D + (keyword - GlslTokenKind.Sampler2D)),
        _ => throw new ArgumentOutOfRangeException(nameof(keyword), keyword, "This is not the name of a type."),
    };

    public bool IsUnknown => Basic == GlslBasicType.Unknown;

    public bool IsVoid => Basic == GlslBasicType.Void;

    public bool IsArray => ArraySize != 0;

    /// <summary>An array whose size is not known yet.</summary>
    public bool IsOpen => ArraySize == Open;

    public bool IsStructure => Basic == GlslBasicType.Structure && !IsArray;

    /// <summary>A block of uniforms, or an array of them.</summary>
    public bool IsBlock => Basic == GlslBasicType.Block;

    public bool IsSampler => Basic is >= GlslBasicType.Sampler2D and <= GlslBasicType.USampler2DArray;

    /// <summary>A sampler that compares what it finds in a depth texture with a number, and gives the result.</summary>
    public bool IsShadowSampler => Basic is >= GlslBasicType.Sampler2DShadow and <= GlslBasicType.Sampler2DArrayShadow;

    /// <summary>What the numbers of a texture are for a sampler of this type.</summary>
    public GlslBasicType SampledType => Basic >= GlslBasicType.USampler2D ? GlslBasicType.UInt : Basic >= GlslBasicType.ISampler2D ? GlslBasicType.Int : GlslBasicType.Float;

    /// <summary>Numbers or truth values: a scalar, a vector or a matrix.</summary>
    public bool IsPlain => Basic is >= GlslBasicType.Float and <= GlslBasicType.Bool && !IsArray;

    public bool IsScalar => IsPlain && Rows == 1;

    public bool IsVector => IsPlain && Rows > 1 && Columns == 1;

    public bool IsMatrix => IsPlain && Columns > 1;

    /// <summary>Something that one can calculate with.</summary>
    public bool IsNumeric => IsPlain && Basic != GlslBasicType.Bool;

    /// <summary>One or more whole numbers, with a sign or without.</summary>
    public bool IsWhole => Basic is GlslBasicType.Int or GlslBasicType.UInt && !IsArray;

    public bool ContainsArray => IsArray || (Structure?.ContainsArray ?? false);

    /// <summary>It is an array or a matrix, or a structure with one of them in it. To a driver, a matrix is an array of its columns.</summary>
    public bool HasElements => IsArray || Columns > 1 || (Structure?.HasElements ?? false);

    public bool ContainsSampler => SamplerCount > 0;

    /// <summary>
    /// How many numbers or truth values it takes. A few nested arrays can ask for more than any number
    /// type holds, so this stops growing at <see cref="GlslStructure.LargestSize"/>.
    /// </summary>
    public long Size => ForAllElements(Structure?.Size ?? (IsUnknown || IsVoid ? 0 : Columns * Rows));

    /// <summary>How many samplers there are in it, with the same limit.</summary>
    public long SamplerCount => ForAllElements(Structure?.SamplerCount ?? (IsSampler ? 1 : 0));

    /// <summary>
    /// How many vectors of four numbers it takes if no two things share one, with the same limit. Samplers take none.
    /// </summary>
    public long VectorCount => ForAllElements(Structure?.VectorCount ?? (IsUnknown || IsVoid || IsSampler ? 0 : Columns));

    /// <summary>The number of things that <c>[]</c> chooses from, or 0 if it cannot be used.</summary>
    public int IndexCount => IsArray ? ArraySize : IsMatrix ? Columns : IsVector ? Rows : 0;

    /// <summary>What <c>[]</c> gives: an element of an array, a column of a matrix, a component of a vector.</summary>
    public GlslType Element => IsArray ? this with { ArraySize = 0 } : IsMatrix ? this with { Columns = 1 } : new(Basic);

    public GlslType ArrayOf(int size) => this with { ArraySize = size };

    private long ForAllElements(long count) => ArraySize > 0 ? Math.Min(count, GlslStructure.LargestSize / ArraySize) * ArraySize : count;

    /// <summary>The name as a shader writes it, such as <c>vec3</c> or <c>float[4]</c>.</summary>
    public override string ToString()
    {
        string name = Basic switch
        {
            GlslBasicType.Unknown => "unknown",
            GlslBasicType.Void => "void",
            GlslBasicType.Structure => Structure!.Name.Length > 0 ? Structure.Name : "struct",
            GlslBasicType.Block => $"uniform {Structure!.Name}",
            _ when IsSampler => SamplerNames[Basic - GlslBasicType.Sampler2D],
            _ when Columns > 1 => Columns == Rows ? $"mat{Columns}" : $"mat{Columns}x{Rows}",
            GlslBasicType.Float => Rows > 1 ? $"vec{Rows}" : "float",
            GlslBasicType.Int => Rows > 1 ? $"ivec{Rows}" : "int",
            GlslBasicType.UInt => Rows > 1 ? $"uvec{Rows}" : "uint",
            _ => Rows > 1 ? $"bvec{Rows}" : "bool",
        };
        return IsOpen ? name + "[]" : IsArray ? string.Create(CultureInfo.InvariantCulture, $"{name}[{ArraySize}]") : name;
    }
}

/// <summary>A field of a structure.</summary>
/// <param name="Offset">How many components of the structure come before this field.</param>
/// <param name="IsRowMajor">The matrices in this uniform of a block lie in the buffer row by row.</param>
internal sealed record GlslField(string Name, GlslType Type, GlslPrecision Precision, int Index, long Offset, bool IsRowMajor = false);

/// <summary>A structure that the shader defines, <c>gl_DepthRangeParameters</c>, or what is in a block of uniforms.</summary>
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

    /// <summary>One of the fields has <see cref="GlslType.HasElements"/>.</summary>
    public bool HasElements { get; private set; }

    public long SamplerCount { get; private set; }

    /// <summary>The type of a field could not be worked out, so the size is not right either.</summary>
    public bool ContainsUnknown { get; private set; }

    /// <summary>1 if no field is a structure, else one more than the deepest of them.</summary>
    public int Nesting { get; private set; } = 1;

    /// <summary>Components of all fields together, up to <see cref="LargestSize"/>.</summary>
    public long Size { get; private set; }

    /// <summary>The sum of <see cref="GlslType.VectorCount"/> of all fields, up to <see cref="LargestSize"/>.</summary>
    public long VectorCount { get; private set; }

    public GlslField? Find(string field) => _byName.GetValueOrDefault(field);

    /// <summary>Adds a field. Answers false if there is one of that name already.</summary>
    public bool TryAdd(string field, GlslType type, GlslPrecision precision, bool isRowMajor = false)
    {
        var added = new GlslField(field, type, precision, _fields.Count, Size, isRowMajor);
        if (!_byName.TryAdd(field, added))
            return false;
        _fields.Add(added);
        ContainsArray |= type.ContainsArray;
        HasElements |= type.HasElements;
        SamplerCount = Math.Min(SamplerCount + type.SamplerCount, LargestSize);
        ContainsUnknown |= type.IsUnknown || (type.Structure?.ContainsUnknown ?? false);
        Nesting = Math.Max(Nesting, (type.Structure?.Nesting ?? 0) + 1);
        Size = Math.Min(Size + type.Size, LargestSize);
        VectorCount = Math.Min(VectorCount + type.VectorCount, LargestSize);
        return true;
    }
}
