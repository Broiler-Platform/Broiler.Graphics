using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Native.OpenGLES;
using System;
using System.Buffers;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// A WebGL 1 context: the operations of <c>WebGLRenderingContext</c>, with WebGL's own rules. A wrong call
/// records an error for <see cref="GetError"/> and changes nothing else. It never reaches the driver.
/// </summary>
/// <remarks>
/// <para>
/// This is an early preview. It has all operations, but videos cannot become textures yet (docs/webgl/roadmap.md, U-9).
/// </para>
/// <para>
/// The operations need an open <see cref="WebGLTurn"/>. A context works on any thread, but only on one at
/// a time.
/// </para>
/// <para>
/// Whoever has created a context should dispose of it. If nobody has it any more, it goes at the end of a later turn,
/// but until the garbage collector has found it, it keeps its memory on the graphics card.
/// </para>
/// <para>Numbers in brackets, such as (6.7), are sections of the WebGL 1.0 specification.</para>
/// </remarks>
/// <seealso cref="WebGL2Context"/>
public partial class WebGLContext : IDisposable, IBCurrentContextOwner
{
    /// <summary>What <see cref="ErrorRecorded"/> says about an error that the core did not see coming.</summary>
    internal const string DriverReport = "The graphics driver reports it.";

    private protected readonly WebGLDevice _device;
    private protected readonly WebGLLimits _limits;
    private protected readonly GlesFunctions _gl;
    private readonly WebGLSurface _surface;

    /// <summary>Everything that the page can set. A context that was restored starts with a new one.</summary>
    private protected WebGLState _state = null!;

    private protected DrawingBuffer _drawingBuffer = null!;

    /// <summary>For work of the layer's own, such as clearing a new renderbuffer. 0 before the first time.</summary>
    private uint _ownFramebuffer;

    /// <summary>
    /// Whether the picture has been shown. Unless the page wants to keep it, it goes before the next one begins.
    /// </summary>
    private bool _wasPresented;

    /// <summary>Whether the drawing buffer is empty for that reason, and the page has not drawn since.</summary>
    private bool _isEmptied;

    /// <summary>What has to stay on the screen although the page has read from its empty drawing buffer.</summary>
    private byte[]? _shownPicture;

    private bool _isDisposed;

    internal WebGLContext(WebGLDevice device, WebGLLimits limits, NativeContext native, WebGLContextAttributes attributes, WebGLBudget budget)
    {
        _device = device;
        _limits = limits;
        _gl = device.Functions;
        _native = native;
        _budget = budget;
        _extensions = WebGLExtension.PartOf(IsWebGL2);
        Attributes = attributes with { Antialias = attributes.Antialias && limits.Samples > 0 };
        Reference = new WeakReference<WebGLContext>(this, trackResurrection: true);
        _surface = new WebGLSurface(this);
        LastUse = WebGLDevice.NextUse();
    }

    /// <summary>
    /// Raised for every wrong call, with the reason in words. Scripts only see a number, through
    /// <see cref="GetError"/>. Browsers show the words in their console. This comes in the middle of the call, so whoever
    /// listens can only take a note of it, and must neither use the context nor run a script.
    /// </summary>
    public event Action<string>? ErrorRecorded;

    /// <summary>
    /// For those who have to know all contexts, such as the device. They must not keep them: what is bound in a context
    /// leads to objects of its page, and from there to the canvas and to everything else. This still works when the
    /// garbage collector has found the context, until it is destroyed.
    /// </summary>
    internal WeakReference<WebGLContext> Reference { get; }

    /// <summary>What kind of drawing buffer it has. This can be less than what was asked for.</summary>
    public WebGLContextAttributes Attributes { get; }

    /// <summary>
    /// Whether this is a <see cref="WebGL2Context"/>. Most operations are the same in both versions, and where they are not,
    /// they ask this.
    /// </summary>
    private bool IsWebGL2 => _limits.Shaders.IsWebGL2;

