using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Creating and deleting objects.
public partial class WebGLContext
{
    /// <summary>What nobody has any more, from the thread that cleans up. The next turn deletes it.</summary>
    private readonly ConcurrentQueue<WebGLObject> _abandoned = [];

    /// <summary><c>createBuffer</c></summary>
    /// <remarks>
    /// None of these operations ever answers null. While the context is lost, they give objects that are of no
    /// use, and stay so when it comes back.
    /// </remarks>
    public WebGLBuffer CreateBuffer()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenBuffers(name);
        return new WebGLBuffer(this, name[0]);
    }

    /// <summary><c>createFramebuffer</c></summary>
    public WebGLFramebuffer CreateFramebuffer()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenFramebuffers(name);
        return new WebGLFramebuffer(this, name[0], _limits.Shaders.DrawBuffers, IsWebGL2);
    }

    /// <summary><c>createProgram</c></summary>
    public WebGLProgram CreateProgram()
    {
        CanCreate();
        return new WebGLProgram(this);
    }

    /// <summary><c>createRenderbuffer</c></summary>
    public WebGLRenderbuffer CreateRenderbuffer()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenRenderbuffers(name);
        return new WebGLRenderbuffer(this, name[0]);
    }

    /// <summary><c>createShader</c>. The answer is null if the type is wrong.</summary>
    public WebGLShader? CreateShader(uint type)
    {
        CanCreate();
        if (type is GL_VERTEX_SHADER or GL_FRAGMENT_SHADER)
            return new WebGLShader(this, type);

        Fail(GL_INVALID_ENUM, "createShader", "The type is neither VERTEX_SHADER nor FRAGMENT_SHADER.");
        return null;
    }

    /// <summary><c>createTexture</c></summary>
    public WebGLTexture CreateTexture()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenTextures(name);
        return new WebGLTexture(this, name[0]);
    }

    /// <summary><c>deleteBuffer</c>. Null and buffers that are deleted already are no mistake.</summary>
    public void DeleteBuffer(WebGLBuffer? buffer)
    {
        if (!CanDelete(buffer, "deleteBuffer"))
            return;

        // Array objects that are not in use keep it, and with it its memory. Mesa does not delete what transform feedback
        // fills at the moment.
        buffer.IsDeleted = true;
        buffer.Holders -= _state.Remove(buffer);
        if (!_state.Capture.Keeps(buffer))
            Delete(buffer);
    }

    /// <summary>Ends a pause that nobody else will end, because the page has forgotten the object. No driver deletes one that is active.</summary>
    private protected virtual void EndAbandoned(WebGLTransformFeedback transformFeedback)
    {
    }

    /// <summary><c>deleteFramebuffer</c>. If it is in use, the drawing buffer takes its place.</summary>
    public void DeleteFramebuffer(WebGLFramebuffer? framebuffer)
    {
        if (!CanDelete(framebuffer, "deleteFramebuffer"))
            return;
        if (_state.Framebuffer == framebuffer || _state.ReadFramebuffer == framebuffer)
        {
            _state.Framebuffer = _state.Framebuffer == framebuffer ? null : _state.Framebuffer;
            _state.ReadFramebuffer = _state.ReadFramebuffer == framebuffer ? null : _state.ReadFramebuffer;
            BindCurrentFramebuffer();
        }

        Delete(framebuffer);
    }

    /// <summary><c>deleteProgram</c>. If it is in use, it stays until another one is.</summary>
    public void DeleteProgram(WebGLProgram? program)
    {
        if (!CanDelete(program, "deleteProgram"))
            return;

        program.IsDeleted = true;
        if (_state.Program != program)
            Delete(program);
    }

    /// <summary><c>deleteRenderbuffer</c>. Framebuffers that are not in use keep it.</summary>
    public void DeleteRenderbuffer(WebGLRenderbuffer? renderbuffer)
    {
        if (!CanDelete(renderbuffer, "deleteRenderbuffer"))
            return;
        if (_state.Renderbuffer == renderbuffer)
            _state.Renderbuffer = null;
        Detach(renderbuffer);
        Delete(renderbuffer);
    }

    /// <summary><c>deleteShader</c>. Programs that it is attached to keep it.</summary>
    public void DeleteShader(WebGLShader? shader)
    {
        if (CanDelete(shader, "deleteShader"))
            shader.IsDeleted = true;
    }

    /// <summary><c>deleteTexture</c>. Framebuffers that are not in use keep it.</summary>
    public void DeleteTexture(WebGLTexture? texture)
    {
        if (!CanDelete(texture, "deleteTexture"))
            return;

        foreach (ref TextureUnit unit in _state.TextureUnits.AsSpan())
        {
            if (texture.WasBound && unit.Get(texture.Target) == texture)
                unit.Set(texture.Target, null);
        }

        Detach(texture);
        Delete(texture);
    }

    /// <summary><c>isBuffer</c>. It is none before it was bound for the first time.</summary>
    public bool IsBuffer(WebGLBuffer? buffer) => Exists(buffer) && buffer.WasBound;

    /// <summary><c>isFramebuffer</c>. It is none before it was bound for the first time.</summary>
    public bool IsFramebuffer(WebGLFramebuffer? framebuffer) => Exists(framebuffer) && framebuffer.WasBound;

    /// <summary><c>isProgram</c></summary>
    public bool IsProgram(WebGLProgram? program) => Exists(program);

    /// <summary><c>isRenderbuffer</c>. It is none before it was bound for the first time.</summary>
    public bool IsRenderbuffer(WebGLRenderbuffer? renderbuffer) => Exists(renderbuffer) && renderbuffer.WasBound;

    /// <summary><c>isShader</c></summary>
    public bool IsShader(WebGLShader? shader) => Exists(shader);

    /// <summary><c>isTexture</c>. It is none before it was bound for the first time.</summary>
    public bool IsTexture(WebGLTexture? texture) => Exists(texture) && texture.WasBound;

    /// <summary>
    /// Called by an object that nobody has any more. This is the thread that cleans up, and no context is
    /// current on it.
    /// </summary>
    internal void Abandon(WebGLObject value) => _abandoned.Enqueue(value);

    /// <summary>Whether the driver can make something new. If not, the context is lost.</summary>
    private protected bool CanCreate()
    {
        if (!Begin())
            return false;

        // A script can create and forget objects for a long time without the end of its turn.
        DeleteAbandoned();
        return true;
    }

    /// <summary>Deletes what nobody has any more. The context has to be current.</summary>
    private void DeleteAbandoned()
    {
        while (_abandoned.TryDequeue(out WebGLObject? value))
        {
            if (value.Life == _life)
                Delete(value);
        }
    }

    /// <summary>Tells the driver that an object is no longer needed.</summary>
    private protected void Delete(WebGLObject value)
    {
        value.IsDeleted = true;
        GC.SuppressFinalize(value);
        ReadOnlySpan<uint> name = [value.Name];
        switch (value)
        {
            case WebGLBuffer:
                _gl.DeleteBuffers(name);
                break;
            case WebGLFramebuffer framebuffer:
                _gl.DeleteFramebuffers(name);
                foreach (Attachment attachment in framebuffer.All)
                    LetGoOf(attachment.Object);
                LetGoOf(framebuffer.InDriver.Depth.Object);
                LetGoOf(framebuffer.InDriver.Stencil.Object);
                break;
            case WebGLProgram program:
                if (program.VertexShader is { } vertex)
                    Detach(program, vertex);
                if (program.FragmentShader is { } fragment)
                    Detach(program, fragment);
                program.TakeLinked()?.Delete();
                break;
            case WebGLRenderbuffer:
                _gl.DeleteRenderbuffers(name);
                break;
            case WebGLTexture:
                _gl.DeleteTextures(name);
                break;
            case WebGLVertexArray { State: var array }:
                _gl.DeleteVertexArrays(name);
                LetGoOf(array.Indices);
                foreach (VertexAttribute attribute in array.Attributes)
                    LetGoOf(attribute.Buffer);
                break;
            case WebGLSampler:
                _gl.DeleteSamplers(name);
                break;
            case WebGLQuery:
                _gl.DeleteQueries(name);
                break;
            case WebGLSync sync:
                _gl.DeleteSync(sync.Fence);
                break;
            case WebGLTransformFeedback transformFeedback:
                EndAbandoned(transformFeedback);
                _gl.DeleteTransformFeedbacks(name);
                foreach (BufferRange range in transformFeedback.Capture.Buffers)
                    LetGoOf(range.Buffer);
                break;
        }

        // What is still part of something else keeps its memory.
        if (value.Holders == 0)
            Refund(value);
    }

    /// <summary>
    /// To be called when a place in a framebuffer, a vertex array or an object for transform feedback gets something else. What
    /// is in such a place stays alive in the driver, even if the page deletes it.
    /// </summary>
    private protected void Exchange(WebGLObject? before, WebGLObject? after)
    {
        if (before == after)
            return;
        if (after is not null)
            after.Holders++;
        LetGoOf(before);
    }

    /// <summary>Something is no longer part of something else. If it was deleted before, its memory is free now.</summary>
    private void LetGoOf(WebGLObject? value)
    {
        if (value is not null && --value.Holders == 0 && value is { IsDeleted: true } and not WebGLBuffer { Captures: > 0 })
            Refund(value);
    }

    /// <summary>Whether there is something to delete.</summary>
    private protected bool CanDelete([NotNullWhen(true)] WebGLObject? value, string operation) =>
        Begin() && value is not null && Belongs(value, operation) && !value.IsDeleted;

    /// <summary>Whether an object of this context is alive. This is a question, and no answer is an error.</summary>
    private protected bool Exists([NotNullWhen(true)] WebGLObject? value) =>
        value is not null && Begin() && value.Context == this && value.Life == _life && !IsGone(value);

    /// <summary>Whether an object is deleted. Shaders and programs only are when nothing uses them any more.</summary>
    private bool IsGone(WebGLObject value) => value.IsDeleted && value switch
    {
        WebGLShader => value.Holders == 0,
        WebGLProgram => value != _state.Program,
        _ => true,
    };

    /// <summary>Whether an object can be bound. Null means that nothing is to be bound.</summary>
    private protected bool CanBind(WebGLObject? value, string operation)
    {
        if (value is null)
            return true;
        if (!Belongs(value, operation))
            return false;
        if (!value.IsDeleted)
            return true;

        Fail(GL_INVALID_OPERATION, operation, $"{Name(value)} is deleted.");
        return false;
    }

    /// <summary>Whether an object is one of this context, in its present life. If not, that is an error.</summary>
    private bool Belongs(WebGLObject value, string operation)
    {
        if (value.Context != this)
            Fail(GL_INVALID_OPERATION, operation, $"{Name(value)} belongs to another context.");
        else if (value.Life != _life)
            Fail(GL_INVALID_OPERATION, operation, $"{Name(value)} is from before the context was lost.");
        else
            return true;
        return false;
    }

    /// <summary>An object for a message, with the label that the page may have given it.</summary>
    private static string Name(WebGLObject value) => value.Label.Length == 0 ? "The object" : $"The object '{value.Label}'";
}
