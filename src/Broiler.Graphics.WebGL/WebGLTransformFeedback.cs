using System;
using System.Collections.Generic;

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
    private readonly WebGLBuffer?[] _held = new WebGLBuffer?[buffers];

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

        // None of them is in two places, because the caller has refused that.
        for (int i = 0; i < _held.Length; i++)
        {
            _held[i] = Buffers[i].Buffer;
            if (_held[i] is { } buffer)
                buffer.Captures++;
        }
    }

    /// <summary>Whether the driver has to have a buffer until the end, although the page deletes it now.</summary>
    public bool Keeps(WebGLBuffer buffer)
    {
        if (Array.IndexOf(_held, buffer) < 0)
            return false;

        _deleted.Add(buffer);
        return true;
    }

    /// <summary>The buffers are free again. Those that the page has deleted in the meantime can go now.</summary>
    public void End()
    {
        if (Program is { } program)
            program.Captures--;
        Program = null;
        IsPaused = false;
        for (int i = 0; i < _held.Length; i++)
        {
            if (_held[i] is { } buffer)
                buffer.Captures--;
            _held[i] = null;
        }
    }

    /// <summary>One of the buffers that the page has deleted since the beginning, or null if there is none left.</summary>
    public WebGLBuffer? TakeDeleted()
    {
        if (_deleted.Count == 0)
            return null;

        WebGLBuffer last = _deleted[^1];
        _deleted.RemoveAt(_deleted.Count - 1);
        return last;
    }
}
