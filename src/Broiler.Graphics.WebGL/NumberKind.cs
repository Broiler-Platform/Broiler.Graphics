using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What kind of numbers something holds: a vertex attribute, an output of a shader, or an image. WebGL wants both ends of
/// each way to have the same kind.
/// </summary>
internal enum NumberKind
{
    /// <summary>With a fraction. Bytes that stand for numbers from 0 to 1 belong here, too.</summary>
    Float,

    /// <summary>Whole numbers with a sign.</summary>
    Signed,

    /// <summary>Whole numbers without a sign.</summary>
    Unsigned,
}

internal static class NumberKinds
{
    /// <summary>The kind of a type of the shader language, such as <c>uvec3</c>.</summary>
    public static NumberKind Of(uint shaderType) => shaderType switch
    {
        GL_INT or GL_INT_VEC2 or GL_INT_VEC3 or GL_INT_VEC4 => NumberKind.Signed,
        GL_UNSIGNED_INT or GL_UNSIGNED_INT_VEC2 or GL_UNSIGNED_INT_VEC3 or GL_UNSIGNED_INT_VEC4 => NumberKind.Unsigned,
        _ => NumberKind.Float,
    };
}

/// <summary>What all vertices get for an attribute that is not enabled: four numbers of one kind.</summary>
internal readonly record struct CurrentAttribute
{
    private readonly int _x;
    private readonly int _y;
    private readonly int _z;
    private readonly int _w;

    private CurrentAttribute(NumberKind kind, int x, int y, int z, int w)
    {
        Kind = kind;
        (_x, _y, _z, _w) = (x, y, z, w);
    }

    public NumberKind Kind { get; }

    /// <summary>The numbers, if they are of this kind.</summary>
    public float[] Floats => [BitConverter.Int32BitsToSingle(_x), BitConverter.Int32BitsToSingle(_y), BitConverter.Int32BitsToSingle(_z), BitConverter.Int32BitsToSingle(_w)];

    /// <summary>The numbers, if they are of this kind.</summary>
    public int[] Integers => [_x, _y, _z, _w];

    /// <summary>The numbers, if they are of this kind.</summary>
    public uint[] UnsignedIntegers => [(uint)_x, (uint)_y, (uint)_z, (uint)_w];

    public static CurrentAttribute Of(float x, float y, float z, float w) => new(NumberKind.Float,
        BitConverter.SingleToInt32Bits(x), BitConverter.SingleToInt32Bits(y), BitConverter.SingleToInt32Bits(z), BitConverter.SingleToInt32Bits(w));

    public static CurrentAttribute Of(int x, int y, int z, int w) => new(NumberKind.Signed, x, y, z, w);

    public static CurrentAttribute Of(uint x, uint y, uint z, uint w) => new(NumberKind.Unsigned, (int)x, (int)y, (int)z, (int)w);
}
