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

    /// <summary>What the page has asked for. The driver may have something larger.</summary>
    internal uint Format { get; private set; } = GL_RGBA4;

    internal PixelBits Bits { get; private set; }

    internal int Width { get; private set; }

    internal int Height { get; private set; }

    internal void SetStorage(uint format, PixelBits bits, int width, int height)
    {
        Format = format;
        Bits = bits;
        Width = width;
        Height = height;
        Context.ImagesChanged();
    }
}

/// <summary>What is attached to one place of a framebuffer: a renderbuffer, or a side of a texture, or nothing.</summary>
internal readonly record struct Attachment(WebGLObject? Object, int Side = 0)
{
    public bool IsEmpty => Object is null;

    /// <summary>The bits of a pixel. Without pixels, there are none.</summary>
    public PixelBits Bits => !HasPixels ? default : Object switch
    {
        WebGLRenderbuffer renderbuffer => renderbuffer.Bits,
        WebGLTexture texture => texture.GetImage(Side, 0).Format?.Bits ?? default,
        _ => default,
    };

    public (int Width, int Height) Size => Object switch
    {
        WebGLRenderbuffer renderbuffer => (renderbuffer.Width, renderbuffer.Height),
        WebGLTexture texture => (texture.GetImage(Side, 0).Width, texture.GetImage(Side, 0).Height),
        _ => default,
    };

    /// <summary>Whether there is something to draw into.</summary>
    public bool HasImage => HasPixels && (Object is not WebGLTexture texture || texture.HasAllSides());

    private bool HasPixels => Size is { Width: > 0, Height: > 0 };
}

/// <summary>Images to draw into instead of the drawing buffer.</summary>
public sealed class WebGLFramebuffer : WebGLObject
{
    private int _version = -1;
    private uint _status;

    internal WebGLFramebuffer(WebGLContext context, uint name, int colors) : base(context, name)
    {
        Colors = new Attachment[Math.Max(colors, 1)];
        DrawBuffers = new uint[Colors.Length];
        DrawBuffers[0] = GL_COLOR_ATTACHMENT0;
    }

    /// <summary>One, unless the page has asked for <c>WEBGL_draw_buffers</c>.</summary>
    internal Attachment[] Colors { get; }

    internal Attachment Depth { get; private set; }

    internal Attachment Stencil { get; private set; }

    /// <summary>
    /// In OpenGL ES 3.0 this is another way to attach to the two places above. In WebGL 1 it is a third place,
    /// and only one of the three may have something at a time (WebGL 1.0, 6.8).
    /// </summary>
    internal Attachment DepthStencil { get; private set; }

    /// <summary>What the driver has as depth and as stencil.</summary>
    internal (Attachment Depth, Attachment Stencil) InDriver { get; set; }

    /// <summary>Which attachment takes which of the shader's colours.</summary>
    internal uint[] DrawBuffers { get; }

    internal bool HasConflict => (Depth.IsEmpty ? 0 : 1) + (Stencil.IsEmpty ? 0 : 1) + (DepthStencil.IsEmpty ? 0 : 1) > 1;

    internal (int Width, int Height) Size => FindFirst().Size;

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

    /// <summary>What is at a place. The caller has checked that there is such a place.</summary>
    internal Attachment Get(uint place) => place switch
    {
        GL_DEPTH_ATTACHMENT => Depth,
        GL_STENCIL_ATTACHMENT => Stencil,
        GL_DEPTH_STENCIL_ATTACHMENT => DepthStencil,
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

    /// <summary>
    /// What <c>checkFramebufferStatus</c> answers. The rules are those of WebGL 1, which are stricter than the
    /// driver's. Only a framebuffer that keeps them is shown to the driver, which has the last word.
    /// </summary>
    /// <param name="version">Changes whenever an image of the context does.</param>
    /// <param name="askDriver">Asks the driver about the framebuffer, which is bound.</param>
    internal uint GetStatus(int version, Func<uint> askDriver)
    {
        if (_version != version)
        {
            _version = version;
            _status = FindStatus();
            if (_status == GL_FRAMEBUFFER_COMPLETE && askDriver() != GL_FRAMEBUFFER_COMPLETE)
                _status = GL_FRAMEBUFFER_UNSUPPORTED;
        }

        return _status;
    }

    private uint FindStatus()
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
            isComplete &= CanBe(Colors[i], bits => bits.IsColor);
            isSameSize &= IsSameSize(Colors[i]);

            // With several colours, all have to be alike, and no image can take two of them.
            for (int j = 0; j < i && !Colors[i].IsEmpty; j++)
                isUniform &= Colors[j].IsEmpty || (Colors[j].Bits == Colors[i].Bits && Colors[j] != Colors[i]);
        }

        return !isComplete ? GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT
            : !isSameSize ? GL_FRAMEBUFFER_INCOMPLETE_DIMENSIONS
            : !isUniform ? GL_FRAMEBUFFER_UNSUPPORTED
            : GL_FRAMEBUFFER_COMPLETE;

        bool CanBe(Attachment attachment, Predicate<PixelBits> isRight) => attachment.IsEmpty || (attachment.HasImage && isRight(attachment.Bits));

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
