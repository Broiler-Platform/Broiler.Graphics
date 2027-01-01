using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a shader module to create.</summary>
/// <remarks>
/// The specification also has hints, which tell for what pipelines a module will be used. They are only there to save time, and nobody can see
/// whether they have done so. The compiler has no use for them, so they are left out here.
/// </remarks>
public sealed class GpuShaderModuleDescriptor : GpuObjectDescriptor
{
    /// <summary>The source code, in WGSL.</summary>
    public required string Code { get; init; }
}

/// <summary>Shaders that have been read and checked, for any number of pipelines.</summary>
public sealed class GpuShaderModule : GpuObject
{
    private readonly ShaderModule? _shaders;

    /// <param name="shaders">Null if the device was lost already, so that nobody has read them.</param>
    private GpuShaderModule(GpuDevice device, string label, ShaderModule? shaders)
        : base(device, label)
    {
        _shaders = shaders;
    }

    internal override bool IsValid => _shaders is { IsValid: true };

    private protected override string Kind => "shader module";

    /// <summary>The functions with which a stage of a pipeline can begin. If the module is not valid, there are none.</summary>
    internal IReadOnlyList<ShaderEntryPoint> EntryPoints => _shaders?.EntryPoints ?? [];

    /// <summary>Tells what the compiler has found. If the module is valid, these are no errors.</summary>
    /// <remarks>The error of the device only says that there is something. What it is, is told here.</remarks>
    public Task<GpuCompilationInfo> GetCompilationInfoAsync() =>
        Device.Results.Return(new GpuCompilationInfo(_shaders is null ? [] : [.. _shaders.Problems.Select(problem => GpuCompilationMessage.Create(_shaders, problem))]));

    /// <summary>Tells where something is, for a message.</summary>
    /// <param name="position">Where it begins, in UTF-16 units from the beginning of the code.</param>
    internal string DescribePlace(int position)
    {
        (int line, int column) = _shaders!.FindPlace(position);
        return string.Create(CultureInfo.InvariantCulture, $"line {line}, column {column} of the {this}");
    }

    /// <summary>Reads a module. If something is wrong with it, the device has an error, and the module is invalid.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpudevice-createshadermodule</remarks>
    internal static GpuShaderModule Create(GpuDevice device, GpuShaderModuleDescriptor descriptor)
    {
        ShaderModule? shaders = device.IsValid ? ShaderModule.Read(descriptor.Code, Capabilities.GetNames(device.Features)) : null;
        var module = new GpuShaderModule(device, descriptor.Label, shaders);
        if (shaders is { IsValid: false })
        {
            // The specification does not want the code in the message, nor what the compiler says about it. But whoever develops the host is to see that.
            Problem[] errors = [.. shaders.Problems.Where(static problem => problem.Severity == Severity.Error)];
            device.Report(GpuErrorFilter.Validation, $"The {module} could not be created. There is something wrong with its code, and its compilation info tells what.");
            device.Log($"There is an error in {module.DescribePlace(errors[0].Start)}. {errors[0].Message}{(errors.Length > 1 ? $" It has {errors.Length - 1} more." : "")}");
        }

        return module;
    }
}

/// <summary>What the compiler has found in a shader module.</summary>
public sealed record GpuCompilationInfo(IReadOnlyList<GpuCompilationMessage> Messages);

/// <summary>One thing that the compiler has found in a shader module.</summary>
/// <param name="Message">What it is. This is for people to read.</param>
/// <param name="LineNum">In which line it is, counted from 1. 0 if it is in no certain place.</param>
/// <param name="LinePos">Where it begins in this line, in UTF-16 units and counted from 1. 0 if it is in no certain place.</param>
/// <param name="Offset">Where it begins, in UTF-16 units from the beginning of the code.</param>
/// <param name="Length">How many UTF-16 units it has. 0 if it is only a position.</param>
public sealed record GpuCompilationMessage(string Message, GpuCompilationMessageType Type, ulong LineNum, ulong LinePos, ulong Offset, ulong Length)
{
    /// <param name="problem">Something in this module. Everything that is found while it is read has a place.</param>
    internal static GpuCompilationMessage Create(ShaderModule shaders, in Problem problem)
    {
        (int line, int column) = shaders.FindPlace(problem.Start);
        GpuCompilationMessageType type = problem.Severity switch
        {
            Severity.Error => GpuCompilationMessageType.Error,
            Severity.Warning => GpuCompilationMessageType.Warning,
            _ => GpuCompilationMessageType.Info,
        };
        return new GpuCompilationMessage(problem.Message, type, (ulong)line, (ulong)column, (ulong)problem.Start, (ulong)problem.Length);
    }
}
