using System;
using System.Collections.Generic;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Clearing and drawing.
public partial class WebGLContext
{
    /// <summary>One black texel for each kind of sampler, for shaders that read from a texture that is not complete.</summary>
    private readonly Dictionary<SamplerType, uint> _blackTextures = [];

    /// <summary><c>clear</c></summary>
    public void Clear(uint mask)
    {
        const string Operation = "clear";
        if (!Begin())
            return;
        if ((mask & ~(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT | GL_STENCIL_BUFFER_BIT)) != 0)
        {
            Fail(GL_INVALID_VALUE, Operation, "The mask has a bit that is none of COLOR_BUFFER_BIT, DEPTH_BUFFER_BIT and STENCIL_BUFFER_BIT.");
            return;
        }

        if (!HasCompleteFramebuffer(Operation) || ((mask & GL_COLOR_BUFFER_BIT) != 0 && !HasFractions(Operation)))
            return;

        _gl.Clear(mask);
        PictureChanged();
    }

    /// <summary>Whether all colours that are drawn into are numbers with a fraction. The others have no colour to clear to (WebGL 2.0, 6.10).</summary>
    private bool HasFractions(string operation)
    {
        for (int i = 0; _state.Framebuffer is { } framebuffer && i < framebuffer.DrawBuffers.Length; i++)
        {
            if (framebuffer.Target(i).Format is null or { Kind: NumberKind.Float })
                continue;

            Fail(GL_INVALID_OPERATION, operation, "The framebuffer has whole numbers for colours. They need clearBufferiv or clearBufferuiv.");
            return false;
        }

        return true;
    }

    /// <summary><c>drawArrays</c></summary>
    public void DrawArrays(uint mode, int first, int count) => DrawArrays(mode, first, count, instances: null, "drawArrays");

    /// <summary><c>drawElements</c>: vertices in the order that the element buffer gives.</summary>
    public void DrawElements(uint mode, int count, uint type, long offset) => DrawElements(mode, count, type, offset, instances: null, "drawElements");

    /// <summary><c>drawArraysInstancedANGLE</c> of <c>ANGLE_instanced_arrays</c>, and <c>drawArraysInstanced</c> of WebGL 2</summary>
    public void DrawArraysInstanced(uint mode, int first, int count, int instances)
    {
        string operation = IsWebGL2 ? "drawArraysInstanced" : "drawArraysInstancedANGLE";
        if (Begin() && HasAskedFor(WebGLExtensions.InstancedArrays, operation))
            DrawArrays(mode, first, count, instances, operation);
    }

    /// <summary><c>drawElementsInstancedANGLE</c> of <c>ANGLE_instanced_arrays</c>, and <c>drawElementsInstanced</c> of WebGL 2</summary>
    public void DrawElementsInstanced(uint mode, int count, uint type, long offset, int instances)
    {
        string operation = IsWebGL2 ? "drawElementsInstanced" : "drawElementsInstancedANGLE";
        if (Begin() && HasAskedFor(WebGLExtensions.InstancedArrays, operation))
            DrawElements(mode, count, type, offset, instances, operation);
    }

    /// <param name="instances">How often everything is drawn, or null for an operation that does not say.</param>
    private void DrawArrays(uint mode, int first, int count, int? instances, string operation)
    {
        bool isReady = false;
        if (!Begin() || !HasProgram(operation, out LinkedProgram? program) || CheckArrays(program, mode, first, count, instances, operation, ref isReady) != DrawCheck.Good)
            return;

        for (DrawStep? step = FirstStep(program, mode); step is { } now; step = NextStep(now))
        {
            Prepare(program, mode, now, isBefore: true);
            PutArrays(mode, first, count, instances);
            Prepare(program, mode, now, isBefore: false);
        }

        PictureChanged();
    }

    private void PutArrays(uint mode, int first, int count, int? instances)
    {
        if (instances is { } number)
            _gl.DrawArraysInstanced(mode, first, count, number);
        else
            _gl.DrawArrays(mode, first, count);
    }

