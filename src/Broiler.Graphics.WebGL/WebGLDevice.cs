using Broiler.Graphics.Rendering;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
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
    private readonly ConcurrentDictionary<uint, int[]> _samples = [];
    private readonly WebGLBudget _budget;
    private bool _isDisposed;

    private WebGLDevice(NativeDriver driver, GlesFunctions functions, LaterCommands later, bool isRobust, WebGLDeviceOptions options)
    {
        MaxBytesPerContext = options.MaxBytesPerContext;
        _budget = options.Budget;
        Driver = driver;
        Functions = functions;
        Later = later;
        WebGLLimits limits = WebGLLimits.Read(functions, later), limitsOfWebGL2 = limits.ForWebGL2(functions, later);
        Limits = limits with { Extensions = WebGLExtension.AllowedFor(options, limits.Extensions) };
        LimitsOfWebGL2 = limitsOfWebGL2 with { Extensions = WebGLExtension.AllowedFor(options, limitsOfWebGL2.Extensions) };
        IsRobust = isRobust;
        Maker = functions.GetString(GL_VENDOR) ?? "";
        Model = functions.GetString(GL_RENDERER) ?? "";
        LinksInParallel = functions.Extensions.Contains("GL_KHR_parallel_shader_compile") || functions.Extensions.Contains("GL_ARB_parallel_shader_compile");
        Description = $"{functions.GetString(GL_VERSION)} ({Model})";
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
    /// There is no device for untrusted content without this.
    /// </summary>
    public bool IsRobust { get; }

    /// <summary>Who has made the driver, in its own words.</summary>
    internal string Maker { get; }

    /// <summary>The graphics card, in the words of its driver.</summary>
    internal string Model { get; }

    /// <summary>Whether the driver compiles shaders on threads of its own, and can say when it is done.</summary>
    internal bool LinksInParallel { get; }

    /// <summary>
    /// Whether the core looks at the indices of each draw itself. A driver may go astray if one of them is beyond the
    /// vertices, or beyond what it can count.
    /// </summary>
    internal bool ChecksIndices => !IsRobust || Limits.GreatestIndex < uint.MaxValue - 1;

    internal NativeDriver Driver { get; }

    /// <summary>
    /// The commands. One table does for all contexts, because they are all of the same kind.
    /// </summary>
    internal GlesFunctions Functions { get; }

    /// <summary>More commands, for extensions.</summary>
    internal LaterCommands Later { get; }

    /// <summary>What a context of WebGL 1 has.</summary>
    internal WebGLLimits Limits { get; }

    internal WebGLLimits LimitsOfWebGL2 { get; }

    internal long MaxBytesPerContext { get; }

    /// <summary>
    /// How many samples a pixel of a renderbuffer can have, the most first. Whole numbers have none (OpenGL ES 3.0,
    /// 4.4.2). A context has to be current.
    /// </summary>
    internal int[] SamplesOf(ImageFormat format) => format.Kind != NumberKind.Float ? [] : _samples.GetOrAdd(format.Storage, storage =>
    {
        Span<int> count = [0];
        Functions.GetInternalformativ(GL_RENDERBUFFER, storage, GL_NUM_SAMPLE_COUNTS, count);
        var samples = new int[Math.Max(count[0], 0)];
        if (samples.Length > 0)
            Functions.GetInternalformativ(GL_RENDERBUFFER, storage, GL_SAMPLES, samples);
        return [.. samples.Where(it => it > 1 && it <= LimitsOfWebGL2.RenderbufferSamples).OrderDescending()];
    });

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
        if (options.ShaderTrust == WebGLShaderTrust.Untrusted)
        {
            diagnostic = "WebGL is not ready for untrusted content: a page could still keep the graphics card busy forever, " +
                "and nobody has reviewed the layer yet. If the host itself wrote every script and every shader, it can say so with WebGLShaderTrust.HostAuthored. " +
                "If a user has turned WebGL on and knows all this, there is WebGLShaderTrust.UntrustedAtOwnRisk.";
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

        if (options.ShaderTrust == WebGLShaderTrust.UntrustedAtOwnRisk && !device.IsRobust)
        {
            diagnostic = $"There is no WebGL: {device.Description} does not keep shaders within their buffers, and untrusted content needs that.";
            device.Dispose();
            device = null;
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
                device = new WebGLDevice(driver, functions, LaterCommands.Load(functions, driver.GetProcAddress), isRobust && functions.HasRobustness, options);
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
        WebGLContextAttributes attributes, int width, int height, [NotNullWhen(true)] out WebGLContext? context, out string diagnostic, WebGLBudget? budget = null) =>
        TryCreate(static (device, native, attributes, budget) => new WebGLContext(device, device.Limits, native, attributes, budget), attributes, width, height, out context, out diagnostic, budget);

    /// <summary>Creates a context for WebGL 2. Everything else is as with <see cref="TryCreateContext"/>.</summary>
    /// <inheritdoc cref="TryCreateContext"/>
    public bool TryCreateWebGL2Context(
        WebGLContextAttributes attributes, int width, int height, [NotNullWhen(true)] out WebGL2Context? context, out string diagnostic, WebGLBudget? budget = null) =>
        TryCreate(static (device, native, attributes, budget) => new WebGL2Context(device, native, attributes, budget), attributes, width, height, out context, out diagnostic, budget);

    private bool TryCreate<T>(
        Func<WebGLDevice, NativeContext, WebGLContextAttributes, WebGLBudget, T> create,
        WebGLContextAttributes attributes,
        int width,
        int height,
        [NotNullWhen(true)] out T? context,
        out string diagnostic,
        WebGLBudget? budget) where T : WebGLContext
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
        T created = create(this, native, attributes, budget);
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
