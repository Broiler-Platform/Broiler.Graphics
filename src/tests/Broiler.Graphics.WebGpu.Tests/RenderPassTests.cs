using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Render passes: what they draw to, what can be set in them, and what becomes of the textures. <see cref="DrawTests"/> has the draws.</summary>
internal static class RenderPassTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a render pass arrives at the backend with nothing left open", PassIsAsDescribed));
        tests.Add(("each rule for what a render pass draws to can be broken alone, and what comes nearest to that is right", AttachmentsFollowTheRules));
        tests.Add(("a color to clear with has to be one that a texel can have", ClearColorsFitTheFormat));
        tests.Add(("each rule for commands in a render pass can be broken alone, and what comes nearest to that is right", CommandsFollowTheRules));
        tests.Add(("whatever is set in a render pass counts for all of it, even if no draw uses it", UsesCountForTheWholePass));
        tests.Add(("what one pass discards and the next one reads is cleared between the two", DiscardedThingsAreCleared));
        tests.Add(("a slice of a 3D texture that is discarded is cleared right away, if others stay", DiscardedSlicesAreCleared));
        tests.Add(("what a render pass uses and nobody has written is cleared before it, unless the pass clears it", UnwrittenThingsAreCleared));
    }

    private static GpuRenderPassDescriptor Pass(GpuRenderPassColorAttachment?[] colors, GpuRenderPassDepthStencilAttachment? depthStencil = null, GpuQuerySet? queries = null, ulong mostDraws = 50_000_000) =>
        new() { Label = "p", ColorAttachments = colors, DepthStencilAttachment = depthStencil, OcclusionQuerySet = queries, MaxDrawCount = mostDraws };

    /// <summary>Both parts of a format with depth and stencil. They are cleared first.</summary>
    private static GpuRenderPassDepthStencilAttachment Both(GpuTextureView view, GpuLoadOp load = GpuLoadOp.Clear, GpuStoreOp store = GpuStoreOp.Store) =>
        new() { View = view, DepthClearValue = 1, DepthLoadOp = load, DepthStoreOp = store, StencilLoadOp = load, StencilStoreOp = store };

    private static GpuRenderPassDepthStencilAttachment Depth(GpuTextureView view, GpuLoadOp load = GpuLoadOp.Clear, GpuStoreOp store = GpuStoreOp.Store) =>
        new() { View = view, DepthClearValue = 1, DepthLoadOp = load, DepthStoreOp = store };

    private static GpuRenderPassDepthStencilAttachment Stencil(GpuTextureView view, GpuLoadOp load = GpuLoadOp.Clear, GpuStoreOp store = GpuStoreOp.Store) =>
        new() { View = view, StencilLoadOp = load, StencilStoreOp = store };

    private static void PassIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TimestampQuery);
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTexture color = make.Texture("color", Rgba8Unorm), several = make.Texture("several", Rgba8Unorm, samples: 4), volume = make.Texture("volume", Rgba8Uint, 32, 32, 8, 2, dimension: GpuTextureDimension.D3);
            GpuTexture both = make.Texture("both", Depth24PlusStencil8), depth = make.Texture("depth", Depth32Float), samples = make.Texture("samples", Depth24PlusStencil8, samples: 4), stencil = make.Texture("stencil", Stencil8);
            GpuQuerySet times = make.Queries("times", GpuQueryType.Timestamp), queries = make.Queries("queries");

            // What is left out has a default, and the backend gets that.
            Assert(new() { ColorAttachments = [new() { View = View(color), LoadOp = GpuLoadOp.Clear, StoreOp = GpuStoreOp.Store }] }, """
                UseTexture("color", level 0, layer 0, ColorAttachment)
                BeginRenderPass("", 16 x 16)
                    color 0: "view of color", Clear to (0, 0, 0, 0), Store
                    SetViewport(0, 0, 16, 16, 0, 1)
                    SetScissorRect(0, 0, 16, 16)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                EndRenderPass()

                """);

            // Empty places at the end make no difference. What nobody asks for does not reach the backend: here this is the color, because nothing is cleared.
            Assert(
                new()
                {
                    Label = "p",
                    ColorAttachments = [null, Color(View(several), GpuLoadOp.Load, GpuStoreOp.Discard, resolve: View(color)) with { ClearValue = new(1, 2, 3, 4) }, null, Color(View(make.Texture("more", R8Unorm, samples: 4))) with { ClearValue = new(0.25, 2, -3, 1e38) }, null],
                    DepthStencilAttachment = new() { View = View(samples), DepthClearValue = 0.5f, DepthLoadOp = GpuLoadOp.Clear, DepthStoreOp = GpuStoreOp.Store, StencilClearValue = 0x1FE, StencilLoadOp = GpuLoadOp.Clear, StencilStoreOp = GpuStoreOp.Discard },
                    OcclusionQuerySet = queries,
                    TimestampWrites = new() { QuerySet = times, BeginningOfPassWriteIndex = 2, EndOfPassWriteIndex = 0 },
                },
                """
                WriteTimestamp("times", 2)
                ClearTexture("several", level 0, layer 0)
                UseTexture("several", level 0, layer 0, ColorAttachment)
                UseTexture("color", level 0, layer 0, ColorAttachment)
                UseTexture("more", level 0, layer 0, ColorAttachment)
                UseTexture("samples", level 0, layer 0, DepthOnly, DepthStencilAttachment)
                UseTexture("samples", level 0, layer 0, StencilOnly, DepthStencilAttachment)
                BeginRenderPass("p", 16 x 16)
                    color 1: "view of several", Load, Discard, resolve to "view of color"
                    color 3: "view of more", Clear to (0.25, 2, -3, 1E+38), Store
                    depth: "view of samples", Clear to 0.5, Store
                    stencil: "view of samples", Clear to 254, Discard
                    occlusion queries: "queries"
                    SetViewport(0, 0, 16, 16, 0, 1)
                    SetScissorRect(0, 0, 16, 16)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                EndRenderPass()
                WriteTimestamp("times", 0)

                """);

            // The size is that of the mip level. What comes behind the point of an integer is left out.
            GpuTextureView level = View(volume, 1);
            Assert(
                Pass([Color(level, slice: 3) with { ClearValue = new(7.9, 255, 4294967295.5, -0.5) }, Color(level, slice: 1) with { LoadOp = GpuLoadOp.Load }], Both(View(both), GpuLoadOp.Load)),
                """
                ClearTexture("volume", level 1, layer 0)
                ClearTexture("both", level 0, layer 0, DepthOnly)
                ClearTexture("both", level 0, layer 0, StencilOnly)
                UseTexture("volume", level 1, layer 0, ColorAttachment)
                UseTexture("both", level 0, layer 0, DepthStencilAttachment)
                BeginRenderPass("p", 16 x 16)
                    color 0: "view of volume", slice 3, Clear to (7, 255, 4294967295, -0), Store
                    color 1: "view of volume", slice 1, Load, Store
                    depth: "view of both", Load, Store
                    stencil: "view of both", Load, Store
                    SetViewport(0, 0, 16, 16, 0, 1)
                    SetScissorRect(0, 0, 16, 16)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                EndRenderPass()

                """);

            // Only depth, and only stencil. Without queries in it, a query set is as good as none.
            Assert(Pass([], Depth(View(depth), store: GpuStoreOp.Discard), make.Queries("none", count: 0)), """
                UseTexture("depth", level 0, layer 0, DepthStencilAttachment)
                BeginRenderPass("p", 16 x 16)
                    depth: "view of depth", Clear to 1, Discard
                    stencil: "view of depth", read-only
                    SetViewport(0, 0, 16, 16, 0, 1)
                    SetScissorRect(0, 0, 16, 16)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                EndRenderPass()

                """);
            Assert(Pass([null, null], new() { View = View(both), DepthReadOnly = true, StencilLoadOp = GpuLoadOp.Load, StencilStoreOp = GpuStoreOp.Store }), """
                UseTexture("both", level 0, layer 0, DepthOnly, DepthStencilRead)
                UseTexture("both", level 0, layer 0, StencilOnly, DepthStencilAttachment)
                BeginRenderPass("p", 16 x 16)
                    depth: "view of both", read-only
                    stencil: "view of both", Load, Store
                    SetViewport(0, 0, 16, 16, 0, 1)
                    SetScissorRect(0, 0, 16, 16)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                EndRenderPass()

                """);
            Assert(Pass([], new() { View = View(stencil), StencilReadOnly = true }), """
                ClearTexture("stencil", level 0, layer 0)
                UseTexture("stencil", level 0, layer 0, DepthStencilRead)
                BeginRenderPass("p", 16 x 16)
                    depth: "view of stencil", read-only
                    stencil: "view of stencil", read-only
                    SetViewport(0, 0, 16, 16, 0, 1)
                    SetScissorRect(0, 0, 16, 16)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                EndRenderPass()

                """);

            void Assert(GpuRenderPassDescriptor descriptor, string expected)
            {
                string found = make.Run(backend, encoder =>
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(descriptor);
                    Check.Equal((descriptor.Label, device, true, $"render pass {(descriptor.Label == "" ? "without a label" : "\"p\"")}"), (pass.Label, pass.Device, pass.IsValid, $"{pass}"), "The pass");
                    pass.End();
                });
                CommandStreamTests.AssertText(expected, found);
            }
        }

        AssertClean(backend);
    }

    private static void AttachmentsFollowTheRules()
    {
        // This device has no features for more formats to draw to. It has room for 32 bytes, which are two colors with 16 each.
        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureComponentSwizzle);
        var (elsewhere, other, otherBackend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        using (elsewhere)
        {
            var make = new PassThings(device);
            GpuTexture color = make.Texture("color", Rgba8Unorm), second = make.Texture("second", Rgba8Unorm), small = make.Texture("small", Rgba8Unorm, 8, 16), flat = make.Texture("flat", Rgba8Unorm, 16, 8);
            GpuTexture several = make.Texture("several", Rgba8Unorm, samples: 4), wide = make.Texture("wide", Rgba32Float, layers: 3), layers = make.Texture("layers", Rgba8Unorm, 32, 32, 6, 3), bare = make.Texture("bare", R8Snorm, usage: GpuTextureUsage.TextureBinding);
            GpuTexture volume = make.Texture("volume", Rgba8Unorm, 32, 32, 8, 3, dimension: GpuTextureDimension.D3), integers = make.Texture("integers", Rgba8Uint), severalIntegers = make.Texture("severalIntegers", Rgba8Uint, samples: 4);
            GpuTexture depth = make.Texture("depth", Depth32Float), both = make.Texture("both", Depth24PlusStencil8), stencil = make.Texture("stencil", Stencil8), severalDepths = make.Texture("severalDepths", Depth32Float, samples: 4), smallDepth = make.Texture("smallDepth", Depth32Float, 8, 16);
            const GpuTextureUsage Transient = GpuTextureUsage.TransientAttachment | GpuTextureUsage.RenderAttachment;
            GpuTexture passing = make.Texture("passing", Rgba8Unorm, usage: Transient), passingSamples = make.Texture("passingSamples", Rgba8Unorm, samples: 4, usage: Transient), passingBoth = make.Texture("passingBoth", Depth24PlusStencil8, usage: Transient);
            GpuTexture srgb = device.CreateTexture(new() { Label = "srgb", Size = new(16, 16), Format = Rgba8UnormSrgb, ViewFormats = [Rgba8Unorm], Usage = GpuTextureUsage.RenderAttachment });
            GpuTextureView As(GpuTexture texture, GpuTextureViewDescriptor descriptor) => texture.CreateView(descriptor);
            GpuTextureView plain = As(color, new() { Label = "x", Usage = GpuTextureUsage.TextureBinding }), foreign = View(new PassThings(other).Texture("foreign", Rgba8Unorm)), broken = make.Broken(make => View(make.Texture("broken", Rgba8Unorm, 0)));
            GpuTextureView turned = As(color, new() { Label = "x", Swizzle = "bgra" });
            GpuQuerySet queries = make.Queries("queries"), foreignQueries = new PassThings(other).Queries("foreign"), brokenQueries = make.Broken(static make => make.Queries("broken", count: 4097));

            const GpuLoadOp Load = GpuLoadOp.Load;
            const GpuStoreOp Store = GpuStoreOp.Store, Discard = GpuStoreOp.Discard;
            const string DepthName = "The attachment for depth and stencil";
            (string Problem, GpuRenderPassDescriptor Wrong, GpuRenderPassDescriptor Right)[] rules =
            [
                ("It draws to nothing. There has to be a color attachment, or one for depth and stencil.", Pass([]), Pass([Color(View(color))])),
                ("It draws to nothing. There has to be a color attachment, or one for depth and stencil.", Pass([null, null]), Pass([null, null], Depth(View(depth)))),
                ("It has 9 color attachments, and maxColorAttachments is 8.", Pass(new GpuRenderPassColorAttachment?[9], Depth(View(depth))), Pass(new GpuRenderPassColorAttachment?[8], Depth(View(depth)))),
                ("It has 9 color attachments, and maxColorAttachments is 8.", Pass([.. new GpuRenderPassColorAttachment?[8], Color(View(color))]), Pass([.. new GpuRenderPassColorAttachment?[7], Color(View(color))])),

                ("The texture view \"view of broken\" is invalid. It is to be color attachment 1.", Pass([null, Color(broken)]), Pass([null, Color(View(color))])),
                ("The texture view \"view of foreign\" belongs to another device. It is to be color attachment 0.", Pass([Color(foreign)]), Pass([Color(View(color))])),
                ("The texture view \"view of broken\" is invalid. It is to be the resolve target of color attachment 0.", Pass([Color(View(several), resolve: broken)]), Pass([Color(View(several), resolve: View(color))])),
                ("The texture view \"view of foreign\" belongs to another device. It is to be the resolve target of color attachment 0.", Pass([Color(View(several), resolve: foreign)]), Pass([Color(View(several), resolve: View(color))])),
                ("Color attachment 0 has the format Depth32Float, and no color can be drawn to that.", Pass([Color(View(depth))]), Pass([Color(View(color))])),
                (
                    "Color attachment 0 has the format R8Snorm, and no color can be drawn to that on a device without texture-formats-tier1. Color attachment 0 needs the usage RenderAttachment, and the texture view \"view of bare\" has TextureBinding.",
                    Pass([Color(View(bare))]), Pass([Color(View(color))])),

                ("Color attachment 0 needs the usage RenderAttachment, and the texture view \"x\" has TextureBinding.", Pass([Color(plain)]), Pass([Color(As(color, new() { Usage = GpuTextureUsage.RenderAttachment }))])),
                (
                    "Color attachment 0 cannot be a view that is Cube. Color attachment 0 has to be one layer, and the texture view \"x\" shows 6.",
                    Pass([Color(As(layers, new() { Label = "x", Dimension = GpuTextureViewDimension.Cube, MipLevelCount = 1 }))]), Pass([Color(As(layers, new() { Dimension = GpuTextureViewDimension.D2Array, MipLevelCount = 1, ArrayLayerCount = 1 }))])),
                ("Color attachment 0 has to be one mip level, and the texture view \"view of layers\" shows 2.", Pass([Color(View(layers, 1, levels: 2))]), Pass([Color(View(layers, 2))])),
                ("Color attachment 0 has to be one layer, and the texture view \"view of layers\" shows 2.", Pass([Color(View(layers, layer: 4, layers: 2))]), Pass([Color(View(layers, layer: 5))])),
                ("Color attachment 0 needs the swizzle rgba, and that of the texture view \"x\" is bgra.", Pass([Color(turned)]), Pass([Color(As(color, new() { Swizzle = "rgba" }))])),

                ("Color attachment 0 is 3D, so it needs a DepthSlice.", Pass([Color(View(volume))]), Pass([Color(View(volume), slice: 0)])),
                ("Color attachment 0 is to be slice 8 of the texture view \"view of volume\", which has 8 in this mip level.", Pass([Color(View(volume), slice: 8)]), Pass([Color(View(volume), slice: 7)])),
                ("Color attachment 0 is to be slice 2 of the texture view \"view of volume\", which has 2 in this mip level.", Pass([Color(View(volume, 2), slice: 2)]), Pass([Color(View(volume, 2), slice: 1)])),
                ("Color attachment 0 is D2, so it cannot have a DepthSlice.", Pass([Color(View(color), slice: 0)]), Pass([Color(View(color))])),

                ("Color attachment 0 has the usage TransientAttachment, so it has to be cleared first and discarded last, and it has Load and Discard.", Pass([Color(View(passing), Load, Discard)]), Pass([Color(View(passing), store: Discard)])),
                ("Color attachment 0 has the usage TransientAttachment, so it has to be cleared first and discarded last, and it has Clear and Store.", Pass([Color(View(passing))]), Pass([Color(View(passing), store: Discard)])),
                ("Color attachment 0 has the format Rgba8Unorm, and the color (0, NaN, 0, 0) cannot be that of a texel there.", Pass([Color(View(color)) with { ClearValue = new(0, double.NaN, 0, 0) }]), Pass([Color(View(color), Load) with { ClearValue = new(0, double.NaN, 0, 0) }])),

                ("Color attachment 0 has one sample for each pixel, so there is nothing to resolve.", Pass([Color(View(color), resolve: View(second))]), Pass([Color(View(several), resolve: View(second))])),
                (
                    "The resolve target of color attachment 0 has 4 samples for each pixel, and it can only have one.",
                    Pass([Color(View(several), resolve: View(make.Texture("others", Rgba8Unorm, samples: 4)))]), Pass([Color(View(several), resolve: View(second))])),
                ("The resolve target of color attachment 0 needs the usage RenderAttachment, and the texture view \"x\" has TextureBinding.", Pass([Color(View(several), resolve: plain)]), Pass([Color(View(several), resolve: View(color))])),
                (
                    "The resolve target of color attachment 0 has to be one mip level, and the texture view \"view of layers\" shows 2.",
                    Pass([Color(View(several), resolve: View(layers, 1, levels: 2))]), Pass([Color(View(several), resolve: View(layers, 1))])),
                ("The resolve target of color attachment 0 is 3D, and it has to be D2.", Pass([Color(View(several), resolve: View(volume, 1))]), Pass([Color(View(several), resolve: View(color))])),
                ("The resolve target of color attachment 0 has 8x16, and color attachment 0 has 16x16.", Pass([Color(View(several), resolve: View(small))]), Pass([Color(View(several), resolve: View(color))])),
                (
                    "The resolve target of color attachment 0 needs the same format as color attachment 0. The format of its texture is Rgba8UnormSrgb, and not Rgba8Unorm.",
                    Pass([Color(View(several), resolve: As(srgb, new() { Format = Rgba8Unorm }))]), Pass([Color(View(several), resolve: View(color))])),
                (
                    "The resolve target of color attachment 0 needs the same format as color attachment 0. The format is Rgba8UnormSrgb, and not Rgba8Unorm. "
                        + "The resolve target of color attachment 0 needs the same format as color attachment 0. The format of its texture is Rgba8UnormSrgb, and not Rgba8Unorm.",
                    Pass([Color(View(several), resolve: View(srgb))]), Pass([Color(View(several), resolve: View(color))])),
                ("Color attachment 0 has the format Rgba8Uint, and several samples of that cannot be resolved into one.", Pass([Color(View(severalIntegers), resolve: View(integers))]), Pass([Color(View(severalIntegers))])),
                (
                    "The resolve target of color attachment 0 has the usage TransientAttachment, so nothing can stay in it.",
                    Pass([Color(View(passingSamples), store: Discard, resolve: View(passing))]), Pass([Color(View(passingSamples), store: Discard, resolve: View(color))])),

                ("Color attachment 0 and color attachment 2 are the same part of the texture \"color\".", Pass([Color(View(color)), null, Color(View(color))]), Pass([Color(View(color)), null, Color(View(second))])),
                ("Color attachment 0 and color attachment 1 are the same part of the texture \"volume\".", Pass([Color(View(volume), slice: 3), Color(View(volume), slice: 3)]), Pass([Color(View(volume), slice: 3), Color(View(volume), slice: 4)])),
                ("Color attachment 0 and color attachment 1 are the same part of the texture \"layers\".", Pass([Color(View(layers, 1, 2)), Color(View(layers, 1, 2))]), Pass([Color(View(layers, 1, 2)), Color(View(layers, 1, 3))])),
                (
                    "The resolve target of color attachment 0 and the resolve target of color attachment 1 are the same part of the texture \"color\".",
                    Pass([Color(View(several), resolve: View(color)), Color(View(make.Texture("more", Rgba8Unorm, samples: 4)), resolve: View(color))]),
                    Pass([Color(View(several), resolve: View(color)), Color(View(make.Texture("more", Rgba8Unorm, samples: 4)), resolve: View(second))])),
                (
                    "A sample of all its colors counts for 48 bytes, and maxColorAttachmentBytesPerSample is 32.",
                    Pass([Color(View(wide)), Color(View(wide, layer: 1)), Color(View(wide, layer: 2))]), Pass([Color(View(wide)), null, Color(View(wide, layer: 2))])),

                ("The texture view \"view of broken\" is invalid. It is to be the attachment for depth and stencil.", Pass([], Depth(broken)), Pass([], Depth(View(depth)))),
                ("The texture view \"view of foreign\" belongs to another device. It is to be the attachment for depth and stencil.", Pass([], Depth(foreign)), Pass([], Depth(View(depth)))),
                ($"{DepthName} has the format Rgba8Unorm, which has neither.", Pass([], Depth(View(color))), Pass([], Depth(View(depth)))),
                (
                    $"{DepthName} has to be all that the format Depth24PlusStencil8 has, and the texture view \"view of both\" shows DepthOnly.",
                    Pass([], Depth(View(both, aspect: GpuTextureAspect.DepthOnly))), Pass([], Both(View(both)))),
                ($"{DepthName} needs the usage RenderAttachment, and the texture view \"x\" has TextureBinding.", Pass([], Depth(As(depth, new() { Label = "x", Usage = GpuTextureUsage.TextureBinding }))), Pass([], Depth(View(depth)))),
                ("DepthClearValue has to be from 0 to 1, and it is not set.", Pass([], Depth(View(depth)) with { DepthClearValue = null }), Pass([], Depth(View(depth), Load) with { DepthClearValue = null })),
                ("DepthClearValue has to be from 0 to 1, and it is 1.0000001.", Pass([], Depth(View(depth)) with { DepthClearValue = 1.0000001f }), Pass([], Depth(View(depth)) with { DepthClearValue = 1 })),
                ("DepthClearValue has to be from 0 to 1, and it is -0.5.", Pass([], Depth(View(depth)) with { DepthClearValue = -0.5f }), Pass([], Depth(View(depth), Load) with { DepthClearValue = -0.5f })),
                ("DepthClearValue has to be from 0 to 1, and it is NaN.", Pass([], Depth(View(depth)) with { DepthClearValue = float.NaN }), Pass([], Depth(View(depth)) with { DepthClearValue = 0 })),

                // The operations have to be there exactly if a part is there and can be written.
                ("DepthReadOnly is not set, so DepthLoadOp has to be set.", Pass([], Depth(View(depth)) with { DepthLoadOp = null }), Pass([], Depth(View(depth)))),
                ("DepthReadOnly is not set, so DepthStoreOp has to be set.", Pass([], Depth(View(depth)) with { DepthStoreOp = null }), Pass([], Depth(View(depth)))),
                ("DepthReadOnly is set, so DepthLoadOp has to be left out.", Pass([], Depth(View(depth), Load) with { DepthReadOnly = true, DepthStoreOp = null }), Pass([], new() { View = View(depth), DepthReadOnly = true })),
                ("DepthReadOnly is set, so DepthStoreOp has to be left out.", Pass([], Depth(View(depth)) with { DepthReadOnly = true, DepthLoadOp = null }), Pass([], new() { View = View(depth), DepthReadOnly = true })),
                ("The format Stencil8 has no depth, so DepthLoadOp has to be left out.", Pass([], Stencil(View(stencil)) with { DepthLoadOp = Load }), Pass([], Stencil(View(stencil)))),
                ("The format Stencil8 has no depth, so DepthStoreOp has to be left out.", Pass([], Stencil(View(stencil)) with { DepthStoreOp = Store }), Pass([], Stencil(View(stencil)) with { DepthReadOnly = true })),
                ("StencilReadOnly is not set, so StencilLoadOp has to be set.", Pass([], Both(View(both)) with { StencilLoadOp = null }), Pass([], Both(View(both)))),
                ("StencilReadOnly is not set, so StencilStoreOp has to be set.", Pass([], Stencil(View(stencil)) with { StencilStoreOp = null }), Pass([], Stencil(View(stencil)))),
                ("StencilReadOnly is set, so StencilLoadOp has to be left out.", Pass([], Stencil(View(stencil)) with { StencilReadOnly = true, StencilStoreOp = null }), Pass([], new() { View = View(stencil), StencilReadOnly = true })),
                ("StencilReadOnly is set, so StencilStoreOp has to be left out.", Pass([], Both(View(both)) with { StencilReadOnly = true, StencilLoadOp = null }), Pass([], Depth(View(both)) with { StencilReadOnly = true })),
                ("The format Depth32Float has no stencil, so StencilLoadOp has to be left out.", Pass([], Depth(View(depth)) with { StencilLoadOp = Load }), Pass([], Depth(View(depth)))),
                ("The format Depth32Float has no stencil, so StencilStoreOp has to be left out.", Pass([], Depth(View(depth)) with { StencilStoreOp = Store }), Pass([], Depth(View(depth)) with { StencilReadOnly = true })),

                (
                    $"{DepthName} has the usage TransientAttachment, so it has to be cleared first and discarded last, and it has Clear and Store for depth.",
                    Pass([], Both(View(passingBoth), store: Discard) with { DepthStoreOp = Store }), Pass([], Both(View(passingBoth), store: Discard))),
                (
                    $"{DepthName} has the usage TransientAttachment, so it has to be cleared first and discarded last, and it has Load and Discard for stencil.",
                    Pass([], Both(View(passingBoth), store: Discard) with { StencilLoadOp = Load }), Pass([], Both(View(passingBoth), store: Discard))),
                (
                    $"{DepthName} has the usage TransientAttachment, so it has to be cleared first and discarded last, and it has nothing and nothing for stencil.",
                    Pass([], Depth(View(passingBoth), store: Discard) with { StencilReadOnly = true }), Pass([], Depth(View(both), store: Discard) with { StencilReadOnly = true })),

                ("All attachments need the same number of samples. Color attachment 1 has 1, and color attachment 2 has 4.", Pass([null, Color(View(color)), Color(View(several))]), Pass([null, Color(View(color)), Color(View(second))])),
                (
                    "All attachments need the same number of samples. Color attachment 0 has 1, and the attachment for depth and stencil has 4.",
                    Pass([Color(View(color))], Depth(View(severalDepths))), Pass([Color(View(several))], Depth(View(severalDepths)))),
                ("All attachments need the same size. Color attachment 0 has 16x16, and color attachment 1 has 8x16.", Pass([Color(View(color)), Color(View(small))]), Pass([Color(View(color)), Color(View(layers, 1))])),
                ("All attachments need the same size. Color attachment 0 has 16x16, and color attachment 1 has 16x8.", Pass([Color(View(color)), Color(View(flat))]), Pass([Color(View(color)), Color(View(volume, 1), slice: 0)])),
                ("All attachments need the same size. Color attachment 0 has 16x16, and the attachment for depth and stencil has 8x16.", Pass([Color(View(color))], Depth(View(smallDepth))), Pass([Color(View(small))], Depth(View(smallDepth)))),

                ("The query set \"broken\" is invalid.", Pass([Color(View(color))], queries: brokenQueries), Pass([Color(View(color))], queries: queries)),
                ("The query set \"foreign\" belongs to another device.", Pass([Color(View(color))], queries: foreignQueries), Pass([Color(View(color))], queries: queries)),
            ];
            foreach ((string problem, GpuRenderPassDescriptor wrong, GpuRenderPassDescriptor right) in rules)
            {
                string[] problems = [.. RenderPassRules.FindProblems(device, wrong)];
                Check.Equal(problem, string.Join(' ', problems), "All that is wrong");
                Check.Equal($"The command buffer \"c\" could not be created. The render pass \"p\" cannot begin. {problems[0]}", make.FindProblem(encoder => encoder.BeginRenderPass(wrong).End()), "What the device says");
                Check.Equal("", string.Join(' ', RenderPassRules.FindProblems(device, right)), $"All that is wrong with the counterpart to \"{problem}\"");
                make.Run(backend, encoder => encoder.BeginRenderPass(right).End());
            }

            // Whether a view is one layer of an array or all of a texture makes no difference to a pass. A view that is invalid is enough, and nothing else counts then.
            Check.Equal(
                "The texture view \"view of broken\" is invalid. It is to be color attachment 0. The texture view \"view of broken\" is invalid. It is to be color attachment 1. The texture view \"view of broken\" is invalid. It is to be the attachment for depth and stencil.",
                string.Join(' ', RenderPassRules.FindProblems(device, Pass([Color(broken), Color(broken)], Depth(broken)))), "All that is wrong if a view is broken and used three times");
        }

        AssertClean(backend);
        AssertClean(otherBackend);

        // A query set for times takes a feature.
        (instance, device, backend) = OpenDevice(GpuFeatures.TimestampQuery);
        using (instance)
        {
            var make = new PassThings(device);
            GpuRenderPassDescriptor wrong = Pass([Color(View(make.Texture("t")))], queries: make.Queries("times", GpuQueryType.Timestamp));
            Check.Equal("OcclusionQuerySet has to be for Occlusion, and the query set \"times\" is for Timestamp.", string.Join(' ', RenderPassRules.FindProblems(device, wrong)), "All that is wrong with queries for times");
        }

        AssertClean(backend);
    }

    private static void ClearColorsFitTheFormat()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);

            // For numbers with a point, this is all that has 32 bits. What the format itself has room for makes no difference.
            Assert(Rgba8Unorm, [0, -1, 0.1, 1e38, -3.4028235e38, 1e-50], [double.NaN, double.PositiveInfinity, double.NegativeInfinity, 3.5e38, -1e39]);
            Assert(R16Float, [1e38], [1e39]);

            // For integers, what comes behind the point is left out before anybody looks.
            Assert(Rgba8Uint, [0, 255, 256, 4294967295, 4294967295.9, -0.9], [-1, 4294967296, double.NaN, double.PositiveInfinity]);
            Assert(R32Sint, [-1, 2147483647.9, -2147483648.9], [2147483648, -2147483649, double.NaN, double.NegativeInfinity]);

            void Assert(GpuTextureFormat format, double[] right, double[] wrong)
            {
                GpuTextureView view = View(make.Texture("t", format));
                foreach ((double value, bool isRight) in right.Select(static value => (value, true)).Concat(wrong.Select(static value => (value, false))))
                {
                    // All four numbers count, even where the format has fewer.
                    foreach (GpuColor color in (GpuColor[])[new(value, 0, 0, 0), new(0, value, 0, 0), new(0, 0, value, 0), new(0, 0, 0, value)])
                    {
                        string text = FormattableString.Invariant($"({color.R}, {color.G}, {color.B}, {color.A})");
                        Check.Equal(
                            isRight ? "" : $"Color attachment 0 has the format {format}, and the color {text} cannot be that of a texel there.",
                            string.Join(' ', RenderPassRules.FindProblems(device, Pass([Color(view) with { ClearValue = color }]))), $"What is wrong with {text} for {format}");

                        // If nothing is cleared, nobody looks at it.
                        make.Run(backend, encoder => encoder.BeginRenderPass(Pass([Color(view, isRight ? GpuLoadOp.Clear : GpuLoadOp.Load) with { ClearValue = color }])).End());
                    }
                }
            }
        }

        AssertClean(backend);
    }

    /// <summary>A rule for commands.</summary>
    /// <param name="Command">The command that is wrong.</param>
    /// <param name="Problem">What the device says of it.</param>
    /// <param name="Wrong">Breaks this rule and no other, with the last command.</param>
    /// <param name="Right">Does something that differs only a little, and is right.</param>
    private sealed record Rule(string Command, string Problem, Action<GpuRenderPassEncoder> Wrong, Action<GpuRenderPassEncoder> Right);

    private static void CommandsFollowTheRules()
    {
        const string Viewport = nameof(GpuRenderPassEncoder.SetViewport), Scissor = nameof(GpuRenderPassEncoder.SetScissorRect), Begin = nameof(GpuRenderPassEncoder.BeginOcclusionQuery), End = nameof(GpuRenderPassEncoder.EndOcclusionQuery);
        const string sizes = "and each of these has to be from 0 to maxTextureDimension2D, which is 8192.", places = "and it has to stay between -16384 and 16383.", depths = "They have to be from 0 to 1, and the second one must not be less than the first.";
        Rule[] rules =
        [
            new(Viewport, $"The viewport has -1 x 1 pixels, {sizes}", static p => p.SetViewport(0, 0, -1, 1, 0, 1), static p => p.SetViewport(0, 0, 0, 1, 0, 1)),
            new(Viewport, $"The viewport has 1 x -0.5 pixels, {sizes}", static p => p.SetViewport(0, 0, 1, -0.5f, 0, 1), static p => p.SetViewport(0, 0, 1, 0, 0, 1)),
            new(Viewport, $"The viewport has 8193 x 1 pixels, {sizes}", static p => p.SetViewport(0, 0, 8193, 1, 0, 1), static p => p.SetViewport(0, 0, 8192, 1, 0, 1)),
            new(Viewport, $"The viewport has 1 x 8192.001 pixels, {sizes}", static p => p.SetViewport(0, 0, 1, 8192.001f, 0, 1), static p => p.SetViewport(0, 0, 1, 8192, 0, 1)),
            new(Viewport, $"The viewport has NaN x 1 pixels, {sizes}", static p => p.SetViewport(0, 0, float.NaN, 1, 0, 1), static p => p.SetViewport(0, 0, 0.5f, 1, 0, 1)),
            new(Viewport, $"The viewport has 1 x NaN pixels, {sizes}", static p => p.SetViewport(0, 0, 1, float.NaN, 0, 1), static p => p.SetViewport(0, 0, 1, 1, 0, 1)),
            new(Viewport, $"The viewport goes from (-16385, 0) to (-16384, 1), {places}", static p => p.SetViewport(-16385, 0, 1, 1, 0, 1), static p => p.SetViewport(-16384, 0, 1, 1, 0, 1)),
            new(Viewport, $"The viewport goes from (0, -16385) to (1, -16384), {places}", static p => p.SetViewport(0, -16385, 1, 1, 0, 1), static p => p.SetViewport(0, -16384, 1, 1, 0, 1)),
            new(Viewport, $"The viewport goes from (8192, 0) to (16384, 1), {places}", static p => p.SetViewport(8192, 0, 8192, 1, 0, 1), static p => p.SetViewport(8191, 0, 8192, 1, 0, 1)),
            new(Viewport, $"The viewport goes from (0, 16383) to (1, 16383.5), {places}", static p => p.SetViewport(0, 16383, 1, 0.5f, 0, 1), static p => p.SetViewport(0, 16383, 1, 0, 0, 1)),

            // As numbers with 32 bits, the sum would be exactly 16383.
            new(Viewport, $"The viewport goes from (16383, 0) to (16383.000122070312, 1), {places}", static p => p.SetViewport(16383, 0, 1f / 8192, 1, 0, 1), static p => p.SetViewport(16382, 0, 1, 1, 0, 1)),
            new(Viewport, $"The viewport goes from (NaN, 0) to (NaN, 1), {places}", static p => p.SetViewport(float.NaN, 0, 1, 1, 0, 1), static p => p.SetViewport(0.25f, 0, 1, 1, 0, 1)),
            new(Viewport, $"The viewport goes from (0, NaN) to (1, NaN), {places}", static p => p.SetViewport(0, float.NaN, 1, 1, 0, 1), static p => p.SetViewport(0, -0.25f, 1, 1, 0, 1)),
            new(Viewport, $"The depths of the viewport go from -0.5 to 1. {depths}", static p => p.SetViewport(0, 0, 1, 1, -0.5f, 1), static p => p.SetViewport(0, 0, 1, 1, 0, 1)),
            new(Viewport, $"The depths of the viewport go from 0 to 1.5. {depths}", static p => p.SetViewport(0, 0, 1, 1, 0, 1.5f), static p => p.SetViewport(0, 0, 1, 1, 0, 0)),
            new(Viewport, $"The depths of the viewport go from 0.75 to 0.5. {depths}", static p => p.SetViewport(0, 0, 1, 1, 0.75f, 0.5f), static p => p.SetViewport(0, 0, 1, 1, 0.5f, 0.5f)),
            new(Viewport, $"The depths of the viewport go from NaN to 1. {depths}", static p => p.SetViewport(0, 0, 1, 1, float.NaN, 1), static p => p.SetViewport(0, 0, 1, 1, 1, 1)),
            new(Viewport, $"The depths of the viewport go from 0 to NaN. {depths}", static p => p.SetViewport(0, 0, 1, 1, 0, float.NaN), static p => p.SetViewport(0, 0, 1, 1, 0, 1)),

            new(Scissor, "The scissor rectangle goes from (9, 0) to (17, 8), and the attachments have 16 x 8 pixels.", static p => p.SetScissorRect(9, 0, 8, 8), static p => p.SetScissorRect(8, 0, 8, 8)),
            new(Scissor, "The scissor rectangle goes from (0, 1) to (16, 9), and the attachments have 16 x 8 pixels.", static p => p.SetScissorRect(0, 1, 16, 8), static p => p.SetScissorRect(0, 1, 16, 7)),
            new(Scissor, "The scissor rectangle goes from (17, 8) to (17, 8), and the attachments have 16 x 8 pixels.", static p => p.SetScissorRect(17, 8, 0, 0), static p => p.SetScissorRect(16, 8, 0, 0)),
            new(Scissor, "The scissor rectangle goes from (4294967295, 0) to (4294967296, 1), and the attachments have 16 x 8 pixels.", static p => p.SetScissorRect(uint.MaxValue, 0, 1, 1), static p => p.SetScissorRect(0, 0, 1, 1)),
            new(Scissor, "The scissor rectangle goes from (0, 1) to (1, 4294967296), and the attachments have 16 x 8 pixels.", static p => p.SetScissorRect(0, 1, 1, uint.MaxValue), static p => p.SetScissorRect(0, 1, 1, 1)),

            new(Begin, "There is no query 4 in the query set \"queries\", which has 4.", static p => p.BeginOcclusionQuery(4), static p => Ask(p, 3)),
            new(
                Begin, "Query 1 has not ended.",
                static p =>
                {
                    p.BeginOcclusionQuery(1);
                    p.BeginOcclusionQuery(2);
                },
                static p => Ask(p, 1, 2)),
            new(Begin, "Query 1 was made before in this pass.", static p => Ask(p, 1, 2, 1), static p => Ask(p, 1, 2, 0)),
            new(End, "No occlusion query has begun.", static p => p.EndOcclusionQuery(), static p => Ask(p, 0)),
            new(
                End, "No occlusion query has begun.",
                static p =>
                {
                    Ask(p, 0);
                    p.EndOcclusionQuery();
                },
                static p => Ask(p, 0)),
        ];

        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTextureView target = View(make.Texture("target", height: 8));
            GpuQuerySet queries = make.Queries("queries");
            foreach (Rule rule in rules)
            {
                int commands = 0;
                string? problem = FindProblem(queries, rule.Wrong);
                while (problem?.Contains($" Command {commands} ", StringComparison.Ordinal) == false && commands < 9)
                    commands++;
                Check.Equal($"The command buffer \"c\" could not be created. Command {commands} of the render pass \"p\", {rule.Command}, is wrong. {rule.Problem}", problem, "What the device says");
                make.Run(backend, encoder =>
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(target)], queries: queries));
                    rule.Right(pass);
                    pass.End();
                });
            }

            // A pass without queries, and a query that is still open at the end.
            foreach (GpuQuerySet? none in (GpuQuerySet?[])[null, make.Queries("none", count: 0)])
            {
                Check.Equal(
                    "The command buffer \"c\" could not be created. Command 1 of the render pass \"p\", BeginOcclusionQuery, is wrong. The pass has no query set for that, or none with queries in it.",
                    FindProblem(none, static pass => pass.BeginOcclusionQuery(0)), "What the device says of a query in a pass without any");
            }

            Check.Equal("The command buffer \"c\" could not be created. The render pass \"p\" is wrong. Occlusion query 2 has not ended.", FindProblem(queries, static pass => pass.BeginOcclusionQuery(2)), "What it says of a query that does not end");

            // Each pass can make the same query again.
            make.Run(backend, encoder =>
            {
                for (int i = 0; i < 2; i++)
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(target)], queries: queries));
                    Ask(pass, 0);
                    pass.End();
                }
            });

            // What is set goes to the backend as it is, apart from the bits that a stencil value does not have.
            string dump = make.Run(backend, encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(target)], queries: queries));
                pass.SetViewport(-1.5f, 2, 3, 4, 0.25f, 0.75f);
                pass.SetScissorRect(1, 2, 3, 4);
                pass.SetBlendConstant(new(0.5, -1, 2, 1e300));
                pass.SetStencilReference(0x1234);
                pass.BeginOcclusionQuery(3);
                pass.EndOcclusionQuery();
                pass.End();
            });
            CommandStreamTests.AssertText("""
                SetViewport(-1.5, 2, 3, 4, 0.25, 0.75)
                SetScissorRect(1, 2, 3, 4)
                SetBlendConstant((0.5, -1, 2, 1E+300))
                SetStencilReference(52)
                BeginOcclusionQuery(3)
                EndOcclusionQuery(3)
                """, string.Join('\n', dump.ReplaceLineEndings("\n").Split('\n')[^8..^2].Select(static line => line.Trim())));

            // Empty draws count as well, and so do those in bundles.
            GpuRenderPipeline pipeline = make.Render("r", []);
            GpuRenderBundleEncoder bundles = device.CreateRenderBundleEncoder(new() { ColorFormats = [Any] });
            bundles.SetPipeline(pipeline);
            bundles.Draw(3);
            bundles.Draw(0);
            GpuRenderBundle bundle = bundles.Finish();
            void Draw(GpuRenderPassEncoder pass, int draws)
            {
                pass.ExecuteBundles(bundle, bundle);
                pass.SetPipeline(pipeline);
                for (int i = 0; i < draws; i++)
                    pass.Draw(i % 2 == 0 ? 0u : 1);
            }

            Check.Equal("The command buffer \"c\" could not be created. The render pass \"p\" is wrong. It has 7 draws, and MaxDrawCount is 6.", FindProblem(null, pass => Draw(pass, 3), 6), "What the device says of too many draws");
            Check.Equal(null, FindProblem(null, pass => Draw(pass, 2), 6), "What it says of as many as there can be");
            Check.Equal(null, FindProblem(null, static pass => { }, 0), "What it says of none");

            string? FindProblem(GpuQuerySet? set, Action<GpuRenderPassEncoder> record, ulong mostDraws = 50_000_000) => make.FindProblem(encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(target)], queries: set, mostDraws: mostDraws));
                record(pass);
                pass.End();
            });
        }

        AssertClean(backend);

        static void Ask(GpuRenderPassEncoder pass, params uint[] queries)
        {
            foreach (uint query in queries)
            {
                pass.BeginOcclusionQuery(query);
                pass.EndOcclusionQuery();
            }
        }
    }

    private static void UsesCountForTheWholePass()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer"), second = make.Buffer("second");
            GpuBindGroup storing = make.Group("storing", (Storage, buffer)), uniform = make.Group("uniform", (Uniform, buffer)), reading = make.Group("reading", (StorageRead, buffer), (Uniform, buffer));
            GpuTexture texture = make.Texture("texture", layers: 2, levels: 2), target = make.Texture("target"), depth = make.Texture("depth", Depth24PlusStencil8), volume = make.Texture("volume", layers: 4, dimension: GpuTextureDimension.D3);
            GpuRenderPipeline idle = make.Render("r", []);
            GpuRenderPassColorAttachment usual = Color(View(target));

            // Nothing is drawn with these groups. The second one even takes the place of the first one.
            Assert("The buffer \"buffer\" is used as uniform buffer and as storage", [usual], pass =>
            {
                pass.SetBindGroup(0, storing);
                pass.SetBindGroup(1, uniform);
            });
            Assert("The buffer \"buffer\" is used as uniform buffer and as read-only storage and as storage", [usual], pass =>
            {
                pass.SetBindGroup(0, storing);
                pass.SetBindGroup(0, reading);
            });
            Assert(null, [usual], pass =>
            {
                pass.SetBindGroup(0, storing);
                pass.SetBindGroup(1, make.Group("g", (Uniform, second)));
                pass.SetBindGroup(0, storing);
            });

            // What only reads goes together.
            Assert(null, [usual], pass =>
            {
                pass.SetBindGroup(0, reading);
                pass.SetVertexBuffer(0, buffer);
                pass.SetIndexBuffer(buffer, GpuIndexFormat.Uint32, 16);
                pass.SetPipeline(idle);
                pass.DrawIndirect(buffer, 32);
            });
            Assert("The buffer \"buffer\" is used as vertex buffer and as storage", [usual], pass =>
            {
                pass.SetVertexBuffer(0, buffer);
                pass.SetBindGroup(0, storing);
            });
            Assert("The buffer \"buffer\" is used as index buffer and as storage", [usual], pass =>
            {
                pass.SetBindGroup(0, storing);
                pass.SetIndexBuffer(buffer, GpuIndexFormat.Uint32, 1024);
            });
            Assert("The buffer \"buffer\" is used as indirect buffer and as storage", [usual], pass =>
            {
                pass.SetPipeline(idle);
                pass.DrawIndirect(buffer, 0);
                pass.SetBindGroup(0, storing);
            });

            // A texture that is drawn to, and read elsewhere.
            Assert("The texture \"texture\" is used as sampled texture and as color attachment", [Color(View(texture, 1, 1))], Sample(View(texture, 0, 0, 2, 2)), ", in mip level 1 and layer 1");
            Assert(null, [Color(View(texture, 1, 1))], Sample(View(texture, 1)));
            Assert(null, [Color(View(texture, 1, 1))], Sample(View(make.Texture("half", layers: 2, levels: 2), 0, 1)));
            Assert("The texture \"target\" is used as write-only storage and as color attachment", [usual], pass => pass.SetBindGroup(0, make.Group("g", (TextureWrite, View(target)))), ", in mip level 0");
            GpuTexture resolved = make.Texture("resolved", Rgba8Unorm);
            Assert(
                "The texture \"resolved\" is used as sampled texture and as color attachment", [Color(View(make.Texture("several", Rgba8Unorm, samples: 4)), resolve: View(resolved))], pass => pass.SetBindGroup(0, make.Group("g", (Sampled, View(resolved)))), ", in mip level 0");

            // Slices do not count. All of a mip level is one thing, but two color attachments go together.
            Assert(null, [Color(View(volume), slice: 0), Color(View(volume), slice: 1)], static pass => { });
            GpuBindGroup all = make.Group("g", (Sampled with { Texture = new() { SampleType = GpuTextureSampleType.UnfilterableFloat, ViewDimension = GpuTextureViewDimension.D3 } }, volume));
            Assert("The texture \"volume\" is used as sampled texture and as color attachment", [Color(View(volume), slice: 0)], pass => pass.SetBindGroup(0, all), ", in mip level 0");

            // Depth and stencil are two things.
            GpuBindGroup depths = make.Group("depths", (SampledDepth, View(depth, aspect: GpuTextureAspect.DepthOnly))), stencils = make.Group("stencils", (SampledStencil, View(depth, aspect: GpuTextureAspect.StencilOnly)));
            GpuRenderPassDepthStencilAttachment neither = new() { View = View(depth), DepthReadOnly = true, StencilReadOnly = true }, written = Both(View(depth));
            const string Conflict = "The texture \"depth\" is used as sampled texture and as depth or stencil attachment";
            AssertDepth(null, neither, depths, stencils);
            AssertDepth(Conflict, written, depths);
            AssertDepth(Conflict, written, stencils);
            AssertDepth(null, Depth(View(depth)) with { StencilReadOnly = true }, stencils);
            AssertDepth(Conflict, Depth(View(depth)) with { StencilReadOnly = true }, depths);
            AssertDepth(null, Stencil(View(depth)) with { DepthReadOnly = true }, depths);
            AssertDepth(Conflict, Stencil(View(depth)) with { DepthReadOnly = true }, stencils);

            // Each pass stands for itself.
            make.Run(backend, encoder =>
            {
                foreach (GpuBindGroup group in (GpuBindGroup[])[storing, uniform])
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([usual]));
                    pass.SetBindGroup(0, group);
                    pass.End();
                }
            });

            Action<GpuRenderPassEncoder> Sample(GpuTextureView view) => pass => pass.SetBindGroup(0, make.Group(
                "g", (Sampled with { Texture = new() { SampleType = GpuTextureSampleType.UnfilterableFloat, ViewDimension = view.Shape.Range.ArrayLayerCount > 1 ? GpuTextureViewDimension.D2Array : GpuTextureViewDimension.D2 } }, view)));

            void AssertDepth(string? problem, GpuRenderPassDepthStencilAttachment attachment, params GpuBindGroup[] groups) => AssertPass(problem, Pass([], attachment), pass =>
            {
                foreach ((int index, GpuBindGroup group) in groups.Index())
                    pass.SetBindGroup((uint)index, group);
            }, ", in mip level 0");

            void Assert(string? problem, GpuRenderPassColorAttachment?[] colors, Action<GpuRenderPassEncoder> record, string place = "") => AssertPass(problem, Pass(colors), record, place);

            void AssertPass(string? problem, GpuRenderPassDescriptor descriptor, Action<GpuRenderPassEncoder> record, string place = "")
            {
                Action<GpuCommandEncoder> run = encoder =>
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(descriptor);
                    record(pass);
                    pass.End();
                };
                if (problem is null)
                {
                    make.Run(backend, run);
                    return;
                }

                Check.Equal(
                    $"The command buffer \"c\" could not be created. The render pass \"p\" is wrong. {problem} in the same render pass{place}. What is written there can be used in no other way at the same time.",
                    make.FindProblem(run), "What the device says");
            }
        }

        AssertClean(backend);
    }

    private static void DiscardedThingsAreCleared()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTexture texture = make.Texture("texture"), other = make.Texture("other"), both = make.Texture("both", Depth24PlusStencil8);
            GpuBuffer buffer = make.Buffer("buffer", size: 8192);
            GpuBindGroup group = make.Group("g", (Sampled, View(texture)));

            // The next pass reads it, and no draw has to be there for that.
            void Discard(GpuCommandEncoder encoder) => encoder.BeginRenderPass(Pass([Color(View(texture), store: GpuStoreOp.Discard)])).End();
            void Read(GpuCommandEncoder encoder)
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(View(other))]));
                pass.SetBindGroup(0, group);
                pass.End();
            }

            Check.Equal("Begin, Clear texture, Begin", Steps(Discard, Read), "What happens if the next pass reads what this one discards");
            Check.Equal("Begin", Steps(Read), "What happens if that is read again");

            // It makes no difference where the next pass is, or what it does.
            Check.Equal("Begin", Steps(Discard), "What happens if nobody has read it yet");
            Check.Equal("Clear texture, Begin", Steps(Read), "What happens if the next command buffer reads it");
            Check.Equal("Begin, Clear texture, Begin", Steps(Discard, encoder => encoder.BeginRenderPass(Pass([Color(View(texture), GpuLoadOp.Load, GpuStoreOp.Discard)])).End()), "What happens if it is loaded, and discarded again");
            Check.Equal("Clear texture", Steps(encoder => encoder.CopyTextureToBuffer(new(texture), new(buffer) { BytesPerRow = 256 }, new(16, 16))), "What happens if it is copied");
            Check.Equal("Begin, Begin, Begin", Steps(Discard, Discard, encoder => encoder.BeginRenderPass(Pass([Color(View(texture))])).End()), "What happens if each pass clears it");
            Check.Equal("Begin", Steps(Read), "What happens if it was stored at last");
            Check.Equal("Begin, Clear texture", Steps(Discard, encoder =>
            {
                encoder.CopyBufferToTexture(new(buffer) { BytesPerRow = 256 }, new(texture), new(16, 15));
                encoder.CopyBufferToTexture(new(buffer) { BytesPerRow = 256 }, new(texture), new(16, 16));
            }), "What happens if a part of it is written");

            // Depth and stencil go different ways.
            Check.Equal("Begin, Clear both DepthOnly, Begin", Steps(
                encoder => encoder.BeginRenderPass(Pass([], Both(View(both)) with { DepthStoreOp = GpuStoreOp.Discard })).End(),
                encoder => encoder.BeginRenderPass(Pass([], Both(View(both), GpuLoadOp.Load))).End()), "What happens if only depths are discarded");
            Check.Equal("Begin, Clear both StencilOnly, Begin", Steps(
                encoder => encoder.BeginRenderPass(Pass([], Both(View(both)) with { StencilStoreOp = GpuStoreOp.Discard })).End(),
                encoder => encoder.BeginRenderPass(Pass([], new() { View = View(both), DepthReadOnly = true, StencilReadOnly = true })).End()), "What happens if only stencil values are");

            string Steps(params Action<GpuCommandEncoder>[] steps) => string.Join(", ", make.Run(backend, encoder => Array.ForEach(steps, step => step(encoder)))
                .ReplaceLineEndings("\n").Split('\n')
                .Where(static line => line.StartsWith("BeginRenderPass", StringComparison.Ordinal) || line.StartsWith("ClearTexture", StringComparison.Ordinal))
                .Select(static line => line[0] == 'B' ? "Begin" : $"Clear {line.Split('"')[1]}{(line.Contains("Only", StringComparison.Ordinal) ? $" {line.Split(", ")[^1].TrimEnd(')')}" : "")}"));
        }

        AssertClean(backend);
    }

    private static void DiscardedSlicesAreCleared()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTexture volume = make.Texture("volume", width: 32, layers: 8, levels: 3, dimension: GpuTextureDimension.D3), flat = make.Texture("flat", layers: 1, dimension: GpuTextureDimension.D3);
            GpuBuffer buffer = make.Buffer("buffer", size: 65536);

            // Nobody keeps count of slices, so all of the mip level has something in it from now on. What was discarded has to be zero, and the others have to stay.
            GpuTextureView level = View(volume, 1);
            GpuBuffer storage = make.Buffer("storage");
            GpuBindGroup group = make.Group("g", (Storage, storage));
            make.Run(backend, encoder => encoder.ClearBuffer(storage));
            string dump = make.Run(backend, encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(level, slice: 2, store: GpuStoreOp.Discard), Color(level, slice: 0), Color(level, slice: 3, load: GpuLoadOp.Load, store: GpuStoreOp.Discard)]));
                pass.SetBindGroup(0, group);
                pass.End();
                encoder.CopyTextureToBuffer(new(volume) { MipLevel = 1 }, new(buffer) { BytesPerRow = 256, RowsPerImage = 8 }, new(16, 8, 4));
            });
            CommandStreamTests.AssertText("""
                ClearTexture("volume", level 1, layer 0)
                UseTexture("volume", level 1, layer 0, ColorAttachment)
                UseBuffer("storage", Storage)
                BeginRenderPass("p", 16 x 8)
                    color 0: "view of volume", slice 2, Clear to (0, 0, 0, 0), Discard
                    color 1: "view of volume", Clear to (0, 0, 0, 0), Store
                    color 2: "view of volume", slice 3, Load, Discard
                EndRenderPass()
                UseTexture("volume", level 1, layer 0, ColorAttachment)
                BeginRenderPass("p", 16 x 8)
                    color 0: "view of volume", slice 2, Clear to (0, 0, 0, 0), Store
                    color 1: "view of volume", slice 3, Clear to (0, 0, 0, 0), Store
                EndRenderPass()
                """, string.Join('\n', dump.ReplaceLineEndings("\n").Split("UseBuffer(\"buffer\"")[0].TrimEnd().Split('\n').Where(static line => !line.Contains("    Set", StringComparison.Ordinal))));

            // With a single slice, it is like any other texture.
            dump = make.Run(backend, encoder => encoder.BeginRenderPass(Pass([Color(View(flat), slice: 0, store: GpuStoreOp.Discard)])).End());
            Check.Equal(1, dump.Split("BeginRenderPass").Length - 1, "The passes for a texture with one slice");
            dump = make.Run(backend, encoder => encoder.BeginRenderPass(Pass([Color(View(flat), slice: 0, load: GpuLoadOp.Load)])).End());
            Check.True(dump.StartsWith("ClearTexture(\"flat\"", StringComparison.Ordinal), "It is cleared before the next pass loads it.");

            // If the first pass is wrong, there is no second one.
            Check.Equal("The command buffer \"c\" could not be created. The render pass \"p\" has debug groups that are still open. Their number is 1.", make.FindProblem(encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(level, slice: 2, store: GpuStoreOp.Discard)]));
                pass.PushDebugGroup("");
                pass.End();
            }), "What the device says of a pass that is wrong");
        }

        AssertClean(backend);
    }

    private static void UnwrittenThingsAreCleared()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer vertices = make.Buffer("vertices", size: 100), indices = make.Buffer("indices"), numbers = make.Buffer("numbers"), uniforms = make.Buffer("uniforms");
            GpuTexture sampled = make.Texture("sampled", layers: 3), drawn = make.Texture("drawn"), loaded = make.Texture("loaded", Rgba8Unorm, samples: 4), resolved = make.Texture("resolved", Rgba8Unorm), depth = make.Texture("depth", Depth24PlusStencil8, samples: 4);
            GpuTexture volume = make.Texture("volume", layers: 4, dimension: GpuTextureDimension.D3);
            GpuRenderPipeline pipeline = make.Render("r", make.PipelineLayout(), targets: [Rgba8Unorm], depthStencil: new() { Format = Depth24PlusStencil8, DepthWriteEnabled = false, DepthCompare = GpuCompareFunction.Always }, samples: 4);
            GpuBindGroup group = make.Group("g", (Uniform, new GpuBufferBinding(uniforms, 256, 16)), (TextureWrite, View(sampled, layer: 2)));
            string Draw() => make.Run(backend, encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(Pass([Color(View(loaded), GpuLoadOp.Load, resolve: View(resolved))], new() { View = View(depth), DepthReadOnly = true, StencilLoadOp = GpuLoadOp.Clear, StencilStoreOp = GpuStoreOp.Store }));
                pass.SetPipeline(pipeline);
                pass.SetBindGroup(0, group);
                pass.SetVertexBuffer(0, vertices, 32, 16);
                pass.SetIndexBuffer(indices, GpuIndexFormat.Uint16);
                pass.DrawIndirect(numbers, 0);
                pass.End();

                // These are written by the pass itself.
                encoder.BeginRenderPass(Pass([Color(View(drawn))])).End();

                // Only one slice is, so the others have to be zero.
                encoder.BeginRenderPass(Pass([Color(View(volume), slice: 1)])).End();

                // By now, the first pass has written this one.
                pass = encoder.BeginRenderPass(Pass([Color(View(drawn), GpuLoadOp.Load)]));
                pass.SetBindGroup(0, make.Group("h", (Sampled, View(resolved))));
                pass.End();
            });
            string dump = Draw();
            Check.Equal(
                """
                ClearTexture("loaded", level 0, layer 0)
                ClearTexture("depth", level 0, layer 0, DepthOnly)
                ClearBuffer("uniforms", 0, 1024)
                ClearTexture("sampled", level 0, layer 2)
                ClearBuffer("vertices", 0, 100)
                ClearBuffer("indices", 0, 1024)
                ClearBuffer("numbers", 0, 1024)
                BeginRenderPass("p", 16 x 16)
                BeginRenderPass("p", 16 x 16)
                ClearTexture("volume", level 0, layer 0)
                BeginRenderPass("p", 16 x 16)
                BeginRenderPass("p", 16 x 16)
                """.ReplaceLineEndings("\n"),
                string.Join('\n', dump.ReplaceLineEndings("\n").Split('\n').Where(static line => line.StartsWith("Clear", StringComparison.Ordinal) || line.StartsWith("Begin", StringComparison.Ordinal))), "What is cleared, and when");
            Check.True(!Draw().Contains("\nClear", StringComparison.Ordinal), "Nothing is cleared the second time.");
        }

        AssertClean(backend);
    }
}
