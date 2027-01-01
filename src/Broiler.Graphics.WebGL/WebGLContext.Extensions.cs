using Broiler.Graphics.WebGL.Glsl;
using System;
using System.Collections.Generic;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Extensions, and the operations that they add. WebGL 2 has some of these by itself, under shorter names.
public partial class WebGLContext
{
    private const uint VertexArrayBindingOes = 0x85B5;

    private readonly Dictionary<WebGLExtensions, WebGLExtension> _extensionObjects = [];

    /// <summary>What the page has asked for. Nothing else of an extension works.</summary>
    private protected WebGLExtensions _extensions;

    /// <summary><c>getSupportedExtensions</c>. The answer is null if the context is lost.</summary>
    public IReadOnlyList<string>? GetSupportedExtensions() => Begin() ? WebGLExtension.NamesOf(_limits.Extensions, IsWebGL2) : null;

    /// <summary>
    /// <c>getExtension</c>. From now on the page may use it. The answer is null if there is no such extension,
    /// and always the same object if there is.
    /// </summary>
    public WebGLExtension? GetExtension(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!Begin())
            return null;

        (string found, WebGLExtensions flag) = WebGLExtension.Find(name, IsWebGL2);
        if (flag == WebGLExtensions.None || (_limits.Extensions & flag) == 0)
            return null;

        _extensions |= flag | (WebGLExtension.BroughtBy(flag) & _limits.Extensions);

