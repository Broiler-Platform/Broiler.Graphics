using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using System;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.Android;

/// <summary>
/// Owns the EGL display, config, context, and current drawing surface, and performs the
/// upload-and-blit present.
/// </summary>
/// <remarks>
/// The split between this type and its EGL surface is the Android-specific part of the design. On a
/// handheld the drawing surface is destroyed and recreated constantly — every rotation, every
/// backgrounding, every configuration change — while the context and the GPU resources inside it can
/// survive. So the display, config, and context live for the session, and only the
/// <c>EGLSurface</c> is torn down and rebuilt through <see cref="AttachWindow"/> and
/// <see cref="DetachWindow"/>. Rebuilding the context on every rotation would throw away the
/// texture and framebuffer for no reason.
///
/// A context that genuinely dies reports <c>EGL_CONTEXT_LOST</c>, which surfaces as the neutral
/// <see cref="BDeviceLostException"/> rather than an Android-specific error, so a host can treat it
/// the same way it treats a Direct3D device reset.
/// </remarks>
internal sealed class AndroidOpenGlEsSession : IDisposable
{
    private readonly IntPtr _display;
    private readonly IntPtr _config;
    private readonly IntPtr _context;
    private readonly bool _isWindow;
    private IntPtr _surface;
    private uint _texture;
    private uint _framebuffer;
    private int _textureWidth;
    private int _textureHeight;
    private bool _disposed;

    private AndroidOpenGlEsSession(
        IntPtr display,
        IntPtr config,
        IntPtr context,
        IntPtr surface,
        AndroidOpenGlEsDriverInfo driverInfo,
        bool isWindow)
    {
        _display = display;
        _config = config;
        _context = context;
        _surface = surface;
        _isWindow = isWindow;
        DriverInfo = driverInfo;
    }

    public AndroidOpenGlEsDriverInfo DriverInfo { get; }

    /// <summary>Whether a frame has been uploaded, so that there is one to read back.</summary>
    public bool HasFrame => _texture != 0;

    /// <summary>True when an EGL drawing surface is currently attached.</summary>
    public bool HasSurface => _surface != IntPtr.Zero;

    /// <summary>Creates a session that shows its frames nowhere. They can be read back.</summary>
    public static bool TryCreateOffscreen(out AndroidOpenGlEsSession? session, out string diagnostic)
    {
        session = null;
        diagnostic = string.Empty;

        try
        {
            session = CreateOffscreen();
            diagnostic = "Created an EGL pbuffer with an OpenGL ES 3 context. " + session.DriverInfo.ToDiagnosticString();
            return true;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or AndroidOpenGlEsException)
        {
            diagnostic = "Could not create an EGL/OpenGL ES pbuffer context: " + exception.Message;
            return false;
        }
    }

    /// <summary>Creates a session drawing to an <c>ANativeWindow</c>.</summary>
    public static bool TryCreateWindow(
        IntPtr nativeWindow,
        bool preferRgbaFormat,
        out AndroidOpenGlEsSession? session,
        out string diagnostic)
    {
        session = null;
        diagnostic = string.Empty;

        if (nativeWindow == IntPtr.Zero)
        {
            diagnostic = "No ANativeWindow was supplied.";
            return false;
        }

        try
        {
            session = CreateWindow(nativeWindow, preferRgbaFormat);
            diagnostic = "Created an EGL window surface with an OpenGL ES 3 context. " + session.DriverInfo.ToDiagnosticString();
            return true;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or AndroidOpenGlEsException)
        {
            diagnostic = "Could not create an EGL/OpenGL ES window surface: " + exception.Message;
            return false;
        }
    }

    /// <summary>
    /// A context needs a surface to be made current, so an offscreen session has the smallest there is.
    /// Its frames are uploaded into a texture.
    /// </summary>
    private static AndroidOpenGlEsSession CreateOffscreen() => Create(
        AndroidEglNative.EGL_PBUFFER_BIT,
        static (display, config) => AndroidEglNative.CreatePbufferSurface(
            display,
            config,
            [AndroidEglNative.EGL_WIDTH, 1, AndroidEglNative.EGL_HEIGHT, 1, AndroidEglNative.EGL_NONE]),
        "eglCreatePbufferSurface");

