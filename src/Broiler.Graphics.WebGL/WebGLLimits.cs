using Broiler.Graphics.WebGL.Glsl;
using Broiler.Native.OpenGLES;
using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>What the graphics driver can take. All contexts of a device have the same limits.</summary>
internal sealed record WebGLLimits
{
    /// <summary>
    /// The core keeps one bit for each vertex attribute. No driver is known to have more than 32.
    /// </summary>
    private const int MostVertexAttributes = 32;

    /// <summary>Whether vertex attributes have a number below this one.</summary>
    public required int VertexAttributes { get; init; }

    /// <summary>The longest side of a drawing buffer.</summary>
    public required int DrawingBufferSide { get; init; }

    /// <summary>What shaders may use.</summary>
    public required GlslResources Shaders { get; init; }

    /// <summary>Asks the driver. A context has to be current.</summary>
    public static WebGLLimits Read(GlesFunctions gl)
    {
        int vertexAttributes = Math.Min(Ask(GL_MAX_VERTEX_ATTRIBS), MostVertexAttributes);
        Span<int> viewport = stackalloc int[2];
        gl.GetIntegerv(GL_MAX_VIEWPORT_DIMS, viewport);
        return new WebGLLimits
        {
            VertexAttributes = vertexAttributes,
            DrawingBufferSide = Math.Min(Ask(GL_MAX_RENDERBUFFER_SIZE), Math.Min(viewport[0], viewport[1])),
            Shaders = new GlslResources
            {
                VertexAttribs = vertexAttributes,
                VertexUniformVectors = Ask(GL_MAX_VERTEX_UNIFORM_VECTORS),
                VaryingVectors = Ask(GL_MAX_VARYING_VECTORS),
                VertexTextureImageUnits = Ask(GL_MAX_VERTEX_TEXTURE_IMAGE_UNITS),
                CombinedTextureImageUnits = Ask(GL_MAX_COMBINED_TEXTURE_IMAGE_UNITS),
                TextureImageUnits = Ask(GL_MAX_TEXTURE_IMAGE_UNITS),
                FragmentUniformVectors = Ask(GL_MAX_FRAGMENT_UNIFORM_VECTORS),
                DrawBuffers = Ask(GL_MAX_DRAW_BUFFERS),
            },
        };

        int Ask(uint name)
        {
            Span<int> value = [0];
            gl.GetIntegerv(name, value);
            return value[0];
        }
    }
}
