using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// The state that a page sets, and the questions about it.
public partial class WebGLContext
{
    /// <summary><c>enable</c></summary>
    public void Enable(uint capability) => Switch(capability, true, "enable");

    /// <summary><c>disable</c></summary>
    public void Disable(uint capability) => Switch(capability, false, "disable");

    /// <summary><c>isEnabled</c></summary>
    public bool IsEnabled(uint capability)
    {
        if (!Begin())
            return false;

        Capability known = CapabilityOf(capability);
        if (known == Capability.None)
            Fail(GL_INVALID_ENUM, "isEnabled", "There is no such capability.");
        return _state.Has(known);
    }

    /// <summary><c>blendColor</c>. In WebGL 1, the numbers are kept between 0 and 1.</summary>
    public void BlendColor(float red, float green, float blue, float alpha)
    {
        if (!Begin())
            return;

        // Without floating-point colours, nobody could do anything with other numbers.
        ReadOnlySpan<float> color = IsWebGL2 || Has(AnyFloatColors) ? [red, green, blue, alpha] : [Clamp(red), Clamp(green), Clamp(blue), Clamp(alpha)];
        color.CopyTo(_state.BlendColor);
        _gl.BlendColor(OrZero(color[0]), OrZero(color[1]), OrZero(color[2]), OrZero(color[3]));
    }

    /// <summary><c>blendEquation</c></summary>
    public void BlendEquation(uint mode)
    {
        if (Begin() && IsBlendEquation(mode, "blendEquation"))
            SetBlendEquation(mode, mode);
    }

    /// <summary><c>blendEquationSeparate</c></summary>
    public void BlendEquationSeparate(uint modeRgb, uint modeAlpha)
    {
        const string Operation = "blendEquationSeparate";
        if (Begin() && IsBlendEquation(modeRgb, Operation) && IsBlendEquation(modeAlpha, Operation))
            SetBlendEquation(modeRgb, modeAlpha);
    }

    /// <summary><c>blendFunc</c></summary>
    public void BlendFunc(uint source, uint target) => SetBlendFunc(source, target, source, target, "blendFunc");

    /// <summary><c>blendFuncSeparate</c></summary>
    public void BlendFuncSeparate(uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha) =>
        SetBlendFunc(sourceRgb, targetRgb, sourceAlpha, targetAlpha, "blendFuncSeparate");

    /// <summary><c>clearColor</c>. A value that is no number counts as 0, and as 1 for alpha.</summary>
    public void ClearColor(float red, float green, float blue, float alpha)
    {
        if (!Begin())
            return;

        ReadOnlySpan<float> color = [OrZero(red), OrZero(green), OrZero(blue), float.IsNaN(alpha) ? 1 : alpha];
        color.CopyTo(_state.ClearColor);
        _gl.ClearColor(color[0], color[1], color[2], color[3]);
    }

    /// <summary><c>clearDepth</c></summary>
    public void ClearDepth(float depth)
    {
        if (!Begin())
            return;

        _state.ClearDepth = Clamp(depth);
        _gl.ClearDepthf(_state.ClearDepth);
    }

    /// <summary><c>clearStencil</c></summary>
    public void ClearStencil(int value)
    {
        if (!Begin())
            return;

        _state.ClearStencil = value;
        _gl.ClearStencil(value);
    }

    /// <summary><c>colorMask</c></summary>
    public void ColorMask(bool red, bool green, bool blue, bool alpha)
    {
        if (!Begin())
            return;

        ReadOnlySpan<bool> mask = [red, green, blue, alpha];
        foreach (ColorWriting writing in _state.Writing)
            mask.CopyTo(writing.Mask);
        _state.HasOwnMasks = false;
        _gl.ColorMask(red, green, blue, alpha);
    }

    /// <summary><c>cullFace</c></summary>
    public void CullFace(uint mode)
    {
        if (!Begin() || !IsFace(mode, "cullFace"))
            return;

        _state.CullFaceMode = mode;
        _gl.CullFace(mode);
    }

    /// <summary><c>depthFunc</c></summary>
    public void DepthFunc(uint func)
    {
        if (!Begin() || !IsComparison(func, "depthFunc"))
            return;

        _state.DepthFunc = func;
        _gl.DepthFunc(func);
    }

