using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Uniforms without a sign, matrices that are not square, and lists of which only a part counts. Everywhere, sourceOffset is
// the first number in the list, and a length of 0 means all from there on.
public sealed partial class WebGL2Context
{
    /// <summary><c>uniform1ui</c></summary>
    public void Uniform1ui(WebGLUniformLocation? location, uint x) => SetUnsigned(location, [x], 1, "uniform1ui");

    /// <summary><c>uniform2ui</c></summary>
    public void Uniform2ui(WebGLUniformLocation? location, uint x, uint y) => SetUnsigned(location, [x, y], 2, "uniform2ui");

    /// <summary><c>uniform3ui</c></summary>
    public void Uniform3ui(WebGLUniformLocation? location, uint x, uint y, uint z) => SetUnsigned(location, [x, y, z], 3, "uniform3ui");

    /// <summary><c>uniform4ui</c></summary>
    public void Uniform4ui(WebGLUniformLocation? location, uint x, uint y, uint z, uint w) => SetUnsigned(location, [x, y, z, w], 4, "uniform4ui");

    /// <summary><c>uniform1uiv</c></summary>
    public void Uniform1uiv(WebGLUniformLocation? location, ReadOnlySpan<uint> values, ulong sourceOffset = 0, uint length = 0) =>
        SetUnsigned(location, values, sourceOffset, length, 1, "uniform1uiv");

    /// <summary><c>uniform2uiv</c></summary>
    public void Uniform2uiv(WebGLUniformLocation? location, ReadOnlySpan<uint> values, ulong sourceOffset = 0, uint length = 0) =>
        SetUnsigned(location, values, sourceOffset, length, 2, "uniform2uiv");

    /// <summary><c>uniform3uiv</c></summary>
    public void Uniform3uiv(WebGLUniformLocation? location, ReadOnlySpan<uint> values, ulong sourceOffset = 0, uint length = 0) =>
        SetUnsigned(location, values, sourceOffset, length, 3, "uniform3uiv");

    /// <summary><c>uniform4uiv</c></summary>
    public void Uniform4uiv(WebGLUniformLocation? location, ReadOnlySpan<uint> values, ulong sourceOffset = 0, uint length = 0) =>
        SetUnsigned(location, values, sourceOffset, length, 4, "uniform4uiv");

    /// <summary><c>uniform1fv</c> with a part of a list.</summary>
    public void Uniform1fv(WebGLUniformLocation? location, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetFloats(location, values, sourceOffset, length, 1, "uniform1fv");

    /// <summary><c>uniform2fv</c> with a part of a list.</summary>
    public void Uniform2fv(WebGLUniformLocation? location, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetFloats(location, values, sourceOffset, length, 2, "uniform2fv");

    /// <summary><c>uniform3fv</c> with a part of a list.</summary>
    public void Uniform3fv(WebGLUniformLocation? location, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetFloats(location, values, sourceOffset, length, 3, "uniform3fv");

    /// <summary><c>uniform4fv</c> with a part of a list.</summary>
    public void Uniform4fv(WebGLUniformLocation? location, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetFloats(location, values, sourceOffset, length, 4, "uniform4fv");

    /// <summary><c>uniform1iv</c> with a part of a list.</summary>
    public void Uniform1iv(WebGLUniformLocation? location, ReadOnlySpan<int> values, ulong sourceOffset, uint length = 0) =>
        SetIntegers(location, values, sourceOffset, length, 1, "uniform1iv");

    /// <summary><c>uniform2iv</c> with a part of a list.</summary>
    public void Uniform2iv(WebGLUniformLocation? location, ReadOnlySpan<int> values, ulong sourceOffset, uint length = 0) =>
        SetIntegers(location, values, sourceOffset, length, 2, "uniform2iv");

    /// <summary><c>uniform3iv</c> with a part of a list.</summary>
    public void Uniform3iv(WebGLUniformLocation? location, ReadOnlySpan<int> values, ulong sourceOffset, uint length = 0) =>
        SetIntegers(location, values, sourceOffset, length, 3, "uniform3iv");

    /// <summary><c>uniform4iv</c> with a part of a list.</summary>
    public void Uniform4iv(WebGLUniformLocation? location, ReadOnlySpan<int> values, ulong sourceOffset, uint length = 0) =>
        SetIntegers(location, values, sourceOffset, length, 4, "uniform4iv");

    /// <summary><c>uniformMatrix2fv</c> with a part of a list.</summary>
    public void UniformMatrix2fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 2, 2, "uniformMatrix2fv");

    /// <summary><c>uniformMatrix3fv</c> with a part of a list.</summary>
    public void UniformMatrix3fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 3, 3, "uniformMatrix3fv");

    /// <summary><c>uniformMatrix4fv</c> with a part of a list.</summary>
    public void UniformMatrix4fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 4, 4, "uniformMatrix4fv");

    /// <summary><c>uniformMatrix2x3fv</c>: two columns with three numbers each.</summary>
    public void UniformMatrix2x3fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset = 0, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 2, 3, "uniformMatrix2x3fv");

