using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What a link has made: the driver's program, and what a page can ask about it. The answers come from the
/// front end and not from the driver, whose answers depend on how much it optimizes.
/// </summary>
internal sealed class LinkedProgram
{
    private readonly GlesFunctions _gl;
    private readonly GlslProgram _interface;
    private readonly Dictionary<string, int> _attributeLocations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedUniform> _uniforms;

    private bool? _hasSamplerConflict;

    private LinkedProgram(GlesFunctions gl, uint name, GlslProgram @interface)
    {
        _gl = gl;
        Name = name;
        _interface = @interface;
        Uniforms = [.. @interface.Uniforms.Select(uniform => new LinkedUniform(gl, name, uniform))];
        Samplers = [.. Uniforms.Where(uniform => uniform.Kind is UniformKind.Sampler)];
        _uniforms = Uniforms.ToDictionary(uniform => uniform.Info.Name, StringComparer.Ordinal);
    }

    /// <summary>The driver's number for the program.</summary>
    public uint Name { get; }

    public IReadOnlyList<GlslActiveVariable> Attributes => _interface.Attributes;

    public LinkedUniform[] Uniforms { get; }

    /// <summary>The uniforms that name a texture unit.</summary>
    public LinkedUniform[] Samplers { get; }

    /// <summary>
    /// How many buffers the fragment shader gives a colour. If it is none, the pixels stay as they are (6.38).
    /// </summary>
    public int ColorOutputs => _interface.ColorOutputs;

    /// <summary>The vertex attributes that the program reads, one bit for each number.</summary>
    public uint AttributeMask { get; private set; }

    /// <summary>Gives the shaders to the driver, or says why that is not possible.</summary>
    /// <param name="interface">Two shaders that fit together.</param>
    /// <param name="wanted">The numbers that the page wants for attributes.</param>
    /// <param name="limit">How many vertex attributes there are.</param>
    public static LinkedProgram? TryLink(GlesFunctions gl, GlslProgram @interface, IReadOnlyDictionary<string, uint> wanted, int limit, out string log)
    {
        uint name = gl.CreateProgram();
        var linked = new LinkedProgram(gl, name, @interface);
        if (!linked.PlaceAttributes(wanted, limit, out log))
        {
            linked.Delete();
            return null;
        }

        uint vertex = Compile(gl, GL_VERTEX_SHADER, @interface.VertexSource);
        uint fragment = Compile(gl, GL_FRAGMENT_SHADER, @interface.FragmentSource);
        gl.AttachShader(name, vertex);
        gl.AttachShader(name, fragment);
        gl.LinkProgram(name);
        Span<int> status = [0];
        gl.GetProgramiv(name, GL_LINK_STATUS, status);

        // No page has done anything wrong if this fails, for the front end has checked everything. Still,
        // the driver has the last word, and what it says is the only hint at the reason.
        if (status[0] == 0)
            log = $"The graphics driver refused the program. {LogsOf(gl, vertex, fragment, name)}";
        gl.DetachShader(name, vertex);
        gl.DetachShader(name, fragment);
        gl.DeleteShader(vertex);
        gl.DeleteShader(fragment);
        if (status[0] != 0)
            return linked;

        linked.Delete();
        return null;
    }

    /// <summary>The number of an attribute, or -1 if the program does not have it.</summary>
    public int GetAttributeLocation(string name) => _attributeLocations.GetValueOrDefault(name, -1);

