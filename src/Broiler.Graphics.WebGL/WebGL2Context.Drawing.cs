using System;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// What WebGL 2 looks after before it draws.
public sealed partial class WebGL2Context
{
    /// <summary><c>drawRangeElements</c>. The range is only a hint for drivers, and nobody needs it here.</summary>
    /// <param name="start">The smallest index.</param>
    /// <param name="end">The greatest one.</param>
    public void DrawRangeElements(uint mode, uint start, uint end, int count, uint type, long offset)
    {
        DrawElements(mode, count, type, offset, instances: null, "drawRangeElements", hasRange: start <= end);
    }

    private protected override bool HasRightTypes(LinkedProgram program, string operation)
    {
        if (!HasRightTextures(program))
            Fail(GL_INVALID_OPERATION, operation, "A sampler reads from a texture with another type of numbers, or only one of the two is about comparing depths (6.22).");
        else if (!HasOwnBuffers(operation) || !HasBlocks(program, operation) || !HasOwnVertexBuffers(program, operation))
            return false;
        else if (!HasRightAttributes(program))
            Fail(GL_INVALID_OPERATION, operation, "A vertex attribute gets another type of numbers than the shader wants (6.31).");
        else if (HasBothConstants())
            Fail(GL_INVALID_OPERATION, operation, "One draw buffer is mixed with the constant colour, and another one with the constant alpha.");
        else if (!_state.Has(Capability.RasterizerDiscard) && !HasRightOutputs(program))
            Fail(GL_INVALID_OPERATION, operation, "The fragment shader has no output for a colour that is drawn into, or one with another type of numbers (6.4, 6.21).");
        else
            return true;
        return false;
    }

    private protected override bool CanCapture(uint mode, string operation)
    {
        if (_state.Capture is not { IsActive: true, IsPaused: false } capture || capture.Mode == mode)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The mode is not the one of beginTransformFeedback.");
        return false;
    }

    private protected override bool HasRoom(int count, int instances, string operation)
    {
        if (_state.Capture is not { IsActive: true, IsPaused: false } capture)
            return true;

        // What is left at the end and makes no whole line or triangle is not captured.
        long vertices = (count - (count % (capture.Mode switch { GL_LINES => 2, GL_TRIANGLES => 3, _ => 1 }))) * (long)instances;
        if (vertices > capture.VerticesLeft)
        {
            Fail(GL_INVALID_OPERATION, operation, "A buffer for transform feedback has no room for that many vertices.");
            return false;
        }

        capture.VerticesLeft -= vertices;
        return true;
    }

    /// <summary>Whether each sampler gets the type of numbers that it is for. From a texture without an image, all do.</summary>
    private bool HasRightTextures(LinkedProgram program)
    {
        foreach (LinkedUniform sampler in program.Samplers)
        {
            foreach (int unit in sampler.Integers)
            {
                if (TextureAt(sampler, unit) is not { } texture || texture.First.Format is not { } format)
                    continue;

                bool isShadow = format.IsDepth && SamplingAt(unit, texture).Compares;
                if (isShadow != sampler.Sampler.IsShadow || format.Kind != sampler.Sampler.Kind)
                    return false;
            }
        }

        return true;
    }

    /// <summary>Whether each block of uniforms has a buffer that is long enough (6.7).</summary>
    private bool HasBlocks(LinkedProgram program, string operation)
    {
        foreach (LinkedBlock block in program.Blocks)
        {
            BufferRange range = _state.UniformRanges[block.Binding];
            if (range.Buffer is null || range.Available < block.Info.Size)
            {
                Fail(GL_INVALID_OPERATION, operation, $"The block '{block.Info.Name}' has no buffer, or one that is too small (6.7).");
                return false;
            }

            if (!CanUse(range.Buffer, operation))
                return false;
        }

        return true;
    }

    /// <summary>Whether transform feedback has none of the buffers that the vertices come from (6.3).</summary>
    private bool HasOwnVertexBuffers(LinkedProgram program, string operation)
    {
        for (uint left = program.AttributeMask & _state.VertexArray.Enabled; left != 0; left &= left - 1)
        {
            if (!CanUse(_state.VertexArray.Attributes[BitOperations.TrailingZeroCount(left)].Buffer!, operation))
                return false;
        }

        return true;
    }

    private bool HasRightAttributes(LinkedProgram program)
    {
        for (uint left = program.AttributeMask; left != 0; left &= left - 1)
        {
            int index = BitOperations.TrailingZeroCount(left);
            uint bit = 1u << index;
            NumberKind wanted = (program.IntegerAttributes.Signed & bit) != 0 ? NumberKind.Signed : (program.IntegerAttributes.Unsigned & bit) != 0 ? NumberKind.Unsigned : NumberKind.Float;
            if (((_state.VertexArray.Enabled & bit) != 0 ? _state.VertexArray.Attributes[index].Kind : _state.CurrentAttributes[index].Kind) != wanted)
                return false;
        }

        return true;
    }

    private bool HasRightOutputs(LinkedProgram program)
    {
        if (_state.Framebuffer is not { } framebuffer)
            return _state.DrawBuffer == GL_NONE || !_state.Writing[0].LetsAnythingThrough || IsRight(0, NumberKind.Float);

        for (int i = 0; i < framebuffer.DrawBuffers.Length; i++)
        {
            if (_state.Writing[i].LetsAnythingThrough && framebuffer.Target(i).Format is { } format && !IsRight(i, format.Kind))
                return false;
        }

        return true;

        bool IsRight(int index, NumberKind kind) => index < program.OutputKinds.Length && program.OutputKinds[index] == kind;
    }
}
