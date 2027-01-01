using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>The two kinds of shader in WebGL.</summary>
public enum GlslStage
{
    /// <summary>Runs once for each vertex and says where it is.</summary>
    Vertex,

    /// <summary>Runs once for each pixel and says what colour it has.</summary>
    Fragment,
}

/// <summary>Something with a name that a scope can hold.</summary>
internal abstract class GlslSymbol(string name)
{
    public string Name { get; } = name;
}

internal enum GlslVariableKind : byte
{
    /// <summary>A variable of the shader's own, or a parameter.</summary>
    Ordinary,

    /// <summary>A variable with <c>const</c>, whose value is known.</summary>
    Constant,

    /// <summary>A parameter with <c>const</c>. It cannot be written to, but its value is not known.</summary>
    ConstantParameter,
    Attribute,
    Uniform,
    Varying,

    /// <summary>What a fragment shader in GLSL ES 3.00 gives to a buffer.</summary>
    Output,

    /// <summary>A variable of the language that can only be read, such as <c>gl_FragCoord</c>.</summary>
    BuiltInInput,

    /// <summary>A variable of the language that can be written to, such as <c>gl_Position</c>.</summary>
    BuiltInOutput,
}

internal sealed class GlslVariable(string name, GlslType type, GlslPrecision precision, GlslVariableKind kind) : GlslSymbol(name)
{
    public GlslType Type { get; } = type;

    public GlslPrecision Precision { get; } = precision;

    public GlslVariableKind Kind { get; } = kind;

    /// <summary>Declared by the shader, outside of all functions.</summary>
    public bool IsGlobal { get; init; }

    /// <summary>It belongs to the language.</summary>
    public bool IsBuiltIn => Name.StartsWith("gl_", StringComparison.Ordinal);

    /// <summary>The value of a <see cref="GlslVariableKind.Constant"/>.</summary>
    public GlslConstant? Value { get; init; }

    /// <summary>The extension that has to be enabled in the shader for this to be used.</summary>
    public GlslExtensions Extension { get; init; }

    /// <summary>
    /// Set while the body of the loop is checked that this counts. Until the loop is over, the shader
    /// cannot write to it, and may use it as an index (GLSL ES 1.00, Appendix A, 4 and 5).
    /// </summary>
    public bool IsLoopIndex { get; set; }

    /// <summary>A varying or an output that has to come out the same in every program that calculates it alike.</summary>
    public bool IsInvariant { get; set; }

    /// <summary>How a varying gets its value for a pixel. <see cref="GlslInterpolation.None"/> if the shader does not say.</summary>
    public GlslInterpolation Interpolation { get; init; }

    public bool IsCentroid { get; init; }

    /// <summary>The place that the shader gives to an attribute or an output, or null.</summary>
    public int? Location { get; init; }

    /// <summary>The block that this uniform is part of, or that this is the shader's name for.</summary>
    public GlslUniformBlock? Block { get; init; }

    /// <summary>Something writes to it, even if nothing ever gets there.</summary>
    public bool IsWritten { get; set; }

    /// <summary>The initial value of a variable outside of functions.</summary>
    public GlslExpression? InitialValue { get; init; }

    /// <summary>What a variable begins with, if that is constant.</summary>
    public GlslConstant? FirstValue { get; init; }

    /// <summary>
    /// The shader names it somewhere, even if nothing ever gets there. This is the "static use" of the
    /// specification, and two shaders have to agree about what they both use in this way.
    /// </summary>
    public bool IsStaticallyUsed { get; set; }

    /// <summary>Something that can happen names it (<see cref="GlslPruner"/>). Pages only see active attributes and uniforms.</summary>
    public bool IsActive { get; set; }
}

/// <summary>The name of a block of uniforms. A shader cannot do anything with it.</summary>
internal sealed class GlslBlockName(string name) : GlslSymbol(name);

