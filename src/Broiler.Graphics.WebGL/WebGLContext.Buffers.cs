using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Buffers, and the vertices in them.
public sealed partial class WebGLContext
{
    /// <summary>More than this is copied in several steps, so that a block of managed memory can hold it.</summary>
    private const int LongestCopy = 64 << 20;

    /// <summary>
    /// The driver would have to say no to more than this, and Mesa's software driver might try instead.
    /// </summary>
    private const long LargestBuffer = int.MaxValue;

    private static readonly byte[] s_zeros = new byte[1 << 20];

    private readonly VertexAttribute[] _attributes;
    private WebGLBuffer? _arrayBuffer;
    private WebGLBuffer? _elementArrayBuffer;

    /// <summary>The attributes that are enabled, one bit for each number.</summary>
    private uint _enabledAttributes;

    /// <summary>The attributes that have a buffer, one bit for each number.</summary>
    private uint _suppliedAttributes;

    /// <summary>Where an attribute finds its values.</summary>
    /// <param name="Buffer">The buffer that was bound when the page called <c>vertexAttribPointer</c>.</param>
    /// <param name="Offset">Where the value for the first vertex starts.</param>
    /// <param name="Stride">How far it is from one vertex to the next.</param>
    /// <param name="ByteLength">How long one value is.</param>
    private readonly record struct VertexAttribute(WebGLBuffer? Buffer, long Offset, int Stride, int ByteLength);

    /// <summary><c>createBuffer</c></summary>
    public WebGLBuffer CreateBuffer()
    {
        Span<uint> name = [0];
        if (Begin())
            _gl.GenBuffers(name);
        return new WebGLBuffer(this, name[0]);
    }

    /// <summary><c>bindBuffer</c>. Null means none.</summary>
    public void BindBuffer(uint target, WebGLBuffer? buffer)
    {
        if (!Begin() || (buffer is not null && !Owns(buffer, "bindBuffer")))
            return;
        if (target is not (GL_ARRAY_BUFFER or GL_ELEMENT_ARRAY_BUFFER))
        {
            Fail(GL_INVALID_ENUM, "bindBuffer", "The target is neither ARRAY_BUFFER nor ELEMENT_ARRAY_BUFFER.");
            return;
        }

        if (buffer is not null)
        {
            if (buffer.Target != 0 && buffer.Target != target)
            {
                Fail(GL_INVALID_OPERATION, "bindBuffer", "A buffer for vertices cannot hold indices, and the other way round.");
                return;
            }

            buffer.Target = target;
        }

        if (target == GL_ARRAY_BUFFER)
            _arrayBuffer = buffer;
        else
            _elementArrayBuffer = buffer;
        _gl.BindBuffer(target, buffer?.Name ?? 0);
    }

    /// <summary><c>bufferData</c> with a size. All bytes are zero.</summary>
    public void BufferData(uint target, long size, uint usage)
    {
        if (!Begin() || !TryGetBuffer(target, usage, out WebGLBuffer? buffer))
            return;
        if (size < 0)
        {
            Fail(GL_INVALID_VALUE, "bufferData", "The size is negative.");
            return;
        }

        if (size <= s_zeros.Length)
        {
            Store(target, buffer, s_zeros.AsSpan(0, (int)size), usage);
            return;
        }

        if (!Reserve(target, buffer, size, usage))
            return;
        for (long done = 0; done < size; done += s_zeros.Length)
            _gl.BufferSubData(target, (nint)done, s_zeros.AsSpan(0, (int)Math.Min(s_zeros.Length, size - done)));
        buffer.ByteLength = size;
    }

    /// <summary><c>bufferData</c> with bytes</summary>
    public void BufferData(uint target, ReadOnlySpan<byte> data, uint usage)
    {
        if (Begin() && TryGetBuffer(target, usage, out WebGLBuffer? buffer))
            Store(target, buffer, data, usage);
    }

