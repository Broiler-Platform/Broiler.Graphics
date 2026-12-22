using Broiler.Graphics.Imaging;
using Broiler.Graphics.RenderList;
using System;

namespace Broiler.Graphics.Rendering;

/// <summary>A presentation surface owns its reusable CPU raster target.</summary>
internal interface ICpuRenderSurface
{
    BCpuFrameBuffer CpuFrame { get; }
}

/// <summary>Where the CPU draws a presentation surface's frames, and what it can read back of them.</summary>
internal sealed class BCpuFrameBuffer : IDisposable
{
    private BImageSurface? _surface;

    // A frame that was drawn elsewhere.
    private BBitmap? _copy;

    // The frame to read back: the copy, or what was drawn here.
    private BBitmap? _kept;

    internal bool HasFrame => _kept is not null;

    /// <summary>Returns borrowed pixels, valid until the next render or disposal.</summary>
    internal BBitmap Render(BImageRenderer renderer, BSurfaceDescriptor descriptor,
        BRenderList renderList, BFrameContext frameContext)
    {
        // What was drawn here is about to be drawn over.
        if (_copy is null)
            _kept = null;

        if (_surface is null)
            _surface = new BImageSurface(descriptor);
        else if (_surface.Size != descriptor.Size || _surface.DpiScale != descriptor.DpiScale)
            _surface.Resize(descriptor.Size, descriptor.DpiScale);

        renderer.Render(_surface, renderList, frameContext);
        return _surface.Bitmap;
    }

    /// <summary>
    /// Keeps a presented frame for reading back. One that was drawn here stays where it is until the
    /// next one. Any other is the caller's to change, and is copied.
    /// </summary>
    internal void Keep(BBitmap frame)
    {
        if (ReferenceEquals(frame, _surface?.Bitmap))
        {
            _copy?.Dispose();
            _copy = null;
            _kept = frame;
        }
        else
        {
            frame.CopyTo(ref _copy);
            _kept = _copy;
        }
    }

    /// <summary>Forgets a frame that is out of date, or that the GPU has a newer one than.</summary>
    internal void Forget()
    {
        _copy?.Dispose();
        _copy = null;
        _kept = null;
    }

    /// <summary>A copy of the frame for the caller to own, or null if there is none.</summary>
    internal BBitmap? CopyFrame() => _kept?.Copy();

    public void Dispose()
    {
        Forget();
        _surface?.Dispose();
        _surface = null;
    }
}
