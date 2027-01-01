using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Compute passes: what reaches the backend for a dispatch, and what has to be there before that.</summary>
internal static class ComputePassTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the backend gets what a dispatch needs, in the promised order, and nothing else", DispatchesAreRecorded));
        tests.Add(("each rule for dispatches can be broken alone, and what comes nearest to that is right", DispatchesFollowTheRules));
        tests.Add(("each dispatch stands alone in what it uses", DispatchesStandAlone));
        tests.Add(("32 bits have to be enough to count workgroups and invocations, if a shader wants to know their number", CountsFitInto32Bits));
        tests.Add(("what a dispatch uses and nobody has written is cleared before its pass", UnwrittenThingsAreCleared));
        tests.Add(("a dispatch allocates nothing once everything is warm", DispatchesAllocateNothing));
    }

    private static void DispatchesAreRecorded()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer first = make.Buffer("first"), second = make.Buffer("second"), numbers = make.Buffer("numbers");
            GpuBindGroup a = make.Group("a", (Uniform, first)), b = make.Group("b", (DynamicUniform, new GpuBufferBinding(first, 0, 256)), (DynamicStorage, new GpuBufferBinding(second, 256, 256)));
            GpuBindGroup other = make.Group("other", a.Layout, second), another = make.Group("another", b.Layout, new GpuBufferBinding(first, 0, 256), new GpuBufferBinding(numbers, 0, 256)), unused = make.Group("unused", (Storage, first));
            GpuPipelineLayout layout = make.PipelineLayout(8, a.Layout, null, b.Layout);
            GpuComputePipeline one = make.Compute("one", layout), two = make.Compute("two", layout), three = make.Compute("three", a), empty = make.Compute("empty", []);
            make.Run(backend, encoder => Array.ForEach([first, second, numbers], buffer => encoder.ClearBuffer(buffer)));

            CommandStreamTests.AssertText("""
                BeginComputePass("p")
                    SetComputePipeline("one")
                    SetBindGroup(0, "a", [])
                    SetBindGroup(2, "b", [256, 512])
                    SetImmediates(0, 0102030400000000)
                    UseBuffer("first", Uniform)
                    UseBuffer("second", Storage)
                    DispatchWorkgroups(1, 2, 3)
                    InsertDebugMarker("nothing changes")
                    UseBuffer("first", Uniform)
                    UseBuffer("second", Storage)
                    DispatchWorkgroups(4, 1, 1)
                    InsertDebugMarker("another pipeline with the same layout")
                    SetComputePipeline("two")
                    UseBuffer("first", Uniform)
                    UseBuffer("second", Storage)
                    UseBuffer("numbers", Indirect)
                    DispatchWorkgroupsIndirect("numbers", 4)
                    InsertDebugMarker("other offsets, and other immediate data")
                    SetBindGroup(2, "b", [0, 512])
                    SetImmediates(4, 05060708)
                    UseBuffer("first", Uniform)
                    UseBuffer("second", Storage)
                    DispatchWorkgroups(1, 1, 1)
                    InsertDebugMarker("another layout")
                    SetComputePipeline("three")
                    SetBindGroup(0, "a", [])
                    UseBuffer("first", Uniform)
                    DispatchWorkgroups(1, 1, 1)
                    PushDebugGroup("back again")
                        SetComputePipeline("one")
                        SetBindGroup(0, "other", [])
                        SetBindGroup(2, "another", [768, 0])
                        SetImmediates(0, 0102030405060708)
                        UseBuffer("second", Uniform)
                        UseBuffer("first", Uniform)
                        UseBuffer("numbers", Storage)
                        DispatchWorkgroups(1, 1, 1)
                    PopDebugGroup()
                    SetComputePipeline("empty")
                    DispatchWorkgroups(65535, 1, 1)
                EndComputePass()

                """, make.Run(backend, encoder =>
            {
                GpuComputePassEncoder pass = encoder.BeginComputePass(new() { Label = "p" });

                // The order does not matter, and neither does what nobody needs.
                pass.SetImmediates(0, [1, 2, 3, 4]);
                pass.SetBindGroup(1, unused);
                pass.SetBindGroup(2, b, 256, 512);
                pass.SetBindGroup(0, other);
                pass.SetPipeline(three);
                pass.SetPipeline(one);
                pass.SetBindGroup(0, a);
                pass.DispatchWorkgroups(1, 2, 3);

                pass.InsertDebugMarker("nothing changes");
                pass.SetPipeline(one);
                pass.SetBindGroup(0, a);
                pass.SetBindGroup(2, b, 256, 512);
                pass.SetBindGroup(1, null);
                pass.DispatchWorkgroups(4);

                // These are empty. So nobody has to do anything.
                pass.DispatchWorkgroups(0);
                pass.DispatchWorkgroups(1, 0);
                pass.DispatchWorkgroups(1, 1, 0);

                pass.InsertDebugMarker("another pipeline with the same layout");
                pass.SetPipeline(two);
                pass.DispatchWorkgroupsIndirect(numbers, 4);

                pass.InsertDebugMarker("other offsets, and other immediate data");
                pass.SetBindGroup(2, b, 0, 512);
                pass.SetImmediates(4, [5, 6, 7, 8]);
                pass.SetImmediates(8, [9, 10, 11, 12]);
                pass.DispatchWorkgroups(1);

                pass.InsertDebugMarker("another layout");
                pass.SetPipeline(three);
                pass.DispatchWorkgroups(1);

                pass.PushDebugGroup("back again");
                pass.SetBindGroup(0, other);
                pass.SetBindGroup(2, another, 768, 0);
                pass.SetPipeline(one);
                pass.DispatchWorkgroups(1);
                pass.PopDebugGroup();

                pass.SetPipeline(empty);
                pass.DispatchWorkgroups(65535);
                pass.End();
            }));

            Check.Equal("BeginComputePass(\"\")\nEndComputePass()\n", make.Run(backend, static encoder => encoder.BeginComputePass().End()), "A pass without anything");
        }

        AssertClean(backend);
    }

    /// <summary>A rule for dispatches.</summary>
    /// <param name="Command">The command that is wrong.</param>
    /// <param name="Problem">What the device says of it.</param>
    /// <param name="Wrong">Breaks this rule and no other, with the last command.</param>
    /// <param name="Right">Does something that differs only a little, and is right.</param>
    private sealed record Rule(string Command, string Problem, Action<GpuComputePassEncoder> Wrong, Action<GpuComputePassEncoder> Right);

    private static void DispatchesFollowTheRules()
    {
        // Together with 12, this comes back to 8.
        const ulong AlmostAll = ulong.MaxValue - 3;
        const string Direct = nameof(GpuComputePassEncoder.DispatchWorkgroups), Indirect = nameof(GpuComputePassEncoder.DispatchWorkgroupsIndirect);
        var (instance, device, backend) = OpenDevice();
        var (elsewhere, other, otherBackend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        using (elsewhere)
        {
            var make = new PassThings(device);
            GpuBuffer numbers = make.Buffer("numbers"), plain = make.Buffer("plain", GpuBufferUsage.CopyDst), foreign = new PassThings(other).Buffer("foreign");
            GpuBuffer broken = make.Broken(static make => make.Buffer("broken", GpuBufferUsage.Indirect | GpuBufferUsage.MapRead));
            GpuBindGroup storing = make.Group("storing", (Storage, numbers)), reading = make.Group("reading", (StorageRead, numbers));
            GpuComputePipeline idle = make.Compute("idle", []), writer = make.Compute("writer", storing), reader = make.Compute("reader", reading);
            Rule[] rules =
            [
                new(Direct, "No pipeline is set.", static p => p.DispatchWorkgroups(1), p => Run(p, idle)),
                new(Direct, "No pipeline is set.", static p => p.DispatchWorkgroups(0), p => Run(p, idle)),
                new(Direct, "There are 65536 x 1 x 1 workgroups, and maxComputeWorkgroupsPerDimension is 65535.", p => Run(p, idle, 65536), p => Run(p, idle, 65535)),
                new(Direct, "There are 1 x 65536 x 1 workgroups, and maxComputeWorkgroupsPerDimension is 65535.", p => Run(p, idle, 1, 65536), p => Run(p, idle, 1, 65535)),
                new(Direct, "There are 1 x 1 x 4294967295 workgroups, and maxComputeWorkgroupsPerDimension is 65535.", p => Run(p, idle, 1, 1, uint.MaxValue), p => Run(p, idle, 1, 1, 65535)),

                // That there is nothing to do makes no difference.
                new(Direct, "There are 0 x 65536 x 1 workgroups, and maxComputeWorkgroupsPerDimension is 65535.", p => Run(p, idle, 0, 65536), p => Run(p, idle, 0, 65535)),

                new(Indirect, "No pipeline is set.", p => p.DispatchWorkgroupsIndirect(numbers, 0), p => RunIndirect(p, idle, numbers, 0)),
                new(Indirect, "The buffer \"broken\" is invalid.", p => RunIndirect(p, idle, broken, 0), p => RunIndirect(p, idle, numbers, 0)),
                new(Indirect, "The buffer \"foreign\" belongs to another device.", p => RunIndirect(p, idle, foreign, 0), p => RunIndirect(p, idle, numbers, 0)),
                new(Indirect, "This takes a buffer with the usage Indirect, and the buffer \"plain\" has CopyDst.", p => RunIndirect(p, idle, plain, 0), p => RunIndirect(p, idle, numbers, 0)),
                new(Indirect, "The numbers begin at byte 2 of the buffer \"numbers\", and that has to be a multiple of 4.", p => RunIndirect(p, idle, numbers, 2), p => RunIndirect(p, idle, numbers, 4)),
                new(Indirect, "The numbers have 12 bytes from 1016 on, and the buffer \"numbers\" has 1024.", p => RunIndirect(p, idle, numbers, 1016), p => RunIndirect(p, idle, numbers, 1012)),
                new(Indirect, $"The numbers have 12 bytes from {AlmostAll} on, and the buffer \"numbers\" has 1024.", p => RunIndirect(p, idle, numbers, AlmostAll), p => RunIndirect(p, idle, numbers, 1012)),
                new(
                    Indirect, "The buffer \"numbers\" is used as indirect buffer and as storage in the same dispatch. What is written there can be used in no other way at the same time.",
                    p =>
                    {
                        p.SetBindGroup(0, storing);
                        RunIndirect(p, writer, numbers, 0);
                    },
                    p =>
                    {
                        p.SetBindGroup(0, reading);
                        RunIndirect(p, reader, numbers, 0);
                    }),
            ];
            foreach (Rule rule in rules)
            {
                int commands = 0;
                string? problem = make.FindProblem(encoder =>
                {
                    GpuComputePassEncoder pass = encoder.BeginComputePass(new() { Label = "p" });
                    rule.Wrong(pass);
                    pass.End();
                });
                while (problem?.Contains($" Command {commands} ", StringComparison.Ordinal) == false && commands < 9)
                    commands++;
                Check.Equal($"The command buffer \"c\" could not be created. Command {commands} of the compute pass \"p\", {rule.Command}, is wrong. {rule.Problem}", problem, "What the device says");
                make.Run(backend, encoder =>
                {
                    GpuComputePassEncoder pass = encoder.BeginComputePass();
                    rule.Right(pass);
                    pass.End();
                });
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);

        static void Run(GpuComputePassEncoder pass, GpuComputePipeline pipeline, uint x = 1, uint y = 1, uint z = 1)
        {
            pass.SetPipeline(pipeline);
            pass.DispatchWorkgroups(x, y, z);
        }

        static void RunIndirect(GpuComputePassEncoder pass, GpuComputePipeline pipeline, GpuBuffer buffer, ulong offset)
        {
            pass.SetPipeline(pipeline);
            pass.DispatchWorkgroupsIndirect(buffer, offset);
        }
    }

    private static void DispatchesStandAlone()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer buffer = make.Buffer("buffer"), second = make.Buffer("second");
            GpuTexture texture = make.Texture("texture", levels: 2, layers: 2);
            GpuBindGroup writes = make.Group("writes", (Storage, buffer)), reads = make.Group("reads", (Uniform, buffer));
            GpuComputePipeline writer = make.Compute("writer", writes), reader = make.Compute("reader", reads), both = make.Compute("both", writes, reads);

            // First a shader writes, and then another one reads. That is fine, because the first one has finished by then.
            make.Run(backend, encoder =>
            {
                GpuComputePassEncoder pass = encoder.BeginComputePass();
                pass.SetPipeline(writer);
                pass.SetBindGroup(0, writes);
                pass.DispatchWorkgroups(1);
                pass.SetPipeline(reader);
                pass.SetBindGroup(0, reads);
                pass.DispatchWorkgroups(1);

                // What is set and does not belong to the pipeline is of no matter either.
                pass.SetBindGroup(1, writes);
                pass.DispatchWorkgroups(1);
                pass.End();
            });

            // But a single dispatch cannot do both, even if it has no workgroups.
            AssertConflict("The buffer \"buffer\" is used as uniform buffer and as storage", both, 1, writes, reads);
            AssertConflict("The buffer \"buffer\" is used as uniform buffer and as storage", both, 0, writes, reads);
            AssertConflict(null, both, 1, writes, make.Group("reads", reads.Layout, second));

            // For textures, each mip level and each layer stands for itself.
            AssertTextures(null, View(texture), View(texture, 1));
            AssertTextures(null, View(texture), View(texture, 0, 1));
            AssertTextures("The texture \"texture\" is used as sampled texture and as write-only storage in the same dispatch, in mip level 0 and layer 1", View(texture, 0, 1), View(texture, 0, 1));
            AssertTextures("The texture \"texture\" is used as sampled texture and as write-only storage in the same dispatch, in mip level 1 and layer 0", View(texture, 1), View(texture, 0, 0, levels: 2));

            void AssertTextures(string? problem, GpuTextureView written, GpuTextureView read)
            {
                GpuBindGroup group = make.Group("textures", (TextureWrite, written), (Sampled, read));
                AssertConflict(problem, make.Compute("p", group), 1, group);
            }

            void AssertConflict(string? problem, GpuComputePipeline pipeline, uint count, params GpuBindGroup[] groups)
            {
                string? found = make.FindProblem(encoder =>
                {
                    GpuComputePassEncoder pass = encoder.BeginComputePass(new() { Label = "p" });
                    pass.SetPipeline(pipeline);
                    foreach ((int index, GpuBindGroup group) in groups.Index())
                        pass.SetBindGroup((uint)index, group);
                    pass.DispatchWorkgroups(count);
                    pass.End();
                });
                if (problem is not null)
                    problem = $"The command buffer \"c\" could not be created. Command {groups.Length + 2} of the compute pass \"p\", DispatchWorkgroups, is wrong. {problem}{(problem.Contains("dispatch") ? "" : " in the same dispatch")}. What is written there can be used in no other way at the same time.";
                Check.Equal(problem, found, $"What is wrong with the groups {string.Join(" and ", groups.Select(static group => group.Label))}");
            }
        }

        AssertClean(backend);
    }

    private static void CountsFitInto32Bits()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            var make = new PassThings(device);
            const string Groups = "@compute @workgroup_size(SIZE) fn main(@builtin(workgroup_index) i : u32) {}", Invocations = "@compute @workgroup_size(SIZE) fn main(@builtin(global_invocation_index) i : u32) {}";
            const string GroupProblem = "The shader asks for 'workgroup_index', and 32 bits are not enough to count ", InvocationProblem = "The shader asks for 'global_invocation_index', and 32 bits are not enough to count ";

            // 65535 x 65537 is the largest number with 32 bits.
            Assert(null, Groups, "256", 65535, 65535);
            Assert($"{GroupProblem}8589672450 workgroups.", Groups, "1", 65535, 65535, 2);
            Assert($"{GroupProblem}281462092005375 workgroups.", Groups, "1", 65535, 65535, 65535);
            Assert(null, Groups, "1", 65535, 65535, 0);
            Assert(null, Invocations, "1", 65535, 65535);
            Assert($"{InvocationProblem}8589672450 invocations.", Invocations, "2", 65535, 65535);
            Assert(null, Invocations, "257 - 2", 65535, 257);
            Assert($"{InvocationProblem}4311678720 invocations.", Invocations, "8, 4, 8", 65535, 257);

            // Whoever does not ask for a number does not care.
            Assert(null, Idle.Replace("(1)", "(SIZE)", StringComparison.Ordinal), "256", 65535, 65535, 65535);

            // The size can come from a constant.
            Assert(null, $"override size = 1u; {Invocations}", "size", 65535, 65535);
            Assert($"{InvocationProblem}8589672450 invocations.", $"override size = 2u; {Invocations}", "size", 65535, 65535);

            // Another thread may make the pipeline.
            GpuComputePipeline aside = Loop.Run(() => device.CreateComputePipelineAsync(new() { Layout = make.PipelineLayout(), Compute = new() { Module = make.Module(Invocations.Replace("SIZE", "2", StringComparison.Ordinal)) } }));
            AssertPipeline($"{InvocationProblem}8589672450 invocations.", aside, 65535, 65535, 1);

            void Assert(string? problem, string code, string size, uint x, uint y, uint z = 1) =>
                AssertPipeline(problem, make.Compute("counts", make.PipelineLayout(), code.Replace("SIZE", size, StringComparison.Ordinal)), x, y, z);

            void AssertPipeline(string? problem, GpuComputePipeline pipeline, uint x, uint y, uint z)
            {
                string? found = make.FindProblem(encoder =>
                {
                    GpuComputePassEncoder pass = encoder.BeginComputePass(new() { Label = "p" });
                    pass.SetPipeline(pipeline);
                    pass.DispatchWorkgroups(x, y, z);
                    pass.End();
                });
                Check.Equal(problem is null ? null : $"The command buffer \"c\" could not be created. Command 2 of the compute pass \"p\", DispatchWorkgroups, is wrong. {problem}", found, $"What is wrong with {x} x {y} x {z} workgroups");
            }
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
            GpuBuffer read = make.Buffer("read", size: 1022), written = make.Buffer("written"), numbers = make.Buffer("numbers"), unused = make.Buffer("unused");
            GpuTexture texture = make.Texture("texture", levels: 2, layers: 3);
            GpuBindGroup buffers = make.Group("buffers", (StorageRead, new GpuBufferBinding(read, 0, 4)), (Storage, written)), textures = make.Group("textures", (Sampled, View(texture, 1, 2)), (TextureWrite, View(texture)));
            GpuComputePipeline pipeline = make.Compute("p", buffers), other = make.Compute("other", textures);
            string Dispatch() => make.Run(backend, encoder =>
            {
                encoder.ClearBuffer(written, 0, 256);
                GpuComputePassEncoder pass = encoder.BeginComputePass();
                pass.SetPipeline(pipeline);
                pass.SetBindGroup(0, buffers);
                pass.DispatchWorkgroups(1);
                pass.SetPipeline(other);
                pass.SetBindGroup(0, textures);
                pass.SetBindGroup(1, make.Group("unused", (Uniform, unused)));
                pass.DispatchWorkgroupsIndirect(numbers, 0);
                pass.End();
            });

            // The shader may reach all of a buffer, and it may write only some bytes. So there has to be something everywhere. Inside of a pass, nothing can be cleared.
            string[] lines = Dispatch().ReplaceLineEndings("\n").Split('\n');
            CommandStreamTests.AssertText("""
                UseBuffer("written", CopyDestination)
                ClearBuffer("written", 0, 256)
                UseBuffer("read", CopyDestination)
                ClearBuffer("read", 0, 1024)
                UseBuffer("written", CopyDestination)
                ClearBuffer("written", 256, 768)
                ClearTexture("texture", level 0, layer 0)
                ClearTexture("texture", level 1, layer 2)
                UseBuffer("numbers", CopyDestination)
                ClearBuffer("numbers", 0, 1024)
                BeginComputePass("")
                """, string.Join('\n', lines[..11]));
            Check.Equal(1, lines.Count(static line => line.StartsWith("Begin", StringComparison.Ordinal)), "Passes");

            // Now there is something in all of this, and it stays.
            Check.Equal(0, Dispatch().Split('\n')[2..].Count(static line => line.StartsWith("Clear", StringComparison.Ordinal)), "What is cleared the next time, apart from what the application clears");

            // What an empty dispatch uses needs nothing.
            GpuBuffer idle = make.Buffer("idle");
            GpuBindGroup group = make.Group("group", (Uniform, idle));
            Check.True(!make.Run(backend, encoder =>
            {
                GpuComputePassEncoder pass = encoder.BeginComputePass();
                pass.SetPipeline(make.Compute("p", group));
                pass.SetBindGroup(0, group);
                pass.DispatchWorkgroups(0);
                pass.End();
            }).Contains("Clear", StringComparison.Ordinal), "Nothing is cleared for an empty dispatch.");
        }

        AssertClean(backend);
    }

    private static void DispatchesAllocateNothing()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var make = new PassThings(device);
            GpuBuffer first = make.Buffer("first"), second = make.Buffer("second"), numbers = make.Buffer("numbers");
            GpuTexture texture = make.Texture("texture", levels: 2);
            GpuBindGroup plain = make.Group("plain", (Uniform, first), (Sampled, View(texture)), (Sampled, View(texture, 0, 0, levels: 2))), moving = make.Group("moving", (DynamicStorage, new GpuBufferBinding(second, 0, 256)));
            GpuBindGroup equal = make.Group("equal", (Uniform, first), (Sampled, View(texture)), (Sampled, View(texture, 1)));
            GpuPipelineLayout layout = make.PipelineLayout(16, plain.Layout, moving.Layout);
            GpuComputePipeline one = make.Compute("one", layout), two = make.Compute("two", layout), three = make.Compute("three", plain);
            long few = Measure(10), many = Measure(10_000);

            // What is allocated for the pass itself can change by some bytes as soon as the runtime has optimized the code for that.
            Check.True(many < few + 1000, $"A frame with 10 rounds allocates {few} bytes, and one with 10,000 allocates {many}.");
            Check.True(few < 2000, $"These are only the encoder, the pass and the command buffer. They have {few} bytes.");

            long Measure(int count)
            {
                long least = long.MaxValue;
                for (int frame = 0; frame < 10; frame++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    GpuCommandEncoder encoder = device.CreateCommandEncoder();
                    GpuComputePassEncoder pass = encoder.BeginComputePass();
                    for (uint i = 0; i < count; i++)
                    {
                        pass.SetPipeline(one);
                        pass.SetBindGroup(0, plain);
                        pass.SetBindGroup(1, moving, i % 3 * 256);
                        pass.SetImmediates(i % 4 * 4, [1, 2, 3, 4]);
                        pass.DispatchWorkgroups(1);
                        pass.DispatchWorkgroups(0);
                        pass.SetPipeline(two);
                        pass.DispatchWorkgroupsIndirect(numbers, 0);
                        pass.SetBindGroup(1, null);
                        pass.SetBindGroup(0, equal);
                        pass.SetPipeline(three);
                        pass.DispatchWorkgroups(1, 2, 3);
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
