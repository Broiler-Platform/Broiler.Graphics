using Broiler.Graphics.Imaging;
using System;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// Texels from a caller: the memory of a script, a span from C#, a picture, or a buffer on the graphics card. They can also
/// be missing, and then the operation decides whether that is a mistake.
/// </summary>
internal readonly ref struct ClientBytes
{
    private readonly IWebGLClientMemory? _memory;
    private readonly ReadOnlySpan<byte> _bytes;

    /// <param name="memory">Null if there are no texels.</param>
    /// <param name="first">The first element that counts.</param>
    public ClientBytes(IWebGLClientMemory? memory, ulong first = 0)
    {
        _memory = memory;
        IsMissing = memory is null;
        if (memory is null)
            return;

        // An offset that no array can have leaves less than nothing.
        Offset = (long)Math.Min(first, long.MaxValue / 8) * ClientPart.SizeOf(memory.ElementType);
        ByteLength = memory.ByteLength - Offset;
    }

    /// <param name="memory">An array of the script.</param>
    /// <param name="first">The first element that counts.</param>
    /// <param name="count">How many elements count, or 0 for all from the first one on.</param>
    public ClientBytes(IWebGLClientMemory memory, ulong first, uint count)
    {
        _memory = ClientPart.Of(memory, first, count);
        IsBeyondEnd = _memory is null;
        ByteLength = _memory?.ByteLength ?? 0;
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

    /// <param name="buffer">What is bound to <c>PIXEL_UNPACK_BUFFER</c>, or null if that is nothing.</param>
    /// <param name="offset">Where the texels begin in the buffer.</param>
    /// <param name="length">How many bytes the page says that there are, if it does.</param>
    public ClientBytes(WebGLBuffer? buffer, long offset, int? length = null)
    {
        IsInBuffer = true;
        Buffer = buffer;
        Offset = offset;
        ByteLength = length ?? (buffer?.ByteLength ?? 0) - offset;
    }

    public bool IsMissing { get; }

    /// <summary>Whether the page wants elements of an array that the array does not have.</summary>
    public bool IsBeyondEnd { get; }

    /// <summary>
    /// Whether the texels come from an image, a canvas or something like that. They go into the format that the page
    /// wants, so there is always enough.
    /// </summary>
    public bool IsPicture { get; }

    public BBitmap? Picture { get; }

    /// <summary>Whether the page has said where in a buffer they are. The driver copies them from there itself.</summary>
    public bool IsInBuffer { get; }

    public WebGLBuffer? Buffer { get; }

    /// <summary>Where they begin in the buffer, or in the memory of the script.</summary>
    public long Offset { get; }

    /// <summary>How many bytes there are. Less than nothing, if an offset lies beyond the end of its buffer.</summary>
    public long ByteLength { get; }

    /// <summary>Whether it is the right kind of array for texels of a type. A span and a buffer have no kind.</summary>
    public bool Suits(uint type) => _memory is null || TexelLayout.IsArrayFor(type, _memory.ElementType);

    public void CopyTo(long offset, Span<byte> destination)
    {
        if (_memory is null)
            _bytes.Slice((int)offset, destination.Length).CopyTo(destination);
        else
            _memory.CopyTo(Offset + offset, destination);
    }
}

/// <summary>A part of an image: where it begins, and how large it is. In a flat image, it is one texel deep.</summary>
internal readonly record struct TexelBox(int X, int Y, int Z, int Width, int Height, int Depth)
{
    /// <summary>A whole image.</summary>
    public TexelBox(int width, int height, int depth = 1) : this(0, 0, 0, width, height, depth)
    {
    }

    public bool IsEmpty => Width == 0 || Height == 0 || Depth == 0;
}