    /// <summary>What has to be right for vertices in the order of their buffers.</summary>
    /// <param name="isReady">
    /// Whether everything is checked already that does not depend on the numbers of this draw. Of many draws in one call,
    /// only the first one has to do that.
    /// </param>
    private DrawCheck CheckArrays(LinkedProgram program, uint mode, int first, int count, int? instances, string operation, ref bool isReady)
    {
        if (count < 0 || instances < 0 || (first < 0 && instances != 0))
        {
            Fail(GL_INVALID_VALUE, operation, "The first vertex or a number is negative.");
            return DrawCheck.Wrong;
        }

        // Chromium does not look at the rest if nothing is to be drawn.
        if (instances == 0)
            return DrawCheck.Empty;
        if (!isReady && !CanDraw(program, mode, instances, operation))
            return DrawCheck.Wrong;
        isReady = true;
        if (count == 0)
            return DrawCheck.Empty;
        return HasVertices(program, (long)first + count - 1, instances ?? 1, operation) && HasRoom(count, instances ?? 1, operation) ? DrawCheck.Good : DrawCheck.Wrong;
    }

    /// <param name="hasRange">Whether the greatest index that the page has announced is not less than the smallest one.</param>
    private protected void DrawElements(uint mode, int count, uint type, long offset, int? instances, string operation, bool hasRange = true)
    {
        bool isReady = false;
        LinkedProgram? program = null;
        if (!Begin() || CheckElements(ref program, mode, count, type, offset, instances, operation, hasRange, ref isReady) != DrawCheck.Good)
            return;

        // A driver that keeps to its buffers makes something up for a vertex that is not there.
        Prepare(program!, mode, DrawStep.Everything, isBefore: true);
        PutElements(mode, count, type, offset, instances);
        Prepare(program!, mode, DrawStep.Everything, isBefore: false);
        PictureChanged();
    }

    private void PutElements(uint mode, int count, uint type, long offset, int? instances)
    {
        if (instances is { } number)
            _gl.DrawElementsInstanced(mode, count, type, (nint)offset, number);
        else
            _gl.DrawElements(mode, count, type, (nint)offset);
    }

    /// <summary>The same as <see cref="CheckArrays"/> for vertices in the order of an element buffer.</summary>
    private DrawCheck CheckElements(ref LinkedProgram? program, uint mode, int count, uint type, long offset, int? instances, string operation, bool hasRange, ref bool isReady)
    {
        if (type == GL_UNSIGNED_INT && !Has(WebGLExtensions.ElementIndexUint))
        {
            Fail(GL_INVALID_ENUM, operation, "UNSIGNED_INT needs the extension OES_element_index_uint.");
            return DrawCheck.Wrong;
        }

        if (offset is < 0 or > int.MaxValue)
        {
            Fail(offset < 0 ? GL_INVALID_VALUE : GL_INVALID_OPERATION, operation, "The offset is negative, or no buffer is that long.");
            return DrawCheck.Wrong;
        }

        if (program is null && !HasProgram(operation, out program))
            return DrawCheck.Wrong;
        if (count < 0 || instances < 0 || !hasRange)
        {
            Fail(GL_INVALID_VALUE, operation, hasRange ? "A number is negative." : "The range ends before it starts.");
            return DrawCheck.Wrong;
        }

        int size = type switch
        {
            GL_UNSIGNED_BYTE => 1,
            GL_UNSIGNED_SHORT => 2,
            GL_UNSIGNED_INT => 4,
            _ => 0,
        };
        WebGLBuffer? indices = _state.VertexArray.Indices;
        if (size == 0)
            Fail(GL_INVALID_ENUM, operation, "The type is neither UNSIGNED_BYTE nor UNSIGNED_SHORT.");
        else if (offset % size != 0 && (instances is null || (count > 0 && instances > 0)))
            Fail(GL_INVALID_OPERATION, operation, "The offset is no multiple of the size of the type.");
        else if (indices is null)
            Fail(GL_INVALID_OPERATION, operation, "No buffer is bound to ELEMENT_ARRAY_BUFFER.");
        else if (_state.Capture is { IsActive: true, IsPaused: false })
            Fail(GL_INVALID_OPERATION, operation, "Transform feedback takes vertices only in the order of the buffer, as drawArrays gives them.");
        else if (!isReady && !CanDraw(program!, mode, instances, operation))
            return DrawCheck.Wrong;
        else
        {
            isReady = true;
            if (count == 0 || instances == 0)
                return DrawCheck.Empty;
            if (offset > indices.ByteLength - ((long)count * size))
                Fail(GL_INVALID_OPERATION, operation, "The element buffer does not have that many indices (6.7).");
            else if (indices.Indices is null
                ? HasVertices(program!, last: null, instances ?? 1, operation)
                : HasIndices(program!, indices.Indices.GreatestIn(type, offset, count), instances ?? 1, operation))
                return DrawCheck.Good;
        }

        return DrawCheck.Wrong;
    }

