using Broiler.Native.OpenGLES;
using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What a page draws into when it has not chosen a framebuffer of its own. A context without a window does
/// not come with such a thing, so the layer makes one.
/// </summary>
/// <remarks>The context has to be current for every method.</remarks>
internal sealed class DrawingBuffer(GlesFunctions gl, WebGLContextAttributes attributes, int longestSide)
{
    private static readonly float[] s_transparent = [0, 0, 0, 0];

    private uint _framebuffer;
    private uint _color;
    private uint _depthStencil;

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>Makes an empty buffer of this size. A side of zero becomes one pixel.</summary>
    public bool TryResize(int width, int height, out string diagnostic)
    {
        width = Math.Clamp(width, 1, longestSide);
        height = Math.Clamp(height, 1, longestSide);
        if (_framebuffer == 0)
            Create();

        // OpenGL ES 3.0 and OpenGL 4.3 both have all of these formats. Drivers do not like a stencil buffer
        // alone, so it comes with a depth buffer that is not attached.
        gl.BindRenderbuffer(GL_RENDERBUFFER, _color);
        gl.RenderbufferStorage(GL_RENDERBUFFER, attributes.Alpha ? GL_RGBA8 : GL_RGB8, width, height);
        if (_depthStencil != 0)
        {
            gl.BindRenderbuffer(GL_RENDERBUFFER, _depthStencil);
            gl.RenderbufferStorage(GL_RENDERBUFFER, attributes.Stencil ? GL_DEPTH24_STENCIL8 : GL_DEPTH_COMPONENT24, width, height);
        }

        gl.BindRenderbuffer(GL_RENDERBUFFER, 0);
        uint error = gl.GetError();
        uint status = gl.CheckFramebufferStatus(GL_FRAMEBUFFER);
        if (error != GL_NO_ERROR || status != GL_FRAMEBUFFER_COMPLETE)
        {
            diagnostic = error == GL_OUT_OF_MEMORY
                ? $"There is not enough memory for a drawing buffer of {width}x{height} pixels."
                : $"The driver refused a drawing buffer of {width}x{height} pixels (error 0x{error:X}, status 0x{status:X}).";
            return false;
        }

        Width = width;
        Height = height;
        Clear();
        diagnostic = "";
        return true;
    }

    private void Create()
    {
        Span<uint> name = [0];
        gl.GenFramebuffers(name);
        _framebuffer = name[0];
        gl.BindFramebuffer(GL_FRAMEBUFFER, _framebuffer);

        _color = CreateRenderbuffer();
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, _color);
        if (!attributes.Depth && !attributes.Stencil)
            return;

        _depthStencil = CreateRenderbuffer();
        if (attributes.Depth)
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, _depthStencil);
        if (attributes.Stencil)
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_STENCIL_ATTACHMENT, GL_RENDERBUFFER, _depthStencil);
    }

    /// <summary>A name becomes a renderbuffer when it is bound, and only then it can be attached.</summary>
    private uint CreateRenderbuffer()
    {
        Span<uint> name = [0];
        gl.GenRenderbuffers(name);
        gl.BindRenderbuffer(GL_RENDERBUFFER, name[0]);
        return name[0];
    }

    /// <summary>
    /// Makes everything transparent black, with the greatest depth. New memory holds whatever another program
    /// left in it, which is none of the page's business. These commands do not touch the colour that the page
    /// has chosen for its own <c>clear</c>.
    /// </summary>
    private void Clear()
    {
        gl.ClearBufferfv(GL_COLOR, 0, s_transparent);
        if (attributes.Depth && attributes.Stencil)
            gl.ClearBufferfi(GL_DEPTH_STENCIL, 0, 1, 0);
        else if (attributes.Depth)
            gl.ClearBufferfv(GL_DEPTH, 0, [1]);
        else if (attributes.Stencil)
            gl.ClearBufferiv(GL_STENCIL, 0, [0]);
    }
}
