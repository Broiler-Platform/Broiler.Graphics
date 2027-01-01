using System;

namespace Broiler.Graphics.WebGpu.Wgsl.Types;

/// <summary>
/// The scalar types, and sets of them. They are in the order of preference: a number that has no type of its own yet becomes the first one here that is possible.
/// </summary>
[Flags]
internal enum Scalars
{
    None = 0,

    /// <summary>A whole number without a type of its own, such as 1. No module can write the name of this type.</summary>
    AbstractInt = 1 << 0,
    I32 = 1 << 1,
    U32 = 1 << 2,

    /// <summary>A number with a point, but without a type of its own, such as 1.0.</summary>
    AbstractFloat = 1 << 3,
    F32 = 1 << 4,
    F16 = 1 << 5,
    Bool = 1 << 6,

    Abstract = AbstractInt | AbstractFloat,
    Integers = AbstractInt | I32 | U32,
    Floats = AbstractFloat | F32 | F16,
    Numbers = Integers | Floats,
    All = Numbers | Bool,
}

/// <summary>When something is known at the latest.</summary>
internal enum Phase
{
    /// <summary>When the module is created. Of an expression, the specification says then that it is a const-expression.</summary>
    Module,

    /// <summary>When a pipeline is created, because that can set some constants. Such an expression is an override-expression.</summary>
    Pipeline,

    /// <summary>While the shader runs.</summary>
    Run,
}
