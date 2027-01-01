using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL;

/// <summary>Captures what a vertex shader makes of its vertices, and remembers the buffers for that.</summary>
public sealed class WebGLTransformFeedback : WebGLObject
{
    internal WebGLTransformFeedback(WebGLContext context, uint name, int buffers) : base(context, name) => Capture = new Capture(name, buffers);

    internal Capture Capture { get; }
}

/// <summary>What an object for transform feedback does now, or the one that each context has.</summary>
/// <param name="name">The driver's number for it.</param>
/// <param name="buffers">How many buffers it can fill at the same time.</param>
internal sealed class Capture(uint name, int buffers)
{
    public uint Name { get; } = name;

    public BufferRange[] Buffers { get; } = new BufferRange[buffers];

    /// <summary>What is drawn while it runs: <c>POINTS</c>, <c>LINES</c> or <c>TRIANGLES</c>.</summary>
    public uint Mode { get; private set; }

    /// <summary>The program whose vertices it takes, or null if it does not run.</summary>
    public WebGLProgram? Program { get; private set; }

    public bool IsActive => Program is not null;

    public bool IsPaused { get; set; }

    /// <summary>For how many more vertices there is room in the buffers.</summary>
    public long VerticesLeft { get; set; }

    /// <summary>The buffers that it has had since the beginning. The page can delete them, and then they are in no place any more.</summary>
    private WebGLBuffer[] _held = [];

    private readonly List<WebGLBuffer> _deleted = [];

    /// <summary>How many of the buffers the program fills.</summary>
    public int Filled { get; private set; }

    public void Begin(uint mode, WebGLProgram program, int filled, long room)
    {
        Mode = mode;
        Program = program;
        IsPaused = false;
        Filled = filled;
        VerticesLeft = room;
        program.Captures++;
        _held = [.. Buffers.Select(range => range.Buffer).OfType<WebGLBuffer>().Distinct()];
        foreach (WebGLBuffer buffer in _held)
            buffer.Captures++;
    }

    /// <summary>Whether the driver has to have a buffer until the end, although the page deletes it now.</summary>
    public bool Keeps(WebGLBuffer buffer)
    {
        if (!_held.Contains(buffer))
            return false;

        _deleted.Add(buffer);
        return true;
    }

    /// <returns>The buffers that the page has deleted in the meantime.</returns>
    public IReadOnlyList<WebGLBuffer> End()
    {
        if (Program is { } program)
            program.Captures--;
        Program = null;
        IsPaused = false;
        foreach (WebGLBuffer buffer in _held)
            buffer.Captures--;
        WebGLBuffer[] deleted = [.. _deleted];
        _held = [];
        _deleted.Clear();
        return deleted;
    }
}
