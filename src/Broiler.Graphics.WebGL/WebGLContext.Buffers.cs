using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Buffers.
public partial class WebGLContext
{
    /// <summary>More than this is copied in several steps, so that a block of managed memory can hold it.</summary>
    private protected const int LongestCopy = 64 << 20;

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
        if (!IsBufferTarget(target, Operation) || !CanHold(buffer, target, Operation))
            return;

        Claim(buffer, target);
        switch (target)
        {
            case GL_ARRAY_BUFFER:
                _state.ArrayBuffer = buffer;
                break;
            case GL_ELEMENT_ARRAY_BUFFER:
                Exchange(_state.VertexArray.Indices, buffer);
                _state.VertexArray.Indices = buffer;
                break;
            case GL_COPY_READ_BUFFER:
                _state.CopyReadBuffer = buffer;
                return;
            case GL_COPY_WRITE_BUFFER:
                _state.CopyWriteBuffer = buffer;
                return;
            case GL_PIXEL_PACK_BUFFER:
                _state.PixelPackBuffer = buffer;
                return;
            case GL_PIXEL_UNPACK_BUFFER:
                _state.PixelUnpackBuffer = buffer;
                return;
            case GL_UNIFORM_BUFFER:
                _state.UniformBuffer = buffer;
                return;
            default:
                _state.TransformFeedbackBuffer = buffer;
                return;
        }

