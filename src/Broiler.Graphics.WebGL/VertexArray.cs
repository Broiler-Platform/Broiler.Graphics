using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// Where the vertex attributes find their values, and which buffer has the indices. A context has one of its
/// own, and in WebGL 2 or with <c>OES_vertex_array_object</c> a page can create more.
/// </summary>
/// <param name="name">The driver's number for it.</param>
/// <param name="attributes">How many vertex attributes there are.</param>
internal sealed class VertexArray(uint name, int attributes)
{
    public uint Name { get; } = name;

    public VertexAttribute[] Attributes { get; } = CreateAttributes(attributes);

    /// <summary>The attributes that are enabled, one bit for each number.</summary>
    public uint Enabled { get; set; }

    /// <summary>The attributes that have a buffer, one bit for each number.</summary>
    public uint Supplied { get; private set; }

    /// <summary>The attributes that change with the instance and not with the vertex, one bit for each number.</summary>
    public uint Divided { get; private set; }

    /// <summary>The buffer with the indices.</summary>
    public WebGLBuffer? Indices { get; set; }

    /// <summary>Tells an attribute where its values are.</summary>
    public void Set(uint index, VertexAttribute attribute)
    {
        Attributes[index] = attribute;
        uint bit = 1u << (int)index;
        Supplied = attribute.Buffer is null ? Supplied & ~bit : Supplied | bit;
        Divided = attribute.Divisor == 0 ? Divided & ~bit : Divided | bit;
    }

    /// <summary>Forgets a buffer that was deleted.</summary>
    /// <returns>In how many places it was.</returns>
    public int Remove(WebGLBuffer buffer)
    {
        int count = 0;
        if (Indices == buffer)
        {
            Indices = null;
            count++;
        }

        for (uint i = 0; i < Attributes.Length; i++)
        {
            if (Attributes[i].Buffer != buffer)
                continue;

            Set(i, Attributes[i] with { Buffer = null });
            count++;
        }

        return count;
    }

    private static VertexAttribute[] CreateAttributes(int count)
    {
        var attributes = new VertexAttribute[count];
        Array.Fill(attributes, new VertexAttribute());
        return attributes;
    }
}

/// <summary>Where a vertex attribute finds its values.</summary>
internal readonly record struct VertexAttribute()
{
    /// <summary>The buffer that was bound when the page called <c>vertexAttribPointer</c>, or null.</summary>
    public WebGLBuffer? Buffer { get; init; }

    /// <summary>How many numbers a value has.</summary>
    public int Size { get; init; } = 4;

    public uint Type { get; init; } = GL_FLOAT;

    public bool IsNormalized { get; init; }

    /// <summary>Whether the page has called <c>vertexAttribIPointer</c>. Then the shader gets whole numbers.</summary>
    public bool IsInteger { get; init; }

    /// <summary>What a shader gets. Its attribute has to have this kind, too.</summary>
    public NumberKind Kind => !IsInteger ? NumberKind.Float : Type is GL_BYTE or GL_SHORT or GL_INT ? NumberKind.Signed : NumberKind.Unsigned;

    /// <summary>What the page gave as stride. 0 means that the values lie next to each other.</summary>
    public int Stride { get; init; }

    /// <summary>Where the value for the first vertex starts.</summary>
    public long Offset { get; init; }

    /// <summary>After how many instances the next value comes, or 0 if each vertex has one.</summary>
    public uint Divisor { get; init; }

    /// <summary>How long one value is.</summary>
    public int ByteLength => IsPacked(Type) ? SizeOf(Type) : Size * SizeOf(Type);

    /// <summary>Where the value with this number ends.</summary>
    public long EndOf(long number) => Offset + (number * (Stride == 0 ? ByteLength : Stride)) + ByteLength;

    /// <summary>The size of a number, or 0 if there is no such type. Packed types have all four numbers in one.</summary>
    public static int SizeOf(uint type) => type switch
    {
        GL_BYTE or GL_UNSIGNED_BYTE => 1,
        GL_SHORT or GL_UNSIGNED_SHORT or GL_HALF_FLOAT => 2,
        GL_FLOAT or GL_INT or GL_UNSIGNED_INT or GL_INT_2_10_10_10_REV or GL_UNSIGNED_INT_2_10_10_10_REV => 4,
        _ => 0,
    };

    public static bool IsPacked(uint type) => type is GL_INT_2_10_10_10_REV or GL_UNSIGNED_INT_2_10_10_10_REV;
}

/// <summary>An array object: of WebGL 2, or of the extension <c>OES_vertex_array_object</c>.</summary>
public sealed class WebGLVertexArray : WebGLObject
{
    internal WebGLVertexArray(WebGLContext context, uint name, int attributes) : base(context, name) =>
        State = new VertexArray(name, attributes);

    internal VertexArray State { get; }
}