    /// <summary><c>depthMask</c></summary>
    public void DepthMask(bool flag)
    {
        if (!Begin())
            return;

        _state.DepthMask = flag;
        _gl.DepthMask(flag);
    }

    /// <summary><c>depthRange</c>. The near plane cannot lie behind the far one (WebGL 1.0, 6.14).</summary>
    public void DepthRange(float near, float far)
    {
        if (!Begin())
            return;
        if (near > far)
        {
            Fail(GL_INVALID_OPERATION, "depthRange", "The near plane is behind the far plane.");
            return;
        }

        _state.DepthRange[0] = Clamp(near);
        _state.DepthRange[1] = Clamp(far);
        _gl.DepthRangef(_state.DepthRange[0], _state.DepthRange[1]);
    }

    /// <summary><c>frontFace</c></summary>
    public void FrontFace(uint mode)
    {
        if (!Begin())
            return;
        if (mode is not (GL_CW or GL_CCW))
        {
            Fail(GL_INVALID_ENUM, "frontFace", "The mode is neither CW nor CCW.");
            return;
        }

        _state.FrontFace = mode;
        _gl.FrontFace(mode);
    }

    /// <summary><c>hint</c></summary>
    public void Hint(uint target, uint mode)
    {
        const string Operation = "hint";
        if (!Begin())
            return;

        bool isDerivatives = target == GL_FRAGMENT_SHADER_DERIVATIVE_HINT && Has(WebGLExtensions.StandardDerivatives);
        if (target != GL_GENERATE_MIPMAP_HINT && !isDerivatives)
        {
            Fail(GL_INVALID_ENUM, Operation, "There is no such hint.");
            return;
        }

        if (mode is not (GL_FASTEST or GL_NICEST or GL_DONT_CARE))
        {
            Fail(GL_INVALID_ENUM, Operation, "The mode is none of FASTEST, NICEST and DONT_CARE.");
            return;
        }

        if (isDerivatives)
            _state.DerivativeHint = mode;
        else
            _state.GenerateMipmapHint = mode;

        // The core profile of desktop OpenGL has only the hint for derivatives left.
        if (isDerivatives || !_gl.IsDesktop)
            _gl.Hint(target, mode);
    }

    /// <summary><c>lineWidth</c>. The width has to be a number above 0 (WebGL 1.0, 6.30).</summary>
    public void LineWidth(float width)
    {
        if (!Begin())
            return;
        if (!(width > 0))
        {
            Fail(GL_INVALID_VALUE, "lineWidth", "The width is not greater than 0.");
            return;
        }

        // OpenGL ES draws with the closest width that there is. Some desktop drivers have only one, and call
        // everything else an error.
        _state.LineWidth = width;
        float[] range = _limits.LineWidths;
        _gl.LineWidth(Math.Max(Math.Min(width, range[1]), range[0]));
    }

