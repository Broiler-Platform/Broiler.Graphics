using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Buffers for vertices and indices.
public sealed partial class WebGLContext
{
    /// <summary>More than this is copied in several steps, so that a block of managed memory can hold it.</summary>
    private const int LongestCopy = 64 << 20;

    /// <summary>
    /// The driver would have to say no to more than this, and Mesa's software driver might try instead. A copy of
    /// the indices has to fit into an array, too.
    /// </summary>
    private static readonly long s_largestBuffer = Array.MaxLength;

    private static readonly byte[] s_zeros = new byte[1 << 20];

    /// <summary><c>bindBuffer</c>. Null means none.</summary>
    public void BindBuffer(uint target, WebGLBuffer? buffer)
    {
        const string Operation = "bindBuffer";
        if (!Begin() || !CanBind(buffer, Operation))
            return;
        if (target is not (GL_ARRAY_BUFFER or GL_ELEMENT_ARRAY_BUFFER))
        {
            Fail(GL_INVALID_ENUM, Operation, "The target is neither ARRAY_BUFFER nor ELEMENT_ARRAY_BUFFER.");
            return;
        }

        if (buffer is not null)
        {
            if (buffer.WasBound && buffer.Target != target)
            {
                Fail(GL_INVALID_OPERATION, Operation, "A buffer for vertices cannot hold indices, and the other way round.");
                return;
            }

            buffer.WasBound = true;
            buffer.Target = target;
        }

        if (target == GL_ARRAY_BUFFER)
            _state.ArrayBuffer = buffer;
        else
            _state.VertexArray.Indices = buffer;
        _gl.BindBuffer(target, buffer?.Name ?? 0);
    }

    /// <summary><c>bufferData</c> with a size. All bytes are zero.</summary>
    public void BufferData(uint target, long size, uint usage)
    {
        const string Operation = "bufferData";
        if (!Begin() || !TryGetBuffer(target, Operation, out WebGLBuffer? buffer) || !IsUsage(usage, Operation))
            return;
        if (size < 0)
        {
            Fail(GL_INVALID_VALUE, Operation, "The size is negative.");
            return;
        }

        if (!Reserve(target, buffer, size, usage))
            return;
        for (long done = 0; done < size; done += s_zeros.Length)
            _gl.BufferSubData(target, (nint)done, s_zeros.AsSpan(0, (int)Math.Min(s_zeros.Length, size - done)));
        buffer.ByteLength = size;
    }

    /// <summary><c>bufferData</c> with bytes.</summary>
    public void BufferData(uint target, ReadOnlySpan<byte> data, uint usage)
    {
        const string Operation = "bufferData";
        if (Begin() && TryGetBuffer(target, Operation, out WebGLBuffer? buffer) && IsUsage(usage, Operation))
            Store(target, buffer, data, usage);
    }

