using System;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Framebuffers and renderbuffers.
public sealed partial class WebGLContext
{
    /// <summary>
    /// Counts the changes of images and attachments. Whoever has worked something out from them can see whether
    /// it still holds.
    /// </summary>
    private int _imageVersion;

    private Func<uint>? _askDriver;

    /// <summary><c>bindFramebuffer</c>. Null means the drawing buffer.</summary>
    public void BindFramebuffer(uint target, WebGLFramebuffer? framebuffer)
    {
        const string Operation = "bindFramebuffer";
        if (!Begin() || !CanBind(framebuffer, Operation) || !IsFramebufferTarget(target, Operation))
            return;

        _state.Framebuffer = framebuffer;
        if (framebuffer is not null)
            framebuffer.WasBound = true;
        BindCurrentFramebuffer();
    }

    /// <summary><c>bindRenderbuffer</c>. Null means none.</summary>
    public void BindRenderbuffer(uint target, WebGLRenderbuffer? renderbuffer)
    {
        const string Operation = "bindRenderbuffer";
        if (!Begin() || !CanBind(renderbuffer, Operation) || !IsRenderbufferTarget(target, Operation))
            return;

        _state.Renderbuffer = renderbuffer;
        if (renderbuffer is not null)
            renderbuffer.WasBound = true;
        _gl.BindRenderbuffer(target, renderbuffer?.Name ?? 0);
    }

    /// <summary><c>checkFramebufferStatus</c></summary>
    public uint CheckFramebufferStatus(uint target)
    {
        if (!Begin())
            return GL_FRAMEBUFFER_UNSUPPORTED;
        return IsFramebufferTarget(target, "checkFramebufferStatus") ? GetStatus() : 0;
    }

    /// <summary><c>framebufferRenderbuffer</c>. Null takes away what is there.</summary>
    public void FramebufferRenderbuffer(uint target, uint attachment, uint renderbufferTarget, WebGLRenderbuffer? renderbuffer)
    {
        const string Operation = "framebufferRenderbuffer";
        if (!Begin() || !IsFramebufferTarget(target, Operation) || !IsAttachment(attachment, Operation) ||
            !IsRenderbufferTarget(renderbufferTarget, Operation) || !CanBind(renderbuffer, Operation) || !HasFramebuffer(Operation, out WebGLFramebuffer? framebuffer))
        {
            return;
        }

        if (renderbuffer is { WasBound: false })
            Fail(GL_INVALID_OPERATION, Operation, "The renderbuffer was never bound.");
        else
            Attach(framebuffer, attachment, new Attachment(renderbuffer));
    }

    /// <summary>
    /// <c>framebufferTexture2D</c>. Null takes away what is there, and what comes after it does not matter then.
    /// </summary>
    public void FramebufferTexture2D(uint target, uint attachment, uint textureTarget, WebGLTexture? texture, int level)
    {
        const string Operation = "framebufferTexture2D";
        if (!Begin() || !IsFramebufferTarget(target, Operation) || !IsAttachment(attachment, Operation) || !CanBind(texture, Operation) ||
            !HasFramebuffer(Operation, out WebGLFramebuffer? framebuffer))
        {
            return;
        }

        int side = SideOf(textureTarget);
        if (texture is null)
            Attach(framebuffer, attachment, default);
        else if (level != 0)
            Fail(GL_INVALID_VALUE, Operation, "The level is not 0.");
        else if (side < 0)
            Fail(GL_INVALID_ENUM, Operation, "The target of the texture is neither TEXTURE_2D nor a side of a cube map.");
        else if (texture.Target != (textureTarget == GL_TEXTURE_2D ? GL_TEXTURE_2D : GL_TEXTURE_CUBE_MAP))
            Fail(GL_INVALID_OPERATION, Operation, "The texture was never bound, or to another target.");
        else
            Attach(framebuffer, attachment, new Attachment(texture, side));
    }

