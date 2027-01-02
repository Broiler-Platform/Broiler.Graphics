using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

// Types, variables and constants, and what links the shader with the stages around it.
internal sealed partial class IrVerifier
{
    private readonly TypeMap _types = new();

    // The names of the structures so far.
    private readonly HashSet<string> _names = [];

    // What has been checked already, and whether it was right.
    private readonly Dictionary<IrType, bool> _knownTypes = new() { [IrType.None] = true };
    private readonly Dictionary<IrConstant, bool> _knownConstants = [];

    /// <summary>Checks the inputs or the outputs of the shader.</summary>
    private void CheckLinks(string what, IReadOnlyList<ShaderValue> values, bool isOutput)
    {
        var places = new HashSet<(uint? Location, string? BuiltIn, uint? BlendSource)>();
        foreach (ShaderValue value in values)
        {
            string name = value.BuiltIn is { } known ? $"The {what} '{known}'" : $"The {what} at location {value.Location}";
            IrType type = IrModule.FindType(value);
            BuiltInValue? builtIn = Array.Find(BuiltInValues.All, other => other.Name == value.BuiltIn);
            if (!places.Add((value.Location, value.BuiltIn, value.BlendSource)))
                Report($"{name} is there twice.");
            else if (value.BuiltIn is null ? _module.Stage == ShaderStages.Compute : ((isOutput ? builtIn?.Outputs : builtIn?.Inputs) & _module.Stage) is null or 0)
                Report($"{name} does not exist in this stage.");
            else if (builtIn is null ? value.Scalar == ShaderScalar.Bool || value.Count is < 1 or > 4 : !IsLike(type, _types.Get(builtIn.Type)))
                Report($"{name} cannot have the type '{type}'.");
        }

        // An array can have fewer elements than that.
        static bool IsLike(IrType type, IrType largest) =>
            type == largest || (type is IrArrayType { Count: > 0 and var count } array && largest is IrArrayType { Count: var most } && count < most && array with { Count = most } == largest);
    }

    private void Check(IrVariable variable)
    {
        _visible.Add(variable);
        string name = variable.Name is { } text ? $"The variable '{text}'" : "A variable without a name";
        if (!_placed.Add(variable))
        {
            Report($"{name} is there twice.");
            return;
        }

        var pointer = (IrPointerType)variable.Type;
        if (!Check(pointer))
            return;
        bool isResource = pointer.Space is AddressSpace.Uniform or AddressSpace.Storage or AddressSpace.Handle;
        if (pointer.Space == AddressSpace.Function)
            Report($"{name} is in the memory of a function, and no function has it.");
        else if (pointer.Space == AddressSpace.Workgroup && _module.Stage != ShaderStages.Compute)
            Report($"{name} belongs to a workgroup, and there are none in this stage.");
        else if (pointer is { Space: AddressSpace.Uniform or AddressSpace.Workgroup, Target.Size: null })
            Report($"{name} has no size, and only a storage buffer can be like that.");
        else if (isResource != (variable.Place is not null))
            Report($"{name} {(isResource ? "has no place in a bind group, and it needs one" : "has a place in a bind group, and only buffers, textures and samplers have that")}.");
        else if ((pointer.Space == AddressSpace.Private) != (variable.Initial is not null))
            Report($"{name} {(variable.Initial is null ? "has no value at first, and it needs one" : "has a value at first, and only what each invocation has for itself has that")}.");
        else if (variable.Initial is { } initial && Check(initial) && initial.Type != pointer.Target)
            Report($"{name} begins with a value of another type.");
    }

    /// <summary>Checks a type with all that it is made of. If something is wrong with it, this is reported only once.</summary>
    /// <returns>Whether it is right.</returns>
    private bool Check(IrType type)
    {
        if (_knownTypes.TryGetValue(type, out bool isRight))
            return isRight;

        // If a part of it is wrong, that is enough to know.
        isRight = type switch
        {
            IrArrayType array => Check(array.Element),
            IrStructType structure => structure.Members.All(member => Check(member.Type)),
            IrPointerType pointer => Check(pointer.Target),
            _ => true,
        };
        if (isRight && FindReason(type) is { } reason)
        {
            Report($"There is no type '{type}'. {reason}.");
            isRight = false;
        }

        _knownTypes.Add(type, isRight);
        return isRight;
    }

    /// <summary>Says why there is no such type, or returns null if there is one. Its parts have been checked.</summary>
    private string? FindReason(IrType type) => type switch
    {
        IrVectorType { Count: < 2 or > 4 } or IrMatrixType { Columns: < 2 or > 4 } or IrMatrixType { Rows: < 2 or > 4 } => "Each of its sizes is from 2 to 4",
        IrMatrixType { Kind: not (ShaderScalar.F32 or ShaderScalar.F16) } => "Only numbers with a point can be in a matrix",
        IrAtomicType { Content: not (IrScalarType { Kind: ShaderScalar.I32 or ShaderScalar.U32 } or IrVectorType { Count: 2, Kind: ShaderScalar.U32 }) } => "No invocations can change such a value together",
        IrArrayType { Count: 0 } or IrBufferType { Size: 0 } => "It has nothing in it",
        IrArrayType { Element: var element } when !IsPart(element) => "An array cannot have such elements",
        IrArrayType { Count: { } count, Stride: var stride } when (ulong)count * stride > uint.MaxValue => "It has too many bytes",
        IrStructType structure => FindReason(structure),
        IrTextureType { Kind: ShaderScalar.Bool or ShaderScalar.F16 } or IrTextureType { IsDepth: true, Kind: not ShaderScalar.F32 } => "No texture has such channels",
        IrTextureType { IsMultisampled: true, Dimension: not TextureDimension.D2 } => "Only a 2D texture can have several samples",
        IrTextureType { IsDepth: true, Dimension: TextureDimension.D1 or TextureDimension.D3 } or IrStorageTextureType { Dimension: TextureDimension.Cube or TextureDimension.CubeArray } =>
            "There are no such textures with this dimension",
        IrStorageTextureType { Format: var format } when Predeclared.Find(format) != PredeclaredKind.TexelFormat => "No shader can use texels of this format like memory",
        IrPointerType pointer => FindReason(pointer),
        _ => null,
    };

