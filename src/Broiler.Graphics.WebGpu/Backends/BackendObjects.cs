using System;

namespace Broiler.Graphics.WebGpu.Backends;

// The kinds of things that a backend creates. To the core they say nothing but what they are. A backend finds its own class behind them.

/// <summary>A buffer.</summary>
/// <remarks>
/// The CPU reaches the bytes only if the buffer was created with <see cref="GpuBufferUsage.MapRead"/> or
/// <see cref="GpuBufferUsage.MapWrite"/>, and the core asks for them only while the GPU has nothing to do with the buffer. What a
/// submission has written can be read once it has finished, and what was written here is there for the submissions that follow.
/// </remarks>
public interface IGpuBackendBuffer : IDisposable
{
    /// <summary>Copies bytes out of the buffer.</summary>
    void Read(ulong offset, Span<byte> destination);

    /// <summary>Copies bytes into the buffer.</summary>
    void Write(ulong offset, ReadOnlySpan<byte> source);
}

/// <summary>A texture.</summary>
public interface IGpuBackendTexture : IDisposable;

/// <summary>A view of a texture.</summary>
public interface IGpuBackendTextureView : IDisposable;

/// <summary>A sampler.</summary>
public interface IGpuBackendSampler : IDisposable;

/// <summary>A query set.</summary>
public interface IGpuBackendQuerySet : IDisposable;

/// <summary>A bind group layout.</summary>
public interface IGpuBackendBindGroupLayout : IDisposable;

/// <summary>A bind group.</summary>
public interface IGpuBackendBindGroup : IDisposable;

/// <summary>A pipeline layout.</summary>
public interface IGpuBackendPipelineLayout : IDisposable;

/// <summary>A compute pipeline.</summary>
public interface IGpuBackendComputePipeline : IDisposable;

/// <summary>A render pipeline.</summary>
public interface IGpuBackendRenderPipeline : IDisposable;

/// <summary>What a backend answers when it is to create something: the thing, or the reason why there is none.</summary>
public readonly struct Created<T>
    where T : class, IDisposable
{
    private Created(T? thing, CreationFailure? failure)
    {
        Thing = thing;
        Failure = failure;
    }

    public T? Thing { get; }

    public CreationFailure? Failure { get; }

    public static implicit operator Created<T>(T thing) => new(thing, null);

    public static implicit operator Created<T>(CreationFailure failure) => new(null, failure);
}

/// <summary>Why something could not be created.</summary>
/// <param name="message">What went wrong. The page gets to read this, so it must not tell which graphics card or driver there is.</param>
public sealed class CreationFailure(string message)
{
    public string Message { get; } = message;

    /// <summary>
    /// There is not enough memory, or not enough of something else that comes back when other things are disposed. The core then sees
    /// to it that whatever is no longer needed goes back, and asks once more.
    /// </summary>
    public static CreationFailure OutOfMemory { get; } = new("There is not enough memory.") { Kind = GpuErrorFilter.OutOfMemory };

    /// <summary>What kind of error it becomes. By the time a backend is asked, the application has made no mistake any more.</summary>
    internal GpuErrorFilter Kind { get; private init; } = GpuErrorFilter.Internal;

    /// <summary>The application has made a mistake, and the core has found it.</summary>
    internal static CreationFailure Mistake(string message) => new(message) { Kind = GpuErrorFilter.Validation };

    /// <summary>Something else could not be created that is needed for this.</summary>
    internal static CreationFailure Because(GpuError error) => new(error.Message) { Kind = error.Kind };
}
