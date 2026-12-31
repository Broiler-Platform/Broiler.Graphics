using System;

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
}

/// <summary>
/// The answer to a question such as <c>getShaderParameter</c>. What kind of value it is depends on the name
/// that was asked for.
/// </summary>
public readonly record struct WebGLValue
{
    private readonly double _number;

    private WebGLValue(WebGLValueKind kind, double number)
    {
        Kind = kind;
        _number = number;
    }

    /// <summary>No value.</summary>
    public static WebGLValue Null => default;

    /// <summary>What it holds.</summary>
    public WebGLValueKind Kind { get; }

    /// <summary>The value, if it is true or false.</summary>
    public bool AsBoolean => Kind == WebGLValueKind.Boolean ? _number != 0 : throw Mismatch(WebGLValueKind.Boolean);

    /// <summary>The value, if it is a number.</summary>
    public double AsNumber => Kind == WebGLValueKind.Number ? _number : throw Mismatch(WebGLValueKind.Number);

    /// <summary>Makes a value that is true or false.</summary>
    public static WebGLValue FromBoolean(bool value) => new(WebGLValueKind.Boolean, value ? 1 : 0);

    /// <summary>Makes a value that is a number.</summary>
    public static WebGLValue FromNumber(double value) => new(WebGLValueKind.Number, value);

    private InvalidOperationException Mismatch(WebGLValueKind wanted) => new($"The value is of the kind {Kind}, not {wanted}.");
}
