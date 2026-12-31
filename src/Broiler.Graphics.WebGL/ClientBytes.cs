using System;

namespace Broiler.Graphics.WebGL;

/// <summary>Bytes from a caller: the memory of a script, or a span from C#.</summary>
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
