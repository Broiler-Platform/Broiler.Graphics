using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Constants;

/// <summary>A value that is known when a module is created. It never changes, so others can have it as a part without a copy.</summary>
internal abstract class Constant(WgslType type)
{
    public WgslType Type { get; } = type;

    /// <summary>A component of a vector, a column of a matrix, an element of an array or a member of a structure.</summary>
    public abstract Constant GetPart(int index);

    /// <summary>The value of a type that is all zero.</summary>
    public static Constant MakeZero(WgslType type) => type is ScalarType { Kind: var kind } ? ScalarConstant.MakeZero(kind) : new ZeroConstant(type);
}

/// <summary>A value that is made of others.</summary>
internal sealed class CompositeConstant(WgslType type, Constant[] parts) : Constant(type)
{
    public override Constant GetPart(int index) => parts[index];
}

/// <summary>A value that is all zero, and that has parts. It makes them only when somebody asks, because an array can have billions.</summary>
internal sealed class ZeroConstant(WgslType type) : Constant(type)
{
    public override Constant GetPart(int index) => MakeZero(Type.GetPart(index));
}