    /// <summary>Creates a session drawing to an <c>ANativeWindow</c>, or throws why it cannot.</summary>
    public static AndroidOpenGlEsSession CreateWindow(IntPtr nativeWindow, bool preferRgbaFormat)
    {
        return Create(
            AndroidEglNative.EGL_WINDOW_BIT,
            (display, config) =>
            {
                ConfigureWindowGeometry(display, config, nativeWindow, preferRgbaFormat);
                return AndroidEglNative.CreateWindowSurface(display, config, nativeWindow, null);
            },
            "eglCreateWindowSurface");
    }

    private static AndroidOpenGlEsSession Create(
        int surfaceType,
        Func<IntPtr, IntPtr, IntPtr> createSurface,
        string createSurfaceName)
    {
        AndroidNativeLibraries.EnsureRegistered();

        IntPtr display = AndroidEglNative.GetDisplay(AndroidEglNative.EGL_DEFAULT_DISPLAY);
        if (display == AndroidEglNative.EGL_NO_DISPLAY)
            throw EglFailure("eglGetDisplay");

        IntPtr surface = AndroidEglNative.EGL_NO_SURFACE;
        IntPtr context = AndroidEglNative.EGL_NO_CONTEXT;
        try
        {
            if (AndroidEglNative.Initialize(display, out _, out _) == AndroidEglNative.EGL_FALSE)
                throw EglFailure("eglInitialize");

            // Android has no desktop GL. Binding EGL_OPENGL_API here would fail, and requesting
            // EGL_OPENGL_BIT in the config would match nothing.
            if (AndroidEglNative.BindApi(AndroidEglNative.EGL_OPENGL_ES_API) == AndroidEglNative.EGL_FALSE)
                throw EglFailure("eglBindAPI(EGL_OPENGL_ES_API)");

            IntPtr config = ChooseConfig(display, surfaceType);
            surface = createSurface(display, config);
            if (surface == AndroidEglNative.EGL_NO_SURFACE)
                throw EglFailure(createSurfaceName);

            context = CreateContext(display, config);
            if (!TryMakeCurrent(display, surface, context))
                throw EglFailure("eglMakeCurrent");

            AndroidOpenGlEsDriverInfo driverInfo = AndroidGlesNative.GetDriverInfo();

            // Release the context from the creating thread: EGL contexts are thread-affine and the
            // render loop may resume on a different thread, which would make the next
            // eglMakeCurrent fail with EGL_BAD_ACCESS. Every operation re-binds around its own work.
            ReleaseCurrent(display);
            return new AndroidOpenGlEsSession(display, config, context, surface, driverInfo, isWindow: surfaceType == AndroidEglNative.EGL_WINDOW_BIT);
        }
        catch
        {
            Release(display, surface, context);
            throw;
        }
    }

    private static void ConfigureWindowGeometry(IntPtr display, IntPtr config, IntPtr nativeWindow, bool preferRgbaFormat)
    {
        // EGL requires the window's buffer format to match the chosen config's native visual, and
        // the format is the only part ANativeWindow lets us set. Width and height stay 0 so the
        // window keeps the size the compositor gave it.
        int format = preferRgbaFormat ? AndroidNativeWindowNative.WindowFormatRgba8888 : 0;
        if (AndroidEglNative.GetConfigAttrib(display, config, AndroidEglNative.EGL_NATIVE_VISUAL_ID, out int visualId) != AndroidEglNative.EGL_FALSE &&
            visualId != 0)
        {
            format = visualId;
        }

        AndroidNativeWindowNative.SetBuffersGeometry(nativeWindow, 0, 0, format);
    }

