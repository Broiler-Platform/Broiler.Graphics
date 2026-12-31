using Broiler.Graphics.WebGL.Glsl;

namespace Broiler.Graphics.WebGL;

/// <summary>Something that a page has created in a context. No other context can use it.</summary>
public abstract class WebGLObject
{
    private protected WebGLObject(WebGLContext context) => Context = context;

    internal WebGLContext Context { get; }
}

/// <summary>Memory of the graphics card that holds vertices or indices.</summary>
public sealed class WebGLBuffer : WebGLObject
{
    internal WebGLBuffer(WebGLContext context, uint name) : base(context) => Name = name;

    /// <summary>The driver's number for it.</summary>
    internal uint Name { get; }

    /// <summary>
    /// The target that it was first bound to, or 0. A buffer holds vertices or indices, and never changes
    /// from one to the other (WebGL 1.0, 6.1).
    /// </summary>
    internal uint Target { get; set; }

    internal long ByteLength { get; set; }
}

/// <summary>A vertex shader or a fragment shader.</summary>
public sealed class WebGLShader : WebGLObject
{
    internal WebGLShader(WebGLContext context, uint type) : base(context) => Type = type;

    internal uint Type { get; }

    /// <summary>What the page wrote last. It counts from the next time that the shader is compiled.</summary>
    internal string Source { get; set; } = "";

    /// <summary>What came of compiling it last, or null.</summary>
    internal GlslTranslation? Translation { get; set; }
}

/// <summary>A vertex shader and a fragment shader that work together.</summary>
public sealed class WebGLProgram : WebGLObject
{
    internal WebGLProgram(WebGLContext context) : base(context)
    {
    }

    internal WebGLShader? VertexShader { get; set; }

    internal WebGLShader? FragmentShader { get; set; }

    /// <summary>
    /// What the last link made, or null if there was none or it failed. A program in use whose link fails
    /// has nothing left to draw with (WebGL 1.0, 6.43).
    /// </summary>
    internal LinkedProgram? Linked { get; set; }

    internal string InfoLog { get; set; } = "";
}

/// <summary>Where a uniform is, in one link of one program. After the next link, it is nowhere.</summary>
public sealed class WebGLUniformLocation
{
    internal WebGLUniformLocation(LinkedProgram program, uint type, int driverLocation)
    {
        Program = program;
        Type = type;
        DriverLocation = driverLocation;
    }

    internal LinkedProgram Program { get; }

    /// <summary>The type of the uniform in OpenGL's numbers, such as 0x8B52 for <c>vec4</c>.</summary>
    internal uint Type { get; }

    /// <summary>
    /// The driver's number for it. It is -1 if the driver has found out that it can do without the uniform.
    /// Values for -1 are ignored, so the page does not notice.
    /// </summary>
    internal int DriverLocation { get; }
}
