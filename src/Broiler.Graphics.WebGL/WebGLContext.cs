using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// A WebGL 1 context: the operations of <c>WebGLRenderingContext</c>, with WebGL's own rules. A wrong call
/// records an error for <see cref="GetError"/> and changes nothing else. It never reaches the driver.
/// </summary>
/// <remarks>
/// <para>
/// This is an early preview with 25 operations, enough for a triangle (docs/webgl/roadmap.md, M2).
/// </para>
/// <para>
/// The operations need an open <see cref="WebGLTurn"/>. A context works on any thread, but only on one at
/// a time.
/// </para>
/// </remarks>
public sealed partial class WebGLContext : IDisposable, IBCurrentContextOwner
{
    /// <summary>What <see cref="ErrorRecorded"/> says about an error that the core did not see coming.</summary>
    internal const string DriverReport = "The graphics driver reports it.";

    private const uint ContextLostWebGL = 0x9242;

    private readonly WebGLDevice _device;
    private readonly GlesFunctions _gl;
    private readonly NativeContext _native;
    private readonly DrawingBuffer _drawingBuffer;
    private readonly List<uint> _errors = [];

    /// <summary>The thread on which the context is current, or 0.</summary>
    private int _currentThread;

    private bool _isDisposed;

    internal WebGLContext(WebGLDevice device, NativeContext native, WebGLContextAttributes attributes)
    {
        _device = device;
        _gl = device.Functions;
        _native = native;
        Attributes = attributes;
        _drawingBuffer = new DrawingBuffer(_gl, attributes, device.Limits.DrawingBufferSide);
        _attributes = new VertexAttribute[device.Limits.VertexAttributes];
    }

    /// <summary>
    /// Raised for every wrong call, with the reason in words. Scripts only see a number, through
    /// <see cref="GetError"/>. Browsers show the words in their console.
    /// </summary>
    public event Action<string>? ErrorRecorded;

    /// <summary>What kind of drawing buffer it has.</summary>
    public WebGLContextAttributes Attributes { get; }

    /// <summary>
    /// Whether the driver has taken the context away, or the host has disposed of it. From then on the
    /// operations do nothing and answer nothing.
    /// </summary>
    public bool IsContextLost { get; private set; }

    /// <summary>The width of the drawing buffer. For a very large canvas, it is smaller than that.</summary>
    public int DrawingBufferWidth => IsContextLost ? 0 : _drawingBuffer.Width;

    /// <summary>The height of the drawing buffer.</summary>
    public int DrawingBufferHeight => IsContextLost ? 0 : _drawingBuffer.Height;

    /// <summary>
    /// Follows the canvas to a new size. The drawing buffer is empty afterwards, and everything else stays
    /// as it is, the viewport too. If the size is the same, nothing happens.
    /// </summary>
    public void Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (width == DrawingBufferWidth && height == DrawingBufferHeight)
            return;

        using WebGLTurn turn = WebGLTurn.Enter();
        if (!Begin())
            return;