    /// <summary>What came of looking at a draw.</summary>
    private enum DrawCheck
    {
        /// <summary>It is an error, and that is recorded already.</summary>
        Wrong,

        /// <summary>Nothing is wrong, but there is nothing to draw either.</summary>
        Empty,

        Good,
    }

    /// <summary>What a step of a draw is for. Nearly all draws have only one.</summary>
    private enum DrawStep
    {
        Everything,

        /// <summary>Only what transform feedback takes, and no pixels.</summary>
        Capture,

        /// <summary>Only the pixels, and nothing for transform feedback.</summary>
        Pixels,
    }

    /// <summary>
    /// What transform feedback takes has to be as the page calculates it, and a point at the edge needs another position
    /// (see <see cref="WidenView"/>). So this takes two steps. Draws with indices never do, because nobody can capture them.
    /// </summary>
    private DrawStep FirstStep(LinkedProgram program, uint mode) =>
        NeedsWideView(program, mode) && _state.Capture is { IsActive: true, IsPaused: false } ? DrawStep.Capture : DrawStep.Everything;

    private static DrawStep? NextStep(DrawStep step) => step == DrawStep.Capture ? DrawStep.Pixels : null;

    private bool NeedsWideView(LinkedProgram program, uint mode) => mode == GL_POINTS && program.ShrinksPoints && !_state.Has(Capability.RasterizerDiscard);

    /// <summary>Whether there is a program, and a buffer for each attribute that is enabled.</summary>
    private bool HasProgram(string operation, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LinkedProgram? program)
    {
        program = _state.Program?.Linked;
        if (program is null)
            Fail(GL_INVALID_OPERATION, operation, "No linked program is in use.");
        else
            return HasNoConflict(operation) && HasBuffers(operation);
        return false;
    }

    private bool HasBuffers(string operation)
    {
        if ((_state.VertexArray.Enabled & ~_state.VertexArray.Supplied) == 0)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A vertex attribute is enabled but has no buffer.");
        return false;
    }

    /// <summary>What has to be right for everything that draws, no matter how much.</summary>
    private bool CanDraw(LinkedProgram program, uint mode, int? instances, string operation)
    {
        if (_state.Has(Capability.StencilTest) && HasStencil && !IsStencilAlike())
            Fail(GL_INVALID_OPERATION, operation, "The front and the back need the same reference value and masks for the stencil test (6.12).");
        else if (!HasCompleteFramebuffer(operation))
            return false;
        else if (program.HasSamplerConflict())
            Fail(GL_INVALID_OPERATION, operation, "Samplers of different types read from the same texture unit.");
        else if (!HasRightTypes(program, operation))
            return false;
        else if (DrawsIntoOwnTexture(program))
            Fail(GL_INVALID_OPERATION, operation, "The program reads from a texture that it draws into (6.27).");
        else if (!HasColors(program))
            Fail(GL_INVALID_OPERATION, operation, "The fragment shader does not have a colour for each of the draw buffers.");
        else if (!CanMixColors())
            Fail(GL_INVALID_OPERATION, operation, "Colours with 32 bits can only be mixed with EXT_float_blend.");
        else if (!CanCapture(mode, operation))
            return false;
        else if (mode > GL_TRIANGLE_FAN)
            Fail(GL_INVALID_ENUM, operation, "There is no such mode.");
        else if (instances is not null && !IsWebGL2 && !HasVertexForEach(program))
            Fail(GL_INVALID_OPERATION, operation, "The program has no vertex attribute that changes with the vertex and not with the instance.");
        else
            return true;
        return false;
    }

    /// <summary>
    /// What only WebGL 2 has to look after: whether both ends of each way have the same type of numbers, and whether each block
    /// of uniforms has a buffer.
    /// </summary>
    private protected virtual bool HasRightTypes(LinkedProgram program, string operation) => true;

