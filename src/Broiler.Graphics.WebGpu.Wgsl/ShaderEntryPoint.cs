using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>A function with which a stage of a pipeline can begin, and what it needs from the rest of the pipeline.</summary>
/// <remarks>
/// What the function uses includes what all those use that it calls. It does not matter whether the shader ever gets there. Finding this takes some time, and so it
/// waits until somebody asks.
/// </remarks>
public sealed class ShaderEntryPoint
{
    private readonly ShaderModule _module;
    private readonly Lazy<InterfaceReader> _interface;
    private readonly Lazy<IReadOnlyList<SamplerUse>> _samplerUses;

    internal ShaderEntryPoint(ShaderModule module, FunctionDeclaration function)
    {
        _module = module;
        _interface = new(() => new InterfaceReader(function, module.Order));
        _samplerUses = new(() => _interface.Value.FindSamplerUses());
        Name = function.Name.Text;
        Stage = function.Stage;
    }

    public string Name { get; }

    /// <summary>The only stage for which it is.</summary>
    public ShaderStages Stage { get; }

    /// <summary>What it gets from the stage before.</summary>
    public IReadOnlyList<ShaderValue> Inputs => _interface.Value.Inputs;

    /// <summary>What it gives to the next stage.</summary>
    public IReadOnlyList<ShaderValue> Outputs => _interface.Value.Outputs;

    /// <summary>The buffers, textures and samplers that it uses. They are in the order of their groups, and then of their numbers there.</summary>
    public IReadOnlyList<ShaderResource> Resources => _interface.Value.Resources;

    /// <summary>Which textures it reads with which samplers.</summary>
    /// <remarks>There can be as many of these as there are textures, times the samplers. So look first whether the device allows all the <see cref="Resources"/>.</remarks>
    public IReadOnlyList<SamplerUse> SamplerUses => _samplerUses.Value;

    /// <summary>The constants that it uses and that a pipeline can set, in the order of the source.</summary>
    public IReadOnlyList<ShaderConstant> Constants => _interface.Value.Constants;

    /// <summary>How many bytes of immediate data it needs. This is a multiple of 4, and 0 if it uses none.</summary>
    public uint ImmediateSize => _interface.Value.ImmediateSize;

    /// <summary>Tells whether four bytes of the immediate data have to be set before the shader runs. Some are only there to fill a gap.</summary>
    /// <param name="slot">Which bytes these are. The first four are 0.</param>
    public bool UsesImmediate(uint slot) => _interface.Value.UsesImmediate(slot);

    /// <summary>Gives the constants their values, and checks what had to wait for this. That can find errors in the module that were not there before.</summary>
    /// <param name="constants">The values that a pipeline sets, by <see cref="ShaderConstant.Key"/>. It can also set constants that this entry point does not use.</param>
    public ShaderProgram Build(IReadOnlyDictionary<string, double> constants, ShaderLimits limits)
    {
        ArgumentNullException.ThrowIfNull(constants);
        ArgumentNullException.ThrowIfNull(limits);
        return ProgramBuilder.Build(_module, _interface.Value, constants, limits);
    }
}
