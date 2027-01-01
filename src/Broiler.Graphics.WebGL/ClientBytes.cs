using Broiler.Graphics.Imaging;
using System;

namespace Broiler.Graphics.WebGL;

/// <summary>Texels from a caller: the memory of a script, a span from C#, or a picture.</summary>
internal readonly ref struct ClientBytes
{
    private readonly IWebGLClientMemory? _memory;
    private readonly ReadOnlySpan<byte> _bytes;

    public ClientBytes(IWebGLClientMemory memory)
    {
        _memory = memory;
        ByteLength = memory.ByteLength;
    }

    public ClientBytes(ReadOnlySpan<byte> bytes)
    {
        _bytes = bytes;
        ByteLength = bytes.Length;
    }

    /// <param name="picture">Null if there is an image, but it has no pixels.</param>
    public ClientBytes(BBitmap? picture)
    {
        IsPicture = true;
        Picture = picture;
        ByteLength = long.MaxValue;
    }

    /// <summary>
    /// Whether the texels come from an image, a canvas or something like that. They go into the format that the page
    /// wants, so there is always enough.
    /// </summary>
    public bool IsPicture { get; }

    public BBitmap? Picture { get; }

    public long ByteLength { get; }

    /// <summary>Whether it is the right kind of array for texels of a type. A span has no kind.</summary>
    public bool Suits(uint type) => _memory is null || TextureFormat.IsArrayFor(type, _memory.ElementType);

    public void CopyTo(long offset, Span<byte> destination)
    {
        if (_memory is null)
            _bytes.Slice((int)offset, destination.Length).CopyTo(destination);
        else
            _memory.CopyTo(offset, destination);
    }
}