    /// <summary>Whether transform feedback, if it runs, takes what is drawn in this mode.</summary>
    private protected virtual bool CanCapture(uint mode, string operation) => true;

    /// <summary>Whether transform feedback, if it runs, has room for so many more vertices. If so, it is taken.</summary>
    private protected virtual bool HasRoom(int count, int instances, string operation) => true;

    /// <summary>
    /// Whether an operation can read from a buffer or write into it. It cannot while transform feedback has the buffer, too.
    /// </summary>
    /// <param name="touches">Whether anything is read or written at all.</param>
    private protected virtual bool CanUse(WebGLBuffer buffer, string operation, bool touches = true) => true;

    private bool HasStencil => (_state.Framebuffer is { } framebuffer ? framebuffer.Bits : _drawingBuffer.Bits).Stencil > 0;

    /// <summary>Some interfaces below OpenGL have only one of each. The buffer has 8 bits, and the rest does not count.</summary>
    private bool IsStencilAlike()
    {
        const uint Bits = 0xFF;
        StencilFace front = _state.Front;
        StencilFace back = _state.Back;
        return front.Reference == back.Reference && ((front.ValueMask ^ back.ValueMask) & Bits) == 0 &&
            ((front.WriteMask ^ back.WriteMask) & Bits) == 0;
    }

