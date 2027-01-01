using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Wgsl;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What is around the shaders of a render pipeline: vertex buffers, color targets, depth and stencil, samples, and the link between the two stages.</summary>
internal static class RenderPipelineTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a render pipeline arrives at the backend with nothing left open", RenderPipelineIsAsDescribed));
        tests.Add(("each rule for render pipelines can be broken alone, and what comes nearest to that is right", PipelinesFollowTheRules));
        tests.Add(("each of the two shaders has constants of its own", ConstantsBelongToTheirStage));
        tests.Add(("bind groups and vertex buffers share a limit, up to the last one of each", GroupsAndBuffersShareALimit));
        tests.Add(("a vertex shader takes an attribute in the types that its format has", VertexFormatsFitShaders));
        tests.Add(("an attribute begins at a multiple of its size, or of 4", AttributesAreAligned));
        tests.Add(("a color target takes what its format has room for", ColorFormatsFitShaders));
        tests.Add(("a blend factor can need alpha, or a second color", BlendFactorsNeedColors));
        tests.Add(("depths and stencil values are used only if the format has them", DepthStencilFollowsTheFormat));
        tests.Add(("a built-in value takes the place of one from the vertex shader", BuiltInValuesTakePlaces));
        tests.Add(("what takes a feature that the device lacks is a wrong argument", MissingFeaturesAreWrongArguments));
    }

    private const string Plain = "@vertex fn v() -> @builtin(position) vec4f { return vec4f(); }", White = "@fragment fn f() -> @location(0) vec4f { return vec4f(1); }";

    private static readonly GpuColorTargetState Target = new() { Format = Rgba8Unorm }, Masked = Target with { WriteMask = GpuColorWrite.None };

    private static readonly GpuDepthStencilState Depth = new() { Format = Depth24Plus, DepthWriteEnabled = true, DepthCompare = GpuCompareFunction.Less };

    /// <summary>A render pipeline, as far as it differs from the simplest one.</summary>
    private sealed record Shape
    {
        public string Vertex { get; init; } = Plain;

        public string? Fragment { get; init; } = White;

        public GpuVertexBufferLayout?[] Buffers { get; init; } = [];

        public GpuPrimitiveState Primitive { get; init; } = new();

        public GpuDepthStencilState? DepthStencil { get; init; }

        public GpuMultisampleState Multisample { get; init; } = new();

        public GpuColorTargetState?[] Targets { get; init; } = [Target];

        /// <summary>How many bind groups there are in the layout. Only the last one has anything in it.</summary>
        public int Groups { get; init; }

        public GpuRenderPipelineDescriptor Describe(GpuDevice device) => new()
        {
            Label = "r",
            Layout = device.CreatePipelineLayout(new()
            {
                BindGroupLayouts = Groups == 0
                    ? []
                    : [.. Enumerable.Repeat<GpuBindGroupLayout?>(null, Groups - 1), device.CreateBindGroupLayout(new() { Entries = [new() { Binding = 0, Visibility = GpuShaderStage.Vertex | GpuShaderStage.Fragment, Buffer = new() }] })],
            }),
            Vertex = new() { Module = device.CreateShaderModule(new() { Code = Vertex }), Buffers = Buffers },
            Primitive = Primitive,
            DepthStencil = DepthStencil,
            Multisample = Multisample,
            Fragment = Fragment is null ? null : new() { Module = device.CreateShaderModule(new() { Code = Fragment }), Targets = Targets },
        };
    }

    private static GpuVertexBufferLayout Vertices(ulong stride, params GpuVertexAttribute[] attributes) => new() { ArrayStride = stride, Attributes = attributes };

    /// <summary>All that is wrong with a pipeline.</summary>
    private static string FindProblems(GpuDevice device, Shape shape)
    {
        GpuRenderPipelineDescriptor descriptor = shape.Describe(device);
        PipelineDraft<RenderPipelinePlan> draft = GpuRenderPipeline.Begin(device, descriptor);
        return draft.Failure?.Message ?? string.Join(" ", GpuRenderPipeline.FindProblems(device, descriptor, draft));
    }

    private static void RenderPipelineIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.DepthClipControl);
        using (instance)
        {
            GpuRenderPipelineDescriptor descriptor = new Shape().Describe(device);
            GpuRenderPipeline pipeline = device.CreateRenderPipeline(descriptor);
            Check.True(pipeline.IsValid && pipeline.Device == device && pipeline.Layout == descriptor.Layout, "It is valid, and belongs to its device.");
            Check.Equal(("r", "render pipeline \"r\""), (backend.Asked[^1].Label, $"{pipeline}"), "What it is called");
            AssertPlan([], new(), null, new(), Target);
            pipeline = Loop.Run(() => device.CreateRenderPipelineAsync(descriptor));
            Check.Equal((true, "r", "r", descriptor.Layout), (pipeline.IsValid, pipeline.Label, backend.Asked[^1].Label, pipeline.Layout), "What it is if another thread creates it");
            AssertPlan([], new(), null, new(), Target);

            // Everything that can be said about one. What the application does with its own lists afterwards makes no difference.
            GpuVertexAttribute[] attributes = [new(GpuVertexFormat.Float32x3, 0, 3), new(GpuVertexFormat.Unorm8x4, 12, 1)];
            GpuVertexBufferLayout?[] buffers = [null, new() { ArrayStride = 16, StepMode = GpuVertexStepMode.Instance, Attributes = attributes }, null, Vertices(0), null, null];
            GpuColorTargetState?[] targets = [null, Target with { Blend = new(new() { SrcFactor = GpuBlendFactor.SrcAlpha }, new()), WriteMask = GpuColorWrite.Red }, null];
            var primitive = new GpuPrimitiveState { Topology = GpuPrimitiveTopology.TriangleStrip, StripIndexFormat = GpuIndexFormat.Uint16, FrontFace = GpuFrontFace.Cw, CullMode = GpuCullMode.Front, UnclippedDepth = true };
            var depthStencil = new GpuDepthStencilState
            {
                Format = Depth24PlusStencil8, DepthWriteEnabled = true, DepthCompare = GpuCompareFunction.Greater, StencilFront = new() { PassOp = GpuStencilOperation.Zero }, StencilBack = new() { Compare = GpuCompareFunction.Never },
                StencilReadMask = 1, StencilWriteMask = 2, DepthBias = -3, DepthBiasSlopeScale = 4.5f, DepthBiasClamp = 5.5f,
            };
            var multisample = new GpuMultisampleState { Count = 4, Mask = 5 };
            var shape = new Shape { Fragment = "@fragment fn f() -> @location(1) vec4f { return vec4f(); }", Buffers = buffers, Primitive = primitive, DepthStencil = depthStencil, Multisample = multisample, Targets = targets };
            Check.True(device.CreateRenderPipeline(shape.Describe(device)).IsValid, "It is valid.");
            attributes[0] = default;
            buffers[1] = null;
            targets[1] = null;
            AssertPlan(
                [null, new() { ArrayStride = 16, StepMode = GpuVertexStepMode.Instance, Attributes = [new(GpuVertexFormat.Float32x3, 0, 3), new(GpuVertexFormat.Unorm8x4, 12, 1)] }, null, Vertices(0)], primitive,
                new DepthStencilPlan(Depth24PlusStencil8, true, GpuCompareFunction.Greater, depthStencil.StencilFront, depthStencil.StencilBack, 1, 2, -3, 4.5f, 5.5f), multisample,
                null, Target with { Blend = new(new() { SrcFactor = GpuBlendFactor.SrcAlpha }, new()), WriteMask = GpuColorWrite.Red });

            // Without a fragment shader, there are only depths. What is left out about these passes everything, and writes nothing.
            Check.True(device.CreateRenderPipeline(new Shape { Fragment = null, DepthStencil = new() { Format = Depth32Float, DepthWriteEnabled = false } }.Describe(device)).IsValid, "It is valid.");
            AssertPlan([], new(), new DepthStencilPlan(Depth32Float, false, GpuCompareFunction.Always, new(), new(), 0xFFFFFFFF, 0xFFFFFFFF, 0, 0, 0), new());
            Check.True(device.CreateRenderPipeline(new Shape { Fragment = null, DepthStencil = new() { Format = Stencil8 } }.Describe(device)).IsValid, "It is valid.");
            AssertPlan([], new(), new DepthStencilPlan(Stencil8, false, GpuCompareFunction.Always, new(), new(), 0xFFFFFFFF, 0xFFFFFFFF, 0, 0, 0), new());

            Check.Throws<ArgumentNullException>(() => device.CreateRenderPipeline(null!), "No descriptor");
            Check.Throws<ArgumentNullException>(() => device.CreateRenderPipelineAsync(null!), "No descriptor for one that is created aside");
        }

        AssertClean(backend);

        void AssertPlan(GpuVertexBufferLayout?[] buffers, GpuPrimitiveState primitive, DepthStencilPlan? depthStencil, GpuMultisampleState multisample, params GpuColorTargetState?[] targets)
        {
            var plan = (RenderPipelinePlan)backend.Asked[^1].Plan;
            Check.Equal(string.Join('\n', buffers.Select(Show)), string.Join('\n', plan.VertexBuffers.Select(Show)), "The vertex buffers that the backend was asked for");
            Check.Equal((primitive, depthStencil, multisample), (plan.Primitive, plan.DepthStencil, plan.Multisample), "The states that the backend was asked for");
            Check.Equal(string.Join('\n', (object?[])targets), string.Join('\n', plan.Targets), "The color targets that the backend was asked for");
        }

        static string Show(GpuVertexBufferLayout? buffer) => buffer is null ? "none" : $"{buffer.ArrayStride} {buffer.StepMode} {string.Join(", ", buffer.Attributes)}";
    }

    /// <summary>A rule for render pipelines.</summary>
    /// <param name="Problem">What the device says of a pipeline that breaks it.</param>
    /// <param name="Wrong">One that breaks this rule and no other.</param>
    /// <param name="Right">One that differs only a little, and is right.</param>
    /// <param name="Features">What the device has.</param>
    /// <param name="Missing">What it has to have on top of that for the right one.</param>
    private sealed record Rule(string Problem, Shape Wrong, Shape Right, GpuFeatures Features = GpuFeatures.None, GpuFeatures Missing = GpuFeatures.None);

    private static IEnumerable<Rule> GetVertexRules()
    {
        const string taking = "@vertex fn v(@location(3) a : vec2f) -> @builtin(position) vec4f { return vec4f(); }";
        const string reading = "@group(0) @binding(0) var<uniform> u : f32; @vertex fn v() -> @builtin(position) vec4f { return vec4f(u); }", showing = "@group(0) @binding(0) var<uniform> u : f32; @fragment fn f() -> @location(0) vec4f { return vec4f(u); }";
        yield return new("The shader has 'u' in binding 0 of group 0, and the layout of the pipeline has nothing there.", new() { Vertex = reading }, new() { Vertex = reading, Groups = 1 });
        yield return new("The shader has 'u' in binding 0 of group 0, and the layout of the pipeline has nothing there.", new() { Fragment = showing }, new() { Fragment = showing, Groups = 1 });
        GpuVertexAttribute first = new(GpuVertexFormat.Float32, 0, 0);
        yield return new("It has 9 vertex buffers, and maxVertexBuffers is 8.", new() { Buffers = new GpuVertexBufferLayout?[9] }, new() { Buffers = new GpuVertexBufferLayout?[8] });
        yield return new("Vertex buffer 1 has a vertex every 2052 bytes, and maxVertexBufferArrayStride is 2048.", new() { Buffers = [null, Vertices(2052)] }, new() { Buffers = [null, Vertices(2048)] });
        yield return new("Vertex buffer 0 has a vertex every 6 bytes, and that has to be a multiple of 4.", new() { Buffers = [Vertices(6)] }, new() { Buffers = [Vertices(8)] });
        yield return new("The attribute at location 0 has 4 bytes from 8 on, and a vertex in buffer 0 can have 8.", new() { Buffers = [Vertices(8, first with { Offset = 8 })] }, new() { Buffers = [Vertices(8, first with { Offset = 4 })] });
        yield return new("The attribute at location 0 has 16 bytes from 4 on, and a vertex in buffer 0 can have 16.", new() { Buffers = [Vertices(16, new GpuVertexAttribute(GpuVertexFormat.Sint32x4, 4, 0))] }, new() { Buffers = [Vertices(20, new GpuVertexAttribute(GpuVertexFormat.Sint32x4, 4, 0))] });
        // If all vertices are the same one, there is room up to the limit.
        yield return new("The attribute at location 0 has 4 bytes from 2048 on, and a vertex in buffer 0 can have 2048.", new() { Buffers = [Vertices(0, first with { Offset = 2048 })] }, new() { Buffers = [Vertices(0, first with { Offset = 2044 })] });
        yield return new("The attribute at location 0 has 4 bytes from 18446744073709551612 on, and a vertex in buffer 0 can have 2048.", new() { Buffers = [Vertices(0, first with { Offset = ulong.MaxValue - 3 })] }, new() { Buffers = [Vertices(0, first)] });
        yield return new("The attribute at location 0 begins at 2. With the format Float32, that has to be a multiple of 4.", new() { Buffers = [Vertices(8, first with { Offset = 2 })] }, new() { Buffers = [Vertices(8, first with { Offset = 4 })] });
        yield return new("There is an attribute at location 16, and that has to be less than maxVertexAttributes, which is 16.", new() { Buffers = [Vertices(4, first with { ShaderLocation = 16 })] }, new() { Buffers = [Vertices(4, first with { ShaderLocation = 15 })] });
        yield return new("There is more than one attribute at location 0.", new() { Buffers = [Vertices(4, first), null, Vertices(4, first)] }, new() { Buffers = [Vertices(4, first), null, Vertices(4, first with { ShaderLocation = 1 })] });
        yield return new("There is more than one attribute at location 0.", new() { Buffers = [Vertices(4, first, first)] }, new() { Buffers = [Vertices(4, first, first with { ShaderLocation = 1 })] });
        yield return new(
            "The vertex shader takes 'a' from location 3, and there is no attribute.",
            new() { Vertex = taking, Buffers = [Vertices(4, first with { ShaderLocation = 2 })] }, new() { Vertex = taking, Buffers = [Vertices(0), Vertices(4, first with { ShaderLocation = 3 })] });
        yield return new(
            "The vertex shader takes 'a' from location 3 as F32, and the attribute has the format Uint32x2.",
            new() { Vertex = taking, Buffers = [Vertices(8, new GpuVertexAttribute(GpuVertexFormat.Uint32x2, 0, 3))] }, new() { Vertex = taking, Buffers = [Vertices(8, new GpuVertexAttribute(GpuVertexFormat.Unorm8x4, 0, 3))] });
    }

    private static IEnumerable<Rule> GetFragmentRules()
    {
        const string two = "enable dual_source_blending; struct o { @location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f } @fragment fn f() -> o { return o(); }";
        string writing(int location, string type = "vec4f") => $"@fragment fn f() -> @location({location}) {type} {{ return {type}(); }}";
        string named(string type) => $"struct o {{ @location(0) color : {type} }} @fragment fn f() -> o {{ return o(); }}";
        GpuBlendState plain = new(new(), new()), second = new(new() { SrcFactor = GpuBlendFactor.Src1 }, new());
        yield return new("It has 9 color targets, and maxColorAttachments is 8.", new() { Targets = [Target, .. new GpuColorTargetState?[8]] }, new() { Targets = [Target, .. new GpuColorTargetState?[7]] });
        yield return new("The fragment shader writes its result to location 8, and that has to be less than maxColorAttachments, which is 8.", new() { Fragment = writing(8), Targets = [Masked] }, new() { Fragment = writing(7), Targets = [Masked] });

        yield return new("Color target 1 has the format Depth24Plus, and no color can be drawn to that.", new() { Targets = [Target, new() { Format = Depth24Plus }] }, new() { Targets = [Target, Masked] });
        yield return new("Color target 0 has the format Rgb9e5Ufloat, and no color can be drawn to that.", new() { Targets = [new() { Format = Rgb9e5Ufloat }] }, new() { Targets = [new() { Format = Rgb10a2Unorm }] });
        yield return new("Color target 0 has the format Rg11b10Ufloat, and no color can be drawn to that on a device without rg11b10ufloat-renderable.", new() { Targets = [new() { Format = Rg11b10Ufloat }] }, new() { Targets = [new() { Format = Rg11b10Ufloat }] }, Missing: GpuFeatures.Rg11b10UfloatRenderable);
        yield return new("The write mask of color target 0 has bits that stand for nothing: 0x10.", new() { Targets = [Target with { WriteMask = (GpuColorWrite)0x11 }] }, new() { Targets = [Target with { WriteMask = (GpuColorWrite)0x1 }] });

        yield return new("Color target 0 has the format Rgba8Uint, which cannot be blended.", new() { Fragment = writing(0, "vec4u"), Targets = [new() { Format = Rgba8Uint, Blend = plain }] }, new() { Fragment = writing(0, "vec4u"), Targets = [new() { Format = Rgba8Uint }] });
        yield return new("Color target 0 has the format R32Float, which cannot be blended on a device without float32-blendable.", new() { Targets = [new() { Format = R32Float, Blend = plain }] }, new() { Targets = [new() { Format = R32Float, Blend = plain }] }, Missing: GpuFeatures.Float32Blendable);
        yield return new(
            "Color target 0 is blended with Min, so both factors have to be One, and they are One and Zero.",
            new() { Targets = [Target with { Blend = new(new() { Operation = GpuBlendOperation.Min }, new()) }] }, new() { Targets = [Target with { Blend = new(new() { Operation = GpuBlendOperation.Min, DstFactor = GpuBlendFactor.One }, new()) }] });
        yield return new(
            "Color target 0 is blended with Max, so both factors have to be One, and they are Dst and One.",
            new() { Targets = [Target with { Blend = new(new(), new() { Operation = GpuBlendOperation.Max, SrcFactor = GpuBlendFactor.Dst, DstFactor = GpuBlendFactor.One }) }] },
            new() { Targets = [Target with { Blend = new(new(), new() { Operation = GpuBlendOperation.Subtract, SrcFactor = GpuBlendFactor.Dst, DstFactor = GpuBlendFactor.One }) }] });

        yield return new("The fragment shader writes 'color' to color target 0 as U32, and the format there is Rgba8Unorm.", new() { Fragment = named("vec4u") }, new() { Fragment = named("vec4f") });
        // A target that nothing is written to has to fit as well.
        yield return new("The fragment shader writes its result to color target 0 as I32, and the format there is Rgba8Uint.", new() { Fragment = writing(0, "vec4i"), Targets = [Masked with { Format = Rgba8Uint }] }, new() { Fragment = writing(0, "vec4i"), Targets = [Masked with { Format = Rgba8Sint }] });
        yield return new("The fragment shader writes 'color' to color target 0 with 3 components, and the format Rgba8Unorm has 4.", new() { Fragment = named("vec3f") }, new() { Fragment = named("vec3f"), Targets = [new() { Format = Rg8Unorm }] });
        yield return new("The fragment shader writes 'color' to color target 0 with 1 component, and the format Rg8Unorm has 2.", new() { Fragment = named("f32"), Targets = [new() { Format = Rg8Unorm }] }, new() { Fragment = named("f32"), Targets = [new() { Format = R8Unorm }] });
        yield return new(
            "The fragment shader writes 'color' to color target 0 with 2 components. To be blended with One and OneMinusSrcAlpha, it needs alpha as well, which is the fourth.",
            new() { Fragment = named("vec2f"), Targets = [new() { Format = Rg8Unorm, Blend = new(new() { DstFactor = GpuBlendFactor.OneMinusSrcAlpha }, new()) }] },
            new() { Fragment = named("vec2f"), Targets = [new() { Format = Rg8Unorm, Blend = new(new(), new() { DstFactor = GpuBlendFactor.OneMinusSrcAlpha }) }] });
        // Even if there is a third component, that is no alpha.
        yield return new(
            "The fragment shader writes 'color' to color target 0 with 3 components. To be blended with SrcAlphaSaturated and Zero, it needs alpha as well, which is the fourth.",
            new() { Fragment = named("vec3f"), Targets = [new() { Format = Rg8Unorm, Blend = new(new() { SrcFactor = GpuBlendFactor.SrcAlphaSaturated }, new()) }] },
            new() { Fragment = named("vec4f"), Targets = [new() { Format = Rg8Unorm, Blend = new(new() { SrcFactor = GpuBlendFactor.SrcAlphaSaturated }, new()) }] });
        yield return new("The fragment shader writes nothing to color target 1. So the write mask has to be None, and it is Green.", new() { Targets = [Target, Target with { WriteMask = GpuColorWrite.Green }] }, new() { Targets = [Target, Masked] });

        yield return new("It blends with a second color, so there can be only one color target, and there are 2.", new() { Fragment = two, Targets = [Target with { Blend = second }, null] }, new() { Fragment = two, Targets = [Target with { Blend = second }] }, GpuFeatures.DualSourceBlending);
        yield return new("It blends with a second color, and the fragment shader has none, which would be an output with '@blend_src(1)'.", new() { Targets = [Target with { Blend = second }] }, new() { Fragment = two, Targets = [Target] }, GpuFeatures.DualSourceBlending);

        // Each color begins at a multiple of its own alignment. So it can matter in which order they come.
        GpuColorTargetState?[] targets(params GpuTextureFormat[] formats) => [.. formats.Select(static format => Masked with { Format = format })];
        yield return new(
            "A sample of all color targets counts for 33 bytes, and maxColorAttachmentBytesPerSample is 32.",
            new() { Targets = targets(R8Unorm, R32Float, Rgba8Unorm, Rgba32Float, R8Unorm) }, new() { Targets = targets(R32Float, Rgba8Unorm, Rgba32Float, R8Unorm, R8Unorm) });
        yield return new("A sample of all color targets counts for 48 bytes, and maxColorAttachmentBytesPerSample is 32.", new() { Targets = [.. targets(Rgba32Float), null, .. targets(Rgba32Float, Rgba32Float)] }, new() { Targets = [.. targets(Rgba32Float), null, .. targets(Rgba32Float)] });
    }

    private static IEnumerable<Rule> GetRemainingRules()
    {
        const string deep = "@fragment fn f() -> @builtin(frag_depth) f32 { return 0; }", masking = "struct o { @location(0) c : vec4f, @builtin(sample_mask) m : u32 } @fragment fn f() -> o { return o(); }";
        GpuMultisampleState several = new() { Count = 4 }, covering = new() { Count = 4, AlphaToCoverageEnabled = true };
        yield return new("It draws to nothing. There has to be a color target, or DepthStencil.", new() { Fragment = "@fragment fn f() { }", Targets = [null, null] }, new() { Fragment = "@fragment fn f() { }", Targets = [null, null], DepthStencil = Depth });
        yield return new("It draws to nothing. There has to be a color target, or DepthStencil.", new() { Fragment = null }, new() { Fragment = null, DepthStencil = Depth });
        yield return new("The fragment shader writes 'frag_depth', and DepthStencil has no format with depth.", new() { Fragment = deep, Targets = [Masked] }, new() { Fragment = deep, Targets = [Masked], DepthStencil = Depth });
        yield return new("The fragment shader writes 'frag_depth', and DepthStencil has no format with depth.", new() { Fragment = deep, Targets = [], DepthStencil = new() { Format = Stencil8 } }, new() { Fragment = deep, Targets = [], DepthStencil = Depth });

        yield return new("Only strips have a StripIndexFormat, and not TriangleList.", new() { Primitive = new() { StripIndexFormat = GpuIndexFormat.Uint16 } }, new() { Primitive = new() { Topology = GpuPrimitiveTopology.TriangleStrip, StripIndexFormat = GpuIndexFormat.Uint16 } });
        yield return new("Only strips have a StripIndexFormat, and not LineList.", new() { Primitive = new() { Topology = GpuPrimitiveTopology.LineList, StripIndexFormat = GpuIndexFormat.Uint32 } }, new() { Primitive = new() { Topology = GpuPrimitiveTopology.LineStrip, StripIndexFormat = GpuIndexFormat.Uint32 } });
        yield return new("There is no UnclippedDepth on a device without depth-clip-control.", new() { Primitive = new() { UnclippedDepth = true } }, new() { Primitive = new() { UnclippedDepth = true } }, Missing: GpuFeatures.DepthClipControl);

        foreach (GpuPrimitiveTopology topology in new[] { GpuPrimitiveTopology.PointList, GpuPrimitiveTopology.LineList, GpuPrimitiveTopology.LineStrip })
        {
            foreach (GpuDepthStencilState biased in new[] { Depth with { DepthBias = -1 }, Depth with { DepthBiasSlopeScale = 0.5f }, Depth with { DepthBiasClamp = 1 }, Depth with { DepthBiasClamp = float.NaN } })
            {
                yield return new(
                    $"Only triangles have a DepthBias, a DepthBiasSlopeScale and a DepthBiasClamp. With {topology}, these have to be 0.",
                    new() { Primitive = new() { Topology = topology }, DepthStencil = biased }, biased.DepthBias == 0 ? new() { Primitive = new() { Topology = topology }, DepthStencil = Depth } : new() { DepthStencil = biased });
            }
        }

        yield return new("A pixel has 1 sample or 4, and not 2.", new() { Multisample = new() { Count = 2 } }, new() { Multisample = several });
        yield return new("A pixel has 1 sample or 4, and not 0.", new() { Multisample = new() { Count = 0 } }, new() { Multisample = new() { Count = 1 } });
        yield return new("AlphaToCoverageEnabled takes several samples for each pixel, and there is 1.", new() { Multisample = covering with { Count = 1 } }, new() { Multisample = covering });
        yield return new("AlphaToCoverageEnabled takes the alpha of color target 0, and there is no such target.", new() { Multisample = covering, Fragment = null, DepthStencil = Depth }, new() { Multisample = several, Fragment = null, DepthStencil = Depth });
        yield return new(
            "AlphaToCoverageEnabled takes the alpha of color target 0, and there is no such target.",
            new() { Multisample = covering, Fragment = "@fragment fn f() -> @location(1) vec4f { return vec4f(); }", Targets = [null, Target] }, new() { Multisample = covering, Fragment = "@fragment fn f() -> @location(1) vec4f { return vec4f(); }", Targets = [Masked, Target] });
        yield return new("AlphaToCoverageEnabled takes the alpha of color target 0, and its format Rg8Unorm has none.", new() { Multisample = covering, Targets = [new() { Format = Rg8Unorm }] }, new() { Multisample = covering, Targets = [new() { Format = Bgra8Unorm }] });
        yield return new(
            "AlphaToCoverageEnabled takes the alpha of color target 0, and its format Rgba32Float cannot be blended on a device without float32-blendable.",
            new() { Multisample = covering, Targets = [new() { Format = Rgba32Float }] }, new() { Multisample = covering, Targets = [new() { Format = Rgba32Float }] }, Missing: GpuFeatures.Float32Blendable);
        yield return new("AlphaToCoverageEnabled decides which samples are drawn, so the fragment shader cannot write 'sample_mask'.", new() { Multisample = covering, Fragment = masking }, new() { Multisample = several, Fragment = masking });
    }

    private static IEnumerable<Rule> GetLinkRules()
    {
        string vertex(params string[] outputs) => $"enable clip_distances; struct o {{ @builtin(position) p : vec4f, {string.Join(", ", outputs)} }} @vertex fn v() -> o {{ return o(); }}";
        string fragment(params string[] inputs) => $"struct i {{ {string.Join(", ", inputs)} }} @fragment fn f(a : i) -> @location(0) vec4f {{ return vec4f(); }}";
        string[] many(int count) => [.. Enumerable.Range(0, count).Select(static number => $"@location({number}) x{number} : f32")];
        const GpuFeatures Clip = GpuFeatures.ClipDistances;
        GpuPrimitiveState points = new() { Topology = GpuPrimitiveTopology.PointList };
        yield return new("The vertex shader writes 'a' to location 16, and that has to be less than 16. maxInterStageShaderVariables is 16.", new() { Vertex = vertex("@location(16) a : f32") }, new() { Vertex = vertex("@location(15) a : f32") }, Clip);
        yield return new(
            "The vertex shader writes 'a' to location 14, and that has to be less than 14. maxInterStageShaderVariables is 16, and 'clip_distances' takes 2 of them.",
            new() { Vertex = vertex("@location(14) a : f32", "@builtin(clip_distances) c : array<f32, 5>") }, new() { Vertex = vertex("@location(14) a : f32", "@builtin(clip_distances) c : array<f32, 4>") }, Clip);

        // For triangles, this follows from the locations. Only points need a place without that.
        yield return new("The vertex shader has 16 outputs with a location, and there is room for 15. maxInterStageShaderVariables is 16, and points and 'clip_distances' take some of them.", new() { Vertex = vertex(many(16)), Primitive = points }, new() { Vertex = vertex(many(16)), Primitive = new() { Topology = GpuPrimitiveTopology.LineList } }, Clip);
        yield return new(
            "The vertex shader has 15 outputs with a location, and there is room for 14. maxInterStageShaderVariables is 16, and points and 'clip_distances' take some of them.",
            new() { Vertex = vertex([.. many(15), "@builtin(clip_distances) c : array<f32, 1>"]), Primitive = points }, new() { Vertex = vertex([.. many(14), "@builtin(clip_distances) c : array<f32, 1>"]), Primitive = points }, Clip);
        yield return new(
            "The fragment shader has 16 inputs with a location, and there is room for 15. maxInterStageShaderVariables is 16, and some built-in values take one of them each.",
            new() { Vertex = vertex(many(16)), Fragment = fragment([.. many(16), "@builtin(front_facing) b : bool"]) }, new() { Vertex = vertex(many(16)), Fragment = fragment([.. many(15), "@builtin(front_facing) b : bool"]) }, Clip);

        // What the vertex shader gives in vain is no mistake.
        yield return new("The fragment shader takes 'a' from location 2, and the vertex shader writes nothing there.", new() { Vertex = vertex("@location(1) a : f32"), Fragment = fragment("@location(2) a : f32") }, new() { Vertex = vertex("@location(1) a : f32", "@location(2) b : f32"), Fragment = fragment("@location(2) a : f32") }, Clip);
        yield return new("The fragment shader takes 'a' from location 1 as 2 components of F32, and the vertex shader writes F32 there.", new() { Vertex = vertex("@location(1) a : f32"), Fragment = fragment("@location(1) a : vec2f") }, new() { Vertex = vertex("@location(1) a : vec2f"), Fragment = fragment("@location(1) a : vec2f") }, Clip);
        yield return new(
            "The fragment shader takes 'a' from location 1 as I32, and the vertex shader writes U32 there.",
            new() { Vertex = vertex("@location(1) @interpolate(flat) a : u32"), Fragment = fragment("@location(1) @interpolate(flat) a : i32") }, new() { Vertex = vertex("@location(1) @interpolate(flat) a : u32"), Fragment = fragment("@location(1) @interpolate(flat) a : u32") }, Clip);
        foreach ((string wrong, string inFragment, string inVertex) in new[]
        {
            ("@interpolate(linear)", "Linear and Center", "Perspective and Center"), ("@interpolate(perspective, centroid)", "Perspective and Centroid", "Perspective and Center"),
            ("@interpolate(perspective, sample)", "Perspective and Sample", "Perspective and Center"), ("@interpolate(flat)", "Flat and First", "Perspective and Center"),
        })
        {
            yield return new(
                $"The fragment shader takes 'a' from location 1 with the interpolation {inFragment}, and the vertex shader has {inVertex} there.",
                new() { Vertex = vertex("@location(1) a : f32"), Fragment = fragment($"@location(1) {wrong} a : f32") }, new() { Vertex = vertex($"@location(1) {wrong} a : f32"), Fragment = fragment($"@location(1) {wrong} a : f32") }, Clip);
        }

        yield return new(
            "The fragment shader takes 'a' from location 1 with the interpolation Flat and Either, and the vertex shader has Flat and First there.",
            new() { Vertex = vertex("@location(1) @interpolate(flat) a : u32"), Fragment = fragment("@location(1) @interpolate(flat, either) a : u32") }, new() { Vertex = vertex("@location(1) @interpolate(flat) a : u32"), Fragment = fragment("@location(1) @interpolate(flat, first) a : u32") }, Clip);
    }

    private static void PipelinesFollowTheRules()
    {
        foreach (IGrouping<(GpuFeatures Features, GpuFeatures Missing), Rule> rules in GetVertexRules().Concat(GetFragmentRules()).Concat(GetRemainingRules()).Concat(GetLinkRules()).GroupBy(static rule => (rule.Features, rule.Missing)))
        {
            var (instance, device, backend) = OpenDevice(rules.Key.Features);
            using (instance)
            {
                foreach (Rule rule in rules)
                {
                    GpuRenderPipeline? pipeline = null;
                    Check.Equal(rule.Problem, FindProblems(device, rule.Wrong), "All that is wrong with a pipeline");
                    Check.Equal($"The render pipeline \"r\" could not be created. {rule.Problem}", ErrorOf(device, () => pipeline = device.CreateRenderPipeline(rule.Wrong.Describe(device))), "What the device says of it");
                    Check.True(!pipeline!.IsValid, "It is invalid.");
                }

                Check.True(!backend.Asked.Any(static asked => asked.Plan is RenderPipelinePlan), "The backend does not hear of these.");
            }

            AssertClean(backend);
            (instance, device, backend) = OpenDevice(rules.Key.Features | rules.Key.Missing);
            using (instance)
            {
                foreach (Rule rule in rules)
                    Check.Equal(null, ErrorOf(device, () => device.CreateRenderPipeline(rule.Right.Describe(device))), $"What is wrong with the counterpart to \"{rule.Problem}\"");
            }

            AssertClean(backend);
        }
    }

    private static void ConstantsBelongToTheirStage()
    {
        const string code = "override o = 1;\n@vertex fn v() -> @builtin(position) vec4f { return vec4f(f32(4 / o)); }\n@fragment fn f() -> @location(0) vec4f { return vec4f(f32(8 / o)); }";
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuShaderModule module = device.CreateShaderModule(new() { Label = "m", Code = code });
            foreach ((double inVertex, double inFragment, string? place) in new[] { (2, 3, null), (0, 3, "line 2, column 67"), (2, 0, "line 3, column 63"), (0, 0, "line 2, column 67") })
            {
                var descriptor = new GpuRenderPipelineDescriptor
                {
                    Label = "r",
                    Vertex = new() { Module = module, Constants = new Dictionary<string, double> { ["o"] = inVertex } },
                    Fragment = new() { Module = module, Constants = new Dictionary<string, double> { ["o"] = inFragment }, Targets = [Target] },
                };
                string? expected = place is null ? null : $"The render pipeline \"r\" could not be created. A whole number cannot be divided by 0. Here, 'o' is 0. This is in {place} of the shader module \"m\".", failure = null;
                Check.Equal(expected, ErrorOf(device, () => device.CreateRenderPipeline(descriptor)), $"What the device says of {inVertex} and {inFragment}");
                try
                {
                    Check.True(Loop.Run(() => device.CreateRenderPipelineAsync(descriptor)).IsValid, "It is valid.");
                }
                catch (GpuPipelineException exception)
                {
                    failure = exception.Message;
                }

                Check.Equal(expected, failure, $"What the task says of {inVertex} and {inFragment}");
            }
        }

        AssertClean(backend);
    }

    private static void GroupsAndBuffersShareALimit()
    {
        // With the other limits at their defaults, nobody gets that far.
        var (instance, device, backend) = OpenDevice(limits: new GpuSupportedLimits { MaxBindGroups = 20, MaxVertexBuffers = 20, MaxBindGroupsPlusVertexBuffers = 24 });
        using (instance)
        {
            foreach ((int groups, int buffers) in new[] { (20, 4), (4, 20), (20, 5), (5, 20) })
            {
                // Only the last of each has anything in it, and empty places behind it do not count.
                string problem = groups + buffers == 24 ? "" : $"It has {groups} bind groups and {buffers} vertex buffers. Together, that is more than maxBindGroupsPlusVertexBuffers, which is 24.";
                Check.Equal(problem, FindProblems(device, new() { Groups = groups, Buffers = [.. new GpuVertexBufferLayout?[buffers - 1], Vertices(0), .. new GpuVertexBufferLayout?[20 - buffers]] }), $"What is wrong with {groups} bind groups and {buffers} vertex buffers");
            }
        }

        AssertClean(backend);
    }

    private static void VertexFormatsFitShaders()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.ShaderF16);
        using (instance)
        {
            // The first part of a name says what a shader gets, and the rest how many bytes there are.
            foreach (GpuVertexFormat format in Enum.GetValues<GpuVertexFormat>())
            {
                string name = format.ToString().ToLowerInvariant();
                string[] fitting = name[0] == 's' && name[1] == 'i' ? ["i32"] : name.StartsWith("uint", StringComparison.Ordinal) ? ["u32"] : ["f32", "f16"];
                foreach (string scalar in new[] { "f32", "f16", "i32", "u32" })
                {
                    foreach (string type in new[] { scalar, $"vec2<{scalar}>", $"vec3<{scalar}>", $"vec4<{scalar}>" })
                    {
                        string problems = FindProblems(device, new() { Vertex = $"enable f16; @vertex fn v(@location(0) a : {type}) -> @builtin(position) vec4f {{ return vec4f(); }}", Buffers = [Vertices(0, new GpuVertexAttribute(format, 0, 0))] });
                        Check.Equal(fitting.Contains(scalar) ? "" : $"The vertex shader takes 'a' from location 0 as {scalar.ToUpperInvariant()}, and the attribute has the format {format}.", problems, $"What is wrong with {format} as {type}");
                    }
                }

                string digits = string.Concat(name.Where(static letter => char.IsAsciiDigit(letter) || letter == 'x'));
                uint bytes = name.Contains("10", StringComparison.Ordinal) ? 4 : digits.Split('x') is [var bits, var count] ? uint.Parse(bits) / 8 * uint.Parse(count) : uint.Parse(digits) / 8;
                Check.Equal(bytes, VertexFormats.Get(format).Bytes, $"The bytes of {format}");
            }
        }

        AssertClean(backend);
    }

    private static void AttributesAreAligned()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            foreach ((GpuVertexFormat format, uint alignment) in new[]
            {
                (GpuVertexFormat.Uint8, 1u), (GpuVertexFormat.Snorm8x2, 2u), (GpuVertexFormat.Unorm8x4, 4u), (GpuVertexFormat.Float16, 2u), (GpuVertexFormat.Float16x2, 4u), (GpuVertexFormat.Float32x3, 4u), (GpuVertexFormat.Unorm10_10_10_2, 4u),
            })
            {
                for (uint offset = 0; offset < 9; offset++)
                {
                    string problem = offset % alignment == 0 ? "" : $"The attribute at location 0 begins at {offset}. With the format {format}, that has to be a multiple of {alignment}.";
                    Check.Equal(problem, FindProblems(device, new() { Buffers = [Vertices(64, new GpuVertexAttribute(format, offset, 0))] }), $"What is wrong with {format} at {offset}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void ColorFormatsFitShaders()
    {
        const GpuFeatures All = GpuFeatures.TextureFormatsTier2 | GpuFeatures.Rg11b10UfloatRenderable | GpuFeatures.ShaderF16;
        var (instance, device, backend) = OpenDevice(All);
        using (instance)
        {
            int renderable = 0;
            foreach (GpuTextureFormat format in Enum.GetValues<GpuTextureFormat>().Where(format => device.Features.Has(TextureFormats.Get(format).Feature) && TextureFormats.Get(format).Color is not null && device.Features.Has(TextureFormats.Get(format).Render)))
            {
                renderable++;
                string name = format.ToString();
                string[] fitting = name.EndsWith("Uint", StringComparison.Ordinal) ? ["u32"] : name.EndsWith("Sint", StringComparison.Ordinal) ? ["i32"] : ["f32", "f16"];
                int components = name.StartsWith("Rgb10a2", StringComparison.Ordinal) || name.StartsWith("Rgba", StringComparison.Ordinal) || name.StartsWith("Bgra", StringComparison.Ordinal) ? 4 : name == "Rg11b10Ufloat" ? 3 : name.StartsWith("Rg", StringComparison.Ordinal) ? 2 : 1;
                foreach (string scalar in new[] { "f32", "f16", "i32", "u32" })
                {
                    for (int count = 1; count <= 4; count++)
                    {
                        string type = count == 1 ? scalar : $"vec{count}<{scalar}>";
                        string problems = FindProblems(device, new() { Fragment = $"enable f16; @fragment fn f() -> @location(0) {type} {{ return {type}(); }}", Targets = [new() { Format = format }] });
                        Check.Equal(fitting.Contains(scalar) && count >= components, problems.Length == 0, $"Whether {type} fits into {format}");
                    }
                }
            }

            Check.Equal(42, renderable, "Formats that colors can be drawn to");
        }

        AssertClean(backend);
    }

    private static void BlendFactorsNeedColors()
    {
        const string one = "@fragment fn f() -> @location(0) vec2f { return vec2f(); }";
        const string two = "enable dual_source_blending; struct o { @location(0) @blend_src(0) a : vec4f, @location(0) @blend_src(1) b : vec4f } @fragment fn f() -> o { return o(); }";
        var (instance, device, backend) = OpenDevice(GpuFeatures.DualSourceBlending);
        using (instance)
        {
            foreach (GpuBlendFactor factor in Enum.GetValues<GpuBlendFactor>())
            {
                string name = factor.ToString();
                bool needsSecond = name.Contains("Src1", StringComparison.Ordinal), needsAlpha = name.Contains("SrcAlpha", StringComparison.Ordinal) || name.Contains("Src1Alpha", StringComparison.Ordinal);
                foreach ((bool isColor, GpuBlendComponent part) in new[] { (true, new GpuBlendComponent { SrcFactor = factor }), (true, new() { DstFactor = factor }), (false, new() { SrcFactor = factor }), (false, new() { DstFactor = factor }) })
                {
                    GpuColorTargetState target = new() { Format = Rg8Unorm, Blend = isColor ? new(part, new()) : new(new(), part) };
                    string problems = FindProblems(device, new() { Fragment = one, Targets = [target] });
                    Check.Equal((needsSecond, needsAlpha && isColor), (problems.Contains("second color", StringComparison.Ordinal), problems.Contains("needs alpha", StringComparison.Ordinal)), $"Whether {part} for {(isColor ? "color" : "alpha")} needs a second color, and alpha");
                    Check.Equal("", FindProblems(device, new() { Fragment = two, Targets = [target] }), $"What is wrong with {part} if both are there");
                }
            }
        }

        AssertClean(backend);
    }

    private static void DepthStencilFollowsTheFormat()
    {
        const string always = "has to be set, because";
        var (instance, device, backend) = OpenDevice(GpuFeatures.Depth32FloatStencil8);
        using (instance)
        {
            GpuStencilFaceState[] faces = [new() { Compare = GpuCompareFunction.Equal }, new() { FailOp = GpuStencilOperation.Zero }, new() { PassOp = GpuStencilOperation.Invert }, new() { DepthFailOp = GpuStencilOperation.Replace }];
            foreach ((GpuTextureFormat format, bool hasDepth, bool hasStencil) in new[]
            {
                (Stencil8, false, true), (Depth16Unorm, true, false), (Depth24Plus, true, false), (Depth32Float, true, false), (Depth24PlusStencil8, true, true), (Depth32FloatStencil8, true, true),
            })
            {
                string noDepth = hasDepth ? "" : $"The format {format} has no depth that could be written or compared.";
                string noStencil = hasStencil ? "" : $"The format {format} has no stencil, so StencilFront and StencilBack have to stay as they are by default.";
                string notSet = hasDepth ? $"The format {format} has depth, so DepthWriteEnabled has to be set." : "";
                GpuDepthStencilState idle = new() { Format = format, DepthWriteEnabled = hasDepth ? false : null };
                Assert("", idle);
                Assert("", idle with { DepthWriteEnabled = false, DepthCompare = GpuCompareFunction.Always, StencilFront = new(), StencilReadMask = 0, StencilWriteMask = 0, DepthBias = 1 });
                Assert(notSet, idle with { DepthWriteEnabled = null });
                foreach (GpuCompareFunction compare in Enum.GetValues<GpuCompareFunction>())
                {
                    Assert(compare == GpuCompareFunction.Always ? "" : noDepth, idle with { DepthCompare = compare });
                    Assert(noDepth, idle with { DepthWriteEnabled = true, DepthCompare = compare });
                }

                Assert(hasDepth ? $"DepthCompare {always} depths are written." : noDepth, idle with { DepthWriteEnabled = true });
                foreach (GpuStencilFaceState face in faces)
                {
                    string undecided = hasDepth && face.DepthFailOp != GpuStencilOperation.Keep ? $"DepthCompare {always} the stencil depends on it." : "";
                    foreach (GpuDepthStencilState state in new[] { idle with { StencilFront = face }, idle with { StencilBack = face } })
                    {
                        Assert(string.Join(" ", new[] { noStencil, undecided }.Where(static text => text.Length > 0)), state);
                        Assert(noStencil, state with { DepthCompare = GpuCompareFunction.Always });
                    }
                }
            }

            Assert("DepthStencil has the format Rgba8Unorm, which has neither depth nor stencil.", new() { Format = Rgba8Unorm });
        }

        AssertClean(backend);

        void Assert(string problem, GpuDepthStencilState state) => Check.Equal(problem, FindProblems(device, new() { DepthStencil = state }), $"What is wrong with {state}");
    }

    private static void BuiltInValuesTakePlaces()
    {
        const GpuFeatures Needed = GpuFeatures.PrimitiveIndex | GpuFeatures.Subgroups;
        var (instance, device, backend) = OpenDevice(Needed);
        using (instance)
        {
            (string Name, string Type, bool Counts)[] values =
            [
                ("position", "vec4f", false), ("front_facing", "bool", true), ("sample_index", "u32", true), ("sample_mask", "u32", true), ("primitive_index", "u32", true), ("subgroup_invocation_id", "u32", true), ("subgroup_size", "u32", true),
            ];
            foreach ((string name, string type, bool counts) in values)
                Assert(counts ? 15 : 16, (name, type));
            Assert(10, [.. values.Select(static value => (value.Name, value.Type))]);

            // What the fragment shader writes does not count, even if it has the same name.
            const string writing = "struct o { @location(0) c : vec4f, @builtin(sample_mask) m : u32 } struct i { INPUTS } @fragment fn f(a : i) -> o { return o(); }";
            Check.Equal("", FindProblems(device, new() { Vertex = Write(16), Fragment = writing.Replace("INPUTS", Locations(16)) }), "What is wrong with a fragment shader that writes 'sample_mask'");
        }

        AssertClean(backend);

        static string Locations(int count) => string.Join(", ", Enumerable.Range(0, count).Select(static number => $"@location({number}) x{number} : vec4f"));

        static string Write(int count) => $"struct o {{ @builtin(position) p : vec4f, {Locations(count)} }} @vertex fn v() -> o {{ return o(); }}";

        void Assert(int room, params (string Name, string Type)[] inputs)
        {
            string others = string.Join(", ", inputs.Select(static (input, number) => $"@builtin({input.Name}) b{number} : {input.Type}"));
            foreach (int count in new[] { room, room + 1 }.Where(static count => count <= 16))
            {
                string fragment = $"enable primitive_index; enable subgroups; struct i {{ {others}, {Locations(count)} }} @fragment fn f(a : i) -> @location(0) vec4f {{ return vec4f(); }}";
                string problem = count > room ? $"The fragment shader has {count} inputs with a location, and there is room for {room}. maxInterStageShaderVariables is 16, and some built-in values take one of them each." : "";
                Check.Equal(problem, FindProblems(device, new() { Vertex = Write(16), Fragment = fragment }), $"What is wrong with {count} inputs and {others}");
            }
        }
    }

    private static void MissingFeaturesAreWrongArguments()
    {
        foreach ((string problem, GpuFeatures missing, Shape shape) in new[]
        {
            ("There is no format R16Unorm on a device without texture-formats-tier1. (Parameter 'format')", GpuFeatures.TextureFormatsTier1, new Shape { Targets = [null, Masked with { Format = R16Unorm }] }),
            ("There is no format Depth32FloatStencil8 on a device without depth32float-stencil8. (Parameter 'format')", GpuFeatures.Depth32FloatStencil8, new Shape { DepthStencil = Depth with { Format = Depth32FloatStencil8 } }),
            ("There is no second color to blend with on a device without dual-source-blending. (Parameter 'descriptor')", GpuFeatures.DualSourceBlending, new Shape { Targets = [Target with { Blend = new(new(), new() { DstFactor = GpuBlendFactor.OneMinusSrc1Alpha }) }] }),
        })
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                // It does not matter what else is wrong, and there is no error of the device.
                Shape wrong = shape with { Multisample = new() { Count = 3 } };
                Check.Equal(null, ErrorOf(device, () => Check.Equal(problem, Catch(() => device.CreateRenderPipeline(wrong.Describe(device))), "What is thrown")), "What the device says");
                Check.Equal(problem, Catch(() => Loop.Run(() => device.CreateRenderPipelineAsync(wrong.Describe(device)))), "What the task fails with");
                Check.True(!backend.Asked.Any(static asked => asked.Plan is RenderPipelinePlan), "The backend does not hear of it.");
            }

            AssertClean(backend);
            (instance, device, backend) = OpenDevice(missing);
            using (instance)
                Check.Equal(null, Catch(() => device.CreateRenderPipeline(shape.Describe(device))), "What is thrown if the device has the feature");
            AssertClean(backend);
        }

        static string? Catch(Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (ArgumentException exception)
            {
                return exception.Message;
            }
        }
    }
}
