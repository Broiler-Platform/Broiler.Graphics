using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>Something that an instruction can work with. It never changes. What changes is in memory, and only a pointer to that is a value.</summary>
public abstract class IrValue
{
    private protected IrValue(IrType type, string? name)
    {
        Type = type;
        Name = name;
    }

    public IrType Type { get; }

    /// <summary>What the module calls it. This is only there to help people who read the code, and others can have the same name. It is null if it has none.</summary>
    public string? Name { get; internal set; }
}

/// <summary>A value that is known before the shader runs.</summary>
public abstract class IrConstant : IrValue
{
    private protected IrConstant(IrType type)
        : base(type, name: null)
    {
    }

    /// <summary>A component, a column, an element or a member of it.</summary>
    internal abstract IrConstant GetPart(uint index);

    /// <summary>The value of a type that is all zero.</summary>
    internal static IrConstant MakeZero(IrType type) => type is IrScalarType { Kind: var kind } ? new IrScalarConstant(kind, 0) : new IrZeroConstant(type);

    /// <summary>A scalar or a vector with the same number in each component.</summary>
    internal static IrConstant Repeat(IrType type, double number) => type is IrVectorType { Count: var count }
        ? new IrCompositeConstant(type, [.. Enumerable.Repeat(IrScalarConstant.From(type.Scalar!.Value, number), count)])
        : IrScalarConstant.From(type.Scalar!.Value, number);

    /// <summary>The numbers in a scalar or a vector.</summary>
    internal IEnumerable<IrScalarConstant> GetNumbers() =>
        this is IrScalarConstant scalar ? [scalar] : Enumerable.Range(0, (int)Type.PartCount!.Value).SelectMany(i => GetPart((uint)i).GetNumbers());
}

/// <summary>A number or a truth value.</summary>
public sealed class IrScalarConstant : IrConstant
{
    internal IrScalarConstant(ShaderScalar kind, uint bits)
        : base(new IrScalarType(kind))
    {
        Kind = kind;
        Bits = bits;
    }

    public ShaderScalar Kind { get; }

    /// <summary>The number as it is in memory. One with 16 bits has them in the lower half. A truth value has 0 or 1 here.</summary>
    public uint Bits { get; }

    /// <summary>The number, if it is an i32 or a u32.</summary>
    internal long Whole => Kind == ShaderScalar.I32 ? (int)Bits : Bits;

    internal static IrScalarConstant From(ShaderScalar kind, double number) => new(kind, kind switch
    {
        ShaderScalar.F32 => BitConverter.SingleToUInt32Bits((float)number),
        ShaderScalar.F16 => BitConverter.HalfToUInt16Bits((Half)number),
        ShaderScalar.I32 => (uint)(int)number,
        _ => (uint)number,
    });

    internal override IrConstant GetPart(uint index) => throw new InvalidOperationException("A scalar has no parts.");
}

/// <summary>A constant that is made of others. These can also be in other constants, or several times in this one. So going through all of them can take very long.</summary>
public sealed class IrCompositeConstant : IrConstant
{
    internal IrCompositeConstant(IrType type, IReadOnlyList<IrConstant> parts)
        : base(type) => Parts = parts;

    /// <summary>The components of a vector, the columns of a matrix, the elements of an array or the members of a structure.</summary>
    public IReadOnlyList<IrConstant> Parts { get; }

    internal override IrConstant GetPart(uint index) => Parts[(int)index];
}

/// <summary>A constant that is all zero, and that has parts.</summary>
public sealed class IrZeroConstant : IrConstant
{
    internal IrZeroConstant(IrType type)
        : base(type)
    {
    }

    internal override IrConstant GetPart(uint index) => MakeZero(Type.GetPart(index));
}

/// <summary>What a function gets from its caller. The entry point gets its inputs in this way.</summary>
public sealed class IrParameter : IrValue
{
    internal IrParameter(IrType type, string? name)
        : base(type, name)
    {
    }
}

/// <summary>A variable outside of functions. Its value is a pointer to its memory.</summary>
public sealed class IrVariable : IrValue
{
    internal IrVariable(IrPointerType type, string? name, (uint Group, uint Binding)? place = null, IrConstant? initial = null)
        : base(type, name)
    {
        Place = place;
        Initial = initial;
    }

    /// <summary>Which bind group brings it, and its number there. Only buffers, textures and samplers have this.</summary>
    public (uint Group, uint Binding)? Place { get; }

    /// <summary>
    /// What is there when an invocation begins. Every variable in the address space <see cref="AddressSpace.Private"/> has this, and no other. Those in
    /// <see cref="AddressSpace.Workgroup"/> begin with zeros, and <see cref="IrRisks.WorkgroupMemory"/> says who sees to that.
    /// </summary>
    public IrConstant? Initial { get; }
}
