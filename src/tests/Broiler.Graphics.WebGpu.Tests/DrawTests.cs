using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Draws, in render passes as well as in render bundles: pipelines, vertex buffers, index buffers, and the numbers for a draw.</summary>
internal static class DrawTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the backend gets what a draw needs, in the promised order, and nothing else", DrawsAreRecorded));
        tests.Add(("each rule for draws can be broken alone, and what comes nearest to that is right", DrawsFollowTheRules));
        tests.Add(("a pipeline draws only where the formats and samples are the same", PipelinesFitTheTargets));
        tests.Add(("a pipeline cannot write depths or stencil values that are only to be read", PipelinesKeepWhatIsOnlyRead));
        tests.Add(("a draw does not go beyond the end of a vertex buffer, unless nobody can know", VertexBuffersAreLargeEnough));
        tests.Add(("strips are drawn with indices of the format that their pipeline says", StripsHaveTheirIndexFormat));
        tests.Add(("bind groups and vertex buffers that are set share a limit, up to the last one of each", GroupsAndBuffersShareALimit));
        tests.Add(("a draw allocates nothing once everything is warm", DrawsAllocateNothing));
    }

    private static void DrawsAreRecorded()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer vertices = make.Buffer("vertices"), instances = make.Buffer("instances"), indices = make.Buffer("indices"), numbers = make.Buffer("numbers"), unused = make.Buffer("unused"), uniforms = make.Buffer("uniforms");
            GpuTextureView target = View(make.Texture("target"));
            GpuBindGroup group = make.Group("g", (DynamicUniform, new GpuBufferBinding(uniforms, 0, 256)));
            GpuPipelineLayout layout = make.PipelineLayout(4, null, group.Layout);
            GpuRenderPipeline one = make.Render("one", layout, [Vertices(16), null, Vertices(8, GpuVertexStepMode.Instance, 1)]), two = make.Render("two", layout, [Vertices(4)]), none = make.Render("none", []);
            make.Run(backend, encoder => Array.ForEach([vertices, instances, indices, numbers, unused, uniforms], buffer => encoder.ClearBuffer(buffer)));

            const string Commands = """
                SetRenderPipeline("one")
                SetBindGroup(1, "g", [256])
                SetImmediates(0, 01020304)
                SetVertexBuffer(0, "vertices", 0, 1024)
                SetVertexBuffer(2, "instances", 64, 128)
                Draw(3, 2, 5, 1)
                Draw(1, 1, 0, 0)
                SetIndexBuffer("indices", Uint16, 2, 1022)
                DrawIndexed(6, 1, 4, -7, 0)
                SetVertexBuffer(0, "instances", 0, 1024)
                DrawIndexed(1, 1, 0, 0, 0)
                DrawIndirect("numbers", 4)
                DrawIndexedIndirect("numbers", 8)
                SetRenderPipeline("two")
                SetIndexBuffer("indices", Uint32, 4, 16)
                DrawIndexed(4, 1, 0, 0, 0)
                SetIndexBuffer("indices", Uint16, 4, 16)
                DrawIndexed(4, 1, 0, 0, 0)
                SetRenderPipeline("none")
                Draw(3, 1, 0, 0)
                SetRenderPipeline("one")
                SetBindGroup(1, "g", [256])
                SetImmediates(0, 01020304)
                Draw(3, 1, 0, 0)
                SetBindGroup(1, "g", [512])
                SetImmediates(0, 05060708)
                SetVertexBuffer(2, "vertices", 0, 8)
                DrawIndexed(4, 1, 0, 0, 0)

                """;
            string dump = make.Run(backend, encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { ColorAttachments = [Color(target)] });
                Record(pass);
                pass.End();
            });
            CommandStreamTests.AssertText(Commands, CommandsOf(dump));

            // In a bundle, it is the same.
            GpuRenderBundleEncoder bundles = device.CreateRenderBundleEncoder(new() { ColorFormats = [Any] });
            Record(bundles);
            GpuRenderBundle bundle = bundles.Finish();
            string other = make.Run(backend, encoder =>
            {
                GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { ColorAttachments = [Color(target)] });
                pass.ExecuteBundles(bundle);
                pass.End();
            });
            Check.EqualText(dump, other, "What the backend gets for a bundle");

            void Record(GpuRenderEncoder encoder)
            {
                // The order does not matter, and neither does what nobody needs. But that the buffer is used in the pass does not depend on a draw.
                encoder.SetVertexBuffer(0, vertices);
                encoder.SetVertexBuffer(1, unused);
                encoder.SetVertexBuffer(2, instances, 64, 128);
                encoder.SetImmediates(0, [1, 2, 3, 4]);
                encoder.SetIndexBuffer(unused, GpuIndexFormat.Uint32);
                encoder.SetBindGroup(1, group, 256);
                encoder.SetPipeline(two);
                encoder.SetPipeline(one);
                encoder.Draw(3, 2, 5, 1);

                // Nothing of this changes anything, and the draws are empty.
                encoder.SetVertexBuffer(0, vertices, 0, 1024);
                encoder.SetVertexBuffer(1, null);
                encoder.SetPipeline(one);
                encoder.Draw(0);
                encoder.Draw(1, 0);
                encoder.Draw(1);

                encoder.SetIndexBuffer(indices, GpuIndexFormat.Uint16, 2);
                encoder.DrawIndexed(0);
                encoder.DrawIndexed(3, 0);
                encoder.DrawIndexed(6, 1, 4, -7);
                encoder.SetVertexBuffer(0, instances);
                encoder.SetIndexBuffer(indices, GpuIndexFormat.Uint16, 2, 1022);
                encoder.DrawIndexed(1);
                encoder.DrawIndirect(numbers, 4);
                encoder.DrawIndexedIndirect(numbers, 8);

                // Another pipeline with the same layout changes only the pipeline, and with another layout, buffers stay.
                encoder.SetPipeline(two);
                encoder.SetIndexBuffer(indices, GpuIndexFormat.Uint32, 4, 16);
                encoder.DrawIndexed(4);
                encoder.SetIndexBuffer(indices, GpuIndexFormat.Uint16, 4, 16);
                encoder.DrawIndexed(4);
                encoder.SetPipeline(none);
                encoder.Draw(3);
                encoder.SetPipeline(one);
                encoder.Draw(3);
                encoder.SetBindGroup(1, group, 512);
                encoder.SetImmediates(0, [5, 6, 7, 8]);
                encoder.SetVertexBuffer(2, vertices, 0, 8);
                encoder.DrawIndexed(4);
            }

            // Everything that was set counts as used. Of the rest, only the commands are of interest here.
            string[] lines = dump.Split('\n');
            CommandStreamTests.AssertText("""
                UseTexture("target", level 0, layer 0, ColorAttachment)
                UseBuffer("vertices", Vertex)
                UseBuffer("unused", Index, Vertex)
                UseBuffer("instances", Vertex)
                UseBuffer("uniforms", Uniform)
                UseBuffer("indices", Index)
                UseBuffer("numbers", Indirect)
                """, string.Join('\n', lines.Where(static line => line.StartsWith("Use", StringComparison.Ordinal))));
        }

        AssertClean(backend);

        static string CommandsOf(string dump) => string.Concat(dump.Split('\n').SkipWhile(static line => !line.Contains("SetStencilReference", StringComparison.Ordinal)).Skip(1).TakeWhile(static line => line != "EndRenderPass()").Select(static line => $"{line.Trim()}\n"));
    }

    /// <summary>A rule for draws.</summary>
    /// <param name="Command">The command that is wrong.</param>
    /// <param name="Problem">What the device says of it.</param>
    /// <param name="Wrong">Breaks this rule and no other, with the last command.</param>
    /// <param name="Right">Does something that differs only a little, and is right.</param>
    private sealed record Rule(string Command, string Problem, Action<GpuRenderEncoder> Wrong, Action<GpuRenderEncoder> Right);

    /// <summary>Records something in a render pass or in a bundle that is then carried out.</summary>
    /// <returns>What the device says, without the beginning that is the same for all problems. Null if nothing is wrong, and then the backend has got it.</returns>
    private static string? FindProblem(GpuDevice device, FakeDevice backend, GpuRenderPassDescriptor target, bool isBundle, Action<GpuRenderEncoder> record)
    {
        var make = new PassThings(device);
        GpuRenderBundle? bundle = null;
        if (isBundle)
        {
            GpuTexture? any = (target.ColorAttachments.FirstOrDefault(static color => color is not null)?.View ?? target.DepthStencilAttachment!.View).Texture;
            GpuRenderBundleEncoder bundles = device.CreateRenderBundleEncoder(new()
            {
                Label = "p",
                ColorFormats = [.. target.ColorAttachments.Select(static color => color?.View.Shape.Format)],
                DepthStencilFormat = target.DepthStencilAttachment?.View.Shape.Format,
                SampleCount = any.SampleCount,
                DepthReadOnly = target.DepthStencilAttachment?.DepthReadOnly == true,
                StencilReadOnly = target.DepthStencilAttachment?.StencilReadOnly == true,
            });
            Check.Equal(null, ErrorOf(device, () => record(bundles)), "What the device says before the bundle is finished");
            const string BundleIntro = "The render bundle \"c\" could not be created. ";
            if (ErrorOf(device, () => bundle = bundles.Finish(new() { Label = "c" })) is { } problem)
            {
                Check.True(problem.StartsWith(BundleIntro, StringComparison.Ordinal), problem);
                return problem[BundleIntro.Length..];
            }
        }

        GpuCommandEncoder encoder = make.Encoder();
        Check.Equal(null, ErrorOf(device, () =>
        {
            GpuRenderPassEncoder pass = encoder.BeginRenderPass(target);
            if (bundle is null)
                record(pass);
            else
                pass.ExecuteBundles(bundle);
            pass.End();
        }), "What the device says before the encoder is finished");

        GpuCommandBuffer? commands = null;
        const string Intro = "The command buffer \"c\" could not be created. ";
        if (ErrorOf(device, () => commands = encoder.Finish(new() { Label = "c" })) is { } error)
        {
            Check.True(error.StartsWith(Intro, StringComparison.Ordinal), error);
            return error[Intro.Length..];
        }

        Check.Equal(null, ErrorOf(device, () => device.Queue.Submit(commands!)), "What the queue says");
        backend.Finish(backend.Submitted);
        return null;
    }

    private static void DrawsFollowTheRules()
    {
        // Together with what a draw needs there, this comes back to a small number.
        const ulong AlmostAll = ulong.MaxValue - 3;
        const string Index = nameof(GpuRenderEncoder.SetIndexBuffer), Vertex = nameof(GpuRenderEncoder.SetVertexBuffer), Draw = nameof(GpuRenderEncoder.Draw), DrawIndexed = nameof(GpuRenderEncoder.DrawIndexed);
        const string DrawIndirect = nameof(GpuRenderEncoder.DrawIndirect), DrawIndexedIndirect = nameof(GpuRenderEncoder.DrawIndexedIndirect);
        const GpuIndexFormat Uint16 = GpuIndexFormat.Uint16, Uint32 = GpuIndexFormat.Uint32;
        var (instance, device, backend) = OpenDevice();
        var (elsewhere, other, otherBackend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        using (elsewhere)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer"), plain = make.Buffer("plain", GpuBufferUsage.CopyDst), odd = make.Buffer("odd", size: 7), foreign = new PassThings(other).Buffer("foreign");
            GpuBuffer broken = make.Broken(static make => make.Buffer("broken", GpuBufferUsage.Index | GpuBufferUsage.Vertex | GpuBufferUsage.Indirect | GpuBufferUsage.MapRead));
            GpuRenderPipeline idle = make.Render("r", []), taking = make.Render("taking", make.PipelineLayout(), [null, Vertices(16)]);
            Action<GpuRenderEncoder> ready = e =>
            {
                e.SetPipeline(idle);
                e.SetIndexBuffer(buffer, Uint16, 0, 16);
            };
            Action<GpuRenderEncoder> With(Action<GpuRenderEncoder> last) => e =>
            {
                ready(e);
                last(e);
            };
            Action<GpuRenderEncoder> Taking(Action<GpuRenderEncoder> last) => e =>
            {
                e.SetPipeline(taking);
                e.SetVertexBuffer(1, buffer);
                last(e);
            };
            Rule[] rules =
            [
                new(Index, "The buffer \"broken\" is invalid.", e => e.SetIndexBuffer(broken, Uint16), e => e.SetIndexBuffer(buffer, Uint16)),
                new(Index, "The buffer \"foreign\" belongs to another device.", e => e.SetIndexBuffer(foreign, Uint16), e => e.SetIndexBuffer(buffer, Uint16)),
                new(Index, "This takes a buffer with the usage Index, and the buffer \"plain\" has CopyDst.", e => e.SetIndexBuffer(plain, Uint16), e => e.SetIndexBuffer(buffer, Uint16)),
                new(Index, "The indices begin at byte 1 of the buffer \"buffer\". With the format Uint16, that has to be a multiple of 2.", e => e.SetIndexBuffer(buffer, Uint16, 1), e => e.SetIndexBuffer(buffer, Uint16, 2)),
                new(Index, "The indices begin at byte 2 of the buffer \"buffer\". With the format Uint32, that has to be a multiple of 4.", e => e.SetIndexBuffer(buffer, Uint32, 2), e => e.SetIndexBuffer(buffer, Uint32, 4)),
                new(Index, "There are to be 20 bytes from 1008 on, and the buffer \"buffer\" has 1024.", e => e.SetIndexBuffer(buffer, Uint32, 1008, 20), e => e.SetIndexBuffer(buffer, Uint32, 1008, 16)),
                new(Index, "There are to be 0 bytes from 1028 on, and the buffer \"buffer\" has 1024.", e => e.SetIndexBuffer(buffer, Uint32, 1028), e => e.SetIndexBuffer(buffer, Uint32, 1024)),
                new(Index, $"There are to be 8 bytes from {AlmostAll} on, and the buffer \"buffer\" has 1024.", e => e.SetIndexBuffer(buffer, Uint32, AlmostAll, 8), e => e.SetIndexBuffer(buffer, Uint32, 0, 7)),
                new(Index, $"There are to be {ulong.MaxValue} bytes from 4 on, and the buffer \"buffer\" has 1024.", e => e.SetIndexBuffer(buffer, Uint32, 4, ulong.MaxValue), e => e.SetIndexBuffer(buffer, Uint32, 4, 1020)),

                new(Vertex, "There is no vertex buffer 8, because maxVertexBuffers is 8.", e => e.SetVertexBuffer(8, buffer), e => e.SetVertexBuffer(7, buffer)),
                new(Vertex, "There is no vertex buffer 4294967295, because maxVertexBuffers is 8.", e => e.SetVertexBuffer(uint.MaxValue, null), e => e.SetVertexBuffer(7, null)),
                new(Vertex, "The buffer \"broken\" is invalid.", e => e.SetVertexBuffer(0, broken), e => e.SetVertexBuffer(0, buffer)),
                new(Vertex, "The buffer \"foreign\" belongs to another device.", e => e.SetVertexBuffer(0, foreign), e => e.SetVertexBuffer(0, buffer)),
                new(Vertex, "This takes a buffer with the usage Vertex, and the buffer \"plain\" has CopyDst.", e => e.SetVertexBuffer(0, plain), e => e.SetVertexBuffer(0, buffer)),
                new(Vertex, "The vertices begin at byte 2 of the buffer \"buffer\", and that has to be a multiple of 4.", e => e.SetVertexBuffer(0, buffer, 2), e => e.SetVertexBuffer(0, buffer, 4)),
                new(Vertex, "There are to be 17 bytes from 1008 on, and the buffer \"buffer\" has 1024.", e => e.SetVertexBuffer(0, buffer, 1008, 17), e => e.SetVertexBuffer(0, buffer, 1008, 15)),
                new(Vertex, "There are to be 0 bytes from 1028 on, and the buffer \"buffer\" has 1024.", e => e.SetVertexBuffer(0, buffer, 1028), e => e.SetVertexBuffer(0, buffer, 1024)),
                new(Vertex, $"There are to be 8 bytes from {AlmostAll} on, and the buffer \"buffer\" has 1024.", e => e.SetVertexBuffer(0, buffer, AlmostAll, 8), e => e.SetVertexBuffer(0, buffer, 0, 0)),
                new(Vertex, "There is no buffer, so there cannot be 0 bytes from 4 on.", e => e.SetVertexBuffer(0, null, 4), e => e.SetVertexBuffer(0, null, 0)),
                new(Vertex, "There is no buffer, so there cannot be 8 bytes from 0 on.", e => e.SetVertexBuffer(0, null, 0, 8), e => e.SetVertexBuffer(0, null, 0, 0)),

                new(Draw, "No pipeline is set.", static e => e.Draw(3), With(static e => e.Draw(3))),
                new(Draw, "No pipeline is set.", static e => e.Draw(0, 0), With(static e => e.Draw(0, 0))),
                new(DrawIndexed, "No pipeline is set.", e =>
                {
                    e.SetIndexBuffer(buffer, Uint16);
                    e.DrawIndexed(3);
                }, With(static e => e.DrawIndexed(3))),
                new(DrawIndirect, "No pipeline is set.", e => e.DrawIndirect(buffer, 0), With(e => e.DrawIndirect(buffer, 0))),
                new(DrawIndexedIndirect, "No pipeline is set.", e =>
                {
                    e.SetIndexBuffer(buffer, Uint16);
                    e.DrawIndexedIndirect(buffer, 0);
                }, With(e => e.DrawIndexedIndirect(buffer, 0))),

                new(Draw, "The render pipeline \"taking\" takes a vertex buffer 1, and there is none.", e =>
                {
                    e.SetPipeline(taking);
                    e.SetVertexBuffer(0, buffer);
                    e.Draw(0);
                }, Taking(static e => e.Draw(0))),
                new(Draw, "The render pipeline \"taking\" takes a vertex buffer 1, and there is none.", Taking(static e =>
                {
                    e.SetVertexBuffer(1, null);
                    e.Draw(1);
                }), Taking(static e =>
                {
                    e.SetVertexBuffer(0, null);
                    e.Draw(1);
                })),
                new(DrawIndirect, "The render pipeline \"taking\" takes a vertex buffer 1, and there is none.", e =>
                {
                    e.SetPipeline(taking);
                    e.DrawIndirect(buffer, 0);
                }, Taking(e => e.DrawIndirect(buffer, 0))),

                new(DrawIndexed, "No index buffer is set.", e =>
                {
                    e.SetPipeline(idle);
                    e.DrawIndexed(0);
                }, With(static e => e.DrawIndexed(0))),
                new(DrawIndexedIndirect, "No index buffer is set.", e =>
                {
                    e.SetPipeline(idle);
                    e.DrawIndexedIndirect(buffer, 0);
                }, With(e => e.DrawIndexedIndirect(buffer, 0))),
                new(DrawIndexed, "Index number 9 is needed, and the buffer \"buffer\" has 8 there.", With(static e => e.DrawIndexed(9)), With(static e => e.DrawIndexed(8))),
                new(DrawIndexed, "Index number 9 is needed, and the buffer \"buffer\" has 8 there.", With(static e => e.DrawIndexed(3, 1, 6)), With(static e => e.DrawIndexed(3, 1, 5))),

                // That nothing is drawn makes no difference.
                new(DrawIndexed, "Index number 9 is needed, and the buffer \"buffer\" has 8 there.", With(static e => e.DrawIndexed(0, 1, 9)), With(static e => e.DrawIndexed(0, 1, 8))),
                new(DrawIndexed, "Index number 9 is needed, and the buffer \"buffer\" has 8 there.", With(static e => e.DrawIndexed(9, 0)), With(static e => e.DrawIndexed(8, 0))),
                new(DrawIndexed, "Index number 4294967297 is needed, and the buffer \"buffer\" has 8 there.", With(static e => e.DrawIndexed(2, 1, uint.MaxValue)), With(static e => e.DrawIndexed(2, 1, 0, int.MinValue))),

                // An index that is there only in part is not there.
                new(DrawIndexed, "Index number 4 is needed, and the buffer \"odd\" has 3 there.", With(e =>
                {
                    e.SetIndexBuffer(odd, Uint16);
                    e.DrawIndexed(4);
                }), With(e =>
                {
                    e.SetIndexBuffer(odd, Uint16);
                    e.DrawIndexed(3);
                })),
                new(DrawIndexed, "Index number 1 is needed, and the buffer \"buffer\" has 0 there.", With(e =>
                {
                    e.SetIndexBuffer(buffer, Uint32, 0, 3);
                    e.DrawIndexed(1);
                }), With(e =>
                {
                    e.SetIndexBuffer(buffer, Uint32, 0, 4);
                    e.DrawIndexed(1);
                })),

                new(DrawIndirect, "The buffer \"broken\" is invalid.", With(e => e.DrawIndirect(broken, 0)), With(e => e.DrawIndirect(buffer, 0))),
                new(DrawIndirect, "The buffer \"foreign\" belongs to another device.", With(e => e.DrawIndirect(foreign, 0)), With(e => e.DrawIndirect(buffer, 0))),
                new(DrawIndirect, "This takes a buffer with the usage Indirect, and the buffer \"plain\" has CopyDst.", With(e => e.DrawIndirect(plain, 0)), With(e => e.DrawIndirect(buffer, 0))),
                new(DrawIndirect, "The numbers begin at byte 2 of the buffer \"buffer\", and that has to be a multiple of 4.", With(e => e.DrawIndirect(buffer, 2)), With(e => e.DrawIndirect(buffer, 4))),
                new(DrawIndirect, "The numbers have 16 bytes from 1012 on, and the buffer \"buffer\" has 1024.", With(e => e.DrawIndirect(buffer, 1012)), With(e => e.DrawIndirect(buffer, 1008))),
                new(DrawIndirect, $"The numbers have 16 bytes from {AlmostAll} on, and the buffer \"buffer\" has 1024.", With(e => e.DrawIndirect(buffer, AlmostAll)), With(e => e.DrawIndirect(buffer, 0))),
                new(DrawIndexedIndirect, "The buffer \"broken\" is invalid.", With(e => e.DrawIndexedIndirect(broken, 0)), With(e => e.DrawIndexedIndirect(buffer, 0))),
                new(DrawIndexedIndirect, "The buffer \"foreign\" belongs to another device.", With(e => e.DrawIndexedIndirect(foreign, 0)), With(e => e.DrawIndexedIndirect(buffer, 0))),
                new(DrawIndexedIndirect, "This takes a buffer with the usage Indirect, and the buffer \"plain\" has CopyDst.", With(e => e.DrawIndexedIndirect(plain, 0)), With(e => e.DrawIndexedIndirect(buffer, 0))),
                new(DrawIndexedIndirect, "The numbers begin at byte 6 of the buffer \"buffer\", and that has to be a multiple of 4.", With(e => e.DrawIndexedIndirect(buffer, 6)), With(e => e.DrawIndexedIndirect(buffer, 8))),
                new(DrawIndexedIndirect, "The numbers have 20 bytes from 1008 on, and the buffer \"buffer\" has 1024.", With(e => e.DrawIndexedIndirect(buffer, 1008)), With(e => e.DrawIndexedIndirect(buffer, 1004))),
            ];
            var target = new GpuRenderPassDescriptor { Label = "p", ColorAttachments = [Color(View(make.Texture("target")))] };
            foreach (bool isBundle in (bool[])[false, true])
            {
                foreach (Rule rule in rules)
                {
                    string? problem = FindProblem(device, backend, target, isBundle, rule.Wrong);
                    int number = 0;
                    while (problem?.StartsWith($"Command {number} ", StringComparison.Ordinal) == false && number < 9)
                        number++;
                    Check.Equal($"Command {number} of the render {(isBundle ? "bundle encoder" : "pass")} \"p\", {rule.Command}, is wrong. {rule.Problem}", problem, "What the device says");
                    Check.Equal(null, FindProblem(device, backend, target, isBundle, rule.Right), $"What is wrong with the counterpart to \"{rule.Problem}\"");
                }
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    private static void PipelinesFitTheTargets()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            var depth = new GpuDepthStencilState { Format = Depth24PlusStencil8, DepthWriteEnabled = false, DepthCompare = GpuCompareFunction.Always };

            // Empty places count, unless there is nothing behind them.
            Assert(true, "Rgba8Unorm, nothing, R8Unorm with 1 sample", [Rgba8Unorm, null, R8Unorm]);
            Assert(true, "Rgba8Unorm with 1 sample", [Rgba8Unorm, null], targets: [Rgba8Unorm]);
            Assert(true, "Rgba8Unorm with 1 sample", [Rgba8Unorm], targets: [Rgba8Unorm, null, null]);
            Assert(false, "Rgba8Unorm with 1 sample", [Rgba8Unorm], targets: [Bgra8Unorm]);
            Assert(false, "Rgba8Unorm with 1 sample", [Rgba8Unorm], targets: [Rgba8UnormSrgb]);
            Assert(false, "Rgba8Unorm with 1 sample", [Rgba8Unorm], targets: [null, Rgba8Unorm]);
            Assert(false, "Rgba8Unorm with 1 sample", [Rgba8Unorm], targets: [Rgba8Unorm, Rgba8Unorm]);
            Assert(false, "Rgba8Unorm, R8Unorm with 1 sample", [Rgba8Unorm, R8Unorm], targets: [Rgba8Unorm]);
            Assert(false, "Rgba8Unorm, R8Unorm with 1 sample", [Rgba8Unorm, R8Unorm], targets: [Rgba8Unorm, null]);

            // Depth and stencil have to be there in both, and samples as many.
            Assert(true, "Rgba8Unorm, Depth24PlusStencil8 with 1 sample", [Rgba8Unorm], Depth24PlusStencil8, depthStencil: depth);
            Assert(false, "Rgba8Unorm, Depth24PlusStencil8 with 1 sample", [Rgba8Unorm], Depth24PlusStencil8);
            Assert(false, "Rgba8Unorm, Depth24PlusStencil8 with 1 sample", [Rgba8Unorm], Depth24PlusStencil8, depthStencil: new() { Format = Depth24Plus, DepthWriteEnabled = false, DepthCompare = GpuCompareFunction.Always });
            Assert(false, "Rgba8Unorm with 1 sample", [Rgba8Unorm], depthStencil: depth);
            Assert(true, "Depth24PlusStencil8 with 1 sample", [], Depth24PlusStencil8, targets: [null], depthStencil: depth);
            Assert(true, "Rgba8Unorm with 4 samples", [Rgba8Unorm], samples: 4, pipelineSamples: 4);
            Assert(false, "Rgba8Unorm with 4 samples", [Rgba8Unorm], samples: 4);
            Assert(false, "Rgba8Unorm with 1 sample", [Rgba8Unorm], pipelineSamples: 4);

            void Assert(bool fits, string name, GpuTextureFormat?[] colors, GpuTextureFormat? depthStencilFormat = null, uint samples = 1, GpuTextureFormat?[]? targets = null, GpuDepthStencilState? depthStencil = null, uint pipelineSamples = 1)
            {
                var descriptor = new GpuRenderPassDescriptor
                {
                    Label = "p",
                    ColorAttachments = [.. colors.Select(format => format is null ? null : Color(View(make.Texture("color", format.Value, samples: samples))))],
                    DepthStencilAttachment = depthStencilFormat is null ? null : new() { View = View(make.Texture("depth", depthStencilFormat.Value, samples: samples)), DepthReadOnly = true, StencilReadOnly = true },
                };
                GpuRenderPipeline pipeline = make.Render("r", make.PipelineLayout(), targets: targets ?? colors, depthStencil: depthStencil, samples: pipelineSamples);
                Check.True(pipeline.IsValid, "The pipeline is valid.");
                string ofPipeline = $"{pipeline.DrawNeeds!.Targets}";
                foreach (bool isBundle in (bool[])[false, true])
                {
                    string? expected = fits ? null : $"Command 1 of the render {(isBundle ? "bundle encoder" : "pass")} \"p\", SetPipeline, is wrong. The render pipeline \"r\" draws to {ofPipeline}, and the render {(isBundle ? "bundle encoder" : "pass")} \"p\" has {name}.";
                    Check.Equal(expected, FindProblem(device, backend, descriptor, isBundle, encoder =>
                    {
                        encoder.SetPipeline(pipeline);
                        encoder.Draw(3);
                    }), $"What is wrong with a pipeline for {ofPipeline} where there is {name}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void PipelinesKeepWhatIsOnlyRead()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTexture texture = make.Texture("depth", Depth24PlusStencil8);
            GpuStencilFaceState keep = new(), write = new() { PassOp = GpuStencilOperation.Replace }, fail = new() { FailOp = GpuStencilOperation.Zero }, depthFail = new() { DepthFailOp = GpuStencilOperation.Invert };
            const string Depths = "writes depths", Stencils = "writes stencil values";

            Assert(Depths, null, true, keep, keep);
            Assert(null, null, false, keep, keep);
            Assert(Depths, Stencils, true, write, keep);

            // Each of the three operations writes, on each side that is drawn.
            foreach (GpuStencilFaceState face in (GpuStencilFaceState[])[write, fail, depthFail])
            {
                Assert(null, Stencils, false, face, keep);
                Assert(null, Stencils, false, keep, face);
                Assert(null, null, false, face, keep, GpuCullMode.Front);
                Assert(null, Stencils, false, keep, face, GpuCullMode.Front);
                Assert(null, Stencils, false, face, keep, GpuCullMode.Back);
                Assert(null, null, false, keep, face, GpuCullMode.Back);
            }

            // Without a bit to write, nothing is written. Comparing is no writing.
            Assert(null, null, false, write, write, mask: 0);
            Assert(null, Stencils, false, write, write, mask: 1);
            Assert(null, null, false, keep with { Compare = GpuCompareFunction.Less }, keep with { Compare = GpuCompareFunction.Never });

            void Assert(string? depths, string? stencils, bool writesDepth, GpuStencilFaceState front, GpuStencilFaceState back, GpuCullMode cull = GpuCullMode.None, uint mask = uint.MaxValue)
            {
                GpuRenderPipeline pipeline = make.Render(
                    "r", make.PipelineLayout(), targets: [], primitive: new() { CullMode = cull },
                    depthStencil: new() { Format = Depth24PlusStencil8, DepthWriteEnabled = writesDepth, DepthCompare = GpuCompareFunction.Always, StencilFront = front, StencilBack = back, StencilWriteMask = mask });
                Check.True(pipeline.IsValid, "The pipeline is valid.");
                foreach ((bool keepsDepth, bool keepsStencil) in ((bool, bool)[])[(false, false), (true, false), (false, true), (true, true)])
                {
                    var attachment = new GpuRenderPassDepthStencilAttachment
                    {
                        View = View(texture),
                        DepthClearValue = 0,
                        DepthReadOnly = keepsDepth,
                        DepthLoadOp = keepsDepth ? null : GpuLoadOp.Clear,
                        DepthStoreOp = keepsDepth ? null : GpuStoreOp.Store,
                        StencilReadOnly = keepsStencil,
                        StencilLoadOp = keepsStencil ? null : GpuLoadOp.Clear,
                        StencilStoreOp = keepsStencil ? null : GpuStoreOp.Store,
                    };
                    string? problem = keepsDepth && depths is not null ? depths : keepsStencil ? stencils : null;
                    foreach (bool isBundle in (bool[])[false, true])
                    {
                        string? found = FindProblem(device, backend, new() { Label = "p", ColorAttachments = [], DepthStencilAttachment = attachment }, isBundle, encoder =>
                        {
                            encoder.SetPipeline(pipeline);
                            encoder.Draw(3);
                        });
                        string name = $"render {(isBundle ? "bundle encoder" : "pass")} \"p\"";
                        Check.Equal(problem is null ? null : $"Command 1 of the {name}, SetPipeline, is wrong. The render pipeline \"r\" {problem}, and the {name} only reads them.", found, "What the device says");
                    }
                }
            }
        }

        AssertClean(backend);
    }

    private static void VertexBuffersAreLargeEnough()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer"), large = make.Buffer("large");
            var target = new GpuRenderPassDescriptor { Label = "p", ColorAttachments = [Color(View(make.Texture("target")))] };

            // The last vertex needs only what the attributes reach. Here, these are 4 bytes at the beginning of 16.
            GpuVertexBufferLayout vertices = new() { ArrayStride = 16, Attributes = [new(GpuVertexFormat.Float32, 0, 0)] }, instances = vertices with { StepMode = GpuVertexStepMode.Instance };
            Assert(null, vertices, 36, static e => e.Draw(3));
            Assert("Vertex number 3 ends at byte 36 of vertex buffer 1, and the buffer \"buffer\" has 35 there.", vertices, 35, static e => e.Draw(3));
            Assert("Vertex number 4 ends at byte 52 of vertex buffer 1, and the buffer \"buffer\" has 36 there.", vertices, 36, static e => e.Draw(2, 1, 2));
            Assert(null, vertices, 36, static e => e.Draw(2, 99, 1, 99));
            Assert("Instance number 3 ends at byte 36 of vertex buffer 1, and the buffer \"buffer\" has 35 there.", instances, 35, static e => e.Draw(1, 3));
            Assert("Instance number 3 ends at byte 36 of vertex buffer 1, and the buffer \"buffer\" has 35 there.", instances, 35, static e => e.Draw(99, 1, 99, 2));
            Assert(null, instances, 36, static e => e.Draw(99, 2, 99, 1));

            // That nothing is drawn makes no difference, as long as it does not begin at the beginning.
            Assert(null, vertices, 0, static e => e.Draw(0));
            Assert("Vertex number 1 ends at byte 4 of vertex buffer 1, and the buffer \"buffer\" has 0 there.", vertices, 0, static e => e.Draw(0, 1, 1));
            Assert("Vertex number 2 ends at byte 20 of vertex buffer 1, and the buffer \"buffer\" has 4 there.", vertices, 4, static e => e.Draw(2, 0));
            Assert(null, instances, 0, static e => e.Draw(3, 0));

            // Without a stride, all of them read the same.
            Assert(null, vertices with { ArrayStride = 0 }, 4, static e => e.Draw(uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue));
            Assert("Vertex number 8589934590 ends at byte 4 of vertex buffer 1, and the buffer \"buffer\" has 3 there.", vertices with { ArrayStride = 0 }, 3, static e => e.Draw(uint.MaxValue, 1, uint.MaxValue));
            Assert("Vertex number 8589934590 ends at byte 137438953428 of vertex buffer 1, and the buffer \"buffer\" has 1024 there.", vertices, 1024, static e => e.Draw(uint.MaxValue, 1, uint.MaxValue));

            // The attribute that reaches farthest counts. Without any, there is only the stride.
            Assert(null, new() { ArrayStride = 32, Attributes = [new(GpuVertexFormat.Float32x4, 8, 0), new(GpuVertexFormat.Float32, 20, 1)] }, 56, static e => e.Draw(2));
            Assert("Vertex number 2 ends at byte 56 of vertex buffer 1, and the buffer \"buffer\" has 52 there.", new() { ArrayStride = 32, Attributes = [new(GpuVertexFormat.Float32x4, 8, 0), new(GpuVertexFormat.Float32, 20, 1)] }, 52, static e => e.Draw(2));
            Assert(null, new() { ArrayStride = 32, Attributes = [] }, 32, static e => e.Draw(2));
            Assert("Vertex number 2 ends at byte 32 of vertex buffer 1, and the buffer \"buffer\" has 28 there.", new() { ArrayStride = 32, Attributes = [] }, 28, static e => e.Draw(2));

            // For indexed draws, nobody knows which vertices it will be. But the instances are known.
            Assert(null, vertices, 0, static e => e.DrawIndexed(8));
            Assert("Instance number 3 ends at byte 36 of vertex buffer 1, and the buffer \"buffer\" has 35 there.", instances, 35, static e => e.DrawIndexed(8, 1, 0, 0, 2));
            Assert(null, instances, 36, static e => e.DrawIndexed(8, 2, 0, 0, 1));
            foreach (GpuVertexBufferLayout layout in (GpuVertexBufferLayout[])[vertices, instances])
            {
                Assert(null, layout, 0, e => e.DrawIndirect(large, 0));
                Assert(null, layout, 0, e => e.DrawIndexedIndirect(large, 0));
            }

            void Assert(string? problem, GpuVertexBufferLayout layout, ulong size, Action<GpuRenderEncoder> draw)
            {
                GpuRenderPipeline pipeline = make.Render("r", make.PipelineLayout(), [null, layout]);
                Check.True(pipeline.IsValid, "The pipeline is valid.");
                foreach (bool isBundle in (bool[])[false, true])
                {
                    string? found = FindProblem(device, backend, target, isBundle, encoder =>
                    {
                        encoder.SetPipeline(pipeline);
                        encoder.SetIndexBuffer(large, GpuIndexFormat.Uint16);
                        encoder.SetVertexBuffer(1, buffer, 0, size);
                        draw(encoder);
                    });
                    Check.Equal(problem, found?[(found.IndexOf("is wrong. ", StringComparison.Ordinal) + "is wrong. ".Length)..], $"What is wrong with {size} bytes");
                }
            }
        }

        AssertClean(backend);
    }

    private static void StripsHaveTheirIndexFormat()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer");
            var target = new GpuRenderPassDescriptor { Label = "p", ColorAttachments = [Color(View(make.Texture("target")))] };
            foreach (GpuPrimitiveTopology topology in Enum.GetValues<GpuPrimitiveTopology>())
            {
                bool isStrip = topology is GpuPrimitiveTopology.LineStrip or GpuPrimitiveTopology.TriangleStrip;
                foreach (GpuIndexFormat? wanted in isStrip ? (GpuIndexFormat?[])[null, GpuIndexFormat.Uint16, GpuIndexFormat.Uint32] : [null])
                {
                    GpuRenderPipeline pipeline = make.Render("r", make.PipelineLayout(), primitive: new() { Topology = topology, StripIndexFormat = wanted });
                    foreach (GpuIndexFormat given in Enum.GetValues<GpuIndexFormat>())
                    {
                        string? problem = !isStrip || wanted == given ? null
                            : $"The render pipeline \"r\" draws strips, and {(wanted is null ? "it has no StripIndexFormat, so it takes no indices" : $"it takes indices of the format {wanted}")}. Those of the buffer \"buffer\" are set as {given}.";
                        foreach (bool isBundle in (bool[])[false, true])
                        {
                            Check.Equal(null, Draw(static e => e.Draw(3)), $"What is wrong with a {topology} without indices");
                            Check.Equal(problem, Draw(static e => e.DrawIndexed(3)), $"What is wrong with a {topology} for {wanted} with {given}");
                            Check.Equal(problem, Draw(e => e.DrawIndexedIndirect(buffer, 0)), $"What is wrong with a {topology} for {wanted} with {given}, if the numbers come from a buffer");

                            string? Draw(Action<GpuRenderEncoder> draw)
                            {
                                string? found = FindProblem(device, backend, target, isBundle, encoder =>
                                {
                                    encoder.SetPipeline(pipeline);
                                    encoder.SetIndexBuffer(buffer, given);
                                    draw(encoder);
                                });
                                return found?[(found.IndexOf("is wrong. ", StringComparison.Ordinal) + "is wrong. ".Length)..];
                            }
                        }
                    }
                }
            }
        }

        AssertClean(backend);
    }

    private static void GroupsAndBuffersShareALimit()
    {
        // The usual limits are so far apart that nobody can go beyond this one.
        var (instance, device, backend) = OpenDevice(limits: new GpuSupportedLimits { MaxBindGroups = 8, MaxVertexBuffers = 20 });
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer");
            GpuBindGroup group = make.Group("g", (Uniform, buffer));
            GpuRenderPipeline pipeline = make.Render("r", []);
            var target = new GpuRenderPassDescriptor { Label = "p", ColorAttachments = [Color(View(make.Texture("target")))] };
            const string Problem = "The bind groups take 5 places and the vertex buffers 20. Together, that is more than maxBindGroupsPlusVertexBuffers, which is 24.";

            // The pipeline takes none of these. What counts is only how far they go.
            Assert(null, static e => e.Draw(1), (3, 19));
            Assert(Problem, static e => e.Draw(1), (4, 19));
            Assert(Problem, static e => e.DrawIndexed(1), (4, 19));
            Assert(Problem, e => e.DrawIndirect(buffer, 0), (4, 19));
            Assert(Problem, e => e.DrawIndexedIndirect(buffer, 0), (4, 19));
            Assert(null, static e => e.Draw(1), (7, 15));
            Assert(Problem.Replace("5 places", "8 places", StringComparison.Ordinal).Replace("buffers 20", "buffers 17", StringComparison.Ordinal), static e => e.Draw(1), (7, 16));
            Assert(null, static e =>
            {
                e.SetBindGroup(4, null);
                e.Draw(1);
            }, (4, 19));
            Assert(null, static e =>
            {
                e.SetVertexBuffer(19, null);
                e.Draw(1);
            }, (4, 19));

            void Assert(string? problem, Action<GpuRenderEncoder> draw, (uint Group, uint Slot) last)
            {
                foreach (bool isBundle in (bool[])[false, true])
                {
                    string? found = FindProblem(device, backend, target, isBundle, encoder =>
                    {
                        encoder.SetPipeline(pipeline);
                        encoder.SetIndexBuffer(buffer, GpuIndexFormat.Uint16);
                        encoder.SetBindGroup(last.Group, group);
                        encoder.SetVertexBuffer(last.Slot, buffer);
                        draw(encoder);
                    });
                    Check.Equal(problem, found?[(found.IndexOf("is wrong. ", StringComparison.Ordinal) + "is wrong. ".Length)..], $"What is wrong with group {last.Group} and vertex buffer {last.Slot}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void DrawsAllocateNothing()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer first = make.Buffer("first"), second = make.Buffer("second"), numbers = make.Buffer("numbers");
            GpuBindGroup plain = make.Group("plain", (Uniform, first), (Sampled, View(make.Texture("texture", levels: 2), 0, levels: 2))), moving = make.Group("moving", (DynamicUniform, new GpuBufferBinding(second, 0, 256)));
            GpuPipelineLayout layout = make.PipelineLayout(16, plain.Layout, moving.Layout);
            GpuRenderPipeline one = make.Render("one", layout, [Vertices(16), Vertices(4, GpuVertexStepMode.Instance, 1)]), two = make.Render("two", layout), three = make.Render("three", plain);
            GpuRenderPassColorAttachment color = Color(View(make.Texture("target")));
            GpuQuerySet queries = make.Queries("queries");
            GpuRenderBundleEncoder bundles = device.CreateRenderBundleEncoder(new() { ColorFormats = [Any] });
            bundles.SetPipeline(three);
            bundles.SetBindGroup(0, plain);
            bundles.Draw(3);
            GpuRenderBundle bundle = bundles.Finish();
            long few = Measure(10), many = Measure(10_000);

            // What is allocated for the pass itself can change by some bytes as soon as the runtime has optimized the code for that.
            Check.True(many < few + 1000, $"A frame with 10 rounds allocates {few} bytes, and one with 10,000 allocates {many}.");
            Check.True(few < 6000, $"These are only the encoder, the pass and the command buffer. They have {few} bytes.");

            long Measure(int count)
            {
                long least = long.MaxValue;
                for (int frame = 0; frame < 10; frame++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    GpuCommandEncoder encoder = device.CreateCommandEncoder();
                    GpuRenderPassEncoder pass = encoder.BeginRenderPass(new() { ColorAttachments = [color], OcclusionQuerySet = queries });
                    for (uint i = 0; i < count; i++)
                    {
                        pass.SetPipeline(one);
                        pass.SetBindGroup(0, plain);
                        pass.SetBindGroup(1, moving, i % 3 * 256);
                        pass.SetImmediates(i % 4 * 4, [1, 2, 3, 4]);
                        pass.SetVertexBuffer(0, first, i % 2 * 16);
                        pass.SetVertexBuffer(1, second);
                        pass.Draw(3);
                        pass.Draw(0);
                        pass.SetPipeline(two);
                        pass.SetIndexBuffer(first, GpuIndexFormat.Uint16, i % 2 * 16);
                        pass.DrawIndexed(3);
                        pass.DrawIndirect(numbers, 0);
                        pass.DrawIndexedIndirect(numbers, 4);
                        pass.SetViewport(0, 0, 1, 1, 0, 1);
                        pass.SetScissorRect(0, 0, 1, 1);
                        pass.SetBlendConstant(default);
                        pass.SetStencilReference(i);
                        pass.SetBindGroup(1, null);
                        pass.ExecuteBundles(bundle, bundle);
                    }

                    pass.End();
                    device.Queue.Submit(encoder.Finish());
                    backend.Finish(backend.Submitted);
                    instance.Sweep();
                    least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                }

                return least;
            }
        }

        AssertClean(backend);
    }
}
