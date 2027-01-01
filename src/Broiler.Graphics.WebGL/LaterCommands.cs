using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGL;

/// <summary>
/// Commands that came after OpenGL ES 3.0 and that only extensions need. Desktop OpenGL 4.3 has all of them, and a driver of
/// OpenGL ES may have them under another name or not at all.
/// </summary>
internal sealed class LaterCommands
{
    private readonly Index? _enable;
    private readonly Index? _disable;
    private readonly Index? _blendEquation;
    private readonly Index3? _blendEquationSeparate;
    private readonly Index3? _blendFunc;
    private readonly Index5? _blendFuncSeparate;
    private readonly Mask? _colorMask;
    private readonly Index? _queryCounter;
    private readonly GetLong? _getQueryObject;

    private LaterCommands(GlesFunctions gl, Func<string, nint> getProcAddress)
    {
        IReadOnlySet<string> driver = gl.Extensions;
        bool hasAll = gl.IsDesktop || gl.Version >= new Version(3, 2);

        // Each call below names its delegate, because a compiler for native code has to see all of them.
        string? end = hasAll ? "" : driver.Contains("GL_OES_draw_buffers_indexed") ? "OES" : driver.Contains("GL_EXT_draw_buffers_indexed") ? "EXT" : null;
        nint[] found = [];
        if (end is not null && TryFind(out found, "glEnablei" + end, "glDisablei" + end, "glBlendEquationi" + end, "glBlendEquationSeparatei" + end, "glBlendFunci" + end, "glBlendFuncSeparatei" + end, "glColorMaski" + end))
        {
            _enable = Marshal.GetDelegateForFunctionPointer<Index>(found[0]);
            _disable = Marshal.GetDelegateForFunctionPointer<Index>(found[1]);
            _blendEquation = Marshal.GetDelegateForFunctionPointer<Index>(found[2]);
            _blendEquationSeparate = Marshal.GetDelegateForFunctionPointer<Index3>(found[3]);
            _blendFunc = Marshal.GetDelegateForFunctionPointer<Index3>(found[4]);
            _blendFuncSeparate = Marshal.GetDelegateForFunctionPointer<Index5>(found[5]);
            _colorMask = Marshal.GetDelegateForFunctionPointer<Mask>(found[6]);
            HasIndexedBuffers = true;
        }

        // Desktop OpenGL does not say whether something has disturbed the clock.
        TellsDisturbances = driver.Contains("GL_EXT_disjoint_timer_query");
        end = TellsDisturbances ? "EXT" : "";
        if ((gl.IsDesktop || TellsDisturbances) && TryFind(out found, "glQueryCounter" + end, "glGetQueryObjectui64v" + end))
        {
            _queryCounter = Marshal.GetDelegateForFunctionPointer<Index>(found[0]);
            _getQueryObject = Marshal.GetDelegateForFunctionPointer<GetLong>(found[1]);
            HasTimers = true;
        }

        bool TryFind(out nint[] addresses, params string[] names)
        {
            addresses = [.. names.Select(getProcAddress)];
            return !addresses.Contains(0);
        }
    }

    private delegate void Index(uint first, uint second);

    private delegate void Index3(uint buffer, uint first, uint second);

    private delegate void Index5(uint buffer, uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha);

    private delegate void Mask(uint buffer, byte red, byte green, byte blue, byte alpha);

    private delegate void GetLong(uint query, uint name, out ulong value);

    /// <summary>Whether each colour of a framebuffer can be mixed in a way of its own.</summary>
    public bool HasIndexedBuffers { get; }

    /// <summary>Whether queries can measure time.</summary>
    public bool HasTimers { get; }

    /// <summary>Whether <c>GPU_DISJOINT_EXT</c> has an answer.</summary>
    public bool TellsDisturbances { get; }

    /// <summary>Loads what the driver has. A context has to be current.</summary>
    public static LaterCommands Load(GlesFunctions gl, Func<string, nint> getProcAddress) => new(gl, getProcAddress);

    public void Enable(uint capability, uint buffer) => _enable!(capability, buffer);

    public void Disable(uint capability, uint buffer) => _disable!(capability, buffer);

    public void BlendEquation(uint buffer, uint mode) => _blendEquation!(buffer, mode);

    public void BlendEquationSeparate(uint buffer, uint modeRgb, uint modeAlpha) => _blendEquationSeparate!(buffer, modeRgb, modeAlpha);

    public void BlendFunc(uint buffer, uint source, uint target) => _blendFunc!(buffer, source, target);

    public void BlendFuncSeparate(uint buffer, uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha) => _blendFuncSeparate!(buffer, sourceRgb, targetRgb, sourceAlpha, targetAlpha);

    public void ColorMask(uint buffer, bool red, bool green, bool blue, bool alpha) => _colorMask!(buffer, ToByte(red), ToByte(green), ToByte(blue), ToByte(alpha));

    public void QueryCounter(uint query, uint target) => _queryCounter!(query, target);

    public ulong GetQueryObject(uint query, uint name)
    {
        _getQueryObject!(query, name, out ulong value);
        return value;
    }

    private static byte ToByte(bool value) => value ? (byte)1 : (byte)0;
}