        KeepDriverErrors();
        if (!_drawingBuffer.TryResize(width, height, out string diagnostic))
        {
            Lose();
            Say(ContextLostWebGL, "WebGL", diagnostic);
        }
    }

    /// <summary>
    /// Copies the picture, for example to save it: the top row first, and with colours that are not
    /// multiplied with their alpha. The drawing buffer stays as it is.
    /// </summary>
    public BBitmap CopyDrawingBuffer()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        using WebGLTurn turn = WebGLTurn.Enter();
        if (!Begin())
            throw new InvalidOperationException("The context is lost, and its picture with it.");

        int width = _drawingBuffer.Width;
        int height = _drawingBuffer.Height;
        int stride = checked(width * BytesPerPixel);
        var pixels = new byte[checked(stride * height)];
        ReadDrawingBuffer(0, 0, width, height, pixels);
        if (Attributes is { Alpha: true, PremultipliedAlpha: true })
            DivideByAlpha(pixels);

        // OpenGL counts the rows from the bottom.
        var picture = new BBitmap(width, height);
        for (int y = 0; y < height; y++)
            pixels.AsSpan((height - 1 - y) * stride, stride).CopyTo(MemoryMarshal.AsBytes(picture.Row(y)));
        return picture;
    }

    /// <summary>
    /// Takes the oldest error, or 0. A wrong call adds its kind of error, unless one of that kind is still
    /// waiting.
    /// </summary>
    public uint GetError()
    {
        // A driver has its own errors only when it runs out of something, for wrong calls do not reach it.
        if (_errors.Count == 0 && Begin())
            KeepDriverErrors();
        if (_errors.Count == 0)
            return GL_NO_ERROR;

        uint first = _errors[0];
        _errors.RemoveAt(0);
        return first;
    }

    /// <summary>Destroys the context with everything in it. For scripts that still have it, it is lost.</summary>
    /// <exception cref="InvalidOperationException">A turn on another thread is using it.</exception>
    public void Dispose()
    {
        if (_isDisposed)
            return;
        if (_currentThread != 0 && _currentThread != Environment.CurrentManagedThreadId)
            throw InUseElsewhere();

        _isDisposed = true;
        if (_currentThread != 0)
            Release();
        if (!IsContextLost)
            Lose();
        _device.Remove(this);
        _device.Driver.DestroyContext(_native);
    }

    /// <summary>What a new context needs before a page can use it.</summary>
    internal bool TryInitialize(int width, int height, out string diagnostic)
    {
        using WebGLTurn turn = WebGLTurn.Enter();
        if (!_device.Driver.TryMakeCurrent(_native, out diagnostic))
            return false;

        TookThread();

        // In OpenGL ES, the shader always says how large a point is. Desktop OpenGL has a switch for that.
        // It differs in more ways, but none of the operations so far can show them (roadmap, M3-16).
        const uint GL_PROGRAM_POINT_SIZE = 0x8642;
        if (_gl.IsDesktop)
            _gl.Enable(GL_PROGRAM_POINT_SIZE);

        // Desktop OpenGL draws nothing without such an object. On OpenGL ES it does no harm.
        Span<uint> vertexArray = [0];
        _gl.GenVertexArrays(vertexArray);
        _gl.BindVertexArray(vertexArray[0]);

        if (!_drawingBuffer.TryResize(width, height, out diagnostic))
            return false;

        _gl.Viewport(0, 0, _drawingBuffer.Width, _drawingBuffer.Height);
        return true;
    }

    // ---- threads -----------------------------------------------------------------------------------

    /// <summary>
    /// Every operation starts here. If the answer is true, the context is current on this thread. If it is
    /// false, the context is lost, and the operation has to do nothing.
    /// </summary>
    private bool Begin() => _currentThread == Environment.CurrentManagedThreadId || TryMakeCurrent();

    private bool TryMakeCurrent()
    {
        if (IsContextLost)
            return false;
        if (_currentThread != 0)
            throw InUseElsewhere();
        if (!WebGLTurn.IsOpen)
            throw new InvalidOperationException("WebGL needs an open turn on this thread. Call WebGLTurn.Enter() before the script or the calls, and dispose of it afterwards.");
        if (!_device.Driver.TryMakeCurrent(_native, out string diagnostic))
        {
            Lose();
            Say(ContextLostWebGL, "WebGL", diagnostic);
            return false;
        }

        TookThread();
        return true;
    }

    private void TookThread()
    {
        BCurrentContext.Changed(this);
        _currentThread = Environment.CurrentManagedThreadId;
    }

    /// <summary>Lets go of the thread. The next operation takes one again.</summary>
    internal void Release()
    {
        _device.Driver.ReleaseCurrent();
        BCurrentContext.Changed(null);
    }

    /// <summary>
    /// Somebody else on this thread, such as a presenter, has made another context current, or this one was
    /// released. The next operation notices.
    /// </summary>
    void IBCurrentContextOwner.CurrentContextLost() => _currentThread = 0;

    private static InvalidOperationException InUseElsewhere() =>
        new("A turn on another thread is using this WebGL context. That turn has to end first.");

    // ---- errors ------------------------------------------------------------------------------------

    private void Fail(uint error, string operation, string reason)
    {
        if (!_errors.Contains(error))
            _errors.Add(error);
        Say(error, operation, reason);
    }

    private void Say(uint error, string operation, string reason) =>
        ErrorRecorded?.Invoke($"{NameOf(error)}: {operation}: {reason}");

    /// <summary>From now on nothing works, and a script that asks for the error learns why.</summary>
    private void Lose()
    {
        IsContextLost = true;
        _errors.Clear();
        _errors.Add(ContextLostWebGL);
    }

    /// <summary>
    /// Takes over the errors that the driver has. Whoever wants to know how its own commands went has to do
    /// this first, so that an error of the page does not get lost.
    /// </summary>
    private void KeepDriverErrors()
    {
        // A driver that has lost its context may answer with an error forever.
        for (int i = 0; i < 8 && _gl.GetError() is var error and not GL_NO_ERROR; i++)
            Fail(error, "WebGL", DriverReport);
    }

    /// <summary>Whether an object is one of this context. If not, that is an error.</summary>
    private bool Owns([NotNull] WebGLObject? value, string operation)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Context == this)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The object belongs to another context.");
        return false;
    }

    private static string NameOf(uint error) => error switch
    {
        GL_INVALID_ENUM => "INVALID_ENUM",
        GL_INVALID_VALUE => "INVALID_VALUE",
        GL_INVALID_OPERATION => "INVALID_OPERATION",
        GL_INVALID_FRAMEBUFFER_OPERATION => "INVALID_FRAMEBUFFER_OPERATION",
        GL_OUT_OF_MEMORY => "OUT_OF_MEMORY",
        ContextLostWebGL => "CONTEXT_LOST_WEBGL",
        _ => $"0x{error:X}",
    };
}