    /// <summary><c>pixelStorei</c>. Only the layer needs these values, for it lays out all pixels itself.</summary>
    public void PixelStorei(uint name, int value)
    {
        const string Operation = "pixelStorei";
        if (!Begin())
            return;
        if (IsWebGL2 && value < 0)
        {
            Fail(GL_INVALID_VALUE, Operation, "The value is negative.");
            return;
        }

        switch (name)
        {
            case GL_PACK_ALIGNMENT or GL_UNPACK_ALIGNMENT when value is not (1 or 2 or 4 or 8):
                Fail(GL_INVALID_VALUE, Operation, "The alignment is not 1, 2, 4 or 8.");
                break;
            case GL_PACK_ALIGNMENT:
                _state.Pack = _state.Pack with { Alignment = value };
                break;
            case GL_UNPACK_ALIGNMENT:
                _state.Unpack = _state.Unpack with { Alignment = value };
                break;
            case WebGLState.UnpackFlipYWebGL:
                _state.UnpackFlipY = value != 0;
                break;
            case WebGLState.UnpackPremultiplyAlphaWebGL:
                _state.UnpackPremultiplyAlpha = value != 0;
                break;
            case WebGLState.UnpackColorspaceConversionWebGL when (uint)value is WebGLState.BrowserDefaultWebGL or GL_NONE:
                _state.UnpackColorspaceConversion = (uint)value;
                break;
            case WebGLState.UnpackColorspaceConversionWebGL:
                Fail(GL_INVALID_VALUE, Operation, "The value is neither BROWSER_DEFAULT_WEBGL nor NONE.");
                break;
            case GL_PACK_ROW_LENGTH when IsWebGL2:
                _state.Pack = _state.Pack with { RowLength = value };
                break;
            case GL_PACK_SKIP_PIXELS when IsWebGL2:
                _state.Pack = _state.Pack with { SkipPixels = value };
                break;
            case GL_PACK_SKIP_ROWS when IsWebGL2:
                _state.Pack = _state.Pack with { SkipRows = value };
                break;
            case GL_UNPACK_ROW_LENGTH when IsWebGL2:
                _state.Unpack = _state.Unpack with { RowLength = value };
                break;
            case GL_UNPACK_IMAGE_HEIGHT when IsWebGL2:
                _state.Unpack = _state.Unpack with { ImageHeight = value };
                break;
            case GL_UNPACK_SKIP_PIXELS when IsWebGL2:
                _state.Unpack = _state.Unpack with { SkipPixels = value };
                break;
            case GL_UNPACK_SKIP_ROWS when IsWebGL2:
                _state.Unpack = _state.Unpack with { SkipRows = value };
                break;
            case GL_UNPACK_SKIP_IMAGES when IsWebGL2:
                _state.Unpack = _state.Unpack with { SkipImages = value };
                break;
            default:
                Fail(GL_INVALID_ENUM, Operation, "There is no such parameter.");
                break;
        }
    }

    /// <summary><c>polygonOffset</c></summary>
    public void PolygonOffset(float factor, float units)
    {
        if (!Begin())
            return;

        _state.PolygonOffsetFactor = OrZero(factor);
        _state.PolygonOffsetUnits = OrZero(units);
        _gl.PolygonOffset(_state.PolygonOffsetFactor, _state.PolygonOffsetUnits);
    }

    /// <summary><c>sampleCoverage</c></summary>
    public void SampleCoverage(float value, bool invert)
    {
        if (!Begin())
            return;

        _state.SampleCoverageValue = Clamp(value);
        _state.SampleCoverageInvert = invert;
        _gl.SampleCoverage(_state.SampleCoverageValue, invert);
    }

    /// <summary><c>scissor</c></summary>
    public void Scissor(int x, int y, int width, int height)
    {
        if (!Begin() || !IsBox(width, height, "scissor"))
            return;

        ReadOnlySpan<int> box = [x, y, width, height];
        box.CopyTo(_state.Scissor);
        _gl.Scissor(x, y, width, height);
    }

    /// <summary><c>viewport</c></summary>
    public void Viewport(int x, int y, int width, int height)
    {
        if (!Begin() || !IsBox(width, height, "viewport"))
            return;

        // Drivers shorten what is too large, and a page can see that.
        ReadOnlySpan<int> box = [x, y, Math.Min(width, _limits.Viewport[0]), Math.Min(height, _limits.Viewport[1])];
        box.CopyTo(_state.Viewport);
        _gl.Viewport(x, y, box[2], box[3]);
    }

    /// <summary><c>stencilFunc</c></summary>
    public void StencilFunc(uint func, int reference, uint mask) => SetStencilFunc(GL_FRONT_AND_BACK, func, reference, mask, "stencilFunc");

    /// <summary><c>stencilFuncSeparate</c></summary>
    public void StencilFuncSeparate(uint face, uint func, int reference, uint mask) =>
        SetStencilFunc(face, func, reference, mask, "stencilFuncSeparate");

    /// <summary><c>stencilMask</c></summary>
    public void StencilMask(uint mask) => SetStencilMask(GL_FRONT_AND_BACK, mask, "stencilMask");

    /// <summary><c>stencilMaskSeparate</c></summary>
    public void StencilMaskSeparate(uint face, uint mask) => SetStencilMask(face, mask, "stencilMaskSeparate");

    /// <summary><c>stencilOp</c></summary>
    public void StencilOp(uint fail, uint depthFail, uint depthPass) => SetStencilOp(GL_FRONT_AND_BACK, fail, depthFail, depthPass, "stencilOp");

    /// <summary><c>stencilOpSeparate</c></summary>
    public void StencilOpSeparate(uint face, uint fail, uint depthFail, uint depthPass) =>
        SetStencilOp(face, fail, depthFail, depthPass, "stencilOpSeparate");