    private static IntPtr ChooseConfig(IntPtr display, int surfaceType)
    {
        int[] attributes =
        [
            AndroidEglNative.EGL_SURFACE_TYPE, surfaceType,
            AndroidEglNative.EGL_RENDERABLE_TYPE, AndroidEglNative.EGL_OPENGL_ES3_BIT,
            AndroidEglNative.EGL_RED_SIZE, 8,
            AndroidEglNative.EGL_GREEN_SIZE, 8,
            AndroidEglNative.EGL_BLUE_SIZE, 8,
            AndroidEglNative.EGL_ALPHA_SIZE, 8,
            AndroidEglNative.EGL_DEPTH_SIZE, 0,
            AndroidEglNative.EGL_STENCIL_SIZE, 0,
            AndroidEglNative.EGL_NONE,
        ];

        IntPtr[] configs = new IntPtr[1];
        if (AndroidEglNative.ChooseConfig(display, attributes, configs, configs.Length, out int count) == AndroidEglNative.EGL_FALSE || count == 0)
            throw EglFailure("eglChooseConfig(EGL_OPENGL_ES3_BIT)");

        return configs[0];
    }

    private static IntPtr CreateContext(IntPtr display, IntPtr config)
    {
        // ES 3 only. glBlitFramebuffer is an ES 3.0 entry point, so an ES 2 context would load but
        // fail at present time; refusing here turns that into a clear creation failure.
        IntPtr context = AndroidEglNative.CreateContext(
            display,
            config,
            AndroidEglNative.EGL_NO_CONTEXT,
            [AndroidEglNative.EGL_CONTEXT_CLIENT_VERSION, 3, AndroidEglNative.EGL_NONE]);

        if (context == AndroidEglNative.EGL_NO_CONTEXT)
            throw EglFailure("eglCreateContext(client version 3)");

        return context;
    }

    /// <summary>
    /// Rebuilds the EGL drawing surface for a new <c>ANativeWindow</c>, keeping the context and its
    /// GPU resources. Call this from the host's surface-created and surface-changed callbacks.
    /// </summary>
    public void AttachWindow(IntPtr nativeWindow, bool preferRgbaFormat)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (nativeWindow == IntPtr.Zero)
            throw new ArgumentException("A native window is required.", nameof(nativeWindow));

        DetachWindow();

        ConfigureWindowGeometry(_display, _config, nativeWindow, preferRgbaFormat);
        IntPtr surface = AndroidEglNative.CreateWindowSurface(_display, _config, nativeWindow, null);
        if (surface == AndroidEglNative.EGL_NO_SURFACE)
            throw EglFailure("eglCreateWindowSurface");

