using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>An image to draw into. Unlike a texture, no shader can read from it.</summary>
public sealed class WebGLRenderbuffer : WebGLObject
{
    internal WebGLRenderbuffer(WebGLContext context, uint name) : base(context, name)
    {
    }

    /// <summary>What the page has asked for, or null before it has. The driver may have something larger.</summary>
    internal ImageFormat? Format { get; private set; }

    internal int Width { get; private set; }

    internal int Height { get; private set; }

    /// <summary>How many samples each pixel has, or 0 if edges are not smoothed.</summary>
    internal int Samples { get; private set; }

    internal void SetStorage(ImageFormat format, int width, int height, int samples)
    {
        Format = format;
        Width = width;
        Height = height;
        Samples = samples;
        Context.ImagesChanged();
    }
}

/// <summary>What is attached to one place of a framebuffer: a renderbuffer, or an image of a texture, or nothing.</summary>
/// <param name="Side">The side of a cube map.</param>
/// <param name="Layer">The layer of an array texture, or how deep the image lies in a texture with three dimensions.</param>
internal readonly record struct Attachment(WebGLObject? Object, int Side = 0, int Level = 0, int Layer = 0)
{
    public bool IsEmpty => Object is null;

    /// <summary>What kind of pixels there are. Without an image, this is null.</summary>
    public ImageFormat? Format => Object switch
    {
        WebGLRenderbuffer renderbuffer => renderbuffer.Format,
        WebGLTexture texture => texture.GetImage(Side, Level).Format,
        _ => null,
    };

    public (int Width, int Height) Size => Object switch
    {
        WebGLRenderbuffer renderbuffer => (renderbuffer.Width, renderbuffer.Height),
        WebGLTexture texture => (texture.GetImage(Side, Level).Width, texture.GetImage(Side, Level).Height),
        _ => default,
    };

    /// <summary>How many samples each pixel has, or 0. Textures have none.</summary>
    public int Samples => Object is WebGLRenderbuffer renderbuffer ? renderbuffer.Samples : 0;

    /// <summary>The bits of a pixel, if there are any that one can draw.</summary>
    public PixelBits Bits => HasPixels && Format is { } format && Object!.Context.CanBeDrawnInto(format) ? format.Bits : default;

    public bool HasPixels => Size is { Width: > 0, Height: > 0 };
}

/// <summary>Where a page draws to instead of the drawing buffer.</summary>
public sealed class WebGLFramebuffer : WebGLObject
{
    private readonly bool _isWebGL2;
    private int _version = -1;
    private uint _status;

    internal WebGLFramebuffer(WebGLContext context, uint name, int colors, bool isWebGL2) : base(context, name)
    {
        _isWebGL2 = isWebGL2;
        Colors = new Attachment[Math.Max(colors, 1)];
        DrawBuffers = new uint[Colors.Length];
        DrawBuffers[0] = GL_COLOR_ATTACHMENT0;
    }

    /// <summary>In WebGL 1, a page can use only the first one until it asks for <c>WEBGL_draw_buffers</c>.</summary>
    internal Attachment[] Colors { get; }

    internal Attachment Depth { get; private set; }

    internal Attachment Stencil { get; private set; }

    /// <summary>
    /// In WebGL 2 this is another way to attach to the two places above, and nothing is ever here. In WebGL 1 it is a third
    /// place, and only one of the three may have something at a time (WebGL 1.0, 6.8).
    /// </summary>
    internal Attachment DepthStencil { get; private set; }

    /// <summary>What the driver has as depth and as stencil.</summary>
    internal (Attachment Depth, Attachment Stencil) InDriver { get; set; }

    /// <summary>Which attachment takes which of the shader's colours.</summary>
    internal uint[] DrawBuffers { get; }

    /// <summary>The attachment that is read from, or <c>NONE</c>.</summary>
    internal uint ReadBuffer { get; set; } = GL_COLOR_ATTACHMENT0;

    /// <summary>What is at that attachment.</summary>
    internal Attachment ReadAttachment => ReadBuffer == GL_NONE ? default : Colors[ReadBuffer - GL_COLOR_ATTACHMENT0];

