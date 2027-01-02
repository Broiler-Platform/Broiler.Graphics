using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What a link has made: the driver's program, and what a page can ask about it. The answers come from the
/// front end and not from the driver, whose answers depend on how much it optimizes.
/// </summary>
internal sealed class LinkedProgram
{
    /// <summary>What OpenGL answers for the number of something that does not exist.</summary>
    public const uint NoIndex = uint.MaxValue;

    private readonly GlesFunctions _gl;
    private readonly GlslProgram _interface;
    private readonly Dictionary<string, int> _attributeLocations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedUniform> _uniforms;

    /// <summary>Where the driver has <c>gl_DrawID</c>, or -1 if it does without. Null before somebody wants to know.</summary>
    private int? _drawNumber;

    /// <summary>The same for what makes the positions of points smaller.</summary>
    private int? _pointShrink;

    private bool? _hasSamplerConflict;

    private LinkedProgram(GlesFunctions gl, uint name, GlslProgram @interface)
    {
        _gl = gl;
        Name = name;
        _interface = @interface;
        Uniforms = [.. @interface.Uniforms.Select((uniform, i) => new LinkedUniform(gl, name, uniform, (uint)i))];
        Samplers = [.. Uniforms.Where(uniform => uniform.Kind is UniformKind.Sampler)];
        Blocks = [.. @interface.Blocks.Select((block, i) => new LinkedBlock(block, UniformsOf(block, i)))];
        _uniforms = Uniforms.ToDictionary(uniform => uniform.Info.Name, StringComparer.Ordinal);
    }

    /// <summary>The driver's number for the program.</summary>
    public uint Name { get; }

    public IReadOnlyList<GlslActiveVariable> Attributes => _interface.Attributes;

    /// <summary>Tells the vertex shader which of many draws comes next. The program has to be in use.</summary>
    public void SetDrawNumber(int number)
    {
        if (_interface.DrawNumber is not { } name)
            return;

        int location = _drawNumber ??= _gl.GetUniformLocation(Name, name);
        if (location >= 0)
            _gl.Uniform1i(location, number);
    }

    /// <summary>Whether it draws points that the driver drops if their centre is outside of the view.</summary>
    public bool ShrinksPoints => _interface.PointShrink is not null;

    /// <summary>Makes the positions smaller by a part of them. The program has to be in use.</summary>
    public void SetPointShrink(float x, float y)
    {
        int location = _pointShrink ??= _gl.GetUniformLocation(Name, _interface.PointShrink!);
        if (location >= 0)
            _gl.Uniform2f(location, x, y);
    }

    public LinkedUniform[] Uniforms { get; }

    /// <summary>The uniforms that name a texture unit.</summary>
    public LinkedUniform[] Samplers { get; }

    /// <summary>The blocks of uniforms. One that no shader uses needs a buffer, too.</summary>
    public LinkedBlock[] Blocks { get; }

    /// <summary>What transform feedback captures, and whether each variable goes to a buffer of its own.</summary>
    public IReadOnlyList<GlslActiveVariable> Captures => _interface.CapturedVaryings;

    public bool CapturesSeparately { get; private init; }

    /// <summary>The numbers that each vertex puts into each of the buffers for transform feedback.</summary>
    public IReadOnlyList<int> CapturedComponents { get; private init; } = [];

    /// <summary>How many buffers the fragment shader gives a colour.</summary>
    public int ColorOutputs => _interface.ColorOutputs;

    /// <summary>
    /// What kind of colour the fragment shader gives to each buffer. Null stands for none. Behind the end of the list, there
    /// is none either.
    /// </summary>
    public NumberKind?[] OutputKinds { get; private init; } = [];

    /// <summary>The vertex attributes that the program reads, one bit for each number.</summary>
    public uint AttributeMask { get; private set; }

    /// <summary>Those that are whole numbers with a sign, and without.</summary>
    public (uint Signed, uint Unsigned) IntegerAttributes { get; private set; }

