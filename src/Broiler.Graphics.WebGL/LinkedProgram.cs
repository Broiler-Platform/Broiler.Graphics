using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Globalization;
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
    private readonly Dictionary<string, GlslActiveVariable> _uniforms = new(StringComparer.Ordinal);

    private LinkedProgram(GlesFunctions gl, uint name, GlslProgram @interface)
    {
        _gl = gl;
        Name = name;
        _interface = @interface;
        foreach (GlslActiveVariable uniform in @interface.Uniforms)
            _uniforms.Add(uniform.Name, uniform);
    }

    /// <summary>The driver's number for the program.</summary>
    public uint Name { get; }

    public int AttributeCount => _interface.Attributes.Count;

    public int UniformCount => _interface.Uniforms.Count;

    /// <summary>Whether the fragment shader gives a colour. If not, the pixels stay as they are (6.38).</summary>
    public bool WritesColor => _interface.ColorOutputs > 0;

    /// <summary>The vertex attributes that the program reads, one bit for each number.</summary>
    public uint AttributeMask { get; private set; }

    /// <summary>Gives the shaders to the driver, or says why it does not want them.</summary>
    /// <param name="interface">Two shaders that fit together.</param>
    public static LinkedProgram? TryLink(GlesFunctions gl, GlslProgram @interface, out string log)
    {
        uint vertex = Compile(gl, GL_VERTEX_SHADER, @interface.VertexSource);
        uint fragment = Compile(gl, GL_FRAGMENT_SHADER, @interface.FragmentSource);
        uint name = gl.CreateProgram();
        gl.AttachShader(name, vertex);
        gl.AttachShader(name, fragment);

        var linked = new LinkedProgram(gl, name, @interface);
        linked.PlaceAttributes();
        gl.LinkProgram(name);
        Span<int> status = [0];
        gl.GetProgramiv(name, GL_LINK_STATUS, status);

        // No page has done anything wrong if this fails, for the front end has checked everything. Still,
        // the driver has the last word, and what it says is the only hint at the reason.
        log = status[0] != 0 ? "" : $"The graphics driver refused the program. {LogsOf(gl, vertex, fragment, name)}";
        gl.DetachShader(name, vertex);
        gl.DetachShader(name, fragment);
        gl.DeleteShader(vertex);
        gl.DeleteShader(fragment);
        if (status[0] != 0)
            return linked;

        gl.DeleteProgram(name);
        return null;
    }

    /// <summary>The number of an attribute, or -1 if the program does not have it.</summary>
    public int GetAttributeLocation(string name) => _attributeLocations.GetValueOrDefault(name, -1);

    /// <summary>
    /// Finds a uniform by the name that the page uses: <c>colour</c>, <c>lights[1].position</c>, and
    /// <c>many</c> or <c>many[0]</c> for the first element of an array.
    /// </summary>
    public WebGLUniformLocation? FindUniform(string name)
    {
        // An array has one entry, and its name ends in [0].
        if (_uniforms.TryGetValue(name, out GlslActiveVariable? uniform) || _uniforms.TryGetValue(name + "[0]", out uniform))
            return Locate(uniform, uniform.DriverName);

        int open = name.LastIndexOf('[');
        if (open < 0 || name[^1] != ']' ||
            !int.TryParse(name.AsSpan(open + 1, name.Length - open - 2), NumberStyles.None, CultureInfo.InvariantCulture, out int index) ||
            !_uniforms.TryGetValue(name[..open] + "[0]", out uniform) || index >= uniform.Size)
        {
            return null;
        }

        return Locate(uniform, $"{uniform.DriverName[..^"[0]".Length]}[{index}]");
    }

    /// <summary>Deletes the driver's program.</summary>
    public void Delete() => _gl.DeleteProgram(Name);

    private WebGLUniformLocation Locate(GlslActiveVariable uniform, string driverName) =>
        new(this, uniform.Type, _gl.GetUniformLocation(Name, driverName));

    /// <summary>
    /// Numbers the attributes one after the other. Without this every driver does it in its own way, and
    /// leaves out those that it can do without. A matrix takes one place for each column.
    /// </summary>
    private void PlaceAttributes()
    {
        int next = 0;
        foreach (GlslActiveVariable attribute in _interface.Attributes)
        {
            _attributeLocations.Add(attribute.Name, next);
            _gl.BindAttribLocation(Name, (uint)next, attribute.DriverName);
            int columns = attribute.Type switch
            {
                GL_FLOAT_MAT2 => 2,
                GL_FLOAT_MAT3 => 3,
                GL_FLOAT_MAT4 => 4,
                _ => 1,
            };
            for (int end = next + columns; next < end; next++)
                AttributeMask |= 1u << next;
        }
    }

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
        foreach ((string title, uint name) in new[] { ("Vertex shader", vertex), ("Fragment shader", fragment), ("Program", program) })
        {
            int length;
            if (name == program)
                gl.GetProgramInfoLog(name, out length, text);
            else
                gl.GetShaderInfoLog(name, out length, text);
            if (length > 0)
                logs.Append(title).Append(": ").Append(Encoding.UTF8.GetString(text, 0, length).Trim()).Append('\n');
        }

        return logs.ToString();
    }
}
