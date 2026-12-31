namespace Broiler.Graphics.WebGL;

/// <summary>
/// What a page asks of its drawing buffer, with the defaults of WebGL.
/// </summary>
public sealed record WebGLContextAttributes
{
    /// <summary>Whether the picture can be transparent. Without this, every pixel is opaque.</summary>
    public bool Alpha { get; init; } = true;

    /// <summary>Whether there is a depth buffer.</summary>
    public bool Depth { get; init; } = true;

    /// <summary>Whether there is a stencil buffer.</summary>
    public bool Stencil { get; init; }

    /// <summary>Whether edges are smoothed. A driver that cannot do that leaves them as they are.</summary>
    public bool Antialias { get; init; } = true;

    /// <summary>Whether the page has already multiplied its colours with their alpha.</summary>
    public bool PremultipliedAlpha { get; init; } = true;

    /// <summary>
    /// Whether the picture stays when it was shown. Otherwise the page starts each one with an empty drawing
    /// buffer.
    /// </summary>
    public bool PreserveDrawingBuffer { get; init; }

    /// <summary>
    /// Whether the page would rather have a fast graphics card or a long battery life. This layer takes the only
    /// one that it finds.
    /// </summary>
    public WebGLPowerPreference PowerPreference { get; init; }

    /// <summary>
    /// Whether the page would rather have no context than a slow one. The host decides this, before it asks for a
    /// context: it alone knows how the picture gets to the screen.
    /// </summary>
    public bool FailIfMajorPerformanceCaveat { get; init; }

    /// <summary>Whether the picture may skip the rest of the page to be on the screen earlier. It never does.</summary>
    public bool Desynchronized { get; init; }
}

/// <summary>Which of several graphics cards a page would like.</summary>
public enum WebGLPowerPreference
{
    /// <summary><c>default</c></summary>
    Default,

    /// <summary><c>low-power</c></summary>
    LowPower,

    /// <summary><c>high-performance</c></summary>
    HighPerformance,
}
