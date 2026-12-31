using System;
using System.Buffers;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Drawing, and reading what was drawn.
public sealed partial class WebGLContext
{
    private const int BytesPerPixel = 4;

    /// <summary><c>viewport</c></summary>
    public void Viewport(int x, int y, int width, int height)
    {
        if (!Begin())
            return;
        if (width < 0 || height < 0)
            Fail(GL_INVALID_VALUE, "viewport", "The width or the height is negative.");
        else
            _gl.Viewport(x, y, width, height);
    }

    /// <summary><c>clearColor</c>. A value that is no number counts as 0.</summary>
    public void ClearColor(float red, float green, float blue, float alpha)
    {
        if (Begin())
            _gl.ClearColor(OrZero(red), OrZero(green), OrZero(blue), OrZero(alpha));

        static float OrZero(float value) => float.IsNaN(value) ? 0 : value;
    }

    /// <summary><c>clear</c></summary>
    public void Clear(uint mask)
    {
        if (!Begin())
            return;
        if ((mask & ~(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT | GL_STENCIL_BUFFER_BIT)) != 0)
            Fail(GL_INVALID_VALUE, "clear", "The mask has a bit that is none of COLOR_BUFFER_BIT, DEPTH_BUFFER_BIT and STENCIL_BUFFER_BIT.");
        else
            _gl.Clear(mask);
    }

    /// <summary><c>drawArrays</c></summary>
    public void DrawArrays(uint mode, int first, int count)
    {
        if (!Begin() || !CanDraw("drawArrays"))
            return;
        if (first < 0 || count < 0)
            Fail(GL_INVALID_VALUE, "drawArrays", "The first vertex or the number of vertices is negative.");
        else if (mode > GL_TRIANGLE_FAN)
            Fail(GL_INVALID_ENUM, "drawArrays", "There is no such mode.");
        else if (count > 0 && HasVertices((long)first + count - 1, "drawArrays"))
            Draw(mode, first, count);
    }

    private void Draw(uint mode, int first, int count)
    {
        // A shader that sets no colour leaves the pixels alone (6.38). Drivers may write anything then.
        bool writesColor = _program!.Linked!.WritesColor;
        if (!writesColor)
            _gl.ColorMask(false, false, false, false);
        _gl.DrawArrays(mode, first, count);
        if (!writesColor)
            _gl.ColorMask(true, true, true, true);
    }

    /// <summary>Whether there is a program, and a buffer for each attribute that is enabled.</summary>
    private bool CanDraw(string operation)
    {
        if (_program?.Linked is null)
            Fail(GL_INVALID_OPERATION, operation, "No linked program is in use.");
        else if ((_enabledAttributes & ~_suppliedAttributes) != 0)
            Fail(GL_INVALID_OPERATION, operation, "A vertex attribute is enabled but has no buffer.");
        else
            return true;
        return false;
    }

    /// <summary>
    /// Whether every buffer that the program reads has values up to this vertex. WebGL would also allow the
    /// driver to make something up (6.6). Not every driver keeps to its buffers, though.
    /// </summary>
    private bool HasVertices(long last, string operation)
    {
        // Drivers count in 32 bits.
        bool hasAll = last <= int.MaxValue;
        for (uint left = _program!.Linked!.AttributeMask & _enabledAttributes; hasAll && left != 0; left &= left - 1)
        {
            VertexAttribute attribute = _attributes[BitOperations.TrailingZeroCount(left)];
            hasAll = attribute.Offset + (last * attribute.Stride) + attribute.ByteLength <= attribute.Buffer!.ByteLength;
        }

        if (!hasAll)
            Fail(GL_INVALID_OPERATION, operation, "A buffer does not have that many vertices.");
        return hasAll;
    }

    /// <summary>
    /// <c>readPixels</c> into memory of the script. Null is an error. Pixels that lie outside of the drawing
    /// buffer are left out, and the memory keeps there what it has.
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

        if (!CanRead(x, y, width, height, format, type, pixels.ElementType, pixels.ByteLength, out int byteLength) || byteLength == 0)
            return;

