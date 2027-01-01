using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Several samples, several layers, and ways from one framebuffer to another.
public sealed partial class WebGL2Context
{
    /// <summary>OpenGL ES has this many names for colours of a framebuffer. Drivers have fewer colours.</summary>
    private const uint ColorNames = 32;

    /// <summary><c>readBuffer</c>: which colours are read from now on, or <c>NONE</c>.</summary>
    /// <param name="source"><c>BACK</c> for the drawing buffer, or an attachment such as <c>COLOR_ATTACHMENT0</c></param>
    public void ReadBuffer(uint source)
    {
        const string Operation = "readBuffer";
        if (!Begin())
            return;

        bool isAttachment = source >= GL_COLOR_ATTACHMENT0 && source - GL_COLOR_ATTACHMENT0 < ColorNames;
        if (source is not (GL_BACK or GL_NONE) && !isAttachment)
            Fail(GL_INVALID_ENUM, Operation, "There is no such buffer.");
        else if (isAttachment && source - GL_COLOR_ATTACHMENT0 >= (uint)_limits.Shaders.DrawBuffers)
            Fail(GL_INVALID_OPERATION, Operation, "There are not that many attachments.");
        else if (_state.ReadFramebuffer is not { } framebuffer)
        {
            // The layer reads the drawing buffer for its own work, too. So the driver does not hear of this.
            if (isAttachment)
                Fail(GL_INVALID_OPERATION, Operation, "The drawing buffer has only BACK.");
            else
                _state.ReadBuffer = source;
        }
        else if (source == GL_BACK)
            Fail(GL_INVALID_OPERATION, Operation, "Only the drawing buffer has BACK.");
        else
        {
            framebuffer.ReadBuffer = source;
            _gl.ReadBuffer(source);
        }
    }

    /// <summary>
    /// <c>framebufferTextureLayer</c>: attaches a layer of an array texture, or a slice of a texture with three dimensions.
    /// Null takes away what is there, and what comes after it does not matter then.
    /// </summary>
    public void FramebufferTextureLayer(uint target, uint attachment, WebGLTexture? texture, int level, int layer)
    {
        const string Operation = "framebufferTextureLayer";
        if (!Begin() || !IsFramebufferTarget(target, Operation) || !IsAttachment(attachment, Operation) || !CanBind(texture, Operation))
            return;
        if (texture is null)
        {
            if (HasFramebuffer(target, Operation, out WebGLFramebuffer? emptied))
                Attach(emptied, attachment, default);
        }
        else if (texture.Target is not (GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY))
            Fail(GL_INVALID_OPERATION, Operation, "The texture has neither layers nor a third dimension.");
        else if (!IsLevel(texture.Target, level, Operation))
            return;
        else if (layer < 0 || layer >= (texture.Target == GL_TEXTURE_3D ? _limits.VolumeSide : _limits.ArrayLayers))
            Fail(GL_INVALID_VALUE, Operation, "There is no such layer.");
        else if (HasFramebuffer(target, Operation, out WebGLFramebuffer? framebuffer))
            Attach(framebuffer, attachment, new Attachment(texture, 0, level, layer));
    }

    /// <summary><c>renderbufferStorageMultisample</c></summary>
    /// <param name="samples">The fewest samples for each pixel. The driver may have only larger numbers. 0 means that edges are not smoothed.</param>
    public void RenderbufferStorageMultisample(uint target, int samples, uint internalFormat, int width, int height) =>
        StoreRenderbuffer("renderbufferStorageMultisample", target, samples, internalFormat, width, height);

