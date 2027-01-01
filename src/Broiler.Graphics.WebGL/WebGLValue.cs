using System;
using System.Collections;
using System.Globalization;
using System.Linq;

namespace Broiler.Graphics.WebGL;

/// <summary>What a <see cref="WebGLValue"/> holds.</summary>
public enum WebGLValueKind
{
    /// <summary>Nothing. Scripts see <c>null</c>, for example after an error.</summary>
    Null,

    /// <summary>True or false.</summary>
    Boolean,

    /// <summary>A number.</summary>
    Number,

    /// <summary>A text.</summary>
    String,

    /// <summary>An object of the context, such as the buffer that is bound.</summary>
    Object,

    /// <summary>A list of true and false. Scripts see an array.</summary>
    Booleans,

    /// <summary>A list of numbers that scripts see as an ordinary array.</summary>
    Numbers,

    /// <summary>A list of numbers with a sign. Scripts see an <c>Int32Array</c>.</summary>
    Integers,

    /// <summary>A list of numbers without a sign. Scripts see a <c>Uint32Array</c>.</summary>
    UnsignedIntegers,

    /// <summary>A list of numbers. Scripts see a <c>Float32Array</c>.</summary>
    Floats,
}

/// <summary>
/// The answer to a question such as <c>getParameter</c>. What kind of value it is depends on the name that
/// was asked for.
/// </summary>
public readonly record struct WebGLValue
{
    private readonly double _number;
    private readonly object? _reference;

    private WebGLValue(WebGLValueKind kind, double number, object? reference = null)
    {
        Kind = kind;
        _number = number;
        _reference = reference;
    }

    /// <summary>No value.</summary>
    public static WebGLValue Null => default;

    /// <summary>What it holds.</summary>
    public WebGLValueKind Kind { get; }

    /// <summary>The value, if it is true or false.</summary>
    public bool AsBoolean => Kind == WebGLValueKind.Boolean ? _number != 0 : throw Mismatch(WebGLValueKind.Boolean);

    /// <summary>The value, if it is a number.</summary>
    public double AsNumber => Kind == WebGLValueKind.Number ? _number : throw Mismatch(WebGLValueKind.Number);

    /// <summary>The value, if it is a text.</summary>
    public string AsString => As<string>(WebGLValueKind.String);

    /// <summary>The value, if it is an object.</summary>
    public WebGLObject AsObject => As<WebGLObject>(WebGLValueKind.Object);

    /// <summary>The value, if it is a list of true and false. It is the caller's own copy.</summary>
    public bool[] AsBooleans => As<bool[]>(WebGLValueKind.Booleans);

    /// <summary>The value, if it is an ordinary list of numbers. It is the caller's own copy.</summary>
    public double[] AsNumbers => As<double[]>(WebGLValueKind.Numbers);

    /// <summary>The value, if it is a list of numbers with a sign. It is the caller's own copy.</summary>
    public int[] AsIntegers => As<int[]>(WebGLValueKind.Integers);

    /// <summary>The value, if it is a list of numbers without a sign. It is the caller's own copy.</summary>
    public uint[] AsUnsignedIntegers => As<uint[]>(WebGLValueKind.UnsignedIntegers);

    /// <summary>The value, if it is a list of numbers. It is the caller's own copy.</summary>
    public float[] AsFloats => As<float[]>(WebGLValueKind.Floats);

    internal static WebGLValue From(bool value) => new(WebGLValueKind.Boolean, value ? 1 : 0);

    internal static WebGLValue From(double value) => new(WebGLValueKind.Number, value);

    internal static WebGLValue From(string value) => new(WebGLValueKind.String, 0, value);

    internal static WebGLValue From(WebGLObject? value) => value is null ? Null : new(WebGLValueKind.Object, 0, value);

    internal static WebGLValue List(params ReadOnlySpan<bool> values) => new(WebGLValueKind.Booleans, 0, values.ToArray());

    internal static WebGLValue List(params ReadOnlySpan<double> values) => new(WebGLValueKind.Numbers, 0, values.ToArray());

    internal static WebGLValue List(params ReadOnlySpan<int> values) => new(WebGLValueKind.Integers, 0, values.ToArray());

    internal static WebGLValue List(params ReadOnlySpan<uint> values) => new(WebGLValueKind.UnsignedIntegers, 0, values.ToArray());

    internal static WebGLValue List(params ReadOnlySpan<float> values) => new(WebGLValueKind.Floats, 0, values.ToArray());

    /// <summary>The value for people, such as <c>null</c>, <c>36064</c> or <c>[0, 0, 300, 150]</c>.</summary>
    public override string ToString() => Kind switch
    {
        WebGLValueKind.Null => "null",
        WebGLValueKind.Boolean => _number != 0 ? "true" : "false",
        WebGLValueKind.Number => _number.ToString(CultureInfo.InvariantCulture),
        WebGLValueKind.String or WebGLValueKind.Object => _reference!.ToString()!,
        _ => $"[{string.Join(", ", ((IEnumerable)_reference!).Cast<object>().Select(value => value is bool isTrue ? isTrue ? "true" : "false" : Convert.ToString(value, CultureInfo.InvariantCulture)))}]",
    };

    private T As<T>(WebGLValueKind wanted) => Kind == wanted ? (T)_reference! : throw Mismatch(wanted);

    private InvalidOperationException Mismatch(WebGLValueKind wanted) => new($"The value is of the kind {Kind}, not {wanted}.");
}
