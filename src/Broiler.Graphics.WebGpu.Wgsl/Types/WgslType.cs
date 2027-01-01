using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Broiler.Graphics.WebGpu.Wgsl.Types;

/// <summary>Things that not every variable can have, wherever they are in its type.</summary>
[Flags]
internal enum Contents
{
    None = 0,
    Atomics = 1 << 0,

    /// <summary>Atomics with 64 bits, which are <c>atomic&lt;vec2&lt;u32>></c>.</summary>
    LongAtomics = 1 << 1,
    Arrays = 1 << 2,

    /// <summary>Arrays with more elements than <see cref="ArrayType.MostElements"/>.</summary>
    LongArrays = 1 << 3,
}

/// <summary>A type of WGSL. Two of them are equal if the specification says that they are the same type.</summary>
internal abstract record WgslType
{
    /// <summary>The largest number of bytes that a type can have. Offsets in memory have 32 bits, and browsers have the same limit.</summary>
    public const long MostBytes = uint.MaxValue;

    /// <summary>The scalar type that it is made of, if that is only one.</summary>
    public virtual Scalars Scalar => Scalars.None;

    /// <summary>Whether it is made of numbers that have no type of their own yet.</summary>
    public bool IsAbstract => (Scalar & Scalars.Abstract) != 0;

    /// <summary>Whether an expression can make a value of it, and a function can return one.</summary>
    public virtual bool IsConstructible => false;

    /// <summary>Whether a buffer can have it that the CPU fills.</summary>
    public virtual bool IsHostShareable => false;

    /// <summary>When its size is known. It is null for what has no size, such as a texture or a pointer.</summary>
    public virtual Phase? Footprint => null;

    public virtual Contents Contents => Contents.None;

    /// <summary>In memory, it can only be at offsets that are a multiple of this. It is 0 for what has no place there, or can be anywhere.</summary>
    public virtual long Alignment => 0;

    /// <summary>How many bytes it has in memory. It is null if that is not known when the module is created, and for what has no place there.</summary>
    public virtual long? ByteSize => null;

    /// <summary>How many bytes it has at the least. An array without a size has one element then.</summary>
    public virtual long LeastByteSize => ByteSize ?? 0;

    /// <summary>How many types are in each other here, as the specification counts it.</summary>
    public virtual int Depth => 0;

    /// <summary>The same type made of another scalar type.</summary>
    public virtual WgslType With(Scalars scalar) => this;

    /// <summary>How many parts it has: components, columns, elements or members. It is null if that is not known when the module is created.</summary>
    public virtual long? PartCount => 0;

    /// <summary>The type of the part with this number.</summary>
    public virtual WgslType GetPart(int index) => throw new InvalidOperationException($"'{this}' has no parts.");

    /// <summary>The number of the member that has this name, or null if there is none.</summary>
    public virtual int? FindMember(string name) => null;

    public abstract override string ToString();

    /// <summary>The first multiple of an alignment that is not before an offset.</summary>
    public static long RoundUp(long alignment, long offset) => (offset + alignment - 1) & -alignment;

    protected static string GetName(Scalars scalar) => scalar switch
    {
        Scalars.AbstractInt or Scalars.AbstractFloat => $"{scalar}",
        _ => $"{scalar}".ToLowerInvariant(),
    };
}

/// <param name="Kind">Exactly one of the scalar types.</param>
internal sealed record ScalarType(Scalars Kind) : WgslType
{
    public static readonly ScalarType Bool = new(Scalars.Bool);

    // Every constant needs one of these, and there can be very many constants.
    private static readonly ScalarType[] Known = [.. Enumerable.Range(0, 7).Select(i => new ScalarType((Scalars)(1 << i)))];

    /// <summary>Always gives the same one for a scalar type.</summary>
    public static ScalarType Get(Scalars kind) => Known[BitOperations.Log2((uint)kind)];

    public override Scalars Scalar => Kind;

    public override bool IsConstructible => true;

    public override bool IsHostShareable => !IsAbstract && Kind != Scalars.Bool;