    /// <summary>
    /// Finds a uniform by the name that the page uses: <c>colour</c>, <c>lights[1].position</c>, and
    /// <c>many</c> or <c>many[0]</c> for the first element of an array.
    /// </summary>
    /// <param name="owner">The program that this is the link of.</param>
    public WebGLUniformLocation? FindUniform(WebGLProgram owner, string name)
    {
        // An array has one entry, and its name ends in [0].
        if (_uniforms.TryGetValue(name, out LinkedUniform? uniform) || _uniforms.TryGetValue(name + "[0]", out uniform))
            return new WebGLUniformLocation(owner, this, uniform, 0);

        int open = name.LastIndexOf('[');
        if (open < 0 || name[^1] != ']' ||
            !int.TryParse(name.AsSpan(open + 1, name.Length - open - 2), NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            !_uniforms.TryGetValue(name[..open] + "[0]", out uniform) || index >= uniform.Info.Size)
        {
            return null;
        }

        return new WebGLUniformLocation(owner, this, uniform, index);
    }

    /// <summary>To be called when a sampler reads from another unit than before.</summary>
    public void SamplersChanged() => _hasSamplerConflict = null;

    /// <summary>Whether two samplers of different types read from one unit. No driver can draw then.</summary>
    public bool HasSamplerConflict() => _hasSamplerConflict ??= FindSamplerConflict();

    private bool FindSamplerConflict()
    {
        for (int i = 1; i < Samplers.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                if (Samplers[i].Info.Type != Samplers[j].Info.Type && Samplers[i].Integers.AsSpan().ContainsAny(Samplers[j].Integers))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Deletes the driver's program.</summary>
    public void Delete() => _gl.DeleteProgram(Name);

    /// <summary>
    /// Gives each attribute the number that the page wants, and the others the first ones that are left.
    /// Without this every driver does it in its own way, and leaves out those that it can do without. A matrix
    /// takes one place for each column.
    /// </summary>
    private bool PlaceAttributes(IReadOnlyDictionary<string, uint> wanted, int limit, out string log)
    {
        foreach (GlslActiveVariable attribute in Attributes)
        {
            if (!wanted.TryGetValue(attribute.Name, out uint place))
                continue;
            if (place + (uint)ColumnsOf(attribute.Type) > (uint)limit)
            {
                log = $"The attribute '{attribute.Name}' does not fit at {place}. The driver has {limit} places.";
                return false;
            }

            // OpenGL ES would let two of them share a place, and WebGL does not (6.31).
            if (!TryPlace(attribute, (int)place))
            {
                log = $"The attribute '{attribute.Name}' is bound to a place that another one has.";
                return false;
            }
        }

        foreach (GlslActiveVariable attribute in Attributes)
        {
            if (_attributeLocations.ContainsKey(attribute.Name))
                continue;

            int place = 0;
            while (place + ColumnsOf(attribute.Type) <= limit && !TryPlace(attribute, place))
                place++;
            if (!_attributeLocations.ContainsKey(attribute.Name))
            {
                log = $"There is no place left for the attribute '{attribute.Name}'.";
                return false;
            }
        }

        log = "";
        return true;
    }

    private bool TryPlace(GlslActiveVariable attribute, int place)
    {
        uint bits = ((1u << ColumnsOf(attribute.Type)) - 1) << place;
        if ((AttributeMask & bits) != 0)
            return false;

        AttributeMask |= bits;
        _attributeLocations.Add(attribute.Name, place);
        _gl.BindAttribLocation(Name, (uint)place, attribute.DriverName);
        return true;
    }

    private static int ColumnsOf(uint type) => type switch
    {
        GL_FLOAT_MAT2 => 2,
        GL_FLOAT_MAT3 => 3,
        GL_FLOAT_MAT4 => 4,
        _ => 1,
    };

    private static uint Compile(GlesFunctions gl, uint type, string source)
    {
        uint shader = gl.CreateShader(type);
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        return shader;
    }

    private static string LogsOf(GlesFunctions gl, uint vertex, uint fragment, uint program)
    {
        var text = new byte[4096];
        var logs = new StringBuilder();
        foreach ((string title, uint name, bool isProgram) in new[] { ("Vertex shader", vertex, false), ("Fragment shader", fragment, false), ("Program", program, true) })
        {
            int length;
            if (isProgram)
                gl.GetProgramInfoLog(name, out length, text);
            else
                gl.GetShaderInfoLog(name, out length, text);
            if (length > 0)
                logs.Append(title).Append(": ").Append(Encoding.UTF8.GetString(text, 0, length).Trim()).Append('\n');
        }

        return logs.ToString();
    }
}

/// <summary>What a uniform holds.</summary>
internal enum UniformKind
{
    Float,
    Integer,
    Boolean,
    Matrix,
    Sampler,
}

/// <summary>
/// A uniform with its values. The driver has them too, except for those that it can do without. A page should
/// not notice that, so it gets its answers from here.
/// </summary>
internal sealed class LinkedUniform
{
    private const int Unknown = -2;

    private readonly GlesFunctions _gl;
    private readonly uint _program;
    private readonly string _driverName;
    private readonly int[] _locations;

    public LinkedUniform(GlesFunctions gl, uint program, GlslActiveVariable uniform)
    {
        _gl = gl;
        _program = program;
        _driverName = uniform.DriverName;
        Info = new WebGLActiveInfo(uniform.Name, uniform.Type, uniform.Size);
        (Kind, Components) = uniform.Type switch
        {
            GL_FLOAT => (UniformKind.Float, 1),
            GL_FLOAT_VEC2 => (UniformKind.Float, 2),
            GL_FLOAT_VEC3 => (UniformKind.Float, 3),
            GL_FLOAT_VEC4 => (UniformKind.Float, 4),
            GL_INT => (UniformKind.Integer, 1),
            GL_INT_VEC2 => (UniformKind.Integer, 2),
            GL_INT_VEC3 => (UniformKind.Integer, 3),
            GL_INT_VEC4 => (UniformKind.Integer, 4),
            GL_BOOL => (UniformKind.Boolean, 1),
            GL_BOOL_VEC2 => (UniformKind.Boolean, 2),
            GL_BOOL_VEC3 => (UniformKind.Boolean, 3),
            GL_BOOL_VEC4 => (UniformKind.Boolean, 4),
            GL_FLOAT_MAT2 => (UniformKind.Matrix, 4),
            GL_FLOAT_MAT3 => (UniformKind.Matrix, 9),
            GL_FLOAT_MAT4 => (UniformKind.Matrix, 16),
            _ => (UniformKind.Sampler, 1),
        };
        bool isFloat = Kind is UniformKind.Float or UniformKind.Matrix;
        Floats = isFloat ? new float[Components * uniform.Size] : [];
        Integers = isFloat ? [] : new int[Components * uniform.Size];
        _locations = new int[uniform.Size];
        Array.Fill(_locations, Unknown);
    }

    /// <summary>What a page learns about it.</summary>
    public WebGLActiveInfo Info { get; }

    public UniformKind Kind { get; }

    /// <summary>How many numbers each element has.</summary>
    public int Components { get; }

    /// <summary>The values, if they are floats or matrices.</summary>
    public float[] Floats { get; }

    /// <summary>The values, if they are integers, booleans or texture units.</summary>
    public int[] Integers { get; }

    /// <summary>
    /// The driver's number for an element, or -1 if it does without that one. Values for -1 are ignored.
    /// </summary>
    public int LocationOf(int element)
    {
        if (_locations[element] == Unknown)
            _locations[element] = _gl.GetUniformLocation(_program, element == 0 ? _driverName : $"{_driverName[..^"[0]".Length]}[{element}]");
        return _locations[element];
    }

    /// <summary>The value of an element, in the type that WebGL has for it.</summary>
    public WebGLValue GetValue(int element)
    {
        ReadOnlySpan<float> floats = Floats.Length == 0 ? [] : Floats.AsSpan(element * Components, Components);
        ReadOnlySpan<int> integers = Integers.Length == 0 ? [] : Integers.AsSpan(element * Components, Components);
        switch (Kind)
        {
            case UniformKind.Float or UniformKind.Matrix:
                return Components == 1 ? WebGLValue.From(floats[0]) : WebGLValue.List(floats);
            case UniformKind.Integer or UniformKind.Sampler:
                return Components == 1 ? WebGLValue.From(integers[0]) : WebGLValue.List(integers);
            default:
                Span<bool> booleans = stackalloc bool[Components];
                for (int i = 0; i < Components; i++)
                    booleans[i] = integers[i] != 0;
                return Components == 1 ? WebGLValue.From(booleans[0]) : WebGLValue.List(booleans);
        }
    }
}