    /// <summary><c>getInternalformatParameter</c> with <c>SAMPLES</c>: how many samples there can be, the most first.</summary>
    public WebGLValue GetInternalformatParameter(uint target, uint internalFormat, uint name)
    {
        const string Operation = "getInternalformatParameter";
        if (!Begin())
            return WebGLValue.Null;
        if (target != GL_RENDERBUFFER)
            Fail(GL_INVALID_ENUM, Operation, "The target is not RENDERBUFFER.");
        else if (internalFormat is GL_RGB or GL_RGBA && name == GL_SAMPLES)
            return WebGLValue.List(ReadOnlySpan<int>.Empty);
        else if (internalFormat == GL_DEPTH_STENCIL || ImageFormat.FindForRenderbuffer(isWebGL2: true, internalFormat, _extensions) is not { } format || !CanBeDrawnInto(format))
            Fail(GL_INVALID_ENUM, Operation, "Renderbuffers cannot have this format.");
        else if (name != GL_SAMPLES)
            Fail(GL_INVALID_ENUM, Operation, "The name is not SAMPLES.");
        else
            return WebGLValue.List(_device.SamplesOf(format));
        return WebGLValue.Null;
    }

    /// <summary>
    /// <c>blitFramebuffer</c>: copies an area from the framebuffer that is read to the one that is drawn into. Several samples
    /// become one pixel.
    /// </summary>
    public void BlitFramebuffer(int sourceX0, int sourceY0, int sourceX1, int sourceY1, int targetX0, int targetY0, int targetX1, int targetY1, uint mask, uint filter)
    {
        const string Operation = "blitFramebuffer";
        if (!Begin())
            return;

        WebGLFramebuffer? read = _state.ReadFramebuffer;
        WebGLFramebuffer? drawn = _state.Framebuffer;
        if (filter is not (GL_NEAREST or GL_LINEAR))
            Fail(GL_INVALID_ENUM, Operation, "The filter is neither NEAREST nor LINEAR.");
        else if ((mask & ~(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT | GL_STENCIL_BUFFER_BIT)) != 0)
            Fail(GL_INVALID_VALUE, Operation, "The mask has a bit that is none of COLOR_BUFFER_BIT, DEPTH_BUFFER_BIT and STENCIL_BUFFER_BIT.");
        else if ((mask & ~GL_COLOR_BUFFER_BIT) != 0 && filter != GL_NEAREST)
            Fail(GL_INVALID_OPERATION, Operation, "Depths and stencil values cannot be mixed.");
        else if (!HasCompleteReadFramebuffer(Operation) || !HasCompleteFramebuffer(Operation))
            return;
        else if (read == drawn)
            Fail(GL_INVALID_OPERATION, Operation, "The same framebuffer is read and drawn into.");
        else if ((drawn?.Samples ?? _drawingBuffer.Samples) > 0)
            Fail(GL_INVALID_OPERATION, Operation, "The framebuffer that is drawn into has several samples for each pixel.");
        else if (IsTooFar(sourceX0, sourceX1) || IsTooFar(sourceY0, sourceY1) || IsTooFar(targetX0, targetX1) || IsTooFar(targetY0, targetY1))
            Fail(GL_INVALID_VALUE, Operation, "A side of an area is longer than the greatest number (6.40).");
        else if (((mask & GL_COLOR_BUFFER_BIT) != 0 && !CanBlitColors(read, drawn, filter, IsSameArea(), Operation)) ||
            ((mask & GL_DEPTH_BUFFER_BIT) != 0 && !CanBlitDepths(read, drawn, GL_DEPTH_ATTACHMENT, IsSameArea(), Operation)) ||
            ((mask & GL_STENCIL_BUFFER_BIT) != 0 && !CanBlitDepths(read, drawn, GL_STENCIL_ATTACHMENT, IsSameArea(), Operation)))
        {
            return;
        }
        else if ((mask = PartsOfBoth(mask, read, drawn)) != 0)
        {
            (int width, int height) = SourceSize;
            (int columns, int rows) = drawn?.Size ?? (_drawingBuffer.Width, _drawingBuffer.Height);
            bool isInside = Math.Min(sourceX0, sourceX1) >= 0 && Math.Max(sourceX0, sourceX1) <= width && Math.Min(sourceY0, sourceY1) >= 0 && Math.Max(sourceY0, sourceY1) <= height;
            if (!isInside)
                StartScissor(BlitRange.Of(sourceX0, sourceX1, width, targetX0, targetX1, columns), BlitRange.Of(sourceY0, sourceY1, height, targetY0, targetY1, rows));
            _gl.BlitFramebuffer(sourceX0, sourceY0, sourceX1, sourceY1, targetX0, targetY0, targetX1, targetY1, mask, filter);
            if (!isInside)
                RestoreScissor();
            PictureChanged();
        }

        bool IsSameArea() => (sourceX0, sourceY0, sourceX1, sourceY1) == (targetX0, targetY0, targetX1, targetY1);

        static bool IsTooFar(int from, int to) => Math.Abs((long)to - from) > int.MaxValue;
    }

