using Broiler.Graphics.WebGL.Glsl;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Shaders and programs.
public partial class WebGLContext
{
    /// <summary>
    /// <c>COMPLETION_STATUS_KHR</c> of <c>KHR_parallel_shader_compile</c>. From a lost context, a page has to get the answer
    /// that everything is done, or it would wait for ever.
    /// </summary>
    internal const uint CompletionStatus = 0x91B1;

    /// <summary>Links that the driver has not got yet, the oldest one first.</summary>
    private readonly Queue<PendingLink> _waitingLinks = [];

    /// <summary>The longest name that an operation takes (WebGL 1.0, 6.23; WebGL 2.0, 5.3.2).</summary>
    private int LongestName => IsWebGL2 ? 1024 : 256;

    /// <summary><c>shaderSource</c></summary>
    public void ShaderSource(WebGLShader shader, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (Begin() && IsUsable(shader, "shaderSource"))
            shader.Source = source;
    }

    /// <summary><c>getShaderSource</c>: what the page wrote, and not what the driver gets.</summary>
    public string? GetShaderSource(WebGLShader shader) => Begin() && IsUsable(shader, "getShaderSource") ? shader.Source : null;

    /// <summary><c>compileShader</c></summary>
    /// <remarks>
    /// The front end checks the shader, maybe on another thread. The driver gets what it has written instead when a program is
    /// linked, because only then it is certain which version of the shader that will be.
    /// </remarks>
    public void CompileShader(WebGLShader shader)
    {
        if (!Begin() || !IsUsable(shader, "compileShader"))
            return;

        GlslStage stage = shader.Type == GL_VERTEX_SHADER ? GlslStage.Vertex : GlslStage.Fragment;
        shader.Compilation = ShaderCompilation.Start(stage, shader.Source, ShaderExtensions, _limits.Shaders);
    }