    /// <summary><c>flush</c></summary>
    public void Flush()
    {
        if (Begin())
            _gl.Flush();
    }

    /// <summary><c>finish</c></summary>
    public void Finish()
    {
        if (Begin())
            _gl.Finish();
    }

    /// <summary>
    /// <c>getParameter</c>. The answers come from what the layer knows itself. The driver is never asked: it
    /// may be set to something else for the layer's own work, and some of the names are wrong for it.
    /// </summary>
    public WebGLValue GetParameter(uint name)
    {
        if (!Begin())
            return WebGLValue.Null;
        if (CapabilityOf(name) is var capability and not Capability.None)
            return WebGLValue.From(_state.Has(capability));

        WebGLLimits limits = _limits;
        TextureUnit unit = _state.TextureUnits[_state.ActiveTexture];
        switch (name)
        {
            // Set by the page
            case GL_ACTIVE_TEXTURE:
                return WebGLValue.From(GL_TEXTURE0 + _state.ActiveTexture);
            case GL_ARRAY_BUFFER_BINDING:
                return WebGLValue.From(_state.ArrayBuffer);
            case GL_BLEND_COLOR:
                return WebGLValue.List(_state.BlendColor);
            case GL_BLEND_DST_ALPHA:
                return WebGLValue.From(_state.Writing[0].TargetAlpha);
            case GL_BLEND_DST_RGB:
                return WebGLValue.From(_state.Writing[0].TargetRgb);
            case GL_BLEND_EQUATION_ALPHA:
                return WebGLValue.From(_state.Writing[0].EquationAlpha);
            case GL_BLEND_EQUATION_RGB:
                return WebGLValue.From(_state.Writing[0].EquationRgb);
            case GL_BLEND_SRC_ALPHA:
                return WebGLValue.From(_state.Writing[0].SourceAlpha);
            case GL_BLEND_SRC_RGB:
                return WebGLValue.From(_state.Writing[0].SourceRgb);
            case GL_COLOR_CLEAR_VALUE:
                return WebGLValue.List(_state.ClearColor);
            case GL_COLOR_WRITEMASK:
                return WebGLValue.List(_state.Writing[0].Mask);
            case GL_CULL_FACE_MODE:
                return WebGLValue.From(_state.CullFaceMode);
            case GL_CURRENT_PROGRAM:
                return WebGLValue.From(_state.Program);
            case GL_DEPTH_CLEAR_VALUE:
                return WebGLValue.From(_state.ClearDepth);
            case GL_DEPTH_FUNC:
                return WebGLValue.From(_state.DepthFunc);
            case GL_DEPTH_RANGE:
                return WebGLValue.List(_state.DepthRange);
            case GL_DEPTH_WRITEMASK:
                return WebGLValue.From(_state.DepthMask);
            case GL_ELEMENT_ARRAY_BUFFER_BINDING:
                return WebGLValue.From(_state.VertexArray.Indices);
            case GL_FRAMEBUFFER_BINDING:
                return WebGLValue.From(_state.Framebuffer);
            case GL_FRONT_FACE:
                return WebGLValue.From(_state.FrontFace);
            case GL_GENERATE_MIPMAP_HINT:
                return WebGLValue.From(_state.GenerateMipmapHint);
            case GL_LINE_WIDTH:
                return WebGLValue.From(_state.LineWidth);
            case GL_PACK_ALIGNMENT:
                return WebGLValue.From(_state.Pack.Alignment);
            case GL_POLYGON_OFFSET_FACTOR:
                return WebGLValue.From(_state.PolygonOffsetFactor);
            case GL_POLYGON_OFFSET_UNITS:
                return WebGLValue.From(_state.PolygonOffsetUnits);
            case GL_RENDERBUFFER_BINDING:
                return WebGLValue.From(_state.Renderbuffer);
            case GL_SAMPLE_COVERAGE_INVERT:
                return WebGLValue.From(_state.SampleCoverageInvert);
            case GL_SAMPLE_COVERAGE_VALUE:
                return WebGLValue.From(_state.SampleCoverageValue);
            case GL_SCISSOR_BOX:
                return WebGLValue.List(_state.Scissor);
            case GL_STENCIL_BACK_FAIL:
                return WebGLValue.From(_state.Back.Fail);
            case GL_STENCIL_BACK_FUNC:
                return WebGLValue.From(_state.Back.Func);
            case GL_STENCIL_BACK_PASS_DEPTH_FAIL:
                return WebGLValue.From(_state.Back.DepthFail);
            case GL_STENCIL_BACK_PASS_DEPTH_PASS:
                return WebGLValue.From(_state.Back.DepthPass);
            case GL_STENCIL_BACK_REF:
                return WebGLValue.From(_state.Back.Reference);
            case GL_STENCIL_BACK_VALUE_MASK:
                return WebGLValue.From(_state.Back.ValueMask);
            case GL_STENCIL_BACK_WRITEMASK:
                return WebGLValue.From(_state.Back.WriteMask);
            case GL_STENCIL_CLEAR_VALUE:
                return WebGLValue.From(_state.ClearStencil);
            case GL_STENCIL_FAIL:
                return WebGLValue.From(_state.Front.Fail);
            case GL_STENCIL_FUNC:
                return WebGLValue.From(_state.Front.Func);
            case GL_STENCIL_PASS_DEPTH_FAIL:
                return WebGLValue.From(_state.Front.DepthFail);
            case GL_STENCIL_PASS_DEPTH_PASS:
                return WebGLValue.From(_state.Front.DepthPass);
            case GL_STENCIL_REF:
                return WebGLValue.From(_state.Front.Reference);
            case GL_STENCIL_VALUE_MASK:
                return WebGLValue.From(_state.Front.ValueMask);
            case GL_STENCIL_WRITEMASK:
                return WebGLValue.From(_state.Front.WriteMask);
            case GL_TEXTURE_BINDING_2D:
                return WebGLValue.From(unit.Texture2D);
            case GL_TEXTURE_BINDING_CUBE_MAP:
                return WebGLValue.From(unit.CubeMap);
            case GL_UNPACK_ALIGNMENT:
                return WebGLValue.From(_state.Unpack.Alignment);
            case WebGLState.UnpackColorspaceConversionWebGL:
                return WebGLValue.From(_state.UnpackColorspaceConversion);
            case WebGLState.UnpackFlipYWebGL:
                return WebGLValue.From(_state.UnpackFlipY);
            case WebGLState.UnpackPremultiplyAlphaWebGL:
                return WebGLValue.From(_state.UnpackPremultiplyAlpha);
            case GL_VIEWPORT:
                return WebGLValue.List(_state.Viewport);

            // Limits of the driver
            case GL_ALIASED_LINE_WIDTH_RANGE:
                return WebGLValue.List(limits.LineWidths);
            case GL_ALIASED_POINT_SIZE_RANGE:
                return WebGLValue.List(limits.PointSizes);
            case GL_MAX_COMBINED_TEXTURE_IMAGE_UNITS:
                return WebGLValue.From(limits.Shaders.CombinedTextureImageUnits);
            case GL_MAX_CUBE_MAP_TEXTURE_SIZE:
                return WebGLValue.From(limits.CubeMapSide);
            case GL_MAX_FRAGMENT_UNIFORM_VECTORS:
                return WebGLValue.From(limits.Shaders.FragmentUniformVectors);
            case GL_MAX_RENDERBUFFER_SIZE:
                return WebGLValue.From(limits.RenderbufferSide);
            case GL_MAX_TEXTURE_IMAGE_UNITS:
                return WebGLValue.From(limits.Shaders.TextureImageUnits);
            case GL_MAX_TEXTURE_SIZE:
                return WebGLValue.From(limits.TextureSide);
            case GL_MAX_VARYING_VECTORS:
                return WebGLValue.From(limits.Shaders.VaryingVectors);
            case GL_MAX_VERTEX_ATTRIBS:
                return WebGLValue.From(limits.VertexAttributes);
            case GL_MAX_VERTEX_TEXTURE_IMAGE_UNITS:
                return WebGLValue.From(limits.Shaders.VertexTextureImageUnits);
            case GL_MAX_VERTEX_UNIFORM_VECTORS:
                return WebGLValue.From(limits.Shaders.VertexUniformVectors);
            case GL_MAX_VIEWPORT_DIMS:
                return WebGLValue.List(limits.Viewport);
            case GL_SUBPIXEL_BITS:
                return WebGLValue.From(limits.SubpixelBits);

            // Worked out from the framebuffer that is bound
            case GL_RED_BITS or GL_GREEN_BITS or GL_BLUE_BITS or GL_ALPHA_BITS or GL_DEPTH_BITS or GL_STENCIL_BITS or GL_SAMPLES or GL_SAMPLE_BUFFERS:
                return GetFramebufferSize(name);
            case GL_IMPLEMENTATION_COLOR_READ_FORMAT or GL_IMPLEMENTATION_COLOR_READ_TYPE:
                return GetReadFormat(name);

            // What the layer is. The name of the graphics card would help to recognise the user.
            case GL_COMPRESSED_TEXTURE_FORMATS:
                return WebGLValue.List(ImageFormat.CompressedNames(_extensions));
            case GL_VENDOR:
                return WebGLValue.From("Broiler");
            case GL_RENDERER:
                return WebGLValue.From("Broiler WebGL");
            case WebGLExtension.UnmaskedVendor when Has(WebGLExtensions.DebugRendererInfo):
                return WebGLValue.From(_device.Maker);
            case WebGLExtension.UnmaskedRenderer when Has(WebGLExtensions.DebugRendererInfo):
                return WebGLValue.From(_device.Model);
            case GL_VERSION:
                return WebGLValue.From(IsWebGL2 ? "WebGL 2.0 (Broiler)" : "WebGL 1.0 (Broiler)");
            case GL_SHADING_LANGUAGE_VERSION:
                return WebGLValue.From(IsWebGL2 ? "WebGL GLSL ES 3.00 (Broiler)" : "WebGL GLSL ES 1.0 (Broiler)");
            default:
                return GetAddedParameter(name);
        }
    }

