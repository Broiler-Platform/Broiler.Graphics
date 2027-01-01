using System;
using System.Diagnostics.CodeAnalysis;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Uniforms. A location that is null is no mistake: the program does not use the uniform, and nothing happens.
public partial class WebGLContext
{
    /// <summary><c>uniform1f</c></summary>
    public void Uniform1f(WebGLUniformLocation? location, float x) => SetFloats(location, [x], 1, "uniform1f");

    /// <summary><c>uniform2f</c></summary>
    public void Uniform2f(WebGLUniformLocation? location, float x, float y) => SetFloats(location, [x, y], 2, "uniform2f");

    /// <summary><c>uniform3f</c></summary>
    public void Uniform3f(WebGLUniformLocation? location, float x, float y, float z) => SetFloats(location, [x, y, z], 3, "uniform3f");

    /// <summary><c>uniform4f</c></summary>
    public void Uniform4f(WebGLUniformLocation? location, float x, float y, float z, float w) => SetFloats(location, [x, y, z, w], 4, "uniform4f");

    /// <summary><c>uniform1fv</c>. For an array, it sets as many elements as there are numbers.</summary>
    public void Uniform1fv(WebGLUniformLocation? location, ReadOnlySpan<float> values) => SetFloats(location, values, 1, "uniform1fv");

    /// <summary><c>uniform2fv</c></summary>
    public void Uniform2fv(WebGLUniformLocation? location, ReadOnlySpan<float> values) => SetFloats(location, values, 2, "uniform2fv");

    /// <summary><c>uniform3fv</c></summary>
    public void Uniform3fv(WebGLUniformLocation? location, ReadOnlySpan<float> values) => SetFloats(location, values, 3, "uniform3fv");

    /// <summary><c>uniform4fv</c></summary>
    public void Uniform4fv(WebGLUniformLocation? location, ReadOnlySpan<float> values) => SetFloats(location, values, 4, "uniform4fv");

    /// <summary><c>uniform1i</c>. For a sampler, it is the number of a texture unit.</summary>
    public void Uniform1i(WebGLUniformLocation? location, int x) => SetIntegers(location, [x], 1, "uniform1i");

    /// <summary><c>uniform2i</c></summary>
    public void Uniform2i(WebGLUniformLocation? location, int x, int y) => SetIntegers(location, [x, y], 2, "uniform2i");

    /// <summary><c>uniform3i</c></summary>
    public void Uniform3i(WebGLUniformLocation? location, int x, int y, int z) => SetIntegers(location, [x, y, z], 3, "uniform3i");

    /// <summary><c>uniform4i</c></summary>
    public void Uniform4i(WebGLUniformLocation? location, int x, int y, int z, int w) => SetIntegers(location, [x, y, z, w], 4, "uniform4i");

    /// <summary><c>uniform1iv</c></summary>
    public void Uniform1iv(WebGLUniformLocation? location, ReadOnlySpan<int> values) => SetIntegers(location, values, 1, "uniform1iv");

    /// <summary><c>uniform2iv</c></summary>
    public void Uniform2iv(WebGLUniformLocation? location, ReadOnlySpan<int> values) => SetIntegers(location, values, 2, "uniform2iv");

    /// <summary><c>uniform3iv</c></summary>
    public void Uniform3iv(WebGLUniformLocation? location, ReadOnlySpan<int> values) => SetIntegers(location, values, 3, "uniform3iv");

    /// <summary><c>uniform4iv</c></summary>
    public void Uniform4iv(WebGLUniformLocation? location, ReadOnlySpan<int> values) => SetIntegers(location, values, 4, "uniform4iv");

