using Broiler.Graphics.WebGL.Glsl;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Shaders, programs and uniforms.
public sealed partial class WebGLContext
{
    private const int LongestName = 256;

    private WebGLProgram? _program;

    /// <summary><c>createShader</c>. The answer is null if the type is wrong.</summary>
    public WebGLShader? CreateShader(uint type)
    {
        if (!Begin())
            return null;
        if (type is GL_VERTEX_SHADER or GL_FRAGMENT_SHADER)
            return new WebGLShader(this, type);

        Fail(GL_INVALID_ENUM, "createShader", "The type is neither VERTEX_SHADER nor FRAGMENT_SHADER.");
        return null;
    }

    /// <summary><c>shaderSource</c></summary>
    public void ShaderSource(WebGLShader shader, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (Begin() && Owns(shader, "shaderSource"))
            shader.Source = source;
    }

    /// <summary><c>compileShader</c></summary>
    /// <remarks>
    /// The front end checks the shader here. The driver gets what it has written instead when a program is
    /// linked, because only then it is certain which version of the shader that will be.
    /// </remarks>
    public void CompileShader(WebGLShader shader)
    {
        if (!Begin() || !Owns(shader, "compileShader"))
            return;

        GlslStage stage = shader.Type == GL_VERTEX_SHADER ? GlslStage.Vertex : GlslStage.Fragment;
        shader.Translation = GlslFrontEnd.Translate(stage, shader.Source, GlslExtensions.None, _device.Limits.Shaders);
    }