    public override Phase? Footprint => Phase.Module;

    public override long Alignment => LeastByteSize;

    /// <summary>Numbers without a type of their own count like those that they usually become.</summary>
    public override long? ByteSize => Kind == Scalars.F16 ? 2 : 4;

    public override WgslType With(Scalars scalar) => new ScalarType(scalar);

    public override string ToString() => GetName(Kind);
}

internal sealed record VectorType(int Size, Scalars Component) : WgslType
{
    public override Scalars Scalar => Component;

    public override bool IsConstructible => true;

    public override bool IsHostShareable => !IsAbstract && Component != Scalars.Bool;

    public override Phase? Footprint => Phase.Module;

    public override long Alignment => (Size == 2 ? 2 : 4) * GetPart(0).Alignment;

    public override long? ByteSize => Size * GetPart(0).ByteSize;

    public override int Depth => 1;

    public override long? PartCount => Size;

    public override WgslType GetPart(int index) => ScalarType.Get(Component);

    public override WgslType With(Scalars scalar) => this with { Component = scalar };

    public override string ToString() => $"vec{Size}<{GetName(Component)}>";
}

internal sealed record MatrixType(int Columns, int Rows, Scalars Component) : WgslType
{
    public override Scalars Scalar => Component;

    public override bool IsConstructible => true;

    public override bool IsHostShareable => !IsAbstract;

    public override Phase? Footprint => Phase.Module;

    public override long Alignment => GetPart(0).Alignment;

    /// <summary>It lies there like an array of its columns.</summary>
    public override long? ByteSize => Columns * RoundUp(Alignment, GetPart(0).LeastByteSize);

    public override int Depth => 2;

    public override long? PartCount => Columns;

    public override WgslType GetPart(int index) => new VectorType(Rows, Component);

    public override WgslType With(Scalars scalar) => this with { Component = scalar };

    public override string ToString() => $"mat{Columns}x{Rows}<{GetName(Component)}>";
}

/// <param name="Content">i32, u32 or vec2&lt;u32>.</param>
internal sealed record AtomicType(WgslType Content) : WgslType
{
    public override bool IsHostShareable => true;

    public override Phase? Footprint => Phase.Module;

    public override Contents Contents => Content is VectorType ? Contents.Atomics | Contents.LongAtomics : Contents.Atomics;

    // The specification lists only those with 32 bits. Hardware can change 64 bits at once only where they lie like this.
    public override long Alignment => Content.Alignment;

    public override long? ByteSize => Content.ByteSize;

    public override string ToString() => $"atomic<{Content}>";
}

/// <param name="Count">How many elements there are. It is null if the size of a buffer decides that.</param>
internal sealed record ArrayType(WgslType Element, Count? Count) : WgslType
{
    /// <summary>
    /// How many elements an array can have, except for those in the address space <c>storage</c>. This is a limit of HLSL, and browsers have it everywhere. The
    /// specification asks for much less.
    /// </summary>
    public const int MostElements = 65535;

    public override Scalars Scalar => Element.Scalar;

    public override bool IsConstructible => Footprint == Phase.Module && Element.IsConstructible;

    public override bool IsHostShareable => Footprint != Phase.Pipeline && Element.IsHostShareable;

    public override Phase? Footprint => Count?.Phase ?? Phase.Run;

    public override Contents Contents => Element.Contents | Contents.Arrays | (PartCount > MostElements ? Contents.LongArrays : Contents.None);

    // Arrays can be in each other very often. So these two are not calculated again each time.
    public override long Alignment { get; } = Element.Alignment;

    /// <summary>How many bytes there are from the beginning of one element to that of the next.</summary>
    public long Stride { get; } = RoundUp(Element.Alignment, Element.LeastByteSize);

    // Before anybody has checked it, this can be a number that is too large for any type.
    public override long? ByteSize => PartCount is { } count ? (long)Int128.Min((Int128)Stride * count, long.MaxValue) : null;

