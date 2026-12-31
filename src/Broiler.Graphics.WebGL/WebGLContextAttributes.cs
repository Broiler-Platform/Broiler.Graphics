namespace Broiler.Graphics.WebGL;

/// <summary>
/// What a page asks of its drawing buffer, with the defaults of WebGL. Others that WebGL has, such as
/// antialiasing, are still missing (docs/webgl/roadmap.md, M3-10).
/// </summary>
public sealed record WebGLContextAttributes
{
    /// <summary>Whether the picture can be transparent. Without this, every pixel is opaque.</summary>
    public bool Alpha { get; init; } = true;

    /// <summary>Whether there is a depth buffer.</summary>
    public bool Depth { get; init; } = true;

    /// <summary>Whether there is a stencil buffer.</summary>
    public bool Stencil { get; init; }

    /// <summary>Whether the page has already multiplied its colours with their alpha.</summary>
    public bool PremultipliedAlpha { get; init; } = true;
}