    private Capability CapabilityOf(uint name) =>
        WebGLState.CapabilityOf(name) is var known && (known != Capability.RasterizerDiscard || IsWebGL2) ? known : Capability.None;

    private void Switch(uint capability, bool on, string operation)
    {
        if (!Begin())
            return;

        Capability known = CapabilityOf(capability);
        if (known == Capability.None)
        {
            Fail(GL_INVALID_ENUM, operation, "There is no such capability.");
            return;
        }

        _state.Enabled = on ? _state.Enabled | known : _state.Enabled & ~known;
        for (int i = 0; known == Capability.Blend && i < _state.Writing.Length; i++)
            _state.Writing[i].Blends = on;
        if (on)
            _gl.Enable(capability);
        else
            _gl.Disable(capability);
    }

    private void SetBlendEquation(uint modeRgb, uint modeAlpha)
    {
        foreach (ColorWriting writing in _state.Writing)
            (writing.EquationRgb, writing.EquationAlpha) = (modeRgb, modeAlpha);
        _gl.BlendEquationSeparate(modeRgb, modeAlpha);
    }

    private protected bool IsBlendEquation(uint mode, string operation)
    {
        if (mode is GL_FUNC_ADD or GL_FUNC_SUBTRACT or GL_FUNC_REVERSE_SUBTRACT || (mode is GL_MIN or GL_MAX && Has(WebGLExtensions.BlendMinMax)))
            return true;

        Fail(GL_INVALID_ENUM, operation, "There is no such equation.");
        return false;
    }