    /// <summary><c>uniformMatrix2x4fv</c></summary>
    public void UniformMatrix2x4fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset = 0, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 2, 4, "uniformMatrix2x4fv");

    /// <summary><c>uniformMatrix3x2fv</c></summary>
    public void UniformMatrix3x2fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset = 0, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 3, 2, "uniformMatrix3x2fv");

    /// <summary><c>uniformMatrix3x4fv</c></summary>
    public void UniformMatrix3x4fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset = 0, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 3, 4, "uniformMatrix3x4fv");

    /// <summary><c>uniformMatrix4x2fv</c></summary>
    public void UniformMatrix4x2fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset = 0, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 4, 2, "uniformMatrix4x2fv");

    /// <summary><c>uniformMatrix4x3fv</c></summary>
    public void UniformMatrix4x3fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong sourceOffset = 0, uint length = 0) =>
        SetMatrices(location, transpose, values, sourceOffset, length, 4, 3, "uniformMatrix4x3fv");

    private void SetFloats(WebGLUniformLocation? location, ReadOnlySpan<float> values, ulong offset, uint length, int components, string operation)
    {
        if (TryGetPart(location, ref values, offset, length, operation))
            SetFloats(location, values, components, operation);
    }

    private void SetIntegers(WebGLUniformLocation? location, ReadOnlySpan<int> values, ulong offset, uint length, int components, string operation)
    {
        if (TryGetPart(location, ref values, offset, length, operation))
            SetIntegers(location, values, components, operation);
    }

    private void SetMatrices(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, ulong offset, uint length, int columns, int rows, string operation)
    {
        if (TryGetPart(location, ref values, offset, length, operation))
            SetMatrices(location, transpose, values, columns, rows, operation);
    }

    private void SetUnsigned(WebGLUniformLocation? location, ReadOnlySpan<uint> values, ulong offset, uint length, int components, string operation)
    {
        if (TryGetPart(location, ref values, offset, length, operation))
            SetUnsigned(location, values, components, operation);
    }

    private void SetUnsigned(WebGLUniformLocation? location, ReadOnlySpan<uint> values, int components, string operation)
    {
        if (!CanSet(location, values.Length, components, operation, out LinkedUniform? uniform))
            return;
        if (uniform.Kind is not (UniformKind.Unsigned or UniformKind.Boolean) || uniform.Components != components)
        {
            Fail(GL_INVALID_OPERATION, operation, "The uniform has another type.");
            return;
        }

        if (!IsCount(uniform, values.Length / components, operation))
            return;

        // What goes beyond the end of an array is ignored.
        int start = location.Element * components;
        values = values[..Math.Min(values.Length, (uniform.Info.Size * components) - start)];
        for (int i = 0; i < values.Length; i++)
            uniform.Integers[start + i] = uniform.Kind == UniformKind.Boolean ? (values[i] != 0 ? 1 : 0) : (int)values[i];

        int target = uniform.LocationOf(location.Element);
        if (target < 0)
            return;
        switch (components)
        {
            case 1:
                _gl.Uniform1uiv(target, values);
                break;
            case 2:
                _gl.Uniform2uiv(target, values);
                break;
            case 3:
                _gl.Uniform3uiv(target, values);
                break;
            default:
                _gl.Uniform4uiv(target, values);
                break;
        }
    }

    /// <summary>Cuts a list down to the part that the page means. Nothing is wrong with it if there is no uniform for it.</summary>
    private bool TryGetPart<T>(WebGLUniformLocation? location, ref ReadOnlySpan<T> values, ulong offset, uint length, string operation)
    {
        if (!HasNumbers(values.Length, operation) || !IsInUse(location, operation))
            return false;
        if (offset > (ulong)values.Length || length > (ulong)values.Length - offset)
        {
            Fail(GL_INVALID_VALUE, operation, "The list does not have that many numbers.");
            return false;
        }

        values = values[(int)offset..];
        if (length > 0)
            values = values[..(int)length];
        return true;
    }
}
