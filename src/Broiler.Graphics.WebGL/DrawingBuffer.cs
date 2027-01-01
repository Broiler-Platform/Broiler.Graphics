using Broiler.Native.OpenGLES;
using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// What a page draws into when it has not chosen a framebuffer of its own. A context without a window does
/// not come with such a thing, so the layer makes one.
/// </summary>
/// <remarks>The context has to be current for every method.</remarks>
/// <param name="samples">How many samples each pixel has, or 0 if edges are not smoothed.</param>
internal sealed class DrawingBuffer(GlesFunctions gl, WebGLContextAttributes attributes, int samples)
{
    private uint _color;
    private uint _depthStencil;

    /// <summary>Where the pixels go that become of the samples. Both are 0 without any.</summary>
    private uint _resolvedFramebuffer;

    private uint _resolvedColor;

    /// <summary>The driver's number for the framebuffer that is drawn into.</summary>
    public uint Framebuffer { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public int Samples { get; } = samples;

    /// <summary>What the colours are. A page can choose something else than bytes.</summary>
    public ImageFormat Format { get; private set; } = ImageFormat.FindSized(attributes.Alpha ? GL_RGBA8 : GL_RGB8, WebGLExtensions.None)!;

    /// <summary>
    /// What the driver has if the page has asked for depths or stencil values. It always has both, as in Chromium, because
    /// that decides which framebuffers a page can copy them from and to. What the page has not asked for is not attached.
    /// </summary>
    public static ImageFormat DepthFormat { get; } = ImageFormat.FindSized(GL_DEPTH24_STENCIL8, WebGLExtensions.None)!;

    /// <summary>Whether there is such storage.</summary>
    public bool HasDepthStorage => attributes.Depth || attributes.Stencil;

    /// <summary>What the page has asked for. A driver may have a depth buffer that comes with a stencil buffer.</summary>
    public PixelBits Bits => Format.Bits with { Depth = attributes.Depth ? 24 : 0, Stencil = attributes.Stencil ? 8 : 0 };

    /// <summary>How many bytes a buffer of some size takes.</summary>
    public long SizeOf(int width, int height, ImageFormat format)
    {
        // A driver has no colours of three bytes, whatever one calls them.
        int color = (format.Bits.Sum + 31) / 32 * 4;
        int depth = HasDepthStorage ? 4 : 0;
        return (long)width * height * (((color + depth) * Math.Max(Samples, 1)) + (Samples > 0 ? color : 0));
    }

    /// <summary>
    /// Makes a buffer of this size and binds it. It holds what somebody else has left there, so the caller has
    /// to clear it. If there is not enough memory, there is none.
    /// </summary>
    public bool TryResize(int width, int height, ImageFormat format, out string diagnostic)
    {
        if (Framebuffer == 0)
            Create();

        // OpenGL ES 3.0 and OpenGL 4.3 both have all of these formats.
        SetStorage(_color, Samples, format.Storage, width, height);
        if (_depthStencil != 0)
            SetStorage(_depthStencil, Samples, DepthFormat.Storage, width, height);
        uint status = GL_FRAMEBUFFER_COMPLETE;
        if (Samples > 0)
        {
            SetStorage(_resolvedColor, 0, format.Storage, width, height);
            gl.BindFramebuffer(GL_FRAMEBUFFER, _resolvedFramebuffer);
            status = gl.CheckFramebufferStatus(GL_FRAMEBUFFER);
        }

        gl.BindFramebuffer(GL_FRAMEBUFFER, Framebuffer);
        if (status == GL_FRAMEBUFFER_COMPLETE)
            status = gl.CheckFramebufferStatus(GL_FRAMEBUFFER);

        // A driver has one flag for each kind of error.
        uint error = gl.GetError();
        for (int i = 0; i < 8 && error != GL_NO_ERROR && gl.GetError() != GL_NO_ERROR; i++)
        {
        }

        if (error != GL_NO_ERROR || status != GL_FRAMEBUFFER_COMPLETE)
        {
            diagnostic = error == GL_OUT_OF_MEMORY
                ? $"There is not enough memory for a drawing buffer of {width}x{height} pixels."
                : $"The driver refused a drawing buffer of {width}x{height} pixels (error 0x{error:X}, status 0x{status:X}).";
            return false;
        }

        Width = width;
        Height = height;
        Format = format;
        diagnostic = "";
        return true;
    }

    /// <summary>
    /// Binds something that can be read. If each pixel has several samples, that is another framebuffer, and
    /// they become one pixel there. The scissor test has to be off.
    /// </summary>
    public void Resolve()
    {
        if (Samples == 0)
        {
            gl.BindFramebuffer(GL_FRAMEBUFFER, Framebuffer);
            return;
        }

        gl.BindFramebuffer(GL_READ_FRAMEBUFFER, Framebuffer);
        gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, _resolvedFramebuffer);
        gl.BlitFramebuffer(0, 0, Width, Height, 0, 0, Width, Height, GL_COLOR_BUFFER_BIT, GL_NEAREST);
        gl.BindFramebuffer(GL_FRAMEBUFFER, _resolvedFramebuffer);
    }

    private void Create()
    {
        if (Samples > 0)
            (_resolvedFramebuffer, _resolvedColor) = CreateFramebuffer();
        (Framebuffer, _color) = CreateFramebuffer();
        if (!HasDepthStorage)
            return;

        _depthStencil = CreateRenderbuffer();
        if (attributes.Depth)
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, _depthStencil);
        if (attributes.Stencil)
            gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_STENCIL_ATTACHMENT, GL_RENDERBUFFER, _depthStencil);
    }

    private (uint Framebuffer, uint Color) CreateFramebuffer()
    {
        Span<uint> name = [0];
        gl.GenFramebuffers(name);
        gl.BindFramebuffer(GL_FRAMEBUFFER, name[0]);
        uint color = CreateRenderbuffer();
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_RENDERBUFFER, color);
        return (name[0], color);
    }

    /// <summary>A name becomes a renderbuffer when it is bound, and only then it can be attached.</summary>
    private uint CreateRenderbuffer()
    {
        Span<uint> name = [0];
        gl.GenRenderbuffers(name);
        gl.BindRenderbuffer(GL_RENDERBUFFER, name[0]);
        return name[0];
    }

    private void SetStorage(uint renderbuffer, int count, uint format, int width, int height)
    {
        gl.BindRenderbuffer(GL_RENDERBUFFER, renderbuffer);
        if (count > 0)
            gl.RenderbufferStorageMultisample(GL_RENDERBUFFER, count, format, width, height);
        else
            gl.RenderbufferStorage(GL_RENDERBUFFER, format, width, height);
    }
}
