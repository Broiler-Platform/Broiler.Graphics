using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Vertex attributes that are whole numbers. Array objects and instances are in the class above, because WebGL 1 has them
// as extensions.
public sealed partial class WebGL2Context
{
    /// <summary><c>vertexAttribI4i</c></summary>
    public void VertexAttribI4i(uint index, int x, int y, int z, int w)
    {
        if (Begin() && IsAttribute(index, "vertexAttribI4i"))
            SetCurrent(index, x, y, z, w);
    }

    /// <summary><c>vertexAttribI4iv</c>. Only the first four numbers count.</summary>
    public void VertexAttribI4iv(uint index, ReadOnlySpan<int> values)
    {
        const string Operation = "vertexAttribI4iv";
        if (Begin() && HasFour(values.Length, Operation) && IsAttribute(index, Operation))
            SetCurrent(index, values[0], values[1], values[2], values[3]);
    }

    /// <summary><c>vertexAttribI4ui</c></summary>
    public void VertexAttribI4ui(uint index, uint x, uint y, uint z, uint w)
    {
        if (Begin() && IsAttribute(index, "vertexAttribI4ui"))
            SetCurrent(index, x, y, z, w);
    }

    /// <summary><c>vertexAttribI4uiv</c>. Only the first four numbers count.</summary>
    public void VertexAttribI4uiv(uint index, ReadOnlySpan<uint> values)
    {
        const string Operation = "vertexAttribI4uiv";
        if (Begin() && HasFour(values.Length, Operation) && IsAttribute(index, Operation))
            SetCurrent(index, values[0], values[1], values[2], values[3]);
    }

    /// <summary><c>vertexAttribIPointer</c>: the shader gets the numbers as they are, and not as a fraction.</summary>
    public void VertexAttribIPointer(uint index, int size, uint type, int stride, long offset)
    {
        bool isType = type is GL_BYTE or GL_UNSIGNED_BYTE or GL_SHORT or GL_UNSIGNED_SHORT or GL_INT or GL_UNSIGNED_INT;
        if (!CanPoint(index, size, type, isType, stride, offset, "vertexAttribIPointer"))
            return;

        Point(index, new VertexAttribute { Size = size, Type = type, IsInteger = true, Stride = stride, Offset = offset });
        _gl.VertexAttribIPointer(index, size, type, stride, (nint)offset);
    }

    private void SetCurrent(uint index, int x, int y, int z, int w)
    {
        _state.CurrentAttributes[index] = CurrentAttribute.Of(x, y, z, w);
        _gl.VertexAttribI4i(index, x, y, z, w);
    }

    private void SetCurrent(uint index, uint x, uint y, uint z, uint w)
    {
        _state.CurrentAttributes[index] = CurrentAttribute.Of(x, y, z, w);
        _gl.VertexAttribI4ui(index, x, y, z, w);
    }

    private bool HasFour(int length, string operation)
    {
        if (length >= 4)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The list is too short.");
        return false;
    }
}
