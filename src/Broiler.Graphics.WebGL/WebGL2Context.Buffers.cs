using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Copying and reading buffers, and the numbered places for them.
public sealed partial class WebGL2Context
{
    /// <summary><c>bufferData</c> with a part of an array.</summary>
    /// <param name="sourceOffset">The first element.</param>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void BufferData(uint target, IWebGLClientMemory data, uint usage, ulong sourceOffset, uint length = 0)
    {
        if (Begin() && TryGetPart(data, sourceOffset, length, "bufferData", out IWebGLClientMemory? part))
            BufferData(target, part, usage);
    }

    /// <summary><c>bufferSubData</c> with a part of an array.</summary>
    /// <param name="sourceOffset">The first element.</param>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void BufferSubData(uint target, long offset, IWebGLClientMemory data, ulong sourceOffset, uint length = 0)
    {
        if (Begin() && TryGetPart(data, sourceOffset, length, "bufferSubData", out IWebGLClientMemory? part))
            BufferSubData(target, offset, part);
    }

    /// <summary><c>copyBufferSubData</c>: from one buffer to another, or to another place in the same one.</summary>
    public void CopyBufferSubData(uint readTarget, uint writeTarget, long readOffset, long writeOffset, long size)
    {
        const string Operation = "copyBufferSubData";
        if (!Begin() || !IsByteCount(readOffset, "read offset", Operation) || !IsByteCount(writeOffset, "write offset", Operation) || !IsByteCount(size, "size", Operation) ||
            !TryGetBuffer(readTarget, Operation, out WebGLBuffer? source) || !TryGetBuffer(writeTarget, Operation, out WebGLBuffer? target) ||
            !CanUse(source, Operation) || !CanUse(target, Operation))
        {
            return;
        }

        if (readOffset + size > source.ByteLength || writeOffset + size > target.ByteLength)
            Fail(GL_INVALID_VALUE, Operation, "The part does not lie within the buffer.");
        else if (source.HoldsIndices != target.HoldsIndices)
            Fail(GL_INVALID_OPERATION, Operation, "Only one of the two buffers holds indices (6.2).");
        else if (source == target && Math.Abs(readOffset - writeOffset) < size)
            Fail(GL_INVALID_VALUE, Operation, "The two parts of the buffer overlap.");
        else if (size > 0)
        {
            _gl.BindBuffer(GL_COPY_READ_BUFFER, source.Name);
            _gl.BindBuffer(GL_COPY_WRITE_BUFFER, target.Name);
            _gl.CopyBufferSubData(GL_COPY_READ_BUFFER, GL_COPY_WRITE_BUFFER, (nint)readOffset, (nint)writeOffset, (nint)size);
            target.Indices?.Copy(source.Indices!, readOffset, writeOffset, size);
        }
    }

