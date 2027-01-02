using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Broiler.Native.Linux.OpenGL;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// A real OpenGL driver, to see what it thinks of the shaders that the front end writes. This binds only
/// the few functions that the tests need. Shaders stay until <see cref="Forget"/> is called, because some of
/// them come again and again.
/// </summary>
internal sealed class OpenGlDriver
{
    private const int SurfacelessPlatform = 0x31DD;
    private const int EsApi = 0x30A0;
    private const int EsBit = 0x40;

    private const int CompileStatus = 0x8B81;
    private const int LinkStatus = 0x8B82;
    private const int ActiveUniforms = 0x8B86;
    private const int ActiveAttributes = 0x8B89;
    private const int ActiveUniformBlocks = 0x8A36;
    private const int CapturedVaryings = 0x8C83;
    private const uint InterleavedAttributes = 0x8C8C;
    private const uint VertexShader = 0x8B31;
    private const uint FragmentShader = 0x8B30;
    private const uint Texture2D = 0x0DE1;
    private const uint FramebufferTarget = 0x8D40;
    private const uint FirstAttachment = 0x8CE0;
    private const uint Rgba = 0x1908;
    private const uint UnsignedByte = 0x1401;
    private const uint UniformBuffer = 0x8A11;

    private static readonly Dictionary<bool, OpenGlDriver> Opened = [];

    private readonly IntPtr _display;
    private readonly IntPtr _context;
    private readonly int _api;
    private readonly Dictionary<(GlslStage, string), uint> _shaders = [];

    /// <summary>The buffer for each place that a block of uniforms can have.</summary>
    private readonly Dictionary<uint, uint> _buffers = [];

    private readonly CreateShaderProc _createShader;
    private readonly ShaderSourceProc _shaderSource;
    private readonly NameProc _compileShader;
    private readonly AskProc _getShader;
    private readonly LogProc _getShaderLog;
    private readonly CreateProgramProc _createProgram;
    private readonly PairProc _attachShader;
    private readonly NameProc _linkProgram;
    private readonly NameProc _deleteShader;
    private readonly NameProc _deleteProgram;
    private readonly AskProc _getProgram;
    private readonly LogProc _getProgramLog;
    private readonly ActiveProc _getActiveAttribute;
    private readonly ActiveProc _getActiveUniform;
    private readonly ActiveProc _getCaptured;
    private readonly AskManyProc _getActiveUniforms;
    private readonly AskPartProc _getActiveBlock;
    private readonly PartNameProc _getActiveBlockName;
    private readonly LocationProc _getAttributeLocation;
    private readonly LocationProc _getOutputLocation;
    private readonly BindProc _bindAttribute;
    private readonly CaptureProc _capture;
    private readonly DrawProc _drawArrays;
    private readonly ClearProc _clear;

    /// <summary>It is one for desktop OpenGL, and not for OpenGL ES.</summary>
    public bool IsDesktop => _api != EsApi;

    private OpenGlDriver(IntPtr display, IntPtr context, int api)
    {
        _display = display;
        _context = context;
        _api = api;
        Enter();
        _createShader = Load<CreateShaderProc>("glCreateShader");
        _shaderSource = Load<ShaderSourceProc>("glShaderSource");
        _compileShader = Load<NameProc>("glCompileShader");
        _getShader = Load<AskProc>("glGetShaderiv");
        _getShaderLog = Load<LogProc>("glGetShaderInfoLog");
        _createProgram = Load<CreateProgramProc>("glCreateProgram");
        _attachShader = Load<PairProc>("glAttachShader");
        _linkProgram = Load<NameProc>("glLinkProgram");
        _deleteShader = Load<NameProc>("glDeleteShader");
        _deleteProgram = Load<NameProc>("glDeleteProgram");
        _getProgram = Load<AskProc>("glGetProgramiv");
        _getProgramLog = Load<LogProc>("glGetProgramInfoLog");
        _getActiveAttribute = Load<ActiveProc>("glGetActiveAttrib");
        _getActiveUniform = Load<ActiveProc>("glGetActiveUniform");
        _getCaptured = Load<ActiveProc>("glGetTransformFeedbackVarying");
        _getActiveUniforms = Load<AskManyProc>("glGetActiveUniformsiv");
        _getActiveBlock = Load<AskPartProc>("glGetActiveUniformBlockiv");
        _getActiveBlockName = Load<PartNameProc>("glGetActiveUniformBlockName");
        _getAttributeLocation = Load<LocationProc>("glGetAttribLocation");
        _getOutputLocation = Load<LocationProc>("glGetFragDataLocation");
        _bindAttribute = Load<BindProc>("glBindAttribLocation");
        _capture = Load<CaptureProc>("glTransformFeedbackVaryings");
        _drawArrays = Load<DrawProc>("glDrawArrays");
        _clear = Load<ClearProc>("glClear");
        PrepareDrawing();
    }

