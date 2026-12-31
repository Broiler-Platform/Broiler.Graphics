using Broiler.Native.OpenGLES;
using System;
using System.Diagnostics.CodeAnalysis;

namespace Broiler.Graphics.WebGL;

/// <summary>A context of the graphics driver.</summary>
/// <param name="Handle">The context.</param>
/// <param name="Surface">A surface of one pixel for drivers that cannot do without, or zero.</param>
internal readonly record struct NativeContext(nint Handle, nint Surface);

/// <summary>Opens the driver that a host has asked for, or says why there is none.</summary>
internal delegate bool NativeDriverOpener(WebGLDeviceOptions options, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic);

/// <summary>
/// What the layer needs from EGL or from WGL: contexts that no window shows, and the addresses of the
/// commands.
/// </summary>
internal abstract class NativeDriver : IDisposable
{
    /// <summary>
    /// Whether the driver says that it can create contexts that keep to their buffers and report a reset.
    /// </summary>
    public abstract bool HasRobustContexts { get; }

    /// <summary>Creates a context, which is not current yet.</summary>
    public abstract bool TryCreateContext(bool isRobust, out NativeContext context, out string diagnostic);

    /// <summary>Makes a context current on this thread.</summary>
    public abstract bool TryMakeCurrent(NativeContext context, out string diagnostic);

    /// <summary>Leaves this thread without a current context.</summary>
    public abstract void ReleaseCurrent();

    /// <summary>Destroys a context, with everything in it. It must not be current on another thread.</summary>
    public abstract void DestroyContext(NativeContext context);

    /// <summary>The address of a command, or zero.</summary>
    public abstract nint GetProcAddress(string name);

    /// <inheritdoc/>
    public virtual void Dispose()
    {
    }

    /// <summary>Opens the driver for the options on this system.</summary>
    public static bool TryOpen(WebGLDeviceOptions options, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
    {
        driver = null;
        bool isDesktop = options.NativeApi == WebGLNativeApi.DesktopOpenGL;
        if (options.LibraryDirectory is { } directory)
        {
            try
            {
                return EglDriver.TryOpen(GlesLibrary.OpenFrom(directory), isDesktop, out driver, out diagnostic);
            }
            catch (GlesException exception)
            {
                diagnostic = exception.Message;
                return false;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            if (options.NativeApi != WebGLNativeApi.OpenGLES)
                return WglDriver.TryOpen(out driver, out diagnostic);

            diagnostic = "Windows brings no OpenGL ES driver. Name a folder with one, or use desktop OpenGL.";
            return false;
        }

        return GlesLibrary.TryOpenSystem(out GlesLibrary? library, out diagnostic) &&
            EglDriver.TryOpen(library, isDesktop, out driver, out diagnostic);
    }
}