    /// <summary><c>getBufferSubData</c>: reads a part of a buffer into memory of the script.</summary>
    /// <param name="targetOffset">The first element that is written.</param>
    /// <param name="length">How many elements, or 0 for all from the first one on.</param>
    public void GetBufferSubData(uint target, long offset, IWebGLClientMemory data, ulong targetOffset = 0, uint length = 0)
    {
        const string Operation = "getBufferSubData";
        ArgumentNullException.ThrowIfNull(data);
        if (!Begin() || !IsByteCount(offset, "offset", Operation) || !TryGetBuffer(target, Operation, out WebGLBuffer? buffer) || !CanUse(buffer, Operation))
            return;
        if (!TryGetPart(data, targetOffset, length, Operation, out IWebGLClientMemory? part))
            return;
        if (part.ByteLength == 0)
            return;
        if (part.ByteLength > buffer.ByteLength - offset)
        {
            // The specification says INVALID_OPERATION, but the tests of Khronos want this one, and browsers do it.
            Fail(GL_INVALID_VALUE, Operation, "The buffer ends before that.");
            return;
        }

        byte[] block = ArrayPool<byte>.Shared.Rent((int)Math.Min(part.ByteLength, LongestCopy));
        try
        {
            for (long done = 0; done < part.ByteLength; done += LongestCopy)
            {
                int size = (int)Math.Min(LongestCopy, part.ByteLength - done);
                ReadBuffer(buffer, offset + done, block, size);
                part.CopyFrom(done, block.AsSpan(0, size));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary><c>bindBufferBase</c>. Null means none.</summary>
    /// <param name="target"><c>UNIFORM_BUFFER</c> or <c>TRANSFORM_FEEDBACK_BUFFER</c></param>
    public void BindBufferBase(uint target, uint index, WebGLBuffer? buffer)
    {
        const string Operation = "bindBufferBase";
        if (!Begin() || !CanBind(buffer, Operation) || !TryGetPlaces(target, Operation, out BufferRange[]? places) || !CanHold(buffer, target, Operation) || !IsPlace(index, places, Operation))
            return;

        Put(new BufferRange(buffer), index, places, target);
        Remember(target, buffer);
        _gl.BindBufferBase(target, index, buffer?.Name ?? 0);
    }

    /// <summary><c>bindBufferRange</c>. Null means none, and then the range does not matter.</summary>
    /// <param name="target"><c>UNIFORM_BUFFER</c> or <c>TRANSFORM_FEEDBACK_BUFFER</c></param>
    public void BindBufferRange(uint target, uint index, WebGLBuffer? buffer, long offset, long size)
    {
        const string Operation = "bindBufferRange";
        if (!Begin() || !CanBind(buffer, Operation) || !IsByteCount(offset, "offset", Operation) || !IsByteCount(size, "size", Operation) ||
            !TryGetPlaces(target, Operation, out BufferRange[]? places) || !CanHold(buffer, target, Operation) || !IsPlace(index, places, Operation))
        {
            return;
        }

        int alignment = target == GL_UNIFORM_BUFFER ? _limits.UniformBufferAlignment : 4;
        if (buffer is not null && size == 0)
            Fail(GL_INVALID_VALUE, Operation, "The size is 0.");
        else if (buffer is not null && offset % alignment != 0)
            Fail(GL_INVALID_VALUE, Operation, $"The offset is no multiple of {alignment}.");
        else if (buffer is not null && target == GL_TRANSFORM_FEEDBACK_BUFFER && size % alignment != 0)
            Fail(GL_INVALID_VALUE, Operation, $"The size is no multiple of {alignment}.");
        else
        {
            Put(buffer is null ? default : new BufferRange(buffer, offset, size), index, places, target);
            Remember(target, buffer);
            if (buffer is null)
                _gl.BindBufferBase(target, index, 0);
            else
                _gl.BindBufferRange(target, index, buffer.Name, (nint)offset, (nint)size);
        }
    }

    /// <summary><c>getIndexedParameter</c>: what is bound to one of the numbered places, and which part of it.</summary>
    public WebGLValue GetIndexedParameter(uint target, uint index)
    {
        const string Operation = "getIndexedParameter";
        if (!Begin())
            return WebGLValue.Null;

        BufferRange[]? places = target switch
        {
            GL_UNIFORM_BUFFER_BINDING or GL_UNIFORM_BUFFER_START or GL_UNIFORM_BUFFER_SIZE => _state.UniformRanges,
            GL_TRANSFORM_FEEDBACK_BUFFER_BINDING or GL_TRANSFORM_FEEDBACK_BUFFER_START or GL_TRANSFORM_FEEDBACK_BUFFER_SIZE => _state.Capture.Buffers,
            _ => null,
        };
        if (places is null)
            return GetDrawBufferParameter(target, index, Operation);
        if (!IsPlace(index, places, Operation))
            return WebGLValue.Null;
        return target switch
        {
            GL_UNIFORM_BUFFER_BINDING or GL_TRANSFORM_FEEDBACK_BUFFER_BINDING => WebGLValue.From(places[index].Buffer),
            GL_UNIFORM_BUFFER_START or GL_TRANSFORM_FEEDBACK_BUFFER_START => WebGLValue.From(places[index].Offset),
            _ => WebGLValue.From(places[index].Size),
        };
    }

    /// <summary>The places for transform feedback belong to an object that can keep a buffer alive. The others do not.</summary>
    private void Put(BufferRange range, uint index, BufferRange[] places, uint target)
    {
        if (target == GL_TRANSFORM_FEEDBACK_BUFFER)
            Exchange(places[index].Buffer, range.Buffer);
        places[index] = range;
    }

    /// <summary>A bound buffer can also be found at the target itself.</summary>
    private void Remember(uint target, WebGLBuffer? buffer)
    {
        Claim(buffer, target);
        if (target == GL_UNIFORM_BUFFER)
            _state.UniformBuffer = buffer;
        else
            _state.TransformFeedbackBuffer = buffer;
    }

    private bool TryGetPlaces(uint target, string operation, [NotNullWhen(true)] out BufferRange[]? places)
    {
        places = target switch
        {
            GL_UNIFORM_BUFFER => _state.UniformRanges,
            GL_TRANSFORM_FEEDBACK_BUFFER => _state.Capture.Buffers,
            _ => null,
        };
        if (places is null)
        {
            Fail(GL_INVALID_ENUM, operation, "The target is neither UNIFORM_BUFFER nor TRANSFORM_FEEDBACK_BUFFER.");
            return false;
        }

        if (target != GL_TRANSFORM_FEEDBACK_BUFFER || !_state.Capture.IsActive)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "Transform feedback is active.");
        return false;
    }

    private bool IsPlace(uint index, BufferRange[] places, string operation)
    {
        if (index < (uint)places.Length)
            return true;

        Fail(GL_INVALID_VALUE, operation, "There are not that many places for buffers.");
        return false;
    }

    /// <summary>Whether a number of bytes makes sense. No buffer is longer than 32 bits with a sign can say.</summary>
    private bool IsByteCount(long value, string what, string operation)
    {
        if (value is >= 0 and <= int.MaxValue)
            return true;

        Fail(value < 0 ? GL_INVALID_VALUE : GL_INVALID_OPERATION, operation, value < 0 ? $"The {what} is negative." : $"No buffer is large enough for the {what}.");
        return false;
    }

    private bool TryGetPart(IWebGLClientMemory data, ulong offset, uint length, string operation, [NotNullWhen(true)] out IWebGLClientMemory? part)
    {
        ArgumentNullException.ThrowIfNull(data);
        part = ClientPart.Of(data, offset, length);
        if (part is not null)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The array does not have that many elements.");
        return false;
    }

    /// <summary>Copies bytes out of a buffer. This waits until the graphics card has written all of them.</summary>
    private void ReadBuffer(WebGLBuffer buffer, long offset, byte[] target, int size)
    {
        if (size == 0)
            return;

        _gl.BindBuffer(GL_COPY_READ_BUFFER, buffer.Name);
        nint from = _gl.MapBufferRange(GL_COPY_READ_BUFFER, (nint)offset, size, GL_MAP_READ_BIT);
        if (from == 0)
        {
            // There was no memory for it. The script must not get to see what was in the block before.
            target.AsSpan(0, size).Clear();
            return;
        }

        Marshal.Copy(from, target, 0, size);
        _gl.UnmapBuffer(GL_COPY_READ_BUFFER);
    }
}