    /// <summary>Whether there is a driver here. Where one is required, there always is.</summary>
    public static bool IsAvailable
    {
        get
        {
            try
            {
                Open(isDesktop: false);
                return true;
            }
            catch (InvalidOperationException) when (Environment.GetEnvironmentVariable("BROILER_REQUIRE_OPENGL") != "1")
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Opens the driver of this system with a context for OpenGL ES 3, or for desktop OpenGL 4.3. The
    /// context is current when this returns.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no such driver here.</exception>
    public static OpenGlDriver Open(bool isDesktop)
    {
        if (Opened.TryGetValue(isDesktop, out OpenGlDriver? driver))
        {
            driver.Enter();
            return driver;
        }

        if (!OperatingSystem.IsLinux())
            throw new InvalidOperationException("only Linux has EGL");
        try
        {
            driver = Create(isDesktop);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }

        Opened.Add(isDesktop, driver);
        return driver;
    }

    private static OpenGlDriver Create(bool isDesktop)
    {
        IntPtr display = Load<GetPlatformDisplayProc>("eglGetPlatformDisplayEXT")(SurfacelessPlatform, IntPtr.Zero, null);
        Require(display != IntPtr.Zero, "a display");
        Require(LinuxEglNative.Initialize(display, out _, out _) == LinuxEglNative.EGL_TRUE, "an EGL driver");

        int api = isDesktop ? LinuxEglNative.EGL_OPENGL_API : EsApi;
        Require(LinuxEglNative.BindApi(api) == LinuxEglNative.EGL_TRUE, "the API");
        var configs = new IntPtr[1];
        int[] wanted = [LinuxEglNative.EGL_RENDERABLE_TYPE, isDesktop ? LinuxEglNative.EGL_OPENGL_BIT : EsBit, LinuxEglNative.EGL_SURFACE_TYPE, LinuxEglNative.EGL_PBUFFER_BIT, LinuxEglNative.EGL_NONE];
        Require(LinuxEglNative.ChooseConfig(display, wanted, configs, 1, out int count) == LinuxEglNative.EGL_TRUE && count > 0, "a configuration");
        int[] version = isDesktop
            ? [LinuxEglNative.EGL_CONTEXT_MAJOR_VERSION, 4, LinuxEglNative.EGL_CONTEXT_MINOR_VERSION, 3, LinuxEglNative.EGL_CONTEXT_OPENGL_PROFILE_MASK, LinuxEglNative.EGL_CONTEXT_OPENGL_CORE_PROFILE_BIT, LinuxEglNative.EGL_NONE]
            : [LinuxEglNative.EGL_CONTEXT_MAJOR_VERSION, 3, LinuxEglNative.EGL_NONE];
        IntPtr context = LinuxEglNative.CreateContext(display, configs[0], IntPtr.Zero, version);
        Require(context != IntPtr.Zero, "a context");
        return new OpenGlDriver(display, context, api);
    }

    private static void Require(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException($"EGL does not give {what}");
    }

    private static T Load<T>(string name) where T : Delegate
    {
        IntPtr address = LinuxEglNative.GetProcAddress(name);
        Require(address != IntPtr.Zero, name);
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private void Enter()
    {
        LinuxEglNative.BindApi(_api);
        Require(LinuxEglNative.MakeCurrent(_display, IntPtr.Zero, IntPtr.Zero, _context) == LinuxEglNative.EGL_TRUE, "a context without a surface");
    }

    // ---- shaders and programs ----------------------------------------------------------------------

    /// <summary>Compiles a shader. Answers what is wrong with it, or null.</summary>
    public string? Compile(GlslStage stage, string source)
    {
        MakeShader(stage, source, out string? problem);
        return problem;
    }

    /// <summary>
    /// Links a program in the way that its description asks for. Answers what is wrong or different, or null. The driver may
    /// do without some of the variables, and without the end of an array. It must not have others, and those that it has must
    /// be where the description says.
    /// </summary>
    public string? Link(GlslProgram known)
    {
        // Mesa captures at most 64 numbers, and some recorded programs want more.
        bool capturesAll = known.CapturedVaryings.Count is > 0 and <= 16;
        uint program = MakeProgram(known.VertexSource, known.FragmentSource, out string? problem, program =>
        {
            foreach (GlslActiveVariable attribute in known.Attributes.Where(attribute => attribute.Location is not null))
                _bindAttribute(program, (uint)attribute.Location!.Value, attribute.DriverName);
            if (capturesAll)
                _capture(program, known.CapturedVaryings.Count, [.. known.CapturedVaryings.Select(varying => varying.DriverName)], InterleavedAttributes);
        });
        problem ??= FindDifferences(program, known, capturesAll ? known.CapturedVaryings : []).FirstOrDefault();
        _deleteProgram(program);
        return problem;
    }

    private IEnumerable<string> FindDifferences(uint program, GlslProgram known, IReadOnlyList<GlslActiveVariable> wanted)
    {
        Dictionary<string, GlslActiveVariable> attributes = known.Attributes.ToDictionary(variable => variable.DriverName);
        Dictionary<string, GlslActiveVariable> uniforms = known.Uniforms.ToDictionary(variable => variable.DriverName);
        Dictionary<string, GlslActiveBlock> blocks = known.Blocks.ToDictionary(block => block.DriverName);
        foreach (GlslActiveVariable attribute in ListActive(program, ActiveAttributes, _getActiveAttribute))
        {
            GlslActiveVariable? own = attributes.GetValueOrDefault(attribute.DriverName);
            int place = _getAttributeLocation(program, attribute.DriverName);
            if (own is null || own.Type != attribute.Type || (own.Location ?? -1) != place)
                yield return $"the driver has the attribute {attribute} at {place}, and the front end {own}";
        }

        List<GlslActiveVariable> active = ListActive(program, ActiveUniforms, _getActiveUniform);
        for (int i = 0; i < active.Count; i++)
        {
            // With the zero, the front end hides where a loop ends. The other one is for the core.
            if (active[i].DriverName == "zero" || active[i].DriverName == known.PointShrink)
                continue;
            GlslActiveVariable? own = uniforms.GetValueOrDefault(active[i].DriverName);
            if (own is null || own.Type != active[i].Type || own.Size < active[i].Size)
            {
                yield return $"the driver has the uniform {active[i]}, and the front end {own}";
                continue;
            }

            int Ask(uint what)
            {
                var answer = new int[1];
                _getActiveUniforms(program, 1, [(uint)i], what, answer);
                return answer[0];
            }

            string actual = Ask(0x8A3A) is var block && block < 0 ? "no block" : $"{NameOfBlock(program, block)} at {Ask(0x8A3B)} {Ask(0x8A3C)} {Ask(0x8A3D)} {Ask(0x8A3E)}";
            string expected = own.Place is not { } place ? "no block" : $"{known.Blocks[place.Block].DriverName} at {place.Offset} {place.ArrayStride} {place.MatrixStride} {(place.IsRowMajor ? 1 : 0)}";
            if (actual != expected)
                yield return $"the driver has the uniform '{own.Name}' in {actual}, and the front end in {expected}";
        }

        _getProgram(program, ActiveUniformBlocks, out int count);
        for (int i = 0; i < count; i++)
        {
            string name = NameOfBlock(program, i);
            _getActiveBlock(program, (uint)i, 0x8A40, out int size);

            // Drivers round the size up.
            if (!blocks.TryGetValue(name, out GlslActiveBlock? own) || size < own.Size || size >= own.Size + 16)
                yield return $"the driver has the block {name} with {size} bytes, and the front end {own}";
        }

        foreach (GlslActiveVariable output in known.Outputs)
        {
            if (_getOutputLocation(program, output.DriverName) is var place && place != output.Location)
                yield return $"the driver has the output '{output.Name}' at {place}, and the front end at {output.Location}";
        }

        List<GlslActiveVariable> captured = ListActive(program, CapturedVaryings, _getCaptured);
        if (!captured.Select(varying => (varying.DriverName, varying.Type, varying.Size)).SequenceEqual(wanted.Select(varying => (varying.DriverName, varying.Type, varying.Size))))
            yield return $"the driver captures {string.Join(", ", captured)}, and the front end wants {string.Join(", ", wanted)}";
    }

    private string NameOfBlock(uint program, int block)
    {
        var name = new byte[4096];
        _getActiveBlockName(program, (uint)block, name.Length, out int length, name);
        return Encoding.UTF8.GetString(name, 0, length);
    }

    /// <summary>Deletes all shaders. A long run would otherwise need more and more memory.</summary>
    public void Forget()
    {
        foreach (uint shader in _shaders.Values)
            _deleteShader(shader);
        _shaders.Clear();
    }

    private uint MakeShader(GlslStage stage, string source, out string? problem)
    {
        problem = null;
        if (_shaders.TryGetValue((stage, source), out uint shader))
        {
            _getShader(shader, CompileStatus, out int wasCompiled);
            problem = wasCompiled == 0 ? ReadLog(shader, _getShaderLog) : null;
            return shader;
        }

        shader = _createShader(stage == GlslStage.Vertex ? VertexShader : FragmentShader);
        _shaderSource(shader, 1, [source], [source.Length]);
        _compileShader(shader);
        _getShader(shader, CompileStatus, out int isCompiled);
        if (isCompiled == 0)
            problem = ReadLog(shader, _getShaderLog);
        _shaders.Add((stage, source), shader);
        return shader;
    }

    private uint MakeProgram(string vertex, string fragment, out string? problem, Action<uint>? prepare = null)
    {
        uint program = _createProgram();
        foreach ((GlslStage stage, string source) in new[] { (GlslStage.Vertex, vertex), (GlslStage.Fragment, fragment) })
        {
            _attachShader(program, MakeShader(stage, source, out problem));
            if (problem is not null)
                return program;
        }

        prepare?.Invoke(program);
        _linkProgram(program);
        _getProgram(program, LinkStatus, out int isLinked);
        problem = isLinked == 0 ? ReadLog(program, _getProgramLog) : null;
        return program;
    }

    private List<GlslActiveVariable> ListActive(uint program, int what, ActiveProc get)
    {
        _getProgram(program, what, out int count);
        var list = new List<GlslActiveVariable>(count);
        var name = new byte[4096];
        for (uint i = 0; i < count; i++)
        {
            get(program, i, name.Length, out int length, out int size, out uint type, name);
            list.Add(new GlslActiveVariable("", Encoding.UTF8.GetString(name, 0, length), type, size));
        }

        return list;
    }

    private static string ReadLog(uint name, LogProc get)
    {
        var text = new byte[4096];
        get(name, text.Length, out int length, text);
        return Encoding.UTF8.GetString(text, 0, length).Trim();
    }

    // ---- drawing -----------------------------------------------------------------------------------

    /// <summary>Two buffers of one pixel each to draw to, and three textures that are red, green and blue.</summary>
    private void PrepareDrawing()
    {
        // A core profile does not draw without a vertex array, even if there is nothing in it.
        var name = new uint[1];
        Load<GenerateProc>("glGenVertexArrays")(1, name);
        Load<NameProc>("glBindVertexArray")(name[0]);

        var textures = new uint[5];
        Load<GenerateProc>("glGenTextures")(textures.Length, textures);
        Load<GenerateProc>("glGenFramebuffers")(1, name);
        Load<TargetProc>("glBindFramebuffer")(FramebufferTarget, name[0]);
        var bindTexture = Load<TargetProc>("glBindTexture");
        var fill = Load<TextureImageProc>("glTexImage2D");
        var setParameter = Load<TextureParameterProc>("glTexParameteri");
        for (uint i = 0; i < 2; i++)
        {
            bindTexture(Texture2D, textures[3 + i]);
            fill(Texture2D, 0, (int)Rgba, 1, 1, 0, Rgba, UnsignedByte, new byte[4]);
            Load<AttachProc>("glFramebufferTexture2D")(FramebufferTarget, FirstAttachment + i, Texture2D, textures[3 + i], 0);
        }

        for (uint i = 0; i < 3; i++)
        {
            Load<NameProc>("glActiveTexture")(0x84C0 + i);
            bindTexture(Texture2D, textures[i]);
            var color = new byte[] { 0, 0, 0, 255 };
            color[i] = 255;
            fill(Texture2D, 0, (int)Rgba, 1, 1, 0, Rgba, UnsignedByte, color);
            setParameter(Texture2D, 0x2801, 0x2600);
            setParameter(Texture2D, 0x2800, 0x2600);
        }

        PrepareOtherTextures();
        Load<ViewportProc>("glViewport")(0, 0, 1, 1);
        Load<ClearColorProc>("glClearColor")(0, 0, 1, 1);
        Load<ListProc>("glDrawBuffers")(2, [FirstAttachment, FirstAttachment + 1]);
    }

    /// <summary>
    /// Textures of the kinds that OpenGL ES 2.0 does not have. Each has 2 texels in each direction, and every byte or
    /// number of them counts: the first texel of 4 and 5 is (0, 1, 2, 3) / 255, and that of 7 and 8 is (0, 1, 2, 3).
    /// </summary>
    private void PrepareOtherTextures()
    {
        const uint texture3D = 0x806F, textureArray = 0x8C1A, rgbaInteger = 0x8D99;
        var names = new uint[5];
        Load<GenerateProc>("glGenTextures")(names.Length, names);
        var activate = Load<NameProc>("glActiveTexture");
        var bind = Load<TargetProc>("glBindTexture");
        var setParameter = Load<TextureParameterProc>("glTexParameteri");
        byte[] bytes = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
        byte[] numbers = [.. Enumerable.Range(0, 16).SelectMany(BitConverter.GetBytes)];
        foreach ((uint unit, uint target, Action fill) in new (uint, uint, Action)[]
        {
            (4, texture3D, () => Load<VolumeProc>("glTexImage3D")(texture3D, 0, 0x8058, 2, 2, 2, 0, Rgba, UnsignedByte, bytes)),
            (5, textureArray, () => Load<VolumeProc>("glTexImage3D")(textureArray, 0, 0x8058, 2, 2, 2, 0, Rgba, UnsignedByte, bytes)),

            // Depths of 0, 1, 0 and 1. A comparison says whether the given one is not larger.
            (6, Texture2D, () => Load<TextureImageProc>("glTexImage2D")(Texture2D, 0, 0x81A6, 2, 2, 0, 0x1902, 0x1405, [0, 0, 0, 0, 255, 255, 255, 255, 0, 0, 0, 0, 255, 255, 255, 255])),
            (7, Texture2D, () => Load<TextureImageProc>("glTexImage2D")(Texture2D, 0, 0x8D82, 2, 2, 0, rgbaInteger, 0x1404, numbers)),
            (8, Texture2D, () => Load<TextureImageProc>("glTexImage2D")(Texture2D, 0, 0x8D70, 2, 2, 0, rgbaInteger, 0x1405, numbers)),
        })
        {
            activate(0x84C0 + unit);
            bind(target, names[unit - 4]);
            fill();
            setParameter(target, 0x2801, 0x2600);
            setParameter(target, 0x2800, 0x2600);
            if (unit == 6)
                setParameter(target, 0x884C, 0x884E);
        }
    }

    /// <summary>
    /// Draws one point over two buffers of one pixel, which are blue before. Answers their colours as
    /// <c>0,255,0,255 0,0,255,255</c>.
    /// </summary>
    /// <param name="set">Values for uniforms, by the names that the driver knows. The three textures have the numbers 0 to 2.</param>
    public string Draw(GlslProgram program, params (string Name, object Value)[] set) => Draw(program.VertexSource, program.FragmentSource, set);

    /// <summary>The same for two shaders in any version of the language that the driver knows.</summary>
    /// <param name="sets">For each of these sets of values, there is one drawing.</param>
    public string Draw(string vertex, string fragment, params IReadOnlyList<(string Name, object Value)[]> sets)
    {
        uint program = MakeProgram(vertex, fragment, out string? problem);
        if (problem is null)
        {
            Load<NameProc>("glUseProgram")(program);
            problem = string.Join(" | ", sets.Select(set => Draw(program, set)));
            Load<NameProc>("glUseProgram")(0);
        }

        _deleteProgram(program);
        return problem;
    }

    /// <summary>Gives a block of uniforms its values. A driver may have left out one that the shader does not use.</summary>
    private void SetBlock(uint program, string name, byte[] bytes)
    {
        uint index = Load<BlockIndexProc>("glGetUniformBlockIndex")(program, name);
        if (index == uint.MaxValue)
            return;
        if (!_buffers.TryGetValue(index, out uint buffer))
        {
            var names = new uint[1];
            Load<GenerateProc>("glGenBuffers")(1, names);
            buffer = names[0];
            _buffers.Add(index, buffer);
        }

        Load<TargetProc>("glBindBuffer")(UniformBuffer, buffer);
        Load<FillProc>("glBufferData")(UniformBuffer, bytes.Length, bytes, 0x88E8);
        Load<BindBaseProc>("glBindBufferBase")(UniformBuffer, index, buffer);
        Load<PlaceProc>("glUniformBlockBinding")(program, index, index);
    }

    private string Draw(uint program, (string Name, object Value)[] set)
    {
        foreach ((string uniform, object value) in set)
        {
            int location = Load<LocationProc>("glGetUniformLocation")(program, uniform);
            switch (value)
            {
                case int number:
                    Load<SetIntProc>("glUniform1i")(location, number);
                    break;
                case uint[] { Length: 2 } numbers:
                    Load<SetUnsignedProc>("glUniform2uiv")(location, 1, numbers);
                    break;
                case float[] { Length: 6 } numbers:
                    Load<SetMatrixProc>("glUniformMatrix3x2fv")(location, 1, 0, numbers);
                    break;
                case byte[] bytes:
                    SetBlock(program, uniform, bytes);
                    break;
                case float[] { Length: 2 } numbers:
                    Load<SetFloatsProc>("glUniform2fv")(location, 1, numbers);
                    break;
                case float[] numbers:
                    Load<SetFloatsProc>("glUniform3fv")(location, 1, numbers);
                    break;
                default:
                    Load<SetFloatProc>("glUniform1f")(location, (float)value);
                    break;
            }
        }

        _clear(0x4000);
        _drawArrays(0, 0, 1);
        var colors = new List<string>();
        for (uint i = 0; i < 2; i++)
        {
            var pixel = new byte[4];
            Load<NameProc>("glReadBuffer")(FirstAttachment + i);
            Load<ReadPixelsProc>("glReadPixels")(0, 0, 1, 1, Rgba, UnsignedByte, pixel);
            colors.Add(string.Join(',', pixel));
        }

        uint error = Load<GetErrorProc>("glGetError")();
        return error == 0 ? string.Join(' ', colors) : $"error 0x{error:X}";
    }

    private delegate IntPtr GetPlatformDisplayProc(int platform, IntPtr nativeDisplay, int[]? attributes);

    private delegate uint CreateShaderProc(uint type);

    private delegate uint CreateProgramProc();

    private delegate uint GetErrorProc();

    private delegate void ShaderSourceProc(uint shader, int count, string[] sources, int[] lengths);

    private delegate void NameProc(uint name);

    private delegate void PairProc(uint program, uint shader);

    private delegate void TargetProc(uint target, uint name);

    private delegate void AskProc(uint name, int what, out int answer);

    private delegate void LogProc(uint name, int size, out int length, [Out] byte[] text);

    private delegate void ActiveProc(uint program, uint index, int bufferSize, out int length, out int size, out uint type, [Out] byte[] name);

    private delegate int LocationProc(uint program, string name);

    private delegate void AskManyProc(uint program, int count, uint[] indices, uint what, [Out] int[] answers);

    private delegate void AskPartProc(uint program, uint index, uint what, out int answer);

    private delegate void PartNameProc(uint program, uint index, int size, out int length, [Out] byte[] name);

    private delegate void BindProc(uint program, uint place, string name);

    private delegate void CaptureProc(uint program, int count, string[] names, uint mode);

    private delegate void SetIntProc(int location, int value);

    private delegate void SetFloatProc(int location, float value);

    private delegate void SetFloatsProc(int location, int count, float[] values);

    private delegate void SetUnsignedProc(int location, int count, uint[] values);

    private delegate void SetMatrixProc(int location, int count, byte isRowMajor, float[] values);

    private delegate void FillProc(uint target, nint size, byte[] bytes, uint usage);

    private delegate uint BlockIndexProc(uint program, string name);

    private delegate void BindBaseProc(uint target, uint index, uint name);

    private delegate void PlaceProc(uint program, uint block, uint place);

    private delegate void GenerateProc(int count, [Out] uint[] names);

    private delegate void ListProc(int count, uint[] values);

    private delegate void TextureImageProc(uint target, int level, int internalFormat, int width, int height, int border, uint format, uint type, byte[] pixels);

    private delegate void VolumeProc(uint target, int level, int internalFormat, int width, int height, int depth, int border, uint format, uint type, byte[] pixels);

    private delegate void TextureParameterProc(uint target, uint name, int value);

    private delegate void AttachProc(uint target, uint attachment, uint textureTarget, uint texture, int level);

    private delegate void ViewportProc(int x, int y, int width, int height);

    private delegate void ClearColorProc(float red, float green, float blue, float alpha);

    private delegate void ClearProc(uint buffers);

    private delegate void DrawProc(uint mode, int first, int count);

    private delegate void ReadPixelsProc(int x, int y, int width, int height, uint format, uint type, [Out] byte[] pixels);
}
