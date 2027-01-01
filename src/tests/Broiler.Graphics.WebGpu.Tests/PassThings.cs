using System;
using System.Linq;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Makes what the tests of passes work with, in few words.</summary>
internal sealed class PassThings(GpuDevice device)
{
    private const GpuShaderStage All = GpuShaderStage.Vertex | GpuShaderStage.Fragment | GpuShaderStage.Compute, Writers = GpuShaderStage.Fragment | GpuShaderStage.Compute;

    /// <summary>A shader that does nothing, and takes whatever the layout has.</summary>
    public const string Idle = "@compute @workgroup_size(1) fn main() {}";

    /// <summary>A format that a color, a sampled texture and every storage texture can have.</summary>
    public const GpuTextureFormat Any = R32Float;

    // One binding of each kind. Its number comes from its place in the list of a group.

    public static GpuBindGroupLayoutEntry Uniform { get; } = new() { Binding = 0, Visibility = All, Buffer = new() };

    public static GpuBindGroupLayoutEntry DynamicUniform { get; } = new() { Binding = 0, Visibility = All, Buffer = new() { HasDynamicOffset = true } };

    public static GpuBindGroupLayoutEntry Storage { get; } = new() { Binding = 0, Visibility = Writers, Buffer = new() { Type = GpuBufferBindingType.Storage } };

    public static GpuBindGroupLayoutEntry DynamicStorage { get; } = new() { Binding = 0, Visibility = Writers, Buffer = new() { Type = GpuBufferBindingType.Storage, HasDynamicOffset = true } };

    public static GpuBindGroupLayoutEntry StorageRead { get; } = new() { Binding = 0, Visibility = All, Buffer = new() { Type = GpuBufferBindingType.ReadOnlyStorage } };

    public static GpuBindGroupLayoutEntry Sampled { get; } = new() { Binding = 0, Visibility = All, Texture = new() { SampleType = GpuTextureSampleType.UnfilterableFloat } };

    public static GpuBindGroupLayoutEntry SampledDepth { get; } = new() { Binding = 0, Visibility = All, Texture = new() { SampleType = GpuTextureSampleType.Depth } };

    public static GpuBindGroupLayoutEntry SampledStencil { get; } = new() { Binding = 0, Visibility = All, Texture = new() { SampleType = GpuTextureSampleType.Uint } };

    public static GpuBindGroupLayoutEntry TextureRead { get; } = new() { Binding = 0, Visibility = All, StorageTexture = new() { Format = Any, Access = GpuStorageTextureAccess.ReadOnly } };

    public static GpuBindGroupLayoutEntry TextureWrite { get; } = new() { Binding = 0, Visibility = Writers, StorageTexture = new() { Format = Any, Access = GpuStorageTextureAccess.WriteOnly } };

    public static GpuBindGroupLayoutEntry TextureReadWrite { get; } = new() { Binding = 0, Visibility = Writers, StorageTexture = new() { Format = Any, Access = GpuStorageTextureAccess.ReadWrite } };

    /// <summary>A buffer with 1024 bytes that can be used for everything that a pass does with one, and for copies.</summary>
    public GpuBuffer Buffer(
        string label,
        GpuBufferUsage usage = GpuBufferUsage.CopySrc | GpuBufferUsage.CopyDst | GpuBufferUsage.Index | GpuBufferUsage.Vertex | GpuBufferUsage.Uniform | GpuBufferUsage.Storage | GpuBufferUsage.Indirect,
        ulong size = 1024) =>
        device.CreateBuffer(new() { Label = label, Size = size, Usage = usage });

    /// <summary>A texture that can be used for everything that its format allows.</summary>
    public GpuTexture Texture(
        string label, GpuTextureFormat format = Any, uint width = 16, uint height = 16, uint layers = 1, uint levels = 1, uint samples = 1, GpuTextureDimension dimension = GpuTextureDimension.D2, GpuTextureUsage? usage = null) =>
        device.CreateTexture(new()
        {
            Label = label,
            Size = new(width, height, layers),
            MipLevelCount = levels,
            SampleCount = samples,
            Dimension = dimension,
            Format = format,
            Usage = usage ?? (GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst | GpuTextureUsage.TextureBinding | GpuTextureUsage.RenderAttachment | (format == Any && samples == 1 ? GpuTextureUsage.StorageBinding : 0)),
        });

    /// <summary>One mip level and one layer of a texture, or something else of it.</summary>
    public static GpuTextureView View(GpuTexture texture, uint level = 0, uint layer = 0, uint levels = 1, uint layers = 1, GpuTextureAspect aspect = GpuTextureAspect.All) => texture.CreateView(new()
    {
        Label = $"view of {texture.Label}",
        Dimension = texture.Dimension == GpuTextureDimension.D3 ? GpuTextureViewDimension.D3 : layers == 1 ? GpuTextureViewDimension.D2 : GpuTextureViewDimension.D2Array,
        Aspect = aspect,
        BaseMipLevel = level,
        MipLevelCount = levels,
        BaseArrayLayer = layer,
        ArrayLayerCount = layers,
    });

    public GpuBindGroupLayout Layout(params GpuBindGroupLayoutEntry[] entries) =>
        device.CreateBindGroupLayout(new() { Label = "layout", Entries = [.. entries.Index().Select(static entry => entry.Item with { Binding = (uint)entry.Index })] });

    /// <summary>A bind group, and a layout for it alone.</summary>
    public GpuBindGroup Group(string label, params (GpuBindGroupLayoutEntry Entry, GpuBindingResource Resource)[] bindings) =>
        Group(label, Layout([.. bindings.Select(static binding => binding.Entry)]), [.. bindings.Select(static binding => binding.Resource)]);

