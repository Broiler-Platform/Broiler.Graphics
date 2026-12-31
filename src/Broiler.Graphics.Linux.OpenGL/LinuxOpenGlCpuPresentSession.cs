using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using System;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.Linux.OpenGL;

internal sealed class LinuxOpenGlCpuPresentSession : IDisposable
{
    private readonly IntPtr _display;
    private readonly IntPtr _context;
    private readonly IntPtr _surface;
    private readonly LinuxOpenGlFunctions _gl;
    private readonly SwapIntervalProc? _swapInterval;
    private readonly FinishProc? _finish;
    private readonly bool _isWindow;
    private uint _texture;
    private uint _framebuffer;
    private int _width;
    private int _height;
    private bool _disposed;

    private LinuxOpenGlCpuPresentSession(
        IntPtr display,
        IntPtr context,
        IntPtr surface,
        LinuxOpenGlFunctions gl,
        LinuxOpenGlDriverInfo driverInfo,
        bool isWindow)
    {
        _display = display;
        _context = context;
        _surface = surface;
        _gl = gl;
        _swapInterval = Load<SwapIntervalProc>("eglSwapInterval");
        _finish = Load<FinishProc>("glFinish");
        _isWindow = isWindow;
        DriverInfo = driverInfo;
    }

    public LinuxOpenGlDriverInfo DriverInfo { get; }

    /// <summary>Whether a frame has been drawn or uploaded, so that there is one to read back.</summary>
    public bool HasFrame => _texture != 0;

    /// <summary>Creates a session that shows its frames nowhere. They can be read back.</summary>
    public static bool TryCreateOffscreen(out LinuxOpenGlCpuPresentSession? session, out string diagnostic)
    {
        session = null;
        diagnostic = string.Empty;

        try
        {
            session = CreateOffscreen();
            diagnostic = "Created EGL pbuffer with desktop OpenGL context. " + session.DriverInfo.ToDiagnosticString();
            return true;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or LinuxOpenGlException)
        {
            diagnostic = "Could not create EGL/OpenGL pbuffer context: " + exception.Message;
            return false;
        }
    }

    public static LinuxOpenGlCpuPresentSession CreateX11Window(IntPtr nativeDisplay, IntPtr nativeWindow)
    {
        if (nativeDisplay == IntPtr.Zero)
            throw new ArgumentException("An X11 display handle is required.", nameof(nativeDisplay));
        if (nativeWindow == IntPtr.Zero)
            throw new ArgumentException("An X11 window handle is required.", nameof(nativeWindow));

        return Create(
            nativeDisplay,
            LinuxEglNative.EGL_WINDOW_BIT,
            (display, config) => LinuxEglNative.CreateWindowSurface(display, config, nativeWindow, [LinuxEglNative.EGL_NONE]));
    }