    /// <summary>The driver's shaders, until it has linked them.</summary>
    private (uint Vertex, uint Fragment) _shaders;

    /// <summary>Gives the shaders to the driver. It may go on with them while the page does something else.</summary>
    /// <param name="interface">Two shaders that fit together.</param>
    /// <param name="capturesSeparately">Whether transform feedback fills a buffer for each variable.</param>
    public static LinkedProgram Begin(GlesFunctions gl, GlslProgram @interface, bool capturesSeparately)
    {
        uint name = gl.CreateProgram();
        var linked = new LinkedProgram(gl, name, @interface)
        {
            CapturesSeparately = capturesSeparately,
            CapturedComponents = ComponentsOf(@interface.CapturedVaryings, capturesSeparately),
            OutputKinds = KindsOf(@interface),
        };
        linked.PlaceAttributes();
        if (@interface.CapturedVaryings.Count > 0)
            gl.TransformFeedbackVaryings(name, [.. @interface.CapturedVaryings.Select(it => it.DriverName)], capturesSeparately ? GL_SEPARATE_ATTRIBS : GL_INTERLEAVED_ATTRIBS);

        linked._shaders = (Compile(gl, GL_VERTEX_SHADER, @interface.VertexSource), Compile(gl, GL_FRAGMENT_SHADER, @interface.FragmentSource));
        gl.AttachShader(name, linked._shaders.Vertex);
        gl.AttachShader(name, linked._shaders.Fragment);
        gl.LinkProgram(name);
        return linked;
    }

    /// <summary>Whether the driver is done. Only one that compiles on threads of its own knows the question.</summary>
    public bool IsDone()
    {
        Span<int> isDone = [1];
        _gl.GetProgramiv(Name, WebGLContext.CompletionStatus, isDone);
        return isDone[0] != 0;
    }

    /// <summary>Waits for the driver. If that has refused the program, the program is gone, and the log says why.</summary>
    public bool TryFinish(out string log)
    {
        Span<int> status = [0];
        _gl.GetProgramiv(Name, GL_LINK_STATUS, status);

        // No page has done anything wrong if this fails, for the front end has checked everything. Still,
        // the driver has the last word, and what it says is the only hint at the reason.
        bool isLinked = status[0] != 0;
        log = isLinked ? "" : $"The graphics driver refused the program. {LogsOf(_gl, _shaders.Vertex, _shaders.Fragment, Name)}";
        _gl.DetachShader(Name, _shaders.Vertex);
        _gl.DetachShader(Name, _shaders.Fragment);
        DeleteShaders();
        if (!isLinked)
        {
            Delete();
            return false;
        }

        foreach (LinkedBlock block in Blocks)
            block.DriverIndex = _gl.GetUniformBlockIndex(Name, block.Info.DriverName);
        return true;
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
        LinkedUniform? uniform = FindWhole(name);
        int index = 0;
        if (uniform is null && (!TrySplit(name, out string array, out index) || !_uniforms.TryGetValue(array + "[0]", out uniform) || index >= uniform.Info.Size))
            return null;

        // What is in a block gets its value from a buffer, and has no location.
        return uniform.Place is null ? new WebGLUniformLocation(owner, this, uniform, index) : null;
    }

    /// <summary>The number of a uniform, or <see cref="NoIndex"/>. An array has one number, for all of its elements.</summary>
    public uint GetUniformIndex(string name) => FindWhole(name)?.Index ?? NoIndex;

    /// <summary>The number of a block, or <see cref="NoIndex"/>. In an array, each element has its own, and the array has none.</summary>
    public uint GetBlockIndex(string name)
    {
        int found = Array.FindIndex(Blocks, block => block.Info.Name == name);
        return found < 0 ? NoIndex : (uint)found;
    }

    /// <summary>Which buffer an output of the fragment shader goes to, or -1.</summary>
    public int GetOutputLocation(string name)
    {
        foreach (GlslActiveVariable output in _interface.Outputs)
        {
            if (output.Name == name || output.Name == name + "[0]")
                return output.Location ?? -1;
            if (TrySplit(name, out string array, out int index) && output.Name == array + "[0]" && index < output.Size)
                return output.Location + index ?? -1;
        }

        return -1;
    }

