using Broiler.Native.Windows.OpenGL;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using static Broiler.Native.Windows.OpenGL.WglNative;

namespace Broiler.Graphics.WebGL;

/// <summary>Contexts from WGL: desktop OpenGL from the driver of a Windows PC's graphics card.</summary>
/// <remarks>
/// WGL needs a window, even if nothing is shown. Windows destroys it when the thread that made it ends. So
/// the device has to be created on a thread that lives as long as the device.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class WglDriver : NativeDriver
{
    private readonly WglDisplay _display;

    private WglDriver(WglDisplay display) => _display = display;

    public override bool HasRobustContexts => _display.HasRobustness;

    public static bool TryOpen([NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
    {
        try
        {
            driver = new WglDriver(WglDisplay.Open());
            diagnostic = "";
            return true;
        }
        catch (WindowsOpenGlException exception)
        {
            driver = null;
            diagnostic = exception.Message;
            return false;
        }
    }

    public override bool TryCreateContext(bool isRobust, out NativeContext context, out string diagnostic)
    {
        int[] version =
        [
            WGL_CONTEXT_MAJOR_VERSION_ARB, 4, WGL_CONTEXT_MINOR_VERSION_ARB, 3,
            WGL_CONTEXT_PROFILE_MASK_ARB, WGL_CONTEXT_CORE_PROFILE_BIT_ARB,
        ];
        int[] robustness =
        [
            WGL_CONTEXT_FLAGS_ARB, WGL_CONTEXT_ROBUST_ACCESS_BIT_ARB,
            WGL_CONTEXT_RESET_NOTIFICATION_STRATEGY_ARB, WGL_LOSE_CONTEXT_ON_RESET_ARB,
        ];
        try
        {
            context = new NativeContext(_display.CreateContext([.. version, .. isRobust ? robustness : []]), 0);
            diagnostic = "";
            return true;
        }
        catch (WindowsOpenGlException exception)
        {
            context = default;
            diagnostic = $"There is no context for OpenGL 4.3. {exception.Message}";
            return false;
        }
    }

    public override bool TryMakeCurrent(NativeContext context, out string diagnostic)
    {
        bool isCurrent = _display.MakeCurrent(context.Handle);
        diagnostic = isCurrent ? "" : "wglMakeCurrent failed.";
        return isCurrent;
    }

    public override void ReleaseCurrent() => _display.MakeCurrent(0);

    public override void DestroyContext(NativeContext context) => _display.DeleteContext(context.Handle);

    public override nint GetProcAddress(string name) => _display.GetProcAddress(name);

    public override void Dispose() => _display.Dispose();
}
