using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>Things that not all memory can have, wherever they are in a type.</summary>
[Flags]
internal enum IrContents
{
    None = 0,
    Bools = 1 << 0,
    Atomics = 1 << 1,
    Arrays = 1 << 2,

    /// <summary>Memory of which only a buffer knows the size, or what is in it.</summary>
    Open = 1 << 3,

    /// <summary>What no memory has: textures, samplers and pointers.</summary>
    Handles = 1 << 4,
}

/// <summary>A type of the IR. Two of them are equal if they are the same type.</summary>
/// <remarks>They are written as in WGSL, except that the names of structures have a dollar sign in front of them. A module can call one of its structures <c>f32</c>.</remarks>
public abstract record IrType
{
    /// <summary>That of an instruction without a value, and of a function that returns nothing.</summary>
    public static IrType None { get; } = new Nothing();

    /// <summary>In memory, it can only be at offsets that are a multiple of this. It is 0 for what has no place there, and for a buffer, which can be anywhere.</summary>
    public virtual uint Alignment => 0;

    /// <summary>How many bytes it has in memory. It is null if a buffer decides that, and for what has no place there.</summary>
    public virtual uint? Size => null;

    internal virtual IrContents Contents => IrContents.Handles;

    /// <summary>Whether there are values of it. Otherwise, there is only memory that holds it, or not even that.</summary>
    internal bool IsConstructible => (Contents & ~(IrContents.Bools | IrContents.Arrays)) == 0;

    /// <summary>The scalar type of a scalar, a vector or a matrix. It is null for everything else.</summary>
    internal virtual ShaderScalar? Scalar => null;

    /// <summary>The same with another scalar type, if it is a scalar, a vector or a matrix.</summary>
    internal virtual IrType With(ShaderScalar scalar) => this;

    /// <summary>How many parts a value has: components, columns, elements or members. It is null if a buffer decides that.</summary>
    internal virtual uint? PartCount => 0;

    /// <summary>The type of the part with this number.</summary>
    internal virtual IrType GetPart(uint index) => throw new InvalidOperationException($"'{this}' has no parts.");

    public abstract override string ToString();

    private protected static uint RoundUp(uint alignment, uint size) => (size + alignment - 1) / alignment * alignment;

    private protected static uint SizeOf(ShaderScalar scalar) => scalar == ShaderScalar.F16 ? 2u : 4;

    private protected static string GetName(ShaderScalar scalar) => $"{scalar}".ToLowerInvariant();

    private sealed record Nothing : IrType
    {
        public override string ToString() => "nothing";
    }
}

/// <summary>A single number, or a truth value.</summary>
public sealed record IrScalarType(ShaderScalar Kind) : IrType
{
    public static IrScalarType Bool { get; } = new(ShaderScalar.Bool);

    public static IrScalarType I32 { get; } = new(ShaderScalar.I32);

    public static IrScalarType U32 { get; } = new(ShaderScalar.U32);

    public static IrScalarType F32 { get; } = new(ShaderScalar.F32);

    public static IrScalarType F16 { get; } = new(ShaderScalar.F16);

    public override uint Alignment => SizeOf(Kind);

    public override uint? Size => SizeOf(Kind);

    internal override IrContents Contents => Kind == ShaderScalar.Bool ? IrContents.Bools : IrContents.None;

    internal override ShaderScalar? Scalar => Kind;

    internal override IrType With(ShaderScalar scalar) => new IrScalarType(scalar);

    public override string ToString() => GetName(Kind);
}

/// <param name="Count">How many components it has, from 2 to 4.</param>
public sealed record IrVectorType(int Count, ShaderScalar Kind) : IrType
{
    public override uint Alignment => (Count == 2 ? 2u : 4) * SizeOf(Kind);

    public override uint? Size => (uint)Count * SizeOf(Kind);

    internal override IrContents Contents => GetPart(0).Contents;

    internal override ShaderScalar? Scalar => Kind;

    internal override IrType With(ShaderScalar scalar) => this with { Kind = scalar };

    internal override uint? PartCount => (uint)Count;

    internal override IrType GetPart(uint index) => new IrScalarType(Kind);

    public override string ToString() => $"vec{Count}<{GetName(Kind)}>";
}

/// <summary>In memory, it lies there like an array of its columns.</summary>
public sealed record IrMatrixType(int Columns, int Rows, ShaderScalar Kind) : IrType
{
    public override uint Alignment => Column.Alignment;

    public override uint? Size => (uint)Columns * Stride;

    /// <summary>How many bytes there are from the beginning of one column to that of the next.</summary>
    public uint Stride => RoundUp(Alignment, Column.Size!.Value);

    internal IrVectorType Column => new(Rows, Kind);

    internal override IrContents Contents => IrContents.None;

    internal override ShaderScalar? Scalar => Kind;

    internal override IrType With(ShaderScalar scalar) => this with { Kind = scalar };

    internal override uint? PartCount => (uint)Columns;

    internal override IrType GetPart(uint index) => Column;

    public override string ToString() => $"mat{Columns}x{Rows}<{GetName(Kind)}>";
}

