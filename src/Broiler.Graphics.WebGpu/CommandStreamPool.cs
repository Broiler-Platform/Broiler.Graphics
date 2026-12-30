using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>The streams of a device, and the memory that they share.</summary>
/// <remarks>
/// A stream comes back when the GPU has finished with it. One that was never submitted, or that belongs to a render bundle, does not
/// come back. It is ordinary memory, so nothing is lost with it.
/// </remarks>
internal sealed class CommandStreamPool
{
    private const int TrimInterval = 256;

    private readonly Pool<CommandStream> _streams;
    private readonly Pool<CommandStream.Record[]> _records = ChunkedList<CommandStream.Record>.CreatePool();
    private readonly Pool<CommandStream.Use[]> _uses = ChunkedList<CommandStream.Use>.CreatePool();
    private readonly Pool<uint[]> _words = ChunkedList<uint>.CreatePool();
    private int _returned;

    public CommandStreamPool() => _streams = new Pool<CommandStream>(() => new CommandStream(_records, _uses, _words));

    /// <summary>An empty stream to record into.</summary>
    public CommandStream Rent() => _streams.Rent();

    public void Return(CommandStream stream)
    {
        stream.Clear();
        _streams.Return(stream);
        if (++_returned % TrimInterval != 0)
            return;

        _streams.Trim();
        _records.Trim();
        _uses.Trim();
        _words.Trim();
    }
}
