using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Describes a render bundle encoder to create. The formats and the number of samples have to be those of the render passes that are to carry out the bundle.</summary>
public sealed class GpuRenderBundleEncoderDescriptor : GpuObjectDescriptor
{
    /// <summary>The formats of the color attachments, by their index. Where this is null, there is none.</summary>
    public required IReadOnlyList<GpuTextureFormat?> ColorFormats { get; init; }

    /// <summary>The format of the attachment for depth and stencil. Null if there is none.</summary>
    public GpuTextureFormat? DepthStencilFormat { get; init; }

    /// <summary>How many samples a pixel has.</summary>
    public uint SampleCount { get; init; } = 1;

    /// <summary>Whether the bundle writes no depths. Only then can a pass use it that only reads them.</summary>
    public bool DepthReadOnly { get; init; }

    /// <summary>Whether the bundle writes no stencil values. Only then can a pass use it that only reads them.</summary>
    public bool StencilReadOnly { get; init; }
}

/// <summary>Describes a render bundle to create.</summary>
public sealed class GpuRenderBundleDescriptor : GpuObjectDescriptor;

/// <summary>Takes commands that draw, for a <see cref="GpuRenderBundle"/>.</summary>
public sealed class GpuRenderBundleEncoder : GpuRenderEncoder
{
    /// <summary>Null once the encoder is finished, and as soon as it is invalid, because then nobody needs the commands.</summary>
    private CommandStream? _stream;

    private GpuRenderBundleEncoder(GpuDevice device, GpuRenderBundleEncoderDescriptor descriptor)
        : base(device, descriptor.Label) => (IsDepthReadOnly, IsStencilReadOnly) = (descriptor.DepthReadOnly, descriptor.StencilReadOnly);

    private protected override string Kind => "render bundle encoder";

    private protected override CommandStream? Stream => _stream;

    /// <summary>Makes a render bundle of the commands. After that, the encoder takes no more of them.</summary>
    /// <returns>The bundle. It is invalid, and the device has an error, if a command was wrong, if a debug group is still open, or if two uses of something do not go together.</returns>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderbundleencoder-finish</remarks>
    public GpuRenderBundle Finish(GpuRenderBundleDescriptor? descriptor = null)
    {
        string label = descriptor?.Label ?? "";
        string? problem = IsFinished ? $"The {this} was finished before." : FindEndProblem() ?? _stream?.Scope.Resolve("render bundle");
        IsFinished = true;
        if (problem is not null)
        {
            Device.Report(GpuErrorFilter.Validation, $"The {Describe("render bundle", label)} could not be created. {problem}");
            DropStream();
        }

        var bundle = new GpuRenderBundle(this, label, _stream);
        _stream = null;
        Reset();
        return bundle;
    }

    /// <summary>Creates an encoder. If that cannot be, the device has an error, and the encoder is invalid.</summary>
    internal static GpuRenderBundleEncoder Create(GpuDevice device, GpuRenderBundleEncoderDescriptor descriptor)
    {
        foreach (GpuTextureFormat? format in descriptor.ColorFormats.Append(descriptor.DepthStencilFormat))
        {
            if (format is not null)
                device.RequireFormat(format.Value);
        }

        var encoder = new GpuRenderBundleEncoder(device, descriptor);
        string? problem = device.FindProblem(device) ?? RenderTargets.FindProblems(device, descriptor.ColorFormats, descriptor.DepthStencilFormat).FirstOrDefault();
        if (problem is not null)
        {
            device.Report(GpuErrorFilter.Validation, $"The {encoder} could not be created. {problem}");
            encoder.Invalidate($"The {encoder} is invalid. {problem}");
            return encoder;
        }

        encoder.Targets = new RenderTargets(descriptor.ColorFormats, descriptor.DepthStencilFormat, descriptor.SampleCount);
        encoder._stream = device.Resources!.Streams.Rent();
        return encoder;
    }

    private protected override void DropStream()
    {
        if (_stream is not null)
            Device.Resources!.Streams.Return(_stream);
        _stream = null;
    }
}

/// <summary>Commands that draw. Any number of render passes can carry them out, and it costs less than to give them the same commands one by one.</summary>
/// <remarks>This holds on to everything that the commands use.</remarks>
public sealed class GpuRenderBundle : GpuObject
{
    /// <param name="commands">Null if they could not be recorded, and then the bundle is invalid.</param>
    internal GpuRenderBundle(GpuRenderEncoder encoder, string label, CommandStream? commands)
        : base(encoder.Device, label)
    {
        Commands = commands;
        Targets = encoder.Targets;
        IsDepthReadOnly = encoder.IsDepthReadOnly;
        IsStencilReadOnly = encoder.IsStencilReadOnly;
        DrawCount = encoder.DrawCount;
    }

    /// <summary>The commands, and all that they use.</summary>
    internal CommandStream? Commands { get; }

    /// <summary>What it draws to. Null only if it is invalid.</summary>
    internal RenderTargets? Targets { get; }

    /// <summary>Whether it writes no depths.</summary>
    internal bool IsDepthReadOnly { get; }

    /// <summary>Whether it writes no stencil values.</summary>
    internal bool IsStencilReadOnly { get; }

    internal ulong DrawCount { get; }

    internal override bool IsValid => Commands is not null;

    private protected override string Kind => "render bundle";
}