    internal bool HasConflict => !_isWebGL2 && (Depth.IsEmpty ? 0 : 1) + (Stencil.IsEmpty ? 0 : 1) + (DepthStencil.IsEmpty ? 0 : 1) > 1;

    internal (int Width, int Height) Size => FindFirst().Size;

    /// <summary>How many samples each pixel has, or 0.</summary>
    internal int Samples => FindFirst().Samples;

    /// <summary>
    /// The bits of a pixel, of all images together. Of several colours, the first one counts. If there are too many
    /// images for depth and stencil, nobody can say which ones do.
    /// </summary>
    internal PixelBits Bits => FindColor().Bits with
    {
        Depth = HasConflict ? 0 : Depth.Bits.Depth + DepthStencil.Bits.Depth,
        Stencil = HasConflict ? 0 : Stencil.Bits.Stencil + DepthStencil.Bits.Stencil,
    };

    /// <summary>Everything that is attached, with empty places in between.</summary>
    internal IEnumerable<Attachment> All => [.. Colors, Depth, Stencil, DepthStencil];

    /// <summary>What a draw buffer writes into, or nothing.</summary>
    internal Attachment Target(int drawBuffer) => drawBuffer < DrawBuffers.Length && DrawBuffers[drawBuffer] != GL_NONE ? Colors[drawBuffer] : default;

    /// <summary>What is at a place. The caller has checked that there is such a place.</summary>
    internal Attachment Get(uint place) => place switch
    {
        GL_DEPTH_ATTACHMENT => Depth,
        GL_STENCIL_ATTACHMENT => Stencil,
        GL_DEPTH_STENCIL_ATTACHMENT => _isWebGL2 ? Depth : DepthStencil,
        _ => Colors[place - GL_COLOR_ATTACHMENT0],
    };

    internal void Attach(uint place, Attachment attachment)
    {
        switch (place)
        {
            case GL_DEPTH_ATTACHMENT:
                Depth = attachment;
                break;
            case GL_STENCIL_ATTACHMENT:
                Stencil = attachment;
                break;
            case GL_DEPTH_STENCIL_ATTACHMENT:
                DepthStencil = attachment;
                break;
            default:
                Colors[place - GL_COLOR_ATTACHMENT0] = attachment;
                break;
        }

        Context.ImagesChanged();
    }

    /// <summary>Whether a texture or a renderbuffer is attached anywhere.</summary>
    internal bool Uses(WebGLObject value)
    {
        foreach (Attachment color in Colors)
        {
            if (color.Object == value)
                return true;
        }

        return Depth.Object == value || Stencil.Object == value || DepthStencil.Object == value;
    }

    /// <summary>Whether some of the levels of a texture are attached anywhere.</summary>
    internal bool Uses(WebGLTexture texture, int firstLevel, int lastLevel)
    {
        foreach (Attachment color in Colors)
        {
            if (IsAmong(color))
                return true;
        }

        return IsAmong(Depth) || IsAmong(Stencil) || IsAmong(DepthStencil);

        bool IsAmong(Attachment attachment) => attachment.Object == texture && attachment.Level >= firstLevel && attachment.Level <= lastLevel;
    }

    /// <summary>
    /// What <c>checkFramebufferStatus</c> answers. WebGL has rules of its own, which are stricter than the driver's. Only a
    /// framebuffer that keeps them is shown to the driver, which has the last word.
    /// </summary>
    /// <param name="version">Changes whenever an image of the context does.</param>
    /// <param name="target">The target at which the driver has the framebuffer.</param>
    /// <param name="canDraw">Whether the context can draw into a format.</param>
    internal uint GetStatus(int version, GlesFunctions gl, uint target, Predicate<ImageFormat> canDraw)
    {
        if (_version != version)
        {
            _version = version;
            _status = _isWebGL2 ? FindStatus(canDraw) : FindStatusForWebGL1();
            if (_status == GL_FRAMEBUFFER_COMPLETE && gl.CheckFramebufferStatus(target) != GL_FRAMEBUFFER_COMPLETE)
                _status = GL_FRAMEBUFFER_UNSUPPORTED;
        }

        return _status;
    }

