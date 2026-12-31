using System;
using System.Buffers;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Reading what was drawn.
public sealed partial class WebGLContext
{
    private const int BytesPerPixel = 4;

    /// <summary>
    /// <c>readPixels</c> into memory of the script. Null is an error. Pixels that lie outside of the
    /// framebuffer are left out, and the memory keeps there what it has.
    /// </summary>
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, IWebGLClientMemory? pixels)
    {
        if (!Begin())
            return;
        if (pixels is null)
        {
            Fail(GL_INVALID_VALUE, "readPixels", "There is nothing to read into.");
            return;
        }

        if (!CanRead(x, y, width, height, format, type, pixels.ElementType, pixels.ByteLength, out TexelRows rows) || rows.ByteLength == 0)
            return;

        byte[] block = ArrayPool<byte>.Shared.Rent((int)rows.ByteLength);
        try
        {
            // The block still holds what somebody else in the application had in it. If the driver leaves
            // anything out, the script must not get to see that.
            Span<byte> all = block.AsSpan(0, (int)rows.ByteLength);
            if (IsAllWritten(x, y, width, height, rows))
                all.Clear();
            else
                pixels.CopyTo(0, all);
            ReadPixels(x, y, width, height, type, rows, all);
            pixels.CopyFrom(0, all);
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
        WebGLElementType elements = type == GL_UNSIGNED_BYTE ? WebGLElementType.Uint8 : WebGLElementType.Uint16;
        if (Begin() && CanRead(x, y, width, height, format, type, elements, pixels.Length, out TexelRows rows) && rows.ByteLength > 0)
            ReadPixels(x, y, width, height, type, rows, pixels[..(int)rows.ByteLength]);
    }

    /// <summary>The size of the framebuffer that is bound.</summary>
    private (int Width, int Height) SourceSize => _state.Framebuffer?.Size ?? (_drawingBuffer.Width, _drawingBuffer.Height);

    /// <summary>The pixels that an operation can read, if there are any.</summary>
    private bool TryGetSource(string operation, out PixelBits bits)
    {
        bits = _state.Framebuffer is { } framebuffer ? framebuffer.Colors[0].Bits : _drawingBuffer.Bits;
        if (bits.IsColor)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The framebuffer has no colours.");
        return false;
    }

    private bool CanRead(int x, int y, int width, int height, uint format, uint type, WebGLElementType elementType, long available, out TexelRows rows)
    {
        const string Operation = "readPixels";
        rows = default;
        if (!HasNoConflict(Operation))
            return false;

        int channels = format switch
        {
            GL_ALPHA => 1,
            GL_RGB => 3,
            GL_RGBA => 4,
            _ => 0,
        };

        // The other types put a whole pixel into two bytes.
        bool isBytes = type == GL_UNSIGNED_BYTE;
        bool isShorts = type is GL_UNSIGNED_SHORT_5_6_5 or GL_UNSIGNED_SHORT_4_4_4_4 or GL_UNSIGNED_SHORT_5_5_5_1;
        int pixelSize = isBytes ? channels : 2;
        long area = (long)width * height;
        if (channels == 0)
            Fail(GL_INVALID_ENUM, Operation, "The format is none of ALPHA, RGB and RGBA.");
        else if (!isBytes && !isShorts)
            Fail(GL_INVALID_ENUM, Operation, "There is no such type.");
        else if (isBytes ? elementType is not (WebGLElementType.Uint8 or WebGLElementType.Uint8Clamped) : elementType != WebGLElementType.Uint16)
            Fail(GL_INVALID_OPERATION, Operation, "The type does not go with this kind of array.");
        else if (!IsBox(width, height, Operation))
            return false;
        else if (area > uint.MaxValue / pixelSize)
            Fail(GL_INVALID_VALUE, Operation, "The area is too large.");
        else
        {
            rows = TexelRows.Of(width, height, pixelSize, _state.PackAlignment);
            if (rows.ByteLength > available)
                Fail(GL_INVALID_OPERATION, Operation, "The array is too small.");
            else if (!HasCompleteFramebuffer(Operation) || !TryGetSource(Operation, out PixelBits bits))
                return false;
            else if ((format, type) != (GL_RGBA, GL_UNSIGNED_BYTE) && (format, type) != ReadFormatOf(bits))
                Fail(GL_INVALID_OPERATION, Operation, "The framebuffer can be read as RGBA with UNSIGNED_BYTE, or as IMPLEMENTATION_COLOR_READ_FORMAT and _TYPE say.");
            else if ((long)x + width > int.MaxValue || (long)y + height > int.MaxValue)
                Fail(GL_INVALID_OPERATION, Operation, "The area ends beyond the greatest number.");
            else if (rows.ByteLength > Array.MaxLength || area * BytesPerPixel > Array.MaxLength)
                Fail(GL_OUT_OF_MEMORY, Operation, "The area is too large.");
            else
                return true;
        }

        return false;
    }

    /// <summary>
    /// Besides whole bytes, a page can have the pixels as the framebuffer keeps them. Each driver would choose
    /// something else here, so the layer decides, and does it the same way as Chromium.
    /// </summary>
    private static (uint Format, uint Type) ReadFormatOf(PixelBits bits) => bits switch
    {
        { Green: 6 } => (GL_RGB, GL_UNSIGNED_SHORT_5_6_5),
        { Green: 4 } => (GL_RGBA, GL_UNSIGNED_SHORT_4_4_4_4),
        { Green: 5 } => (GL_RGBA, GL_UNSIGNED_SHORT_5_5_5_1),
        _ => (GL_RGBA, GL_UNSIGNED_BYTE),
    };

    private WebGLValue GetReadFormat(uint name)
    {
        if (GetStatus() != GL_FRAMEBUFFER_COMPLETE)
        {
            Fail(GL_INVALID_OPERATION, "getParameter", "The framebuffer is not complete.");
            return WebGLValue.Null;
        }

        if (!TryGetSource("getParameter", out PixelBits bits))
            return WebGLValue.Null;

        (uint format, uint type) = ReadFormatOf(bits);
        return WebGLValue.From(name == GL_IMPLEMENTATION_COLOR_READ_FORMAT ? format : type);
    }

    /// <summary>Whether reading replaces all bytes, so that it does not matter what they were.</summary>
    private bool IsAllWritten(int x, int y, int width, int height, TexelRows rows)
    {
        (int sourceWidth, int sourceHeight) = SourceSize;
        return rows.Stride == rows.RowLength && x >= 0 && y >= 0 && x + width <= sourceWidth && y + height <= sourceHeight;
    }

    private void ReadPixels(int x, int y, int width, int height, uint type, TexelRows rows, Span<byte> pixels)
    {
        (int sourceWidth, int sourceHeight) = SourceSize;
        int left = Math.Max(x, 0);
        int bottom = Math.Max(y, 0);
        int columns = Math.Min(x + width, sourceWidth) - left;
        int count = Math.Min(y + height, sourceHeight) - bottom;
        if (columns <= 0 || count <= 0)
            return;

        long start = (bottom - (long)y) * rows.Stride;
        if (type == GL_UNSIGNED_BYTE)
        {
            ReadRgba(left, bottom, columns, count, (int)rows.Stride, pixels[(int)(start + ((left - (long)x) * BytesPerPixel))..]);
            return;
        }

        int rowLength = columns * BytesPerPixel;
        byte[] block = ArrayPool<byte>.Shared.Rent(rowLength * count);
        try
        {
            Span<byte> rgba = block.AsSpan(0, rowLength * count);
            rgba.Clear();
            ReadRgba(left, bottom, columns, count, rowLength, rgba);
            for (int row = 0; row < count; row++)
            {
                Span<byte> to = pixels.Slice((int)(start + (row * rows.Stride) + ((left - (long)x) * sizeof(ushort))), columns * sizeof(ushort));
                Texels.Pack(rgba.Slice(row * rowLength, rowLength), type, MemoryMarshal.Cast<byte, ushort>(to));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>Reads pixels that all lie inside of the framebuffer, the bottom row first.</summary>
    /// <param name="stride">How many bytes lie between the beginnings of two rows. A multiple of 4.</param>
    private void ReadRgba(int x, int y, int width, int height, int stride, Span<byte> pixels)
    {
        // Not every driver learns how long the span is. If the callers got this wrong, it would write into
        // memory that belongs to somebody else.
        long end = ((height - 1L) * stride) + (width * (long)BytesPerPixel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, pixels.Length, nameof(pixels));

        bool isResolved = BindForReading();

        // Reading has to wait for the drawing by itself. Still, the Linux presenter has caught Mesa's software
        // driver answering with an older picture. To wait here costs nothing.
        _gl.Finish();
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, stride / BytesPerPixel);
        _gl.ReadPixels(x, y, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pixels[..(int)end]);
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, 0);
        if (isResolved)
            BindCurrentFramebuffer();
    }

    /// <summary>
    /// Several samples for each pixel cannot be read. If the drawing buffer has them, this puts one pixel for
    /// each in its place, and the caller has to bind the page's framebuffer again.
    /// </summary>
    private bool BindForReading()
    {
        if (_state.Framebuffer is not null || _drawingBuffer.Samples == 0)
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
