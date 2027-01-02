using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Reading what was drawn.
public partial class WebGLContext
{
    private const int BytesPerPixel = 4;

    /// <summary>With one of these, colours can be floating-point numbers.</summary>
    private const WebGLExtensions AnyFloatColors = WebGLExtensions.ColorBufferFloat | WebGLExtensions.ColorBufferHalfFloat;

    /// <summary>
    /// <c>readPixels</c> into memory of the script. Null is an error. Pixels that lie outside of the
    /// framebuffer are left out, and the memory keeps there what it has.
    /// </summary>
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, IWebGLClientMemory? pixels)
    {
        const string Operation = "readPixels";
        if (!Begin() || !HasNoPackBuffer(Operation))
            return;
        if (pixels is null)
        {
            Fail(GL_INVALID_VALUE, Operation, "There is nothing to read into.");
            return;
        }

        if (!CanRead(x, y, width, height, format, type, pixels.ElementType, pixels.ByteLength, out TexelRows rows, out ImageFormat? source) || rows.IsEmpty)
            return;

        int length = (int)(rows.End - rows.Start);
        byte[] block = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            // The block still holds what somebody else in the application had in it. If the driver leaves
            // anything out, the script must not get to see that.
            Span<byte> all = block.AsSpan(0, length);
            if (IsAllWritten(x, y, width, height, rows))
                all.Clear();
            else
                pixels.CopyTo(rows.Start, all);
            ReadPixels(x, y, width, height, format, type, source, rows with { Start = 0 }, all);
            pixels.CopyFrom(rows.Start, all);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>
    /// <c>readPixels</c> into bytes. Pixels that lie outside of the framebuffer are left out, and the span
    /// keeps there what it has.
    /// </summary>
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, Span<byte> pixels)
    {
        // A span of bytes has the right type for everything.
        if (Begin() && HasNoPackBuffer("readPixels") && CanRead(x, y, width, height, format, type, elements: null, pixels.Length, out TexelRows rows, out ImageFormat? source) && !rows.IsEmpty)
            ReadPixels(x, y, width, height, format, type, source, rows, pixels[..(int)rows.End]);
    }

    /// <summary>The size of the framebuffer that is read from.</summary>
    private protected (int Width, int Height) SourceSize => _state.ReadFramebuffer?.Size ?? (_drawingBuffer.Width, _drawingBuffer.Height);

    /// <summary>The colours that an operation can read, if there are any.</summary>
    private bool TryGetSource(string operation, [NotNullWhen(true)] out ImageFormat? source)
    {
        source = _state.ReadFramebuffer is { } framebuffer ? framebuffer.ReadAttachment.Format : _state.ReadBuffer == GL_NONE ? null : _drawingBuffer.Format;
        if (source is null)
            Fail(GL_INVALID_OPERATION, operation, "There are no colours to read.");
        else if (_state.ReadFramebuffer is { Samples: > 0 })
            Fail(GL_INVALID_OPERATION, operation, "Each pixel has several samples. They have to become one with blitFramebuffer first.");
        else
            return true;
        return false;
    }

    /// <param name="elements">The kind of array that the pixels go to, or null if any will do.</param>
    /// <param name="available">How many bytes there is room for.</param>
    /// <param name="source">The colours that are read.</param>
    private protected bool CanRead(int x, int y, int width, int height, uint format, uint type, WebGLElementType? elements, long available, out TexelRows rows, [NotNullWhen(true)] out ImageFormat? source)
    {
        const string Operation = "readPixels";
        rows = default;
        source = null;
        if (!HasNoConflict(Operation))
            return false;

        int pixelSize = TexelLayout.SizeOf(format, type);
        if (!IsReadFormat(format))
            Fail(GL_INVALID_ENUM, Operation, "There is no such format.");
        else if (!IsReadType(type))
            Fail(GL_INVALID_ENUM, Operation, "There is no such type.");
        else if (elements is { } kind && !TexelLayout.IsArrayFor(type, kind))
            Fail(GL_INVALID_OPERATION, Operation, "The type does not go with this kind of array.");
        else if (!IsBox(width, height, Operation))
            return false;
        else if ((long)width * height > uint.MaxValue / pixelSize)
            Fail(GL_INVALID_VALUE, Operation, "The area is too large.");
        else
        {
            rows = TexelRows.Of(width, height, 1, pixelSize, _state.Pack);
            if (rows.End > available)
                Fail(GL_INVALID_OPERATION, Operation, "There is not enough room for the pixels.");
            else if ((long)x + width > int.MaxValue || (long)y + height > int.MaxValue)
                Fail(GL_INVALID_OPERATION, Operation, "The area ends beyond the greatest number.");
            else if (_state.Pack.RowLength > 0 ? (long)_state.Pack.SkipPixels + width > _state.Pack.RowLength : _state.Pack.SkipPixels > 0)
                Fail(GL_INVALID_OPERATION, Operation, "What PACK_SKIP_PIXELS skips leaves too little of a row.");
            else if (!HasCompleteReadFramebuffer(Operation) || !TryGetSource(Operation, out source))
                return false;
            else if ((format, type) != source.UsualReadFormat && (format, type) != source.ReadFormat && !(source.HasLongFractions && (format, type) == (GL_RGBA, GL_UNSIGNED_BYTE)))
                Fail(GL_INVALID_OPERATION, Operation, "The framebuffer can be read in one usual format, or as IMPLEMENTATION_COLOR_READ_FORMAT and _TYPE say.");
            else if (rows.End > Array.MaxLength || (long)width * height * SizeOf(source.UsualReadFormat) > Array.MaxLength)
                Fail(GL_OUT_OF_MEMORY, Operation, "The area is too large.");
            else
                return true;
        }

        source = null;
        return false;
    }

    private bool IsReadFormat(uint format) => format is GL_ALPHA or GL_RGB or GL_RGBA ||
        (IsWebGL2 && format is GL_RED or GL_RG or GL_RED_INTEGER or GL_RG_INTEGER or GL_RGB_INTEGER or GL_RGBA_INTEGER);

    private bool IsReadType(uint type) => type is GL_UNSIGNED_BYTE or GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or GL_UNSIGNED_SHORT_5_5_5_1 ||
        (IsWebGL2 && type is GL_BYTE or GL_SHORT or GL_UNSIGNED_SHORT or GL_INT or GL_UNSIGNED_INT or GL_HALF_FLOAT or GL_FLOAT or GL_UNSIGNED_INT_2_10_10_10_REV or
            GL_UNSIGNED_INT_10F_11F_11F_REV or GL_UNSIGNED_INT_5_9_9_9_REV) ||
        (type == GL_FLOAT && Has(AnyFloatColors)) || (type == TexelLayout.HalfFloatOes && Has(WebGLExtensions.ColorBufferHalfFloat));

    private protected bool HasNoPackBuffer(string operation)
    {
        if (_state.PixelPackBuffer is null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A buffer is bound to PIXEL_PACK_BUFFER, so the pixels have to go there.");
        return false;
    }

    private WebGLValue GetReadFormat(uint name)
    {
        if (GetStatus(_state.ReadFramebuffer) != GL_FRAMEBUFFER_COMPLETE)
        {
            Fail(GL_INVALID_OPERATION, "getParameter", "The framebuffer is not complete.");
            return WebGLValue.Null;
        }

        if (!TryGetSource("getParameter", out ImageFormat? source))
            return WebGLValue.Null;

        (uint format, uint type) = source.ReadFormat;
        return WebGLValue.From(name == GL_IMPLEMENTATION_COLOR_READ_FORMAT ? format : type);
    }

    private static int SizeOf((uint Format, uint Type) layout) => TexelLayout.SizeOf(layout.Format, layout.Type);

    /// <summary>Whether reading replaces all bytes, so that it does not matter what they were.</summary>
    private bool IsAllWritten(int x, int y, int width, int height, TexelRows rows)
    {
        (int sourceWidth, int sourceHeight) = SourceSize;
        return rows.Stride == rows.RowLength && x >= 0 && y >= 0 && x + width <= sourceWidth && y + height <= sourceHeight;
    }

    /// <summary>The part of an area that lies within the framebuffer. Without one, the size is 0 or less.</summary>
    private protected (int Left, int Bottom, int Columns, int Rows) Clip(int x, int y, int width, int height)
    {
        (int sourceWidth, int sourceHeight) = SourceSize;
        int left = Math.Max(x, 0);
        int bottom = Math.Max(y, 0);
        return (left, bottom, Math.Min(x + width, sourceWidth) - left, Math.Min(y + height, sourceHeight) - bottom);
    }

    /// <summary>Reads an area in the format that the page wants. What lies outside of the framebuffer is left out.</summary>
    /// <param name="source">The colours of the framebuffer.</param>
    private protected void ReadPixels(int x, int y, int width, int height, uint format, uint type, ImageFormat source, TexelRows rows, Span<byte> pixels)
    {
        (int left, int bottom, int columns, int count) = Clip(x, y, width, height);
        if (columns <= 0 || count <= 0)
            return;

        int pixelSize = TexelLayout.SizeOf(format, type);
        int start = (int)(rows.Start + ((bottom - (long)y) * rows.Stride) + ((left - (long)x) * pixelSize));
        (uint Format, uint Type) usual = source.UsualReadFormat;
        if (IsReadByDriver(format, type, source))
        {
            Read(left, bottom, columns, count, format, type, rows.Stride, pixels[start..]);
            return;
        }

        int usualSize = SizeOf(usual);
        int step = Math.Clamp(LongestCopy / (columns * usualSize), 1, count);
        byte[] block = ArrayPool<byte>.Shared.Rent(step * columns * usualSize);
        try
        {
            for (int first = 0; first < count; first += step)
            {
                int some = Math.Min(step, count - first);
                Span<byte> read = block.AsSpan(0, some * columns * usualSize);
                read.Clear();
                Read(left, bottom + first, columns, some, usual.Format, usual.Type, columns * usualSize, read);
                for (int row = 0; row < some; row++)
                    Texels.Narrow(read.Slice(row * columns * usualSize, columns * usualSize), usual.Type, format, type, pixels.Slice((int)(start + ((first + row) * rows.Stride)), columns * pixelSize));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>Whether all drivers read in this format. Everything else is for the layer to do.</summary>
    private protected static bool IsReadByDriver(uint format, uint type, ImageFormat source) =>
        (format, type) == source.UsualReadFormat || (source.Storage == GL_RGB10_A2 && (format, type) == source.ReadFormat) ||
        (source.HasLongFractions && (format, type) == (GL_RGBA, GL_UNSIGNED_BYTE));

    private void ReadRgba(int x, int y, int width, int height, int stride, Span<byte> pixels) => Read(x, y, width, height, GL_RGBA, GL_UNSIGNED_BYTE, stride, pixels);

    /// <summary>Reads pixels that all lie inside of the framebuffer, the bottom row first.</summary>
    /// <param name="stride">How many bytes lie between the beginnings of two rows. A multiple of the size of a pixel.</param>
    private void Read(int x, int y, int width, int height, uint format, uint type, long stride, Span<byte> pixels)
    {
        // Not every driver learns how long the span is. If the callers got this wrong, it would write into
        // memory that belongs to somebody else.
        int pixelSize = TexelLayout.SizeOf(format, type);
        long end = ((height - 1L) * stride) + (width * (long)pixelSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, pixels.Length, nameof(pixels));

        bool isResolved = BindForReading();

        // Reading has to wait for the drawing by itself. Still, the Linux presenter has caught Mesa's software
        // driver answering with an older picture. To wait here costs nothing.
        _gl.Finish();
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, RowLengthFor(height, stride, pixelSize));
        _gl.ReadPixels(x, y, width, height, format, type, pixels[..(int)end]);
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, 0);
        if (isResolved)
            BindCurrentFramebuffer();
    }

    /// <summary>
    /// How many pixels a row has for the driver. For a single row, that does not matter, and the page can have asked for more
    /// than a driver can calculate with.
    /// </summary>
    private protected static int RowLengthFor(int rows, long stride, int pixelSize) => rows > 1 ? (int)(stride / pixelSize) : 0;

    /// <summary>
    /// Several samples for each pixel cannot be read. If the drawing buffer has them, this puts one pixel for
    /// each in its place, and the caller has to bind the page's framebuffer again.
    /// </summary>
    private protected bool BindForReading()
    {
        FollowReadFramebuffer();
        if (_state.ReadFramebuffer is not null || _drawingBuffer.Samples == 0)
            return false;

        // The scissor box would hold here, too.
        if (_state.Has(Capability.ScissorTest))
            _gl.Disable(GL_SCISSOR_TEST);
        _drawingBuffer.Resolve();
        if (_state.Has(Capability.ScissorTest))
            _gl.Enable(GL_SCISSOR_TEST);
        return true;
    }
}