    private bool DrawsIntoOwnTexture(LinkedProgram program)
    {
        if (_state.Framebuffer is not { } framebuffer)
            return false;

        foreach (LinkedUniform sampler in program.Samplers)
        {
            foreach (int unit in sampler.Integers)
            {
                if (TextureAt(sampler, unit) is not { } texture || !framebuffer.Uses(texture))
                    continue;

                // In WebGL 2, a page can read from one level while it draws into another.
                Sampling sampling = SamplingAt(unit, texture);
                if (texture.IsComplete(sampling, _extensions, IsWebGL2) &&
                    (!IsWebGL2 || framebuffer.Uses(texture, texture.FirstLevel, sampling.UsesLevels ? texture.LastLevel : texture.FirstLevel)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the shader sets the colour of each buffer that it draws into. According to 6.38, a shader without any colour
    /// leaves the pixels alone. But the tests of Khronos want an error, as for a missing second colour, and browsers do that.
    /// </summary>
    private bool HasColors(LinkedProgram program)
    {
        // WebGL 2 has its own rules for this. They are in HasRightTypes.
        if (IsWebGL2 || !_state.Writing[0].LetsAnythingThrough)
            return true;
        if (_state.Framebuffer is not { } framebuffer)
            return program.ColorOutputs > 0 || _state.DrawBuffer == GL_NONE;

        for (int i = program.ColorOutputs; i < framebuffer.DrawBuffers.Length; i++)
        {
            if (framebuffer.DrawBuffers[i] != GL_NONE && !framebuffer.Colors[i].IsEmpty)
                return false;
        }

        return true;
    }

    /// <summary>Whether the graphics card can mix the colours that are there with new ones, if the page wants that.</summary>
    private bool CanMixColors()
    {
        if (_state.Framebuffer is not { } framebuffer || Has(WebGLExtensions.FloatBlend) || !Has(WebGLExtensions.ColorBufferFloat))
            return true;

        for (int i = 0; i < framebuffer.DrawBuffers.Length; i++)
        {
            if (_state.Writing[i].Blends && framebuffer.Target(i).Format is { ComponentType: GL_FLOAT, Bits.Red: 32 })
                return false;
        }

        return true;
    }

    private bool HasVertexForEach(LinkedProgram program)
    {
        for (uint left = program.AttributeMask; left != 0; left &= left - 1)
        {
            if (_state.VertexArray.Attributes[BitOperations.TrailingZeroCount(left)].Divisor == 0)
                return true;
        }

        return false;
    }

    /// <summary>The same as <see cref="HasVertices"/> for the greatest index, which may not be too great for the driver either.</summary>
    private bool HasIndices(LinkedProgram program, long greatest, int instances, string operation)
    {
        if (greatest < 0)
            return true;
        if (greatest <= _limits.GreatestIndex)
            return HasVertices(program, greatest, instances, operation);

        Fail(GL_INVALID_OPERATION, operation, "An index is greater than MAX_ELEMENT_INDEX (WebGL 2.0, 6.6).");
        return false;
    }

    /// <summary>
    /// Whether every buffer that the program reads has values up to this vertex, and for all instances. WebGL would also
    /// allow the driver to make something up (6.6). Not every driver keeps to its buffers, though.
    /// </summary>
    /// <param name="last">
    /// Null if nobody has looked at the indices, because the driver keeps to its buffers. What changes with the instance
    /// has to be there all the same: nobody needs the indices for that, and the tests of Khronos want the error.
    /// </param>
    private bool HasVertices(LinkedProgram program, long? last, int instances, string operation)
    {
        // Drivers count in 32 bits.
        bool hasAll = last is null or <= int.MaxValue;
        uint read = program.AttributeMask & _state.VertexArray.Enabled;
        for (uint left = last is null ? read & _state.VertexArray.Divided : read; hasAll && left != 0; left &= left - 1)
        {
            ref readonly VertexAttribute attribute = ref _state.VertexArray.Attributes[BitOperations.TrailingZeroCount(left)];
            hasAll = attribute.EndOf(attribute.Divisor == 0 ? last.GetValueOrDefault() : (instances - 1) / attribute.Divisor) <= attribute.Buffer!.ByteLength;
        }

        if (!hasAll)
            Fail(GL_INVALID_OPERATION, operation, "A buffer does not have that many vertices.");
        return hasAll;
    }

    /// <summary>Changes for the time of a draw what the driver would do differently, and changes it back.</summary>
    private void Prepare(LinkedProgram program, uint mode, DrawStep step, bool isBefore)
    {
        switch (step, isBefore)
        {
            case (DrawStep.Capture, true):
                _gl.Enable(GL_RASTERIZER_DISCARD);
                break;
            case (DrawStep.Capture, false):
                _gl.Disable(GL_RASTERIZER_DISCARD);
                break;
            case (DrawStep.Pixels, true):
                _gl.PauseTransformFeedback();
                break;
            case (DrawStep.Pixels, false):
                _gl.ResumeTransformFeedback();
                break;
        }

        if (step != DrawStep.Capture && NeedsWideView(program, mode))
            WidenView(program, isBefore);

        // A texture that is not complete is black, and so is none. Drivers have other ideas of that.
        bool isChanged = false;
        foreach (LinkedUniform sampler in program.Samplers)
        {
            uint target = sampler.Sampler.Target;
            foreach (int unit in sampler.Integers)
            {
                WebGLTexture? texture = TextureAt(sampler, unit);
                if (texture is not null && texture.IsComplete(SamplingAt(unit, texture), _extensions, IsWebGL2))
                    continue;

                isChanged = true;
                _gl.ActiveTexture(GL_TEXTURE0 + (uint)unit);
                _gl.BindTexture(target, isBefore ? GetBlack(sampler.Sampler) : texture?.Name ?? 0);
                if (_state.TextureUnits[unit].Sampler is { } settings)
                    _gl.BindSampler((uint)unit, isBefore ? 0 : settings.Name);
            }
        }

        if (isChanged)
            _gl.ActiveTexture(GL_TEXTURE0 + (uint)_state.ActiveTexture);
    }

    /// <summary>
    /// Desktop OpenGL leaves out a point as soon as its centre is outside of the view, although a part of it may be inside.
    /// So the view becomes larger on all sides by half of the largest point. The shader makes the positions smaller by the
    /// same factor, and everything stays where it is. What lies outside of the page's view is not drawn, as in browsers.
    /// </summary>
    private void WidenView(LinkedProgram program, bool isBefore)
    {
        (int x, int y, int width, int height) = (_state.Viewport[0], _state.Viewport[1], _state.Viewport[2], _state.Viewport[3]);
        (int columns, int rows) = _state.Framebuffer?.Size ?? (_drawingBuffer.Width, _drawingBuffer.Height);
        bool isPart = x > 0 || y > 0 || (long)x + width < columns || (long)y + height < rows;
        if (!isBefore)
        {
            _gl.Viewport(x, y, width, height);
            program.SetPointShrink(0, 0);
            if (isPart)
                RestoreScissor();
            return;
        }

        if (isPart)
            KeepWithin(new PixelRange(x, width), new PixelRange(y, height));

        int radius = (int)MathF.Ceiling(_limits.PointSizes[1] / 2);
        int across = Math.Min(radius, (_limits.Viewport[0] - width) / 2);
        int up = Math.Min(radius, (_limits.Viewport[1] - height) / 2);
        _gl.Viewport(unchecked(x - across), unchecked(y - up), width + (2 * across), height + (2 * up));
        program.SetPointShrink(across == 0 ? 0 : 2f * across / (width + (2 * across)), up == 0 ? 0 : 2f * up / (height + (2 * up)));
    }

    /// <summary>Lets the driver draw only within a box, until <see cref="RestoreScissor"/>. The page's own one counts as well.</summary>
    private protected void KeepWithin(PixelRange x, PixelRange y)
    {
        if (_state.Has(Capability.ScissorTest))
        {
            x = x.Intersect(_state.Scissor[0], (long)_state.Scissor[0] + _state.Scissor[2]);
            y = y.Intersect(_state.Scissor[1], (long)_state.Scissor[1] + _state.Scissor[3]);
        }

        _gl.Enable(GL_SCISSOR_TEST);
        _gl.Scissor(x.First, y.First, x.Length, y.Length);
    }

    private protected void RestoreScissor()
    {
        _gl.Scissor(_state.Scissor[0], _state.Scissor[1], _state.Scissor[2], _state.Scissor[3]);
        if (!_state.Has(Capability.ScissorTest))
            _gl.Disable(GL_SCISSOR_TEST);
    }

    private protected WebGLTexture? TextureAt(LinkedUniform sampler, int unit) => _state.TextureUnits[unit].Get(sampler.Sampler.Target);

    /// <summary>How shaders read from a texture at a unit. In WebGL 2, a sampler object can say that.</summary>
    private protected Sampling SamplingAt(int unit, WebGLTexture texture) => _state.TextureUnits[unit].Sampler?.Sampling ?? texture.Sampling;

    /// <summary>A texture with one black texel. It may be bound to the active unit afterwards.</summary>
    private uint GetBlack(SamplerType sampler)
    {
        if (_blackTextures.TryGetValue(sampler, out uint name))
            return name;

        Span<uint> created = [0];
        _gl.GenTextures(created);
        name = created[0];
        _blackTextures.Add(sampler, name);
        uint target = sampler.Target;
        _gl.BindTexture(target, name);
        _gl.TexParameteri(target, GL_TEXTURE_MIN_FILTER, (int)GL_NEAREST);
        _gl.TexParameteri(target, GL_TEXTURE_MAG_FILTER, (int)GL_NEAREST);
        (uint storage, uint format, uint type) = sampler switch
        {
            { IsShadow: true } => (GL_DEPTH_COMPONENT16, GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT),
            { Kind: NumberKind.Signed } => (GL_RGBA8I, GL_RGBA_INTEGER, GL_BYTE),
            { Kind: NumberKind.Unsigned } => (GL_RGBA8UI, GL_RGBA_INTEGER, GL_UNSIGNED_BYTE),
            _ => (GL_RGBA8, GL_RGBA, GL_UNSIGNED_BYTE),
        };
        ReadOnlySpan<byte> black = [0, 0, 0, sampler.Kind == NumberKind.Float ? byte.MaxValue : (byte)1];
        if (sampler.IsShadow)
        {
            // A comparison that is never true gives 0.
            _gl.TexParameteri(target, GL_TEXTURE_COMPARE_MODE, (int)GL_COMPARE_REF_TO_TEXTURE);
            _gl.TexParameteri(target, GL_TEXTURE_COMPARE_FUNC, (int)GL_NEVER);
        }

        SetUnpack(new PixelStore { Alignment = 1 });
        if (IsVolume(target))
            _gl.TexImage3D(target, 0, (int)storage, 1, 1, 1, 0, format, type, black);
        else if (target == GL_TEXTURE_2D)
            _gl.TexImage2D(target, 0, (int)storage, 1, 1, 0, format, type, black);
        for (uint side = 0; target == GL_TEXTURE_CUBE_MAP && side < 6; side++)
            _gl.TexImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + side, 0, (int)storage, 1, 1, 0, format, type, black);
        return name;
    }

    /// <summary>To be called after something was drawn. If the page sees it, there is a new picture to show.</summary>
    private protected void PictureChanged()
    {
        if (_state.Framebuffer is null)
            _surface.Changed();
    }
}
