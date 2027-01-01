namespace Broiler.Graphics.WebGL;

/// <summary>Asks the graphics card about what is drawn between two calls. The answer comes some time later.</summary>
public sealed class WebGLQuery : WebGLObject
{
    internal WebGLQuery(WebGLContext context, uint name) : base(context, name)
    {
    }

    /// <summary>What it was first used for, or 0. It never changes.</summary>
    internal uint Target { get; set; }

    internal bool IsActive { get; set; }

    /// <summary>The answer, or null if it is not there yet, or if the page may not see it yet.</summary>
    internal ulong? Result { get; set; }

    /// <summary>The task in which the page has looked last, or in which the query has ended.</summary>
    internal long Task { get; set; }
}

/// <summary>A place in the commands for the graphics card. Once everything before it is done, it is signaled.</summary>
public sealed class WebGLSync : WebGLObject
{
    /// <param name="fence">The driver's handle, which is no number like those of other objects.</param>
    internal WebGLSync(WebGLContext context, nint fence) : base(context, 0) => Fence = fence;

    internal nint Fence { get; }

    internal bool IsSignaled { get; set; }

    /// <summary>The task in which the page has looked last, or in which it was created.</summary>
    internal long Task { get; set; }
}