    public GpuBindGroup Group(string label, GpuBindGroupLayout layout, params GpuBindingResource[] resources) =>
        device.CreateBindGroup(new() { Label = label, Layout = layout, Entries = [.. resources.Index().Select(static resource => new GpuBindGroupEntry((uint)resource.Index, resource.Item))] });

    public GpuPipelineLayout PipelineLayout(params GpuBindGroupLayout?[] groups) => device.CreatePipelineLayout(new() { BindGroupLayouts = groups });

    public GpuPipelineLayout PipelineLayout(uint immediateSize, params GpuBindGroupLayout?[] groups) => device.CreatePipelineLayout(new() { BindGroupLayouts = groups, ImmediateSize = immediateSize });

    public GpuShaderModule Module(string code) => device.CreateShaderModule(new() { Code = code });

    /// <summary>A compute pipeline that takes some bind groups, and does nothing with them.</summary>
    public GpuComputePipeline Compute(string label, params GpuBindGroup?[] groups) => Compute(label, PipelineLayout([.. groups.Select(static group => group?.Layout)]));

    /// <param name="layout">Null if the shader is to say it.</param>
    public GpuComputePipeline Compute(string label, GpuPipelineLayout? layout, string code = Idle) =>
        device.CreateComputePipeline(new() { Label = label, Layout = layout, Compute = new() { Module = Module(code) } });

    /// <summary>A render pipeline that takes some bind groups, and does nothing with them. It draws to one color of the format <see cref="Any"/>.</summary>
    public GpuRenderPipeline Render(string label, params GpuBindGroup?[] groups) => Render(label, PipelineLayout([.. groups.Select(static group => group?.Layout)]));

    /// <param name="layout">Null if the shaders are to say it.</param>
    /// <param name="targets">The formats of the colors. Nothing is written to them.</param>
    public GpuRenderPipeline Render(
        string label,
        GpuPipelineLayout? layout,
        GpuVertexBufferLayout?[]? buffers = null,
        GpuTextureFormat?[]? targets = null,
        GpuDepthStencilState? depthStencil = null,
        GpuPrimitiveState? primitive = null,
        uint samples = 1,
        string code = "@vertex fn v() -> @builtin(position) vec4f { return vec4f(); } @fragment fn f() {}") =>
        device.CreateRenderPipeline(new()
        {
            Label = label,
            Layout = layout,
            Vertex = new() { Module = Module(code), Buffers = buffers ?? [] },
            Primitive = primitive ?? new(),
            DepthStencil = depthStencil,
            Multisample = new() { Count = samples },
            Fragment = new()
            {
                Module = Module(code),
                Targets = [.. (targets ?? [Any]).Select(static format => format is null ? null : new GpuColorTargetState { Format = format.Value, WriteMask = GpuColorWrite.None })],
            },
        });

    /// <summary>Something to draw to. It is cleared first, unless the test says otherwise.</summary>
    public static GpuRenderPassColorAttachment Color(GpuTextureView view, GpuLoadOp load = GpuLoadOp.Clear, GpuStoreOp store = GpuStoreOp.Store, uint? slice = null, GpuTextureView? resolve = null) =>
        new() { View = view, DepthSlice = slice, ResolveTarget = resolve, LoadOp = load, StoreOp = store };

    /// <summary>A vertex buffer with a number of bytes for each vertex or instance, of which the last ones are an attribute with 4 bytes.</summary>
    public static GpuVertexBufferLayout Vertices(ulong stride, GpuVertexStepMode stepMode = GpuVertexStepMode.Vertex, uint location = 0) =>
        new() { ArrayStride = stride, StepMode = stepMode, Attributes = [new(GpuVertexFormat.Float32, stride - 4, location)] };

    public GpuQuerySet Queries(string label, GpuQueryType type = GpuQueryType.Occlusion, uint count = 4) => device.CreateQuerySet(new() { Label = label, Type = type, Count = count });

    /// <summary>Creates something that cannot be, and does not mind the error.</summary>
    public T Broken<T>(Func<PassThings, T> create)
        where T : GpuObject
    {
        T? thing = null;
        Check.True(ErrorOf(device, () => thing = create(this)) is not null && !thing!.IsValid, "There is something wrong with it.");
        return thing!;
    }

    public GpuCommandEncoder Encoder() => device.CreateCommandEncoder(new() { Label = "e" });

    /// <summary>Records something, and gives it to the queue. Nothing is wrong with it.</summary>
    /// <returns>What the backend got, as text.</returns>
    public string Run(FakeDevice backend, Action<GpuCommandEncoder> record)
    {
        backend.Dumps = [];
        Check.Equal(null, ErrorOf(device, () =>
        {
            GpuCommandEncoder encoder = Encoder();
            record(encoder);
            device.Queue.Submit(encoder.Finish(new() { Label = "c" }));
        }), "What is wrong with these commands");
        backend.Finish(backend.Submitted);
        return string.Concat(backend.Dumps);
    }

    /// <summary>Records something, and has the encoder finished.</summary>
    /// <returns>What the device says then. Null if nothing is wrong.</returns>
    public string? FindProblem(Action<GpuCommandEncoder> record)
    {
        GpuCommandEncoder encoder = Encoder();
        Check.Equal(null, ErrorOf(device, () => record(encoder)), "What the device says before the encoder is finished");
        return ErrorOf(device, () => encoder.Finish(new() { Label = "c" }));
    }
}