    /// <summary><c>bufferData</c> with memory of the script. Null is an error.</summary>
    public void BufferData(uint target, IWebGLClientMemory? data, uint usage)
    {
        if (!Begin())
            return;
        if (data is null)
        {
            Fail(GL_INVALID_VALUE, "bufferData", "There is no data.");
            return;
        }

        if (!TryGetBuffer(target, usage, out WebGLBuffer? buffer))
            return;

        long size = data.ByteLength;
        byte[] block = ArrayPool<byte>.Shared.Rent((int)Math.Min(size, LongestCopy));
        try
        {
            if (size <= LongestCopy)
            {
                Span<byte> all = block.AsSpan(0, (int)size);
                data.CopyTo(0, all);
                Store(target, buffer, all, usage);
                return;
            }

            if (!Reserve(target, buffer, size, usage))
                return;
            for (long done = 0; done < size; done += LongestCopy)
            {
                Span<byte> part = block.AsSpan(0, (int)Math.Min(LongestCopy, size - done));
                data.CopyTo(done, part);
                _gl.BufferSubData(target, (nint)done, part);
            }

            buffer.ByteLength = size;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    private bool TryGetBuffer(uint target, uint usage, [NotNullWhen(true)] out WebGLBuffer? buffer)
    {
        buffer = target switch
        {
            GL_ARRAY_BUFFER => _arrayBuffer,
            GL_ELEMENT_ARRAY_BUFFER => _elementArrayBuffer,
            _ => null,
        };
        if (target is not (GL_ARRAY_BUFFER or GL_ELEMENT_ARRAY_BUFFER))
            Fail(GL_INVALID_ENUM, "bufferData", "The target is neither ARRAY_BUFFER nor ELEMENT_ARRAY_BUFFER.");
        else if (buffer is null)
            Fail(GL_INVALID_OPERATION, "bufferData", "No buffer is bound to the target.");
        else if (usage is not (GL_STREAM_DRAW or GL_STATIC_DRAW or GL_DYNAMIC_DRAW))
            Fail(GL_INVALID_ENUM, "bufferData", "The usage is none of STREAM_DRAW, STATIC_DRAW and DYNAMIC_DRAW.");
        else
            return true;
        return false;
    }

    /// <summary>Gives a buffer new memory with this content.</summary>
    private void Store(uint target, WebGLBuffer buffer, ReadOnlySpan<byte> data, uint usage)
    {
        KeepDriverErrors();
        _gl.BufferData(target, data, usage);
        buffer.ByteLength = HasMemory() ? data.Length : 0;
    }

    /// <summary>
    /// Gives a buffer new memory. It holds what somebody else has left there, so the buffer counts as empty
    /// until the caller has filled it. The checks before drawing go by that.
    /// </summary>
    private bool Reserve(uint target, WebGLBuffer buffer, long size, uint usage)
    {
        if (size > LargestBuffer)
        {
            Fail(GL_OUT_OF_MEMORY, "bufferData", "No buffer can be that large.");
            return false;
        }

        KeepDriverErrors();
        buffer.ByteLength = 0;
        _gl.BufferData(target, (nint)size, usage);
        return HasMemory();
    }

    /// <summary>Whether the driver has found memory for the last <c>glBufferData</c>.</summary>
    private bool HasMemory()
    {
        if (_gl.GetError() == GL_NO_ERROR)
            return true;

        Fail(GL_OUT_OF_MEMORY, "bufferData", "The graphics driver has no memory left.");
        return false;
    }

    /// <summary><c>enableVertexAttribArray</c></summary>
    public void EnableVertexAttribArray(uint index)
    {
        if (!Begin() || !IsAttribute(index, "enableVertexAttribArray"))
            return;

        _enabledAttributes |= 1u << (int)index;
        _gl.EnableVertexAttribArray(index);
    }

    /// <summary>
    /// <c>vertexAttribPointer</c>. The values come from the buffer that is bound to <c>ARRAY_BUFFER</c> now.
    /// </summary>
    public void VertexAttribPointer(uint index, int size, uint type, bool normalized, int stride, long offset)
    {
        const string Operation = "vertexAttribPointer";
        if (!Begin() || !IsAttribute(index, Operation))
            return;

        int typeSize = type switch
        {
            GL_BYTE or GL_UNSIGNED_BYTE => 1,
            GL_SHORT or GL_UNSIGNED_SHORT => 2,
            GL_FLOAT => 4,
            _ => 0,
        };
        if (offset < 0)
            Fail(GL_INVALID_VALUE, Operation, "The offset is negative.");
        else if (offset > int.MaxValue)
            Fail(GL_INVALID_OPERATION, Operation, "No buffer is large enough for the offset.");
        else if (_arrayBuffer is null && offset != 0)
            Fail(GL_INVALID_OPERATION, Operation, "There is an offset, but no buffer is bound to ARRAY_BUFFER.");
        else if (typeSize == 0)
            Fail(GL_INVALID_ENUM, Operation, "The type is none of BYTE, UNSIGNED_BYTE, SHORT, UNSIGNED_SHORT and FLOAT.");
        else if (size is < 1 or > 4)
            Fail(GL_INVALID_VALUE, Operation, "The size is not 1, 2, 3 or 4.");
        else if (stride is < 0 or > 255)
            Fail(GL_INVALID_VALUE, Operation, "The stride is negative or greater than 255.");
        else if (stride % typeSize != 0 || offset % typeSize != 0)
            Fail(GL_INVALID_OPERATION, Operation, "The stride and the offset have to be multiples of the size of the type.");
        else
        {
            int byteLength = size * typeSize;
            _attributes[index] = new VertexAttribute(_arrayBuffer, offset, stride == 0 ? byteLength : stride, byteLength);
            uint bit = 1u << (int)index;
            _suppliedAttributes = _arrayBuffer is null ? _suppliedAttributes & ~bit : _suppliedAttributes | bit;
            _gl.VertexAttribPointer(index, size, type, normalized, stride, (nint)offset);
        }
    }

    private bool IsAttribute(uint index, string operation)
    {
        if (index < (uint)_attributes.Length)
            return true;

        Fail(GL_INVALID_VALUE, operation, "There are not that many vertex attributes.");
        return false;
    }
}
