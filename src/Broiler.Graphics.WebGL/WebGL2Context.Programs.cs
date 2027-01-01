using Broiler.Graphics.WebGL.Glsl;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Blocks of uniforms, and the outputs of shaders.
public sealed partial class WebGL2Context
{
    /// <summary><c>getFragDataLocation</c>: which buffer an output of the fragment shader goes to, or -1 if there is none.</summary>
    public int GetFragDataLocation(WebGLProgram program, string name) =>
        TryGetLinked(program, name, "getFragDataLocation", out LinkedProgram? linked) && !IsReserved(name) ? linked.GetOutputLocation(name) : -1;

    /// <summary>
    /// <c>getUniformIndices</c>: the numbers of some uniforms, as <c>getActiveUniform</c> takes them. A name that the
    /// program does not use gets <c>INVALID_INDEX</c>.
    /// </summary>
    public uint[]? GetUniformIndices(WebGLProgram program, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return Begin() && TryGetLinked(program, "getUniformIndices", out LinkedProgram? linked) ? [.. names.Select(linked.GetUniformIndex)] : null;
    }

    /// <summary><c>getActiveUniforms</c>: one thing about several uniforms, in the order of their numbers.</summary>
    public WebGLValue GetActiveUniforms(WebGLProgram program, ReadOnlySpan<uint> indices, uint name)
    {
        const string Operation = "getActiveUniforms";
        if (!Begin() || !IsUsable(program, Operation))
            return WebGLValue.Null;
        if (name is not (GL_UNIFORM_TYPE or GL_UNIFORM_SIZE or GL_UNIFORM_BLOCK_INDEX or GL_UNIFORM_OFFSET or GL_UNIFORM_ARRAY_STRIDE or GL_UNIFORM_MATRIX_STRIDE or GL_UNIFORM_IS_ROW_MAJOR))
        {
            Fail(GL_INVALID_ENUM, Operation, "Uniforms have no such parameter.");
            return WebGLValue.Null;
        }

        if (!TryGetLinked(program, Operation, out LinkedProgram? linked))
            return WebGLValue.Null;
        foreach (uint index in indices)
        {
            if (!IsActive(index, linked.Uniforms.Length, Operation))
                return WebGLValue.Null;
        }

        var numbers = new double[indices.Length];
        var booleans = new bool[indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            LinkedUniform uniform = linked.Uniforms[indices[i]];
            booleans[i] = uniform.Place is { IsRowMajor: true };
            numbers[i] = name switch
            {
                GL_UNIFORM_TYPE => uniform.Info.Type,
                GL_UNIFORM_SIZE => uniform.Info.Size,
                GL_UNIFORM_BLOCK_INDEX => uniform.Place?.Block ?? -1,
                GL_UNIFORM_OFFSET => uniform.Place?.Offset ?? -1,
                GL_UNIFORM_ARRAY_STRIDE => uniform.Place?.ArrayStride ?? -1,
                _ => uniform.Place?.MatrixStride ?? -1,
            };
        }

        return name == GL_UNIFORM_IS_ROW_MAJOR ? WebGLValue.List(booleans) : WebGLValue.List(numbers);
    }

    /// <summary>
    /// <c>getUniformBlockIndex</c>: the number of a block of uniforms, or <c>INVALID_INDEX</c> if there is none. For a program
    /// that is gone or belongs to another context, it is 0, as in Chromium.
    /// </summary>
    public uint GetUniformBlockIndex(WebGLProgram program, string name)
    {
        if (TryGetLinked(program, name, "getUniformBlockIndex", out LinkedProgram? linked))
            return linked.GetBlockIndex(name);
        return Exists(program) && program.Linked is null ? LinkedProgram.NoIndex : 0;
    }

