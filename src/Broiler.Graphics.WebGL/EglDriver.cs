using Broiler.Native.OpenGLES;
using System;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.EglConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// Contexts from EGL: OpenGL ES on Linux, on Android and from a library that the application names. It can
/// also make desktop contexts, so that Linux can test what Windows uses.
/// </summary>
internal sealed class EglDriver : NativeDriver
{
    private readonly GlesLibrary _library;
    private readonly EglDisplay _display;
    private readonly nint _config;
    private readonly bool _isDesktop;
    private readonly bool _needsSurface;

    private EglDriver(GlesLibrary library, EglDisplay display, nint config, bool isDesktop, bool needsSurface)
    {
        _library = library;
        _display = display;
        _config = config;
        _isDesktop = isDesktop;
        _needsSurface = needsSurface;
    }

    public override bool HasRobustContexts => IsVersion15 || _display.Extensions.Contains("EGL_EXT_create_context_robustness");

    private bool IsVersion15 => _display.Version >= new Version(1, 5);

    private string Wanted => _isDesktop ? "OpenGL 4.3" : "OpenGL ES 3.0";

    /// <summary>
    /// The display of the session comes first, because the graphics card behind it is the one that shows the
    /// pictures. A machine without a session may still have Mesa's display that draws into memory only.
    /// </summary>
    /// <param name="alwaysWithSurface">
    /// Treats the driver like one that cannot do without a surface, so that a test can cover those, too.
    /// </param>
    public static bool TryOpen(
        GlesLibrary library, bool isDesktop, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic, bool alwaysWithSurface = false)
    {
        if (TryOpen(library, platform: null, isDesktop, alwaysWithSurface, out driver, out diagnostic))
            return true;
        if (!library.Egl.ClientExtensions.Contains("EGL_MESA_platform_surfaceless"))
            return false;
        if (TryOpen(library, EGL_PLATFORM_SURFACELESS_MESA, isDesktop, alwaysWithSurface, out driver, out string second))
        {
            diagnostic = "";
            return true;
        }

        diagnostic = $"{diagnostic} Without a screen: {second}";
        return false;
    }

    private static bool TryOpen(
        GlesLibrary library, uint? platform, bool isDesktop, bool alwaysWithSurface, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
    {
        driver = null;
        try
        {
            // The display belongs to the whole process, and others use it too. So nobody here closes it.
            EglDisplay display = platform is { } name ? library.Egl.OpenPlatformDisplay(name) : library.Egl.OpenDisplay();

            // The pictures are drawn into buffers of the layer. Older drivers still insist on a surface.
            bool needsSurface = alwaysWithSurface || !display.Extensions.Contains("EGL_KHR_surfaceless_context");
            var configs = new nint[1];
            if (!display.ChooseConfig(
                [
                    EGL_SURFACE_TYPE, needsSurface ? EGL_PBUFFER_BIT : 0,
                    EGL_RENDERABLE_TYPE, isDesktop ? EGL_OPENGL_BIT : EGL_OPENGL_ES3_BIT,
                    EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8, EGL_ALPHA_SIZE, 8,
                ], configs, out int count) || count == 0)
            {
                diagnostic = $"The EGL driver has no {(isDesktop ? "desktop OpenGL" : "OpenGL ES 3")}.";
                return false;
            }

            driver = new EglDriver(library, display, configs[0], isDesktop, needsSurface);
            diagnostic = "";
            return true;
        }
        catch (GlesException exception)
        {
            diagnostic = exception.Message;
            return false;
        }
    }

    public override bool TryCreateContext(bool isRobust, out NativeContext context, out string diagnostic)
    {
        context = default;
        EglFunctions egl = _library.Egl;

        // Each thread has a setting that says which interface a new context is for. Someone else on this
        // thread may count on theirs, so it goes back to what it was.
        uint before = egl.QueryAPI();
        if (!egl.BindAPI((uint)(_isDesktop ? EGL_OPENGL_API : EGL_OPENGL_ES_API)))
        {
            diagnostic = Failure("eglBindAPI");
            return false;
        }

        try
        {
            nint handle = _display.CreateContext(_config, 0, [.. VersionAttributes(), .. isRobust ? RobustAttributes() : []]);
            if (handle == 0)
            {
                diagnostic = Failure($"eglCreateContext for {Wanted}");
                return false;
            }

            nint surface = 0;
            if (_needsSurface)
            {
                surface = _display.CreatePbufferSurface(_config, [EGL_WIDTH, 1, EGL_HEIGHT, 1]);
                if (surface == 0)
                {
                    diagnostic = Failure("eglCreatePbufferSurface");
                    _display.DestroyContext(handle);
                    return false;
                }
            }

            context = new NativeContext(handle, surface);
            diagnostic = "";
            return true;
        }
        finally
        {
            egl.BindAPI(before);
        }
    }

    public override bool TryMakeCurrent(NativeContext context, out string diagnostic)
    {
        bool isCurrent = _display.MakeCurrent(context.Surface, context.Surface, context.Handle);
        diagnostic = isCurrent ? "" : Failure("eglMakeCurrent");
        return isCurrent;
    }

    public override void ReleaseCurrent() => _display.MakeCurrent(0, 0, 0);

    public override void DestroyContext(NativeContext context)
    {
        _display.DestroyContext(context.Handle);
        if (context.Surface != 0)
            _display.DestroySurface(context.Surface);
    }

    public override nint GetProcAddress(string name) => _library.GetProcAddress(name);

    /// <summary>
    /// The oldest version that has all commands. The driver may give a newer one that contains it. OpenGL ES
    /// does without the minor version, which EGL 1.4 does not know.
    /// </summary>
    private int[] VersionAttributes() => _isDesktop
        ? [EGL_CONTEXT_MAJOR_VERSION, 4, EGL_CONTEXT_MINOR_VERSION, 3, EGL_CONTEXT_OPENGL_PROFILE_MASK, EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT]
        : [EGL_CONTEXT_MAJOR_VERSION, 3];

    /// <summary>EGL 1.5 took these over from an extension, with other numbers.</summary>
    private int[] RobustAttributes() => IsVersion15
        ? [EGL_CONTEXT_OPENGL_ROBUST_ACCESS, 1, EGL_CONTEXT_OPENGL_RESET_NOTIFICATION_STRATEGY, EGL_LOSE_CONTEXT_ON_RESET]
        : [EGL_CONTEXT_OPENGL_ROBUST_ACCESS_EXT, 1, EGL_CONTEXT_OPENGL_RESET_NOTIFICATION_STRATEGY_EXT, EGL_LOSE_CONTEXT_ON_RESET];

    private string Failure(string operation) => $"{operation} failed with EGL error 0x{_library.Egl.GetError():X}.";
}
