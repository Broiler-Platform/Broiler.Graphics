using Broiler.Graphics.Imaging;
using Broiler.JSeal;
using System;
using System.Diagnostics.CodeAnalysis;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// What only the document of a page knows. A browser implements this, and so can an application that has canvases for
/// its scripts but no document.
/// </summary>
public interface IWebGLScriptHost
{
    /// <summary>
    /// Creates the context for a canvas, with the size that the canvas has. The binding disposes of it when nobody has
    /// the canvas any more. When the canvas gets another size, the host tells the context with
    /// <see cref="WebGLContext.Resize"/>.
    /// </summary>
    /// <param name="attributes">
    /// What the page wants. <see cref="WebGLContextAttributes.FailIfMajorPerformanceCaveat"/> is for the host: it can
    /// say no if the picture takes a slow way to the screen.
    /// </param>
    /// <param name="isWebGL2">
    /// Whether the page wants <c>webgl2</c>. Then the answer has to be a <see cref="WebGL2Context"/>, or none at all.
    /// </param>
    /// <param name="diagnostic">Why there is no context, for a log. The page does not get to see it.</param>
    bool TryCreateContext(JsValue canvas, WebGLContextAttributes attributes, bool isWebGL2, [NotNullWhen(true)] out WebGLContext? context, out string diagnostic);

    /// <summary>
    /// Whether the canvas has a context that is none of WebGL, such as <c>2d</c>. Then it can never have one: a canvas has one kind
    /// of context for life.
    /// </summary>
    bool HasOtherContext(JsValue canvas) => false;

    /// <summary>
    /// The pixels of an object that a page wants to use as a texture: an image, a canvas or an <c>ImageData</c>. False
    /// means that the value is none of these, and then the page gets a <c>TypeError</c>. No code of the page may run.
    /// </summary>
    bool TryGetImage(JsValue value, [NotNullWhen(true)] out WebGLImage? image);

    /// <summary>
    /// Fires an event at a canvas. It is of the interface <c>WebGLContextEvent</c> and can be cancelled, and
    /// <see cref="WebGLBinding.NewContextEvent"/> creates it.
    /// </summary>
    /// <param name="type"><c>webglcontextlost</c>, <c>webglcontextrestored</c> or <c>webglcontextcreationerror</c>.</param>
    /// <param name="statusMessage">The value of the event's <c>statusMessage</c>.</param>
    /// <returns>Whether the page has prevented the default.</returns>
    bool DispatchContextEvent(JsValue canvas, string type, string statusMessage);

    /// <summary>
    /// Runs something later, as a task of its own. The graphics driver can take a context away at any time, so this may
    /// be called on any thread. The task itself belongs to the thread of the page.
    /// </summary>
    /// <param name="delay">How long to wait. Nearly always zero.</param>
    void QueueTask(Action task, TimeSpan delay);
}

/// <summary>An image, a canvas or an <c>ImageData</c> that a page wants to use as a texture.</summary>
public sealed record WebGLImage
{
    /// <summary>
    /// The pixels. Their colours are sRGB and not multiplied with their alpha, and the top row comes first. Null if there
    /// are none, for example because an image is broken or still loading, or because a canvas has no area.
    /// </summary>
    public BBitmap? Picture { get; init; }

    /// <summary>
    /// Whether the page may read the pixels. If they come from another origin that has not agreed, this has to be false.
    /// </summary>
    public required bool IsOriginClean { get; init; }

    /// <summary>
    /// The name of the interface, if the value is a source of pixels that the host cannot deal with yet, such as
    /// <c>HTMLVideoElement</c>. The page then gets a <c>TypeError</c> with this name.
    /// </summary>
    public string? Unsupported { get; init; }
}
