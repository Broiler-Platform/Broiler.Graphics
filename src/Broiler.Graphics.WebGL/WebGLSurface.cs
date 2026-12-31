using Broiler.Graphics.Rendering;
using System;
using System.Threading;

namespace Broiler.Graphics.WebGL;

/// <summary>The drawing buffer of a context, for whoever paints the page.</summary>
internal sealed class WebGLSurface(WebGLContext context) : ILiveSurface
{
    private long _version = 1;

    /// <summary>Whether somebody has the picture of this version. Only who has the context may touch this.</summary>
    private bool _wasTaken;

    public ulong Id { get; } = ILiveSurface.NewId();

    public int PixelWidth => context.DrawingBufferWidth;

    public int PixelHeight => context.DrawingBufferHeight;

    public long ContentVersion => Volatile.Read(ref _version);

    public BSurfaceAlpha Alpha => !context.Attributes.Alpha ? BSurfaceAlpha.Opaque
        : context.Attributes.PremultipliedAlpha ? BSurfaceAlpha.Premultiplied
        : BSurfaceAlpha.Straight;

    public bool TryCopyFrame(int width, int height, Span<byte> rgba, int stride) => context.TryPresent(width, height, rgba, stride);

    /// <summary>Somebody has copied the picture.</summary>
    public void Taken() => _wasTaken = true;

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
