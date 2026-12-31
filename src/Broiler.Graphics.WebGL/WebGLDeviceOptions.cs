namespace Broiler.Graphics.WebGL;

/// <summary>What a host wants from a <see cref="WebGLDevice"/>.</summary>
public sealed record WebGLDeviceOptions
{
    /// <summary>
    /// Who wrote what will run on the device. Leaving this out means a stranger, and for that WebGL is not
    /// ready yet.
    /// </summary>
    public WebGLShaderTrust ShaderTrust { get; init; }

    /// <summary>Which interface of the graphics driver to use.</summary>
    public WebGLNativeApi NativeApi { get; init; }

    /// <summary>
    /// How many bytes of the graphics card's memory a context may use. What goes beyond that is an
    /// <c>OUT_OF_MEMORY</c> error for the page.
    /// </summary>
    public long MaxBytesPerContext { get; init; } = 1L << 30;

    /// <summary>
    /// What all contexts may use together that do not have a <see cref="WebGLBudget"/> of their own.
    /// </summary>
    public WebGLBudget Budget { get; init; } = new(maxBytes: 2L << 30, maxContexts: 16);

    /// <summary>
    /// The absolute path of a folder with an OpenGL ES library that the application has chosen, or null for
    /// the driver of the system. This is for Windows PCs whose own driver is missing or too old. Broiler
    /// neither ships such a library nor tests one.
    /// </summary>
    public string? LibraryDirectory { get; init; }
}

/// <summary>Who wrote the scripts and the shaders that will use a device.</summary>
public enum WebGLShaderTrust
{
    /// <summary>
    /// A stranger, such as the author of a web page. There is no device for them yet: limits on memory and
    /// time are missing, and so is a review (docs/webgl/roadmap.md, M3 and M11).
    /// </summary>
    Untrusted,

    /// <summary>The host itself. It vouches for every script and every shader that it runs.</summary>
    HostAuthored,
}

/// <summary>An interface of the graphics driver.</summary>
public enum WebGLNativeApi
{
    /// <summary>
    /// The usual one of the platform: OpenGL ES 3.0 or later on Linux, on Android and from a
    /// <see cref="WebGLDeviceOptions.LibraryDirectory"/>, and desktop OpenGL 4.3 or later on Windows.
    /// </summary>
    Automatic,

    /// <summary>OpenGL ES 3.0 or later.</summary>
    OpenGLES,

    /// <summary>
    /// Desktop OpenGL 4.3 or later. On Linux it is there so that the tests can cover the kind of context that
    /// Windows drivers offer.
    /// </summary>
    DesktopOpenGL,
}