    /// <summary>
    /// The bits of a mask that stand for something in both framebuffers. Nothing comes of the others, but a driver would still
    /// look at the areas and refuse some of them.
    /// </summary>
    private uint PartsOfBoth(uint mask, WebGLFramebuffer? read, WebGLFramebuffer? drawn)
    {
        PixelBits from = read?.Bits ?? _drawingBuffer.Bits;
        PixelBits to = drawn?.Bits ?? _drawingBuffer.Bits;
        bool hasColors = false;
        for (int i = 0; i < _limits.Shaders.DrawBuffers; i++)
            hasColors |= FormatAt(i) is not null;
        return mask & ((hasColors ? GL_COLOR_BUFFER_BIT : 0) | (from.Depth > 0 && to.Depth > 0 ? GL_DEPTH_BUFFER_BIT : 0) |
            (from.Stencil > 0 && to.Stencil > 0 ? GL_STENCIL_BUFFER_BIT : 0));
    }

    /// <summary>
    /// Pixels whose centre would come from outside of the source stay as they are (4.7.4). Drivers do not all see to that
    /// if they mix colours, so the scissor box does. What the page has set counts as well.
    /// </summary>
    private void StartScissor(BlitRange x, BlitRange y)
    {
        if (_state.Has(Capability.ScissorTest))
        {
            x = x.Intersect(_state.Scissor[0], (long)_state.Scissor[0] + _state.Scissor[2]);
            y = y.Intersect(_state.Scissor[1], (long)_state.Scissor[1] + _state.Scissor[3]);
        }

        _gl.Enable(GL_SCISSOR_TEST);
        _gl.Scissor(x.First, y.First, x.Length, y.Length);
    }

    private void RestoreScissor()
    {
        _gl.Scissor(_state.Scissor[0], _state.Scissor[1], _state.Scissor[2], _state.Scissor[3]);
        if (!_state.Has(Capability.ScissorTest))
            _gl.Disable(GL_SCISSOR_TEST);
    }

    /// <summary>
    /// <c>invalidateFramebuffer</c>: the page no longer needs what is in the framebuffer. This only looks at the arguments,
    /// because the pixels would have to stay or become empty (6.29).
    /// </summary>
    public void InvalidateFramebuffer(uint target, ReadOnlySpan<uint> attachments)
    {
        const string Operation = "invalidateFramebuffer";
        if (Begin() && IsFramebufferTarget(target, Operation))
            CanInvalidate(target, attachments, Operation);
    }

    /// <summary><c>invalidateSubFramebuffer</c>: the same for a part.</summary>
    public void InvalidateSubFramebuffer(uint target, ReadOnlySpan<uint> attachments, int x, int y, int width, int height)
    {
        const string Operation = "invalidateSubFramebuffer";
        if (!Begin() || !IsFramebufferTarget(target, Operation))
            return;

        // For the drawing buffer, Chromium has these in the other order.
        if (FramebufferAt(target) is null)
            _ = CanInvalidate(target, attachments, Operation) && IsBox(width, height, Operation);
        else if (IsBox(width, height, Operation))
            CanInvalidate(target, attachments, Operation);
    }

    /// <summary><c>clearBufferfv</c>: gives one buffer the same colour or depth everywhere.</summary>
    /// <param name="buffer"><c>COLOR</c> or <c>DEPTH</c></param>
    /// <param name="drawBuffer">Which of the draw buffers, if it is a colour. Otherwise 0.</param>
    /// <param name="sourceOffset">The first number in the list that counts.</param>
    public void ClearBufferfv(uint buffer, int drawBuffer, ReadOnlySpan<float> values, ulong sourceOffset = 0)
    {
        const string Operation = "clearBufferfv";
        if (!CanClear(buffer, GL_DEPTH, drawBuffer, values.Length, sourceOffset, NumberKind.Float, Operation))
            return;

        _gl.ClearBufferfv(buffer, drawBuffer, values.Slice((int)sourceOffset, buffer == GL_COLOR ? 4 : 1));
        PictureChanged();
    }