/// <summary>Memory that invocations can change together. There are no values of this type.</summary>
/// <param name="Content">i32, u32 or vec2&lt;u32>.</param>
public sealed record IrAtomicType(IrType Content) : IrType
{
    public override uint Alignment => Content.Alignment;

    public override uint? Size => Content.Size;

    internal override IrContents Contents => IrContents.Atomics;

    public override string ToString() => $"atomic<{Content}>";
}

/// <param name="Count">How many elements there are. It is null if the size of a buffer decides that.</param>
public sealed record IrArrayType(IrType Element, uint? Count) : IrType
{
    // Arrays can be in each other very often. So these are not calculated again each time.
    public override uint Alignment { get; } = Element.Alignment;

    /// <summary>How many bytes there are from the beginning of one element to that of the next.</summary>
    public uint Stride { get; } = Element.Alignment == 0 ? 0 : RoundUp(Element.Alignment, Element.Size ?? 0);

    public override uint? Size => Count * Stride;

    internal override IrContents Contents { get; } = Element.Contents | IrContents.Arrays | (Count is null ? IrContents.Open : IrContents.None);

    internal override uint? PartCount => Count;

    internal override IrType GetPart(uint index) => Element;

    public override string ToString() => Count is { } count ? $"array<{Element}, {count}>" : $"array<{Element}>";
}

/// <param name="Offset">Where it is in the memory of its structure.</param>
public sealed record IrMember(string Name, IrType Type, uint Offset);

/// <summary>A structure. In a module, each has a name of its own.</summary>
/// <param name="Name">
/// What the module calls it. What built-in functions return can have such a type as well, and its name begins with two underlines. No module can write these.
/// </param>
/// <param name="Alignment">In memory, it can only be at offsets that are a multiple of this.</param>
/// <param name="Size">How many bytes it has. It is null if it ends with an array without a size.</param>
public sealed record IrStructType(string Name, IReadOnlyList<IrMember> Members, uint Alignment, uint? Size) : IrType
{
    public override uint Alignment { get; } = Alignment;

    public override uint? Size { get; } = Size;

    // Structures can be in each other in very many ways. So each one looks only at its own members, and only once.
    internal override IrContents Contents { get; } = Members.Aggregate(IrContents.None, (contents, member) => contents | member.Type.Contents);

    internal override uint? PartCount => (uint)Members.Count;

    internal override IrType GetPart(uint index) => Members[(int)index].Type;

    // Nearly always, those with the same name are the same object.
    public bool Equals(IrStructType? other) => ReferenceEquals(this, other)
        || (Name == other?.Name && Alignment == other.Alignment && Size == other.Size && Members.SequenceEqual(other.Members));

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => $"${Name}";
}

/// <summary>Memory that a shader looks at as different types.</summary>
/// <param name="Size">How many bytes it has. It is null if the size of the buffer decides that.</param>
public sealed record IrBufferType(uint? Size) : IrType
{
    public override uint? Size { get; } = Size;

    internal override IrContents Contents => IrContents.Open;

    public override string ToString() => Size is { } size ? $"buffer<{size}>" : "buffer";
}

/// <summary>A texture that a shader can only read.</summary>
/// <param name="Kind">What a shader gets for each channel of a texel. For depths, this is f32.</param>
public sealed record IrTextureType(TextureDimension Dimension, ShaderScalar Kind, bool IsDepth = false, bool IsMultisampled = false) : IrType
{
    public override string ToString() => $"texture_{(IsDepth ? "depth_" : "")}{(IsMultisampled ? "multisampled_" : "")}{GetName(Dimension)}{(IsDepth ? "" : $"<{GetName(Kind)}>")}";

    internal static string GetName(TextureDimension dimension) => dimension switch
    {
        TextureDimension.D1 => "1d",
        TextureDimension.D2 => "2d",
        TextureDimension.D2Array => "2d_array",
        TextureDimension.Cube => "cube",
        TextureDimension.CubeArray => "cube_array",
        _ => "3d",
    };
}

/// <summary>A texture that a shader uses like memory, without a sampler.</summary>
/// <param name="Format">The format of its texels, by the name that the API has for it, such as <c>rgba8unorm</c>.</param>
public sealed record IrStorageTextureType(TextureDimension Dimension, string Format, Access Access) : IrType
{
    public override string ToString() => $"texture_storage_{IrTextureType.GetName(Dimension)}<{Format}, {IrPointerType.GetName(Access)}>";
}

/// <param name="IsComparison">Whether it compares the depths in a texture with another depth.</param>
public sealed record IrSamplerType(bool IsComparison) : IrType
{
    public override string ToString() => IsComparison ? "sampler_comparison" : "sampler";
}

/// <summary>A place in memory. A reference of WGSL has such a type here as well.</summary>
/// <param name="Space">In which memory it is.</param>
/// <param name="Target">What is there.</param>
/// <param name="Access">What a shader can do with it.</param>
public sealed record IrPointerType(AddressSpace Space, IrType Target, Access Access) : IrType
{
    public override string ToString() => $"ptr<{$"{Space}".ToLowerInvariant()}, {Target}, {GetName(Access)}>";

    internal static string GetName(Access access) => access == Access.ReadWrite ? "read_write" : $"{access}".ToLowerInvariant();
}