    public override long LeastByteSize => ByteSize ?? Stride;

    public override int Depth => 1 + Element.Depth;

    public override long? PartCount => Count is { Phase: Phase.Module, Value: var value } ? value : null;

    public override WgslType GetPart(int index) => Element;

    public override WgslType With(Scalars scalar) => new ArrayType(Element.With(scalar), Count);

    public override string ToString() => Count is { } count ? $"array<{Element}, {count}>" : $"array<{Element}>";
}

/// <param name="Offset">Where it is in the memory of its structure.</param>
internal readonly record struct Member(string Name, WgslType Type, long Offset);

/// <summary>A structure that a module declares. Its name is enough to tell it from others. In messages, a very long name is cut.</summary>
internal sealed record StructType : WgslType
{
    private readonly Dictionary<string, int> _numbers = [];

    /// <param name="members">What they are, and the values of <c>@align</c> and <c>@size</c> where they have these.</param>
    public StructType(string name, (string Name, WgslType Type, long? Alignment, long? ByteSize)[] members)
    {
        Name = name;
        Members = new Member[members.Length];
        long end = 0;
        for (int i = 0; i < members.Length; i++)
        {
            (string member, WgslType type, long? alignment, long? size) = members[i];
            _numbers.TryAdd(member, i);

            // Each one is behind the one before, as near as its alignment lets it be.
            long offset = RoundUp(alignment ?? type.Alignment, end);
            Members[i] = new Member(member, type, offset);
            end = offset + (size ?? type.LeastByteSize);
            Alignment = Math.Max(Alignment, alignment ?? type.Alignment);
        }

        // Structures can be in each other in very many ways. So each one looks only at its own members, and only once.
        IsConstructible = members.All(member => member.Type.IsConstructible);
        IsHostShareable = members.All(member => member.Type.IsHostShareable);
        Footprint = members.Max(member => member.Type.Footprint);
        ByteSize = Footprint == Phase.Module ? RoundUp(Alignment, end) : null;
        LeastByteSize = ByteSize ?? end;
        Contents = members.Aggregate(Contents.None, (contents, member) => contents | member.Type.Contents);
        Depth = 1 + members.Max(member => member.Type.Depth);
    }

    public string Name { get; }

    public Member[] Members { get; }

    public override bool IsConstructible { get; }

    public override bool IsHostShareable { get; }

    public override Phase? Footprint { get; }

    public override Contents Contents { get; }

    public override long Alignment { get; }

    public override long? ByteSize { get; }

    public override long LeastByteSize { get; }

    public override int Depth { get; }

    public override long? PartCount => Members.Length;

    public override WgslType GetPart(int index) => Members[index].Type;

    public override int? FindMember(string name) => _numbers.TryGetValue(name, out int number) ? number : null;

    public bool Equals(StructType? other) => Name == other?.Name;

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => ProblemList.Shorten(Name);
}

internal enum ResultKind
{
    Frexp,
    Modf,
    CompareExchange,
}

/// <summary>A structure that a built-in function returns. No module can write its name.</summary>
/// <param name="Value">The type that the function works with.</param>
internal sealed record ResultType(ResultKind Kind, WgslType Value) : WgslType
{
    public override Scalars Scalar => Value.Scalar;

    public override bool IsConstructible => true;

    public override Phase? Footprint => Phase.Module;

    public override long Alignment => Math.Max(GetPart(0).Alignment, GetPart(1).Alignment);

    public override long? ByteSize => RoundUp(Alignment, RoundUp(GetPart(1).Alignment, GetPart(0).LeastByteSize) + GetPart(1).LeastByteSize);

    public override int Depth => 1 + Value.Depth;

    public override long? PartCount => 2;

    public override WgslType GetPart(int index) => (Kind, index) switch
    {
        (ResultKind.Frexp, 1) => Value.With(IsAbstract ? Scalars.AbstractInt : Scalars.I32),
        (ResultKind.CompareExchange, 1) => ScalarType.Bool,
        _ => Value,
    };

