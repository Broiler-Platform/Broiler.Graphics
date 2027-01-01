using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// OES_draw_buffers_indexed: each draw buffer takes new colours in a way of its own.
public sealed partial class WebGL2Context
{
    /// <summary><c>enableiOES</c></summary>
    /// <param name="target"><c>BLEND</c></param>
    /// <param name="index">The number of the draw buffer, as in all operations here.</param>
    public void Enablei(uint target, uint index) => Switch(target, index, on: true, "enableiOES");

    /// <summary><c>disableiOES</c></summary>
    /// <param name="target"><c>BLEND</c></param>
    public void Disablei(uint target, uint index) => Switch(target, index, on: false, "disableiOES");

    /// <summary><c>blendEquationiOES</c></summary>
    public void BlendEquationi(uint index, uint mode)
    {
        const string Operation = "blendEquationiOES";
        if (!Begin() || !HasDrawBuffer(index, Operation) || !IsBlendEquation(mode, Operation))
            return;

        ColorWriting writing = _state.Writing[index];
        (writing.EquationRgb, writing.EquationAlpha) = (mode, mode);
        _device.Later.BlendEquation(index, mode);
    }

    /// <summary><c>blendEquationSeparateiOES</c></summary>
    public void BlendEquationSeparatei(uint index, uint modeRgb, uint modeAlpha)
    {
        const string Operation = "blendEquationSeparateiOES";
        if (!Begin() || !HasDrawBuffer(index, Operation) || !IsBlendEquation(modeRgb, Operation) || !IsBlendEquation(modeAlpha, Operation))
            return;

        ColorWriting writing = _state.Writing[index];
        (writing.EquationRgb, writing.EquationAlpha) = (modeRgb, modeAlpha);
        _device.Later.BlendEquationSeparate(index, modeRgb, modeAlpha);
    }

    /// <summary><c>blendFunciOES</c></summary>
    public void BlendFunci(uint index, uint source, uint target) => SetBlendFunc(index, source, target, source, target, "blendFunciOES");

    /// <summary><c>blendFuncSeparateiOES</c></summary>
    public void BlendFuncSeparatei(uint index, uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha) =>
        SetBlendFunc(index, sourceRgb, targetRgb, sourceAlpha, targetAlpha, "blendFuncSeparateiOES");

    /// <summary><c>colorMaskiOES</c></summary>
    public void ColorMaski(uint index, bool red, bool green, bool blue, bool alpha)
    {
        if (!Begin() || !HasDrawBuffer(index, "colorMaskiOES"))
            return;

        bool[] mask = _state.Writing[index].Mask;
        (mask[0], mask[1], mask[2], mask[3]) = (red, green, blue, alpha);
        _state.HasOwnMasks = true;
        _device.Later.ColorMask(index, red, green, blue, alpha);
    }

    /// <summary>
    /// Whether one draw buffer is mixed with the constant colour and another one with the constant alpha. Some interfaces
    /// below OpenGL have only one constant for both (WebGL 1.0, 6.15). Like Chromium, this counts all that are switched on.
    /// </summary>
    private bool HasBothConstants()
    {
        bool hasColor = false;
        bool hasAlpha = false;
        foreach (ColorWriting writing in _state.Writing)
        {
            if (!writing.Blends)
                continue;

            hasColor |= IsConstantColor(writing.SourceRgb) || IsConstantColor(writing.TargetRgb);
            hasAlpha |= IsConstantAlpha(writing.SourceRgb) || IsConstantAlpha(writing.TargetRgb);
        }

        return hasColor && hasAlpha;
    }

    private void Switch(uint target, uint index, bool on, string operation)
    {
        if (!Begin() || !HasAskedFor(WebGLExtensions.DrawBuffersIndexed, operation))
            return;
        if (target != GL_BLEND)
        {
            Fail(GL_INVALID_ENUM, operation, "The target is not BLEND.");
            return;
        }

        if (!HasDrawBuffer(index, operation))
            return;

        _state.Writing[index].Blends = on;
        if (index == 0)
            _state.Enabled = on ? _state.Enabled | Capability.Blend : _state.Enabled & ~Capability.Blend;
        if (on)
            _device.Later.Enable(target, index);
        else
            _device.Later.Disable(target, index);
    }

    private void SetBlendFunc(uint index, uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha, string operation)
    {
        if (!Begin() || !HasDrawBuffer(index, operation) || !AreBlendFactors(sourceRgb, targetRgb, sourceAlpha, targetAlpha, operation))
            return;

        ColorWriting writing = _state.Writing[index];
        (writing.SourceRgb, writing.TargetRgb, writing.SourceAlpha, writing.TargetAlpha) = (sourceRgb, targetRgb, sourceAlpha, targetAlpha);
        _device.Later.BlendFuncSeparate(index, sourceRgb, targetRgb, sourceAlpha, targetAlpha);
    }

    /// <summary>Whether the page has asked for the extension, and the draw buffer exists.</summary>
    private bool HasDrawBuffer(uint index, string operation)
    {
        if (!HasAskedFor(WebGLExtensions.DrawBuffersIndexed, operation))
            return false;
        if (index < (uint)_state.Writing.Length)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The number is not less than MAX_DRAW_BUFFERS.");
        return false;
    }

    /// <summary>What the extension adds to <c>getIndexedParameter</c>.</summary>
    private WebGLValue GetDrawBufferParameter(uint name, uint index, string operation)
    {
        if (!Has(WebGLExtensions.DrawBuffersIndexed) || name is not (GL_BLEND_EQUATION_RGB or GL_BLEND_EQUATION_ALPHA or GL_BLEND_SRC_RGB or GL_BLEND_SRC_ALPHA or
            GL_BLEND_DST_RGB or GL_BLEND_DST_ALPHA or GL_COLOR_WRITEMASK))
        {
            Fail(GL_INVALID_ENUM, operation, "There is no such parameter.");
            return WebGLValue.Null;
        }

        if (!HasDrawBuffer(index, operation))
            return WebGLValue.Null;

        ColorWriting writing = _state.Writing[index];
        return name switch
        {
            GL_BLEND_EQUATION_RGB => WebGLValue.From(writing.EquationRgb),
            GL_BLEND_EQUATION_ALPHA => WebGLValue.From(writing.EquationAlpha),
            GL_BLEND_SRC_RGB => WebGLValue.From(writing.SourceRgb),
            GL_BLEND_SRC_ALPHA => WebGLValue.From(writing.SourceAlpha),
            GL_BLEND_DST_RGB => WebGLValue.From(writing.TargetRgb),
            GL_BLEND_DST_ALPHA => WebGLValue.From(writing.TargetAlpha),
            _ => WebGLValue.List(writing.Mask),
        };
    }
}