    /// <summary>The rules of OpenGL ES 3.0 (4.4.4), and those that WebGL 2 adds (6.27, 6.34).</summary>
    private uint FindStatus(Predicate<ImageFormat> canDraw)
    {
        Attachment first = FindFirst();
        if (first.IsEmpty)
            return GL_FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT;

        // If there are several mistakes, pages get the same answer as in Chromium.
        bool isSameSize = true, isOnce = true;
        for (int i = 0; i < Colors.Length; i++)
        {
            if (Check(Colors[i], format => !format.IsDepth && canDraw(format)) is var status and not GL_FRAMEBUFFER_COMPLETE)
                return status;
            for (int j = 0; j < i && !Colors[i].IsEmpty; j++)
                isOnce &= Colors[j] != Colors[i];
        }

        if (Check(Depth, static format => format.Bits.Depth > 0) is var depth and not GL_FRAMEBUFFER_COMPLETE)
            return depth;
        if (Check(Stencil, static format => format.Bits.Stencil > 0) is var stencil and not GL_FRAMEBUFFER_COMPLETE)
            return stencil;
        if (!Depth.IsEmpty && !Stencil.IsEmpty && Depth != Stencil)
            return GL_FRAMEBUFFER_UNSUPPORTED;
        return !isSameSize ? GL_FRAMEBUFFER_INCOMPLETE_DIMENSIONS : !isOnce ? GL_FRAMEBUFFER_UNSUPPORTED : GL_FRAMEBUFFER_COMPLETE;

        uint Check(Attachment attachment, Predicate<ImageFormat> isRight)
        {
            if (attachment.IsEmpty)
                return GL_FRAMEBUFFER_COMPLETE;
            if (!attachment.HasPixels || attachment.Format is not { } format || !isRight(format) ||
                (attachment.Object is WebGLTexture texture && (attachment.Layer >= texture.GetImage(attachment.Side, attachment.Level).Depth || !texture.CanDrawInto(attachment.Level))))
            {
                return GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT;
            }

            isSameSize &= attachment.Size == first.Size;
            return attachment.Samples == first.Samples ? GL_FRAMEBUFFER_COMPLETE : GL_FRAMEBUFFER_INCOMPLETE_MULTISAMPLE;
        }
    }

    private uint FindStatusForWebGL1()
    {
        Attachment first = FindFirst();
        if (HasConflict)
            return GL_FRAMEBUFFER_UNSUPPORTED;
        if (first.IsEmpty)
            return GL_FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT;

        bool isComplete = CanBe(Depth, bits => bits is { Depth: > 0, Stencil: 0 }) && CanBe(Stencil, bits => bits is { Depth: 0, Stencil: > 0 }) &&
            CanBe(DepthStencil, bits => bits is { Depth: > 0, Stencil: > 0 });
        bool isSameSize = IsSameSize(Depth) && IsSameSize(Stencil) && IsSameSize(DepthStencil);
        bool isUniform = true;
        for (int i = 0; i < Colors.Length; i++)
        {
            isComplete &= CanBe(Colors[i], bits => bits.Red > 0);
            isSameSize &= IsSameSize(Colors[i]);

            // With several colours, all have to be alike, and no image can take two of them.
            for (int j = 0; j < i && !Colors[i].IsEmpty; j++)
                isUniform &= Colors[j].IsEmpty || (Colors[j].Bits == Colors[i].Bits && Colors[j] != Colors[i]);
        }

        return !isComplete ? GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT
            : !isSameSize ? GL_FRAMEBUFFER_INCOMPLETE_DIMENSIONS
            : !isUniform ? GL_FRAMEBUFFER_UNSUPPORTED
            : GL_FRAMEBUFFER_COMPLETE;

        static bool CanBe(Attachment attachment, Predicate<PixelBits> isRight) =>
            attachment.IsEmpty || (attachment.HasPixels && (attachment.Object is not WebGLTexture texture || texture.HasAllSides()) && isRight(attachment.Bits));

        bool IsSameSize(Attachment attachment) => attachment.IsEmpty || attachment.Size == first.Size;
    }

    private Attachment FindFirst() => FindColor() is { IsEmpty: false } color ? color : !Depth.IsEmpty ? Depth : !Stencil.IsEmpty ? Stencil : DepthStencil;

    private Attachment FindColor()
    {
        foreach (Attachment color in Colors)
        {
            if (!color.IsEmpty)
                return color;
        }

        return default;
    }
}
