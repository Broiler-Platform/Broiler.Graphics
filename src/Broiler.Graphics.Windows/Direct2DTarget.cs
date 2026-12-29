using static Broiler.Native.Windows.Direct2D.D2DNative;
using static Broiler.Native.Windows.Direct2D.Direct2DSurfaceApi;
using System;
using Broiler.Graphics.Rendering;
using Broiler.Native.Windows.Direct2D;

namespace Broiler.Graphics.Windows;

/// <summary>What a window's surface and an off-screen one have in common: a device context and the bitmap it draws into.</summary>
internal static class Direct2DTarget
{
    /// <summary>Creates an <c>ID2D1DeviceContext</c>, which the caller has to release.</summary>
    internal static IntPtr CreateDeviceContext(Direct2DDevice device)
    {
        CreateDeviceContextProc createContext =
            ComVtable.Method<CreateDeviceContextProc>(device.D2DDevice.Pointer, D2DNative.VtblCreateDeviceContext);
        int hr = createContext(
            device.D2DDevice.Pointer,
            D2DNative.D2D1_DEVICE_CONTEXT_OPTIONS.NONE,
            out IntPtr context);
        NativeMethods.ThrowIfFailed(hr, "ID2D1Device::CreateDeviceContext");
        return context;
    }

    /// <summary>The properties of a bitmap that holds what a surface shows.</summary>
    internal static D2DNative.D2D1_BITMAP_PROPERTIES1 BitmapProperties(BSurfaceDescriptor surface, D2DNative.D2D1_BITMAP_OPTIONS options) => new()
    {
        PixelFormat = new D2DNative.D2D1_PIXEL_FORMAT
        {
            Format = ToDxgiFormat(surface.PixelFormat),
            AlphaMode = surface.EnableTransparency
                ? D2DNative.D2D1_ALPHA_MODE.PREMULTIPLIED
                : D2DNative.D2D1_ALPHA_MODE.IGNORE,
        },
        DpiX = ToDpi(surface.DpiScale),
        DpiY = ToDpi(surface.DpiScale),
        BitmapOptions = options,
        ColorContext = IntPtr.Zero,
    };

    /// <summary>Has a context draw into a bitmap, or into none.</summary>
    internal static void SetTarget(IntPtr context, IntPtr target)
    {
        SetTargetProc setTarget = ComVtable.Method<SetTargetProc>(context, D2DNative.VtblSetTarget);
        setTarget(context, target);
    }

    internal static void SetDpi(IntPtr context, double dpiScale)
    {
        float dpi = ToDpi(dpiScale);
        SetDpiProc setDpi = ComVtable.Method<SetDpiProc>(context, D2DNative.VtblSetDpi);
        setDpi(context, dpi, dpi);
    }

    internal static DxgiNative.DXGI_FORMAT ToDxgiFormat(BPixelFormat pixelFormat) => pixelFormat switch
    {
        BPixelFormat.Bgra8 => DxgiNative.DXGI_FORMAT.B8G8R8A8_UNORM,
        BPixelFormat.Rgba8 => DxgiNative.DXGI_FORMAT.R8G8B8A8_UNORM,
        _ => throw new ArgumentOutOfRangeException(nameof(pixelFormat), pixelFormat, "Unsupported pixel format."),
    };

    private static float ToDpi(double dpiScale) => (float)(96.0 * dpiScale);
}
