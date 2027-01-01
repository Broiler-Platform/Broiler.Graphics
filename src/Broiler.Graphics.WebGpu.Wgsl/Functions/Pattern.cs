using System;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Functions;

/// <summary>What the variables of an overload stand for, as far as the arguments of a call have told it.</summary>
/// <param name="variables">What each of them can be.</param>
/// <param name="possible">The scalar types that can be used here at all.</param>
internal sealed class Bindings(Scalars[] variables, Scalars possible)
{
    private readonly Scalars[] _scalars = [.. variables];
    private readonly int[] _sizes = new int[3];

    public Scalars Possible => possible;

    /// <summary>The type that stands for itself, whatever it is.</summary>
    public WgslType? Any { get; set; }

    public PointerType? Pointer { get; set; }

    /// <summary>Leaves only some types to a variable.</summary>
    /// <returns>Whether there is still one.</returns>
    public bool Narrow(int variable, Scalars types) => (_scalars[variable] &= types & possible) != 0;

    /// <summary>The best of the types that a variable can still be.</summary>
    public Scalars GetScalar(int variable) => (Scalars)((int)_scalars[variable] & -(int)_scalars[variable]);

    /// <param name="size">A size from 2 to 4, or one of the variables for them, such as <see cref="Pattern.N"/>.</param>
    /// <returns>Whether it can have that value.</returns>
    public bool SetSize(int size, int value)
    {
        if (size < 0 && _sizes[~size] == 0)
            _sizes[~size] = value;
        return GetSize(size) == value;
    }

    public int GetSize(int size) => size < 0 ? _sizes[~size] : size;
}

/// <summary>A type in an overload, which can have variables in it.</summary>
/// <param name="fits">Whether a type can become it. If it can, the variables have been narrowed to what fits.</param>
/// <param name="make">Makes the type when the variables are known. It is null for types that no conversion changes, so that nobody has to make them.</param>
internal sealed class Pattern(Func<WgslType, Bindings, bool> fits, Func<Bindings, WgslType>? make = null)
{
    // Variables for the sizes of vectors and matrices.
    public const int N = ~0, C = ~1, R = ~2;

    public static readonly Pattern T1 = Variable(0), T2 = Variable(1), T3 = Variable(2), T4 = Variable(3);

    public static readonly Pattern Bool = Only(Scalars.Bool), I32 = Only(Scalars.I32), U32 = Only(Scalars.U32), F32 = Only(Scalars.F32), F16 = Only(Scalars.F16),
        AbstractInt = Only(Scalars.AbstractInt), AbstractFloat = Only(Scalars.AbstractFloat);

    public static readonly Pattern Sampler = new((type, _) => type is SamplerType { IsComparison: false }), ComparisonSampler = new((type, _) => type is SamplerType { IsComparison: true });

    public static readonly Pattern Buffer = new((type, _) => type is BufferType), UnsizedArray = new((type, _) => type is ArrayType { Count: null });

    /// <summary>A type that the caller looks at.</summary>
    public static readonly Pattern Any = new(
        (type, bindings) =>
        {
            bindings.Any = type;
            return true;
        },
        bindings => bindings.Any!);

    public static readonly Pattern Constructible = new((type, bindings) => type.IsConstructible && Any.Fits(type, bindings), Any.Make);

    public bool Fits(WgslType type, Bindings bindings) => fits(type, bindings);

    public WgslType Make(Bindings bindings) => make!(bindings);

    public static Pattern Vec(int size, Pattern component) => new(
        (type, bindings) => type is VectorType vector && bindings.SetSize(size, vector.Size) && component.Fits(new ScalarType(vector.Component), bindings),
        bindings => new VectorType(bindings.GetSize(size), component.Make(bindings).Scalar));

    public static Pattern Mat(int columns, int rows, Pattern component) => new(
        (type, bindings) => type is MatrixType matrix && bindings.SetSize(columns, matrix.Columns) && bindings.SetSize(rows, matrix.Rows)
            && component.Fits(new ScalarType(matrix.Component), bindings),
        bindings => new MatrixType(bindings.GetSize(columns), bindings.GetSize(rows), component.Make(bindings).Scalar));

    /// <param name="channel">What a texel is made of for the shader, if that matters.</param>
    /// <param name="access">What has to be possible with the texels.</param>
    public static Pattern Texture(string name, Pattern? channel = null, Access access = Access.None) => new(
        (type, bindings) => type is TextureType texture && texture.Name == name && (texture.Access & access) == access
            && (channel is null || channel.Fits(new ScalarType(texture.Channel), bindings)));

    public static Pattern Atomic(Pattern content) => new((type, bindings) => type is AtomicType atomic && content.Fits(atomic.Content, bindings));

    /// <param name="spaces">The address spaces that it can have. No function needs more than that, because all memory can be read, and atomics can always be changed.</param>
    public static Pattern Pointer(AddressSpace spaces, Pattern store) => new(
        (type, bindings) =>
        {
            bindings.Pointer = type as PointerType;
            return bindings.Pointer is { } pointer && (pointer.Space & spaces) != 0 && store.Fits(pointer.Store, bindings);
        },
        bindings => bindings.Pointer! with { Store = store.Make(bindings) });

    public static Pattern Result(ResultKind kind, Pattern value) => new((_, _) => false, bindings => new ResultType(kind, value.Make(bindings)));

    private static Pattern Variable(int index) => new(
        (type, bindings) => type is ScalarType && bindings.Narrow(index, Conversion.GetTargets(type.Scalar)),
        bindings => new ScalarType(bindings.GetScalar(index)));

    private static Pattern Only(Scalars scalar) => new(
        (type, bindings) => type is ScalarType && (Conversion.GetTargets(type.Scalar) & bindings.Possible & scalar) != 0,
        _ => new ScalarType(scalar));
}