/// <summary>Uniforms that get their values together, from a buffer (GLSL ES 3.00, 4.3.7).</summary>
/// <param name="name">What the page calls it.</param>
/// <param name="fields">The uniforms in it, in order.</param>
/// <param name="arraySize">How many such blocks there are, or 0 if this is a single one. Each has a buffer of its own.</param>
internal sealed class GlslUniformBlock(string name, GlslStructure fields, int arraySize)
{
    public string Name { get; } = name;

    public GlslStructure Fields { get; } = fields;

    public int ArraySize { get; } = arraySize;

    /// <summary>The shader uses the uniforms through a name for the whole block, as in <c>light.color</c>.</summary>
    public bool HasInstanceName { get; init; }

    /// <summary>The variable of that name or, if there is none, the uniforms themselves.</summary>
    public IReadOnlyList<GlslVariable> Variables { get; set; } = [];

    /// <summary>Something that can happen uses one of its uniforms.</summary>
    public bool IsActive => Variables.Any(variable => variable.IsActive);
}

/// <param name="IsConst">Written with <c>const</c>. Whether a function is the same as one declared
/// earlier depends on this too.</param>
internal readonly record struct GlslParameter(GlslType Type, GlslDirection Direction = GlslDirection.In, bool IsConst = false);

/// <summary>The name and the types of the arguments, which together say which function is meant.</summary>
internal readonly struct GlslSignature(string name, IReadOnlyList<GlslType> types) : IEquatable<GlslSignature>
{
    private readonly IReadOnlyList<GlslType> _types = types;

    public string Name { get; } = name;

    public bool HasUnknownTypes
    {
        get
        {
            foreach (GlslType type in _types)
            {
                if (type.IsUnknown)
                    return true;
            }

            return false;
        }
    }

    public bool Equals(GlslSignature other)
    {
        if (Name != other.Name || _types.Count != other._types.Count)
            return false;
        for (int i = 0; i < _types.Count; i++)
        {
            if (_types[i] != other._types[i])
                return false;
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is GlslSignature other && Equals(other);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.Add(Name, StringComparer.Ordinal);
        foreach (GlslType type in _types)
            hash.Add(type);
        return hash.ToHashCode();
    }

    /// <summary>Such as <c>mix(vec3, vec3, float)</c>.</summary>
    public override string ToString() => $"{Name}({string.Join(", ", _types)})";
}

/// <summary>A function of the shader.</summary>
internal sealed class GlslFunction(string name, GlslType returnType, IReadOnlyList<GlslParameter> parameters)
{
    public string Name { get; } = name;

    public GlslType ReturnType { get; } = returnType;

    public IReadOnlyList<GlslParameter> Parameters { get; } = parameters;

    /// <summary>
    /// The precisions of the result and then of the parameters. Two declarations of a function can give
    /// different ones. The highest counts, and it counts for both, because some drivers compare them.
    /// </summary>
    public GlslPrecision[] Precisions { get; } = new GlslPrecision[parameters.Count + 1];

    /// <summary>It has been declared without a body.</summary>
    public bool HasPrototype { get; set; }

    public bool HasBody => Definition is not null;

    /// <summary>The functions of the shader that this one calls, each with the place of a call.</summary>
    public List<(GlslFunction Function, GlslPosition Position)> Calls { get; } = [];

    /// <summary>The declaration that has the body.</summary>
    public GlslFunctionDeclaration? Definition { get; set; }

    /// <summary>
    /// What is left of the body when everything is taken out that cannot do anything. Null if nothing
    /// that can happen calls the function (<see cref="GlslPruner"/>).
    /// </summary>
    public GlslBlock? ActiveBody { get; set; }

    /// <summary>Functions that can be active at once when this one is called. Zero until it has been worked out.</summary>
    public int CallDepth { get; set; }
}

/// <summary>
/// Stands for all functions of one name. The scopes hold only this, because a variable or structure
/// of that name hides all of them at once. The functions themselves are found by their signature.
/// </summary>
internal sealed class GlslFunctionName(string name) : GlslSymbol(name)
{
    /// <summary>
    /// The type of a parameter could not be worked out. A call that fits none of the functions may then
    /// have meant that one.
    /// </summary>
    public bool HasUnknownTypes { get; set; }
}

/// <summary>
/// What the names in a shader mean at the place that is being checked. There is one table for all
/// scopes, and leaving a scope puts back what it had hidden. So looking up a name costs the same at
/// any depth.
/// </summary>
internal sealed class GlslScopes
{
    private readonly Dictionary<string, Entry> _visible = new(StringComparer.Ordinal);
    private readonly Stack<Scope> _outer = [];
    private Scope _current = new(new GlslPrecisions());

    public bool IsGlobal => _outer.Count == 0;

    /// <summary>The precision that applies where a declaration does not give one.</summary>
    public ref GlslPrecisions Precisions => ref _current.Precisions;

    public void Enter()
    {
        _outer.Push(_current);
        _current = new Scope(_current.Precisions);
    }

    public void Leave()
    {
        foreach (string name in _current.Names)
        {
            if (_visible[name].Hidden is { } hidden)
                _visible[name] = hidden;
            else
                _visible.Remove(name);
        }

        _current = _outer.Pop();
    }

    public GlslSymbol? Find(string name) => _visible.GetValueOrDefault(name)?.Symbol;

    /// <summary>Gives a name a meaning in this scope. Answers false if it has one here already.</summary>
    public bool TryDeclare(GlslSymbol symbol)
    {
        Entry? known = _visible.GetValueOrDefault(symbol.Name);
        if (known?.Scope == _current)
            return false;
        _visible[symbol.Name] = new Entry(symbol, _current, known);
        _current.Names.Add(symbol.Name);
        return true;
    }

    private sealed record Entry(GlslSymbol Symbol, Scope Scope, Entry? Hidden);

    private sealed class Scope(GlslPrecisions precisions)
    {
        public GlslPrecisions Precisions = precisions;

        public List<string> Names { get; } = [];
    }
}

/// <summary>The default precision of each type that can have one (GLSL ES 1.00, 4.5.3; GLSL ES 3.00, 4.5.4).</summary>
internal struct GlslPrecisions
{
    private const int BitsForOne = 2;

    private GlslPrecision _float;
    private GlslPrecision _int;

    /// <summary>Those of the samplers, two bits for each.</summary>
    private uint _samplers;

    public static GlslPrecisions For(GlslStage stage)
    {
        // A fragment shader has to say what precision it wants for floating point numbers, and every shader has to
        // say it for the samplers that came with GLSL ES 3.00.
        return new GlslPrecisions
        {
            [GlslBasicType.Float] = stage == GlslStage.Vertex ? GlslPrecision.High : GlslPrecision.None,
            [GlslBasicType.Int] = stage == GlslStage.Vertex ? GlslPrecision.High : GlslPrecision.Medium,
            [GlslBasicType.Sampler2D] = GlslPrecision.Low,
            [GlslBasicType.SamplerCube] = GlslPrecision.Low,
        };
    }

    /// <summary><see cref="GlslPrecision.None"/> if there is no default, or if the type has no precision at all.</summary>
    public GlslPrecision this[GlslBasicType basic]
    {
        readonly get => basic switch
        {
            GlslBasicType.Float => _float,
            GlslBasicType.Int or GlslBasicType.UInt => _int,
            _ when new GlslType(basic).IsSampler => (GlslPrecision)((_samplers >> ShiftFor(basic)) & ((1 << BitsForOne) - 1)),
            _ => GlslPrecision.None,
        };
        set
        {
            if (basic == GlslBasicType.Float)
                _float = value;
            else if (basic == GlslBasicType.Int)
                _int = value;
            else if (new GlslType(basic).IsSampler)
                _samplers = (_samplers & ~(((1u << BitsForOne) - 1) << ShiftFor(basic))) | ((uint)value << ShiftFor(basic));
            else
                throw new ArgumentOutOfRangeException(nameof(basic), basic, "This type has no default precision.");
        }
    }

    private static int ShiftFor(GlslBasicType sampler) => BitsForOne * (sampler - GlslBasicType.Sampler2D);
}