    /// <summary><c>uniformMatrix2fv</c>. The numbers come column by column. Only WebGL 2 can transpose them.</summary>
    public void UniformMatrix2fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values) =>
        SetMatrices(location, transpose, values, 2, 2, "uniformMatrix2fv");

    /// <summary><c>uniformMatrix3fv</c></summary>
    public void UniformMatrix3fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values) =>
        SetMatrices(location, transpose, values, 3, 3, "uniformMatrix3fv");

    /// <summary><c>uniformMatrix4fv</c></summary>
    public void UniformMatrix4fv(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values) =>
        SetMatrices(location, transpose, values, 4, 4, "uniformMatrix4fv");

    /// <summary><c>getUniform</c></summary>
    public WebGLValue GetUniform(WebGLProgram program, WebGLUniformLocation location)
    {
        const string Operation = "getUniform";
        ArgumentNullException.ThrowIfNull(location);
        if (!Begin() || !IsUsable(program, Operation))
            return WebGLValue.Null;
        if (program == location.Program && program.Linked == location.Link)
            return location.Uniform.GetValue(location.Element);

        Fail(GL_INVALID_OPERATION, Operation, "The location is not one of the program, or it is from before its last link.");
        return WebGLValue.Null;
    }

    private protected void SetFloats(WebGLUniformLocation? location, ReadOnlySpan<float> values, int components, string operation)
    {
        if (!CanSet(location, values.Length, components, operation, out LinkedUniform? uniform))
            return;
        if (uniform.Kind is not (UniformKind.Float or UniformKind.Boolean) || uniform.Components != components)
        {
            Fail(GL_INVALID_OPERATION, operation, "The uniform has another type.");
            return;
        }

        if (!IsCount(uniform, values.Length / components, operation))
            return;

        // What goes beyond the end of an array is ignored.
        int start = location.Element * components;
        values = values[..Math.Min(values.Length, (uniform.Info.Size * components) - start)];
        if (uniform.Kind == UniformKind.Float)
        {
            values.CopyTo(uniform.Floats.AsSpan(start));
        }
        else
        {
            for (int i = 0; i < values.Length; i++)
                uniform.Integers[start + i] = values[i] != 0 ? 1 : 0;
        }

        int target = uniform.LocationOf(location.Element);
        if (target < 0)
            return;
        switch (components)
        {
            case 1:
                _gl.Uniform1fv(target, values);
                break;
            case 2:
                _gl.Uniform2fv(target, values);
                break;
            case 3:
                _gl.Uniform3fv(target, values);
                break;
            default:
                _gl.Uniform4fv(target, values);
                break;
        }
    }

    private protected void SetIntegers(WebGLUniformLocation? location, ReadOnlySpan<int> values, int components, string operation)
    {
        if (!CanSet(location, values.Length, components, operation, out LinkedUniform? uniform))
            return;
        if (uniform.Kind is not (UniformKind.Integer or UniformKind.Boolean or UniformKind.Sampler) || uniform.Components != components)
        {
            Fail(GL_INVALID_OPERATION, operation, "The uniform has another type.");
            return;
        }

        if (!IsCount(uniform, values.Length / components, operation))
            return;
        if (uniform.Kind == UniformKind.Sampler)
        {
            foreach (int unit in values)
            {
                if ((uint)unit >= (uint)_state.TextureUnits.Length)
                {
                    Fail(GL_INVALID_VALUE, operation, "There is no such texture unit.");
                    return;
                }
            }
        }

        int start = location.Element * components;
        values = values[..Math.Min(values.Length, (uniform.Info.Size * components) - start)];
        values.CopyTo(uniform.Integers.AsSpan(start));
        if (uniform.Kind == UniformKind.Sampler)
            location.Link.SamplersChanged();
        int target = uniform.LocationOf(location.Element);
        if (target < 0)
            return;
        switch (components)
        {
            case 1:
                _gl.Uniform1iv(target, values);
                break;
            case 2:
                _gl.Uniform2iv(target, values);
                break;
            case 3:
                _gl.Uniform3iv(target, values);
                break;
            default:
                _gl.Uniform4iv(target, values);
                break;
        }
    }

    /// <param name="transpose">Whether the numbers come row by row.</param>
    private protected void SetMatrices(WebGLUniformLocation? location, bool transpose, ReadOnlySpan<float> values, int columns, int rows, string operation)
    {
        if (!HasNumbers(values.Length, operation) || !IsInUse(location, operation))
            return;
        if (transpose && !IsWebGL2)
        {
            Fail(GL_INVALID_VALUE, operation, "WebGL 1 cannot transpose matrices.");
            return;
        }

        int components = columns * rows;
        if (!CanSet(location, values.Length, components, operation, out LinkedUniform? uniform))
            return;
        if (uniform.Kind != UniformKind.Matrix || uniform.Components != components || uniform.Columns != columns)
        {
            Fail(GL_INVALID_OPERATION, operation, "The uniform has another type.");
            return;
        }

        if (!IsCount(uniform, values.Length / components, operation))
            return;

        // The driver gets the numbers in the order in which it keeps them.
        int start = location.Element * components;
        values = values[..Math.Min(values.Length, (uniform.Info.Size * components) - start)];
        Span<float> kept = uniform.Floats.AsSpan(start, values.Length);
        if (transpose)
            Transpose(values, columns, rows, kept);
        else
            values.CopyTo(kept);
        int target = uniform.LocationOf(location.Element);
        if (target < 0)
            return;
        switch (columns, rows)
        {
            case (2, 2):
                _gl.UniformMatrix2fv(target, false, kept);
                break;
            case (3, 3):
                _gl.UniformMatrix3fv(target, false, kept);
                break;
            case (4, 4):
                _gl.UniformMatrix4fv(target, false, kept);
                break;
            case (2, 3):
                _gl.UniformMatrix2x3fv(target, false, kept);
                break;
            case (2, 4):
                _gl.UniformMatrix2x4fv(target, false, kept);
                break;
            case (3, 2):
                _gl.UniformMatrix3x2fv(target, false, kept);
                break;
            case (3, 4):
                _gl.UniformMatrix3x4fv(target, false, kept);
                break;
            case (4, 2):
                _gl.UniformMatrix4x2fv(target, false, kept);
                break;
            default:
                _gl.UniformMatrix4x3fv(target, false, kept);
                break;
        }
    }

    private static void Transpose(ReadOnlySpan<float> from, int columns, int rows, Span<float> to)
    {
        for (int matrix = 0; matrix < from.Length; matrix += columns * rows)
        {
            for (int column = 0; column < columns; column++)
            {
                for (int row = 0; row < rows; row++)
                    to[matrix + (column * rows) + row] = from[matrix + (row * columns) + column];
            }
        }
    }

    /// <summary>Whether there is a uniform to set, and whether the numbers make up whole values.</summary>
    private protected bool CanSet([NotNullWhen(true)] WebGLUniformLocation? location, int length, int components, string operation, [NotNullWhen(true)] out LinkedUniform? uniform)
    {
        uniform = null;
        if (!HasNumbers(length, operation) || !IsInUse(location, operation))
            return false;
        if (length % components != 0)
        {
            Fail(GL_INVALID_VALUE, operation, "The length of the list is wrong.");
            return false;
        }

        uniform = location.Uniform;
        return true;
    }

    /// <summary>A list without numbers is a mistake even if there is no uniform for them.</summary>
    private protected bool HasNumbers(int length, string operation)
    {
        if (!Begin())
            return false;
        if (length > 0)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The list is empty.");
        return false;
    }

    private protected bool IsInUse([NotNullWhen(true)] WebGLUniformLocation? location, string operation)
    {
        if (location is null)
            return false;
        if (_state.Program != location.Program)
            Fail(GL_INVALID_OPERATION, operation, "The location is not one of the program in use.");
        else if (location.Program.Linked != location.Link)
            Fail(GL_INVALID_OPERATION, operation, "The location is from before the last link of the program.");
        else
            return true;
        return false;
    }

    private protected bool IsCount(LinkedUniform uniform, int count, string operation)
    {
        if (count == 1 || uniform.Info.Name.EndsWith(']'))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "The uniform is no array, but there are several values.");
        return false;
    }
}