        _surface = surface;
    }

    /// <summary>
    /// Destroys the EGL drawing surface while keeping the context alive. Call this from the host's
    /// surface-destroyed callback.
    /// </summary>
    public void DetachWindow()
    {
        if (_disposed || _surface == IntPtr.Zero)
            return;

        ReleaseCurrent();
        AndroidEglNative.DestroySurface(_display, _surface);
        _surface = IntPtr.Zero;
    }

    /// <summary>Uploads a frame drawn on the CPU and shows it in the window, if there is one, at the given size.</summary>
    public void Present(BBitmap bitmap, int targetWidth, int targetHeight, bool vsync)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(bitmap);

        if (_surface == IntPtr.Zero)
            throw new AndroidOpenGlEsException("There is no EGL drawing surface attached; the Android surface has been destroyed.");

        MakeCurrent();
        try
        {
            EnsureFramebuffer(bitmap.Width, bitmap.Height);
            Upload(bitmap);
            Show(targetWidth, targetHeight, vsync);
            AndroidGlesNative.ThrowIfError("OpenGL ES present");
        }
        finally
        {
            ReleaseCurrent();
        }
    }

    /// <summary>Reads the current framebuffer back as a top-down RGBA bitmap.</summary>
    public BBitmap ReadToBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!HasFrame)
            throw new AndroidOpenGlEsException("Nothing has been presented, so there is no framebuffer to read.");

        MakeCurrent();
        byte[] pixels = new byte[checked(_textureWidth * _textureHeight * BPixelBuffer.BytesPerPixel)];
        GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            AndroidGlesNative.BindFramebuffer(AndroidGlesNative.GL_READ_FRAMEBUFFER, _framebuffer);
            AndroidGlesNative.PixelStorei(AndroidGlesNative.GL_PACK_ALIGNMENT, 1);
            AndroidGlesNative.ReadPixels(
                0,
                0,
                _textureWidth,
                _textureHeight,
                AndroidGlesNative.GL_RGBA,
                AndroidGlesNative.GL_UNSIGNED_BYTE,
                handle.AddrOfPinnedObject());
            AndroidGlesNative.ThrowIfError("glReadPixels");
        }
        finally
        {
            handle.Free();
            ReleaseCurrent();
        }

        return new BBitmap(_textureWidth, _textureHeight, pixels, takeOwnership: true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Release(_display, _surface, _context);
        _surface = IntPtr.Zero;
    }

    /// <summary>
    /// Gives back what a session took from EGL. Ending the display is not enough: Android counts who
    /// uses it and cleans up after the last one only, and a window cannot get another surface while
    /// it still has this one.
    /// </summary>
    private static void Release(IntPtr display, IntPtr surface, IntPtr context)
    {
        ReleaseCurrent(display);
        if (surface != AndroidEglNative.EGL_NO_SURFACE)
            AndroidEglNative.DestroySurface(display, surface);
        if (context != AndroidEglNative.EGL_NO_CONTEXT)
            AndroidEglNative.DestroyContext(display, context);

        AndroidEglNative.Terminate(display);
    }

    private void EnsureFramebuffer(int width, int height)
    {
        _textureWidth = width;
        _textureHeight = height;
        if (_texture != 0)
            return;

        AndroidGlesNative.GenTextures(1, out _texture);
        AndroidGlesNative.BindTexture(AndroidGlesNative.GL_TEXTURE_2D, _texture);
        AndroidGlesNative.TexParameteri(AndroidGlesNative.GL_TEXTURE_2D, AndroidGlesNative.GL_TEXTURE_MIN_FILTER, AndroidGlesNative.GL_LINEAR);
        AndroidGlesNative.TexParameteri(AndroidGlesNative.GL_TEXTURE_2D, AndroidGlesNative.GL_TEXTURE_MAG_FILTER, AndroidGlesNative.GL_LINEAR);
        AndroidGlesNative.TexParameteri(AndroidGlesNative.GL_TEXTURE_2D, AndroidGlesNative.GL_TEXTURE_WRAP_S, AndroidGlesNative.GL_CLAMP_TO_EDGE);
        AndroidGlesNative.TexParameteri(AndroidGlesNative.GL_TEXTURE_2D, AndroidGlesNative.GL_TEXTURE_WRAP_T, AndroidGlesNative.GL_CLAMP_TO_EDGE);
        AndroidGlesNative.GenFramebuffers(1, out _framebuffer);
    }

    /// <summary>
    /// Fills the texture with a frame, top row first, as it is in the bitmap. The blit to the window
    /// turns it over.
    /// </summary>
    private void Upload(BBitmap bitmap)
    {
        GCHandle pixels = bitmap.Pin();
        try
        {
            AndroidGlesNative.BindTexture(AndroidGlesNative.GL_TEXTURE_2D, _texture);
            AndroidGlesNative.PixelStorei(AndroidGlesNative.GL_UNPACK_ALIGNMENT, 1);
            AndroidGlesNative.TexImage2D(
                AndroidGlesNative.GL_TEXTURE_2D,
                0,
                AndroidGlesNative.GL_RGBA8,
                bitmap.Width,
                bitmap.Height,
                0,
                AndroidGlesNative.GL_RGBA,
                AndroidGlesNative.GL_UNSIGNED_BYTE,
                pixels.AddrOfPinnedObject());
        }
        finally
        {
            pixels.Free();
        }

        AndroidGlesNative.BindFramebuffer(AndroidGlesNative.GL_FRAMEBUFFER, _framebuffer);
        AndroidGlesNative.FramebufferTexture2D(
            AndroidGlesNative.GL_FRAMEBUFFER,
            AndroidGlesNative.GL_COLOR_ATTACHMENT0,
            AndroidGlesNative.GL_TEXTURE_2D,
            _texture,
            0);

        uint status = AndroidGlesNative.CheckFramebufferStatus(AndroidGlesNative.GL_FRAMEBUFFER);
        if (status != AndroidGlesNative.GL_FRAMEBUFFER_COMPLETE)
            throw new AndroidOpenGlEsException($"OpenGL ES framebuffer is incomplete: 0x{status:X}.");

        AndroidGlesNative.ThrowIfError("OpenGL ES texture upload");
    }

    private void Show(int targetWidth, int targetHeight, bool vsync)
    {
        if (!_isWindow)
            return;

        BlitToDefaultFramebuffer(targetWidth, targetHeight);
        AndroidEglNative.SwapInterval(_display, vsync ? 1 : 0);
        if (AndroidEglNative.SwapBuffers(_display, _surface) == AndroidEglNative.EGL_FALSE)
            throw ContextFailure("eglSwapBuffers", AndroidEglNative.GetError());

        AndroidGlesNative.Flush();
    }

    /// <summary>
    /// Copies the frame to the window, bottom row first, since OpenGL counts a window's rows from the
    /// bottom.
    /// </summary>
    private void BlitToDefaultFramebuffer(int targetWidth, int targetHeight)
    {
        AndroidGlesNative.BindFramebuffer(AndroidGlesNative.GL_READ_FRAMEBUFFER, _framebuffer);
        AndroidGlesNative.BindFramebuffer(AndroidGlesNative.GL_DRAW_FRAMEBUFFER, 0);
        AndroidGlesNative.Viewport(0, 0, targetWidth, targetHeight);
        AndroidGlesNative.Disable(AndroidGlesNative.GL_SCISSOR_TEST);
        AndroidGlesNative.ClearColor(0, 0, 0, 0);
        AndroidGlesNative.Clear(AndroidGlesNative.GL_COLOR_BUFFER_BIT);
        AndroidGlesNative.BlitFramebuffer(
            0,
            0,
            _textureWidth,
            _textureHeight,
            0,
            targetHeight,
            targetWidth,
            0,
            AndroidGlesNative.GL_COLOR_BUFFER_BIT,
            AndroidGlesNative.GL_NEAREST);
    }

    private void MakeCurrent()
    {
        if (!TryMakeCurrent(_display, _surface, _context))
            throw ContextFailure("eglMakeCurrent", AndroidEglNative.GetError());
    }

    /// <summary>What a failed call on a working context means to the host.</summary>
    /// <remarks>
    /// <c>EGL_CONTEXT_LOST</c> is the GPU equivalent of a device reset. Reporting it through the
    /// neutral <see cref="BDeviceLostException"/> lets a host recover the same way it would on any
    /// other backend, instead of parsing an Android-specific error code. Binding the context and
    /// swapping its buffers can each be the first call to notice.
    /// </remarks>
    internal static Exception ContextFailure(string operation, int error) => error == AndroidEglNative.EGL_CONTEXT_LOST
        ? new BDeviceLostException("The OpenGL ES context was lost and must be recreated.", error)
        : new AndroidOpenGlEsException($"{operation} failed with EGL error 0x{error:X}.");

    private void ReleaseCurrent() => ReleaseCurrent(_display);

    /// <summary>
    /// Makes a context current, and says so to the one that was before. A script may be in the middle of
    /// drawing with WebGL on this thread.
    /// </summary>
    private static bool TryMakeCurrent(IntPtr display, IntPtr surface, IntPtr context)
    {
        if (AndroidEglNative.MakeCurrent(display, surface, surface, context) == AndroidEglNative.EGL_FALSE)
            return false;

        BCurrentContext.Changed(null);
        return true;
    }

    private static void ReleaseCurrent(IntPtr display)
    {
        if (AndroidEglNative.MakeCurrent(display, AndroidEglNative.EGL_NO_SURFACE, AndroidEglNative.EGL_NO_SURFACE, AndroidEglNative.EGL_NO_CONTEXT) != AndroidEglNative.EGL_FALSE)
            BCurrentContext.Changed(null);
    }

    private static AndroidOpenGlEsException EglFailure(string operation) =>
        new($"{operation} failed with EGL error 0x{AndroidEglNative.GetError():X}.");
}