    /// <summary><c>clearBufferiv</c>: the same for whole numbers and for stencil values.</summary>
    /// <param name="buffer"><c>COLOR</c> or <c>STENCIL</c></param>
    public void ClearBufferiv(uint buffer, int drawBuffer, ReadOnlySpan<int> values, ulong sourceOffset = 0)
    {
        const string Operation = "clearBufferiv";
        if (!CanClear(buffer, GL_STENCIL, drawBuffer, values.Length, sourceOffset, NumberKind.Signed, Operation))
            return;

        _gl.ClearBufferiv(buffer, drawBuffer, values.Slice((int)sourceOffset, buffer == GL_COLOR ? 4 : 1));
        PictureChanged();
    }

    /// <summary><c>clearBufferuiv</c>: the same for whole numbers without a sign.</summary>
    /// <param name="buffer"><c>COLOR</c></param>
    public void ClearBufferuiv(uint buffer, int drawBuffer, ReadOnlySpan<uint> values, ulong sourceOffset = 0)
    {
        const string Operation = "clearBufferuiv";
        if (!CanClear(buffer, GL_NONE, drawBuffer, values.Length, sourceOffset, NumberKind.Unsigned, Operation))
            return;

        _gl.ClearBufferuiv(buffer, drawBuffer, values.Slice((int)sourceOffset, 4));
        PictureChanged();
    }

    /// <summary><c>clearBufferfi</c>: depths and stencil values together.</summary>
    /// <param name="buffer"><c>DEPTH_STENCIL</c></param>
    /// <param name="drawBuffer">0</param>
    public void ClearBufferfi(uint buffer, int drawBuffer, float depth, int stencil)
    {
        const string Operation = "clearBufferfi";
        if (!Begin())
            return;
        if (buffer != GL_DEPTH_STENCIL)
            Fail(GL_INVALID_ENUM, Operation, "The buffer is not DEPTH_STENCIL.");
        else if (drawBuffer != 0)
            Fail(GL_INVALID_VALUE, Operation, "There is only one buffer for depths and stencil values.");
        else if (HasCompleteFramebuffer(Operation))
        {
            _gl.ClearBufferfi(buffer, drawBuffer, depth, stencil);
            PictureChanged();
        }
    }

    /// <param name="other">What the operation can clear besides colours.</param>
    private bool CanClear(uint buffer, uint other, int drawBuffer, int length, ulong offset, NumberKind kind, string operation)
    {
        if (!Begin())
            return false;
        if (buffer is not (GL_COLOR or GL_DEPTH or GL_STENCIL))
            Fail(GL_INVALID_ENUM, operation, "There is no such buffer.");
        else if (offset > (ulong)length || (ulong)length - offset < (buffer == GL_COLOR ? 4u : 1u))
            Fail(GL_INVALID_VALUE, operation, "The list is too short.");
        else if (buffer != GL_COLOR && buffer != other)
            Fail(GL_INVALID_ENUM, operation, "The operation cannot clear such a buffer.");
        else if (drawBuffer < 0 || drawBuffer >= (buffer == GL_COLOR ? _limits.Shaders.DrawBuffers : 1))
            Fail(GL_INVALID_VALUE, operation, "There is no such draw buffer.");
        else if (buffer == GL_COLOR && FormatAt(drawBuffer) is { } format && format.Kind != kind)
            Fail(GL_INVALID_OPERATION, operation, "The colours are another type of numbers (6.10).");
        else
            return HasCompleteFramebuffer(operation);
        return false;
    }

    /// <summary>What a draw buffer writes into, or null if that is nothing.</summary>
    private ImageFormat? FormatAt(int drawBuffer) =>
        _state.Framebuffer is { } framebuffer ? framebuffer.Target(drawBuffer).Format : drawBuffer == 0 && _state.DrawBuffer != GL_NONE ? _drawingBuffer.Format : null;

