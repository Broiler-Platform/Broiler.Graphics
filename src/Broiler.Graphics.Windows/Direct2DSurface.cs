using static Broiler.Native.Windows.Direct2D.Direct2DSurfaceApi;
using System;
using System.Runtime.InteropServices;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Rendering;
using Broiler.Native.Windows.Direct2D;

namespace Broiler.Graphics.Windows;

internal interface IDirect2DSurface : IBroilerSurface
{
    IntPtr Context { get; }

    void Present(bool vsync);
}

/// <summary>
/// A Direct2D-backed drawable surface. Owns the DXGI swap chain and the Direct2D device-context /
/// target bitmap derived from it. Public members are safe; native handles stay internal.
/// </summary>
internal sealed class Direct2DSurface : IDirect2DSurface
{

    private const uint BufferCount = 2;

    private readonly Direct2DDevice _device;
    private readonly IntPtr _hwnd;

    // --- Native object slots (where each per-surface DirectX object lives) ---
    private readonly ComPtr _swapChain = new();     // IDXGISwapChain1
    private readonly ComPtr _d2dContext = new();    // ID2D1DeviceContext
    private readonly ComPtr _targetBitmap = new();  // ID2D1Bitmap1 (bound to the back buffer)

    private BSurfaceDescriptor _descriptor;
    private bool _disposed;

    internal Direct2DSurface(Direct2DDevice device, BSurfaceDescriptor descriptor, IntPtr hwnd = default)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _hwnd = hwnd;
        _descriptor = descriptor.Validated();