    /// <summary>Uploads a frame drawn on the CPU and shows it in the window, if there is one, at the given size.</summary>
    public void Present(BBitmap bitmap, int targetWidth, int targetHeight, bool vsync)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(bitmap);
        MakeCurrent();
        try
        {
            EnsureFramebuffer(bitmap.Width, bitmap.Height);
            Upload(bitmap);
            Show(targetWidth, targetHeight, vsync);
            _gl.ThrowIfError("OpenGL present");
        }
        finally
        {
            ReleaseCurrent();
        }
    }

    public void ReplayNative(LinuxOpenGlNativeReplayPlan plan, int targetWidth, int targetHeight, bool vsync)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(plan);

        MakeCurrent();
        try
        {
            EnsureFramebuffer(plan.PixelWidth, plan.PixelHeight);
            FillTexture(plan.PixelWidth, plan.PixelHeight, IntPtr.Zero);
            _gl.Viewport(0, 0, plan.PixelWidth, plan.PixelHeight);
            _gl.Disable(LinuxOpenGlFunctions.GL_SCISSOR_TEST);
            SetClearColor(plan.ClearColor);
            _gl.Clear(LinuxOpenGlFunctions.GL_COLOR_BUFFER_BIT);

            _gl.Enable(LinuxOpenGlFunctions.GL_SCISSOR_TEST);
            foreach (LinuxOpenGlNativeReplayOperation operation in plan.Operations)
            {
                BPixelBox box = operation.Box;
                _gl.Scissor(box.MinX, box.MinY, box.Width, box.Height);
                SetClearColor(operation.Color);
                _gl.Clear(LinuxOpenGlFunctions.GL_COLOR_BUFFER_BIT);
            }

            _gl.Disable(LinuxOpenGlFunctions.GL_SCISSOR_TEST);
            Show(targetWidth, targetHeight, vsync);
            _gl.ThrowIfError("OpenGL native replay");
        }
        finally
        {
            ReleaseCurrent();
        }
    }

    public BBitmap ReadToBitmap()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        MakeCurrent();

        byte[] pixels = new byte[checked(_width * _height * BPixelBuffer.BytesPerPixel)];
        GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            // Reading should wait for the drawing by itself. Mesa's software driver does not always, and
            // then answers with an older frame.
            _finish?.Invoke();
            _gl.BindFramebuffer(LinuxOpenGlFunctions.GL_READ_FRAMEBUFFER, _framebuffer);
            _gl.PixelStorei(LinuxOpenGlFunctions.GL_PACK_ALIGNMENT, 1);
            _gl.ReadPixels(
                0,
                0,
                _width,
                _height,
                LinuxOpenGlFunctions.GL_RGBA,
                LinuxOpenGlFunctions.GL_UNSIGNED_BYTE,
                handle.AddrOfPinnedObject());
            _gl.ThrowIfError("glReadPixels");
        }
        finally
        {
            handle.Free();
            ReleaseCurrent();
        }

        return new BBitmap(_width, _height, pixels, takeOwnership: true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_display != IntPtr.Zero)
        {
            // Bind the context on the disposing thread so GL object deletion is
            // valid (deleting with no current context is a silent no-op/leak),
            // then release before tearing the context down.
            TryMakeCurrent(_display, _surface, _context);
            if (_framebuffer != 0)
            {
                uint framebuffer = _framebuffer;
                _gl.DeleteFramebuffers(1, ref framebuffer);
                _framebuffer = 0;
            }

            if (_texture != 0)
            {
                uint texture = _texture;
                _gl.DeleteTextures(1, ref texture);
                _texture = 0;
            }

            Release(_display, _surface, _context, ownsDisplay: _isWindow);
        }
    }

    /// <summary>
    /// Gives back what a session took from EGL. The display only if it was opened for this session, as
    /// a window's is: the default one is shared by every offscreen session in the process, and
    /// terminating it would take their contexts along.
    /// </summary>
    private static void Release(IntPtr display, IntPtr surface, IntPtr context, bool ownsDisplay)
    {
        ReleaseCurrent(display);
        if (surface != IntPtr.Zero)
            LinuxEglNative.DestroySurface(display, surface);
        if (context != IntPtr.Zero)
            LinuxEglNative.DestroyContext(display, context);
        if (ownsDisplay)
            LinuxEglNative.Terminate(display);
    }

    /// <summary>
    /// A context needs a surface to be made current, so an offscreen session has the smallest there is.
    /// Its frames are drawn into a texture.
    /// </summary>
    private static LinuxOpenGlCpuPresentSession CreateOffscreen() => Create(
        nativeDisplay: IntPtr.Zero,
        LinuxEglNative.EGL_PBUFFER_BIT,
        static (display, config) => LinuxEglNative.CreatePbufferSurface(
            display,
            config,
            [LinuxEglNative.EGL_WIDTH, 1, LinuxEglNative.EGL_HEIGHT, 1, LinuxEglNative.EGL_NONE]));

    private static LinuxOpenGlCpuPresentSession Create(
        IntPtr nativeDisplay,
        int surfaceType,
        Func<IntPtr, IntPtr, IntPtr> createSurface)
    {
        IntPtr display = LinuxEglNative.GetDisplay(nativeDisplay);
        if (display == IntPtr.Zero)
            throw EglFailure("eglGetDisplay");

        // A window brings an X display of its own, and EGL has one for each.
        bool isWindow = surfaceType == LinuxEglNative.EGL_WINDOW_BIT;
        IntPtr surface = IntPtr.Zero;
        IntPtr context = IntPtr.Zero;
        try
        {
            if (LinuxEglNative.Initialize(display, out _, out _) == LinuxEglNative.EGL_FALSE)
                throw EglFailure("eglInitialize");

            if (LinuxEglNative.BindApi(LinuxEglNative.EGL_OPENGL_API) == LinuxEglNative.EGL_FALSE)
                throw EglFailure("eglBindAPI(EGL_OPENGL_API)");

            IntPtr config = ChooseConfig(display, surfaceType);
            surface = createSurface(display, config);
            if (surface == IntPtr.Zero)
                throw EglFailure(isWindow ? "eglCreateWindowSurface" : "eglCreatePbufferSurface");

            context = CreateContext(display, config);
            if (!TryMakeCurrent(display, surface, context))
                throw EglFailure("eglMakeCurrent");

            LinuxOpenGlFunctions gl = LinuxOpenGlFunctions.LoadCurrentContext();
            LinuxOpenGlDriverInfo driverInfo = gl.GetDriverInfo();

            // Release the context from the creating thread. EGL contexts are
            // thread-affine, and the async render loop resumes draw/readback on
            // arbitrary thread-pool threads; leaving the context bound here makes
            // the next eglMakeCurrent fail with EGL_BAD_ACCESS. Each public
            // operation re-binds and releases around its own GL work.
            ReleaseCurrent(display);
            return new LinuxOpenGlCpuPresentSession(display, context, surface, gl, driverInfo, isWindow);
        }
        catch
        {
            Release(display, surface, context, ownsDisplay: isWindow);
            throw;
        }
    }

    private static IntPtr ChooseConfig(IntPtr display, int surfaceType)
    {
        int[] attributes =
        [
            LinuxEglNative.EGL_SURFACE_TYPE, surfaceType,
            LinuxEglNative.EGL_RENDERABLE_TYPE, LinuxEglNative.EGL_OPENGL_BIT,
            LinuxEglNative.EGL_RED_SIZE, 8,
            LinuxEglNative.EGL_GREEN_SIZE, 8,
            LinuxEglNative.EGL_BLUE_SIZE, 8,
            LinuxEglNative.EGL_ALPHA_SIZE, 8,
            LinuxEglNative.EGL_DEPTH_SIZE, 0,
            LinuxEglNative.EGL_STENCIL_SIZE, 0,
            LinuxEglNative.EGL_NONE,
        ];

        IntPtr[] configs = new IntPtr[1];
        if (LinuxEglNative.ChooseConfig(display, attributes, configs, configs.Length, out int count) == LinuxEglNative.EGL_FALSE || count == 0)
            throw EglFailure("eglChooseConfig");

        return configs[0];
    }

    private static IntPtr CreateContext(IntPtr display, IntPtr config)
    {
        int[][] candidates =
        [
            [
                LinuxEglNative.EGL_CONTEXT_MAJOR_VERSION, 3,
                LinuxEglNative.EGL_CONTEXT_MINOR_VERSION, 3,
                LinuxEglNative.EGL_CONTEXT_OPENGL_PROFILE_MASK, LinuxEglNative.EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT,
                LinuxEglNative.EGL_NONE,
            ],
            [
                LinuxEglNative.EGL_CONTEXT_MAJOR_VERSION, 3,
                LinuxEglNative.EGL_CONTEXT_MINOR_VERSION, 0,
                LinuxEglNative.EGL_NONE,
            ],
            [LinuxEglNative.EGL_NONE],
        ];

        foreach (int[] attributes in candidates)
        {
            IntPtr context = LinuxEglNative.CreateContext(display, config, IntPtr.Zero, attributes);
            if (context != IntPtr.Zero)
                return context;
        }

        throw EglFailure("eglCreateContext");
    }

    private void EnsureFramebuffer(int width, int height)
    {
        _width = width;
        _height = height;
        if (_texture != 0)
            return;

        _gl.GenTextures(1, out _texture);
        _gl.BindTexture(LinuxOpenGlFunctions.GL_TEXTURE_2D, _texture);
        _gl.TexParameteri(LinuxOpenGlFunctions.GL_TEXTURE_2D, LinuxOpenGlFunctions.GL_TEXTURE_MIN_FILTER, LinuxOpenGlFunctions.GL_LINEAR);
        _gl.TexParameteri(LinuxOpenGlFunctions.GL_TEXTURE_2D, LinuxOpenGlFunctions.GL_TEXTURE_MAG_FILTER, LinuxOpenGlFunctions.GL_LINEAR);
        _gl.TexParameteri(LinuxOpenGlFunctions.GL_TEXTURE_2D, LinuxOpenGlFunctions.GL_TEXTURE_WRAP_S, LinuxOpenGlFunctions.GL_CLAMP_TO_EDGE);
        _gl.TexParameteri(LinuxOpenGlFunctions.GL_TEXTURE_2D, LinuxOpenGlFunctions.GL_TEXTURE_WRAP_T, LinuxOpenGlFunctions.GL_CLAMP_TO_EDGE);
        _gl.GenFramebuffers(1, out _framebuffer);
    }

    private void Upload(BBitmap bitmap)
    {
        GCHandle pixels = bitmap.Pin();
        try
        {
            FillTexture(bitmap.Width, bitmap.Height, pixels.AddrOfPinnedObject());
        }
        finally
        {
            pixels.Free();
        }

        _gl.ThrowIfError("OpenGL texture upload");
    }

    /// <summary>
    /// Sets the texture's size and its pixels, unless they are yet to be drawn. The frame's top row is
    /// its first one, as in a bitmap; the blit to the window turns it over.
    /// </summary>
    private void FillTexture(int width, int height, IntPtr pixels)
    {
        _gl.BindTexture(LinuxOpenGlFunctions.GL_TEXTURE_2D, _texture);
        _gl.PixelStorei(LinuxOpenGlFunctions.GL_UNPACK_ALIGNMENT, 1);
        _gl.TexImage2D(
            LinuxOpenGlFunctions.GL_TEXTURE_2D,
            0,
            LinuxOpenGlFunctions.GL_RGBA8,
            width,
            height,
            0,
            LinuxOpenGlFunctions.GL_RGBA,
            LinuxOpenGlFunctions.GL_UNSIGNED_BYTE,
            pixels);
        _gl.BindFramebuffer(LinuxOpenGlFunctions.GL_FRAMEBUFFER, _framebuffer);
        _gl.FramebufferTexture2D(
            LinuxOpenGlFunctions.GL_FRAMEBUFFER,
            LinuxOpenGlFunctions.GL_COLOR_ATTACHMENT0,
            LinuxOpenGlFunctions.GL_TEXTURE_2D,
            _texture,
            0);
        uint status = _gl.CheckFramebufferStatus(LinuxOpenGlFunctions.GL_FRAMEBUFFER);
        if (status != LinuxOpenGlFunctions.GL_FRAMEBUFFER_COMPLETE)
            throw new LinuxOpenGlException($"OpenGL framebuffer is incomplete: 0x{status:X}.");
    }

    private void SetClearColor(BColor color) =>
        _gl.ClearColor(color.Rf, color.Gf, color.Bf, color.Af);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SwapIntervalProc(IntPtr display, int interval);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FinishProc();

    /// <summary>
    /// A function that Broiler.Native does not bind, or null from a driver that will not look up its core
    /// functions. The session does without it. Swapping then waits for the display, EGL's default.
    /// </summary>
    private static TDelegate? Load<TDelegate>(string name) where TDelegate : Delegate
    {
        IntPtr address = LinuxEglNative.GetProcAddress(name);
        return address == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<TDelegate>(address);
    }

    private void Show(int targetWidth, int targetHeight, bool vsync)
    {
        if (!_isWindow)
            return;

        BlitToDefaultFramebuffer(targetWidth, targetHeight);
        _swapInterval?.Invoke(_display, vsync ? 1 : 0);
        if (LinuxEglNative.SwapBuffers(_display, _surface) == LinuxEglNative.EGL_FALSE)
            throw EglFailure("eglSwapBuffers");

        _gl.Flush();
    }

    /// <summary>
    /// Copies the frame to the window, bottom row first, since OpenGL counts a window's rows from the
    /// bottom.
    /// </summary>
    private void BlitToDefaultFramebuffer(int targetWidth, int targetHeight)
    {
        _gl.BindFramebuffer(LinuxOpenGlFunctions.GL_READ_FRAMEBUFFER, _framebuffer);
        _gl.BindFramebuffer(LinuxOpenGlFunctions.GL_DRAW_FRAMEBUFFER, 0);
        _gl.Viewport(0, 0, targetWidth, targetHeight);
        _gl.ClearColor(0, 0, 0, 0);
        _gl.Clear(LinuxOpenGlFunctions.GL_COLOR_BUFFER_BIT);
        _gl.BlitFramebuffer(
            0,
            0,
            _width,
            _height,
            0,
            targetHeight,
            targetWidth,
            0,
            LinuxOpenGlFunctions.GL_COLOR_BUFFER_BIT,
            LinuxOpenGlFunctions.GL_NEAREST);
    }

    private void MakeCurrent()
    {
        if (!TryMakeCurrent(_display, _surface, _context))
            throw EglFailure("eglMakeCurrent");
    }

    private void ReleaseCurrent() => ReleaseCurrent(_display);

    /// <summary>
    /// Makes a context current, and says so to the one that was before. A script may be in the middle of
    /// drawing with WebGL on this thread.
    /// </summary>
    private static bool TryMakeCurrent(IntPtr display, IntPtr surface, IntPtr context)
    {
        if (LinuxEglNative.MakeCurrent(display, surface, surface, context) == LinuxEglNative.EGL_FALSE)
            return false;

        BCurrentContext.Changed(null);
        return true;
    }

    private static void ReleaseCurrent(IntPtr display)
    {
        if (LinuxEglNative.MakeCurrent(display, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != LinuxEglNative.EGL_FALSE)
            BCurrentContext.Changed(null);
    }

    private static LinuxOpenGlException EglFailure(string operation) =>
        new($"{operation} failed with EGL error 0x{LinuxEglNative.GetError():X}.");
}
