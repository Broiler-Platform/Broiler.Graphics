using System;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Framebuffers and renderbuffers.
public partial class WebGLContext
{
    /// <summary>
    /// Counts the changes of images and attachments. Whoever has worked something out from them can see whether
    /// it still holds.
    /// </summary>
    private int _imageVersion;

    private Predicate<ImageFormat>? _isColor;

    /// <summary>
    /// <c>bindFramebuffer</c>. Null means the drawing buffer. In WebGL 2, a page can draw into one and read from another.
    /// </summary>
    public void BindFramebuffer(uint target, WebGLFramebuffer? framebuffer)
    {
        const string Operation = "bindFramebuffer";
        if (!Begin() || !CanBind(framebuffer, Operation) || !IsFramebufferTarget(target, Operation))
            return;

        if (target != GL_READ_FRAMEBUFFER)
            _state.Framebuffer = framebuffer;
        if (target != GL_DRAW_FRAMEBUFFER)
            _state.ReadFramebuffer = framebuffer;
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
        return IsFramebufferTarget(target, "checkFramebufferStatus") ? GetStatus(FramebufferAt(target)) : 0;
    }

    /// <summary><c>framebufferRenderbuffer</c>. Null takes away what is there.</summary>
    public void FramebufferRenderbuffer(uint target, uint attachment, uint renderbufferTarget, WebGLRenderbuffer? renderbuffer)
    {
        const string Operation = "framebufferRenderbuffer";
        if (!Begin() || !IsFramebufferTarget(target, Operation) || !IsAttachment(attachment, Operation) ||
            !IsRenderbufferTarget(renderbufferTarget, Operation) || !CanBind(renderbuffer, Operation) || !HasFramebuffer(target, Operation, out WebGLFramebuffer? framebuffer))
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
    /// <param name="level">In WebGL 1, this can only be 0.</param>
    public void FramebufferTexture2D(uint target, uint attachment, uint textureTarget, WebGLTexture? texture, int level)
    {
        const string Operation = "framebufferTexture2D";
        if (!Begin() || !IsFramebufferTarget(target, Operation) || !IsAttachment(attachment, Operation) || !CanBind(texture, Operation) ||
            !HasFramebuffer(target, Operation, out WebGLFramebuffer? framebuffer))
        {
            return;
        }

        int side = SideOf(textureTarget);
        if (texture is null)
            Attach(framebuffer, attachment, default);
        else if (!IsWebGL2 && level != 0)
            Fail(GL_INVALID_VALUE, Operation, "The level is not 0.");
        else if (IsWebGL2 && texture.Target == 0)
            Fail(GL_INVALID_OPERATION, Operation, "The texture was never bound.");
        else if (level < 0)
            Fail(GL_INVALID_VALUE, Operation, "The level is negative.");
        else if (IsWebGL2 && (textureTarget == 0 || IsVolume(textureTarget)))
            Fail(GL_INVALID_OPERATION, Operation, "The target of the texture is neither TEXTURE_2D nor a side of a cube map.");
        else if (side < 0)
            Fail(GL_INVALID_ENUM, Operation, "The target of the texture is neither TEXTURE_2D nor a side of a cube map.");
        else if (!IsLevel(textureTarget, level, Operation))
            return;
        else if (texture.Target != (textureTarget == GL_TEXTURE_2D ? GL_TEXTURE_2D : GL_TEXTURE_CUBE_MAP))
            Fail(GL_INVALID_OPERATION, Operation, "The texture was never bound, or to another target.");
        else
            Attach(framebuffer, attachment, new Attachment(texture, side, level));
    }

    /// <summary><c>getFramebufferAttachmentParameter</c></summary>
    public WebGLValue GetFramebufferAttachmentParameter(uint target, uint attachment, uint name)
    {
        const string Operation = "getFramebufferAttachmentParameter";
        if (!Begin() || !IsFramebufferTarget(target, Operation))
            return WebGLValue.Null;
        if (IsWebGL2 && FramebufferAt(target) is null)
            return GetDrawingBufferParameter(attachment, name, Operation);
        if (!IsAttachment(attachment, Operation) || !HasFramebuffer(target, Operation, out WebGLFramebuffer? framebuffer))
            return WebGLValue.Null;
        if (IsWebGL2 && attachment == GL_DEPTH_STENCIL_ATTACHMENT && framebuffer.Depth.Object != framebuffer.Stencil.Object)
        {
            Fail(GL_INVALID_OPERATION, Operation, "Depth and stencil are not the same image.");
            return WebGLValue.Null;
        }

        Attachment found = framebuffer.Get(attachment);
        switch (name)
        {
            case GL_FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE:
                return WebGLValue.From(found.Object switch { null => GL_NONE, WebGLTexture => GL_TEXTURE, _ => GL_RENDERBUFFER });
            case GL_FRAMEBUFFER_ATTACHMENT_OBJECT_NAME when IsWebGL2 || !found.IsEmpty:
                return WebGLValue.From(found.Object);
            case GL_FRAMEBUFFER_ATTACHMENT_TEXTURE_LEVEL when found.Object is WebGLTexture:
                return WebGLValue.From(found.Level);
            case GL_FRAMEBUFFER_ATTACHMENT_TEXTURE_CUBE_MAP_FACE when found.Object is WebGLTexture texture:
                return WebGLValue.From(texture.Target == GL_TEXTURE_CUBE_MAP ? GL_TEXTURE_CUBE_MAP_POSITIVE_X + (uint)found.Side : 0);
            case GL_FRAMEBUFFER_ATTACHMENT_TEXTURE_LAYER when IsWebGL2 && found.Object is WebGLTexture:
                return WebGLValue.From(found.Layer);
            case var _ when IsWebGL2 && found.IsEmpty:
                Fail(GL_INVALID_OPERATION, Operation, "Nothing is attached there.");
                return WebGLValue.Null;
            case GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE when (IsWebGL2 || Has(AnyFloatColors)) && attachment == GL_DEPTH_STENCIL_ATTACHMENT:
                Fail(GL_INVALID_OPERATION, Operation, "Depth and stencil have different types.");
                return WebGLValue.Null;
            case var _ when (IsWebGL2 || (name == GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE && Has(AnyFloatColors) && !found.IsEmpty)) && TryGetFormatParameter(found.Format, attachment, name, out uint value):
                return WebGLValue.From(value);
            default:
                Fail(GL_INVALID_ENUM, Operation, "What is attached there has no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary>The same for the drawing buffer, whose places have other names. Only WebGL 2 answers questions about it.</summary>
    private WebGLValue GetDrawingBufferParameter(uint attachment, uint name, string operation)
    {
        if (attachment is not (GL_BACK or GL_DEPTH or GL_STENCIL))
        {
            Fail(GL_INVALID_ENUM, operation, "The drawing buffer has only BACK, DEPTH and STENCIL.");
            return WebGLValue.Null;
        }

        bool isThere = attachment == GL_BACK || (attachment == GL_DEPTH ? Attributes.Depth : Attributes.Stencil);
        if (name == GL_FRAMEBUFFER_ATTACHMENT_OBJECT_TYPE)
            return WebGLValue.From(isThere ? GL_FRAMEBUFFER_DEFAULT : GL_NONE);
        if (!isThere)
        {
            Fail(GL_INVALID_OPERATION, operation, "The drawing buffer does not have that.");
            return WebGLValue.Null;
        }

        PixelBits bits = _drawingBuffer.Bits;
        bits = attachment switch
        {
            GL_BACK => bits with { Depth = 0, Stencil = 0 },
            GL_DEPTH => new PixelBits(0, 0, 0, 0, bits.Depth),
            _ => new PixelBits(0, 0, 0, 0, 0, bits.Stencil),
        };
        if (TryGetFormatParameter(_drawingBuffer.Format with { Bits = bits }, attachment, name, out uint value))
            return WebGLValue.From(value);

        Fail(GL_INVALID_ENUM, operation, "The drawing buffer has no such parameter.");
        return WebGLValue.Null;
    }

    private static bool TryGetFormatParameter(ImageFormat? format, uint attachment, uint name, out uint value)
    {
        PixelBits bits = format?.Bits ?? default;

        // A stencil buffer holds whole numbers. In an image that has depths as well, the place says which of them is meant.
        // For the drawing buffer, browsers give the same answer about all its parts.
        bool isStencil = bits.Stencil > 0 && (attachment == GL_STENCIL_ATTACHMENT || (bits.Depth == 0 && attachment != GL_STENCIL));
        uint type = isStencil ? GL_UNSIGNED_INT : format?.ComponentType ?? GL_NONE;
        int? found = name switch
        {
            GL_FRAMEBUFFER_ATTACHMENT_RED_SIZE => bits.Red,
            GL_FRAMEBUFFER_ATTACHMENT_GREEN_SIZE => bits.Green,
            GL_FRAMEBUFFER_ATTACHMENT_BLUE_SIZE => bits.Blue,
            GL_FRAMEBUFFER_ATTACHMENT_ALPHA_SIZE => bits.Alpha,
            GL_FRAMEBUFFER_ATTACHMENT_DEPTH_SIZE => bits.Depth,
            GL_FRAMEBUFFER_ATTACHMENT_STENCIL_SIZE => bits.Stencil,
            GL_FRAMEBUFFER_ATTACHMENT_COMPONENT_TYPE => (int)type,
            GL_FRAMEBUFFER_ATTACHMENT_COLOR_ENCODING => (int)(format is { IsSrgb: true } ? GL_SRGB : GL_LINEAR),
            _ => null,
        };
        value = (uint)(found ?? 0);
        return found is not null;
    }

    /// <summary><c>renderbufferStorage</c>. The pixels are zero, and depths are 1.</summary>
    public void RenderbufferStorage(uint target, uint internalFormat, int width, int height) =>
        StoreRenderbuffer("renderbufferStorage", target, samples: 0, internalFormat, width, height);

    private protected void StoreRenderbuffer(string operation, uint target, int samples, uint internalFormat, int width, int height)
    {
        if (!Begin() || !HasRenderbuffer(target, operation, out WebGLRenderbuffer? renderbuffer) || !IsBox(width, height, operation))
            return;
        if (samples < 0)
        {
            Fail(GL_INVALID_VALUE, operation, "The number of samples is negative.");
            return;
        }

        // In WebGL 1, one of the formats with floating-point numbers exists, and no framebuffer can use it.
        if (ImageFormat.FindForRenderbuffer(IsWebGL2, internalFormat, _extensions) is not { } format || (IsWebGL2 && !CanBeDrawnInto(format)))
        {
            Fail(GL_INVALID_ENUM, operation, "Renderbuffers cannot have this format.");
            return;
        }

        if (samples > 0 && (format.Kind != NumberKind.Float || format.Name == GL_DEPTH_STENCIL))
        {
            Fail(GL_INVALID_OPERATION, operation, "The format cannot have several samples.");
            return;
        }

        if (Math.Max(width, height) > _limits.RenderbufferSide)
        {
            Fail(GL_INVALID_VALUE, operation, "The width or the height is greater than MAX_RENDERBUFFER_SIZE.");
            return;
        }

        if (samples > 0 && !TryGetSamples(format, ref samples, operation))
            return;
        if (!TryCharge(renderbuffer, format.SizeOf(width, height) * Math.Max(samples, 1), operation))
            return;

        KeepDriverErrors();
        if (samples > 0)
            _gl.RenderbufferStorageMultisample(target, samples, format.Storage, width, height);
        else
            _gl.RenderbufferStorage(target, format.Storage, width, height);
        if (!HasMemory(operation))
        {
            renderbuffer.SetStorage(format, 0, 0, 0);
            Refund(renderbuffer);
            return;
        }

        renderbuffer.SetStorage(format, width, height, samples);
        if (width > 0 && height > 0)
            ClearNew(renderbuffer);
    }

    /// <summary>Finds the smallest number of samples that the driver has and that is not less than what the page wants.</summary>
    private bool TryGetSamples(ImageFormat format, ref int samples, string operation)
    {
        int found = 0;
        foreach (int count in _device.SamplesOf(format))
            found = count >= samples ? count : found;

        if (found == 0)
        {
            Fail(GL_INVALID_OPERATION, operation, "The format cannot have that many samples.");
            return false;
        }

        samples = found;
        return true;
    }

    /// <summary><c>getRenderbufferParameter</c></summary>
    public WebGLValue GetRenderbufferParameter(uint target, uint name)
    {
        const string Operation = "getRenderbufferParameter";
        if (!Begin() || !HasRenderbuffer(target, Operation, out WebGLRenderbuffer? renderbuffer))
            return WebGLValue.Null;

        PixelBits bits = renderbuffer.Format?.Bits ?? default;
        switch (name)
        {
            case GL_RENDERBUFFER_WIDTH:
                return WebGLValue.From(renderbuffer.Width);
            case GL_RENDERBUFFER_HEIGHT:
                return WebGLValue.From(renderbuffer.Height);
            case GL_RENDERBUFFER_INTERNAL_FORMAT:
                return WebGLValue.From(renderbuffer.Format?.Name ?? GL_RGBA4);
            case GL_RENDERBUFFER_RED_SIZE:
                return WebGLValue.From(bits.Red);
            case GL_RENDERBUFFER_GREEN_SIZE:
                return WebGLValue.From(bits.Green);
            case GL_RENDERBUFFER_BLUE_SIZE:
                return WebGLValue.From(bits.Blue);
            case GL_RENDERBUFFER_ALPHA_SIZE:
                return WebGLValue.From(bits.Alpha);
            case GL_RENDERBUFFER_DEPTH_SIZE:
                return WebGLValue.From(bits.Depth);
            case GL_RENDERBUFFER_STENCIL_SIZE:
                return WebGLValue.From(bits.Stencil);
            case GL_RENDERBUFFER_SAMPLES when IsWebGL2:
                return WebGLValue.From(renderbuffer.Samples);
            default:
                Fail(GL_INVALID_ENUM, Operation, "Renderbuffers have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary>Called when an image of a texture or a renderbuffer has changed, or an attachment.</summary>
    internal void ImagesChanged() => _imageVersion++;

    /// <summary>Whether everything goes where the page has said. The framebuffer is one of the two that are bound.</summary>
    private uint GetStatus(WebGLFramebuffer? framebuffer) => framebuffer is null
        ? GL_FRAMEBUFFER_COMPLETE
        : framebuffer.GetStatus(_imageVersion, _gl, framebuffer == _state.Framebuffer ? GL_DRAW_FRAMEBUFFER : GL_READ_FRAMEBUFFER, _isColor ??= format => !format.IsDepth && CanBeDrawnInto(format));

    /// <summary>Whether the page can draw into images of this kind.</summary>
    internal bool CanBeDrawnInto(ImageFormat format) => format.CanDraw(_extensions);

    private protected WebGLFramebuffer? FramebufferAt(uint target) => target == GL_READ_FRAMEBUFFER ? _state.ReadFramebuffer : _state.Framebuffer;

    /// <summary>Whether an operation can draw into the framebuffer that is bound.</summary>
    private protected bool HasCompleteFramebuffer(string operation) => HasCompleteFramebuffer(_state.Framebuffer, operation);

    /// <summary>
    /// The same for the framebuffer that is read from. If that is the drawing buffer and its picture was shown, there is nothing
    /// in it any more.
    /// </summary>
    private protected bool HasCompleteReadFramebuffer(string operation)
    {
        if (_state.ReadFramebuffer is null)
            EmptyForReading();
        return HasCompleteFramebuffer(_state.ReadFramebuffer, operation);
    }

    private bool HasCompleteFramebuffer(WebGLFramebuffer? framebuffer, string operation)
    {
        if (GetStatus(framebuffer) == GL_FRAMEBUFFER_COMPLETE)
            return true;

        Fail(GL_INVALID_FRAMEBUFFER_OPERATION, operation, "The framebuffer is not complete.");
        return false;
    }

    /// <summary>
    /// Whether at most one of the three places for depth and stencil has something. This is the first thing that
    /// Chromium finds out about a framebuffer. In WebGL 2, there are only two places.
    /// </summary>
    private bool HasNoConflict(string operation)
    {
        if (_state.Framebuffer is not { HasConflict: true })
            return true;

        Fail(GL_INVALID_FRAMEBUFFER_OPERATION, operation, "The framebuffer has more than one attachment for depth and stencil (6.8).");
        return false;
    }

    private protected void BindCurrentFramebuffer()
    {
        uint drawn = _state.Framebuffer?.Name ?? _drawingBuffer.Framebuffer;
        uint read = _state.ReadFramebuffer?.Name ?? _drawingBuffer.Framebuffer;

        // Mesa can move a texture to other memory. It looks where that is when a framebuffer with the texture is bound for
        // drawing, and not when it is bound for reading only. Then it would read what was there before.
        _gl.BindFramebuffer(GL_FRAMEBUFFER, read);
        if (drawn != read)
            _gl.BindFramebuffer(GL_DRAW_FRAMEBUFFER, drawn);
    }

    /// <summary>
    /// To be called before the framebuffer is read. Since it was bound, a draw can have moved a texture that is attached to it.
    /// </summary>
    private protected void FollowReadFramebuffer()
    {
        if (_state.ReadFramebuffer is { } framebuffer && framebuffer != _state.Framebuffer)
            BindCurrentFramebuffer();
    }

    private protected void Attach(WebGLFramebuffer framebuffer, uint place, Attachment attachment)
    {
        if (IsWebGL2 && place == GL_DEPTH_STENCIL_ATTACHMENT)
        {
            Attach(framebuffer, GL_DEPTH_ATTACHMENT, attachment);
            Attach(framebuffer, GL_STENCIL_ATTACHMENT, attachment);
            return;
        }

        Exchange(framebuffer.Get(place).Object, attachment.Object);
        framebuffer.Attach(place, attachment);
        uint target = framebuffer == _state.Framebuffer ? GL_DRAW_FRAMEBUFFER : GL_READ_FRAMEBUFFER;
        if (place is not (GL_DEPTH_ATTACHMENT or GL_STENCIL_ATTACHMENT or GL_DEPTH_STENCIL_ATTACHMENT))
        {
            AttachInDriver(target, place, attachment);
            return;
        }

        // The driver has two places for depth and stencil, and WebGL 1 has three. While something is wrong
        // with them, nobody draws, and the driver keeps what it has.
        if (framebuffer.HasConflict)
            return;

        (Attachment depth, Attachment stencil) = framebuffer.InDriver;
        framebuffer.InDriver = framebuffer.DepthStencil.IsEmpty ? (framebuffer.Depth, framebuffer.Stencil) : (framebuffer.DepthStencil, framebuffer.DepthStencil);
        Exchange(depth.Object, framebuffer.InDriver.Depth.Object);
        Exchange(stencil.Object, framebuffer.InDriver.Stencil.Object);
        if (framebuffer.InDriver.Depth != depth)
            AttachInDriver(target, GL_DEPTH_ATTACHMENT, framebuffer.InDriver.Depth);
        if (framebuffer.InDriver.Stencil != stencil)
            AttachInDriver(target, GL_STENCIL_ATTACHMENT, framebuffer.InDriver.Stencil);
    }

    private void AttachInDriver(uint target, uint place, Attachment attachment)
    {
        // An object that was deleted while another framebuffer was bound is still attached. The driver no
        // longer knows it by name, so there is nothing to be done.
        if (attachment.Object is { IsDeleted: true })
            return;

        // A level that a texture can never have makes the framebuffer incomplete. Some drivers do not even take it.
        if (attachment.Object is WebGLTexture { FixedLevels: > 0 } whole && attachment.Level >= whole.FixedLevels)
            attachment = default;
        if (attachment.Object is not WebGLTexture texture)
            _gl.FramebufferRenderbuffer(target, place, GL_RENDERBUFFER, attachment.Object?.Name ?? 0);
        else if (IsVolume(texture.Target))
            _gl.FramebufferTextureLayer(target, place, texture.Name, attachment.Level, attachment.Layer);
        else
            _gl.FramebufferTexture2D(target, place, texture.Target == GL_TEXTURE_2D ? GL_TEXTURE_2D : GL_TEXTURE_CUBE_MAP_POSITIVE_X + (uint)attachment.Side, texture.Name, attachment.Level);
    }

    /// <summary>Takes an object that is about to be deleted out of the framebuffers that are bound.</summary>
    private void Detach(WebGLObject value)
    {
        DetachFrom(_state.Framebuffer);
        if (_state.ReadFramebuffer != _state.Framebuffer)
            DetachFrom(_state.ReadFramebuffer);

        void DetachFrom(WebGLFramebuffer? framebuffer)
        {
            if (framebuffer is null || !framebuffer.Uses(value))
                return;

            for (uint i = 0; i < framebuffer.Colors.Length; i++)
                Empty(framebuffer, GL_COLOR_ATTACHMENT0 + i);
            Empty(framebuffer, GL_DEPTH_ATTACHMENT);
            Empty(framebuffer, GL_STENCIL_ATTACHMENT);
            if (!IsWebGL2)
                Empty(framebuffer, GL_DEPTH_STENCIL_ATTACHMENT);
        }

        void Empty(WebGLFramebuffer framebuffer, uint place)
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
        // Where the driver has a depth buffer with a stencil buffer, both are cleared.
        ImageFormat format = renderbuffer.Format!;
        bool isColor = !format.IsDepth;
        uint place = isColor ? GL_COLOR_ATTACHMENT0 : format.Bits.Stencil == 0 ? GL_DEPTH_ATTACHMENT : GL_DEPTH_STENCIL_ATTACHMENT;
        if (_ownFramebuffer == 0)
        {
            Span<uint> name = [0];
            _gl.GenFramebuffers(name);
            _ownFramebuffer = name[0];
        }

        _gl.BindFramebuffer(GL_FRAMEBUFFER, _ownFramebuffer);
        _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, renderbuffer.Name);
        ClearAll(isColor, !isColor, format.Bits.Stencil > 0, format.Kind);
        _gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, 0);
        BindCurrentFramebuffer();
    }

    /// <summary>
    /// Clears the framebuffer that is bound in the driver, whatever the page has set. Colours become 0 and
    /// depths 1.
    /// </summary>
    /// <param name="kind">What the colours are.</param>
    private void ClearAll(bool color, bool depth, bool stencil, NumberKind kind = NumberKind.Float)
    {
        // These commands have values of their own, but they still keep to the scissor box and the masks.
        if (_state.Has(Capability.ScissorTest))
            _gl.Disable(GL_SCISSOR_TEST);
        if (_state.Has(Capability.RasterizerDiscard))
            _gl.Disable(GL_RASTERIZER_DISCARD);
        if (color)
        {
            _gl.ColorMask(true, true, true, true);
            switch (kind)
            {
                case NumberKind.Signed:
                    _gl.ClearBufferiv(GL_COLOR, 0, [0, 0, 0, 0]);
                    break;
                case NumberKind.Unsigned:
                    _gl.ClearBufferuiv(GL_COLOR, 0, [0, 0, 0, 0]);
                    break;
                default:
                    _gl.ClearBufferfv(GL_COLOR, 0, [0, 0, 0, 0]);
                    break;
            }

            RestoreColorMask();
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
        if (_state.Has(Capability.RasterizerDiscard))
            _gl.Enable(GL_RASTERIZER_DISCARD);
    }

    /// <summary>Lets those colours through again that the page wants.</summary>
    private void RestoreColorMask()
    {
        bool[] first = _state.Writing[0].Mask;
        _gl.ColorMask(first[0], first[1], first[2], first[3]);
        for (int i = 1; _state.HasOwnMasks && i < _state.Writing.Length; i++)
        {
            bool[] mask = _state.Writing[i].Mask;
            _device.Later.ColorMask((uint)i, mask[0], mask[1], mask[2], mask[3]);
        }
    }

    /// <summary>The bits of the framebuffer that is bound, and its samples.</summary>
    private WebGLValue GetFramebufferSize(uint name)
    {
        if (IsWebGL2 && name is GL_RED_BITS or GL_GREEN_BITS or GL_BLUE_BITS or GL_ALPHA_BITS && !HasOneFormat())
        {
            Fail(GL_INVALID_OPERATION, "getParameter", "The colours of the framebuffer have different formats.");
            return WebGLValue.From(0);
        }

        (PixelBits bits, int samples) = _state.Framebuffer is { } framebuffer ? (framebuffer.Bits, framebuffer.Samples) : (_drawingBuffer.Bits, _drawingBuffer.Samples);
        if (samples > 0 && GetStatus(_state.Framebuffer) != GL_FRAMEBUFFER_COMPLETE)
            samples = 0;
        return WebGLValue.From(name switch
        {
            GL_RED_BITS => bits.Red,
            GL_GREEN_BITS => bits.Green,
            GL_BLUE_BITS => bits.Blue,
            GL_ALPHA_BITS => bits.Alpha,
            GL_DEPTH_BITS => bits.Depth,
            GL_STENCIL_BITS => bits.Stencil,
            GL_SAMPLES => samples,
            _ => samples > 0 ? 1 : 0,
        });
    }

    /// <summary>Whether all colours that are drawn into have the same format.</summary>
    private bool HasOneFormat()
    {
        if (_state.Framebuffer is not { } framebuffer)
            return true;

        ImageFormat? first = null;
        for (int i = 0; i < framebuffer.Colors.Length; i++)
        {
            if (framebuffer.Target(i).Format is not { } format)
                continue;
            if (first is not null && format != first)
                return false;
            first = format;
        }

        return true;
    }

    private protected bool IsFramebufferTarget(uint target, string operation)
    {
        if (target == GL_FRAMEBUFFER || (IsWebGL2 && target is GL_DRAW_FRAMEBUFFER or GL_READ_FRAMEBUFFER))
            return true;

        Fail(GL_INVALID_ENUM, operation, "There is no such target for framebuffers.");
        return false;
    }

    private bool IsRenderbufferTarget(uint target, string operation)
    {
        if (target == GL_RENDERBUFFER)
            return true;

        Fail(GL_INVALID_ENUM, operation, "The target is not RENDERBUFFER.");
        return false;
    }

    private protected bool IsAttachment(uint attachment, string operation)
    {
        uint colors = Has(WebGLExtensions.DrawBuffers) ? (uint)_limits.Shaders.DrawBuffers : 1;
        if (attachment is GL_DEPTH_ATTACHMENT or GL_STENCIL_ATTACHMENT or GL_DEPTH_STENCIL_ATTACHMENT ||
            (attachment >= GL_COLOR_ATTACHMENT0 && attachment - GL_COLOR_ATTACHMENT0 < colors))
        {
            return true;
        }

        Fail(GL_INVALID_ENUM, operation, "Framebuffers have no such place.");
        return false;
    }

    private protected bool HasFramebuffer(uint target, string operation, [NotNullWhen(true)] out WebGLFramebuffer? framebuffer)
    {
        framebuffer = FramebufferAt(target);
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
