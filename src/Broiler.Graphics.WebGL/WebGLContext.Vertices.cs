using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Vertex attributes.
public sealed partial class WebGLContext
{
    /// <summary><c>enableVertexAttribArray</c></summary>
    public void EnableVertexAttribArray(uint index)
    {
        if (!Begin() || !IsAttribute(index, "enableVertexAttribArray"))
            return;

        _state.VertexArray.Enabled |= 1u << (int)index;
        _gl.EnableVertexAttribArray(index);
    }

    /// <summary><c>disableVertexAttribArray</c>. All vertices then get the current value of the attribute.</summary>
    public void DisableVertexAttribArray(uint index)
    {
        if (!Begin() || !IsAttribute(index, "disableVertexAttribArray"))
            return;

        _state.VertexArray.Enabled &= ~(1u << (int)index);
        _gl.DisableVertexAttribArray(index);
    }

    /// <summary>
    /// <c>vertexAttribPointer</c>. The values come from the buffer that is bound to <c>ARRAY_BUFFER</c> now.
    /// </summary>
    public void VertexAttribPointer(uint index, int size, uint type, bool normalized, int stride, long offset)
    {
        const string Operation = "vertexAttribPointer";
        if (!Begin() || !IsAttribute(index, Operation))
            return;

        int typeSize = VertexAttribute.SizeOf(type);
        if (offset < 0)
            Fail(GL_INVALID_VALUE, Operation, "The offset is negative.");
        else if (offset > int.MaxValue)
            Fail(GL_INVALID_OPERATION, Operation, "No buffer is large enough for the offset.");
        else if (_state.ArrayBuffer is null && offset != 0)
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
            _state.VertexArray.Set(index, new VertexAttribute
            {
                Buffer = _state.ArrayBuffer,
                Size = size,
                Type = type,
                IsNormalized = normalized,
                Stride = stride,
                Offset = offset,
                Divisor = _state.VertexArray.Attributes[index].Divisor,
            });
            _gl.VertexAttribPointer(index, size, type, normalized, stride, (nint)offset);
        }
    }

    /// <summary><c>vertexAttrib1f</c></summary>
    public void VertexAttrib1f(uint index, float x) => SetAttribute(index, "vertexAttrib1f", x);

    /// <summary><c>vertexAttrib2f</c></summary>
    public void VertexAttrib2f(uint index, float x, float y) => SetAttribute(index, "vertexAttrib2f", x, y);

    /// <summary><c>vertexAttrib3f</c></summary>
    public void VertexAttrib3f(uint index, float x, float y, float z) => SetAttribute(index, "vertexAttrib3f", x, y, z);

    /// <summary><c>vertexAttrib4f</c></summary>
    public void VertexAttrib4f(uint index, float x, float y, float z, float w) => SetAttribute(index, "vertexAttrib4f", x, y, z, w);

    /// <summary><c>vertexAttrib1fv</c>. Only the first number counts.</summary>
    public void VertexAttrib1fv(uint index, ReadOnlySpan<float> values) => SetAttribute(index, "vertexAttrib1fv", values, 1);

    /// <summary><c>vertexAttrib2fv</c>. Only the first two numbers count.</summary>
    public void VertexAttrib2fv(uint index, ReadOnlySpan<float> values) => SetAttribute(index, "vertexAttrib2fv", values, 2);

    /// <summary><c>vertexAttrib3fv</c>. Only the first three numbers count.</summary>
    public void VertexAttrib3fv(uint index, ReadOnlySpan<float> values) => SetAttribute(index, "vertexAttrib3fv", values, 3);

    /// <summary><c>vertexAttrib4fv</c>. Only the first four numbers count.</summary>
    public void VertexAttrib4fv(uint index, ReadOnlySpan<float> values) => SetAttribute(index, "vertexAttrib4fv", values, 4);

    /// <summary><c>getVertexAttrib</c></summary>
    public WebGLValue GetVertexAttrib(uint index, uint name)
    {
        const string Operation = "getVertexAttrib";
        if (!Begin() || !IsAttribute(index, Operation))
            return WebGLValue.Null;

        VertexAttribute attribute = _state.VertexArray.Attributes[index];
        switch (name)
        {
            case GL_VERTEX_ATTRIB_ARRAY_BUFFER_BINDING:
                return WebGLValue.From(attribute.Buffer);
            case GL_VERTEX_ATTRIB_ARRAY_ENABLED:
                return WebGLValue.From((_state.VertexArray.Enabled & (1u << (int)index)) != 0);
            case GL_VERTEX_ATTRIB_ARRAY_SIZE:
                return WebGLValue.From(attribute.Size);
            case GL_VERTEX_ATTRIB_ARRAY_STRIDE:
                return WebGLValue.From(attribute.Stride);
            case GL_VERTEX_ATTRIB_ARRAY_TYPE:
                return WebGLValue.From(attribute.Type);
            case GL_VERTEX_ATTRIB_ARRAY_NORMALIZED:
                return WebGLValue.From(attribute.IsNormalized);
            case GL_CURRENT_VERTEX_ATTRIB:
                return WebGLValue.List(_state.CurrentAttributes.AsSpan((int)index * 4, 4));
            case GL_VERTEX_ATTRIB_ARRAY_DIVISOR when Has(WebGLExtensions.InstancedArrays):
                return WebGLValue.From(attribute.Divisor);
            default:
                Fail(GL_INVALID_ENUM, Operation, "Vertex attributes have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>getVertexAttribOffset</c>, for <c>VERTEX_ATTRIB_ARRAY_POINTER</c>.</summary>
    public long GetVertexAttribOffset(uint index, uint name)
    {
        const string Operation = "getVertexAttribOffset";
        if (!Begin() || !IsAttribute(index, Operation))
            return 0;
        if (name == GL_VERTEX_ATTRIB_ARRAY_POINTER)
            return _state.VertexArray.Attributes[index].Offset;

        Fail(GL_INVALID_ENUM, Operation, "The name is not VERTEX_ATTRIB_ARRAY_POINTER.");
        return 0;
    }

    private void SetAttribute(uint index, string operation, ReadOnlySpan<float> values, int needed)
    {
        if (!Begin())
            return;
        if (values.Length < needed)
            Fail(GL_INVALID_VALUE, operation, "The list is too short.");
        else
            SetAttribute(index, operation, values[..needed]);
    }

    /// <summary>What a page leaves out is 0, and 1 for the last number.</summary>
    private void SetAttribute(uint index, string operation, params ReadOnlySpan<float> values)
    {
        if (!Begin() || !IsAttribute(index, operation))
            return;

        Span<float> current = _state.CurrentAttributes.AsSpan((int)index * 4, 4);
        current.Clear();
        current[3] = 1;
        values.CopyTo(current);
        _gl.VertexAttrib4f(index, current[0], current[1], current[2], current[3]);
    }

    private bool IsAttribute(uint index, string operation)
    {
        if (index < (uint)_device.Limits.VertexAttributes)
            return true;

        Fail(GL_INVALID_VALUE, operation, "There are not that many vertex attributes.");
        return false;
    }
}