    /// <summary>Says where a block finds its values. The driver knows nothing of a block that no shader uses.</summary>
    public void BindBlock(uint index, uint place)
    {
        LinkedBlock block = Blocks[index];
        block.Binding = place;
        if (block.DriverIndex != NoIndex)
            _gl.UniformBlockBinding(Name, block.DriverIndex, place);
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
    public void Delete()
    {
        DeleteShaders();
        _gl.DeleteProgram(Name);
    }

    private void DeleteShaders()
    {
        // The number 0 stands for none, and the driver does nothing then.
        _gl.DeleteShader(_shaders.Vertex);
        _gl.DeleteShader(_shaders.Fragment);
        _shaders = default;
    }

    /// <summary>
    /// Gives each attribute the number that the front end has chosen for it. Without this every driver does it in its own
    /// way, and leaves out those that it can do without. A matrix takes one place for each column.
    /// </summary>
    private void PlaceAttributes()
    {
        foreach (GlslActiveVariable attribute in Attributes)
        {
            if (attribute.Location is not { } place)
                continue;
            uint mask = ((1u << ColumnsOf(attribute.Type)) - 1) << place;
            AttributeMask |= mask;
            IntegerAttributes = NumberKinds.Of(attribute.Type) switch
            {
                NumberKind.Signed => IntegerAttributes with { Signed = IntegerAttributes.Signed | mask },
                NumberKind.Unsigned => IntegerAttributes with { Unsigned = IntegerAttributes.Unsigned | mask },
                _ => IntegerAttributes,
            };
            _attributeLocations.Add(attribute.Name, place);
            _gl.BindAttribLocation(Name, (uint)place, attribute.DriverName);
        }
    }

    /// <summary>The uniforms of a block. All blocks of an array have the same ones, and they name the first.</summary>
    private uint[] UniformsOf(GlslActiveBlock block, int index)
    {
        int first = index;
        if (TrySplit(block.Name, out _, out int element))
            first -= element;
        return [.. Uniforms.Where(uniform => uniform.Place?.Block == first).Select(uniform => uniform.Index)];
    }

    /// <summary>Finds a uniform by its name. An array has one entry, and its name ends in <c>[0]</c>.</summary>
    private LinkedUniform? FindWhole(string name) => _uniforms.GetValueOrDefault(name) ?? _uniforms.GetValueOrDefault(name + "[0]");

    /// <summary>Takes <c>name[12]</c> apart.</summary>
    private static bool TrySplit(string name, out string array, out int index)
    {
        (array, index) = ("", 0);
        int open = name.LastIndexOf('[');
        if (open < 0 || name[^1] != ']' || !int.TryParse(name.AsSpan(open + 1, name.Length - open - 2), NumberStyles.None, CultureInfo.InvariantCulture, out index))
            return false;

        array = name[..open];
        return true;
    }

    /// <summary>A shader in GLSL ES 1.00 has only colours with a fraction, and no names for them.</summary>
    private static NumberKind?[] KindsOf(GlslProgram program)
    {
        var kinds = new NumberKind?[program.ColorOutputs];
        if (program.Outputs.Count == 0)
            Array.Fill(kinds, NumberKind.Float);
        foreach (GlslActiveVariable output in program.Outputs)
            Array.Fill(kinds, NumberKinds.Of(output.Type), output.Location!.Value, output.Size);
        return kinds;
    }

    private static List<int> ComponentsOf(IReadOnlyList<GlslActiveVariable> captures, bool isSeparate)
    {
        var components = new List<int>();
        foreach (GlslActiveVariable capture in captures)
        {
            // None of them is an array, because those cannot be captured.
            int count = RowsOf(capture.Type) * ColumnsOf(capture.Type);
            if (isSeparate || components.Count == 0)
                components.Add(count);
            else
                components[0] += count;
        }

        return components;
    }

    /// <summary>The columns of a matrix, or 1.</summary>
    public static int ColumnsOf(uint type) => type switch
    {
        GL_FLOAT_MAT2 or GL_FLOAT_MAT2x3 or GL_FLOAT_MAT2x4 => 2,
        GL_FLOAT_MAT3 or GL_FLOAT_MAT3x2 or GL_FLOAT_MAT3x4 => 3,
        GL_FLOAT_MAT4 or GL_FLOAT_MAT4x2 or GL_FLOAT_MAT4x3 => 4,
        _ => 1,
    };

    /// <summary>The numbers in a vector, or in a column of a matrix.</summary>
    public static int RowsOf(uint type) => type switch
    {
        GL_FLOAT_VEC2 or GL_INT_VEC2 or GL_UNSIGNED_INT_VEC2 or GL_BOOL_VEC2 or GL_FLOAT_MAT2 or GL_FLOAT_MAT3x2 or GL_FLOAT_MAT4x2 => 2,
        GL_FLOAT_VEC3 or GL_INT_VEC3 or GL_UNSIGNED_INT_VEC3 or GL_BOOL_VEC3 or GL_FLOAT_MAT3 or GL_FLOAT_MAT2x3 or GL_FLOAT_MAT4x3 => 3,
        GL_FLOAT_VEC4 or GL_INT_VEC4 or GL_UNSIGNED_INT_VEC4 or GL_BOOL_VEC4 or GL_FLOAT_MAT4 or GL_FLOAT_MAT2x4 or GL_FLOAT_MAT3x4 => 4,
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

/// <summary>A block of uniforms, and where it finds its values.</summary>
/// <param name="uniforms">The numbers of the uniforms that are in it.</param>
internal sealed class LinkedBlock(GlslActiveBlock info, uint[] uniforms)
{
    public GlslActiveBlock Info { get; } = info;

    public uint[] Uniforms { get; } = uniforms;

    /// <summary>The place for buffers that the page has chosen with <c>uniformBlockBinding</c>.</summary>
    public uint Binding { get; set; }

    /// <summary>The driver's number for it, or <see cref="LinkedProgram.NoIndex"/>.</summary>
    public uint DriverIndex { get; set; } = LinkedProgram.NoIndex;
}

/// <summary>What a uniform holds.</summary>
internal enum UniformKind
{
    Float,
    Integer,
    Unsigned,
    Boolean,
    Matrix,
    Sampler,
}

/// <summary>What a sampler in a shader reads from.</summary>
/// <param name="Target">The target that the texture is bound to.</param>
/// <param name="Kind">What the shader gets.</param>
/// <param name="IsShadow">Whether the shader gets the outcome of a comparison with depths.</param>
internal readonly record struct SamplerType(uint Target, NumberKind Kind, bool IsShadow = false)
{
    public static SamplerType Of(uint type) => type switch
    {
        GL_SAMPLER_CUBE => new(GL_TEXTURE_CUBE_MAP, NumberKind.Float),
        GL_SAMPLER_3D => new(GL_TEXTURE_3D, NumberKind.Float),
        GL_SAMPLER_2D_ARRAY => new(GL_TEXTURE_2D_ARRAY, NumberKind.Float),
        GL_SAMPLER_2D_SHADOW => new(GL_TEXTURE_2D, NumberKind.Float, true),
        GL_SAMPLER_CUBE_SHADOW => new(GL_TEXTURE_CUBE_MAP, NumberKind.Float, true),
        GL_SAMPLER_2D_ARRAY_SHADOW => new(GL_TEXTURE_2D_ARRAY, NumberKind.Float, true),
        GL_INT_SAMPLER_2D => new(GL_TEXTURE_2D, NumberKind.Signed),
        GL_INT_SAMPLER_3D => new(GL_TEXTURE_3D, NumberKind.Signed),
        GL_INT_SAMPLER_CUBE => new(GL_TEXTURE_CUBE_MAP, NumberKind.Signed),
        GL_INT_SAMPLER_2D_ARRAY => new(GL_TEXTURE_2D_ARRAY, NumberKind.Signed),
        GL_UNSIGNED_INT_SAMPLER_2D => new(GL_TEXTURE_2D, NumberKind.Unsigned),
        GL_UNSIGNED_INT_SAMPLER_3D => new(GL_TEXTURE_3D, NumberKind.Unsigned),
        GL_UNSIGNED_INT_SAMPLER_CUBE => new(GL_TEXTURE_CUBE_MAP, NumberKind.Unsigned),
        GL_UNSIGNED_INT_SAMPLER_2D_ARRAY => new(GL_TEXTURE_2D_ARRAY, NumberKind.Unsigned),
        _ => new(GL_TEXTURE_2D, NumberKind.Float),
    };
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

    /// <param name="index">Its number among the uniforms of the program.</param>
    public LinkedUniform(GlesFunctions gl, uint program, GlslActiveVariable uniform, uint index)
    {
        _gl = gl;
        _program = program;
        _driverName = uniform.DriverName;
        Index = index;
        Info = new WebGLActiveInfo(uniform.Name, uniform.Type, uniform.Size);
        Place = uniform.Place;
        Columns = LinkedProgram.ColumnsOf(uniform.Type);
        Components = Columns * LinkedProgram.RowsOf(uniform.Type);
        Kind = uniform.Type switch
        {
            GL_FLOAT or GL_FLOAT_VEC2 or GL_FLOAT_VEC3 or GL_FLOAT_VEC4 => UniformKind.Float,
            GL_INT or GL_INT_VEC2 or GL_INT_VEC3 or GL_INT_VEC4 => UniformKind.Integer,
            GL_UNSIGNED_INT or GL_UNSIGNED_INT_VEC2 or GL_UNSIGNED_INT_VEC3 or GL_UNSIGNED_INT_VEC4 => UniformKind.Unsigned,
            GL_BOOL or GL_BOOL_VEC2 or GL_BOOL_VEC3 or GL_BOOL_VEC4 => UniformKind.Boolean,
            _ => Columns > 1 ? UniformKind.Matrix : UniformKind.Sampler,
        };
        if (Kind == UniformKind.Sampler)
            Sampler = SamplerType.Of(uniform.Type);

        // What is in a block gets its values from a buffer.
        int count = Place is null ? Components * uniform.Size : 0;
        bool isFloat = Kind is UniformKind.Float or UniformKind.Matrix;
        Floats = isFloat ? new float[count] : [];
        Integers = isFloat ? [] : new int[count];
        _locations = Place is null ? new int[uniform.Size] : [];
        Array.Fill(_locations, Unknown);
    }

    public uint Index { get; }

    /// <summary>What a page learns about it.</summary>
    public WebGLActiveInfo Info { get; }

    /// <summary>Where it stands in a block, or null if it is in none.</summary>
    public GlslBlockPlace? Place { get; }

    public UniformKind Kind { get; }

    /// <summary>What it reads from, if it is a sampler.</summary>
    public SamplerType Sampler { get; }

    /// <summary>How many numbers each element has.</summary>
    public int Components { get; }

    /// <summary>The columns of a matrix, or 1.</summary>
    public int Columns { get; }

    /// <summary>The values, if they are floats or matrices.</summary>
    public float[] Floats { get; }

    /// <summary>The values, if they are integers, booleans or texture units. Those without a sign have the same bits.</summary>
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
            case UniformKind.Unsigned:
                return Components == 1 ? WebGLValue.From((uint)integers[0]) : WebGLValue.List(MemoryMarshal.Cast<int, uint>(integers));
            default:
                Span<bool> booleans = stackalloc bool[Components];
                for (int i = 0; i < Components; i++)
                    booleans[i] = integers[i] != 0;
                return Components == 1 ? WebGLValue.From(booleans[0]) : WebGLValue.List(booleans);
        }
    }
}