    /// <summary><c>getContextAttributes</c>. The answer is null if the context is lost.</summary>
    public WebGLContextAttributes? GetContextAttributes() => IsContextLost ? null : Attributes;

    /// <summary>The width of the drawing buffer. For a very large canvas, it is smaller than that.</summary>
    public int DrawingBufferWidth => IsContextLost ? 0 : _drawingBuffer.Width;

    /// <summary>The height of the drawing buffer.</summary>
    public int DrawingBufferHeight => IsContextLost ? 0 : _drawingBuffer.Height;

    /// <summary><c>drawingBufferFormat</c>: RGBA8, or RGB8 if there is no alpha.</summary>
    public uint DrawingBufferFormat => IsContextLost ? 0 : _drawingBuffer.Format.Name;

    /// <summary>
    /// <c>drawingBufferColorSpace</c>: what the colours of the picture are. Whoever paints it gets sRGB in any case. A
    /// change empties the drawing buffer.
    /// </summary>
    public WebGLColorSpace DrawingBufferColorSpace
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            using WebGLTurn turn = WebGLTurn.Enter();
            if (Begin())
                StartDrawingBuffer();
        }
    }

    /// <summary>
    /// <c>unpackColorSpace</c>: what the colours of images become on their way into a texture. With
    /// <c>UNPACK_COLORSPACE_CONVERSION_WEBGL</c> set to <c>NONE</c>, they stay as they are.
    /// </summary>
    public WebGLColorSpace UnpackColorSpace { get; set; }

    /// <summary>
    /// The picture, for whoever paints the page. Copying it counts as showing it: unless the page has asked
    /// for <see cref="WebGLContextAttributes.PreserveDrawingBuffer"/>, the drawing buffer is empty again when
    /// it draws the next time.
    /// </summary>
    public ILiveSurface Surface => _surface;

    /// <summary>
    /// Follows the canvas to a new size. The drawing buffer is empty afterwards, and everything else stays
    /// as it is, the viewport too. If the canvas already has this size, nothing happens.
    /// </summary>
    public void Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if ((width, height) == _canvasSize)
            return;

        _canvasSize = (width, height);
        using WebGLTurn turn = WebGLTurn.Enter();
        if (Begin() && !TryFitDrawingBuffer(out string diagnostic))
            Lose(isByPage: false, diagnostic);
    }

    /// <summary>
    /// <c>drawingBufferStorage</c>: a new size and a new format for the drawing buffer. It is empty afterwards, and smaller
    /// if there is no memory for that size, as with a canvas that is too large (2.2).
    /// </summary>
    /// <param name="sizedFormat">
    /// <c>RGBA8</c>, in WebGL 2 also <c>SRGB8_ALPHA8</c>, and with an extension for floating-point colours <c>RGBA16F</c>
    /// </param>
    public void DrawingBufferStorage(uint sizedFormat, uint width, uint height)
    {
        const string Operation = "drawingBufferStorage";
        if (!Begin())
            return;
        if (Math.Min(width, height) == 0 || Math.Max(width, height) > (uint)_limits.RenderbufferSide)
            Fail(GL_INVALID_VALUE, Operation, "The width or the height is 0 or greater than MAX_RENDERBUFFER_SIZE.");
        else if (!Attributes.Alpha)
            Fail(GL_INVALID_OPERATION, Operation, "The drawing buffer has no alpha.");
        else if (FindDrawingBufferFormat(sizedFormat) is not { } format)
            Fail(GL_INVALID_ENUM, Operation, "The drawing buffer cannot have this format.");
        else if (!TryMakeDrawingBuffer((int)width, (int)height, format, out string diagnostic))
        {
            // Not even one pixel fits. The budget leaves the old drawing buffer as it is, but a driver without memory has
            // already given it up.
            if (_drawingBufferCharge > 0)
                Fail(GL_OUT_OF_MEMORY, Operation, diagnostic);
            else
                Lose(isByPage: false, diagnostic);
        }
    }

    private ImageFormat? FindDrawingBufferFormat(uint name)
    {
        ImageFormat? format = name switch
        {
            GL_RGBA8 => ImageFormat.FindSized(name, _extensions),
            GL_SRGB8_ALPHA8 when IsWebGL2 => ImageFormat.FindSized(name, _extensions),
            GL_RGBA16F => ImageFormat.FindForRenderbuffer(IsWebGL2, name, _extensions),
            _ => null,
        };
        return format is not null && CanBeDrawnInto(format) ? format : null;
    }

    /// <summary>
    /// Copies what a page finds in the drawing buffer, for example for <c>toDataURL</c>: the top row first, and with colours that
    /// are not multiplied with their alpha.
    /// </summary>
    /// <remarks>
    /// Once the picture was shown, the drawing buffer is empty, unless the page wants to keep it. What is on the screen can
    /// still be had from the <see cref="Surface"/>.
    /// </remarks>
    public BBitmap CopyDrawingBuffer()
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        using WebGLTurn turn = WebGLTurn.Enter();
        if (!Begin())
            throw new InvalidOperationException("The context is lost, and its picture with it.");

        EmptyForReading();
        int width = _drawingBuffer.Width;
        int height = _drawingBuffer.Height;
        int stride = checked(width * BytesPerPixel);
        var pixels = new byte[checked(stride * height)];
        ReadDrawingBuffer(pixels, stride);
        if (Attributes is { Alpha: true, PremultipliedAlpha: true })
            BAlpha.Divide(pixels);
        ColorSpaces.Convert(pixels, DrawingBufferColorSpace, WebGLColorSpace.Srgb);

        var picture = new BBitmap(width, height);
        for (int y = 0; y < height; y++)
            pixels.AsSpan(y * stride, stride).CopyTo(MemoryMarshal.AsBytes(picture.Row(y)));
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

    /// <summary>
    /// Adds <c>OUT_OF_MEMORY</c> for an operation that the host cannot do, because it has no memory for what the script hands over.
    /// In WebGL, that is an error like others, and no exception.
    /// </summary>
    /// <param name="operation">What the script has called, for <see cref="ErrorRecorded"/>.</param>
    public void RecordOutOfMemory(string operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (Begin())
            Fail(GL_OUT_OF_MEMORY, operation, "The application has no memory for a copy of what the script hands over.");
    }

    /// <summary>Destroys the context with everything in it. For scripts that still have it, it is lost.</summary>
    /// <exception cref="InvalidOperationException">A turn on another thread is using it.</exception>
    public void Dispose()
    {
        if (_isDisposed)
            return;

        lock (_ownership)
        {
            WaitForBorrower();
            if (_currentThread != 0 && _currentThread != Environment.CurrentManagedThreadId)
                throw InUseElsewhere();

            _isDisposed = true;
            GiveUp(isByPage: false);
        }

        GC.SuppressFinalize(this);

        // It can have been lost before, and then it may still wait for its return.
        _budget.Remove(this);
        _device.Remove(this);
        _budget.OfferRoom();
    }

    /// <summary>
    /// Says that the picture is on the screen as it is now. Whoever copies it from the <see cref="Surface"/> says the same by
    /// that, but a host shows its frames also if nobody does, because the canvas is out of sight for example. From then on, the
    /// drawing buffer is empty for the page, unless it wants to keep it. To be called between two scripts.
    /// </summary>
    public void EndFrame() => _wasPresented = true;

    /// <summary>
    /// Shows the picture to somebody who paints it, the top row first. That can be another thread than the one
    /// that runs the script.
    /// </summary>
    internal bool TryPresent(int width, int height, Span<byte> rgba, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        long rowLength = (long)width * BytesPerPixel;
        if (stride < rowLength || stride % BytesPerPixel != 0 || ((height - 1L) * stride) + rowLength > rgba.Length)
            throw new ArgumentException($"{height} rows of {width} pixels do not fit.", nameof(rgba));
        if (!TryBorrow(out bool wasCurrent))
            return false;

        try
        {
            using WebGLTurn turn = WebGLTurn.Enter();
            if (!Begin())
                return false;

            // There was no memory for a copy if the buffer was emptied and nobody has kept the picture.
            bool isThere = (width, height) == (_drawingBuffer.Width, _drawingBuffer.Height) && (!_isEmptied || _shownPicture is not null);
            if (isThere)
            {
                if (_shownPicture is null)
                {
                    ReadPicture(rgba, stride);
                }
                else
                {
                    for (int y = 0; y < height; y++)
                        _shownPicture.AsSpan(y * (int)rowLength, (int)rowLength).CopyTo(rgba[(y * stride)..]);
                }

                _wasPresented = true;
                _surface.Taken();
            }

            // The turn may go on, and a script on another thread may need the context now.
            if (!wasCurrent)
                Release(endsTask: false);
            return isThere;
        }
        finally
        {
            EndBorrowing();
        }
    }

    /// <summary>Reads the drawing buffer for somebody who shows it.</summary>
    private void ReadPicture(Span<byte> rgba, int stride)
    {
        ReadDrawingBuffer(rgba, stride);
        if (DrawingBufferColorSpace != WebGLColorSpace.Srgb)
            ConvertPicture(rgba, stride);
    }

    /// <summary>Turns the colours of the picture into sRGB. Alpha may not be in them while that happens.</summary>
    private void ConvertPicture(Span<byte> rgba, int stride)
    {
        bool isMultiplied = Attributes is { Alpha: true, PremultipliedAlpha: true };
        for (int y = 0; y < _drawingBuffer.Height; y++)
        {
            Span<byte> row = rgba.Slice(y * stride, _drawingBuffer.Width * BytesPerPixel);
            if (isMultiplied)
                BAlpha.Divide(row);
            ColorSpaces.Convert(row, DrawingBufferColorSpace, WebGLColorSpace.Srgb);
            if (isMultiplied)
                BAlpha.Multiply(row);
        }
    }

    /// <summary>What a context needs before a page can use it, at first and after it was restored.</summary>
    internal bool TryInitialize(int width, int height, out string diagnostic)
    {
        using WebGLTurn turn = WebGLTurn.Enter();
        if (!_device.Driver.TryMakeCurrent(_native, out diagnostic))
            return false;

        TookThread();

        // Desktop OpenGL has switches for what OpenGL ES always does (architecture, D-1).
        const uint GL_PROGRAM_POINT_SIZE = 0x8642;
        const uint GL_TEXTURE_CUBE_MAP_SEAMLESS = 0x884F;
        const uint GL_FRAMEBUFFER_SRGB = 0x8DB9;
        if (_gl.IsDesktop)
        {
            _gl.Enable(GL_PROGRAM_POINT_SIZE);
            _gl.Enable(GL_TEXTURE_CUBE_MAP_SEAMLESS);
            _gl.Enable(GL_FRAMEBUFFER_SRGB);
        }

        // In WebGL 2, a page cannot switch this off (WebGL 2.0, 6.18).
        if (IsWebGL2)
            _gl.Enable(GL_PRIMITIVE_RESTART_FIXED_INDEX);

        // It also draws nothing without a vertex array object. On OpenGL ES that does no harm.
        Span<uint> vertexArray = [0];
        _gl.GenVertexArrays(vertexArray);
        _gl.BindVertexArray(vertexArray[0]);

        _state = new WebGLState(_limits, new VertexArray(vertexArray[0], _limits.VertexAttributes));
        _drawingBuffer = new DrawingBuffer(_gl, Attributes, Attributes.Antialias ? _limits.Samples : 0);
        _canvasSize = (width, height);
        if (!TryFitDrawingBuffer(out diagnostic))
            return false;

        ReadOnlySpan<int> box = [0, 0, _drawingBuffer.Width, _drawingBuffer.Height];
        box.CopyTo(_state.Viewport);
        box.CopyTo(_state.Scissor);
        _gl.Viewport(0, 0, box[2], box[3]);
        _gl.Scissor(0, 0, box[2], box[3]);
        return true;
    }

    /// <summary>Gives the drawing buffer the size of the canvas. A side of zero becomes one pixel.</summary>
    private bool TryFitDrawingBuffer(out string diagnostic)
    {
        int longest = _limits.DrawingBufferSide;
        return TryMakeDrawingBuffer(Math.Clamp(_canvasSize.Width, 1, longest), Math.Clamp(_canvasSize.Height, 1, longest), _drawingBuffer.Format, out diagnostic);
    }

    /// <summary>
    /// Makes an empty drawing buffer of this size, or a smaller one if there is no memory for that (2.2).
    /// </summary>
    private bool TryMakeDrawingBuffer(int width, int height, ImageFormat format, out string diagnostic)
    {
        // If even one pixel is too much, the size that was wanted says more about the reason.
        bool isStored = TryStoreDrawingBuffer(width, height, format, cleansUp: true, out diagnostic);
        while (!isStored && !IsContextLost && (width > 1 || height > 1))
        {
            width = Math.Max(width / 2, 1);
            height = Math.Max(height / 2, 1);
            isStored = TryStoreDrawingBuffer(width, height, format, cleansUp: false, out _);
        }

        if (isStored)
            StartDrawingBuffer();
        return isStored;
    }

    /// <summary>
    /// Gives the drawing buffer new memory for exactly this size. If the budget does not allow it, everything
    /// stays as it is. If the driver has no memory, the old one is gone too, and the charge is 0.
    /// </summary>
    /// <param name="width">In pixels, at least 1.</param>
    /// <param name="height">In pixels, at least 1.</param>
    /// <param name="format">What the colours are.</param>
    /// <param name="cleansUp">Whether to look for memory that the page has forgotten. That takes a while.</param>
    /// <param name="diagnostic">Why it did not work.</param>
    private bool TryStoreDrawingBuffer(int width, int height, ImageFormat format, bool cleansUp, out string diagnostic)
    {
        long bytes = _drawingBuffer.SizeOf(width, height, format);
        long more = bytes - _drawingBufferCharge;
        if (!(cleansUp ? TryTakeOrCleanUp(more) : TryTake(more)))
        {
            diagnostic = $"The budget does not allow a drawing buffer of {width}x{height} pixels.";
            return false;
        }

        _drawingBufferCharge = bytes;
        KeepDriverErrors();
        if (_drawingBuffer.TryResize(width, height, format, out diagnostic))
            return true;

        Return(bytes);
        _drawingBufferCharge = 0;
        return false;
    }

    /// <summary>
    /// Empties the drawing buffer, whatever framebuffer the page has bound. New memory holds what another program has left
    /// in it, which is none of the page's business.
    /// </summary>
    private void StartDrawingBuffer()
    {
        _gl.BindFramebuffer(GL_FRAMEBUFFER, _drawingBuffer.Framebuffer);
        ClearDrawingBuffer();
        _wasPresented = false;
        _gl.BindRenderbuffer(GL_RENDERBUFFER, _state.Renderbuffer?.Name ?? 0);
        BindCurrentFramebuffer();
        ThereIsAnotherPicture();
    }

    /// <summary>What was shown last is not what has to be on the screen any more.</summary>
    private void ThereIsAnotherPicture()
    {
        (_isEmptied, _shownPicture) = (false, null);
        _surface.Changed();
    }

    /// <summary>
    /// To be called before something is drawn. If the page sees it, this is the next picture, and it begins with an empty
    /// buffer, unless the page wants to keep the last one.
    /// </summary>
    private protected void StartPicture()
    {
        if (_state.Framebuffer is null)
            EmptyIfPresented(isForReading: false);
    }

    /// <summary>To be called after something was drawn. If the page sees it, there is a new picture to show.</summary>
    private protected void PictureChanged()
    {
        if (_state.Framebuffer is null)
            ThereIsAnotherPicture();
    }

    /// <summary>To be called before the page reads from the drawing buffer. Once its picture was shown, there is nothing in it.</summary>
    private void EmptyForReading() => EmptyIfPresented(isForReading: true);

    /// <param name="isForReading">
    /// Whether the page only looks at the buffer. Then its last picture has to stay on the screen, and a copy of it remains for
    /// painters that do not have it yet.
    /// </param>
    private void EmptyIfPresented(bool isForReading)
    {
        if (!_wasPresented)
            return;

        _wasPresented = false;
        if (Attributes.PreserveDrawingBuffer || _isEmptied)
            return;

        if (isForReading)
        {
            try
            {
                int stride = checked(_drawingBuffer.Width * BytesPerPixel);
                _shownPicture = new byte[checked(stride * _drawingBuffer.Height)];
                ReadPicture(_shownPicture, stride);
            }
            catch (Exception exception) when (exception is OutOfMemoryException or OverflowException)
            {
                _shownPicture = null;
            }
        }

        // A page can have something else bound that it draws into.
        bool isElsewhere = _state.Framebuffer is not null;
        if (isElsewhere)
            _gl.BindFramebuffer(GL_FRAMEBUFFER, _drawingBuffer.Framebuffer);
        ClearDrawingBuffer();
        if (isElsewhere)
            BindCurrentFramebuffer();
        _isEmptied = true;
    }

    /// <summary>Empties the drawing buffer, which is bound in the driver for drawing.</summary>
    private void ClearDrawingBuffer()
    {
        if (_state.DrawBuffer == GL_NONE)
            _gl.DrawBuffers([GL_COLOR_ATTACHMENT0]);
        ClearAll(color: true, Attributes.Depth, Attributes.Stencil);
        if (_state.DrawBuffer == GL_NONE)
            _gl.DrawBuffers([GL_NONE]);
    }

    /// <summary>
    /// Reads the drawing buffer, whatever framebuffer the page has bound, and with the top row first. OpenGL
    /// counts from the bottom.
    /// </summary>
    private void ReadDrawingBuffer(Span<byte> pixels, int stride)
    {
        WebGLFramebuffer? bound = _state.ReadFramebuffer;
        _state.ReadFramebuffer = null;
        BindCurrentFramebuffer();
        try
        {
            if (_drawingBuffer.Format.ComponentType == GL_FLOAT)
                ReadFloatsAsBytes(_drawingBuffer.Width, _drawingBuffer.Height, stride, pixels);
            else
                ReadRgba(0, 0, _drawingBuffer.Width, _drawingBuffer.Height, stride, pixels);
        }
        finally
        {
            _state.ReadFramebuffer = bound;
            BindCurrentFramebuffer();
        }

        Texels.Flip(pixels, new TexelRows(0, (long)_drawingBuffer.Width * BytesPerPixel, stride, _drawingBuffer.Height, 0, 1));
    }

    /// <summary>The colours of a drawing buffer with floating-point numbers, as far as a screen with bytes can show them.</summary>
    private void ReadFloatsAsBytes(int width, int height, int stride, Span<byte> pixels)
    {
        int length = width * BytesPerPixel * sizeof(float);
        int step = Math.Clamp(LongestCopy / length, 1, height);
        byte[] block = ArrayPool<byte>.Shared.Rent(step * length);
        try
        {
            for (int first = 0; first < height; first += step)
            {
                int some = Math.Min(step, height - first);
                Read(0, first, width, some, GL_RGBA, GL_FLOAT, length, block.AsSpan(0, some * length));
                for (int row = 0; row < some; row++)
                    Texels.ToBytes(MemoryMarshal.Cast<byte, float>(block.AsSpan(row * length, length)), pixels.Slice((first + row) * stride, width * BytesPerPixel));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }
}
