using Broiler.Graphics.WebGL.Glsl;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL;

/// <summary>Something that a page has created in a context. No other context can use it.</summary>
/// <remarks>
/// A page can delete an object, or simply forget it. In the second case the driver's part of it is deleted at
/// the beginning of a later turn.
/// </remarks>
public abstract class WebGLObject
{
    /// <param name="name">The driver's number for it, or 0 if the driver knows nothing of it.</param>
    private protected WebGLObject(WebGLContext context, uint name)
    {
        Context = context;
        Life = context.Life;
        Name = name;
    }

    /// <summary>
    /// Nobody has the object any more, neither the page nor the context. This runs on a thread of its own, where
    /// no context is current, so all it can do is to hand itself to the next turn.
    /// </summary>
    ~WebGLObject() => Context.Abandon(this);

    /// <summary>
    /// <c>label</c>: a name that the page gives the object, for people who look for a mistake. It changes nothing else.
    /// </summary>
    public string Label { get; set; } = "";

    /// <summary>The context that has created it.</summary>
    public WebGLContext Context { get; }

    /// <summary>
    /// In which life of the context it was created. A context that was lost and restored starts a new one, and
    /// nothing from before works in it.
    /// </summary>
    internal int Life { get; }

    /// <summary>The driver's number for it.</summary>
    internal uint Name { get; }

    /// <summary>
    /// Whether the page has deleted it. It can still be in use, for example as part of a framebuffer.
    /// </summary>
    internal bool IsDeleted { get; set; }

    /// <summary>Whether it was ever bound. Before that, OpenGL does not take it for an object.</summary>
    internal bool WasBound { get; set; }

    /// <summary>
    /// In how many places of framebuffers, vertex arrays and objects for transform feedback it is, or how many programs have
    /// the shader. It lives on for them after it was deleted.
    /// </summary>
    internal int Holders { get; set; }

    /// <summary>The memory that it takes from the budget, in bytes.</summary>
    internal long Charge { get; set; }
}

/// <summary>A vertex shader or a fragment shader.</summary>
public sealed class WebGLShader : WebGLObject
{
    internal WebGLShader(WebGLContext context, uint type) : base(context, 0)
    {
        Type = type;

        // The driver gets shaders only as part of a program, so there is nothing to delete.
        GC.SuppressFinalize(this);
    }

    internal uint Type { get; }

    /// <summary>What the page wrote last. It counts from the next time that the shader is compiled.</summary>
    internal string Source { get; set; } = "";

    /// <summary>Compiling it, the last time that the page wanted it. Null if it never did.</summary>
    internal ShaderCompilation? Compilation { get; set; }

    /// <summary>What came of that, or null. This waits until it is done.</summary>
    internal GlslTranslation? Translation => Compilation?.Result;
}

/// <summary>A vertex shader and a fragment shader that work together.</summary>
public sealed class WebGLProgram : WebGLObject
{
    private LinkedProgram? _linked;
    private string _infoLog = "";

    // The driver's program belongs to the link, and each link has a new one.
    internal WebGLProgram(WebGLContext context) : base(context, 0)
    {
    }

    internal WebGLShader? VertexShader { get; set; }

    internal WebGLShader? FragmentShader { get; set; }

    /// <summary>
    /// The numbers that the page wants for attributes, by name. They count from the next time that the program
    /// is linked.
    /// </summary>
    internal Dictionary<string, uint> WantedLocations { get; } = new(StringComparer.Ordinal);

    /// <summary>The last link, as long as nobody has needed its result.</summary>
    internal PendingLink? Pending { get; set; }

    /// <summary>
    /// What the last link made, or null if there was none or it failed. A program in use whose link fails
    /// has nothing left to draw with (WebGL 1.0, 6.43). This waits until the link is done, and the context has to be current.
    /// </summary>
    internal LinkedProgram? Linked
    {
        get
        {
            Context.FinishLink(this);
            return _linked;
        }
        set => _linked = value;
    }

    /// <summary>Why the last link or the last <c>validateProgram</c> failed. This waits as well.</summary>
    internal string InfoLog
    {
        get
        {
            Context.FinishLink(this);
            return _infoLog;
        }
        set => _infoLog = value;
    }

    /// <summary>Takes away what the last link made, without waiting for a result that nobody needs any more.</summary>
    internal LinkedProgram? TakeLinked()
    {
        Pending?.Abandon();
        Pending = null;
        LinkedProgram? linked = _linked;
        _linked = null;
        return linked;
    }

    /// <summary>What the last <c>validateProgram</c> found.</summary>
    internal bool IsValid { get; set; }

    /// <summary>
    /// What the page wants to capture from the vertex shader, and whether each variable gets a buffer of its own. It
    /// counts from the next time that the program is linked. Only WebGL 2 has this.
    /// </summary>
    internal (IReadOnlyList<string> Names, bool IsSeparate) WantedCaptures { get; set; } = ([], false);

    /// <summary>How many objects for transform feedback run with it. Meanwhile, nobody can link it.</summary>
    internal int Captures { get; set; }
}

/// <summary>Where a uniform is, in one link of one program. After the next link, it is nowhere.</summary>
public sealed class WebGLUniformLocation
{
    internal WebGLUniformLocation(WebGLProgram program, LinkedProgram link, LinkedUniform uniform, int element)
    {
        Program = program;
        Link = link;
        Uniform = uniform;
        Element = element;
    }

    internal WebGLProgram Program { get; }

    internal LinkedProgram Link { get; }

    internal LinkedUniform Uniform { get; }

    /// <summary>Which element of an array it is.</summary>
    internal int Element { get; }
}

/// <summary>An attribute or a uniform that a program uses.</summary>
/// <param name="Name">Its name. For an array it ends in <c>[0]</c>.</param>
/// <param name="Type">Its type in OpenGL's numbers, such as 0x8B51 for <c>vec3</c>.</param>
/// <param name="Size">The number of elements, or 1.</param>
public sealed record WebGLActiveInfo(string Name, uint Type, int Size);

/// <summary>What the numbers in shaders can hold.</summary>
/// <param name="RangeMin">The logarithm to the base 2 of the smallest value.</param>
/// <param name="RangeMax">The logarithm to the base 2 of the greatest value.</param>
/// <param name="Precision">The number of bits behind the point.</param>
public sealed record WebGLShaderPrecisionFormat(int RangeMin, int RangeMax, int Precision);