    /// <summary><c>getFramebufferAttachmentParameter</c></summary>
    public WebGLValue GetFramebufferAttachmentParameter(uint target, uint attachment, uint name)
    {
        const string Operation = "getFramebufferAttachmentParameter";
        if (!Begin() || !IsFramebufferTarget(target, Operation) || !IsAttachment(attachment, Operation) || !HasFramebuffer(Operation, out WebGLFramebuffer? framebuffer))
            return WebGLValue.Null;

        Attachment found = framebuffer.Get(attachment);
        switch (name)
        {
            case GL_FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE:
                return WebGLValue.From(found.Object switch { null => GL_NONE, WebGLTexture => GL_TEXTURE, _ => GL_RENDERBUFFER });
            case GL_FRAMEBUFFER_ATTACHMENT_OBJECT_NAME when !found.IsEmpty:
                return WebGLValue.From(found.Object);
            case GL_FRAMEBUFFER_ATTACHMENT_TEXTURE_LEVEL when found.Object is WebGLTexture:
                return WebGLValue.From(0);
            case GL_FRAMEBUFFER_ATTACHMENT_TEXTURE_CUBE_MAP_FACE when found.Object is WebGLTexture texture:
                return WebGLValue.From(texture.Target == GL_TEXTURE_CUBE_MAP ? GL_TEXTURE_CUBE_MAP_POSITIVE_X + (uint)found.Side : 0);
            default:
                Fail(GL_INVALID_ENUM, Operation, "What is attached there has no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>renderbufferStorage</c>. The pixels are zero, and depths are 1.</summary>
    public void RenderbufferStorage(uint target, uint internalFormat, int width, int height)
    {
        const string Operation = "renderbufferStorage";
        if (!Begin() || !HasRenderbuffer(target, Operation, out WebGLRenderbuffer? renderbuffer) || !IsBox(width, height, Operation))
            return;

        // Drivers do not like a stencil buffer alone, so it comes with depths that are not attached.
        (PixelBits bits, uint storage) = internalFormat switch
        {
            GL_RGBA4 => (new PixelBits(4, 4, 4, 4), GL_RGBA4),
            GL_RGB565 => (new PixelBits(5, 6, 5, 0), GL_RGB565),
            GL_RGB5_A1 => (new PixelBits(5, 5, 5, 1), GL_RGB5_A1),
            GL_DEPTH_COMPONENT16 => (new PixelBits(0, 0, 0, 0, 16), GL_DEPTH_COMPONENT16),
            GL_STENCIL_INDEX8 => (new PixelBits(0, 0, 0, 0, 0, 8), GL_DEPTH24_STENCIL8),
            GL_DEPTH_STENCIL => (new PixelBits(0, 0, 0, 0, 24, 8), GL_DEPTH24_STENCIL8),
            _ => (default(PixelBits), 0u),
        };
        if (storage == 0)
        {
            Fail(GL_INVALID_ENUM, Operation, "Renderbuffers cannot have this format.");
            return;
        }

        if (Math.Max(width, height) > _device.Limits.RenderbufferSide)
        {
            Fail(GL_INVALID_VALUE, Operation, "The width or the height is greater than MAX_RENDERBUFFER_SIZE.");
            return;
        }

        int bytesPerPixel = storage == GL_DEPTH24_STENCIL8 ? 4 : 2;
        if (!TryCharge(renderbuffer, (long)width * height * bytesPerPixel, Operation))
            return;

        KeepDriverErrors();
        _gl.RenderbufferStorage(target, storage, width, height);
        if (!HasMemory(Operation))
        {
            renderbuffer.SetStorage(internalFormat, bits, 0, 0);
            Refund(renderbuffer);
            return;
        }

        renderbuffer.SetStorage(internalFormat, bits, width, height);
        if (width > 0 && height > 0)
            ClearNew(renderbuffer);
    }

    /// <summary><c>getRenderbufferParameter</c></summary>
    public WebGLValue GetRenderbufferParameter(uint target, uint name)
    {
        const string Operation = "getRenderbufferParameter";
        if (!Begin() || !HasRenderbuffer(target, Operation, out WebGLRenderbuffer? renderbuffer))
            return WebGLValue.Null;

        switch (name)
        {
            case GL_RENDERBUFFER_WIDTH:
                return WebGLValue.From(renderbuffer.Width);
            case GL_RENDERBUFFER_HEIGHT:
                return WebGLValue.From(renderbuffer.Height);
            case GL_RENDERBUFFER_INTERNAL_FORMAT:
                return WebGLValue.From(renderbuffer.Format);
            case GL_RENDERBUFFER_RED_SIZE:
                return WebGLValue.From(renderbuffer.Bits.Red);
            case GL_RENDERBUFFER_GREEN_SIZE:
                return WebGLValue.From(renderbuffer.Bits.Green);
            case GL_RENDERBUFFER_BLUE_SIZE:
                return WebGLValue.From(renderbuffer.Bits.Blue);
            case GL_RENDERBUFFER_ALPHA_SIZE:
                return WebGLValue.From(renderbuffer.Bits.Alpha);
            case GL_RENDERBUFFER_DEPTH_SIZE:
                return WebGLValue.From(renderbuffer.Bits.Depth);
            case GL_RENDERBUFFER_STENCIL_SIZE:
                return WebGLValue.From(renderbuffer.Bits.Stencil);
            default:
                Fail(GL_INVALID_ENUM, Operation, "Renderbuffers have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary>Called when an image of a texture or a renderbuffer has changed, or an attachment.</summary>
    internal void ImagesChanged() => _imageVersion++;

    /// <summary>Whether all goes where the page has said.</summary>
    private uint GetStatus() => _state.Framebuffer is { } framebuffer
        ? framebuffer.GetStatus(_imageVersion, _askDriver ??= () => _gl.CheckFramebufferStatus(GL_FRAMEBUFFER))
        : GL_FRAMEBUFFER_COMPLETE;

    /// <summary>
    /// Whether an operation can draw into the framebuffer that is bound, or read from it. If that is the drawing
    /// buffer, it is brought into order.
    /// </summary>
    private bool HasCompleteFramebuffer(string operation)
    {
        if (_state.Framebuffer is null)
        {
            ClearIfPresented();
            return true;
        }

        if (GetStatus() == GL_FRAMEBUFFER_COMPLETE)
            return true;

        Fail(GL_INVALID_FRAMEBUFFER_OPERATION, operation, "The framebuffer is not complete.");
        return false;
    }

    /// <summary>
    /// Whether at most one of the three places for depth and stencil has something. This is the first thing that
    /// Chromium finds out about a framebuffer.
    /// </summary>
    private bool HasNoConflict(string operation)
    {
        if (_state.Framebuffer is not { HasConflict: true })
            return true;

        Fail(GL_INVALID_FRAMEBUFFER_OPERATION, operation, "The framebuffer has more than one attachment for depth and stencil (6.8).");
        return false;
    }

    private void BindCurrentFramebuffer() => _gl.BindFramebuffer(GL_FRAMEBUFFER, _state.Framebuffer?.Name ?? _drawingBuffer.Framebuffer);

    private void Attach(WebGLFramebuffer framebuffer, uint place, Attachment attachment)
    {
        if (attachment.Object is { } added)
            added.Holders++;
        LetGoOf(framebuffer.Get(place).Object);
        framebuffer.Attach(place, attachment);
        if (place is not (GL_DEPTH_ATTACHMENT or GL_STENCIL_ATTACHMENT or GL_DEPTH_STENCIL_ATTACHMENT))
        {
            AttachInDriver(place, attachment);
            return;
        }

        // The driver has two places for depth and stencil, and WebGL has three. While something is wrong
        // with them, nobody draws, and the driver keeps what it has.
        if (framebuffer.HasConflict)
            return;

        (Attachment depth, Attachment stencil) = framebuffer.InDriver;
        framebuffer.InDriver = framebuffer.DepthStencil.IsEmpty ? (framebuffer.Depth, framebuffer.Stencil) : (framebuffer.DepthStencil, framebuffer.DepthStencil);
        if (framebuffer.InDriver.Depth != depth)
            AttachInDriver(GL_DEPTH_ATTACHMENT, framebuffer.InDriver.Depth);
        if (framebuffer.InDriver.Stencil != stencil)
            AttachInDriver(GL_STENCIL_ATTACHMENT, framebuffer.InDriver.Stencil);
    }

    private void AttachInDriver(uint place, Attachment attachment)
    {
        // An object that was deleted while another framebuffer was bound is still attached. The driver no
        // longer knows it by name, so there is nothing to be done.
        if (attachment.Object is { IsDeleted: true })
            return;
        if (attachment.Object is WebGLTexture texture)
            _gl.FramebufferTexture2D(GL_FRAMEBUFFER, place, texture.Target == GL_TEXTURE_2D ? GL_TEXTURE_2D : GL_TEXTURE_CUBE_MAP_POSITIVE_X + (uint)attachment.Side, texture.Name, 0);
        else
            _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, attachment.Object?.Name ?? 0);
    }

    /// <summary>Takes an object that is about to be deleted out of the framebuffer that is bound.</summary>
    private void Detach(WebGLObject value)
    {
        if (_state.Framebuffer is not { } framebuffer || !framebuffer.Uses(value))
            return;

        for (uint i = 0; i < framebuffer.Colors.Length; i++)
            DetachFrom(GL_COLOR_ATTACHMENT0 + i);
        DetachFrom(GL_DEPTH_ATTACHMENT);
        DetachFrom(GL_STENCIL_ATTACHMENT);
        DetachFrom(GL_DEPTH_STENCIL_ATTACHMENT);

        void DetachFrom(uint place)
        {
            if (framebuffer.Get(place).Object == value)
                Attach(framebuffer, place, default);
        }
    }

    /// <summary>
    /// New memory holds whatever another program left in it, which is none of the page's business. A
    /// framebuffer of the layer's own clears it.
    /// </summary>
    private void ClearNew(WebGLRenderbuffer renderbuffer)
    {
        PixelBits bits = renderbuffer.Bits;
        uint place = bits.IsColor ? GL_COLOR_ATTACHMENT0 : bits.Stencil == 0 ? GL_DEPTH_ATTACHMENT : GL_DEPTH_STENCIL_ATTACHMENT;
        if (_ownFramebuffer == 0)
        {
            Span<uint> name = [0];
            _gl.GenFramebuffers(name);
            _ownFramebuffer = name[0];
        }

        _gl.BindFramebuffer(GL_FRAMEBUFFER, _ownFramebuffer);
        _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, renderbuffer.Name);
        ClearAll(bits.IsColor, !bits.IsColor, !bits.IsColor && bits.Stencil > 0);
        _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, 0);
        BindCurrentFramebuffer();
    }

    /// <summary>
    /// Clears the framebuffer that is bound in the driver, whatever the page has set. Colours become 0 and
    /// depths 1.
    /// </summary>
    private void ClearAll(bool color, bool depth, bool stencil)
    {
        // These commands have values of their own, but they still keep to the scissor box and the masks.
        if (_state.Has(Capability.ScissorTest))
            _gl.Disable(GL_SCISSOR_TEST);
        if (color)
        {
            _gl.ColorMask(true, true, true, true);
            _gl.ClearBufferfv(GL_COLOR, 0, [0, 0, 0, 0]);
            _gl.ColorMask(_state.ColorMask[0], _state.ColorMask[1], _state.ColorMask[2], _state.ColorMask[3]);
        }

        if (depth)
        {
            _gl.DepthMask(true);
            _gl.ClearBufferfv(GL_DEPTH, 0, [1]);
            _gl.DepthMask(_state.DepthMask);
        }

        if (stencil)
        {
            _gl.StencilMask(uint.MaxValue);
            _gl.ClearBufferiv(GL_STENCIL, 0, [0]);
            _gl.StencilMaskSeparate(GL_FRONT, _state.Front.WriteMask);
            _gl.StencilMaskSeparate(GL_BACK, _state.Back.WriteMask);
        }

        if (_state.Has(Capability.ScissorTest))
            _gl.Enable(GL_SCISSOR_TEST);
    }

    /// <summary>The bits of the framebuffer that is bound, and its samples.</summary>
    private int GetFramebufferSize(uint name)
    {
        PixelBits bits = _drawingBuffer.Bits;
        int samples = _drawingBuffer.Samples;
        if (_state.Framebuffer is { } framebuffer)
        {
            PixelBits color = framebuffer.Colors[0].Bits;
            PixelBits both = framebuffer.DepthStencil.Bits;
            bits = color with
            {
                Depth = framebuffer.DepthStencil.IsEmpty ? framebuffer.Depth.Bits.Depth : both.Depth,
                Stencil = framebuffer.DepthStencil.IsEmpty ? framebuffer.Stencil.Bits.Stencil : both.Stencil,
            };
            samples = 0;
        }

        return name switch
        {
            GL_RED_BITS => bits.Red,
            GL_GREEN_BITS => bits.Green,
            GL_BLUE_BITS => bits.Blue,
            GL_ALPHA_BITS => bits.Alpha,
            GL_DEPTH_BITS => bits.Depth,
            GL_STENCIL_BITS => bits.Stencil,
            GL_SAMPLES => samples,
            _ => samples > 0 ? 1 : 0,
        };
    }

    private bool IsFramebufferTarget(uint target, string operation)
    {
        if (target == GL_FRAMEBUFFER)
            return true;

        Fail(GL_INVALID_ENUM, operation, "The target is not FRAMEBUFFER.");
        return false;
    }

    private bool IsRenderbufferTarget(uint target, string operation)
    {
        if (target == GL_RENDERBUFFER)
            return true;

        Fail(GL_INVALID_ENUM, operation, "The target is not RENDERBUFFER.");
        return false;
    }

    private bool IsAttachment(uint attachment, string operation)
    {
        uint colors = Has(WebGLExtensions.DrawBuffers) ? (uint)_device.Limits.Shaders.DrawBuffers : 1;
        if (attachment is GL_DEPTH_ATTACHMENT or GL_STENCIL_ATTACHMENT or GL_DEPTH_STENCIL_ATTACHMENT ||
            (attachment >= GL_COLOR_ATTACHMENT0 && attachment - GL_COLOR_ATTACHMENT0 < colors))
        {
            return true;
        }

        Fail(GL_INVALID_ENUM, operation, "Framebuffers have no such place.");
        return false;
    }

    private bool HasFramebuffer(string operation, [NotNullWhen(true)] out WebGLFramebuffer? framebuffer)
    {
        framebuffer = _state.Framebuffer;
        if (framebuffer is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "No framebuffer is bound, and the drawing buffer cannot be changed like that.");
        return false;
    }

    private bool HasRenderbuffer(uint target, string operation, [NotNullWhen(true)] out WebGLRenderbuffer? renderbuffer)
    {
        renderbuffer = _state.Renderbuffer;
        if (!IsRenderbufferTarget(target, operation))
            return false;
        if (renderbuffer is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "No renderbuffer is bound.");
        return false;
    }
}