        // Framebuffers may be complete now that were not before.
        ImagesChanged();
        if (!_extensionObjects.TryGetValue(flag, out WebGLExtension? extension))
            _extensionObjects.Add(flag, extension = new WebGLExtension(this, found, flag));
        return extension;
    }

    /// <summary>
    /// <c>vertexAttribDivisorANGLE</c> of <c>ANGLE_instanced_arrays</c>, and <c>vertexAttribDivisor</c> of WebGL 2: after how
    /// many instances an attribute gets its next value.
    /// </summary>
    public void VertexAttribDivisor(uint index, uint divisor)
    {
        string operation = IsWebGL2 ? "vertexAttribDivisor" : "vertexAttribDivisorANGLE";
        if (!Begin() || !HasAskedFor(WebGLExtensions.InstancedArrays, operation) || !IsAttribute(index, operation))
            return;

        _state.VertexArray.Set(index, _state.VertexArray.Attributes[index] with { Divisor = divisor });
        _gl.VertexAttribDivisor(index, divisor);
    }

    /// <summary><c>createVertexArrayOES</c> of <c>OES_vertex_array_object</c>, and <c>createVertexArray</c> of WebGL 2</summary>
    public WebGLVertexArray CreateVertexArray()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenVertexArrays(name);
        return new WebGLVertexArray(this, name[0], _limits.VertexAttributes);
    }

    /// <summary>
    /// <c>deleteVertexArrayOES</c> or <c>deleteVertexArray</c>. If it is in use, the context's own takes its place.
    /// </summary>
    public void DeleteVertexArray(WebGLVertexArray? vertexArray)
    {
        string operation = IsWebGL2 ? "deleteVertexArray" : "deleteVertexArrayOES";
        if (!Begin() || !HasAskedFor(WebGLExtensions.VertexArrayObject, operation) || !CanDelete(vertexArray, operation))
            return;
        if (_state.VertexArray == vertexArray.State)
            Use(null);
        Delete(vertexArray);
    }

    /// <summary><c>isVertexArrayOES</c> or <c>isVertexArray</c>. It is none before it was bound for the first time.</summary>
    public bool IsVertexArray(WebGLVertexArray? vertexArray) => Exists(vertexArray) && vertexArray.WasBound;

    /// <summary><c>bindVertexArrayOES</c> or <c>bindVertexArray</c>. Null means the context's own.</summary>
    public void BindVertexArray(WebGLVertexArray? vertexArray)
    {
        string operation = IsWebGL2 ? "bindVertexArray" : "bindVertexArrayOES";
        if (!Begin() || !HasAskedFor(WebGLExtensions.VertexArrayObject, operation) || !CanBind(vertexArray, operation))
            return;
        if (vertexArray is not null)
            vertexArray.WasBound = true;
        Use(vertexArray);
    }

    /// <summary>
    /// <c>drawBuffersWEBGL</c> of <c>WEBGL_draw_buffers</c>, and <c>drawBuffers</c> of WebGL 2: where the colours of a fragment
    /// shader go.
    /// </summary>
    public void DrawBuffers(ReadOnlySpan<uint> buffers)
    {
        string operation = IsWebGL2 ? "drawBuffers" : "drawBuffersWEBGL";
        if (!Begin() || !HasAskedFor(WebGLExtensions.DrawBuffers, operation) || (IsWebGL2 && !AreDrawBuffers(buffers, operation)))
            return;
        if (_state.Framebuffer is not { } framebuffer)
        {
            // The drawing buffer has one colour, and it can take the shader's first one or none.
            if (buffers is not ([GL_NONE] or [GL_BACK]))
            {
                Fail(GL_INVALID_OPERATION, operation, "The drawing buffer takes a list with either BACK or NONE.");
                return;
            }

            _state.DrawBuffer = buffers[0];
            _gl.DrawBuffers([buffers[0] == GL_BACK ? GL_COLOR_ATTACHMENT0 : GL_NONE]);
            return;
        }

        if (buffers.Length > framebuffer.DrawBuffers.Length)
        {
            Fail(GL_INVALID_VALUE, operation, "The list is longer than MAX_DRAW_BUFFERS.");
            return;
        }

        for (int i = 0; i < buffers.Length; i++)
        {
            if (buffers[i] != GL_NONE && buffers[i] != GL_COLOR_ATTACHMENT0 + (uint)i)
            {
                Fail(GL_INVALID_OPERATION, operation, "A colour can only go to the attachment with the same number, or to NONE.");
                return;
            }
        }

        framebuffer.DrawBuffers.AsSpan().Clear();
        buffers.CopyTo(framebuffer.DrawBuffers);
        _gl.DrawBuffers(framebuffer.DrawBuffers);
    }

    /// <summary>Whether there are buffers with all of these names. In WebGL 1, a wrong name counts as one in the wrong place.</summary>
    private bool AreDrawBuffers(ReadOnlySpan<uint> buffers, string operation)
    {
        foreach (uint buffer in buffers)
        {
            if (buffer is GL_NONE or GL_BACK || (buffer >= GL_COLOR_ATTACHMENT0 && buffer - GL_COLOR_ATTACHMENT0 < (uint)_limits.Shaders.DrawBuffers))
                continue;

            Fail(GL_INVALID_ENUM, operation, "There is no such buffer.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// <c>getTranslatedShaderSource</c> of <c>WEBGL_debug_shaders</c>: what the driver gets instead of the
    /// page's source. It is empty if the shader is not compiled, if it has an error, or after an error.
    /// </summary>
    public string GetTranslatedShaderSource(WebGLShader shader)
    {
        const string Operation = "getTranslatedShaderSource";
        return Begin() && HasAskedFor(WebGLExtensions.DebugShaders, Operation) && IsUsable(shader, Operation)
            ? shader.Translation?.DriverSource ?? ""
            : "";
    }

    /// <summary>
    /// <c>getSupportedProfiles</c> of <c>WEBGL_compressed_texture_astc</c>: <c>ldr</c> for colours up to 1, and maybe
    /// <c>hdr</c> for greater ones.
    /// </summary>
    public IReadOnlyList<string> GetSupportedProfiles()
    {
        if (!Begin() || !HasAskedFor(WebGLExtensions.CompressedTextureAstc, "getSupportedProfiles"))
            return [];
        return _gl.Extensions.Contains("GL_KHR_texture_compression_astc_hdr") ? ["ldr", "hdr"] : ["ldr"];
    }

    /// <summary>What a shader may contain now. What WebGL 2 has by itself is only in GLSL ES 3.00, and there without an extension.</summary>
    private GlslExtensions ShaderExtensions => WebGLExtension.InShaders(_extensions) & (IsWebGL2 ? GlslExtensions.MultiDraw : GlslExtensions.All);

    private protected bool Has(WebGLExtensions extension) => (_extensions & extension) != 0;

    /// <summary>Whether the page may use an operation of an extension.</summary>
    private protected bool HasAskedFor(WebGLExtensions extension, string operation)
    {
        if (Has(extension))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The page has not asked for the extension that this belongs to.");
        return false;
    }

    private void Use(WebGLVertexArray? vertexArray)
    {
        _state.VertexArrayObject = vertexArray;
        _state.VertexArray = vertexArray?.State ?? _state.DefaultVertexArray;
        _gl.BindVertexArray(_state.VertexArray.Name);
    }

    /// <summary>What an extension or WebGL 2 has added to <c>getParameter</c>.</summary>
    private protected virtual WebGLValue GetAddedParameter(uint name)
    {
        switch (name)
        {
            case GL_FRAGMENT_SHADER_DERIVATIVE_HINT when Has(WebGLExtensions.StandardDerivatives):
                return WebGLValue.From(_state.DerivativeHint);
            case WebGLExtension.MaxTextureMaxAnisotropy when Has(WebGLExtensions.TextureFilterAnisotropic):
                return WebGLValue.From(_limits.Anisotropy);
            case VertexArrayBindingOes when Has(WebGLExtensions.VertexArrayObject):
                return WebGLValue.From(_state.VertexArrayObject);
            case GL_MAX_DRAW_BUFFERS or GL_MAX_COLOR_ATTACHMENTS when Has(WebGLExtensions.DrawBuffers):
                return WebGLValue.From(_limits.Shaders.DrawBuffers);
            case >= GL_DRAW_BUFFER0 when name - GL_DRAW_BUFFER0 < (uint)_limits.Shaders.DrawBuffers && Has(WebGLExtensions.DrawBuffers):
                uint index = name - GL_DRAW_BUFFER0;
                return WebGLValue.From(_state.Framebuffer is { } framebuffer ? framebuffer.DrawBuffers[index] : index == 0 ? _state.DrawBuffer : GL_NONE);
            default:
                Fail(GL_INVALID_ENUM, "getParameter", "There is no such parameter.");
                return WebGLValue.Null;
        }
    }
}