    private bool CanBlitColors(WebGLFramebuffer? read, WebGLFramebuffer? drawn, uint filter, bool isSameArea, string operation)
    {
        Attachment from = read?.ReadAttachment ?? default;
        ImageFormat? source = read is null ? (_state.ReadBuffer == GL_NONE ? null : _drawingBuffer.Format) : from.Format;
        int samples = read?.Samples ?? _drawingBuffer.Samples;
        for (int i = 0; i < _limits.Shaders.DrawBuffers; i++)
        {
            if (FormatAt(i) is not { } target)
                continue;
            if (source is null)
                Fail(GL_INVALID_OPERATION, operation, "There are no colours to read.");
            else if (source.Kind != target.Kind)
                Fail(GL_INVALID_OPERATION, operation, "The two framebuffers have different types of numbers.");
            else if (samples > 0 && (!source.IsLike(target) || !isSameArea))
                Fail(GL_INVALID_OPERATION, operation, "With several samples for each pixel, both the format and the area have to be the same.");
            else if (!from.IsEmpty && from == drawn?.Target(i))
                Fail(GL_INVALID_OPERATION, operation, "The same image is read and drawn into.");
            else if (source.Kind != NumberKind.Float && filter == GL_LINEAR)
                Fail(GL_INVALID_OPERATION, operation, "Whole numbers cannot be mixed.");
            else
                continue;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Whether depths or stencil values can be copied. If the page has asked for only one of them when it made the context,
    /// the drawing buffer counts as if it had both, as in Chromium. The driver skips what one of the two sides does not have.
    /// </summary>
    /// <param name="place"><c>DEPTH_ATTACHMENT</c> or <c>STENCIL_ATTACHMENT</c></param>
    private bool CanBlitDepths(WebGLFramebuffer? read, WebGLFramebuffer? drawn, uint place, bool isSameArea, string operation)
    {
        // Where nothing is drawn into, nothing is wrong either.
        (ImageFormat Format, Attachment At)? target = Find(drawn);
        if (target is not { } to)
            return true;
        if (Find(read) is not { } from)
            Fail(GL_INVALID_OPERATION, operation, "There are no such values to read.");
        else if (from.Format.Storage != to.Format.Storage || from.Format.Bits != to.Format.Bits)
            Fail(GL_INVALID_OPERATION, operation, "The two framebuffers have different formats.");
        else if ((read?.Samples ?? _drawingBuffer.Samples) > 0 && !isSameArea)
            Fail(GL_INVALID_OPERATION, operation, "With several samples for each pixel, the area has to be the same.");
        else if (!from.At.IsEmpty && from.At == to.At)
            Fail(GL_INVALID_OPERATION, operation, "The same image is read and drawn into.");
        else
            return true;
        return false;

        (ImageFormat Format, Attachment At)? Find(WebGLFramebuffer? framebuffer)
        {
            if (framebuffer is null)
                return _drawingBuffer.HasDepthStorage ? (DrawingBuffer.DepthFormat, default) : null;
            Attachment attachment = framebuffer.Get(place);
            return attachment.Format is { } format ? (format, attachment) : null;
        }
    }

    private bool CanInvalidate(uint target, ReadOnlySpan<uint> attachments, string operation)
    {
        foreach (uint attachment in attachments)
        {
            if (FramebufferAt(target) is null)
            {
                if (attachment is GL_COLOR or GL_DEPTH or GL_STENCIL)
                    continue;

                Fail(GL_INVALID_ENUM, operation, "The drawing buffer has only COLOR, DEPTH and STENCIL.");
                return false;
            }

            if (attachment >= GL_COLOR_ATTACHMENT0 + (uint)_limits.Shaders.DrawBuffers && attachment < GL_COLOR_ATTACHMENT0 + ColorNames)
            {
                Fail(GL_INVALID_OPERATION, operation, "There are not that many attachments.");
                return false;
            }

            if (!IsAttachment(attachment, operation))
                return false;
        }

        return true;
    }
}
