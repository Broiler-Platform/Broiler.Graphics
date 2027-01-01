using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Render bundles: how they come about, which passes can carry them out, and what is left then. <see cref="DrawTests"/> has the draws in them.</summary>
internal static class RenderBundleTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("after bundles nothing is set that draws need, and everything else stays", BundlesResetWhatDrawsNeed));
        tests.Add(("each rule for creating a bundle encoder can be broken alone, and what comes nearest to that is right", EncodersFollowTheRules));
        tests.Add(("a pass carries out only bundles that are made for what it draws to", BundlesFitThePass));
        tests.Add(("what a bundle uses counts in the bundle, and in every pass that carries it out", UsesCountInThePass));
        tests.Add(("any number of passes can carry out a bundle, and each time it uses what there is then", BundlesAreUsedAgain));
    }

    private static GpuRenderBundleEncoder Bundles(GpuDevice device, GpuTextureFormat?[]? colors = null, GpuTextureFormat? depthStencil = null, uint samples = 1, bool keepsDepth = false, bool keepsStencil = false) =>
        device.CreateRenderBundleEncoder(new() { Label = "encoder", ColorFormats = colors ?? [Any], DepthStencilFormat = depthStencil, SampleCount = samples, DepthReadOnly = keepsDepth, StencilReadOnly = keepsStencil });

    /// <summary>Makes a bundle. Nothing is wrong with it.</summary>
    private static GpuRenderBundle Bundle(GpuDevice device, string label, Action<GpuRenderBundleEncoder> record)
    {
        GpuRenderBundle? bundle = null;
        Check.Equal(null, ErrorOf(device, () =>
        {
            GpuRenderBundleEncoder bundles = Bundles(device);
            record(bundles);
            bundle = bundles.Finish(new() { Label = label });
        }), $"What is wrong with {label}");
        return bundle!;
    }

    private static void BundlesResetWhatDrawsNeed()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer");
            GpuBindGroup group = make.Group("g", (Uniform, buffer));
            GpuPipelineLayout layout = make.PipelineLayout(8, group.Layout);
            GpuRenderPipeline pipeline = make.Render(
                "r", layout, [Vertices(4)], code: "var<immediate> i : vec2u; @vertex fn v() -> @builtin(position) vec4f { _ = i; return vec4f(); } @fragment fn f() {}");
            Action<GpuRenderEncoder>[] parts = [e => e.SetPipeline(pipeline), e => e.SetBindGroup(0, group), static e => e.SetImmediates(0, new byte[8]), e => e.SetVertexBuffer(0, buffer), e => e.SetIndexBuffer(buffer, GpuIndexFormat.Uint16)];
            var descriptor = new GpuRenderPassDescriptor { Label = "p", ColorAttachments = [Color(View(make.Texture("target")))], OcclusionQuerySet = make.Queries("queries") };
            GpuRenderBundle empty = Bundle(device, "empty", static e => { }), first = Bundle(device, "first", All), second = Bundle(device, "second", e =>
            {
                e.PushDebugGroup("group");
                e.SetPipeline(make.Render("other", []));
                e.Draw(1);
                e.PopDebugGroup();
            });

            // Each of these comes back alone after the bundles, and each time the next one is missing.
            string[] problems =
            [
                "No pipeline is set.", "The render pipeline \"r\" takes a bind group 0, and there is none.", "A shader of the render pipeline \"r\" needs 8 bytes of immediate data from 0 on, and not all of them are set.",
                "The render pipeline \"r\" takes a vertex buffer 0, and there is none.", "No index buffer is set.",
            ];
            foreach (GpuRenderBundle[] bundles in (GpuRenderBundle[][])[[], [empty], [first], [second, first], [first, first]])
            {
                string names = $"[{string.Join(", ", bundles.Select(static bundle => bundle.Label))}]";
                for (int known = 0; known < parts.Length; known++)
                {
                    Check.Equal($"The command buffer \"c\" could not be created. Command {7 + known + 1} of the render pass \"p\", DrawIndexed, is wrong. {problems[known]}", make.FindProblem(encoder =>
                    {
                        GpuRenderPassEncoder pass = encoder.BeginRenderPass(descriptor);
                        All(pass);
                        pass.ExecuteBundles(bundles);
                        Array.ForEach(parts[..known], part => part(pass));
                        pass.DrawIndexed(3);
                        pass.End();
                    }), $"What the device says of a draw after {names}");
                }

                // A bundle cannot know what is set in the pass.
                string dump = make.Run(backend, encoder =>
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(descriptor);
                    pass.SetViewport(1, 2, 3, 4, 0, 1);
                    pass.SetScissorRect(1, 2, 3, 4);
                    pass.SetBlendConstant(new(1, 2, 3, 4));
                    pass.SetStencilReference(5);
                    pass.BeginOcclusionQuery(1);
                    pass.PushDebugGroup("open");
                    All(pass);
                    pass.ExecuteBundles(bundles);
                    All(pass);
                    pass.PopDebugGroup();
                    pass.EndOcclusionQuery();
                    pass.End();
                });
                const string Drawn = """
                    SetRenderPipeline("r")
                    SetBindGroup(0, "g", [])
                    SetImmediates(0, 0000000000000000)
                    SetVertexBuffer(0, "buffer", 0, 1024)
                    SetIndexBuffer("buffer", Uint16, 0, 1024)
                    DrawIndexed(3, 1, 0, 0, 0)

                    """;
                const string Grouped = """
                    PushDebugGroup("group")
                    SetRenderPipeline("other")
                    Draw(1, 1, 0, 0)
                    PopDebugGroup()

                    """;
                string expected = $"BeginOcclusionQuery(1)\nPushDebugGroup(\"open\")\n{Drawn}{string.Concat(bundles.Select(bundle => bundle == empty ? "" : bundle == first ? Drawn : Grouped))}{Drawn}PopDebugGroup()\nEndOcclusionQuery(1)\nEndRenderPass()\n";
                string[] lines = dump.Split('\n');
                Check.EqualText(expected, string.Concat(lines.SkipWhile(static line => !line.Contains("BeginOcclusionQuery", StringComparison.Ordinal)).Select(static line => $"{line.Trim()}\n"))[..^1], $"What the backend gets for {names}");
                Check.Equal(2, lines.Count(static line => line.Contains("SetViewport", StringComparison.Ordinal)), "How often the viewport is set, that of the beginning included");
            }

            void All(GpuRenderEncoder encoder)
            {
                Array.ForEach(parts, part => part(encoder));
                encoder.DrawIndexed(3);
            }
        }

        AssertClean(backend);
    }

    private static void EncodersFollowTheRules()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            (string Problem, GpuTextureFormat?[] Wrong, GpuTextureFormat? WrongDepth, GpuTextureFormat?[] Right, GpuTextureFormat? RightDepth)[] rules =
            [
                ("It has 9 color formats, and maxColorAttachments is 8.", [.. new GpuTextureFormat?[8], R8Unorm], null, [.. new GpuTextureFormat?[7], R8Unorm], null),
                ("It has 9 color formats, and maxColorAttachments is 8.", new GpuTextureFormat?[9], Depth32Float, new GpuTextureFormat?[8], Depth32Float),
                ("Its color 1 has the format Depth32Float, and no color can be drawn to that.", [null, Depth32Float], null, [null, R32Float], null),
                ("Its color 0 has the format R8Snorm, and no color can be drawn to that on a device without texture-formats-tier1.", [R8Snorm], null, [R8Unorm], null),
                ("A sample of all its colors counts for 48 bytes, and maxColorAttachmentBytesPerSample is 32.", [Rgba32Float, Rgba32Uint, Rgba32Sint], null, [Rgba32Float, null, Rgba32Sint], null),
                ("Its format for depth and stencil is Rgba8Unorm, which has neither.", [R8Unorm], Rgba8Unorm, [R8Unorm], Stencil8),
                ("It draws to nothing. There has to be a color, or depth or stencil.", [], null, [], Depth16Unorm),
                ("It draws to nothing. There has to be a color, or depth or stencil.", [null, null], null, [null, R8Unorm], null),
            ];
            foreach ((string problem, GpuTextureFormat?[] wrong, GpuTextureFormat? wrongDepth, GpuTextureFormat?[] right, GpuTextureFormat? rightDepth) in rules)
            {
                Check.Equal(problem, string.Join(' ', RenderTargets.FindProblems(device, wrong, wrongDepth)), "All that is wrong");
                GpuRenderBundleEncoder? encoder = null;
                Check.Equal($"The render bundle encoder \"encoder\" could not be created. {problem}", ErrorOf(device, () => encoder = Bundles(device, wrong, wrongDepth)), "What the device says");
                Check.Equal(("encoder", device, false), (encoder!.Label, encoder.Device, encoder.IsValid), "The encoder");

                // Its commands are of no matter, and there is an error for the bundle as well.
                Check.Equal(null, ErrorOf(device, () =>
                {
                    encoder.SetVertexBuffer(99, null);
                    encoder.Draw(1);
                }), "What the device says of commands");
                GpuRenderBundle? bundle = null;
                Check.Equal($"The render bundle \"b\" could not be created. The render bundle encoder \"encoder\" is invalid. {problem}", ErrorOf(device, () => bundle = encoder.Finish(new() { Label = "b" })), "What it says of the bundle");
                Check.Equal(("b", device, false), (bundle!.Label, bundle.Device, bundle.IsValid), "The bundle");

                Check.Equal(null, ErrorOf(device, () =>
                {
                    encoder = Bundles(device, right, rightDepth);
                    bundle = encoder.Finish();
                }), $"What is wrong with the counterpart to \"{problem}\"");
                Check.Equal((true, true, ""), (encoder.IsValid, bundle.IsValid, bundle.Label), "The encoder and the bundle");
            }

            // What the application does with its list later makes no difference.
            GpuTextureFormat?[] formats = [Any];
            GpuRenderBundleEncoder kept = Bundles(device, formats);
            formats[0] = R8Unorm;
            Check.Equal(null, ErrorOf(device, () =>
            {
                kept.SetPipeline(new PassThings(device).Render("r", []));
                kept.Finish();
            }), "What is wrong with a pipeline for the formats that were there at the beginning");
        }

        AssertClean(backend);
    }

    private static void BundlesFitThePass()
    {
        var (instance, device, backend) = OpenDevice();
        var (elsewhere, other, otherBackend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        using (elsewhere)
        {
            var make = new PassThings(device);
            GpuTexture color = make.Texture("color"), second = make.Texture("second", R8Unorm), several = make.Texture("several", Rgba8Unorm, samples: 4), both = make.Texture("both", Depth24PlusStencil8);
            GpuRenderPassDescriptor usual = new() { Label = "p", ColorAttachments = [Color(View(color))] };
            Assert(null, usual, Bundles(device));
            Assert(null, usual, Bundles(device, [Any, null, null]));
            Assert(null, new() { Label = "p", ColorAttachments = [Color(View(color)), null] }, Bundles(device));
            Assert(null, new() { Label = "p", ColorAttachments = [Color(View(several))] }, Bundles(device, [Rgba8Unorm], samples: 4));
            Assert("The render bundle \"b\" draws to R8Unorm with 1 sample, and the render pass \"p\" has R32Float with 1 sample.", usual, Bundles(device, [R8Unorm]));
            Assert("The render bundle \"b\" draws to nothing, R32Float with 1 sample, and the render pass \"p\" has R32Float with 1 sample.", usual, Bundles(device, [null, Any]));
            Assert("The render bundle \"b\" draws to R32Float with 1 sample, and the render pass \"p\" has R32Float, R8Unorm with 1 sample.", new() { Label = "p", ColorAttachments = [Color(View(color)), Color(View(second))] }, Bundles(device));
            Assert("The render bundle \"b\" draws to R32Float, Depth24PlusStencil8 with 1 sample, and the render pass \"p\" has R32Float with 1 sample.", usual, Bundles(device, [Any], Depth24PlusStencil8));
            Assert("The render bundle \"b\" draws to Rgba8Unorm with 1 sample, and the render pass \"p\" has Rgba8Unorm with 4 samples.", new() { Label = "p", ColorAttachments = [Color(View(several))] }, Bundles(device, [Rgba8Unorm]));
            Assert("The render bundle \"b\" belongs to another device.", usual, Bundles(other));

            // What the pass only reads, the bundle must not write. It has to say so, whatever is in it. The other way round, nobody minds.
            foreach ((bool passKeepsDepth, bool passKeepsStencil, bool keepsDepth, bool keepsStencil) in
                from bits in Enumerable.Range(0, 16) select ((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0))
            {
                var descriptor = new GpuRenderPassDescriptor
                {
                    Label = "p",
                    ColorAttachments = [],
                    DepthStencilAttachment = new()
                    {
                        View = View(both), DepthClearValue = 0,
                        DepthReadOnly = passKeepsDepth, DepthLoadOp = passKeepsDepth ? null : GpuLoadOp.Clear, DepthStoreOp = passKeepsDepth ? null : GpuStoreOp.Store,
                        StencilReadOnly = passKeepsStencil, StencilLoadOp = passKeepsStencil ? null : GpuLoadOp.Clear, StencilStoreOp = passKeepsStencil ? null : GpuStoreOp.Store,
                    },
                };
                string? what = passKeepsDepth && !keepsDepth ? "depths" : passKeepsStencil && !keepsStencil ? "stencil values" : null;
                Assert(
                    what is null ? null : $"The render pass \"p\" only reads {what}, and the render bundle \"b\" does not say that it does so too.",
                    descriptor, Bundles(device, [], Depth24PlusStencil8, keepsDepth: keepsDepth, keepsStencil: keepsStencil));
            }

            // One that is wrong is enough, and then nothing is done.
            GpuRenderBundle broken = null!;
            ErrorOf(device, () =>
            {
                GpuRenderBundleEncoder bundles = Bundles(device);
                bundles.Draw(1);
                broken = bundles.Finish(new() { Label = "broken" });
            });
            GpuRenderBundle right = Bundles(device).Finish();
            Check.Equal("The command buffer \"c\" could not be created. Command 1 of the render pass \"p\", ExecuteBundles, is wrong. The render bundle \"broken\" is invalid.", make.FindProblem(encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(usual);
                pass.ExecuteBundles(right, broken);
                pass.End();
            }), "What the device says of a bundle that is invalid");

            void Assert(string? problem, GpuRenderPassDescriptor descriptor, GpuRenderBundleEncoder bundles)
            {
                GpuRenderBundle bundle = bundles.Finish(new() { Label = "b" });
                Action<GpuCommandEncoder> run = encoder =>
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(descriptor);
                    pass.ExecuteBundles(bundle);
                    pass.End();
                };
                if (problem is null)
                    make.Run(backend, run);
                else
                    Check.Equal($"The command buffer \"c\" could not be created. Command 1 of the render pass \"p\", ExecuteBundles, is wrong. {problem}", make.FindProblem(run), "What the device says");
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    private static void UsesCountInThePass()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer");
            GpuTexture texture = make.Texture("texture"), target = make.Texture("target");
            GpuBindGroup storing = make.Group("storing", (Storage, buffer)), uniform = make.Group("uniform", (Uniform, buffer)), sampled = make.Group("sampled", (Sampled, View(target)));
            GpuRenderBundle writes = Bundle(device, "writes", e => e.SetBindGroup(0, storing)), reads = Bundle(device, "reads", e => e.SetBindGroup(0, uniform)), samples = Bundle(device, "samples", e => e.SetBindGroup(0, sampled));
            GpuRenderBundle vertices = Bundle(device, "vertices", e => e.SetVertexBuffer(0, buffer)), indices = Bundle(device, "indices", e => e.SetIndexBuffer(buffer, GpuIndexFormat.Uint16));
            const string End = "What is written there can be used in no other way at the same time.";

            // A bundle alone.
            GpuRenderBundleEncoder bundles = Bundles(device);
            bundles.SetBindGroup(0, storing);
            bundles.SetBindGroup(0, uniform);
            Check.Equal($"The render bundle \"b\" could not be created. The buffer \"buffer\" is used as uniform buffer and as storage in the same render bundle. {End}", ErrorOf(device, () =>
                Check.True(!bundles.Finish(new() { Label = "b" }).IsValid, "The bundle is invalid.")), "What the device says of a bundle");

            // Two of them, or one and the pass around it.
            string conflict(string uses, string place = "") => $"The command buffer \"c\" could not be created. The render pass \"p\" is wrong. {uses} in the same render pass{place}. {End}";
            Assert(null, pass => pass.ExecuteBundles(writes, writes));
            Assert(null, pass => pass.ExecuteBundles(reads, vertices, indices));
            Assert(conflict("The buffer \"buffer\" is used as uniform buffer and as storage"), pass => pass.ExecuteBundles(reads, writes));
            Assert(conflict("The buffer \"buffer\" is used as vertex buffer and as storage"), pass =>
            {
                pass.ExecuteBundles(writes);
                pass.ExecuteBundles(vertices);
            });
            Assert(conflict("The buffer \"buffer\" is used as index buffer and as storage"), pass =>
            {
                pass.SetBindGroup(0, storing);
                pass.ExecuteBundles(indices);
            });
            Assert(conflict("The texture \"target\" is used as sampled texture and as color attachment", ", in mip level 0"), pass => pass.ExecuteBundles(samples));

            void Assert(string? problem, Action<GpuRenderPassEncoder> record)
            {
                Action<GpuCommandEncoder> run = encoder =>
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { Label = "p", ColorAttachments = [Color(View(target))] });
                    record(pass);
                    pass.End();
                };
                if (problem is null)
                    make.Run(backend, run);
                else
                    Check.Equal(problem, make.FindProblem(run), "What the device says");
            }
        }

        AssertClean(backend);
    }

    private static void BundlesAreUsedAgain()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer uniforms = make.Buffer("uniforms"), numbers = make.Buffer("numbers");
            GpuTexture sampled = make.Texture("sampled"), target = make.Texture("target");
            GpuBindGroup group = make.Group("g", (Uniform, uniforms), (Sampled, View(sampled)));
            GpuRenderPipeline pipeline = make.Render("r", group);
            GpuRenderBundle bundle = Bundle(device, "b", e =>
            {
                e.SetPipeline(pipeline);
                e.SetBindGroup(0, group);
                e.DrawIndirect(numbers, 0);
            });

            // Nobody has written anything of this, so the first pass has it cleared. The bundle itself knows nothing of that.
            string dump = Run(2);
            Check.Equal((3, 4), (Count(dump, "\nClear") + (dump.StartsWith("Clear", StringComparison.Ordinal) ? 1 : 0), Count(dump, "DrawIndirect(\"numbers\", 0)")), "What is cleared for the first two passes, and their draws");
            Check.Equal((0, 2), (Count(Run(1), "ClearTexture"), Count(Run(1), "DrawIndirect(\"numbers\", 0)")), "What is cleared for the third pass, and its draws");
            make.Run(backend, encoder => encoder.BeginRenderPass(new() { ColorAttachments = [Color(View(sampled), store: GpuStoreOp.Discard)] }).End());
            Check.Equal(1, Count($"\n{Run(1)}", "\nClearTexture(\"sampled\""), "What is cleared after another pass has discarded it");

            // What is in it can change, and then it can be destroyed. The bundle is valid all the same.
            uniforms.Destroy();
            Check.True(bundle.IsValid, "The bundle is valid.");
            Check.Equal("The commands could not be submitted. The buffer \"uniforms\" was destroyed. The command buffer \"c\" uses it.", ErrorOf(device, () => device.Queue.Submit(Record(1))), "What the queue says");

            // After all that, only the encoder has ended.
            Check.Equal(null, ErrorOf(device, () => Record(3)), "What the device says of more passes");

            string Run(int passes)
            {
                backend.Dumps = [];
                Check.Equal(null, ErrorOf(device, () => device.Queue.Submit(Record(passes))), "What is wrong with the passes");
                backend.Finish(backend.Submitted);
                return string.Concat(backend.Dumps);
            }

            GpuCommandBuffer Record(int passes)
            {
                GpuCommandEncoder encoder = make.Encoder();
                for (int i = 0; i < passes; i++)
                {
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { ColorAttachments = [Color(View(target))] });
                    pass.ExecuteBundles(bundle);
                    pass.ExecuteBundles(bundle);
                    pass.End();
                }

                return encoder.Finish(new() { Label = "c" });
            }

            static int Count(string text, string part) => text.Split(part).Length - 1;
        }

        AssertClean(backend);
    }
}