    private protected bool AreBlendFactors(uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha, string operation)
    {
        // Some interfaces below OpenGL have only one constant for both (WebGL 1.0, 6.15).
        if ((IsConstantColor(sourceRgb) && IsConstantAlpha(targetRgb)) || (IsConstantAlpha(sourceRgb) && IsConstantColor(targetRgb)))
            Fail(GL_INVALID_OPERATION, operation, "The constant colour and the constant alpha cannot be used together.");
        else if (!IsBlendFactor(sourceRgb, true, IsWebGL2) || !IsBlendFactor(targetRgb, false, IsWebGL2) ||
            !IsBlendFactor(sourceAlpha, true, IsWebGL2) || !IsBlendFactor(targetAlpha, false, IsWebGL2))
        {
            Fail(GL_INVALID_ENUM, operation, "There is no such factor.");
        }
        else
            return true;
        return false;
    }

    private void SetBlendFunc(uint sourceRgb, uint targetRgb, uint sourceAlpha, uint targetAlpha, string operation)
    {
        if (!Begin() || !AreBlendFactors(sourceRgb, targetRgb, sourceAlpha, targetAlpha, operation))
            return;

        foreach (ColorWriting writing in _state.Writing)
            (writing.SourceRgb, writing.TargetRgb, writing.SourceAlpha, writing.TargetAlpha) = (sourceRgb, targetRgb, sourceAlpha, targetAlpha);
        _gl.BlendFuncSeparate(sourceRgb, targetRgb, sourceAlpha, targetAlpha);
    }

