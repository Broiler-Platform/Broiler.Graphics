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

    public void Begin(uint mode, WebGLProgram program, long room)
    {
        Mode = mode;
        Program = program;
        IsPaused = false;
        VerticesLeft = room;
        program.Captures++;
    }

    public void End()
    {
        if (Program is { } program)
            program.Captures--;
        Program = null;
        IsPaused = false;
    }
}
