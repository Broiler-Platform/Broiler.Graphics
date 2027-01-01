using System.Linq;

namespace Broiler.Graphics.WebGpu.Wgsl.Types;

/// <summary>The conversions that need no word in a module. They only give a type to numbers that have none of their own yet.</summary>
internal static class Conversion
{
    /// <summary>All that a scalar type can become, which includes the type itself.</summary>
    public static Scalars GetTargets(Scalars source) => source switch
    {
        Scalars.AbstractInt => Scalars.Numbers,
        Scalars.AbstractFloat => Scalars.Floats,
        _ => source,
    };

    /// <summary>What a conversion costs: the ConversionRank of the specification. It is 0 if nothing has to change, and null if there is no such conversion.</summary>
    public static int? FindRank(Scalars source, Scalars target) => (source, target) switch
    {
        _ when source == target => 0,
        (Scalars.AbstractFloat, Scalars.F32) => 1,
        (Scalars.AbstractFloat, Scalars.F16) => 2,
        (Scalars.AbstractInt, Scalars.I32) => 3,
        (Scalars.AbstractInt, Scalars.U32) => 4,
        (Scalars.AbstractInt, Scalars.AbstractFloat) => 5,
        (Scalars.AbstractInt, Scalars.F32) => 6,
        (Scalars.AbstractInt, Scalars.F16) => 7,
        _ => null,
    };

    public static bool IsPossible(WgslType source, WgslType target) =>
        source == target || (source.IsAbstract && FindRank(source.Scalar, target.Scalar) is not null && source.With(target.Scalar) == target);

    /// <summary>
    /// Whether a function can take a value. That is a little more than in other places: a pointer to a buffer can become one to a smaller buffer, or to one without
    /// a size.
    /// </summary>
    public static bool IsPossibleInCall(WgslType source, WgslType target) => IsPossible(source, target)
        || (source is PointerType { Store: BufferType { Size: { } size } } pointer && target is PointerType { Store: BufferType buffer }
            && pointer with { Store = buffer } == target && (buffer.Size is not { } smaller || (size.Phase == Phase.Module && smaller.Phase == Phase.Module && smaller.Value < size.Value)));

    /// <summary>The type that a value gets where it needs one of its own: i32 for whole numbers, and f32 for others.</summary>
    public static WgslType MakeConcrete(WgslType type) => type.Scalar switch
    {
        Scalars.AbstractInt => type.With(Scalars.I32),
        Scalars.AbstractFloat => type.With(Scalars.F32),
        _ => type,
    };

    /// <summary>The type that all these can become, or null if there is none.</summary>
    public static WgslType? FindCommon(WgslType[] types)
    {
        // If one of them has a type of its own, it can only be that. Otherwise, one number with a point is enough to make all of them such numbers.
        WgslType common = types.FirstOrDefault(type => !type.IsAbstract) ?? types.FirstOrDefault(type => type.Scalar == Scalars.AbstractFloat) ?? types[0];
        return types.All(type => IsPossible(type, common)) ? common : null;
    }
}