    private protected static bool IsConstantColor(uint factor) => factor is GL_CONSTANT_COLOR or GL_ONE_MINUS_CONSTANT_COLOR;

    private protected static bool IsConstantAlpha(uint factor) => factor is GL_CONSTANT_ALPHA or GL_ONE_MINUS_CONSTANT_ALPHA;

    private static bool IsBlendFactor(uint factor, bool isSource, bool isWebGL2) => factor switch
    {
        GL_ZERO or GL_ONE or GL_SRC_COLOR or GL_ONE_MINUS_SRC_COLOR or GL_DST_COLOR or GL_ONE_MINUS_DST_COLOR or GL_SRC_ALPHA or
            GL_ONE_MINUS_SRC_ALPHA or GL_DST_ALPHA or GL_ONE_MINUS_DST_ALPHA => true,
        GL_SRC_ALPHA_SATURATE => isSource || isWebGL2,
        _ => IsConstantColor(factor) || IsConstantAlpha(factor),
    };

    private void SetStencilFunc(uint face, uint func, int reference, uint mask, string operation)
    {
        if (!Begin() || !IsFace(face, operation) || !IsComparison(func, operation))
            return;

        // The buffer has 8 bits. What a page asks for later is what the driver uses.
        reference = Math.Clamp(reference, 0, byte.MaxValue);
        foreach (StencilFace side in _state.SidesOf(face))
        {
            side.Func = func;
            side.Reference = reference;
            side.ValueMask = mask;
        }

        _gl.StencilFuncSeparate(face, func, reference, mask);
    }

    private void SetStencilMask(uint face, uint mask, string operation)
    {
        if (!Begin() || !IsFace(face, operation))
            return;

        foreach (StencilFace side in _state.SidesOf(face))
            side.WriteMask = mask;
        _gl.StencilMaskSeparate(face, mask);
    }

    private void SetStencilOp(uint face, uint fail, uint depthFail, uint depthPass, string operation)
    {
        if (!Begin() || !IsFace(face, operation))
            return;
        if (!IsAction(fail) || !IsAction(depthFail) || !IsAction(depthPass))
        {
            Fail(GL_INVALID_ENUM, operation, "There is no such action.");
            return;
        }

        foreach (StencilFace side in _state.SidesOf(face))
        {
            side.Fail = fail;
            side.DepthFail = depthFail;
            side.DepthPass = depthPass;
        }

        _gl.StencilOpSeparate(face, fail, depthFail, depthPass);

        static bool IsAction(uint action) =>
            action is GL_KEEP or GL_ZERO or GL_REPLACE or GL_INCR or GL_DECR or GL_INVERT or GL_INCR_WRAP or GL_DECR_WRAP;
    }

    private bool IsFace(uint face, string operation)
    {
        if (face is GL_FRONT or GL_BACK or GL_FRONT_AND_BACK)
            return true;

        Fail(GL_INVALID_ENUM, operation, "The face is none of FRONT, BACK and FRONT_AND_BACK.");
        return false;
    }

    private bool IsComparison(uint func, string operation)
    {
        if (func is >= GL_NEVER and <= GL_ALWAYS)
            return true;

        Fail(GL_INVALID_ENUM, operation, "There is no such comparison.");
        return false;
    }

    private protected bool IsBox(int width, int height, string operation)
    {
        if (width >= 0 && height >= 0)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The width or the height is negative.");
        return false;
    }

    private static float OrZero(float value) => float.IsNaN(value) ? 0 : value;

    /// <summary>A number from 0 to 1. What is no number counts as 0.</summary>
    private static float Clamp(float value) => Math.Clamp(OrZero(value), 0, 1);
}
