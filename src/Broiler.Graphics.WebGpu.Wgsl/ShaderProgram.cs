using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>An entry point together with the values that a pipeline has for its constants. Nothing in it depends on these any more.</summary>
public sealed class ShaderProgram
{
    private readonly Func<ShaderProgram, IrModule> _write;
    private readonly Lazy<IrModule>? _code;

    /// <param name="problems">What is wrong with it.</param>
    /// <param name="write">Writes its code, if nothing is wrong with it.</param>
    internal ShaderProgram(IReadOnlyList<Problem> problems, Func<ShaderProgram, IrModule> write)
    {
        Problems = problems;
        _write = write;
        _code = problems.Count == 0 ? new Lazy<IrModule>(() => write(this)) : null;
    }

    /// <summary>What is wrong with the constants, and what in the shader is wrong with them. All of these are errors. There are warnings only for modules.</summary>
    public IReadOnlyList<Problem> Problems { get; }

    /// <summary>Whether a pipeline can use it. All else that is here matters only then.</summary>
    public bool IsValid => Problems.Count == 0;

    /// <summary>How many invocations a workgroup has in each dimension. This is only for compute shaders.</summary>
    public (uint X, uint Y, uint Z) WorkgroupSize { get; init; }

    /// <summary>How many invocations a subgroup has to have. It is null if the device can choose.</summary>
    public uint? SubgroupSize { get; init; }

    /// <summary>
    /// What the entry point does. It is null if no pipeline can use it. This is made when somebody asks for it the first time, and that can happen on any thread. While it runs,
    /// everything can go wrong that <see cref="IrRisks"/> has.
    /// </summary>
    public IrModule? Code => _code?.Value;

    /// <summary>Writes the same once more for a GPU, with guards in it. They see to it that the shader does no harm, whatever it gets to work with.</summary>
    /// <param name="handled">What can go wrong without any harm, because somebody else sees to that. This gets no guards.</param>
    /// <returns>It, or null if no pipeline can use it.</returns>
    public IrModule? WriteSafeCode(IrRisks handled = IrRisks.None) => IsValid ? Guards.Add(_write(this), handled) : null;
}
