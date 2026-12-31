using System;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Clearing and drawing.
public sealed partial class WebGLContext
{
    /// <summary>One black texel for each target, for shaders that read from a texture that is not complete.</summary>
    private uint _blackTexture;

    private uint _blackCubeMap;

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

        if (!HasCompleteFramebuffer(Operation))
            return;

        _gl.Clear(mask);
        PictureChanged();
    }

    /// <summary><c>drawArrays</c></summary>
    public void DrawArrays(uint mode, int first, int count) => DrawArrays(mode, first, count, instances: null, "drawArrays");

    /// <summary><c>drawElements</c>: vertices in the order that the element buffer gives.</summary>
    public void DrawElements(uint mode, int count, uint type, long offset) => DrawElements(mode, count, type, offset, instances: null, "drawElements");

    /// <summary><c>drawArraysInstancedANGLE</c> of <c>ANGLE_instanced_arrays</c></summary>
    public void DrawArraysInstanced(uint mode, int first, int count, int instances)
    {
        const string Operation = "drawArraysInstancedANGLE";
        if (Begin() && HasAskedFor(WebGLExtensions.InstancedArrays, Operation))
            DrawArrays(mode, first, count, instances, Operation);
    }

    /// <summary><c>drawElementsInstancedANGLE</c> of <c>ANGLE_instanced_arrays</c></summary>
    public void DrawElementsInstanced(uint mode, int count, uint type, long offset, int instances)
    {
        const string Operation = "drawElementsInstancedANGLE";
        if (Begin() && HasAskedFor(WebGLExtensions.InstancedArrays, Operation))
            DrawElements(mode, count, type, offset, instances, Operation);
    }

    /// <param name="instances">How often everything is drawn, or null for an operation that does not say.</param>
    private void DrawArrays(uint mode, int first, int count, int? instances, string operation)
    {
        if (!Begin() || !HasProgram(operation, out LinkedProgram? program))
            return;
        if (first < 0 || count < 0 || instances < 0)
        {
            Fail(GL_INVALID_VALUE, operation, "The first vertex or a number is negative.");
            return;
        }

        if (instances == 0 || !CanDraw(program, mode, instances, operation) || count == 0 || !HasVertices(program, (long)first + count - 1, instances ?? 1, operation))
            return;

        Prepare(program, isBefore: true);
        if (instances is { } number)
            _gl.DrawArraysInstanced(mode, first, count, number);
        else
            _gl.DrawArrays(mode, first, count);
        Prepare(program, isBefore: false);
        PictureChanged();
    }

    private void DrawElements(uint mode, int count, uint type, long offset, int? instances, string operation)
    {
        if (!Begin())
            return;
        if (type == GL_UNSIGNED_INT && !Has(WebGLExtensions.ElementIndexUint))
        {
            Fail(GL_INVALID_ENUM, operation, "UNSIGNED_INT needs the extension OES_element_index_uint.");
            return;
        }

        if (offset is < 0 or > int.MaxValue)
        {
            Fail(offset < 0 ? GL_INVALID_VALUE : GL_INVALID_OPERATION, operation, "The offset is negative, or no buffer is that long.");
            return;
        }

        if (!HasProgram(operation, out LinkedProgram? program))
            return;
        if (count < 0 || instances < 0)
        {
            Fail(GL_INVALID_VALUE, operation, "A number is negative.");
            return;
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
        else if (offset % size != 0)
            Fail(GL_INVALID_OPERATION, operation, "The offset is no multiple of the size of the type.");
        else if (indices is null)
            Fail(GL_INVALID_OPERATION, operation, "No buffer is bound to ELEMENT_ARRAY_BUFFER.");
        else if (!CanDraw(program, mode, instances, operation) || count == 0 || instances == 0)
            return;
        else if (offset > indices.ByteLength - ((long)count * size))
            Fail(GL_INVALID_OPERATION, operation, "The element buffer does not have that many indices (6.7).");
        else if (indices.Indices is null || HasVertices(program, indices.Indices.GreatestIn(type, offset, count), instances ?? 1, operation))
        {
            // A driver that keeps to its buffers makes something up for a vertex that is not there.
            Prepare(program, isBefore: true);
            if (instances is { } number)
                _gl.DrawElementsInstanced(mode, count, type, (nint)offset, number);
            else
                _gl.DrawElements(mode, count, type, (nint)offset);
            Prepare(program, isBefore: false);
            PictureChanged();
        }
    }

    /// <summary>Whether there is a program, and a buffer for each attribute that is enabled.</summary>
    private bool HasProgram(string operation, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LinkedProgram? program)
    {
        program = _state.Program?.Linked;
        if (program is null)
            Fail(GL_INVALID_OPERATION, operation, "No linked program is in use.");
        else if (!HasNoConflict(operation))
            return false;
        else if ((_state.VertexArray.Enabled & ~_state.VertexArray.Supplied) != 0)
            Fail(GL_INVALID_OPERATION, operation, "A vertex attribute is enabled but has no buffer.");
        else
            return true;
        return false;
    }

    /// <summary>What has to be right for everything that draws, no matter how much.</summary>
    private bool CanDraw(LinkedProgram program, uint mode, int? instances, string operation)
    {
        if (!HasCompleteFramebuffer(operation))
            return false;
        if (_state.Has(Capability.StencilTest) && HasStencil && !IsStencilAlike())
            Fail(GL_INVALID_OPERATION, operation, "The front and the back need the same reference value and masks for the stencil test (6.14).");
        else if (program.HasSamplerConflict())
            Fail(GL_INVALID_OPERATION, operation, "Samplers of different types read from the same texture unit.");
        else if (DrawsIntoOwnTexture(program))
            Fail(GL_INVALID_OPERATION, operation, "The program reads from a texture that it draws into (6.27).");
        else if (!HasColors(program))
            Fail(GL_INVALID_OPERATION, operation, "The fragment shader does not have a colour for each of the draw buffers.");
        else if (mode > GL_TRIANGLE_FAN)
            Fail(GL_INVALID_ENUM, operation, "There is no such mode.");
        else if (instances is not null && !HasVertexForEach(program))
            Fail(GL_INVALID_OPERATION, operation, "The program has no vertex attribute that changes with the vertex and not with the instance.");
        else
            return true;
        return false;
    }

    private bool HasStencil => _state.Framebuffer is { } framebuffer ? !framebuffer.Stencil.IsEmpty || !framebuffer.DepthStencil.IsEmpty : _drawingBuffer.Bits.Stencil > 0;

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
                if (TextureAt(sampler, unit) is { } texture && framebuffer.Uses(texture) && texture.IsComplete(_extensions))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the shader sets the colour of each buffer that it draws into. If it sets none at all, nothing
    /// happens to them.
    /// </summary>
    private bool HasColors(LinkedProgram program)
    {
        if (_state.Framebuffer is not { } framebuffer || program.ColorOutputs == 0 || !_state.ColorMask.AsSpan().Contains(true))
            return true;

        for (int i = program.ColorOutputs; i < framebuffer.DrawBuffers.Length; i++)
        {
            if (framebuffer.DrawBuffers[i] != GL_NONE && !framebuffer.Colors[i].IsEmpty)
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

    /// <summary>
    /// Whether every buffer that the program reads has values up to this vertex. WebGL would also allow the
    /// driver to make something up (6.6). Not every driver keeps to its buffers, though.
    /// </summary>
    private bool HasVertices(LinkedProgram program, long last, int instances, string operation)
    {
        // Drivers count in 32 bits.
        bool hasAll = last <= int.MaxValue;
        for (uint left = program.AttributeMask & _state.VertexArray.Enabled; hasAll && left != 0; left &= left - 1)
        {
            ref readonly VertexAttribute attribute = ref _state.VertexArray.Attributes[BitOperations.TrailingZeroCount(left)];
            hasAll = attribute.EndOf(attribute.Divisor == 0 ? last : (instances - 1) / attribute.Divisor) <= attribute.Buffer!.ByteLength;
        }

        if (!hasAll)
            Fail(GL_INVALID_OPERATION, operation, "A buffer does not have that many vertices.");
        return hasAll;
    }

    /// <summary>Changes for the time of a draw what the driver would do differently, and changes it back.</summary>
    private void Prepare(LinkedProgram program, bool isBefore)
    {
        // A shader that sets no colour leaves the pixels alone (6.38). Drivers may write anything then.
        if (program.ColorOutputs == 0)
        {
            bool[] mask = _state.ColorMask;
            _gl.ColorMask(!isBefore && mask[0], !isBefore && mask[1], !isBefore && mask[2], !isBefore && mask[3]);
        }

        // A texture that is not complete is black, and so is none. Drivers have other ideas of that.
        bool isChanged = false;
        foreach (LinkedUniform sampler in program.Samplers)
        {
            foreach (int unit in sampler.Integers)
            {
                WebGLTexture? texture = TextureAt(sampler, unit);
                if (texture is not null && texture.IsComplete(_extensions))
                    continue;

                isChanged = true;
                _gl.ActiveTexture(GL_TEXTURE0 + (uint)unit);
                if (sampler.Info.Type == GL_SAMPLER_CUBE)
                    _gl.BindTexture(GL_TEXTURE_CUBE_MAP, isBefore ? GetBlack(ref _blackCubeMap, GL_TEXTURE_CUBE_MAP) : texture?.Name ?? 0);
                else
                    _gl.BindTexture(GL_TEXTURE_2D, isBefore ? GetBlack(ref _blackTexture, GL_TEXTURE_2D) : texture?.Name ?? 0);
            }
        }

        if (isChanged)
            _gl.ActiveTexture(GL_TEXTURE0 + (uint)_state.ActiveTexture);
    }

    private WebGLTexture? TextureAt(LinkedUniform sampler, int unit) =>
        sampler.Info.Type == GL_SAMPLER_CUBE ? _state.TextureUnits[unit].CubeMap : _state.TextureUnits[unit].Texture2D;

    /// <summary>A texture with one black texel. It may be bound to the active unit afterwards.</summary>
    private uint GetBlack(ref uint name, uint target)
    {
        if (name != 0)
            return name;

        Span<uint> created = [0];
        _gl.GenTextures(created);
        name = created[0];
        _gl.BindTexture(target, name);
        ReadOnlySpan<byte> black = [0, 0, 0, byte.MaxValue];
        if (target == GL_TEXTURE_2D)
        {
            _gl.TexImage2D(target, 0, (int)GL_RGBA8, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, black);
            return name;
        }

        for (uint side = 0; side < 6; side++)
            _gl.TexImage2D(GL_TEXTURE_CUBE_MAP_POSITIVE_X + side, 0, (int)GL_RGBA8, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, black);
        return name;
    }

    /// <summary>To be called after something was drawn. If the page sees it, there is a new picture to show.</summary>
    private void PictureChanged()
    {
        if (_state.Framebuffer is null)
            _surface.Changed();
    }
}
