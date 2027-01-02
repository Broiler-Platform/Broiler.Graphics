using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.InteropServices;
using Broiler.Native.OpenGLES;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// A driver that fails when a test tells it to, and counts what it has given out. Without a real driver
/// behind it, it has contexts but no commands.
/// </summary>
internal sealed class StandInDriver(NativeDriver? real = null) : NativeDriver
{
    private const uint OutOfMemory = 0x0505;
    private const uint MaxViewportDims = 0x0D3A;
    private const uint GpuDisjoint = 0x8FBB;
    private const uint MaxElementIndex = 0x8D6B;

    private readonly HashSet<NativeContext> _contexts = [];

    /// <summary>The functions that stand in for those of the driver. Nobody else keeps them alive.</summary>
    private readonly List<Delegate> _functions = [];

    /// <summary>The real commands, for work of its own.</summary>
    private GlesFunctions? _commands;

    private int _created;

    /// <summary>How many queries are open in each context.</summary>
    private readonly Dictionary<NativeContext, int> _openQueries = [];

    private NativeContext _current;
    private uint _error;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint GetError();

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void RenderbufferStorage(uint target, uint format, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void RenderbufferStorageMultisample(uint target, int samples, uint format, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexImage2D(uint target, int level, int internalFormat, int width, int height, int border, uint format, uint type, nint pixels);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexImage3D(uint target, int level, int internalFormat, int width, int height, int depth, int border, uint format, uint type, nint pixels);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexStorage2D(uint target, int levels, uint internalFormat, int width, int height);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void TexStorage3D(uint target, int levels, uint internalFormat, int width, int height, int depth);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void BufferData(uint target, nint size, nint data, uint usage);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint CheckFramebufferStatus(uint target);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void LinkProgram(uint program);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ColorMask(byte red, byte green, byte blue, byte alpha);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DrawElements(uint mode, int count, uint type, nint indices);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DrawArrays(uint mode, int first, int count);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GetIntegerv(uint name, nint values);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GetInteger64v(uint name, nint values);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void PixelStorei(uint name, int value);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint GetStringi(uint name, uint index);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void BeginQuery(uint target, uint query);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void EndQuery(uint target);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint FenceSync(uint condition, uint flags);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint ClientWaitSync(nint fence, uint flags, ulong timeout);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void DeleteSync(nint fence);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ReadPixels(int x, int y, int width, int height, uint format, uint type, nint pixels);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ReadnPixels(int x, int y, int width, int height, uint format, uint type, int length, nint pixels);

    public bool RefusesContexts { get; set; }

    /// <summary>How many contexts it refuses before it gives one again.</summary>
    public int RefusesNextContexts { get; set; }

    public bool RefusesRobustContexts { get; init; }

    public bool RefusesThread { get; set; }

    /// <summary>Whether there is no memory left for buffers, renderbuffers and textures.</summary>
    public bool IsOutOfMemory { get; set; }

    /// <summary>
    /// Whether new memory holds something, as if another program had used it before. Most drivers clear it, or it
    /// is empty by chance.
    /// </summary>
    public bool LeavesDirt { get; set; }

    /// <summary>How many pixels a renderbuffer can have. One with more is too much for the memory.</summary>
    public long MostPixels { get; set; } = long.MaxValue;

    /// <summary>What it says about the graphics card. 0 means that nothing has happened.</summary>
    public uint ResetStatus { get; set; }

    /// <summary>Whether it cannot draw into any framebuffer, although nothing is wrong with them.</summary>
    public bool RefusesFramebuffers { get; set; }

    /// <summary>Whether it finds fault with every program.</summary>
    public bool RefusesPrograms { get; set; }

    /// <summary>Whether it leaves out every pixel, as after a reset of the graphics card.</summary>
    public bool ReadsNothing { get; set; }

    /// <summary>What happens while somebody reads pixels, before the driver has them.</summary>
    public Action? WhileReading { get; set; }

    /// <summary>What happens while somebody asks for the memory of a renderbuffer, before it is there.</summary>
    public Action? WhileStoring { get; set; }

    /// <summary>The highest viewport that it admits to, or 0 for the real one.</summary>
    public int ViewportHeight { get; init; }

    /// <summary>The vectors for uniforms that it admits to, in both shaders, or 0 for the real ones.</summary>
    public int UniformVectors { get; init; }

    /// <summary>The greatest index that it admits to, or 0 for the real one.</summary>
    public long GreatestIndex { get; init; }

    /// <summary>The extensions that it does not admit to.</summary>
    public IReadOnlyList<string> Hides { get; init; } = [];

    /// <summary>The masks and draws that it was asked for.</summary>
    public List<string> Commands { get; } = [];

    /// <summary>What it says next about a fence. When nothing is left here, the real one answers.</summary>
    public Queue<uint> Waits { get; } = [];

    /// <summary>Whether it says that something has disturbed the clock.</summary>
    public bool IsDisturbed { get; set; }

    /// <summary>The targets whose framebuffer it was asked about.</summary>
    public List<uint> Checked { get; } = [];

    /// <summary>The greatest number that somebody has told it about rows and images in memory.</summary>
    public int GreatestLength { get; set; }

    /// <summary>How often it was asked to make a context current.</summary>
    public int Switches { get; private set; }

    /// <summary>The kinds of contexts that it was asked for.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>How many fences there are.</summary>
    public int Fences { get; private set; }

    /// <summary>How many contexts there are.</summary>
    public int Contexts => _contexts.Count;

    public bool IsCurrent { get; private set; }

    public bool IsClosed { get; private set; }

    public override bool HasRobustContexts => real?.HasRobustContexts ?? true;

    /// <summary>Opens a device that uses this driver, with a real one behind it.</summary>
    public static StandInDriver Before(WebGLDevice real, out WebGLDevice device, WebGLDeviceOptions? options = null, IReadOnlyList<string>? hides = null)
    {
        var driver = new StandInDriver(real.Driver) { Hides = hides ?? [] };
        options ??= new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored };
        Check.That(WebGLDevice.TryCreate(options, driver.Open, out WebGLDevice? opened, out string diagnostic), $"a device, and not: {diagnostic}");
        device = opened!;
        return driver;
    }

    /// <summary>What a device calls to get its driver.</summary>
    public bool Open(WebGLDeviceOptions options, [NotNullWhen(true)] out NativeDriver? driver, out string diagnostic)
    {
        (driver, diagnostic) = (this, "");
        return true;
    }

    public override bool TryCreateContext(bool isRobust, out NativeContext context, out string diagnostic)
    {
        Asked.Add(isRobust ? "robust" : "plain");
        context = default;
        diagnostic = "No context.";
        if (RefusesContexts || (RefusesRobustContexts && isRobust))
            return false;
        if (RefusesNextContexts > 0)
        {
            RefusesNextContexts--;
            return false;
        }

        if (real is null)
            context = new NativeContext(++_created, 0);
        else if (!real.TryCreateContext(isRobust, out context, out diagnostic))
            return false;

        _contexts.Add(context);
        diagnostic = "";
        return true;
    }

    public override bool TryMakeCurrent(NativeContext context, out string diagnostic)
    {
        Switches++;
        diagnostic = "Not current.";
        IsCurrent = !RefusesThread && (real is null || real.TryMakeCurrent(context, out diagnostic));
        _current = IsCurrent ? context : default;
        return IsCurrent;
    }

    public override void ReleaseCurrent()
    {
        IsCurrent = false;
        real?.ReleaseCurrent();
    }

    public override void DestroyContext(NativeContext context)
    {
        Check.That(_contexts.Remove(context), "that a context is destroyed once");
        if (!RefusesThread)
            Check.Equal(0, _openQueries.GetValueOrDefault(context), "queries that are open when their context goes");
        real?.DestroyContext(context);
    }

    public override nint GetProcAddress(string name)
    {
        nint address = real?.GetProcAddress(name) ?? 0;
        return address == 0 ? 0 : name switch
        {
            "glGetError" => Replace<GetError>(address, command => () =>
            {
                uint error = _error == 0 ? command() : _error;
                _error = 0;
                return error;
            }),
            "glGetGraphicsResetStatus" or "glGetGraphicsResetStatusKHR" or "glGetGraphicsResetStatusEXT" or "glGetGraphicsResetStatusARB" =>
                Replace<GetError>(address, command => () => ResetStatus == 0 ? command() : ResetStatus),
            "glRenderbufferStorage" => Replace<RenderbufferStorage>(address, command => (target, format, width, height) =>
            {
                WhileStoring?.Invoke();
                if (IsOutOfMemory || (long)width * height > MostPixels)
                {
                    _error = OutOfMemory;
                    return;
                }

                command(target, format, width, height);
                if (LeavesDirt)
                    SoilRenderbuffer(format);
            }),
            "glRenderbufferStorageMultisample" => Replace<RenderbufferStorageMultisample>(address, command => (target, samples, format, width, height) =>
            {
                if (IsOutOfMemory || (long)width * height > MostPixels)
                {
                    _error = OutOfMemory;
                    return;
                }

                command(target, samples, format, width, height);
                if (LeavesDirt)
                    SoilRenderbuffer(format);
            }),
            "glTexImage2D" => Replace<TexImage2D>(address, command => (target, level, internalFormat, width, height, border, format, type, pixels) =>
            {
                if (IsOutOfMemory)
                    _error = OutOfMemory;
                else if (LeavesDirt && pixels == 0)
                    Soil(16L * (width + 1) * height, dirt => command(target, level, internalFormat, width, height, border, format, type, dirt));
                else
                    command(target, level, internalFormat, width, height, border, format, type, pixels);
            }),
            "glTexImage3D" => Replace<TexImage3D>(address, command => (target, level, internalFormat, width, height, depth, border, format, type, pixels) =>
            {
                if (IsOutOfMemory)
                    _error = OutOfMemory;
                else if (LeavesDirt && pixels == 0)
                    Soil(16L * (width + 1) * height * depth, dirt => command(target, level, internalFormat, width, height, depth, border, format, type, dirt));
                else
                    command(target, level, internalFormat, width, height, depth, border, format, type, pixels);
            }),
            "glTexStorage2D" => Replace<TexStorage2D>(address, command => (target, levels, internalFormat, width, height) =>
            {
                if (IsOutOfMemory)
                {
                    _error = OutOfMemory;
                    return;
                }

                command(target, levels, internalFormat, width, height);
                if (LeavesDirt)
                    SoilStorage(target, levels, internalFormat, width, height, 1);
            }),
            "glTexStorage3D" => Replace<TexStorage3D>(address, command => (target, levels, internalFormat, width, height, depth) =>
            {
                if (IsOutOfMemory)
                {
                    _error = OutOfMemory;
                    return;
                }

                command(target, levels, internalFormat, width, height, depth);
                if (LeavesDirt)
                    SoilStorage(target, levels, internalFormat, width, height, depth);
            }),
            "glBufferData" => Replace<BufferData>(address, command => (target, size, data, usage) =>
            {
                if (IsOutOfMemory)
                    _error = OutOfMemory;
                else if (LeavesDirt && data == 0)
                    Soil(size, dirt => command(target, size, dirt, usage));
                else
                    command(target, size, data, usage);
            }),
            "glCheckFramebufferStatus" => Replace<CheckFramebufferStatus>(address, command => target =>
            {
                Checked.Add(target);
                return RefusesFramebuffers ? GL_FRAMEBUFFER_UNSUPPORTED : command(target);
            }),
            "glLinkProgram" => Replace<LinkProgram>(address, command => program =>
            {
                if (!RefusesPrograms)
                    command(program);
            }),
            "glColorMask" => Replace<ColorMask>(address, command => (red, green, blue, alpha) =>
            {
                Commands.Add($"mask {red}{green}{blue}{alpha}");
                command(red, green, blue, alpha);
            }),
            "glDrawElements" => Replace<DrawElements>(address, command => (mode, count, type, indices) =>
            {
                Commands.Add($"draw {count} indices");
                command(mode, count, type, indices);
            }),
            "glDrawArrays" => Replace<DrawArrays>(address, command => (mode, first, count) =>
            {
                Commands.Add($"draw {count}");
                command(mode, first, count);
            }),
            "glGetIntegerv" => Replace<GetIntegerv>(address, command => (query, values) =>
            {
                command(query, values);
                if (query == MaxViewportDims && ViewportHeight != 0)
                    Marshal.WriteInt32(values, sizeof(int), ViewportHeight);
                if (query is GL_MAX_VERTEX_UNIFORM_VECTORS or GL_MAX_FRAGMENT_UNIFORM_VECTORS && UniformVectors != 0)
                    Marshal.WriteInt32(values, UniformVectors);
                if (query == GpuDisjoint && IsDisturbed)
                    Marshal.WriteInt32(values, 1);
            }),
            "glPixelStorei" => Replace<PixelStorei>(address, command => (name, value) =>
            {
                Check.That(value >= 0, $"{value} for 0x{name:X}");
                if (name is not (GL_PACK_ALIGNMENT or GL_UNPACK_ALIGNMENT))
                    GreatestLength = Math.Max(GreatestLength, value);
                command(name, value);
            }),
            "glGetInteger64v" when GreatestIndex != 0 => Replace<GetInteger64v>(address, command => (query, values) =>
            {
                command(query, values);
                if (query == MaxElementIndex)
                    Marshal.WriteInt64(values, GreatestIndex);
            }),
            "glGetStringi" when Hides.Count > 0 => Replace<GetStringi>(address, command => (name, index) =>
            {
                // A name that appears twice does no harm.
                nint text = command(name, index);
                while (index > 0 && Hides.Contains(Marshal.PtrToStringUTF8(text)))
                    text = command(name, --index);
                return text;
            }),
            "glFenceSync" => Replace<FenceSync>(address, command => (condition, flags) =>
            {
                Fences++;
                return command(condition, flags);
            }),
            "glClientWaitSync" => Replace<ClientWaitSync>(address, command => (fence, flags, timeout) => Waits.TryDequeue(out uint answer) ? answer : command(fence, flags, timeout)),
            "glDeleteSync" => Replace<DeleteSync>(address, command => fence =>
            {
                Fences--;
                command(fence);
            }),
            "glBeginQuery" => Replace<BeginQuery>(address, command => (target, query) =>
            {
                _openQueries[_current] = _openQueries.GetValueOrDefault(_current) + 1;
                command(target, query);
            }),
            "glEndQuery" => Replace<EndQuery>(address, command => target =>
            {
                _openQueries[_current]--;
                command(target);
            }),
            "glReadPixels" => Replace<ReadPixels>(address, command => (x, y, width, height, format, type, pixels) =>
            {
                WhileReading?.Invoke();
                if (!ReadsNothing)
                    command(x, y, width, height, format, type, pixels);
            }),
            "glReadnPixels" => Replace<ReadnPixels>(address, command => (x, y, width, height, format, type, length, pixels) =>
            {
                WhileReading?.Invoke();
                if (!ReadsNothing)
                    command(x, y, width, height, format, type, length, pixels);
            }),
            _ => address,
        };
    }

    private GlesFunctions Driver => _commands ??= GlesFunctions.LoadCurrentContext(real!.GetProcAddress);

    /// <summary>Hands out memory that is full of something.</summary>
    private void Soil(long size, Action<nint> use)
    {
        var some = new byte[Math.Clamp(size, 1, 1 << 16)];
        some.AsSpan().Fill(0xAB);
        nint dirt = Marshal.AllocHGlobal((nint)Math.Max(size, 1));
        try
        {
            for (long done = 0; done < size; done += some.Length)
                Marshal.Copy(some, 0, dirt + (nint)done, (int)Math.Min(some.Length, size - done));
            WithoutGaps(() => use(dirt));
        }
        finally
        {
            Marshal.FreeHGlobal(dirt);
        }
    }

    /// <summary>What the core has said about gaps between rows does not count for the work of this driver.</summary>
    private void WithoutGaps(Action body)
    {
        uint[] names = [GL_UNPACK_ALIGNMENT, GL_UNPACK_ROW_LENGTH, GL_UNPACK_IMAGE_HEIGHT, GL_UNPACK_SKIP_ROWS, GL_UNPACK_SKIP_PIXELS, GL_UNPACK_SKIP_IMAGES];
        int[] before = [.. names.Select(name =>
        {
            Span<int> value = [0];
            Driver.GetIntegerv(name, value);
            return value[0];
        })];
        foreach (uint name in names)
            Driver.PixelStorei(name, name == GL_UNPACK_ALIGNMENT ? 1 : 0);
        body();
        foreach ((uint name, int value) in names.Zip(before))
            Driver.PixelStorei(name, value);
    }

    /// <summary>Puts something into all levels of a texture with fixed storage.</summary>
    private void SoilStorage(uint target, int levels, uint storage, int width, int height, int depth) => WithoutGaps(() =>
    {
        ImageFormat format = ImageFormat.All(isWebGL2: true).First(format => format.IsSized && format.Storage == storage);
        TexelLayout layout = format.Layouts[0];
        bool isDeep = target is GL_TEXTURE_3D or GL_TEXTURE_2D_ARRAY;
        for (int level = 0; level < levels; level++)
        {
            (int w, int h, int d) = (Math.Max(width >> level, 1), Math.Max(height >> level, 1), target == GL_TEXTURE_3D ? Math.Max(depth >> level, 1) : depth);
            var dirt = new byte[format.IsCompressed ? format.SizeOf(w, h, d) : (long)w * h * d * layout.DriverByteLength];
            dirt.AsSpan().Fill(0xAB);
            for (uint i = 0; i < (target == GL_TEXTURE_CUBE_MAP ? 6u : 1); i++)
            {
                uint side = target == GL_TEXTURE_CUBE_MAP ? GL_TEXTURE_CUBE_MAP_POSITIVE_X + i : target;
                if (format.IsCompressed && isDeep)
                    Driver.CompressedTexSubImage3D(side, level, 0, 0, 0, w, h, d, storage, dirt);
                else if (format.IsCompressed)
                    Driver.CompressedTexSubImage2D(side, level, 0, 0, w, h, storage, dirt);
                else if (isDeep)
                    Driver.TexSubImage3D(side, level, 0, 0, 0, w, h, d, layout.DriverFormat, layout.DriverType, dirt);
                else
                    Driver.TexSubImage2D(side, level, 0, 0, w, h, layout.DriverFormat, layout.DriverType, dirt);
            }
        }
    });

    /// <summary>Puts something into the renderbuffer that is bound.</summary>
    private void SoilRenderbuffer(uint format)
    {
        GlesFunctions gl = Driver;
        Span<int> renderbuffer = [0], bound = [0], depthMask = [0], stencilMask = [0], colorMask = [0, 0, 0, 0];
        gl.GetIntegerv(GL_RENDERBUFFER_BINDING, renderbuffer);
        gl.GetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, bound);

        // Another program would not have had the masks of this one.
        gl.GetIntegerv(GL_COLOR_WRITEMASK, colorMask);
        gl.GetIntegerv(GL_DEPTH_WRITEMASK, depthMask);
        gl.GetIntegerv(GL_STENCIL_WRITEMASK, stencilMask);
        bool isInBox = gl.IsEnabled(GL_SCISSOR_TEST), isDiscarded = gl.IsEnabled(GL_RASTERIZER_DISCARD);
        gl.ColorMask(true, true, true, true);
        gl.DepthMask(true);
        gl.StencilMask(uint.MaxValue);
        gl.Disable(GL_SCISSOR_TEST);
        gl.Disable(GL_RASTERIZER_DISCARD);
        Span<uint> framebuffer = [0];
        gl.GenFramebuffers(framebuffer);
        gl.BindFramebuffer(GL_FRAMEBUFFER, framebuffer[0]);
        uint place = format switch
        {
            GL_DEPTH_COMPONENT16 or GL_DEPTH_COMPONENT24 or GL_DEPTH_COMPONENT32F => GL_DEPTH_ATTACHMENT,
            GL_DEPTH24_STENCIL8 or GL_DEPTH32F_STENCIL8 => GL_DEPTH_STENCIL_ATTACHMENT,
            _ => GL_COLOR_ATTACHMENT0,
        };
        gl.FramebufferRenderbuffer(GL_FRAMEBUFFER, place, GL_RENDERBUFFER, (uint)renderbuffer[0]);
        NumberKind kind = ImageFormat.All(isWebGL2: true).FirstOrDefault(found => found.Storage == format)?.Kind ?? NumberKind.Float;
        if (place != GL_COLOR_ATTACHMENT0)
            gl.ClearBufferfi(GL_DEPTH_STENCIL, 0, 0.1f, 0xAB);
        else if (kind == NumberKind.Signed)
            gl.ClearBufferiv(GL_COLOR, 0, [-7, 7, 7, 7]);
        else if (kind == NumberKind.Unsigned)
            gl.ClearBufferuiv(GL_COLOR, 0, [7, 7, 7, 7]);
        else
            gl.ClearBufferfv(GL_COLOR, 0, [0.7f, 0.7f, 0.7f, 0.7f]);
        gl.DeleteFramebuffers(framebuffer);
        gl.BindFramebuffer(GL_FRAMEBUFFER, (uint)bound[0]);
        gl.ColorMask(colorMask[0] != 0, colorMask[1] != 0, colorMask[2] != 0, colorMask[3] != 0);
        gl.DepthMask(depthMask[0] != 0);
        gl.StencilMask((uint)stencilMask[0]);
        if (isDiscarded)
            gl.Enable(GL_RASTERIZER_DISCARD);
        if (isInBox)
            gl.Enable(GL_SCISSOR_TEST);
    }

    private nint Replace<T>(nint address, Func<T, T> replace) where T : Delegate
    {
        T replacement = replace(Marshal.GetDelegateForFunctionPointer<T>(address));
        _functions.Add(replacement);
        return Marshal.GetFunctionPointerForDelegate(replacement);
    }

    /// <summary>The real driver stays open, because other tests use it.</summary>
    public override void Dispose() => IsClosed = true;
}