        try
        {
            CreateSwapChainResources();
        }
        catch
        {
            ReleaseNativeResources();
            throw;
        }
    }

    public BSize Size => _descriptor.Size;

    public double DpiScale => _descriptor.DpiScale;

    public IntPtr Context => _d2dContext.Pointer;

    public void Resize(BSize size, double dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        BSurfaceDescriptor requested = (_descriptor with { Size = size, DpiScale = dpiScale }).Validated();

        // The buffers are sized in pixels, so a resize that lands on the same pixel extent has
        // nothing to do - and tearing down the D2D target bitmap only to rebuild an identical one
        // is what a drag would pay for on every step. Linux and the browser both guard this
        // already; Windows was the one backend that did not. The scale is part of the test because
        // the target bitmap carries the DPI, so the same pixels at a new scale still need rebuilding.
        bool unchanged = requested.DpiScale.Equals(_descriptor.DpiScale) &&
            requested.PixelWidth == _descriptor.PixelWidth &&
            requested.PixelHeight == _descriptor.PixelHeight;
        _descriptor = requested;
        if (unchanged)
            return;

        ReleaseSizeDependentResources();

        ResizeBuffersProc resize =
            ComVtable.Method<ResizeBuffersProc>(_swapChain.Pointer, DxgiNative.VtblResizeBuffers);
        int hr = resize(
            _swapChain.Pointer,
            BufferCount,
            (uint)_descriptor.PixelWidth,
            (uint)_descriptor.PixelHeight,
            Direct2DTarget.ToDxgiFormat(_descriptor.PixelFormat),
            0);
        ThrowIfDeviceLost(hr, "IDXGISwapChain1::ResizeBuffers");
        NativeMethods.ThrowIfFailed(hr, "IDXGISwapChain1::ResizeBuffers");

        CreateSizeDependentResources();
    }

    private void CreateSwapChainResources()
    {
        var desc = new DxgiNative.DXGI_SWAP_CHAIN_DESC1
        {
            Width = (uint)_descriptor.PixelWidth,
            Height = (uint)_descriptor.PixelHeight,
            Format = Direct2DTarget.ToDxgiFormat(_descriptor.PixelFormat),
            Stereo = 0,
            SampleDesc = new DxgiNative.DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            BufferUsage = DxgiNative.DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount = BufferCount,

            // NONE for a window, so a frame the app has not redrawn yet is shown at its own size
            // in the corner rather than rubber-sheeted over the new one. STRETCH is what made a
            // live resize distort every control - a 100 DIP button drawn wider than 100 DIP for
            // as long as the drag lasted - because the compositor scaled the last presented frame
            // to whatever the window had become. A composition swap chain has no choice: DXGI
            // only accepts STRETCH from CreateSwapChainForComposition.
            Scaling = _hwnd == IntPtr.Zero
                ? DxgiNative.DXGI_SCALING.STRETCH
                : DxgiNative.DXGI_SCALING.NONE,
            SwapEffect = DxgiNative.DXGI_SWAP_EFFECT.FLIP_SEQUENTIAL,
            AlphaMode = _descriptor.EnableTransparency
                ? DxgiNative.DXGI_ALPHA_MODE.PREMULTIPLIED
                : DxgiNative.DXGI_ALPHA_MODE.IGNORE,
            Flags = 0,
        };

        int hr;
        if (_hwnd == IntPtr.Zero)
        {
            CreateSwapChainForCompositionProc createSwapChain =
                ComVtable.Method<CreateSwapChainForCompositionProc>(
                    _device.DxgiFactory.Pointer,
                    DxgiNative.VtblCreateSwapChainForComposition);
            hr = createSwapChain(
                _device.DxgiFactory.Pointer,
                _device.D3DDevice.Pointer,
                ref desc,
                IntPtr.Zero,
                out IntPtr swapChain);
            NativeMethods.ThrowIfFailed(hr, "IDXGIFactory2::CreateSwapChainForComposition");
            _swapChain.Attach(swapChain);
        }
        else
        {
            CreateSwapChainForHwndProc createSwapChain =
                ComVtable.Method<CreateSwapChainForHwndProc>(
                    _device.DxgiFactory.Pointer,
                    DxgiNative.VtblCreateSwapChainForHwnd);
            hr = createSwapChain(
                _device.DxgiFactory.Pointer,
                _device.D3DDevice.Pointer,
                _hwnd,
                ref desc,
                IntPtr.Zero,
                IntPtr.Zero,
                out IntPtr swapChain);
            NativeMethods.ThrowIfFailed(hr, "IDXGIFactory2::CreateSwapChainForHwnd");
            _swapChain.Attach(swapChain);
        }

        _d2dContext.Attach(Direct2DTarget.CreateDeviceContext(_device));

        CreateSizeDependentResources();
    }

    private void CreateSizeDependentResources()
    {
        using var backBuffer = new ComPtr();
        Guid surfaceId = DxgiNative.IID_IDXGISurface;
        GetBufferProc getBuffer = ComVtable.Method<GetBufferProc>(_swapChain.Pointer, DxgiNative.VtblGetBuffer);
        int hr = getBuffer(_swapChain.Pointer, 0, ref surfaceId, out IntPtr surface);
        NativeMethods.ThrowIfFailed(hr, "IDXGISwapChain1::GetBuffer");
        backBuffer.Attach(surface);

        D2DNative.D2D1_BITMAP_PROPERTIES1 properties = Direct2DTarget.BitmapProperties(
            _descriptor,
            D2DNative.D2D1_BITMAP_OPTIONS.TARGET | D2DNative.D2D1_BITMAP_OPTIONS.CANNOT_DRAW);

        CreateBitmapFromDxgiSurfaceProc createBitmap =
            ComVtable.Method<CreateBitmapFromDxgiSurfaceProc>(
                _d2dContext.Pointer,
                D2DNative.VtblCreateBitmapFromDxgiSurface);
        hr = createBitmap(_d2dContext.Pointer, backBuffer.Pointer, ref properties, out IntPtr targetBitmap);
        NativeMethods.ThrowIfFailed(hr, "ID2D1DeviceContext::CreateBitmapFromDxgiSurface");
        _targetBitmap.Attach(targetBitmap);

        Direct2DTarget.SetDpi(_d2dContext.Pointer, _descriptor.DpiScale);
        Direct2DTarget.SetTarget(_d2dContext.Pointer, _targetBitmap.Pointer);
    }

    private void ReleaseSizeDependentResources()
    {
        if (!_d2dContext.IsNull)
            Direct2DTarget.SetTarget(_d2dContext.Pointer, IntPtr.Zero);

        _targetBitmap.Release();
    }

    /// <summary>Presents the current back buffer. Maps DXGI device-removed errors to a Core exception.</summary>
    public void Present(bool vsync)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        PresentProc present = ComVtable.Method<PresentProc>(_swapChain.Pointer, DxgiNative.VtblPresent);
        int hr = present(_swapChain.Pointer, vsync ? 1u : 0u, 0);
        ThrowIfDeviceLost(hr, "IDXGISwapChain1::Present");
        NativeMethods.ThrowIfFailed(hr, "IDXGISwapChain1::Present");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        ReleaseNativeResources();
    }

    private void ReleaseNativeResources()
    {
        ReleaseSizeDependentResources();
        _d2dContext.Dispose();
        _swapChain.Dispose();
    }

    private static void ThrowIfDeviceLost(int hr, string what)
    {
        if (hr == DxgiNative.DXGI_ERROR_DEVICE_REMOVED || hr == DxgiNative.DXGI_ERROR_DEVICE_RESET)
            throw new BDeviceLostException($"{what} failed because the graphics device was lost.", hr);
    }
}