    private string? FindReason(IrStructType structure)
    {
        if (!_names.Add(structure.Name))
            return "There is another structure with this name";
        if (structure.Members.Count == 0 || !BitOperations.IsPow2(structure.Alignment))
            return "It has no members, or an alignment that is no power of 2";
        ulong end = 0;
        var members = new HashSet<string>();
        foreach ((string name, IrType type, uint offset) in structure.Members)
        {
            if (!members.Add(name))
                return $"It has two members with the name '{name}'";
            if (!IsPart(type) && !(members.Count == structure.Members.Count && type is IrArrayType { Count: null }))
                return $"Its member '{name}' cannot be a part of it";
            if (offset < end || offset % type.Alignment != 0 || type.Alignment > structure.Alignment)
                return $"Its member '{name}' cannot be at {offset}";
            end = (ulong)offset + (type.Size ?? 0);
        }

        bool isOpen = (structure.Contents & IrContents.Open) != 0;
        return structure.Size is { } size ? isOpen || size < end || size % structure.Alignment != 0 ? "It has the wrong size" : null : isOpen ? null : "It has to have a size";
    }

    /// <summary>Whether arrays and structures can have a type in them.</summary>
    private static bool IsPart(IrType type) => type is { Alignment: > 0, Size: not null };

    /// <summary>Says why there is no such memory, or returns null if there is.</summary>
    private static string? FindReason(IrPointerType pointer)
    {
        (AddressSpace space, IrType target, Access access) = pointer;
        const IrContents none = IrContents.Atomics | IrContents.Open | IrContents.Handles;
        (IrContents impossible, bool isAccessRight) = space switch
        {
            AddressSpace.Function => (none, access == Access.ReadWrite),

            // What nobody can write there are tables of constants.
            AddressSpace.Private => (none, access is Access.ReadWrite or Access.Read),
            AddressSpace.Workgroup => (IrContents.Handles, access == Access.ReadWrite),
            AddressSpace.Uniform => (IrContents.Handles | IrContents.Bools | IrContents.Atomics, access == Access.Read),
            AddressSpace.Storage => (IrContents.Handles | IrContents.Bools | (access == Access.Read ? IrContents.Atomics : IrContents.None), access is Access.ReadWrite or Access.Read),
            AddressSpace.Immediate => (none | IrContents.Bools | IrContents.Arrays, access == Access.Read),
            _ => (IrContents.None, IsHandle(target) && access == Access.Read && space == AddressSpace.Handle),
        };
        return !isAccessRight ? "Nobody can use such memory, or not like that" : (target.Contents & impossible) != 0 ? "This cannot be in such memory" : null;
    }

    private static bool IsHandle(IrType type) => type is IrTextureType or IrStorageTextureType or IrSamplerType;

    /// <summary>Checks a constant with all that it is made of. If something is wrong with it, this is reported only once.</summary>
    /// <returns>Whether it is right.</returns>
    private bool Check(IrConstant constant)
    {
        if (_knownConstants.TryGetValue(constant, out bool isRight))
            return isRight;
        isRight = Check(constant.Type) && (constant as IrCompositeConstant)?.Parts.All(Check) != false;
        if (isRight && !IsRight(constant))
        {
            Report($"There is no such constant of the type '{constant.Type}'.");
            isRight = false;
        }

        _knownConstants.Add(constant, isRight);
        return isRight;
    }

    private static bool IsRight(IrConstant constant) => constant switch
    {
        IrScalarConstant { Kind: ShaderScalar.Bool, Bits: var bits } => bits <= 1,
        IrScalarConstant { Kind: ShaderScalar.F32, Bits: var bits } => float.IsFinite(BitConverter.UInt32BitsToSingle(bits)),
        IrScalarConstant { Kind: ShaderScalar.F16, Bits: var bits } => bits <= ushort.MaxValue && Half.IsFinite(BitConverter.UInt16BitsToHalf((ushort)bits)),
        IrScalarConstant => true,
        IrCompositeConstant composite => HasParts(composite.Type, composite.Parts),
        _ => constant.Type is { IsConstructible: true } and not IrScalarType,
    };

    /// <summary>Whether these are all parts that a value of a type has, in their order. Each of them has been checked, so they are not of a type that has no values.</summary>
    private static bool HasParts(IrType type, IReadOnlyList<IrValue> parts)
    {
        if (parts.Count != type.PartCount)
            return false;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Type != type.GetPart((uint)i))
                return false;
        }

        return true;
    }
}
