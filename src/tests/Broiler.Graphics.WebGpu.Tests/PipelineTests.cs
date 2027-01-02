using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl.Ir;
using static Broiler.Graphics.WebGpu.GpuShaderStage;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What both kinds of pipelines have in common: their shaders, their layouts, and how they are created.</summary>
internal static class PipelineTests
{
    private const string Idle = "@compute @workgroup_size(1) fn main() { }";

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a compute pipeline has the layout that it was given", ComputePipelineIsAsDescribed));
        tests.Add(("a pipeline finds its shader by name, or as the only one that there is for the stage", EntryPointsAreFound));
        tests.Add(("each rule for what a shader needs from a layout can be broken alone, and what comes nearest to that is right", LayoutsFitShaders));
        tests.Add(("a binding takes what is the same to a shader, and nothing else", KindsOfBindingsFit));
        tests.Add(("without a layout, a pipeline has one with what its shaders use, and nothing else", DefaultLayoutsHaveWhatIsUsed));
        tests.Add(("two stages can share a binding if they use it in the same way", StagesShareBindings));
        tests.Add(("the device limits a layout that is left to the shaders as it does any other", DefaultLayoutsHaveLimits));
        tests.Add(("a layout that was left to the shaders fits no other pipeline", DefaultLayoutsBelongToOnePipeline));
        tests.Add(("a pipeline gives out its layouts, and each time another object", LayoutsAreGivenOut));
        tests.Add(("a layout that is given out stays, even if the pipeline goes", LayoutsThatAreGivenOutStay));
        tests.Add(("what is wrong with the constants of a pipeline has a place in the shader", ConstantsAreChecked));
        tests.Add(("a backend gets what each shader does, with the constants of the pipeline in it", BackendsGetCode));
        tests.Add(("a pipeline is created on another thread, while the page goes on", PipelinesAreMadeAside));
        tests.Add(("several threads create pipelines at the same time", PipelinesAreMadeTogether));
        tests.Add(("what keeps a pipeline from being created aside only its task tells", FailuresAsideAreNoErrors));
        tests.Add(("if the device ends in the meantime, the pipeline is invalid, and all goes back after that", DevicesEndMeanwhile));
        tests.Add(("if the instance ends in the meantime, it waits for the other threads", InstancesEndMeanwhile));
        tests.Add(("if there is no memory, whatever nobody needs makes room for a pipeline", PipelinesGetASecondTry));
        tests.Add(("on a lost device, a pipeline is invalid, and nobody says why", LostDevicesMakeNone));
        tests.Add(("the test backend notices pipelines that no backend could create", TestBackendNoticesMistakes));
    }

    private static GpuShaderModule Module(GpuDevice device, string code) => device.CreateShaderModule(new GpuShaderModuleDescriptor { Label = "m", Code = code });

    /// <summary>A module with a compute shader that does no more than use some things.</summary>
    private static string Use(string declarations, params ReadOnlySpan<string> names) => $"{declarations} @compute @workgroup_size(1) fn main() {{ {string.Concat(names.ToArray().Select(static name => $"_ = {name}; "))}}}";

    private static GpuComputePipelineDescriptor Describe(GpuDevice device, string code, GpuPipelineLayout? layout = null, string? entry = null, params (string Key, double Value)[] constants) =>
        new() { Label = "c", Layout = layout, Compute = new() { Module = Module(device, code), EntryPoint = entry, Constants = constants.ToDictionary(static one => one.Key, static one => one.Value) } };

    private static GpuPipelineLayout Layout(GpuDevice device, uint immediateSize, params GpuBindGroupLayoutEntry[]?[] groups) => device.CreatePipelineLayout(new GpuPipelineLayoutDescriptor
    {
        Label = "p",
        BindGroupLayouts = [.. groups.Select(entries => entries is null ? null : device.CreateBindGroupLayout(new GpuBindGroupLayoutDescriptor { Label = "l", Entries = entries }))],
        ImmediateSize = immediateSize,
    });

    private static GpuBindGroupLayoutEntry Entry(uint binding, GpuShaderStage stages = Compute) => new() { Binding = binding, Visibility = stages };

    private static GpuBindGroupLayoutEntry Buffer(uint binding, GpuBufferBindingType type = GpuBufferBindingType.Uniform, ulong least = 0, GpuShaderStage stages = Compute) =>
        Entry(binding, stages) with { Buffer = new() { Type = type, MinBindingSize = least } };

    private static GpuBindGroupLayoutEntry Sampler(uint binding, GpuSamplerBindingType type = GpuSamplerBindingType.Filtering, GpuShaderStage stages = Compute) => Entry(binding, stages) with { Sampler = new() { Type = type } };

    private static GpuBindGroupLayoutEntry Texture(
        uint binding, GpuTextureSampleType type = GpuTextureSampleType.Float, GpuTextureViewDimension dimension = GpuTextureViewDimension.D2, bool isMultisampled = false, GpuShaderStage stages = Compute) =>
        Entry(binding, stages) with { Texture = new() { SampleType = type, ViewDimension = dimension, Multisampled = isMultisampled } };

    private static GpuBindGroupLayoutEntry Storage(
        uint binding, GpuTextureFormat format = GpuTextureFormat.R32Float, GpuStorageTextureAccess access = GpuStorageTextureAccess.WriteOnly, GpuTextureViewDimension dimension = GpuTextureViewDimension.D2, GpuShaderStage stages = Compute) =>
        Entry(binding, stages) with { StorageTexture = new() { Format = format, Access = access, ViewDimension = dimension } };

    private static void ComputePipelineIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuPipelineLayout layout = Layout(device, 16, null, [Buffer(3)]);
            GpuComputePipeline pipeline = device.CreateComputePipeline(Describe(device, Use("@group(1) @binding(3) var<uniform> u : vec4f;", "u"), layout));
            Check.True(pipeline.IsValid && pipeline.Device == device && pipeline.Layout == layout && pipeline.Label == "c", "It is valid, and as described.");
            Check.Equal("compute pipeline \"c\"", $"{pipeline}", "What it is called");
            var plan = (ComputePipelinePlan)backend.Asked[^1].Plan;
            Check.Equal((layout.Entry!.Resource, "c", "main"), ((IDisposable)plan.Layout, backend.Asked[^1].Label, plan.Shader.EntryPoint.Name), "What the backend was asked for");
            Check.True(backend.PipelineMakers.Single() == Thread.CurrentThread, "It was created right there.");

            // A layout may have more than the shader uses.
            Check.Equal(null, ErrorOf(device, () => device.CreateComputePipeline(Describe(device, Idle, layout))), "What is wrong with a shader that uses nothing of its layout");
            Check.Throws<ArgumentNullException>(() => device.CreateComputePipeline(null!), "No descriptor");
            Check.Throws<ArgumentNullException>(() => device.CreateComputePipelineAsync(null!), "No descriptor for one that is created aside");

            // What it was made from has to be of the same device, and valid.
            var (elsewhere, stranger, _) = OpenDevice();
            using (elsewhere)
            {
                GpuPipelineLayout? invalid = null;
                ErrorOf(device, () => invalid = Layout(device, 6));
                foreach ((string problem, GpuPipelineLayout? wrong, GpuShaderModule module) in new[]
                {
                    ("The pipeline layout \"p\" belongs to another device.", Layout(stranger, 16, null, [Buffer(3)]), Module(device, Idle)),
                    ("The pipeline layout \"p\" is invalid.", invalid, Module(device, Idle)),
                    ("The shader module \"m\" belongs to another device.", layout, Module(stranger, Idle)),
                    ("The shader module \"m\" belongs to another device.", null, Module(stranger, Idle)),
                })
                {
                    GpuComputePipeline? made = null;
                    int asked = backend.Asked.Count;
                    Check.Equal($"The compute pipeline \"c\" could not be created. {problem}", ErrorOf(device, () => made = device.CreateComputePipeline(new() { Label = "c", Layout = wrong, Compute = new() { Module = module } })), "What the device says");
                    Check.Equal((false, asked), (made!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
                }
            }
        }

        AssertClean(backend);
    }

    private static void EntryPointsAreFound()
    {
        const string one = "@compute @workgroup_size(1) fn a() { } @vertex fn b() -> @builtin(position) vec4f { return vec4f(); }", two = one + " @compute @workgroup_size(1) fn été() { } @fragment fn f() { }";
        const string vertex = "@vertex fn b() -> @builtin(position) vec4f { return vec4f(); }";
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            foreach ((string code, string? name, string? problem) in new[]
            {
                (one, null, null),
                (one, "a", null),
                (two, "a", null),
                (two, "été", null),
                (one, "b", "The shader module \"m\" has no entry point 'b' for the stage Compute."),
                (one, "", "The shader module \"m\" has no entry point '' for the stage Compute."),
                (one, "A", "The shader module \"m\" has no entry point 'A' for the stage Compute."),
                (one, "a\0", "The shader module \"m\" has no entry point 'a\0' for the stage Compute."),
                // The same letters for people, and others for WGSL.
                (two, "e\u0301te\u0301", "The shader module \"m\" has no entry point 'e\u0301te\u0301' for the stage Compute."),
                (two, null, "The shader module \"m\" has 2 entry points for the stage Compute, so the pipeline has to name one of them."),
                (vertex, null, "The shader module \"m\" has 0 entry points for the stage Compute."),
                ("nonsense", "a", "The shader module \"m\" is invalid."),
            })
            {
                GpuComputePipelineDescriptor? descriptor = null;
                ErrorOf(device, () => descriptor = Describe(device, code, null, name));
                Check.Equal(problem is null ? null : $"The compute pipeline \"c\" could not be created. {problem}", ErrorOf(device, () => device.CreateComputePipeline(descriptor!)), $"What the device says of {name ?? "nothing"} in {code}");
            }

            // The other stages look for their own.
            GpuShaderModule all = Module(device, two);
            var target = new GpuColorTargetState { Format = GpuTextureFormat.Rgba8Unorm, WriteMask = GpuColorWrite.None };
            Check.Equal(null, ErrorOf(device, () => device.CreateRenderPipeline(new() { Vertex = new() { Module = all }, Fragment = new() { Module = all, Targets = [target] } })), "What is wrong with a render pipeline that finds both of its shaders");
            Check.Equal(
                "The render pipeline without a label could not be created. The shader module \"m\" has no entry point 'b' for the stage Fragment.",
                ErrorOf(device, () => device.CreateRenderPipeline(new() { Vertex = new() { Module = all }, Fragment = new() { Module = all, EntryPoint = "b", Targets = [target] } })),
                "What the device says of a shader for another stage");
        }

        AssertClean(backend);
    }

    /// <summary>A rule for what a shader needs from the layout of its pipeline.</summary>
    /// <param name="Problem">What is wrong.</param>
    /// <param name="Code">The shader.</param>
    /// <param name="Wrong">The bindings of group 1 in a layout that breaks this rule and no other.</param>
    /// <param name="Right">The bindings of some that differ only a little, and are right.</param>
    private sealed record LayoutRule(string Problem, string Code, GpuBindGroupLayoutEntry[]? Wrong, params GpuBindGroupLayoutEntry[][] Right);

    private static void LayoutsFitShaders()
    {
        const GpuTextureSampleType Unfilterable = GpuTextureSampleType.UnfilterableFloat, Depth = GpuTextureSampleType.Depth;
        const GpuSamplerBindingType NonFiltering = GpuSamplerBindingType.NonFiltering, Comparison = GpuSamplerBindingType.Comparison;
        const GpuStorageTextureAccess ReadWrite = GpuStorageTextureAccess.ReadWrite;
        string uniform = Use("@group(1) @binding(2) var<uniform> u : vec4f;", "u"), array = Use("@group(1) @binding(2) var<storage> u : array<vec4f>;", "&u"), texture = Use("@group(1) @binding(2) var t : texture_2d<f32>;", "t");
        string storage = Use("@group(1) @binding(2) var t : texture_storage_2d<r32float, write>;", "t");
        const string sampled = "@group(1) @binding(2) var t : texture_2d<f32>; @group(1) @binding(3) var s : sampler; ";
        const string depth = "@group(1) @binding(2) var t : texture_depth_2d; @group(1) @binding(3) var s : sampler; @group(1) @binding(4) var c : sampler_comparison; ";
        string filter(string kind) => $"The shader reads 't' with the sampler 's', which the layout lets filter. That takes a texture with the sample type Float, or a sampler of the type NonFiltering, and the sample type is {kind}.";
        LayoutRule[] rules =
        [
            new("The shader has 'u' in binding 2 of group 1, and the layout of the pipeline has nothing there.", uniform, [Buffer(1), Buffer(3)], [Buffer(1), Buffer(2)]),
            new("The shader has 'u' in binding 2 of group 1, and the layout of the pipeline has nothing there.", uniform, null, [Buffer(2)]),
            new("The shader has 'u' in binding 2 of group 1, and the layout does not let the stage Compute see that.", uniform, [Buffer(2, stages: Vertex | Fragment)], [Buffer(2, stages: Vertex | Fragment | Compute)]),

            new("'u' is a buffer, and binding 2 of group 1 takes a sampler.", uniform, [Sampler(2)], [Buffer(2)]),
            new("'t' is a texture, and binding 2 of group 1 takes a storage texture.", texture, [Storage(2)], [Texture(2)]),
            new("'t' is a storage texture, and binding 2 of group 1 takes a texture.", storage, [Texture(2)], [Storage(2)]),
            new("'t' is an external texture, and binding 2 of group 1 takes a texture.", Use("@group(1) @binding(2) var t : texture_external;", "t"), [Texture(2)], [Entry(2) with { ExternalTexture = new() }]),
            new("'t' is a texture, and binding 2 of group 1 takes an external texture.", texture, [Entry(2) with { ExternalTexture = new() }], [Texture(2)]),

            new("'u' is a buffer of the type Uniform, and binding 2 of group 1 takes ReadOnlyStorage.", uniform, [Buffer(2, GpuBufferBindingType.ReadOnlyStorage)], [Buffer(2)]),
            new("'u' needs 16 bytes, and binding 2 of group 1 takes buffers with 12.", uniform, [Buffer(2, least: 12)], [Buffer(2, least: 16)], [Buffer(2, least: 20)], [Buffer(2, least: 0)]),
            new("'u' needs 16 bytes, and binding 2 of group 1 takes buffers with 15.", array, [Buffer(2, GpuBufferBindingType.ReadOnlyStorage, 15)], [Buffer(2, GpuBufferBindingType.ReadOnlyStorage, 16)]),

            new("'s' is a sampler that does not compare, and binding 2 of group 1 takes the type Comparison.", Use("@group(1) @binding(2) var s : sampler;", "s"), [Sampler(2, Comparison)], [Sampler(2)], [Sampler(2, NonFiltering)]),
            new("'s' is a sampler that compares, and binding 2 of group 1 takes the type NonFiltering.", Use("@group(1) @binding(2) var s : sampler_comparison;", "s"), [Sampler(2, NonFiltering)], [Sampler(2, Comparison)]),

            new("'t' is a texture of the dimension D2, and binding 2 of group 1 takes D2Array.", texture, [Texture(2, dimension: GpuTextureViewDimension.D2Array)], [Texture(2)]),
            new("'t' is a texture with one sample of each texel, and binding 2 of group 1 takes one with several.", texture, [Texture(2, Unfilterable, isMultisampled: true)], [Texture(2, Unfilterable)]),
            new("'t' is a texture with several samples of each texel, and binding 2 of group 1 takes one with one.", Use("@group(1) @binding(2) var t : texture_multisampled_2d<f32>;", "t"), [Texture(2, Unfilterable)], [Texture(2, Unfilterable, isMultisampled: true)]),
            new("'t' is a texture with the sample type Float or UnfilterableFloat, and binding 2 of group 1 takes Sint.", texture, [Texture(2, GpuTextureSampleType.Sint)], [Texture(2)], [Texture(2, Unfilterable)]),
            new("'t' is a texture with the sample type Float or UnfilterableFloat, and binding 2 of group 1 takes Depth.", texture, [Texture(2, Depth)], [Texture(2)]),
            new("'t' is a texture with the sample type Depth, and binding 2 of group 1 takes UnfilterableFloat.", Use("@group(1) @binding(2) var t : texture_depth_2d;", "t"), [Texture(2, Unfilterable)], [Texture(2, Depth)]),
            new("'t' is a texture with the sample type Uint, and binding 2 of group 1 takes Float.", Use("@group(1) @binding(2) var t : texture_2d<u32>;", "t"), [Texture(2)], [Texture(2, GpuTextureSampleType.Uint)]),

            new("'t' is a storage texture of the dimension D2, and binding 2 of group 1 takes D3.", storage, [Storage(2, dimension: GpuTextureViewDimension.D3)], [Storage(2)]),
            new("'t' is a storage texture with the format R32Float, and binding 2 of group 1 takes R32Uint.", storage, [Storage(2, GpuTextureFormat.R32Uint)], [Storage(2)]),
            new("'t' is a storage texture with the access WriteOnly, and binding 2 of group 1 takes ReadOnly.", storage, [Storage(2, access: GpuStorageTextureAccess.ReadOnly)], [Storage(2)], [Storage(2, access: ReadWrite)]),
            new("'t' is a storage texture with the access ReadOnly, and binding 2 of group 1 takes ReadWrite.", Use("@group(1) @binding(2) var t : texture_storage_2d<r32float, read>;", "t"), [Storage(2, access: ReadWrite)], [Storage(2, access: GpuStorageTextureAccess.ReadOnly)]),
            new("'t' is a storage texture with the access ReadWrite, and binding 2 of group 1 takes WriteOnly.", Use("@group(1) @binding(2) var t : texture_storage_2d<r32float, read_write>;", "t"), [Storage(2)], [Storage(2, access: ReadWrite)]),

            new(filter("UnfilterableFloat"), Use(sampled, "textureSampleLevel(t, s, vec2f(), 0)"), [Texture(2, Unfilterable), Sampler(3)], [Texture(2), Sampler(3)], [Texture(2, Unfilterable), Sampler(3, NonFiltering)], [Texture(2), Sampler(3, NonFiltering)]),
            new(filter("Depth"), Use(depth, "textureSampleLevel(t, s, vec2f(), 0)"), [Texture(2, Depth), Sampler(3)], [Texture(2, Depth), Sampler(3, NonFiltering)]),
            // It is enough if a function does so that the shader calls. What it only names does not count, and neither does a sampler that compares.
            new(
                filter("UnfilterableFloat"), $"{sampled} fn read(one : texture_2d<f32>, other : sampler) -> vec4f {{ return textureGather(1, one, other, vec2f()); }} {Use("", "read(t, s)")}",
                [Texture(2, Unfilterable), Sampler(3)], [Texture(2), Sampler(3)]),
            new("The shader has 't' in binding 2 of group 1, and the layout of the pipeline has nothing there.", Use(sampled, "t", "s"), [Sampler(3)], [Texture(2, Unfilterable), Sampler(3)]),
            new("The shader has 't' in binding 2 of group 1, and the layout of the pipeline has nothing there.", Use(depth, "textureSampleCompareLevel(t, c, vec2f(), 0)"), [Sampler(4, Comparison)], [Texture(2, Depth), Sampler(4, Comparison)]),
        ];

        foreach (LayoutRule rule in rules)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                GpuComputePipelineDescriptor wrong = Describe(device, rule.Code, Layout(device, 0, null, rule.Wrong));
                Check.Equal(rule.Problem, FindProblems(device, wrong), "All that is wrong");
                Check.Equal($"The compute pipeline \"c\" could not be created. {rule.Problem}", ErrorOf(device, () => device.CreateComputePipeline(wrong)), "What the device says");
                foreach (GpuBindGroupLayoutEntry[] right in rule.Right)
                    Check.Equal(null, ErrorOf(device, () => device.CreateComputePipeline(Describe(device, rule.Code, Layout(device, 0, null, right)))), $"What is wrong with the counterpart to \"{rule.Problem}\"");
            }

            AssertClean(backend);
        }

        // Immediate data need no binding, but room.
        var (other, last, books) = OpenDevice();
        using (other)
        {
            string code = Use("struct s { a : vec3f, b : f16 } var<immediate> i : s;".Replace("f16", "u32"), "i.b");
            Check.Equal("The shader for the stage Compute has 16 bytes of immediate data, and the layout of the pipeline 12.", FindProblems(last, Describe(last, code, Layout(last, 12))), "What is wrong with too little immediate data");
            Check.Equal(null, ErrorOf(last, () => last.CreateComputePipeline(Describe(last, code, Layout(last, 16)))), "What is wrong with enough of them");
            Check.Equal(null, ErrorOf(last, () => last.CreateComputePipeline(Describe(last, Use("var<immediate> i : u32;"), Layout(last, 0)))), "What is wrong with some that the shader does not use");

            // There may be a group, but not this one.
            Check.Equal("The shader has 'u' in binding 2 of group 1, and the layout of the pipeline has nothing there.", FindProblems(last, Describe(last, uniform, Layout(last, 0, [Buffer(2)]))), "What is wrong with a group behind the last one");
        }

        AssertClean(books);
    }

    /// <summary>All that a shader needs from its layout and does not find there.</summary>
    private static string FindProblems(GpuDevice device, GpuComputePipelineDescriptor descriptor)
    {
        PipelineDraft<ComputePipelinePlan> draft = GpuPipeline.Begin<ComputePipelinePlan>(device, descriptor, (Compute, descriptor.Compute));
        return draft.Failure?.Message ?? string.Join(" ", draft.Stages[0].FindProblems(draft.Layout!));
    }

    /// <summary>Everything that a binding can be for, with what a shader has for it.</summary>
    private static IEnumerable<(GpuBindGroupLayoutEntry Entry, string Declaration)> GetKinds()
    {
        yield return (Buffer(0), "var<uniform> x : vec4u");
        yield return (Buffer(0, GpuBufferBindingType.ReadOnlyStorage), "var<storage> x : vec4u");
        yield return (Buffer(0, GpuBufferBindingType.Storage), "var<storage, read_write> x : vec4u");
        foreach ((GpuSamplerBindingType type, string name) in new[] { (GpuSamplerBindingType.Filtering, "sampler"), (GpuSamplerBindingType.NonFiltering, "sampler"), (GpuSamplerBindingType.Comparison, "sampler_comparison") })
            yield return (Sampler(0, type), $"var x : {name}");
        yield return (Entry(0) with { ExternalTexture = new() }, "var x : texture_external");

        foreach ((GpuTextureViewDimension dimension, string name) in new[]
        {
            (GpuTextureViewDimension.D1, "1d"), (GpuTextureViewDimension.D2, "2d"), (GpuTextureViewDimension.D2Array, "2d_array"),
            (GpuTextureViewDimension.Cube, "cube"), (GpuTextureViewDimension.CubeArray, "cube_array"), (GpuTextureViewDimension.D3, "3d"),
        })
        {
            foreach ((GpuTextureSampleType type, string scalar) in new[] { (GpuTextureSampleType.Float, "f32"), (GpuTextureSampleType.UnfilterableFloat, "f32"), (GpuTextureSampleType.Sint, "i32"), (GpuTextureSampleType.Uint, "u32") })
            {
                yield return (Texture(0, type, dimension), $"var x : texture_{name}<{scalar}>");
                if (dimension == GpuTextureViewDimension.D2 && type != GpuTextureSampleType.Float)
                    yield return (Texture(0, type, isMultisampled: true), $"var x : texture_multisampled_2d<{scalar}>");
            }

            if (dimension is not (GpuTextureViewDimension.D1 or GpuTextureViewDimension.D3))
                yield return (Texture(0, GpuTextureSampleType.Depth, dimension), $"var x : texture_depth_{name}");
            if (dimension == GpuTextureViewDimension.D2)
                yield return (Texture(0, GpuTextureSampleType.Depth, isMultisampled: true), "var x : texture_depth_multisampled_2d");
            if (dimension is GpuTextureViewDimension.Cube or GpuTextureViewDimension.CubeArray)
                continue;
            foreach (GpuTextureFormat format in new[] { GpuTextureFormat.R32Float, GpuTextureFormat.R32Uint })
            {
                foreach ((GpuStorageTextureAccess access, string mode) in new[] { (GpuStorageTextureAccess.ReadOnly, "read"), (GpuStorageTextureAccess.WriteOnly, "write"), (GpuStorageTextureAccess.ReadWrite, "read_write") })
                    yield return (Storage(0, format, access, dimension), $"var x : texture_storage_{name}<{format.ToString().ToLowerInvariant()}, {mode}>");
            }
        }
    }

    private static void KindsOfBindingsFit()
    {
        (GpuBindGroupLayoutEntry Entry, string Declaration)[] kinds = [.. GetKinds()];
        Check.Equal(63, kinds.Length, "Kinds of bindings");
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuPipelineLayout[] layouts = [.. kinds.Select(kind => Layout(device, 0, [kind.Entry]))];
            int fitting = 0;
            foreach ((_, string declaration) in kinds)
            {
                GpuShaderModule module = Module(device, Use($"@group(0) @binding(0) {declaration};", "x"));
                foreach ((GpuPipelineLayout layout, (GpuBindGroupLayoutEntry entry, string own)) in layouts.Zip(kinds))
                {
                    // A shader that only writes to a storage texture does not mind if it could read it too. In all other cases, both have to be written in the same way.
                    bool fits = own == declaration || own.Replace("read_write>", "write>") == declaration;
                    fitting += fits ? 1 : 0;
                    Check.Equal(fits, FindProblems(device, new() { Layout = layout, Compute = new() { Module = module } }).Length == 0, $"Whether '{declaration}' fits into {entry}");
                }
            }

            // Floats go by two sample types, and samplers that do not compare by two kinds. Each of these pairs fits four times.
            Check.Equal(63 + (2 * 7) + 8, fitting, "Pairs that fit");
        }

        AssertClean(backend);
    }

    private static void DefaultLayoutsHaveWhatIsUsed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // One of each kind is what it says, and the smallest size of a buffer comes along.
            foreach ((GpuBindGroupLayoutEntry entry, string declaration) in GetKinds())
            {
                GpuBindGroupLayoutEntry expected = entry switch
                {
                    { Buffer: { } buffer } => entry with { Buffer = buffer with { MinBindingSize = 16 } },
                    { Sampler.Type: GpuSamplerBindingType.NonFiltering } => entry with { Sampler = new() },
                    // No sampler reads it, so it need not be one that can be filtered.
                    { Texture: { SampleType: GpuTextureSampleType.Float } texture } => entry with { Texture = texture with { SampleType = GpuTextureSampleType.UnfilterableFloat } },
                    _ => entry,
                };
                AssertLayout(Use($"@group(0) @binding(0) {declaration};", "x"), 0, [expected]);
            }

            AssertLayout(Idle, 0);
            AssertLayout("@group(0) @binding(0) var<uniform> unused : f32; " + Idle, 0);
            AssertLayout(Use("@group(2) @binding(7) var<uniform> a : mat3x3f; @group(0) @binding(999) var<storage> b : array<vec3f>; @group(2) @binding(1) var<storage, read_write> c : f32;", "a", "b[0]", "c"), 0,
                [Buffer(999, GpuBufferBindingType.ReadOnlyStorage, 16)], [], [Buffer(1, GpuBufferBindingType.Storage, 4), Buffer(7, least: 48)]);
            AssertLayout(Use("struct s { a : vec3f, b : f32, c : f32 } var<immediate> i : s;", "i.a"), 32);

            // A texture that is read with a sampler can be filtered, wherever that happens. Only depths cannot.
            const string things = "@group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var s : sampler; @group(0) @binding(2) var other : texture_2d<f32>; fn read(one : sampler) -> vec4f { return textureSampleLevel(t, one, vec2f(), 0); }";
            AssertLayout(Use(things, "read(s)", "textureLoad(other, vec2u(), 0)"), 0, [Texture(0), Sampler(1), Texture(2, GpuTextureSampleType.UnfilterableFloat)]);
            AssertLayout(Use("@group(0) @binding(0) var t : texture_depth_2d; @group(0) @binding(1) var s : sampler_comparison;", "textureSampleCompareLevel(t, s, vec2f(), 0)"), 0, [Texture(0, GpuTextureSampleType.Depth), Sampler(1, GpuSamplerBindingType.Comparison)]);
            AssertLayout(Use("@group(0) @binding(0) var t : texture_external; @group(0) @binding(1) var s : sampler;", "textureSampleBaseClampToEdge(t, s, vec2f())"), 0, [Entry(0) with { ExternalTexture = new() }, Sampler(1)]);
        }

        AssertClean(backend);

        void AssertLayout(string code, uint immediateSize, params GpuBindGroupLayoutEntry[][] groups)
        {
            GpuComputePipeline? pipeline = null;
            Check.Equal(null, ErrorOf(device, () => pipeline = device.CreateComputePipeline(Describe(device, code))), $"What is wrong with {code}");
            Check.Equal((groups.Length, immediateSize), (pipeline!.Layout!.Groups.Count, pipeline.Layout.ImmediateSize), $"The groups and the immediate data of {code}");
            for (uint i = 0; i < device.Limits.MaxBindGroups; i++)
            {
                Check.Equal(
                    string.Join('\n', (object[])(i < groups.Length ? groups[i] : [])), string.Join('\n', pipeline.GetBindGroupLayout(i).Entries), $"The bindings of group {i} in {code}");
            }
        }
    }

    private static void StagesShareBindings()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            const GpuShaderStage both = Vertex | Fragment;
            string intro(string problem) => $"Two shaders use the same binding, and not in the same way. For the stage Fragment, {problem}";
            foreach ((string vertex, string fragment, GpuBindGroupLayoutEntry[] entries, string? problem) in new (string, string, GpuBindGroupLayoutEntry[], string?)[]
            {
                ("var<uniform> x : vec4f", "var<uniform> y : f32", [Buffer(0, least: 16, stages: both)], null),
                ("var<uniform> x : f32", "var<uniform> y : vec4f", [Buffer(0, least: 16, stages: both)], null),
                ("var<storage> x : array<f32>", "var<storage> y : array<vec2f>", [Buffer(0, GpuBufferBindingType.ReadOnlyStorage, 8, both)], null),
                ("var x : sampler", "var y : sampler", [Sampler(0, stages: both)], null),
                ("var x : texture_cube<i32>", "var y : texture_cube<i32>", [Texture(0, GpuTextureSampleType.Sint, GpuTextureViewDimension.Cube, stages: both)], null),
                ("var x : texture_storage_2d<r32uint, read>", "var y : texture_storage_2d<r32uint, read>", [Storage(0, GpuTextureFormat.R32Uint, GpuStorageTextureAccess.ReadOnly, stages: both)], null),
                ("var x : texture_external", "var y : texture_external", [Entry(0, both) with { ExternalTexture = new() }], null),

                ("var<uniform> x : f32", "var y : sampler", [], intro("'y' is a sampler, and binding 0 of group 0 takes a buffer.")),
                ("var<uniform> x : f32", "var<storage> y : f32", [], intro("'y' is a buffer of the type ReadOnlyStorage, and binding 0 of group 0 takes Uniform.")),
                ("var x : sampler", "var y : sampler_comparison", [], intro("'y' is a sampler that compares, and binding 0 of group 0 takes the type Filtering.")),
                ("var x : texture_2d<f32>", "var y : texture_3d<f32>", [], intro("'y' is a texture of the dimension D3, and binding 0 of group 0 takes D2.")),
                ("var x : texture_2d<f32>", "var y : texture_depth_2d", [], intro("'y' is a texture with the sample type Depth, and binding 0 of group 0 takes UnfilterableFloat.")),
                ("var x : texture_storage_2d<r32uint, read>", "var y : texture_storage_2d<r32uint, write>", [], intro("'y' is a storage texture with the access WriteOnly, and binding 0 of group 0 takes ReadOnly.")),
            })
            {
                string code = $"@group(0) @binding(0) {vertex}; @group(0) @binding(0) {fragment}; @vertex fn v() -> @builtin(position) vec4f {{ _ = &x; return vec4f(); }} @fragment fn f() {{ _ = &y; }}"
                    .Replace(vertex.Contains('<') && vertex.StartsWith("var<", StringComparison.Ordinal) ? "\0" : "_ = &x", "_ = x").Replace(fragment.StartsWith("var<", StringComparison.Ordinal) ? "\0" : "_ = &y", "_ = y");
                Check.Equal(problem is null ? null : $"The render pipeline \"r\" could not be created. {problem}", ErrorOf(device, () => Assert(code, entries)), $"What is wrong with {code}");
            }

            // One stage reads it with a sampler, and that is enough.
            const string things = "@group(0) @binding(0) var t : texture_2d<f32>; @group(0) @binding(1) var s : sampler;";
            const string load = "textureLoad(t, vec2u(), 0)", sample = "textureSampleLevel(t, s, vec2f(), 0)";
            foreach ((string first, string second, GpuShaderStage seen) in new[] { (load, sample, Fragment), (sample, load, Vertex), (sample, sample, both) })
                Assert($"{things} @vertex fn v() -> @builtin(position) vec4f {{ return {first}; }} @fragment fn f() {{ _ = {second}; }}", [Texture(0, stages: both), Sampler(1, stages: seen)]);

            // Each has its own immediate data, and there is room for the larger ones.
            foreach ((string a, string b) in new[] { ("vec4f", "f32"), ("f32", "vec4f") })
                Check.Equal(16u, Create($"var<immediate> x : {a}; var<immediate> y : {b}; @vertex fn v() -> @builtin(position) vec4f {{ _ = x; return vec4f(); }} @fragment fn f() {{ _ = y; }}").Layout!.ImmediateSize, "The size of the immediate data");
        }

        AssertClean(backend);

        GpuRenderPipeline Create(string code)
        {
            GpuShaderModule module = Module(device, code);
            return device.CreateRenderPipeline(new() { Label = "r", Vertex = new() { Module = module }, Fragment = new() { Module = module, Targets = [new() { Format = GpuTextureFormat.Rgba8Unorm, WriteMask = GpuColorWrite.None }] } });
        }

        void Assert(string code, GpuBindGroupLayoutEntry[] entries)
        {
            GpuRenderPipeline pipeline = Create(code);
            if (pipeline.IsValid)
                Check.Equal(string.Join('\n', (object[])entries), string.Join('\n', pipeline.GetBindGroupLayout(0).Entries), $"The bindings of {code}");
        }
    }

    private static void DefaultLayoutsHaveLimits()
    {
        string many(int count) => Use(string.Concat(Enumerable.Range(0, count).Select(static i => $"@group({i % 2}) @binding({i}) var<uniform> u{i} : f32; ")), [.. Enumerable.Range(0, count).Select(static i => $"u{i}")]);
        const string depth = "@group(0) @binding(0) var t : texture_depth_2d; @group(0) @binding(1) var s : sampler; ";
        const string intro = "The layout that its shaders need is not possible.";
        foreach ((string problem, string wrong, string right, GpuFeatures missing) in new[]
        {
            ($"{intro} It has 5 bind group layouts, and maxBindGroups is 4.", Use("@group(4) @binding(0) var<uniform> u : f32;", "u"), Use("@group(3) @binding(0) var<uniform> u : f32;", "u"), GpuFeatures.None),
            ($"{intro} It has 4294967296 bind group layouts, and maxBindGroups is 4.", Use("@group(4294967295u) @binding(0) var<uniform> u : f32;", "u"), Idle, GpuFeatures.None),
            ($"{intro} In group 1, this is wrong: It has an entry for binding 1000, and that has to be less than maxBindingsPerBindGroup, which is 1000.", Use("@group(1) @binding(1000) var<uniform> u : f32;", "u"), Use("@group(1) @binding(999) var<uniform> u : f32;", "u"), GpuFeatures.None),
            ($"{intro} Its bindings take 13 slots in the stage Compute, and maxUniformBuffersPerShaderStage is 12.", many(13), many(12), GpuFeatures.None),
            ($"{intro} Its immediate data has 80 bytes, and maxImmediateSize is 64.", Use("struct s { a : mat4x4f, b : f32 } var<immediate> i : s;", "i.b"), Use("struct s { a : mat4x3f } var<immediate> i : s;", "i.a"), GpuFeatures.None),
            (
                $"{intro} In group 0, this is wrong: Binding 0 is for a storage texture with the access WriteOnly, and that cannot have the format Bgra8Unorm on a device without bgra8unorm-storage.",
                Use("@group(0) @binding(0) var t : texture_storage_2d<bgra8unorm, write>;", "t"), Use("@group(0) @binding(0) var t : texture_storage_2d<bgra8unorm, write>;", "t"), GpuFeatures.Bgra8UnormStorage),
            ($"{intro} There is no format R16Unorm on a device without texture-formats-tier1.", Use("@group(0) @binding(0) var t : texture_storage_2d<r16unorm, write>;", "t"), Use("@group(0) @binding(0) var t : texture_storage_2d<r16unorm, write>;", "t"), GpuFeatures.TextureFormatsTier1),

            // A layout of its own can say that the sampler does not filter. This one cannot know that.
            (
                "The shader reads 't' with the sampler 's', which the layout lets filter. That takes a texture with the sample type Float, or a sampler of the type NonFiltering, and the sample type is Depth.",
                Use(depth, "textureSampleLevel(t, s, vec2f(), 0)"), Use(depth, "t", "s"), GpuFeatures.None),
        })
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                Check.Equal(problem, FindProblems(device, Describe(device, wrong)), "What is wrong");
                Check.Equal($"The compute pipeline \"c\" could not be created. {problem}", ErrorOf(device, () => device.CreateComputePipeline(Describe(device, wrong))), "What the device says");
            }

            AssertClean(backend);
            (instance, device, backend) = OpenDevice(missing);
            using (instance)
                Check.Equal(null, ErrorOf(device, () => device.CreateComputePipeline(Describe(device, right))), $"What is wrong with the counterpart to \"{problem}\"");
            AssertClean(backend);
        }
    }

    private static void DefaultLayoutsBelongToOnePipeline()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            string code = Use("@group(1) @binding(0) var<uniform> u : vec4f;", "u");
            GpuComputePipeline one = device.CreateComputePipeline(Describe(device, code)), other = device.CreateComputePipeline(Describe(device, code));
            GpuBindGroupLayout layout = one.GetBindGroupLayout(1);
            Check.True(layout.IsEquivalentTo(one.GetBindGroupLayout(1)) && layout.IsEquivalentTo(one.Layout!.Groups[1]!), "It is the layout of this pipeline each time.");
            Check.True(!layout.IsEquivalentTo(other.GetBindGroupLayout(1)) && !other.GetBindGroupLayout(1).IsEquivalentTo(layout), "The other pipeline has one of its own.");

            // One that an application has created with the same bindings is not the same either.
            GpuPipelineLayout own = Layout(device, 0, null, [Buffer(0, least: 16)]);
            Check.True(layout.Entries.SequenceEqual(own.Groups[1]!.Entries) && !layout.IsEquivalentTo(own.Groups[1]!) && !own.Groups[1]!.IsEquivalentTo(layout), "Equal entries are not enough.");

            Check.Equal(
                "The pipeline layout \"q\" could not be created. The bind group layout without a label fits only the pipeline that it came from.",
                ErrorOf(device, () => device.CreatePipelineLayout(new() { Label = "q", BindGroupLayouts = [null, layout] })),
                "What is wrong with a pipeline layout made from it");
            Check.Equal(null, ErrorOf(device, () => device.CreatePipelineLayout(new() { BindGroupLayouts = [one.GetBindGroupLayout(0), one.GetBindGroupLayout(3)] })), "What is wrong with one made from groups that the pipeline does not use");

            // A bind group can have it, and one from a pipeline with a layout of its own can go anywhere.
            GpuBuffer buffer = device.CreateBuffer(new() { Size = 16, Usage = GpuBufferUsage.Uniform });
            Check.Equal(null, ErrorOf(device, () => device.CreateBindGroup(new() { Layout = layout, Entries = [new(0, buffer)] })), "What is wrong with a bind group made for it");
            GpuBindGroupLayout open = device.CreateComputePipeline(Describe(device, code, own)).GetBindGroupLayout(1);
            Check.True(open.IsEquivalentTo(own.Groups[1]!), "It is the layout that the application has created.");
            Check.Equal(null, ErrorOf(device, () => device.CreatePipelineLayout(new() { BindGroupLayouts = [open] })), "What is wrong with a pipeline layout made from that");
        }

        AssertClean(backend);
    }

    private static void LayoutsAreGivenOut()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuPipelineLayout layout = Layout(device, 0, null, [Buffer(0)]);
            GpuComputePipeline pipeline = device.CreateComputePipeline(Describe(device, Idle, layout));
            int asked = backend.Asked.Count, alive = backend.Alive;
            GpuBindGroupLayout first = pipeline.GetBindGroupLayout(1), second = pipeline.GetBindGroupLayout(1);
            first.Label = "first";
            Check.True(first.IsValid && first != second && first != layout.Groups[1], "Each is an object of its own.");
            Check.Equal(("first", "", "l"), (first.Label, second.Label, layout.Groups[1]!.Label), "Their labels");
            Check.True(first.Entry == second.Entry && first.Entry == layout.Groups[1]!.Entry, "They stand for the same thing.");
            Check.Equal((asked, alive), (backend.Asked.Count, backend.Alive), "What the backend was asked for, and what it has given");

            // Where there is no group, there is nothing in the layout.
            foreach (uint index in new[] { 0u, 2u, 3u })
                Check.Equal((true, 0), (pipeline.GetBindGroupLayout(index).IsValid, pipeline.GetBindGroupLayout(index).Entries.Count), $"Whether the layout of group {index} is valid, and its bindings");

            GpuBindGroupLayout? none = null;
            foreach (uint index in new[] { 4u, uint.MaxValue })
            {
                Check.Equal($"The compute pipeline \"c\" gives no bind group layout. There is no group {index}, because maxBindGroups is 4.", ErrorOf(device, () => none = pipeline.GetBindGroupLayout(index)), "What the device says of a group that there cannot be");
                Check.True(!none!.IsValid, "The layout is invalid.");
            }

            GpuComputePipeline? invalid = null;
            ErrorOf(device, () => invalid = device.CreateComputePipeline(Describe(device, Idle, entry: "nobody")));
            Check.Equal("The compute pipeline \"c\" gives no bind group layout. The compute pipeline \"c\" is invalid.", ErrorOf(device, () => none = invalid!.GetBindGroupLayout(0)), "What the device says of an invalid pipeline");
            Check.True(!none!.IsValid, "The layout is invalid.");

            device.Destroy();
            Check.True(!pipeline.GetBindGroupLayout(1).IsValid, "On a lost device, it is invalid as well.");
        }

        AssertClean(backend);
    }

    private static void LayoutsThatAreGivenOutStay()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var kept = new List<GpuBindGroupLayout>();
            Fill(kept);
            CollectGarbage();
            device.Resources!.Sweep();
            Check.Equal("c c p p", string.Join(' ', backend.Returned.Order()), "What has gone back with the pipelines");
            Use(kept);
            kept.Clear();

            // The bind group holds on to its layout until the garbage collector is through with the group.
            CollectGarbage();
            CollectGarbage();
            device.Resources.Sweep();
            Check.Equal("c c g l l p p", string.Join(' ', backend.Returned.Order()), "What has gone back in the end");

            // The other way round, a pipeline keeps what it has given out.
            GpuComputePipeline pipeline = device.CreateComputePipeline(Describe(device, Idle, Layout(device, 0, [Buffer(0)])));
            backend.Returned.Clear();
            Forget(pipeline);
            CollectGarbage();
            device.Resources.Sweep();
            Check.Equal("", string.Join(' ', backend.Returned), "What has gone back with a layout that the pipeline still needs");
            GC.KeepAlive(pipeline);
        }

        AssertClean(backend);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Forget(GpuComputePipeline pipeline) => Check.True(pipeline.GetBindGroupLayout(0).IsValid, "It gives out a layout.");

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Fill(List<GpuBindGroupLayout> kept)
        {
            for (int i = 0; i < 2; i++)
                kept.Add(device.CreateComputePipeline(Describe(device, Idle, Layout(device, 0, [Buffer(0)]))).GetBindGroupLayout(0));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Use(List<GpuBindGroupLayout> kept)
        {
            GpuBuffer buffer = device.CreateBuffer(new() { Size = 16, Usage = GpuBufferUsage.Uniform });
            Check.True(device.CreateBindGroup(new() { Label = "g", Layout = kept[0], Entries = [new(0, buffer)] }).IsValid, "A bind group can be made for a layout that is left.");
        }
    }

    private static void ConstantsAreChecked()
    {
        const string code = "override size = 8u;\n@id(7) override by = 2;\n@compute @workgroup_size(size) fn main() {\n  _ = 16 / by;\n}";
        var (instance, device, backend) = OpenDevice(limits: new GpuSupportedLimits { MaxComputeWorkgroupSizeX = 300, MaxComputeWorkgroupSizeY = 400, MaxComputeWorkgroupSizeZ = 100, MaxComputeInvocationsPerWorkgroup = 512, MaxComputeWorkgroupStorageSize = 20000 });
        using (instance)
        {
            foreach ((string? problem, (string, double)[] constants) in new (string?, (string, double)[])[]
            {
                (null, []),
                (null, [("size", 300), ("7", 1)]),
                ("A whole number cannot be divided by 0. Here, 'by' is 0. This is in line 4, column 12 of the shader module \"m\".", [("7", 0)]),
                ("There is no constant 'by' that a pipeline could set. It has to use the number 7 for this one.", [("by", 1)]),
                ("A workgroup of 'main' has 301 invocations in the first dimension, and maxComputeWorkgroupSizeX is 300. Here, 'size' is 301. This is in line 3, column 26 of the shader module \"m\".", [("size", 301)]),
            })
            {
                GpuComputePipeline? pipeline = null;
                int asked = backend.Asked.Count;
                GpuComputePipelineDescriptor descriptor = Describe(device, code, Layout(device, 0), constants: constants);
                Check.Equal(problem is null ? null : $"The compute pipeline \"c\" could not be created. {problem}", ErrorOf(device, () => pipeline = device.CreateComputePipeline(descriptor)), "What the device says");
                Check.Equal((problem is null, asked + (problem is null ? 2 : 1)), (pipeline!.IsValid, backend.Asked.Count), "Whether it is valid, and how much the backend was asked for");
            }

            // Everything that the device allows reaches the compiler.
            foreach ((string shader, string? limit) in new[]
            {
                ("@compute @workgroup_size(1, 400) fn main() { }", null),
                ("@compute @workgroup_size(1, 401) fn main() { }", "maxComputeWorkgroupSizeY is 400"),
                ("@compute @workgroup_size(2, 256) fn main() { }", null),
                ("@compute @workgroup_size(2, 257) fn main() { }", "maxComputeInvocationsPerWorkgroup is 512"),
                ("@compute @workgroup_size(1, 1, 100) fn main() { }", null),
                ("@compute @workgroup_size(1, 1, 101) fn main() { }", "maxComputeWorkgroupSizeZ is 100"),
                ("var<workgroup> w : array<vec4f, 1250>; @compute @workgroup_size(1) fn main() { _ = w[0]; }", null),
                ("var<workgroup> w : array<vec4f, 1251>; @compute @workgroup_size(1) fn main() { _ = w[0]; }", "maxComputeWorkgroupStorageSize is 20000"),
            })
            {
                string? error = ErrorOf(device, () => device.CreateComputePipeline(Describe(device, shader)));
                Check.True(limit is null ? error is null : error?.Contains(limit, StringComparison.Ordinal) == true, $"{shader}: expected {limit ?? "nothing"}, and found {error ?? "nothing"}");
            }

            // The application can use its own dictionary for something else right after the call.
            var mine = new Dictionary<string, double> { ["7"] = 4 };
            var changing = new GpuComputePipelineDescriptor { Compute = new() { Module = Module(device, code), Constants = mine } };
            PipelineDraft<ComputePipelinePlan> draft = GpuPipeline.Begin<ComputePipelinePlan>(device, changing, (Compute, changing.Compute));
            mine["7"] = 0;
            Check.Equal(4.0, draft.Stages[0].Constants["7"], "The constant that the pipeline has");
        }

        AssertClean(backend);

        // The sizes of subgroups come from the adapter. No backend can tell them so far.
        using GpuInstance other = Open();
        var sized = new GpuDevice(other, null, new(), new DevicePlan(GpuFeatures.SubgroupSizeControl, new()), new() { SubgroupMinSize = 8, SubgroupMaxSize = 32 });
        Check.Equal((8u, 32u), (sized.ShaderLimits.SubgroupMinSize, sized.ShaderLimits.SubgroupMaxSize), "The sizes that a subgroup can have");
    }

    private static void BackendsGetCode()
    {
        // All of these are in one module, and the pipelines set its constant to different values.
        const string code = """
            override n = 1;
            @group(0) @binding(0) var<storage, read_write> b : i32; @group(0) @binding(1) var t : texture_external;
            @compute @workgroup_size(n) fn other() { }
            @compute @workgroup_size(n) fn main() { b = n; }
            @vertex fn v() -> @builtin(position) vec4f { return vec4f(f32(n)); }
            @fragment fn f() -> @location(0) vec4f { return textureLoad(t, vec2(n)); }
            """;
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuComputePipelineDescriptor compute = Describe(device, code, entry: "main", constants: ("n", 7));
            Check.True(device.CreateComputePipeline(compute).IsValid && Loop.Run(() => device.CreateComputePipelineAsync(compute)).IsValid, "Both ways lead to a pipeline.");
            string[] texts = [.. backend.Asked.Select(static asked => asked.Plan).OfType<ComputePipelinePlan>().Select(static plan => plan.Shader.ToString())];
            Check.Equal(2, texts.Length, "Pipelines that the backend was asked for");
            foreach (string text in texts)
                Check.EqualText("compute @main workgroup 7, 1, 1\nsafe\n\nvar @b : ptr<storage, i32, read_write> at 0, 0\n\nfn @main() {\n  store storage @b, 7i\n  return\n}\n", text, "The shader of a compute pipeline");

            GpuShaderModule module = Module(device, code);
            var render = new GpuRenderPipelineDescriptor
            {
                Vertex = new() { Module = module, Constants = new Dictionary<string, double> { ["n"] = 2 } },
                Fragment = new() { Module = module, Constants = new Dictionary<string, double> { ["n"] = 3 }, Targets = [new() { Format = GpuTextureFormat.Rgba8Unorm }] },
            };
            Check.Equal(null, ErrorOf(device, () => device.CreateRenderPipeline(render)), "What is wrong with a render pipeline");
            var plan = (RenderPipelinePlan)backend.Asked[^1].Plan;
            Check.EqualText("vertex @v\nsafe\noutput : vec4<f32> builtin position\n\nfn @v() {\n  return vec4<f32>(2f, 2f, 2f, 2f)\n}\n", plan.VertexShader.ToString(), "Its vertex shader");

            // An external texture is a 2D texture there, as it is in the layout. And nobody can tell whether it has this texel.
            string fragment = """
                fragment @f
                safe
                output : vec4<f32> location 0

                var @t : ptr<handle, texture_2d<f32>, read> at 0, 1

                fn @f() {
                  %1 : texture_2d<f32> = load handle @t
                  %2 : vec2<u32> = textureDimensions(%1)
                  %3 : vec2<u32> = %2 - vec2<u32>(1u, 1u)
                  %4 : vec2<u32> = min(vec2<u32>(3u, 3u), %3)
                  %5 : vec4<f32> = textureLoad(%1, %4, 0u)
                  return %5
                }

                """;
            Check.EqualText(fragment, plan.FragmentShader!.ToString(), "Its fragment shader");

            // A backend can see to some of this itself. Then the shader has no guards against it.
            backend.HandledRisks = IrRisks.Texels | IrRisks.OpenArrays;
            Check.Equal(null, ErrorOf(device, () => device.CreateRenderPipeline(render)), "What is wrong with a render pipeline for a backend that looks after texels");
            plan = (RenderPipelinePlan)backend.Asked[^1].Plan;
            Check.True(plan.VertexShader.Risks == backend.HandledRisks && plan.FragmentShader!.ToString().Contains("textureLoad(%1, vec2<i32>(3i, 3i), 0u)", StringComparison.Ordinal), $"The guards are left out: {plan.FragmentShader}");
            Check.True(Loop.Run(() => device.CreateComputePipelineAsync(compute)).IsValid && ((ComputePipelinePlan)backend.Asked[^1].Plan).Shader.Risks == backend.HandledRisks, "It is the same if another thread makes the pipeline.");
            backend.HandledRisks = IrRisks.None;

            // A pipeline that only draws depths can do without a fragment shader.
            var depths = new GpuRenderPipelineDescriptor { Vertex = new() { Module = module }, DepthStencil = new() { Format = GpuTextureFormat.Depth24Plus, DepthWriteEnabled = true, DepthCompare = GpuCompareFunction.Less } };
            Check.Equal(null, ErrorOf(device, () => device.CreateRenderPipeline(depths)), "What is wrong with a pipeline for depths");
            Check.Equal(("v", null), (((RenderPipelinePlan)backend.Asked[^1].Plan).VertexShader.EntryPoint.Name, ((RenderPipelinePlan)backend.Asked[^1].Plan).FragmentShader), "Its shaders");
        }

        AssertClean(backend);
    }

    private static void PipelinesAreMadeAside()
    {
        var (instance, device, backend) = OpenDevice();
        using var gate = new ManualResetEventSlim();
        using (instance)
        {
            backend.WhenMakingPipeline = _ => gate.Wait();
            GpuPipelineLayout layout = Layout(device, 0, [Buffer(0)]);
            Task<GpuComputePipeline> compute = device.CreateComputePipelineAsync(Describe(device, Idle, layout));
            Task<GpuRenderPipeline> render = device.CreateRenderPipelineAsync(DescribeRender(device));

            // The page can go on in the meantime, also with other things on the device.
            Check.True(Layout(device, 0, [Sampler(0)]).IsValid && !compute.IsCompleted && !render.IsCompleted, "Both are on their way.");
            gate.Set();
            int page = Environment.CurrentManagedThreadId;
            int thread = Loop.Run(async () =>
            {
                await compute;
                return Environment.CurrentManagedThreadId;
            });
            Check.Equal(page, thread, "The thread that gets the pipeline");
            Check.True(compute.Result is { IsValid: true, Label: "c" } && compute.Result.Layout == layout, "It is as described.");
            Check.True(Loop.Run(() => render).IsValid, "So is the other one.");
            Check.True(!backend.PipelineMakers.Contains(Thread.CurrentThread), "Other threads have created them.");
        }

        AssertClean(backend);
    }

    private static GpuRenderPipelineDescriptor DescribeRender(GpuDevice device, GpuTextureFormat format = GpuTextureFormat.Rgba8Unorm) => new()
    {
        Label = "r",
        Vertex = new() { Module = Module(device, "@vertex fn v() -> @builtin(position) vec4f { return vec4f(); }") },
        Fragment = new() { Module = Module(device, "@fragment fn f() -> @location(0) vec4f { return vec4f(); }"), Targets = [new() { Format = format }] },
    };

    private static void PipelinesAreMadeTogether()
    {
        var (instance, device, backend) = OpenDevice();
        using var together = new Barrier(2);
        using (instance)
        {
            // Neither goes on before the other is there.
            backend.WhenMakingPipeline = _ => Check.True(together.SignalAndWait(TimeSpan.FromSeconds(20)), "Another thread comes as well.");
            string code = $"override o : i32; {Use("@group(0) @binding(0) var<uniform> u : f32;", "u", "1 / o")}";
            Task<GpuComputePipeline>[] tasks = [.. Enumerable.Range(1, 2).Select(number => device.CreateComputePipelineAsync(Describe(device, code, constants: ("o", number))))];
            GpuComputePipeline[] pipelines = Loop.Run(() => Task.WhenAll(tasks));
            Check.True(pipelines.All(static pipeline => pipeline.IsValid) && pipelines[0] != pipelines[1], "Both are valid, and not the same.");
        }

        AssertClean(backend);
    }

    private static void FailuresAsideAreNoErrors()
    {
        var notes = new List<string>();
        var fake = new FakeBackend();
        using (var instance = new GpuInstance(new GpuInstanceOptions { Backends = [fake], Host = Loop, Log = notes.Add }))
        {
            GpuDevice device = Device(Request(instance));
            FakeDevice backend = fake.Devices[0];
            int errors = 0;
            device.UncapturedError += (_, _) => errors++;

            // A mistake, found before the backend is asked, and one that the compiler finds on the other thread.
            AssertFailure<GpuPipelineException>(
                "The compute pipeline \"c\" could not be created. The shader module \"m\" has no entry point 'nobody' for the stage Compute.", () => device.CreateComputePipelineAsync(Describe(device, Idle, entry: "nobody")), GpuPipelineErrorReason.Validation);
            AssertFailure<GpuPipelineException>(
                "The compute pipeline \"c\" could not be created. 'o' has no value in the module. So the pipeline has to set it. This is in line 1, column 10 of the shader module \"m\".",
                () => device.CreateComputePipelineAsync(Describe(device, $"override o : i32; {Use("", "o")}")), GpuPipelineErrorReason.Validation);
            AssertFailure<GpuPipelineException>(
                "The render pipeline \"r\" could not be created. Color target 0 has the format Rgb9e5Ufloat, and no color can be drawn to that.", () => device.CreateRenderPipelineAsync(DescribeRender(device, GpuTextureFormat.Rgb9e5Ufloat)), GpuPipelineErrorReason.Validation);

            // What there is not without a feature is a wrong argument, as it is without waiting.
            Check.Throws<ArgumentException>(() => device.CreateRenderPipeline(DescribeRender(device, GpuTextureFormat.R16Unorm)), "A format that takes a feature");
            AssertFailure<ArgumentException>("There is no format R16Unorm on a device without texture-formats-tier1. (Parameter 'format')", () => device.CreateRenderPipelineAsync(DescribeRender(device, GpuTextureFormat.R16Unorm)));

            // The application is not to blame for the rest. The host hears of it, as of any other error of this kind.
            Check.Equal(0, notes.Count, "What the host gets to read of mistakes");
            backend.Failure = new CreationFailure("The driver refused it.");
            GpuComputePipelineDescriptor right = null!;
            AssertFailure<GpuPipelineException>("The compute pipeline \"c\" could not be created. The bind group layout without a label could not be created. The driver refused it.", () => device.CreateComputePipelineAsync(right = Describe(device, Use("@group(0) @binding(0) var<uniform> u : f32;", "u"))), GpuPipelineErrorReason.Internal);
            backend.Failure = null;
            GpuPipelineLayout layout = Layout(device, 0);
            backend.Failure = new CreationFailure("The driver refused it.");
            AssertFailure<GpuPipelineException>("The compute pipeline \"c\" could not be created. The driver refused it.", () => device.CreateComputePipelineAsync(Describe(device, Idle, layout)), GpuPipelineErrorReason.Internal);
            Check.Equal("There is an internal error on the device without a label. The compute pipeline \"c\" could not be created. The driver refused it.", notes[^1], "What the host gets to read");

            // Without waiting, this is an error of the device, and of the same kind.
            Check.Equal("The compute pipeline \"c\" could not be created. The driver refused it.", ErrorOf(device, () => device.CreateComputePipeline(Describe(device, Idle, layout)), GpuErrorFilter.Internal), "What the device says");
            Check.Equal("The compute pipeline \"c\" could not be created. The bind group layout without a label could not be created. The driver refused it.", ErrorOf(device, () => device.CreateComputePipeline(right), GpuErrorFilter.Internal), "What the device says of a layout that could not be");

            // If something is wrong with the code here, whoever waits gets to see it, and nobody waits forever.
            backend.Failure = null;
            backend.WhenMakingPipeline = static _ => throw new NotSupportedException("A mistake in a backend");
            AssertFailure<NotSupportedException>("A mistake in a backend", () => device.CreateComputePipelineAsync(Describe(device, Idle)));
            backend.WhenMakingPipeline = null;
            Check.True(Loop.Run(() => device.CreateComputePipelineAsync(Describe(device, Idle))).IsValid, "After that, everything goes on.");
            Check.Equal(0, errors, "Errors of the device that nobody has caught");
        }

        AssertClean(fake.Devices[0]);

        static void AssertFailure<TException>(string message, Func<Task> create, GpuPipelineErrorReason? reason = null)
            where TException : Exception
        {
            Task task = create();
            Check.True(!task.IsCompleted, "The answer comes later, whatever it is.");
            Exception? exception = Loop.Run(async () =>
            {
                try
                {
                    await task;
                    return null;
                }
                catch (TException expected)
                {
                    return expected;
                }
            });
            Check.Equal((message, reason), (exception?.Message, (exception as GpuPipelineException)?.Reason), "What the task fails with");
        }
    }

    private static void DevicesEndMeanwhile()
    {
        // It is destroyed by the application, or lost with the GPU. It does not matter whether the pipeline could have been created, or would get a second try.
        foreach ((bool isLost, CreationFailure? refusal) in ((CreationFailure?[])[null, new("The GPU is not there."), CreationFailure.OutOfMemory]).SelectMany(static refusal => ((bool, CreationFailure?)[])[(false, refusal), (true, refusal)]))
        {
            var (instance, device, backend) = OpenDevice();
            using var gate = new ManualResetEventSlim();
            using (instance)
            {
                backend.WhenMakingPipeline = _ => gate.Wait();
                Task<GpuComputePipeline> task = device.CreateComputePipelineAsync(Describe(device, Idle, Layout(device, 0, [Buffer(0)])));
                WaitUntil(() => backend.PipelineMakers.Count > 0, "The other thread has begun.");
                if (isLost)
                {
                    backend.Lose("It is gone.");
                    Loop.Run(() => device.Queue.OnSubmittedWorkDoneAsync());
                }
                else
                {
                    device.Destroy();
                }

                Check.Equal(isLost ? "It is gone." : "The application destroyed the device.", Loop.Run(() => device.Lost).Message, "How the device was lost");
                Check.Equal((false, "", false), (task.IsCompleted, string.Join(' ', backend.Returned), backend.IsDisposed), "Whether there is a pipeline, and what has gone back while the other thread is busy");

                backend.Failure = refusal;
                gate.Set();
                GpuComputePipeline pipeline = Loop.Run(() => task);
                Check.True(!pipeline.IsValid, "The pipeline is there, and it is invalid.");
                Check.Equal(refusal is not null ? "l p" : "c l p", string.Join(' ', backend.Returned.Order()), "What has gone back in the end");
                Check.Equal(1, backend.Asked.Count(static asked => asked.Label == "c"), "How often the backend was asked for it");
                Check.True(backend.IsDisposed, "So has the device.");
            }

            AssertClean(backend);
        }
    }

    private static void InstancesEndMeanwhile()
    {
        foreach (bool fails in new[] { false, true })
        {
            var (instance, device, backend) = OpenDevice();
            using var gate = new ManualResetEventSlim();
            backend.WhenMakingPipeline = _ =>
            {
                gate.Wait();
                Check.True(!fails, "This one goes wrong on purpose.");
            };
            Task<GpuComputePipeline> task = device.CreateComputePipelineAsync(Describe(device, Idle, Layout(device, 0)));
            WaitUntil(() => backend.PipelineMakers.Count > 0, "The other thread has begun.");
            var opener = new Thread(() =>
            {
                Thread.Sleep(20);
                gate.Set();
            });
            opener.Start();
            instance.Dispose();
            Check.True(gate.IsSet && task.IsCanceled, "It has waited for the other thread, and nobody waits for the pipeline.");
            opener.Join();
            AssertClean(backend);

            // It may also have been destroyed before.
            (instance, device, backend) = OpenDevice();
            gate.Reset();
            backend.WhenMakingPipeline = _ => gate.Wait();
            task = device.CreateComputePipelineAsync(Describe(device, Idle, Layout(device, 0)));
            WaitUntil(() => backend.PipelineMakers.Count > 0, "The other thread has begun.");
            device.Destroy();
            opener = new Thread(() =>
            {
                Thread.Sleep(20);
                gate.Set();
            });
            opener.Start();
            instance.Dispose();
            Check.True(gate.IsSet && task.IsCanceled, "It has waited for the other thread, and nobody waits for the pipeline.");
            opener.Join();
            AssertClean(backend);
        }
    }

    private static void PipelinesGetASecondTry()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuPipelineLayout layout = Layout(device, 0);
            backend.Room = backend.Alive + 1;
            Drop("dropped");
            GpuComputePipeline pipeline = Loop.Run(() => device.CreateComputePipelineAsync(Describe(device, Idle, layout)));
            Check.Equal((true, "dropped", "c c"), (pipeline.IsValid, string.Join(' ', backend.Returned), string.Join(' ', backend.Asked.TakeLast(2).Select(static asked => asked.Label))), "Whether it is valid, what has gone back, and what the backend was asked for");
            Check.True(!backend.PipelineMakers.Contains(Thread.CurrentThread), "The page does not wait for the second try either.");

            // If nothing helps, there is a reason for that in the specification when a task fails only if it counts as our fault.
            GpuPipelineException? failure = Loop.Run(async () =>
            {
                try
                {
                    await device.CreateComputePipelineAsync(Describe(device, Idle, layout));
                    return null;
                }
                catch (GpuPipelineException exception)
                {
                    return exception;
                }
            });
            Check.Equal(("The compute pipeline \"c\" could not be created. There is not enough memory.", GpuPipelineErrorReason.Internal), (failure?.Message, failure?.Reason ?? default), "What the task fails with");
            Check.Equal("The compute pipeline \"c\" could not be created. There is not enough memory.", ErrorOf(device, () => device.CreateComputePipeline(Describe(device, Idle, layout)), GpuErrorFilter.OutOfMemory), "What the device says without waiting");

            // The same goes for a layout that is left to the shaders. Nobody hears of that layout itself.
            GpuError? other = null;
            device.PushErrorScope(GpuErrorFilter.Validation);
            string? error = ErrorOf(device, () => device.CreateComputePipeline(Describe(device, Use("@group(0) @binding(0) var<uniform> u : f32;", "u"))), GpuErrorFilter.OutOfMemory);
            other = Loop.Run(device.PopErrorScopeAsync);
            Check.Equal(("The compute pipeline \"c\" could not be created. The bind group layout without a label could not be created. There is not enough memory.", (GpuError?)null), (error, other), "What the device says");
            GC.KeepAlive(pipeline);
        }

        AssertClean(backend);

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Drop(string label) => Thing.Make(device, label);
    }

    private static void LostDevicesMakeNone()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuComputePipelineDescriptor right = Describe(device, Idle), wrong = Describe(device, Idle, entry: "nobody");
            GpuRenderPipelineDescriptor render = DescribeRender(device);
            device.Destroy();
            int asked = backend.Asked.Count, errors = 0;
            device.UncapturedError += (_, _) => errors++;
            Check.True(!device.CreateComputePipeline(right).IsValid && !device.CreateComputePipeline(wrong).IsValid && !device.CreateRenderPipeline(render).IsValid, "All of them are invalid.");
            Check.True(!Loop.Run(() => device.CreateComputePipelineAsync(right)).IsValid && !Loop.Run(() => device.CreateComputePipelineAsync(wrong)).IsValid && !Loop.Run(() => device.CreateRenderPipelineAsync(render)).IsValid, "So are those that are created aside.");
            Check.Equal((asked, 0), (backend.Asked.Count, errors), "What the backend was asked for, and errors");
        }

        AssertClean(backend);

        // The backend may notice the loss first when it is asked for the pipeline. That is no error either.
        foreach (bool isAside in new[] { false, true })
        {
            (instance, device, backend) = OpenDevice();
            using (instance)
            {
                GpuComputePipelineDescriptor descriptor = Describe(device, Idle, Layout(device, 0));
                int errors = 0;
                device.UncapturedError += (_, _) => errors++;
                backend.Failure = new CreationFailure("The GPU is not there.");
                backend.Lose("It is gone.");
                GpuComputePipeline pipeline = isAside ? Loop.Run(() => device.CreateComputePipelineAsync(descriptor)) : device.CreateComputePipeline(descriptor);
                Check.Equal((false, false, "It is gone."), (pipeline.IsValid, device.IsValid, Loop.Run(() => device.Lost).Message), "Whether the pipeline and the device are valid, and how that came");
                Check.Equal(0, errors, "Errors");
            }

            AssertClean(backend);
        }

        // Or the GPU goes when the core has just looked, and the other thread is through before the core asks for its result.
        var host = new ManualHost();
        var fake = new FakeBackend();
        using var gate = new ManualResetEventSlim();
        using (instance = Open(host, backend: fake))
        {
            device = RunDevice(host, instance);
            backend = fake.Devices[0];
            backend.WhenMakingPipeline = _ => gate.Wait();
            Task<GpuComputePipeline> task = device.CreateComputePipelineAsync(Describe(device, Idle, Layout(device, 0)));
            _ = device.Queue.OnSubmittedWorkDoneAsync();
            backend.WhenLossIsKnown = () =>
            {
                int calls = host.Calls;
                fake.Devices[0].WhenLossIsKnown = null;
                fake.Devices[0].Failure = new CreationFailure("The GPU is not there.");
                fake.Devices[0].Lose("It is gone.");
                gate.Set();
                WaitUntil(() => host.Calls > calls, "The other thread is through.");
            };
            host.Run();
            host.Run();
            Check.Equal((TaskStatus.RanToCompletion, false), (task.Status, task.IsCompletedSuccessfully && task.Result.IsValid), "What the task has come to, and whether the pipeline is valid");
        }

        AssertClean(backend);
    }

    private static void TestBackendNoticesMistakes()
    {
        var (instance, device, backend) = OpenDevice();
        var (elsewhere, stranger, _) = OpenDevice();
        using (elsewhere)
        using (instance)
        {
            var layout = (IGpuBackendPipelineLayout)Layout(device, 0).Entry!.Resource;
            var foreign = (IGpuBackendPipelineLayout)Layout(stranger, 0).Entry!.Resource;
            var target = new GpuColorTargetState { Format = GpuTextureFormat.Rgba8Unorm };
            DepthStencilPlan state = new(GpuTextureFormat.Depth24Plus, true, GpuCompareFunction.Less, new(), new(), 0, 0, 0, 0, 0);
            RenderPipelinePlan right = new(layout, VertexCode, null, [], new(), null, new(), [target]);
            Assert("x was to have a layout that is not there.", right with { Layout = foreign });
            Assert("x was to end with no vertex buffer.", right with { VertexBuffers = [new() { ArrayStride = 4, Attributes = [] }, null] });
            Assert("x was to end with no color target.", right with { Targets = [target, null] });
            Assert("x was to draw to nothing.", right with { Targets = [] });
            Assert("x was to use depths that there are not.", right with { DepthStencil = state with { Format = GpuTextureFormat.Stencil8 } });
            Assert("x was to use stencil values that there are not.", right with { DepthStencil = state with { StencilBack = new() { PassOp = GpuStencilOperation.Zero } } });
            Assert("x was to run a shader for the stage Compute where one for Vertex has to be.", right with { VertexShader = ComputeCode });
            Assert("x was to run a shader for the stage Vertex where one for Fragment has to be.", right with { FragmentShader = VertexCode });
            Assert("x was to run a shader with something wrong in it: In @main: '%1 : f32 = construct true'. These are not the parts of such a value.", right with
            {
                FragmentShader = IrModule.Read("fragment @main\nfn @main() {\n  %1 : f32 = construct true\n  return\n}\n"),
            });
            Assert("", right with { DepthStencil = state, VertexBuffers = [null, new() { ArrayStride = 4, Attributes = [] }], Targets = [null, target] });

            Thing.Make(device, "x", new ComputePipelinePlan(foreign, ComputeCode), static (backend, plan, label) => backend.CreateComputePipeline(plan, label));
            Check.Equal("x was to have a layout that is not there.", string.Join(' ', backend.Complaints), "Complaints");
            backend.Complaints.Clear();

            void Assert(string complaint, RenderPipelinePlan plan)
            {
                Thing.Make(device, "x", plan, static (backend, plan, label) => backend.CreateRenderPipeline(plan, label));
                Check.Equal(complaint, string.Join(' ', backend.Complaints), "Complaints");
                backend.Complaints.Clear();
            }
        }

        AssertClean(backend);
    }
}