    /// <summary><c>getActiveUniformBlockParameter</c></summary>
    public WebGLValue GetActiveUniformBlockParameter(WebGLProgram program, uint index, uint name)
    {
        const string Operation = "getActiveUniformBlockParameter";
        if (!Begin() || !TryGetBlock(program, index, Operation, out LinkedBlock? block))
            return WebGLValue.Null;

        switch (name)
        {
            case GL_UNIFORM_BLOCK_BINDING:
                return WebGLValue.From(block.Binding);
            case GL_UNIFORM_BLOCK_DATA_SIZE:
                return WebGLValue.From(block.Info.Size);
            case GL_UNIFORM_BLOCK_ACTIVE_UNIFORMS:
                return WebGLValue.From(block.Uniforms.Length);
            case GL_UNIFORM_BLOCK_ACTIVE_UNIFORM_INDICES:
                return WebGLValue.List(block.Uniforms);
            case GL_UNIFORM_BLOCK_REFERENCED_BY_VERTEX_SHADER:
                return WebGLValue.From(block.Info.IsInVertexShader);
            case GL_UNIFORM_BLOCK_REFERENCED_BY_FRAGMENT_SHADER:
                return WebGLValue.From(block.Info.IsInFragmentShader);
            default:
                Fail(GL_INVALID_ENUM, Operation, "Blocks have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>getActiveUniformBlockName</c></summary>
    public string? GetActiveUniformBlockName(WebGLProgram program, uint index) =>
        Begin() && TryGetBlock(program, index, "getActiveUniformBlockName", out LinkedBlock? block) ? block.Info.Name : null;

    /// <summary><c>uniformBlockBinding</c>: which of the places for buffers a block gets its values from.</summary>
    public void UniformBlockBinding(WebGLProgram program, uint index, uint binding)
    {
        const string Operation = "uniformBlockBinding";
        if (!Begin() || !TryGetBlock(program, index, Operation, out _) || !IsPlace(binding, _state.UniformRanges, Operation))
            return;

        program.Linked!.BindBlock(index, binding);
    }

    /// <summary><c>transformFeedbackVaryings</c>: what to capture. It counts from the next time that the program is linked.</summary>
    /// <param name="mode"><c>SEPARATE_ATTRIBS</c> for a buffer for each variable, or <c>INTERLEAVED_ATTRIBS</c></param>
    public void TransformFeedbackVaryings(WebGLProgram program, IReadOnlyList<string> varyings, uint mode)
    {
        const string Operation = "transformFeedbackVaryings";
        ArgumentNullException.ThrowIfNull(varyings);
        if (!Begin() || !IsUsable(program, Operation))
            return;
        if (mode is not (GL_SEPARATE_ATTRIBS or GL_INTERLEAVED_ATTRIBS))
            Fail(GL_INVALID_ENUM, Operation, "The mode is neither SEPARATE_ATTRIBS nor INTERLEAVED_ATTRIBS.");
        else if (mode == GL_SEPARATE_ATTRIBS && varyings.Count > _limits.CaptureBuffers)
            Fail(GL_INVALID_VALUE, Operation, "There are not that many places for buffers.");
        else
            program.WantedCaptures = ([.. varyings], mode == GL_SEPARATE_ATTRIBS);
    }

    /// <summary><c>getTransformFeedbackVarying</c>: one of those that the last link has found.</summary>
    public WebGLActiveInfo? GetTransformFeedbackVarying(WebGLProgram program, uint index)
    {
        const string Operation = "getTransformFeedbackVarying";
        if (!Begin() || !IsUsable(program, Operation) || !TryGetLinked(program, Operation, out LinkedProgram? linked) || !IsActive(index, linked.Captures.Count, Operation))
            return null;

        GlslActiveVariable varying = linked.Captures[(int)index];
        return new WebGLActiveInfo(varying.Name, varying.Type, varying.Size);
    }

    /// <summary>Questions about a program that is not linked are errors (6.20).</summary>
    private bool TryGetLinked(WebGLProgram program, string operation, [NotNullWhen(true)] out LinkedProgram? linked)
    {
        linked = null;
        if (!IsUsable(program, operation))
            return false;

        linked = program.Linked;
        if (linked is not null)
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The program is not linked.");
        return false;
    }

    private bool TryGetBlock(WebGLProgram program, uint index, string operation, [NotNullWhen(true)] out LinkedBlock? block)
    {
        block = null;
        if (!TryGetLinked(program, operation, out LinkedProgram? linked))
            return false;
        if (index >= (uint)linked.Blocks.Length)
        {
            Fail(GL_INVALID_VALUE, operation, "The program does not have that many blocks.");
            return false;
        }

        block = linked.Blocks[index];
        return true;
    }
}
