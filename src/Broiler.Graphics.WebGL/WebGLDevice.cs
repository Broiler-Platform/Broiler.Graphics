using Broiler.Graphics.Rendering;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>The graphics driver, ready to create WebGL contexts.</summary>
/// <remarks>
/// <para>An application needs one of them. Contexts do not share anything with each other.</para>
/// <para>
/// On Windows, the device has to be created and disposed of on one thread, and that thread has to live as
/// long as the device. A thread that runs scripts only for a while is the wrong one.
/// </para>
/// </remarks>
public sealed class WebGLDevice : IDisposable
{
    private static long s_lastUse;

    private readonly HashSet<WeakReference<WebGLContext>> _contexts = [];
    private readonly WebGLBudget _budget;
    private bool _isDisposed;

    private WebGLDevice(NativeDriver driver, GlesFunctions functions, WebGLLimits limits, bool isRobust, WebGLDeviceOptions options)
    {
        MaxBytesPerContext = options.MaxBytesPerContext;
        _budget = options.Budget;
        Driver = driver;
        Functions = functions;
        Limits = limits;
        IsRobust = isRobust;
        Description = $"{functions.GetString(GL_VERSION)} ({functions.GetString(GL_RENDERER)})";
    }

    /// <summary>
    /// The version and the name of the driver, for logs. Nothing a page should learn: it can help to
    /// recognise its user.
    /// </summary>
    public string Description { get; }

    /// <summary>Whether the driver is one of desktop OpenGL and not of OpenGL ES.</summary>
    public bool IsDesktop => Functions.IsDesktop;

    /// <summary>
    /// Whether the driver keeps shaders within their buffers and tells when the graphics card was reset.
    /// Untrusted content will need such a driver.
    /// </summary>
    public bool IsRobust { get; }

    internal NativeDriver Driver { get; }

    /// <summary>
    /// The commands. One table does for all contexts, because they are all of the same kind.
    /// </summary>
    internal GlesFunctions Functions { get; }

    internal WebGLLimits Limits { get; }

    internal long MaxBytesPerContext { get; }

    /// <summary>Counts the turns of all contexts.</summary>
    internal static long NextUse() => Interlocked.Increment(ref s_lastUse);

    /// <summary>Finds the graphics driver and tries it out.</summary>
    /// <param name="diagnostic">Why there is no device, for a log. If there is one, what kind it is.</param>
    /// <exception cref="ArgumentException">The path of the library's folder is not absolute.</exception>
    public static bool TryCreate(WebGLDeviceOptions options, [NotNullWhen(true)] out WebGLDevice? device, out string diagnostic) =>
        TryCreate(options, NativeDriver.TryOpen, out device, out diagnostic);

    internal static bool TryCreate(
        WebGLDeviceOptions options, NativeDriverOpener open, [NotNullWhen(true)] out WebGLDevice? device, out string diagnostic)
    {
        ArgumentNullException.ThrowIfNull(options);
        device = null;
        if (options.ShaderTrust != WebGLShaderTrust.HostAuthored)
        {
            diagnostic = "WebGL is not ready for untrusted content: a page could still keep the graphics card busy forever, " +
                "and nobody has reviewed the layer yet. If the host itself wrote every script and every shader, it can say so with WebGLShaderTrust.HostAuthored.";
            return false;
        }

        if (!open(options, out NativeDriver? driver, out diagnostic))
        {
            diagnostic = "There is no WebGL: " + diagnostic;
            return false;
        }

        if (!TryCreate(driver, options, out device, out diagnostic))
        {
            driver.Dispose();
            diagnostic = "There is no WebGL: " + diagnostic;
            return false;
        }

        diagnostic = $"WebGL on {device.Description}, {(device.IsRobust ? "with" : "without")} robust buffer access.";
        return true;
    }

    /// <summary>
    /// Creates a context for the only purpose of asking it what it can do. A driver can promise more than it
    /// keeps, and this is better found out before a page has a canvas.
    /// </summary>
    private static bool TryCreate(NativeDriver driver, WebGLDeviceOptions options, [NotNullWhen(true)] out WebGLDevice? device, out string diagnostic)
    {
        device = null;
        bool isRobust = driver.HasRobustContexts;
        if (!driver.TryCreateContext(isRobust, out NativeContext context, out diagnostic))
        {
            // Content that the host vouches for can do without robust contexts.
            if (!isRobust)
                return false;

            isRobust = false;
            if (!driver.TryCreateContext(isRobust, out context, out diagnostic))
                return false;
        }

        try
        {
            if (!driver.TryMakeCurrent(context, out diagnostic))
                return false;

            BCurrentContext.Changed(null);
            try
            {
                GlesFunctions functions = GlesFunctions.LoadCurrentContext(driver.GetProcAddress);
                device = new WebGLDevice(driver, functions, WebGLLimits.Read(functions), isRobust && functions.HasRobustness, options);
                return true;
            }
            catch (GlesException exception)
            {
                diagnostic = exception.Message;
                return false;
            }
            finally
            {
                driver.ReleaseCurrent();
            }
        }
        finally
        {
            driver.DestroyContext(context);
        }
    }

    /// <summary>Creates a context for WebGL 1, with a drawing buffer that is empty.</summary>
    /// <param name="attributes">What the page asked for.</param>
    /// <param name="width">
    /// The width of the canvas. The buffer is at least one pixel wide, and at most as wide as the driver
    /// allows.
    /// </param>
    /// <param name="height">The same for the height.</param>
    /// <param name="diagnostic">Why there is no context. Empty if there is one.</param>
    /// <param name="budget">
    /// What the context shares with others, such as those of the same page. Null means the one of the device.
    /// </param>
    public bool TryCreateContext(
        WebGLContextAttributes attributes, int width, int height, [NotNullWhen(true)] out WebGLContext? context, out string diagnostic, WebGLBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        context = null;
        WebGLContext.DisposeOfLeftOver();
        if (!Driver.TryCreateContext(IsRobust, out NativeContext native, out diagnostic))
            return false;

        budget ??= _budget;
        var created = new WebGLContext(this, native, attributes, budget);
        lock (_contexts)
            _contexts.Add(created.Reference);
        budget.Add(created);
        if (!created.TryInitialize(width, height, out diagnostic))
        {
            created.Dispose();
            return false;
        }

        context = created;
        return true;
    }

    /// <summary>Lets go of the driver. Contexts that are left are lost.</summary>
    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        WeakReference<WebGLContext>[] left;
        lock (_contexts)
            left = [.. _contexts];
        foreach (WeakReference<WebGLContext> it in left)
        {
            if (it.TryGetTarget(out WebGLContext? context))
                context.Dispose();
        }

        Driver.Dispose();
    }

    internal void Remove(WebGLContext context)
    {
        lock (_contexts)
            _contexts.Remove(context.Reference);
    }

    /// <summary>How many contexts there are.</summary>
    internal int ContextCount
    {
        get
        {
            lock (_contexts)
                return _contexts.Count;
        }
    }
}