    /// <summary><c>getShaderParameter</c></summary>
    public WebGLValue GetShaderParameter(WebGLShader shader, uint name)
    {
        if (!Begin() || !Owns(shader, "getShaderParameter"))
            return WebGLValue.Null;

        switch (name)
        {
            case GL_SHADER_TYPE:
                return WebGLValue.FromNumber(shader.Type);
            case GL_COMPILE_STATUS:
                return WebGLValue.FromBoolean(shader.Translation?.DriverSource is not null);
            case GL_DELETE_STATUS:
                return WebGLValue.FromBoolean(false);
            default:
                Fail(GL_INVALID_ENUM, "getShaderParameter", "Shaders have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>getShaderInfoLog</c>: the errors and warnings of the last <c>compileShader</c>.</summary>
    public string? GetShaderInfoLog(WebGLShader shader) =>
        Begin() && Owns(shader, "getShaderInfoLog") ? shader.Translation?.InfoLog ?? "" : null;

    /// <summary><c>createProgram</c></summary>
    public WebGLProgram CreateProgram() => new(this);

    /// <summary><c>attachShader</c>. A program has one shader of each type.</summary>
    public void AttachShader(WebGLProgram program, WebGLShader shader)
    {
        if (!Begin() || !Owns(program, "attachShader") || !Owns(shader, "attachShader"))
            return;

        bool isVertex = shader.Type == GL_VERTEX_SHADER;
        if ((isVertex ? program.VertexShader : program.FragmentShader) is not null)
            Fail(GL_INVALID_OPERATION, "attachShader", "The program already has a shader of this type.");
        else if (isVertex)
            program.VertexShader = shader;
        else
            program.FragmentShader = shader;
    }

    /// <summary><c>linkProgram</c>. If it fails, that is no error: <c>LINK_STATUS</c> and the log say so.</summary>
    public void LinkProgram(WebGLProgram program)
    {
        if (!Begin() || !Owns(program, "linkProgram"))
            return;

        LinkedProgram? before = program.Linked;
        program.Linked = Link(program, out string log);
        program.InfoLog = log;

        // The page sees the new program at once if it is in use, and nothing any more if the link failed.
        if (program == _program)
            _gl.UseProgram(program.Linked?.Name ?? 0);
        before?.Delete();
    }

    private LinkedProgram? Link(WebGLProgram program, out string log)
    {
        if (program is not { VertexShader: { } vertex, FragmentShader: { } fragment })
        {
            log = $"The program has no {(program.VertexShader is null ? "vertex" : "fragment")} shader.";
            return null;
        }

        if (vertex.Translation is null || fragment.Translation is null)
        {
            log = $"The {(vertex.Translation is null ? "vertex" : "fragment")} shader is not compiled.";
            return null;
        }

        GlslProgram linked = GlslFrontEnd.Link(vertex.Translation, fragment.Translation, _device.Limits.Shaders);
        log = linked.InfoLog;
        return linked.IsLinked ? LinkedProgram.TryLink(_gl, linked, out log) : null;
    }

    /// <summary><c>getProgramParameter</c></summary>
    public WebGLValue GetProgramParameter(WebGLProgram program, uint name)
    {
        if (!Begin() || !Owns(program, "getProgramParameter"))
            return WebGLValue.Null;

        switch (name)
        {
            case GL_LINK_STATUS:
                return WebGLValue.FromBoolean(program.Linked is not null);
            case GL_DELETE_STATUS or GL_VALIDATE_STATUS:
                return WebGLValue.FromBoolean(false);
            case GL_ATTACHED_SHADERS:
                return WebGLValue.FromNumber((program.VertexShader is null ? 0 : 1) + (program.FragmentShader is null ? 0 : 1));
            case GL_ACTIVE_ATTRIBUTES:
                return WebGLValue.FromNumber(program.Linked?.AttributeCount ?? 0);
            case GL_ACTIVE_UNIFORMS:
                return WebGLValue.FromNumber(program.Linked?.UniformCount ?? 0);
            default:
                Fail(GL_INVALID_ENUM, "getProgramParameter", "Programs have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>getProgramInfoLog</c>: why the last <c>linkProgram</c> failed.</summary>
    public string? GetProgramInfoLog(WebGLProgram program) =>
        Begin() && Owns(program, "getProgramInfoLog") ? program.InfoLog : null;

    /// <summary><c>useProgram</c>. Null means none.</summary>
    public void UseProgram(WebGLProgram? program)
    {
        if (!Begin() || (program is not null && !Owns(program, "useProgram")))
            return;
        if (program is { Linked: null })
        {
            Fail(GL_INVALID_OPERATION, "useProgram", "The program is not linked.");
            return;
        }

        _program = program;
        _gl.UseProgram(program?.Linked.Name ?? 0);
    }

    /// <summary><c>getAttribLocation</c>. The answer is -1 if the program does not use such an attribute.</summary>
    public int GetAttribLocation(WebGLProgram program, string name) =>
        TryGetLinked(program, name, "getAttribLocation", out LinkedProgram? linked) ? linked.GetAttributeLocation(name) : -1;

    /// <summary>
    /// <c>getUniformLocation</c>. The answer is null if the program does not use such a uniform.
    /// </summary>
    public WebGLUniformLocation? GetUniformLocation(WebGLProgram program, string name) =>
        TryGetLinked(program, name, "getUniformLocation", out LinkedProgram? linked) ? linked.FindUniform(name) : null;

    /// <summary>Whether it makes sense to look the name up at all.</summary>
    private bool TryGetLinked(WebGLProgram program, string name, string operation, [NotNullWhen(true)] out LinkedProgram? linked)
    {
        ArgumentNullException.ThrowIfNull(name);
        linked = null;
        if (!Begin() || !Owns(program, operation))
            return false;
        if (name.Length > LongestName)
        {
            Fail(GL_INVALID_VALUE, operation, "The name has more than 256 characters.");
            return false;
        }

        if (!name.All(CanBeInShader))
        {
            Fail(GL_INVALID_VALUE, operation, "The name has a character that no shader can have.");
            return false;
        }

        // These names belong to the language and to WebGL (6.18). A page cannot have declared them.
        if (name.StartsWith("gl_", StringComparison.Ordinal) || name.StartsWith("webgl_", StringComparison.Ordinal) ||
            name.StartsWith("_webgl_", StringComparison.Ordinal))
        {
            return false;
        }

        linked = program.Linked;
        if (linked is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The program is not linked.");
        return false;
    }

    /// <summary>The characters of GLSL ES 1.00 (3.1): ASCII without <c>" $ ' @ \ `</c>, and white space.</summary>
    private static bool CanBeInShader(char character) =>
        character is (>= ' ' and <= '~' and not ('"' or '$' or '\'' or '@' or '\\' or '`')) or (>= '\t' and <= '\r');

    /// <summary><c>uniform4f</c>, for a <c>vec4</c> or a <c>bvec4</c>. Without a location, nothing happens.</summary>
    public void Uniform4f(WebGLUniformLocation? location, float x, float y, float z, float w)
    {
        if (Begin() && location is not null && CanSet(location, GL_FLOAT_VEC4, GL_BOOL_VEC4, "uniform4f"))
            _gl.Uniform4f(location.DriverLocation, x, y, z, w);
    }

    private bool CanSet(WebGLUniformLocation location, uint type, uint booleanType, string operation)
    {
        if (_program?.Linked != location.Program)
            Fail(GL_INVALID_OPERATION, operation, "The location is not one of the program in use, or it is from before its last link.");
        else if (location.Type != type && location.Type != booleanType)
            Fail(GL_INVALID_OPERATION, operation, "The uniform has another type.");
        else
            return true;
        return false;
    }
}
