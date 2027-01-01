using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>Translates types of the compiler into those of the IR, and back. The latter have no numbers without a type of their own, and nothing that depends on a pipeline.</summary>
internal sealed class TypeMap
{
    private readonly Dictionary<WgslType, IrType> _known = [];
    private readonly Dictionary<IrType, WgslType> _found = [];

    /// <param name="type">A type of the compiler, or null for nothing.</param>
    public IrType Get(WgslType? type)
    {
        if (type is null)
            return IrType.None;
        if (!_known.TryGetValue(type, out IrType? known))
            _known.Add(type, known = Make(type));
        return known;
    }

    private IrType Make(WgslType type) => type switch
    {
        ScalarType scalar => new IrScalarType(Get(scalar.Kind)),
        VectorType vector => new IrVectorType(vector.Size, Get(vector.Component)),
        MatrixType matrix => new IrMatrixType(matrix.Columns, matrix.Rows, Get(matrix.Component)),
        AtomicType atomic => new IrAtomicType(Get(atomic.Content)),
        ArrayType array => new IrArrayType(Get(array.Element), (uint?)array.Count?.Value),
        StructType structure => new IrStructType(
            structure.Name, [.. structure.Members.Select(member => new IrMember(member.Name, Get(member.Type), (uint)member.Offset))], (uint)structure.Alignment, (uint?)structure.ByteSize),
        ResultType result => MakeResult(result),
        BufferType buffer => new IrBufferType((uint?)buffer.Size?.Value),
        SamplerType sampler => new IrSamplerType(sampler.IsComparison),
        PointerType pointer => new IrPointerType(pointer.Space, Get(pointer.Store), pointer.Access),

        // A reference is a pointer here.
        ReferenceType reference => new IrPointerType(reference.Space, Get(reference.Store), reference.Access),
        TextureType { Format: { } format } texture => new IrStorageTextureType(InterfaceReader.FindDimension(texture), format, texture.Access),
        TextureType texture => new IrTextureType(
            InterfaceReader.FindDimension(texture), texture.Channel == Scalars.None ? ShaderScalar.F32 : Get(texture.Channel),
            IsDepth: texture.Name.Contains("_depth_", StringComparison.Ordinal), IsMultisampled: texture.Name.Contains("_multisampled_", StringComparison.Ordinal)),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>What a built-in function returns with two values in it. Its second member is behind the first one, as in any other structure.</summary>
    private IrStructType MakeResult(ResultType result)
    {
        (WgslType first, WgslType second) = (result.GetPart(0), result.GetPart(1));
        return new IrStructType(
            result.ToString().Replace('<', '_').TrimEnd('>'),
            [new(result.MemberNames[0], Get(first), 0), new(result.MemberNames[1], Get(second), (uint)WgslType.RoundUp(second.Alignment, first.LeastByteSize))],
            (uint)result.Alignment, (uint?)result.ByteSize);
    }

    public static ShaderScalar Get(Scalars scalar) => InterfaceReader.FindScalar(scalar);

    /// <summary>Finds the type of the compiler for one of the IR, which is a right one.</summary>
    public WgslType Find(IrType type)
    {
        if (!_found.TryGetValue(type, out WgslType? known))
        {
            _found.Add(type, known = MakeBack(type));

            // On the way back, a structure has the same offsets again. Its name is enough for that.
            _known.TryAdd(known, type);
        }

        return known;
    }

    private WgslType MakeBack(IrType type) => type switch
    {
        IrScalarType scalar => ScalarType.Get(Find(scalar.Kind)),
        IrVectorType vector => new VectorType(vector.Count, Find(vector.Kind)),
        IrMatrixType matrix => new MatrixType(matrix.Columns, matrix.Rows, Find(matrix.Kind)),
        IrAtomicType atomic => new AtomicType(Find(atomic.Content)),
        IrArrayType array => new ArrayType(Find(array.Element), array.Count is { } count ? new Count(count, null) : null),
        IrStructType structure => new StructType(structure.Name, [.. structure.Members.Select(member => (member.Name, Find(member.Type), (long?)null, (long?)null))]),
        IrBufferType buffer => new BufferType(buffer.Size is { } size ? new Count(size, null) : null),
        IrSamplerType sampler => new SamplerType(sampler.IsComparison),
        IrPointerType pointer => new PointerType(pointer.Space, Find(pointer.Target), pointer.Access),
        IrStorageTextureType texture => new TextureType($"texture_storage_{IrTextureType.GetName(texture.Dimension)}", TypeChecker.FindChannel(texture.Format), texture.Format, texture.Access),
        IrTextureType { IsDepth: true } => new TextureType(type.ToString()),
        IrTextureType texture => new TextureType(type.ToString().Split('<')[0], Find(texture.Kind)),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    private static Scalars Find(ShaderScalar scalar) => scalar switch
    {
        ShaderScalar.Bool => Scalars.Bool,
        ShaderScalar.I32 => Scalars.I32,
        ShaderScalar.U32 => Scalars.U32,
        ShaderScalar.F32 => Scalars.F32,
        _ => Scalars.F16,
    };
}