    public override WgslType With(Scalars scalar) => this with { Value = Value.With(scalar) };

    /// <summary>The names of its two members.</summary>
    public string[] MemberNames => Kind switch
    {
        ResultKind.Frexp => ["fract", "exp"],
        ResultKind.Modf => ["fract", "whole"],
        _ => ["old_value", "exchanged"],
    };

    public override int? FindMember(string name) => Array.IndexOf(MemberNames, name) is >= 0 and var number ? number : null;

    public override string ToString()
    {
        string scalar = IsAbstract ? "abstract" : GetName(Scalar);
        return Kind switch
        {
            ResultKind.CompareExchange => $"__atomic_compare_exchange_result<{scalar}>",
            _ => $"__{$"{Kind}".ToLowerInvariant()}_result_{(Value is VectorType vector ? $"vec{vector.Size}_" : "")}{scalar}",
        };
    }
}

/// <summary>Memory that a module can look at as different types.</summary>
/// <param name="Size">How many bytes it has. It is null if the size of the buffer decides that.</param>
internal sealed record BufferType(Count? Size) : WgslType
{
    public override bool IsHostShareable => Footprint != Phase.Pipeline;

    public override Phase? Footprint => Size?.Phase ?? Phase.Run;

    public override long? ByteSize => Size is { Phase: Phase.Module, Value: var value } ? value : null;

    public override string ToString() => Size is { } size ? $"buffer<{size}>" : "buffer";
}

/// <param name="Name">What a module writes, without the template list: <c>texture_2d</c>.</param>
/// <param name="Channel">What a shader gets when it reads a texel: f32, i32 or u32. It is none for depth and external textures, which always have f32.</param>
/// <param name="Format">Which texels it has, if it is a storage texture.</param>
/// <param name="Access">What a shader can do with the texels, if it is a storage texture.</param>
internal sealed record TextureType(string Name, Scalars Channel = Scalars.None, string? Format = null, Access Access = Access.None) : WgslType
{
    public override string ToString() => this switch
    {
        { Format: not null } => $"{Name}<{Format}, {Describe(Access)}>",
        { Channel: not Scalars.None } => $"{Name}<{GetName(Channel)}>",
        _ => Name,
    };

    public static string Describe(Access access) => access == Access.ReadWrite ? "read_write" : $"{access}".ToLowerInvariant();
}

internal sealed record SamplerType(bool IsComparison) : WgslType
{
    public override string ToString() => IsComparison ? "sampler_comparison" : "sampler";
}

internal sealed record PointerType(AddressSpace Space, WgslType Store, Access Access) : WgslType
{
    public override string ToString() => Space == AddressSpace.Storage
        ? $"ptr<storage, {Store}, {TextureType.Describe(Access)}>"
        : $"ptr<{$"{Space}".ToLowerInvariant()}, {Store}>";
}

/// <summary>A place in memory, which is what the name of a variable stands for. No module can write this type. In most places, a value becomes of it.</summary>
/// <param name="IsComponent">Whether this is a part of a vector. There are no pointers to these.</param>
internal sealed record ReferenceType(AddressSpace Space, WgslType Store, Access Access, bool IsComponent = false) : WgslType
{
    /// <summary>Whether this is something that a bind group gives to a shader: a buffer, a texture or a sampler.</summary>
    public bool IsResource => (Space & (AddressSpace.Uniform | AddressSpace.Storage | AddressSpace.Handle)) != 0;

    public override string ToString() => $"{Store}";
}

/// <summary>Some components of a vector in memory, in some order, such as <c>v.zx</c>. The specification calls it a swizzle view.</summary>
/// <param name="Vector">The type of the whole vector.</param>
/// <param name="Components">Which ones these are. The first one of a vector is 0.</param>
internal sealed record SwizzleType(AddressSpace Space, VectorType Vector, int[] Components) : WgslType
{
    /// <summary>The type of a value with these components.</summary>
    public VectorType Value => Vector with { Size = Components.Length };

    public override string ToString() => $"{Value}";
}