    /// <summary><c>bufferData</c> with memory of the script. Null is an error.</summary>
    public void BufferData(uint target, IWebGLClientMemory? data, uint usage)
    {
        const string Operation = "bufferData";
        if (!Begin())
            return;
        if (data is null)
        {
            Fail(GL_INVALID_VALUE, Operation, "There is no data.");
            return;
        }

        if (!TryGetBuffer(target, Operation, out WebGLBuffer? buffer) || !IsUsage(usage, Operation))
            return;

        long size = data.ByteLength;
        if (size > LongestCopy)
        {
            if (Reserve(target, buffer, size, usage))
            {
                CopyToBuffer(target, buffer, 0, data);
                buffer.ByteLength = size;
            }

            return;
        }

        byte[] block = ArrayPool<byte>.Shared.Rent((int)size);
        try
        {
            Span<byte> all = block.AsSpan(0, (int)size);
            data.CopyTo(0, all);
            Store(target, buffer, all, usage);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary><c>bufferSubData</c> with bytes.</summary>
    public void BufferSubData(uint target, long offset, ReadOnlySpan<byte> data)
    {
        if (!Begin() || !CanWrite(target, offset, data.Length, out WebGLBuffer? buffer))
            return;

        _gl.BufferSubData(target, (nint)offset, data);
        buffer.Indices?.Write(offset, data);
    }

    /// <summary><c>bufferSubData</c> with memory of the script.</summary>
    public void BufferSubData(uint target, long offset, IWebGLClientMemory data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Begin() && CanWrite(target, offset, data.ByteLength, out WebGLBuffer? buffer))
            CopyToBuffer(target, buffer, offset, data);
    }

    /// <summary><c>getBufferParameter</c>: <c>BUFFER_SIZE</c> or <c>BUFFER_USAGE</c>.</summary>
    public WebGLValue GetBufferParameter(uint target, uint name)
    {
        const string Operation = "getBufferParameter";
        if (!Begin())
            return WebGLValue.Null;
        if (name is not (GL_BUFFER_SIZE or GL_BUFFER_USAGE))
        {
            Fail(GL_INVALID_ENUM, Operation, "Buffers have no such parameter.");
            return WebGLValue.Null;
        }

        if (!TryGetBuffer(target, Operation, out WebGLBuffer? buffer))
            return WebGLValue.Null;
        return WebGLValue.From(name == GL_BUFFER_SIZE ? buffer.ByteLength : buffer.Usage);
    }

    private bool TryGetBuffer(uint target, string operation, [NotNullWhen(true)] out WebGLBuffer? buffer)
    {
        buffer = target switch
        {
            GL_ARRAY_BUFFER => _state.ArrayBuffer,
            GL_ELEMENT_ARRAY_BUFFER => _state.VertexArray.Indices,
            _ => null,
        };
        if (target is not (GL_ARRAY_BUFFER or GL_ELEMENT_ARRAY_BUFFER))
            Fail(GL_INVALID_ENUM, operation, "The target is neither ARRAY_BUFFER nor ELEMENT_ARRAY_BUFFER.");
        else if (buffer is null)
            Fail(GL_INVALID_OPERATION, operation, "No buffer is bound to the target.");
        else
            return true;
        return false;
    }

    private bool IsUsage(uint usage, string operation)
    {
        if (usage is GL_STREAM_DRAW or GL_STATIC_DRAW or GL_DYNAMIC_DRAW)
            return true;

        Fail(GL_INVALID_ENUM, operation, "The usage is none of STREAM_DRAW, STATIC_DRAW and DYNAMIC_DRAW.");
        return false;
    }

    private bool CanWrite(uint target, long offset, long size, [NotNullWhen(true)] out WebGLBuffer? buffer)
    {
        const string Operation = "bufferSubData";
        if (!TryGetBuffer(target, Operation, out buffer))
            return false;
        if (offset < 0)
            Fail(GL_INVALID_VALUE, Operation, "The offset is negative.");
        else if (offset > int.MaxValue)
            Fail(GL_INVALID_OPERATION, Operation, "No buffer is large enough for the offset.");
        else if (offset > buffer.ByteLength - size)
            Fail(GL_INVALID_VALUE, Operation, "The data ends beyond the end of the buffer.");
        else
            return true;
        return false;
    }

    /// <summary>Gives a buffer new memory with this content.</summary>
    private void Store(uint target, WebGLBuffer buffer, ReadOnlySpan<byte> data, uint usage)
    {
        if (!TryCharge(buffer, data.Length, "bufferData"))
            return;

        KeepDriverErrors();
        _gl.BufferData(target, data, usage);
        if (!IsStored(target, buffer, data.Length, usage))
            return;

        buffer.ByteLength = data.Length;
        buffer.Indices?.Write(0, data);
    }

    /// <summary>
    /// Gives a buffer new memory. It holds what somebody else has left there, so the buffer counts as empty
    /// until the caller has filled it. The checks before drawing go by that.
    /// </summary>
    private bool Reserve(uint target, WebGLBuffer buffer, long size, uint usage)
    {
        const string Operation = "bufferData";
        if (size > s_largestBuffer)
        {
            Fail(GL_OUT_OF_MEMORY, Operation, "No buffer can be that large.");
            return false;
        }

        if (!TryCharge(buffer, size, Operation))
            return false;

        KeepDriverErrors();
        _gl.BufferData(target, (nint)size, usage);
        return IsStored(target, buffer, size, usage);
    }

    /// <summary>Notes what a buffer has now. Without memory, it has nothing at all.</summary>
    private bool IsStored(uint target, WebGLBuffer buffer, long size, uint usage)
    {
        buffer.ByteLength = 0;
        if (!HasMemory("bufferData"))
        {
            Refund(buffer);
            return false;
        }

        buffer.Usage = usage;
        if (!_device.IsRobust && target == GL_ELEMENT_ARRAY_BUFFER)
        {
            buffer.Indices ??= new IndexData();
            buffer.Indices.Reset(size);
        }

        return true;
    }

    private void CopyToBuffer(uint target, WebGLBuffer buffer, long offset, IWebGLClientMemory data)
    {
        long size = data.ByteLength;
        byte[] block = ArrayPool<byte>.Shared.Rent((int)Math.Min(size, LongestCopy));
        try
        {
            for (long done = 0; done < size; done += LongestCopy)
            {
                Span<byte> part = block.AsSpan(0, (int)Math.Min(LongestCopy, size - done));
                data.CopyTo(done, part);
                _gl.BufferSubData(target, (nint)(offset + done), part);
                buffer.Indices?.Write(offset + done, part);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>
    /// Whether the driver has found memory for what it was asked for last. The caller has taken over all
    /// errors from before.
    /// </summary>
    private bool HasMemory(string operation)
    {
        if (_gl.GetError() == GL_NO_ERROR)
            return true;

        Fail(GL_OUT_OF_MEMORY, operation, "The graphics driver has no memory left.");
        return false;
    }
}