        _gl.BindBuffer(target, buffer?.Name ?? 0);
    }

    /// <summary><c>bufferData</c> with a size. All bytes are zero.</summary>
    public void BufferData(uint target, long size, uint usage)
    {
        const string Operation = "bufferData";
        if (!Begin() || !TryGetBuffer(target, Operation, out WebGLBuffer? buffer) || !CanUse(buffer, Operation) || !IsUsage(usage, Operation))
            return;
        if (size < 0)
        {
            Fail(GL_INVALID_VALUE, Operation, "The size is negative.");
            return;
        }

        if (!Reserve(target, buffer, size, usage))
            return;
        uint driverTarget = Reach(target, buffer);
        for (long done = 0; done < size; done += s_zeros.Length)
            _gl.BufferSubData(driverTarget, (nint)done, s_zeros.AsSpan(0, (int)Math.Min(s_zeros.Length, size - done)));
        buffer.ByteLength = size;
    }

    /// <summary><c>bufferData</c> with bytes.</summary>
    public void BufferData(uint target, ReadOnlySpan<byte> data, uint usage)
    {
        const string Operation = "bufferData";
        if (Begin() && TryGetBuffer(target, Operation, out WebGLBuffer? buffer) && CanUse(buffer, Operation) && IsUsage(usage, Operation))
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

        if (!TryGetBuffer(target, Operation, out WebGLBuffer? buffer) || !CanUse(buffer, Operation) || !IsUsage(usage, Operation))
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

        _gl.BufferSubData(Reach(target, buffer), (nint)offset, data);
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

    private bool IsBufferTarget(uint target, string operation)
    {
        if (target is GL_ARRAY_BUFFER or GL_ELEMENT_ARRAY_BUFFER || (IsWebGL2 && target is GL_COPY_READ_BUFFER or GL_COPY_WRITE_BUFFER or
            GL_PIXEL_PACK_BUFFER or GL_PIXEL_UNPACK_BUFFER or GL_UNIFORM_BUFFER or GL_TRANSFORM_FEEDBACK_BUFFER))
        {
            return true;
        }

        Fail(GL_INVALID_ENUM, operation, "There is no such target for buffers.");
        return false;
    }

    /// <summary>
    /// Whether a buffer may be bound to a target. The first one decides for its whole life whether it holds indices. Only the
    /// targets for copies take both kinds.
    /// </summary>
    private protected bool CanHold(WebGLBuffer? buffer, uint target, string operation)
    {
        if (buffer is not { WasBound: true } || buffer.HoldsIndices == (target == GL_ELEMENT_ARRAY_BUFFER) || target is GL_COPY_READ_BUFFER or GL_COPY_WRITE_BUFFER)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A buffer with indices cannot hold anything else, and the other way round.");
        return false;
    }

    /// <summary>A buffer is bound now. If that is the first time, its kind is settled.</summary>
    private protected static void Claim(WebGLBuffer? buffer, uint target)
    {
        if (buffer is not { WasBound: false })
            return;

        buffer.WasBound = true;
        buffer.HoldsIndices = target == GL_ELEMENT_ARRAY_BUFFER;
    }

    /// <summary>The buffer that is bound to a target. The caller has checked that there is such a target.</summary>
    private WebGLBuffer? BufferAt(uint target) => target switch
    {
        GL_ARRAY_BUFFER => _state.ArrayBuffer,
        GL_ELEMENT_ARRAY_BUFFER => _state.VertexArray.Indices,
        GL_COPY_READ_BUFFER => _state.CopyReadBuffer,
        GL_COPY_WRITE_BUFFER => _state.CopyWriteBuffer,
        GL_PIXEL_PACK_BUFFER => _state.PixelPackBuffer,
        GL_PIXEL_UNPACK_BUFFER => _state.PixelUnpackBuffer,
        GL_UNIFORM_BUFFER => _state.UniformBuffer,
        _ => _state.TransformFeedbackBuffer,
    };

    private protected bool TryGetBuffer(uint target, string operation, [NotNullWhen(true)] out WebGLBuffer? buffer)
    {
        buffer = null;
        if (!IsBufferTarget(target, operation))
            return false;

        buffer = BufferAt(target);
        if (buffer is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "No buffer is bound to the target.");
        return false;
    }

    /// <summary>
    /// The target at which the driver has a buffer. Of the ones that WebGL 2 adds, it knows nothing, because a pixel buffer that
    /// stays bound would change what other commands do.
    /// </summary>
    private uint Reach(uint target, WebGLBuffer buffer)
    {
        if (target is GL_ARRAY_BUFFER or GL_ELEMENT_ARRAY_BUFFER)
            return target;

        _gl.BindBuffer(GL_COPY_WRITE_BUFFER, buffer.Name);
        return GL_COPY_WRITE_BUFFER;
    }

    private bool IsUsage(uint usage, string operation)
    {
        if (usage is GL_STREAM_DRAW or GL_STATIC_DRAW or GL_DYNAMIC_DRAW || (IsWebGL2 && usage is GL_STREAM_READ or GL_STREAM_COPY or
            GL_STATIC_READ or GL_STATIC_COPY or GL_DYNAMIC_READ or GL_DYNAMIC_COPY))
        {
            return true;
        }

        Fail(GL_INVALID_ENUM, operation, "There is no such usage.");
        return false;
    }

    private bool CanWrite(uint target, long offset, long size, [NotNullWhen(true)] out WebGLBuffer? buffer)
    {
        const string Operation = "bufferSubData";
        if (!TryGetBuffer(target, Operation, out buffer) || !CanUse(buffer, Operation, touches: size > 0))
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

        uint driverTarget = Reach(target, buffer);
        KeepDriverErrors();
        _gl.BufferData(driverTarget, data, usage);
        if (!IsStored(buffer, data.Length, usage))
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

        uint driverTarget = Reach(target, buffer);
        KeepDriverErrors();
        _gl.BufferData(driverTarget, (nint)size, usage);
        return IsStored(buffer, size, usage);
    }

    /// <summary>Notes what a buffer has now. Without memory, it has nothing at all.</summary>
    private bool IsStored(WebGLBuffer buffer, long size, uint usage)
    {
        buffer.ByteLength = 0;
        if (!HasMemory("bufferData"))
        {
            Refund(buffer);
            return false;
        }

        buffer.Usage = usage;
        if (_device.ChecksIndices && buffer.HoldsIndices)
        {
            buffer.Indices ??= new IndexData(restarts: IsWebGL2);
            buffer.Indices.Reset(size);
        }

        return true;
    }

    private void CopyToBuffer(uint target, WebGLBuffer buffer, long offset, IWebGLClientMemory data)
    {
        long size = data.ByteLength;
        uint driverTarget = Reach(target, buffer);
        byte[] block = ArrayPool<byte>.Shared.Rent((int)Math.Min(size, LongestCopy));
        try
        {
            for (long done = 0; done < size; done += LongestCopy)
            {
                Span<byte> part = block.AsSpan(0, (int)Math.Min(LongestCopy, size - done));
                data.CopyTo(done, part);
                _gl.BufferSubData(driverTarget, (nint)(offset + done), part);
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
    private protected bool HasMemory(string operation)
    {
        if (_gl.GetError() == GL_NO_ERROR)
            return true;

        Fail(GL_OUT_OF_MEMORY, operation, "The graphics driver has no memory left.");
        return false;
    }
}
