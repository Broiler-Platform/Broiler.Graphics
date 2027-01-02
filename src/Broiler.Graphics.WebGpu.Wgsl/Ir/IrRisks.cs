using System;

namespace Broiler.Graphics.WebGpu.Wgsl.Ir;

/// <summary>
/// What can go wrong while a shader runs, although the compiler has found nothing wrong with it. For some of this, WGSL says what comes of it. For the rest, it says that the
/// shader never gets to memory that is not its own. A GPU alone promises neither.
/// </summary>
/// <remarks>
/// <see cref="IrModule.Risks"/> says which of these a module still has. Against all others, there are guards in its code, which give the instruction something that it can work
/// with. Whoever takes a module with a risk has to see to it that no harm comes of it. Here is what that means for each of them.
/// </remarks>
[Flags]
public enum IrRisks
{
    None = 0,

    /// <summary>
    /// The index of an <see cref="IrAccess"/> is too large for a vector, a matrix or an array, and this is not in a buffer of a bind group. The shader may read or write any other
    /// part of the same variable then.
    /// </summary>
    Indices = 1 << 0,

    /// <summary>
    /// The same in a uniform or a storage buffer, if the type says how many parts there are. The shader may read or write any other part of what the bind group has there, read
    /// zeros, or write nothing.
    /// </summary>
    BufferIndices = 1 << 1,

    /// <summary>The same as <see cref="BufferIndices"/>, if only the buffer knows how many elements an array has. There is always one.</summary>
    OpenArrays = 1 << 2,

    /// <summary>
    /// A view of a buffer begins at a wrong place, or ends behind the buffer. It has to begin at a multiple of what its type needs, which is at or before the place that the shader
    /// wants. If it does not fit there, it may be anywhere in the buffer. There is always room for one with a single element.
    /// </summary>
    Views = 1 << 3,

    /// <summary>A whole number is divided by 0, or the least one by -1. The quotient is the left number then, and the remainder is 0.</summary>
    Divisions = 1 << 4,

    /// <summary>A shift is by more bits than a number has. Only the lowest 5 bits of the right number count then.</summary>
    Shifts = 1 << 5,

    /// <summary><c>extractBits</c> or <c>insertBits</c> asks for bits behind the last one. Only those count then that are there.</summary>
    BitRanges = 1 << 6,

    /// <summary>
    /// A number with a point is too large for a whole number. The result is the whole number next to it that the type with a point has as well. If it is no number at all, the result
    /// may be any. The guard is a <c>clamp</c>, and a backend has to take a version of it that gives one of the limits for what is no number.
    /// </summary>
    Conversions = 1 << 7,

    /// <summary>
    /// <c>textureLoad</c> or <c>textureStore</c> asks for a texel, a layer or a sample that is not there. The shader may read any other texel of the same texture or zeros, where the
    /// last channel can be 1. It must not write.
    /// </summary>
    Texels = 1 << 8,

    /// <summary>
    /// <c>textureLoad</c> or <c>textureDimensions</c> asks for a mip level that is not there. The shader may read the same as with <see cref="Texels"/>, and for the size it may get any
    /// number.
    /// </summary>
    MipLevels = 1 << 9,

    /// <summary>
    /// A loop never ends. If a compiler for GPUs takes it for granted that this does not happen, it can find other guards needless, and leave them out. In this way, a shader gets to
    /// memory that is not its own. A loop may end early if this is the only way to avoid that.
    /// </summary>
    Loops = 1 << 10,

    /// <summary>In the address space <see cref="AddressSpace.Workgroup"/>, there is something else than zeros when a shader begins.</summary>
    WorkgroupMemory = 1 << 11,

    All = (1 << 12) - 1,
}
