using System;
using System.Buffers;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Reading what was drawn into a buffer, and into a part of an array.
public sealed partial class WebGL2Context
{
    /// <summary><c>readPixels</c> into a part of an array.</summary>
    /// <param name="targetOffset">The first element that is written.</param>
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, IWebGLClientMemory pixels, ulong targetOffset)
    {
        const string Operation = "readPixels";
        ArgumentNullException.ThrowIfNull(pixels);
        if (Begin() && HasNoPackBuffer(Operation) && TryGetPart(pixels, targetOffset, 0, Operation, out IWebGLClientMemory? part))
            ReadPixels(x, y, width, height, format, type, part);
    }

    /// <summary>
    /// <c>readPixels</c> into the buffer that is bound to <c>PIXEL_PACK_BUFFER</c>. The page does not have to wait for the
    /// pixels then.
    /// </summary>
    /// <param name="offset">Where they begin in the buffer, in bytes.</param>
    public void ReadPixels(int x, int y, int width, int height, uint format, uint type, long offset)
    {
        const string Operation = "readPixels";
        if (!Begin() || !IsByteCount(offset, "offset", Operation))
            return;
        if (_state.PixelPackBuffer is not { } buffer)
        {
            Fail(GL_INVALID_OPERATION, Operation, "No buffer is bound to PIXEL_PACK_BUFFER.");
            return;
        }

        if (!CanRead(x, y, width, height, format, type, elements: null, buffer.ByteLength - offset, out TexelRows rows, out ImageFormat? source) || !CanUse(buffer, Operation))
            return;
        if (offset % TexelLayout.NumberSizeOf(type) != 0)
        {
            Fail(GL_INVALID_OPERATION, Operation, "The offset is no multiple of the size of the type.");
            return;
        }

        if (rows.IsEmpty)
            return;

        (int left, int bottom, int columns, int count) = Clip(x, y, width, height);
        if (columns <= 0 || count <= 0)
            return;

        int pixelSize = TexelLayout.SizeOf(format, type);
        long start = offset + rows.Start + ((bottom - (long)y) * rows.Stride) + ((left - (long)x) * pixelSize);
        if (!IsReadByDriver(format, type, source))
        {
            ReadIntoBuffer(left, bottom, columns, count, format, type, source, buffer, start, rows.Stride);
            return;
        }

        bool isResolved = BindForReading();
        _gl.BindBuffer(GL_PIXEL_PACK_BUFFER, buffer.Name);
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, RowLengthFor(count, rows.Stride, pixelSize));
        _gl.ReadPixelsToBuffer(left, bottom, columns, count, format, type, (nint)start);
        _gl.PixelStorei(GL_PACK_ROW_LENGTH, 0);
        _gl.BindBuffer(GL_PIXEL_PACK_BUFFER, 0);
        if (isResolved)
            BindCurrentFramebuffer();
    }

    /// <summary>Takes the way through memory, because not every driver has the format.</summary>
    private void ReadIntoBuffer(int x, int y, int width, int height, uint format, uint type, ImageFormat source, WebGLBuffer buffer, long start, long stride)
    {
        int rowLength = width * TexelLayout.SizeOf(format, type);
        int step = Math.Clamp(LongestCopy / rowLength, 1, height);
        byte[] block = ArrayPool<byte>.Shared.Rent(step * rowLength);
        try
        {
            for (int first = 0; first < height; first += step)
            {
                int some = Math.Min(step, height - first);
                Span<byte> pixels = block.AsSpan(0, some * rowLength);
                ReadPixels(x, y + first, width, some, format, type, source, new TexelRows(0, rowLength, rowLength, some, 0, 1), pixels);

                // What lies between the rows stays as it is.
                _gl.BindBuffer(GL_COPY_WRITE_BUFFER, buffer.Name);
                if (stride == rowLength)
                    _gl.BufferSubData(GL_COPY_WRITE_BUFFER, (nint)(start + (first * stride)), pixels);
                for (int row = 0; stride != rowLength && row < some; row++)
                    _gl.BufferSubData(GL_COPY_WRITE_BUFFER, (nint)(start + ((first + row) * stride)), pixels.Slice(row * rowLength, rowLength));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }
}