        byte[] block = ArrayPool<byte>.Shared.Rent(byteLength);
        try
        {
            // The block still holds what somebody else in the application had in it. If the driver leaves
            // anything out, the script must not get to see that.
            Span<byte> all = block.AsSpan(0, byteLength);
            if (IsInside(x, y, width, height))
                all.Clear();
            else
                pixels.CopyTo(0, all);
            ReadDrawingBuffer(x, y, width, height, all);
            pixels.CopyFrom(0, all);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>
    /// <c>readPixels</c> into bytes. Pixels that lie outside of the drawing buffer are left out, and the span
    /// keeps there what it has.
    /// </summary>
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, Span<byte> pixels)
    {
        if (Begin() && CanRead(x, y, width, height, format, type, WebGLElementType.Uint8, pixels.Length, out int byteLength))
            ReadDrawingBuffer(x, y, width, height, pixels[..byteLength]);
    }

    private bool CanRead(int x, int y, int width, int height, uint format, uint type, WebGLElementType elementType, long available, out int byteLength)
    {
        const string Operation = "readPixels";
        byteLength = 0;
        int channels = format switch
        {
            GL_ALPHA => 1,
            GL_RGB => 3,
            GL_RGBA => 4,
            _ => 0,
        };

        // The other types put a whole pixel into two bytes. Rows of these and of RGB can have a gap between
        // them. That does not matter here, because only RGBA gets through.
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
        else if (width < 0 || height < 0)
            Fail(GL_INVALID_VALUE, Operation, "The width or the height is negative.");
        else if (area > uint.MaxValue / pixelSize)
            Fail(GL_INVALID_VALUE, Operation, "The area is too large.");
        else if (area * pixelSize > available)
            Fail(GL_INVALID_OPERATION, Operation, "The array is too small.");
        else if (format != GL_RGBA || !isBytes)
            Fail(GL_INVALID_OPERATION, Operation, "The drawing buffer can only be read as RGBA with UNSIGNED_BYTE.");
        else if ((long)x + width > int.MaxValue || (long)y + height > int.MaxValue)
            Fail(GL_INVALID_OPERATION, Operation, "The area ends beyond the greatest number.");
        else if (area * pixelSize > Array.MaxLength)
            Fail(GL_OUT_OF_MEMORY, Operation, "The area is too large.");
        else
        {
            byteLength = (int)(area * pixelSize);
            return true;
        }

        return false;
    }

    private bool IsInside(int x, int y, int width, int height) =>
        x >= 0 && y >= 0 && x + width <= _drawingBuffer.Width && y + height <= _drawingBuffer.Height;

    /// <summary>
    /// Reads pixels, the bottom row first. Those outside of the drawing buffer are left out. Drivers do not
    /// promise that.
    /// </summary>
    private void ReadDrawingBuffer(int x, int y, int width, int height, Span<byte> pixels)
    {
        int left = Math.Max(x, 0);
        int bottom = Math.Max(y, 0);
        int right = (int)Math.Min((long)x + width, _drawingBuffer.Width);
        int top = (int)Math.Min((long)y + height, _drawingBuffer.Height);
        if (left >= right || bottom >= top)
            return;

        // Not every driver learns how long the span is. If the callers got this wrong, it would write into
        // memory that belongs to somebody else.
        long start = (((bottom - (long)y) * width) + left - x) * BytesPerPixel;
        long end = (((top - 1 - (long)y) * width) + right - x) * BytesPerPixel;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, pixels.Length, nameof(pixels));

        // Reading has to wait for the drawing by itself. Still, the Linux presenter has caught Mesa's
        // software driver answering with an older picture. To wait here costs nothing.
        _gl.Finish();
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, width);
        _gl.ReadPixels(left, bottom, right - left, top - bottom, GL_RGBA, GL_UNSIGNED_BYTE, pixels[(int)start..(int)end]);
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, 0);
    }

    /// <summary>
    /// Turns premultiplied colours into straight ones. A colour that is brighter than its alpha allows
    /// becomes the brightest one.
    /// </summary>
    private static void DivideByAlpha(Span<byte> rgba)
    {
        for (int i = 0; i < rgba.Length; i += BytesPerPixel)
        {
            int alpha = rgba[i + 3];
            if (alpha == byte.MaxValue)
                continue;
            for (int channel = i; channel < i + 3; channel++)
                rgba[channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(((rgba[channel] * byte.MaxValue) + (alpha / 2)) / alpha, byte.MaxValue);
        }
    }
}
