using Broiler.Graphics.Rendering;
using System;
using System.Threading;

namespace Broiler.Graphics.WebGL;

/// <summary>The drawing buffer of a context, for whoever paints the page.</summary>
internal sealed class WebGLSurface(WebGLContext context) : ILiveSurface
{
    private long _version = 1;
    private bool _wasTaken;

    public ulong Id { get; } = ILiveSurface.NewId();

    public int PixelWidth => context.DrawingBufferWidth;

    public int PixelHeight => context.DrawingBufferHeight;

    public long ContentVersion => Volatile.Read(ref _version);

    public BSurfaceAlpha Alpha => !context.Attributes.Alpha ? BSurfaceAlpha.Opaque
        : context.Attributes.PremultipliedAlpha ? BSurfaceAlpha.Premultiplied
        : BSurfaceAlpha.Straight;

    public bool TryCopyFrame(Span<byte> rgba, int stride)
    {
        if (!context.TryPresent(rgba, stride))
            return false;

        _wasTaken = true;
        return true;
    }

    /// <summary>
    /// The page has drawn. The version moves only once for each picture that somebody takes, however many
    /// draws there are.
    /// </summary>
    public void Changed()
    {
        if (!_wasTaken)
            return;

        _wasTaken = false;
        Volatile.Write(ref _version, _version + 1);
    }
}
