using System;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// Memory of the script that calls, such as a typed array. An operation first checks everything else, and
/// only then copies, and only the part that it needs. A call that fails costs no copy.
/// </summary>
public interface IWebGLClientMemory
{
    /// <summary>What the script takes the bytes for. Some operations insist on a certain type.</summary>
    WebGLElementType ElementType { get; }

    /// <summary>How many bytes there are.</summary>
    long ByteLength { get; }

    /// <summary>
    /// Copies bytes out of the script's memory. The range lies within <see cref="ByteLength"/>. If this throws, the operation ends
    /// there, and the exception comes out of it. For one about too little memory, there is
    /// <see cref="WebGLContext.RecordOutOfMemory"/>.
    /// </summary>
    void CopyTo(long offset, Span<byte> destination);

    /// <summary>Copies bytes into the script's memory. The range lies within <see cref="ByteLength"/>.</summary>
    void CopyFrom(long offset, ReadOnlySpan<byte> source);
}

/// <summary>The type of the elements in a script's memory.</summary>
public enum WebGLElementType
{
    /// <summary>No type of their own: an <c>ArrayBuffer</c> or a <c>DataView</c>.</summary>
    None,

    /// <summary><c>Int8Array</c></summary>
    Int8,

    /// <summary><c>Uint8Array</c></summary>
    Uint8,

    /// <summary><c>Uint8ClampedArray</c></summary>
    Uint8Clamped,

    /// <summary><c>Int16Array</c></summary>
    Int16,

    /// <summary><c>Uint16Array</c></summary>
    Uint16,

    /// <summary><c>Int32Array</c></summary>
    Int32,

    /// <summary><c>Uint32Array</c></summary>
    Uint32,

    /// <summary><c>Float16Array</c></summary>
    Float16,

    /// <summary><c>Float32Array</c></summary>
    Float32,

    /// <summary><c>Float64Array</c></summary>
    Float64,

    /// <summary><c>BigInt64Array</c></summary>
    BigInt64,

    /// <summary><c>BigUint64Array</c></summary>
    BigUint64,
}