    /// <summary><c>getShaderParameter</c></summary>
    public WebGLValue GetShaderParameter(WebGLShader shader, uint name)
    {
        if (!Begin() || !IsUsable(shader, "getShaderParameter"))
            return IsContextLost && name == CompletionStatus ? WebGLValue.From(true) : WebGLValue.Null;

        switch (name)
        {
            case GL_SHADER_TYPE:
                return WebGLValue.From(shader.Type);
            case GL_COMPILE_STATUS:
                return WebGLValue.From(shader.Translation?.DriverSource is not null);
            case GL_DELETE_STATUS:
                return WebGLValue.From(shader.IsDeleted);
            case CompletionStatus when Has(WebGLExtensions.ParallelShaderCompile):
                return WebGLValue.From(shader.Compilation is not { IsDone: false });
            default:
                Fail(GL_INVALID_ENUM, "getShaderParameter", "Shaders have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>getShaderInfoLog</c>: the errors and warnings of the last <c>compileShader</c>.</summary>
    public string? GetShaderInfoLog(WebGLShader shader) =>
        Begin() && IsUsable(shader, "getShaderInfoLog") ? shader.Translation?.InfoLog ?? "" : null;

    /// <summary><c>getShaderPrecisionFormat</c></summary>
    public WebGLShaderPrecisionFormat? GetShaderPrecisionFormat(uint shaderType, uint precisionType)
    {
        const string Operation = "getShaderPrecisionFormat";
        if (!Begin())
            return null;
        if (shaderType is not (GL_VERTEX_SHADER or GL_FRAGMENT_SHADER))
        {
            Fail(GL_INVALID_ENUM, Operation, "The type is neither VERTEX_SHADER nor FRAGMENT_SHADER.");
            return null;
        }

        if (precisionType is not (>= GL_LOW_FLOAT and <= GL_HIGH_INT))
        {
            Fail(GL_INVALID_ENUM, Operation, "There is no such precision.");
            return null;
        }

        // What a page calls less precise is calculated in the same way as the rest, then.
        if (!_limits.Shaders.KeepsPrecision)
            precisionType = precisionType <= GL_HIGH_FLOAT ? GL_HIGH_FLOAT : GL_HIGH_INT;
        Span<int> range = [0, 0];
        _gl.GetShaderPrecisionFormat(shaderType, precisionType, range, out int precision);
        return new WebGLShaderPrecisionFormat(range[0], range[1], precision);
    }

    /// <summary><c>attachShader</c>. A program has one shader of each type.</summary>
    public void AttachShader(WebGLProgram program, WebGLShader shader)
    {
        const string Operation = "attachShader";
        if (!Begin() || !IsUsable(program, Operation) || !IsUsable(shader, Operation))
            return;

        bool isVertex = shader.Type == GL_VERTEX_SHADER;
        if ((isVertex ? program.VertexShader : program.FragmentShader) is not null)
        {
            Fail(GL_INVALID_OPERATION, Operation, "The program already has a shader of this type.");
            return;
        }

        if (isVertex)
            program.VertexShader = shader;
        else
            program.FragmentShader = shader;
        shader.Holders++;
    }

    /// <summary><c>detachShader</c>. What the last link has made stays as it is.</summary>
    public void DetachShader(WebGLProgram program, WebGLShader shader)
    {
        const string Operation = "detachShader";
        if (!Begin() || !IsUsable(program, Operation) || !IsUsable(shader, Operation))
            return;
        if (program.VertexShader != shader && program.FragmentShader != shader)
            Fail(GL_INVALID_OPERATION, Operation, "The shader is not attached to the program.");
        else
            Detach(program, shader);
    }

    /// <summary><c>getAttachedShaders</c></summary>
    public IReadOnlyList<WebGLShader>? GetAttachedShaders(WebGLProgram program) =>
        Begin() && IsUsable(program, "getAttachedShaders") ? [.. new[] { program.VertexShader, program.FragmentShader }.OfType<WebGLShader>()] : null;

    /// <summary>
    /// <c>bindAttribLocation</c>. The number counts from the next time that the program is linked.
    /// </summary>
    public void BindAttribLocation(WebGLProgram program, uint index, string name)
    {
        const string Operation = "bindAttribLocation";
        ArgumentNullException.ThrowIfNull(name);
        if (!Begin() || !IsUsable(program, Operation) || !IsName(name, Operation))
            return;
        if (IsReserved(name))
            Fail(GL_INVALID_OPERATION, Operation, "The name belongs to the language or to WebGL.");
        else if (IsAttribute(index, Operation))
            program.WantedLocations[name] = index;
    }

    /// <summary><c>linkProgram</c>. If it fails, that is no error: <c>LINK_STATUS</c> and the log say so.</summary>
    public void LinkProgram(WebGLProgram program)
    {
        const string Operation = "linkProgram";
        if (!Begin() || !IsUsable(program, Operation))
            return;
        if (program.Captures > 0)
        {
            Fail(GL_INVALID_OPERATION, Operation, "Transform feedback is running with the program.");
            return;
        }

        LinkedProgram? before = program.TakeLinked();
        program.Pending = StartLink(program, out string log);
        program.InfoLog = log;
        program.IsValid = false;

        // The page sees the new program at once if it is in use, and nothing any more if the link failed. So this has to wait.
        if (program == _state.Program)
            _gl.UseProgram(program.Linked?.Name ?? 0);
        before?.Delete();
    }

    /// <summary><c>getProgramParameter</c></summary>
    public WebGLValue GetProgramParameter(WebGLProgram program, uint name)
    {
        if (!Begin() || !IsUsable(program, "getProgramParameter"))
            return IsContextLost && name == CompletionStatus ? WebGLValue.From(true) : WebGLValue.Null;

        switch (name)
        {
            case GL_LINK_STATUS:
                return WebGLValue.From(program.Linked is not null);
            case GL_DELETE_STATUS:
                return WebGLValue.From(program.IsDeleted);
            case GL_VALIDATE_STATUS:
                return WebGLValue.From(program.IsValid);
            case GL_ATTACHED_SHADERS:
                return WebGLValue.From((program.VertexShader is null ? 0 : 1) + (program.FragmentShader is null ? 0 : 1));
            case GL_ACTIVE_ATTRIBUTES:
                return WebGLValue.From(program.Linked?.Attributes.Count ?? 0);
            case GL_ACTIVE_UNIFORMS:
                return WebGLValue.From(program.Linked?.Uniforms.Length ?? 0);
            case GL_ACTIVE_UNIFORM_BLOCKS when IsWebGL2:
                return WebGLValue.From(program.Linked?.Blocks.Length ?? 0);
            case GL_TRANSFORM_FEEDBACK_BUFFER_MODE when IsWebGL2:
                return WebGLValue.From(program.Linked is { CapturesSeparately: true } ? GL_SEPARATE_ATTRIBS : GL_INTERLEAVED_ATTRIBS);
            case GL_TRANSFORM_FEEDBACK_VARYINGS when IsWebGL2:
                return WebGLValue.From(program.Linked?.Captures.Count ?? 0);
            case CompletionStatus when Has(WebGLExtensions.ParallelShaderCompile):
                BeginLinks();
                return WebGLValue.From(program.Pending is not { } pending || IsDone(pending));
            default:
                Fail(GL_INVALID_ENUM, "getProgramParameter", "Programs have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary>
    /// <c>getProgramInfoLog</c>: why the last <c>linkProgram</c> or <c>validateProgram</c> failed.
    /// </summary>
    public string? GetProgramInfoLog(WebGLProgram program) =>
        Begin() && IsUsable(program, "getProgramInfoLog") ? program.InfoLog : null;

    /// <summary><c>validateProgram</c>: whether the program could draw with the uniforms that it has now.</summary>
    public void ValidateProgram(WebGLProgram program)
    {
        if (!Begin() || !IsUsable(program, "validateProgram"))
            return;

        // The driver would check more, such as the framebuffer. That says nothing about the program.
        program.InfoLog = program.Linked is null ? "The program is not linked."
            : program.Linked.HasSamplerConflict() ? "Samplers of different types read from the same texture unit."
            : "";
        program.IsValid = program.InfoLog.Length == 0;
    }

    /// <summary><c>useProgram</c>. Null means none.</summary>
    public void UseProgram(WebGLProgram? program)
    {
        const string Operation = "useProgram";
        if (!Begin() || !CanBind(program, Operation))
            return;
        if (program is { Linked: null })
        {
            Fail(GL_INVALID_OPERATION, Operation, "The program is not linked.");
            return;
        }

        if (_state.Capture is { IsActive: true, IsPaused: false })
        {
            Fail(GL_INVALID_OPERATION, Operation, "Transform feedback is running with another program.");
            return;
        }

        WebGLProgram? before = _state.Program;
        _state.Program = program;
        _gl.UseProgram(program?.Linked.Name ?? 0);
        if (before is { IsDeleted: true } && before != program)
            Delete(before);
    }

    /// <summary><c>getActiveAttrib</c></summary>
    public WebGLActiveInfo? GetActiveAttrib(WebGLProgram program, uint index)
    {
        const string Operation = "getActiveAttrib";
        if (!Begin() || !IsUsable(program, Operation) || !IsActive(index, program.Linked?.Attributes.Count ?? 0, Operation))
            return null;

        GlslActiveVariable attribute = program.Linked!.Attributes[(int)index];
        return new WebGLActiveInfo(attribute.Name, attribute.Type, attribute.Size);
    }

    /// <summary><c>getActiveUniform</c></summary>
    public WebGLActiveInfo? GetActiveUniform(WebGLProgram program, uint index)
    {
        const string Operation = "getActiveUniform";
        return Begin() && IsUsable(program, Operation) && IsActive(index, program.Linked?.Uniforms.Length ?? 0, Operation)
            ? program.Linked!.Uniforms[index].Info
            : null;
    }

    /// <summary><c>getAttribLocation</c>. The answer is -1 if the program does not use such an attribute.</summary>
    public int GetAttribLocation(WebGLProgram program, string name) =>
        TryGetLinked(program, name, "getAttribLocation", out LinkedProgram? linked) && !IsReserved(name) ? linked.GetAttributeLocation(name) : -1;

    /// <summary>
    /// <c>getUniformLocation</c>. The answer is null if the program does not use such a uniform.
    /// </summary>
    public WebGLUniformLocation? GetUniformLocation(WebGLProgram program, string name) =>
        TryGetLinked(program, name, "getUniformLocation", out LinkedProgram? linked) && !IsReserved(name) ? linked.FindUniform(program, name) : null;

    /// <summary>Waits until the last link of a program is done. The context has to be current.</summary>
    internal void FinishLink(WebGLProgram program)
    {
        if (program.Pending is not { } pending)
            return;

        program.Pending = null;
        BeginLink(pending);
        string log = pending.Log;
        program.Linked = pending.Linked is { } linked && linked.TryFinish(out log) ? linked : null;
        program.InfoLog = log;
        BeginLinks();
    }

    /// <summary>Whether nobody would have to wait for a link any more. A driver that cannot say so makes others wait for it.</summary>
    private bool IsDone(PendingLink link)
    {
        if (!link.IsBegun && !link.IsReady)
            return false;

        BeginLink(link);
        return link.Linked is not { } linked || !_device.LinksInParallel || linked.IsDone();
    }

    /// <summary>Gives a program to the driver. This waits for its shaders.</summary>
    private void BeginLink(PendingLink link) => link.Begin(_limits.Shaders, program =>
    {
        // Mesa takes no names for transform feedback while that is active, whatever the program.
        bool hasLeft = program.CapturedVaryings.Count > 0 && LeaveCapture();
        LinkedProgram linked = LinkedProgram.Begin(_gl, program, link.CapturesSeparately);
        if (hasLeft)
            ReturnToCapture();
        return linked;
    });

    /// <summary>Interrupts transform feedback, if it is active.</summary>
    /// <returns>Whether <see cref="ReturnToCapture"/> has to follow.</returns>
    private protected virtual bool LeaveCapture() => false;

    private protected virtual void ReturnToCapture()
    {
    }

    /// <summary>
    /// Gives the driver what is through the front end by now, if it can work on several programs at the same time. Other
    /// drivers get each program when somebody needs it.
    /// </summary>
    private void BeginLinks()
    {
        while (_device.LinksInParallel && _waitingLinks.TryPeek(out PendingLink? link) && (link.IsBegun || link.IsReady))
        {
            _waitingLinks.Dequeue();
            BeginLink(link);
        }
    }

    /// <summary>Starts a link, or says at once why it cannot work.</summary>
    private PendingLink? StartLink(WebGLProgram program, out string log)
    {
        if (program is not { VertexShader: { } vertex, FragmentShader: { } fragment })
        {
            log = $"The program has no {(program.VertexShader is null ? "vertex" : "fragment")} shader.";
            return null;
        }

        if (vertex.Compilation is null || fragment.Compilation is null)
        {
            log = $"The {(vertex.Compilation is null ? "vertex" : "fragment")} shader is not compiled.";
            return null;
        }

        // What the page wants later counts for the next link.
        log = "";
        (IReadOnlyList<string> captures, bool isSeparate) = program.WantedCaptures;
        var request = new GlslLinkRequest { AttributeLocations = new Dictionary<string, uint>(program.WantedLocations, StringComparer.Ordinal), CapturedVaryings = captures, CapturesSeparately = isSeparate };
        var link = new PendingLink(vertex.Compilation, fragment.Compilation, request);
        if (_device.LinksInParallel)
            _waitingLinks.Enqueue(link);
        return link;
    }

    private static void Detach(WebGLProgram program, WebGLShader shader)
    {
        if (program.VertexShader == shader)
            program.VertexShader = null;
        else
            program.FragmentShader = null;
        shader.Holders--;
    }

    /// <summary>
    /// Whether an operation can use a program or a shader. One that is deleted can still be used, as long as it
    /// is part of something.
    /// </summary>
    private protected bool IsUsable([NotNull] WebGLObject? value, string operation, [CallerArgumentExpression(nameof(value))] string? parameter = null)
    {
        ArgumentNullException.ThrowIfNull(value, parameter);
        if (!Belongs(value, operation))
            return false;
        if (!IsGone(value))
            return true;

        Fail(GL_INVALID_VALUE, operation, "The object is deleted.");
        return false;
    }

    /// <summary>Whether it makes sense to look the name up at all.</summary>
    private protected bool TryGetLinked(WebGLProgram program, string name, string operation, [NotNullWhen(true)] out LinkedProgram? linked)
    {
        ArgumentNullException.ThrowIfNull(name);
        linked = null;
        if (!Begin() || !IsUsable(program, operation) || !IsName(name, operation))
            return false;

        linked = program.Linked;
        if (linked is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The program is not linked.");
        return false;
    }

    private protected bool IsActive(uint index, int count, string operation)
    {
        if (index < (uint)count)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The program does not use that many.");
        return false;
    }

    /// <summary>Whether a shader could contain the name.</summary>
    private bool IsName(string name, string operation)
    {
        if (name.Length > LongestName)
            Fail(GL_INVALID_VALUE, operation, $"The name has more than {LongestName} characters.");
        else if (!name.All(CanBeInShader))
            Fail(GL_INVALID_VALUE, operation, "The name has a character that no shader can have.");
        else
            return true;
        return false;
    }

    /// <summary>These names belong to the language and to WebGL (6.17). A page cannot have declared them.</summary>
    private protected static bool IsReserved(string name) =>
        name.StartsWith("gl_", StringComparison.Ordinal) || name.StartsWith("webgl_", StringComparison.Ordinal) || name.StartsWith("_webgl_", StringComparison.Ordinal);

    /// <summary>The characters of GLSL ES 1.00 (3.1): ASCII without <c>" $ ' @ \ `</c>, and white space.</summary>
    private static bool CanBeInShader(char character) =>
        character is (>= ' ' and <= '~' and not ('"' or '$' or '\'' or '@' or '\\' or '`')) or (>= '\t' and <= '\r');
}
