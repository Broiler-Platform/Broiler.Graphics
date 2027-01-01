using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuTextureAspect;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.Setup;
using Dimension = Broiler.Graphics.WebGpu.GpuTextureDimension;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What the queue takes and what it refuses, in which order things happen, and what is done about memory that nobody has written.</summary>
/// <remarks><see cref="QueueModelTests"/> looks at what is in buffers and textures after all of that.</remarks>
internal static class QueueTests
{
    private const GpuBufferUsage AnyCopy = GpuBufferUsage.CopySrc | GpuBufferUsage.CopyDst;
    private const GpuTextureUsage AnyTexelCopy = GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the GPU does everything in the order of the calls, and command buffers are used up", CallsComeInOrder));
        tests.Add(("each rule for a submission can be broken alone, and then the GPU does nothing of it", SubmissionsFollowTheRules));
        tests.Add(("a buffer may be mapped at any time before the submission, but not during that", OnlyTheSubmissionCounts));
        tests.Add(("each rule for writing can be broken alone, and what comes nearest to that is right", WritesFollowTheRules));
        tests.Add(("what is written between two submissions goes along with the second one", WritesAreGathered));
        tests.Add(("memory for writing grows with what is written, and a large thing gets its own", MemoryGrows));
        tests.Add(("a copy that no memory can hold is cut into halves, and not more often than it has to be", LargeWritesAreCut));
        tests.Add(("very much at a time, or very many, does not wait for a submission", ManyWritesDoNotWait));
        tests.Add(("whoever needs what was written has it submitted, and nobody else does", WritesAreSubmittedInTime));
        tests.Add(("without memory, all that was written goes first, and then it is tried again", WritesMakeRoom));
        tests.Add(("calls to wait for the queue finish in the order in which they were made", WaitsFinishInOrder));
        tests.Add(("a map that was asked for before a wait for the queue comes before that", MapsComeBeforeLaterWaits));
        tests.Add(("a lost device takes everything and does nothing, and waits for its queue end", LostDeviceDoesNothing));
        tests.Add(("a buffer that nobody has written is cleared once, right before it is read", UnwrittenBuffersAreCleared));
        tests.Add(("a texture that nobody has written is cleared once, and so is what a copy leaves out", UnwrittenTexturesAreCleared));
        tests.Add(("the CPU clears a buffer that can be mapped for writing, before the GPU ever has it", CpuClearsItsBuffers));
        tests.Add(("writing allocates nothing but the memory that the GPU copies from", WritingAllocatesNothing));
        tests.Add(("what the application has dropped goes back, although something was written into it", WritesHoldOnToNothing));
    }

    private static GpuBuffer Buffer(GpuDevice device, string label, ulong size = 16, GpuBufferUsage usage = AnyCopy, bool isMapped = false) =>
        device.CreateBuffer(new GpuBufferDescriptor { Label = label, Size = size, Usage = usage, MappedAtCreation = isMapped });

    private static GpuTexture Texture(GpuDevice device, string label, uint width = 16, uint height = 16, uint depth = 1, Dimension dimension = Dimension.D2, GpuTextureFormat format = Rgba8Unorm, uint levels = 1) =>
        device.CreateTexture(new GpuTextureDescriptor { Label = label, Size = new(width, height, depth), Dimension = dimension, Format = format, Usage = AnyTexelCopy, MipLevelCount = levels });

    private static GpuCommandBuffer Record(GpuDevice device, string label, Action<GpuCommandEncoder> record)
    {
        GpuCommandEncoder encoder = device.CreateCommandEncoder();
        record(encoder);
        return encoder.Finish(new GpuCommandBufferDescriptor { Label = label });
    }

    /// <summary>How many submissions something brings.</summary>
    private static ulong CountSubmissions(FakeDevice backend, Action action)
    {
        ulong before = backend.Submitted;
        action();
        return backend.Submitted - before;
    }

    /// <summary>The commands in the last submission, but not what they announce before them.</summary>
    private static string LastCommands(FakeDevice backend) =>
        string.Join('\n', backend.Dumps![^1].Split('\n').Where(static line => line.Length > 0 && !line.StartsWith("Use", StringComparison.Ordinal)));

    private static void CallsComeInOrder()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            backend.Dumps = [];
            GpuBuffer from = Buffer(device, "from"), to = Buffer(device, "to");
            GpuTexture picture = Texture(device, "picture", 4, 4);
            device.Queue.WriteBuffer(from, 0, new byte[16]);
            GpuCommandBuffer first = Record(device, "first", encoder => encoder.CopyBufferToBuffer(from, to)), second = Record(device, "second", encoder => encoder.ClearBuffer(to, 4, 8));
            device.Queue.WriteTexture(new(picture), new byte[64], new(0, 16, 4), new(4, 4));
            Check.Throws<ArgumentNullException>(() => device.Queue.Submit(first, null!), "No second command buffer");
            Check.Equal((true, 0ul), (first.IsValid, backend.Submitted), "Whether the first one can still be used, and submissions");
            device.Queue.Submit(first, second);
            Check.Equal((false, false, 1ul), (first.IsValid, second.IsValid, backend.Submitted), "Whether either can still be used, and submissions");
            CommandStreamTests.AssertText("""
                UseBuffer("from", CopySource)
                UseBuffer("from" #1, CopyDestination)
                CopyBufferToBuffer("from", 0, "from" #1, 0, 16)
                UseBuffer("from", CopySource)
                UseTexture("picture", level 0, layer 0, CopyDestination)
                CopyBufferToTexture("from", at 512, 256 a row, 4 rows an image, "picture", level 0, layer 0, (0, 0, 0), 4 x 4 x 1)
                UseBuffer("from", CopySource)
                UseBuffer("to", CopyDestination)
                CopyBufferToBuffer("from", 0, "to", 0, 16)
                UseBuffer("to", CopyDestination)
                ClearBuffer("to", 4, 8)

                """, backend.Dumps[0]);

            // One can also submit nothing. That still takes along what was written.
            device.Queue.WriteBuffer(from, 4, new byte[4]);
            device.Queue.Submit();
            Check.Equal("CopyBufferToBuffer(\"from\", 0, \"from\" #1, 4, 4)", LastCommands(backend), "What the second submission does");

            // Bytes that were taken are not taken again, and an array can be used for the next ones at once.
            byte[] bytes = [1, 2, 3, 4];
            device.Queue.WriteBuffer(to, 0, bytes);
            bytes[0] = 9;
            device.Queue.WriteBuffer(to, 12, bytes);
            device.Queue.Submit();
            backend.Finish(3);
            Check.Equal("01020304000000000000000009020304", Convert.ToHexString(((FakeDevice.Buffer)to.Backend).Bytes), "What is in the buffer in the end");
        }

        AssertClean(backend);
    }

    /// <summary>Things that commands use, and three command buffers that use them.</summary>
    private sealed class Work
    {
        public Work(GpuDevice device)
        {
            Device = device;
            (Source, Destination, Mappable, Results, Other) =
                (Buffer(device, "source"), Buffer(device, "destination"), Buffer(device, "mappable", usage: GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc), Buffer(device, "results", usage: GpuBufferUsage.QueryResolve), Buffer(device, "other"));
            (Picture, Copy) = (Texture(device, "picture"), Texture(device, "copy"));
            Queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Label = "queries", Type = GpuQueryType.Occlusion, Count = 1 });
            Commands =
            [
                Record(device, "first", encoder => encoder.ClearBuffer(Other)),
                Record(device, "second", encoder =>
                {
                    encoder.CopyBufferToBuffer(Source, Destination);
                    encoder.CopyTextureToTexture(new(Picture), new(Copy), new(16, 16));
                    encoder.ResolveQuerySet(Queries, 0, 1, Results, 0);

                    // The GPU has nothing to do for this one, but the rules are the same.
                    encoder.CopyBufferToBuffer(Mappable, Other, 0);
                }),
                Record(device, "third", static _ => { }),
            ];
        }

        public GpuDevice Device { get; }

        public GpuBuffer Source { get; }

        public GpuBuffer Destination { get; }

        public GpuBuffer Mappable { get; }

        public GpuBuffer Results { get; }

        public GpuBuffer Other { get; }

        public GpuTexture Picture { get; }

        public GpuTexture Copy { get; }

        public GpuQuerySet Queries { get; }

        /// <summary>What is to be submitted.</summary>
        public GpuCommandBuffer[] Commands { get; set; }

        public void Map(bool isRight = true, bool hasToEnd = true)
        {
            Task map = Mappable.MapAsync(isRight ? GpuMapMode.Write : GpuMapMode.Read);
            if (hasToEnd)
                Loop.Run(() => map.ContinueWith(static _ => { }, TaskContinuationOptions.ExecuteSynchronously));
        }
    }

    private static void SubmissionsFollowTheRules()
    {
        var (elsewhere, other, otherBackend) = OpenDevice();
        const string Mapped = "The buffer \"mappable\" is mapped. The command buffer \"second\" uses it.", Pending = "The buffer \"mappable\" is about to be mapped. The command buffer \"second\" uses it.";
        const string Again = "The command buffer \"second\" was submitted before, and that can be done only once.";
        foreach ((string problem, Action<Work> wrong, Action<Work>? right) in new (string, Action<Work>, Action<Work>?)[]
        {
            // The command buffers themselves.
            (Again, static work => work.Commands = [.. work.Commands, work.Commands[1]], null),
            (Again, static work => work.Device.Queue.Submit(work.Commands[1]), static work => work.Device.Queue.Submit()),
            ("The command buffer \"wrong\" is invalid.",
                static work => work.Commands[2] = Record(work.Device, "wrong", static encoder => encoder.PopDebugGroup()),
                static work => work.Commands[2] = Record(work.Device, "right", static encoder => encoder.InsertDebugMarker("mark"))),
            ("The command buffer \"foreign\" belongs to another device.",
                work => work.Commands[2] = Record(other, "foreign", static _ => { }),
                static work => work.Commands[2] = Record(work.Device, "own", static _ => { })),

            // What they use. All of it was fine when it was recorded.
            ("The buffer \"source\" was destroyed. The command buffer \"second\" uses it.", static work => work.Source.Destroy(), static work => Buffer(work.Device, "source").Destroy()),
            ("The buffer \"destination\" was destroyed. The command buffer \"second\" uses it.", static work => work.Destination.Destroy(), null),
            ("The buffer \"results\" was destroyed. The command buffer \"second\" uses it.", static work => work.Results.Destroy(), null),
            ("The buffer \"other\" was destroyed. The command buffer \"first\" uses it.", static work => work.Other.Destroy(), null),
            ("The texture \"picture\" was destroyed. The command buffer \"second\" uses it.", static work => work.Picture.Destroy(), null),
            ("The texture \"copy\" was destroyed. The command buffer \"second\" uses it.", static work => work.Copy.Destroy(), null),
            ("The query set \"queries\" was destroyed. The command buffer \"second\" uses it.", static work => work.Queries.Destroy(), null),
            (Mapped, static work => work.Map(), static work => { work.Map(); work.Mappable.Unmap(); }),
            (Mapped, static work => { work.Map(); work.Mappable.GetMappedRange(); }, static work => { work.Map(); work.Mappable.GetMappedRange(); work.Mappable.Unmap(); }),
            (Pending, static work => work.Map(hasToEnd: false), static work => { work.Map(hasToEnd: false); work.Mappable.Unmap(); }),

            // One that will be refused is in nobody's way, neither before nor after that.
            (Pending, static work => work.Map(hasToEnd: false), static work => work.Map(isRight: false, hasToEnd: false)),
            (Pending, static work => work.Map(hasToEnd: false), static work => work.Map(isRight: false)),
        })
        {
            Play(problem, wrong);
            Play(null, right);
        }

        elsewhere.Dispose();
        AssertClean(otherBackend);

        // This is about a binding, so the commands come from no encoder yet.
        foreach (bool isDestroyed in (bool[])[true, false])
        {
            foreach (string label in (string[])["bound", "shown"])
            {
                var (instance, device, backend) = OpenDevice();
                using (instance)
                {
                    GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Label = "bound", Size = 16, Usage = GpuBufferUsage.Storage });
                    GpuTexture texture = device.CreateTexture(new GpuTextureDescriptor { Label = "shown", Size = new(4, 4), Format = Rgba8Unorm, Usage = GpuTextureUsage.TextureBinding });
                    GpuBindGroupLayout layout = device.CreateBindGroupLayout(new GpuBindGroupLayoutDescriptor
                    {
                        Entries = [new() { Binding = 0, Visibility = GpuShaderStage.Compute, Buffer = new() { Type = GpuBufferBindingType.Storage } }, new() { Binding = 1, Visibility = GpuShaderStage.Compute, Texture = new() }],
                    });
                    GpuBindGroup group = device.CreateBindGroup(new GpuBindGroupDescriptor { Layout = layout, Entries = [new(0, buffer), new(1, texture)] });
                    CommandStream stream = device.Resources!.Streams.Rent();
                    stream.BeginComputePass("");
                    stream.SetBindGroup(0, group, []);
                    stream.EndComputePass();
                    if (isDestroyed && label == "bound")
                        buffer.Destroy();
                    else if (isDestroyed)
                        texture.Destroy();
                    Check.Equal(
                        isDestroyed ? $"The commands could not be submitted. The {(label == "bound" ? "buffer" : "texture")} \"{label}\" was destroyed. The command buffer \"c\" uses it." : null,
                        ErrorOf(device, () => device.Queue.Submit(new GpuCommandBuffer(device, "c", stream))),
                        $"What the device says of a group with \"{label}\"");
                    Check.Equal(isDestroyed ? 0ul : 1ul, backend.Submitted, "Submissions");
                }

                AssertClean(backend);
            }
        }

        static void Play(string? problem, Action<Work>? change)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                var work = new Work(device);
                GpuBuffer written = Buffer(device, "written");
                ulong submissions = 0;
                string? error = ErrorOf(device, () =>
                {
                    // What is wrong with the change is nothing that the queue has to say.
                    device.PushErrorScope(GpuErrorFilter.Validation);
                    change?.Invoke(work);
                    device.PopErrorScopeAsync();
                    device.Queue.WriteBuffer(written, 0, [1, 2, 3, 4]);
                    submissions = CountSubmissions(backend, () => device.Queue.Submit(work.Commands));
                });
                Check.Equal(problem is null ? null : $"The commands could not be submitted. {problem}", error, "What the device says");
                Check.Equal(problem is null ? 1ul : 0, submissions, "Submissions");
                Check.True(work.Commands.All(static commands => !commands.IsValid), "All of the command buffers are used up.");

                // What was written before is not lost, whatever comes of the submission.
                device.Queue.Submit();
                backend.Finish(backend.Submitted);
                Check.Equal("01020304", Convert.ToHexString(((FakeDevice.Buffer)written.Backend).Bytes.AsSpan(0, 4)), "What was written before");
            }

            AssertClean(backend);
        }
    }

    /// <summary>The same as in the suite: the order of recording, mapping and submitting.</summary>
    private static void OnlyTheSubmissionCounts()
    {
        foreach ((string order, bool isMapped, bool isRight) in new (string, bool, bool)[]
        {
            ("record map unmap finish submit", false, true),
            ("record map finish unmap submit", false, true),
            ("record finish map unmap submit", false, true),
            ("map record unmap finish submit", false, true),
            ("map record finish unmap submit", false, true),
            ("map record finish submit unmap", false, false),
            ("record map finish submit unmap", false, false),
            ("record finish map submit unmap", false, false),
            ("record unmap finish submit", true, true),
            ("record finish unmap submit", true, true),
            ("record finish submit unmap", true, false),
        })
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                GpuBuffer buffer = Buffer(device, "b", 4, GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc, isMapped), target = Buffer(device, "t", 4);
                GpuCommandEncoder encoder = device.CreateCommandEncoder();
                GpuCommandBuffer commands = null!;
                string? error = ErrorOf(device, () =>
                {
                    foreach (string step in order.Split(' '))
                    {
                        switch (step)
                        {
                            case "record": encoder.CopyBufferToBuffer(buffer, target); break;
                            case "map": Loop.Run(() => buffer.MapAsync(GpuMapMode.Write)); break;
                            case "unmap": buffer.Unmap(); break;
                            case "finish": commands = encoder.Finish(); break;
                            case "submit": device.Queue.Submit(commands); break;
                        }
                    }
                });
                Check.Equal(isRight, error is null, $"Whether this is right: {order}");
            }

            AssertClean(backend);
        }
    }

    private static void WritesFollowTheRules()
    {
        var (instance, device, backend) = OpenDevice();
        var (elsewhere, other, otherBackend) = OpenDevice();
        using (instance)
        using (elsewhere)
        {
            GpuBuffer buffer = Buffer(device, "b"), broken = null!;
            Check.True(ErrorOf(device, () => broken = Buffer(device, "b", usage: AnyCopy | GpuBufferUsage.MapRead)) is not null, "There is no such buffer.");
            GpuBuffer destroyed = Buffer(device, "b"), mapped = Buffer(device, "b", usage: GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst), pending = Buffer(device, "b", usage: GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst);
            destroyed.Destroy();
            Loop.Run(() => mapped.MapAsync(GpuMapMode.Read));
            foreach ((string? problem, GpuBuffer destination, ulong offset, int length) in new (string?, GpuBuffer, ulong, int)[]
            {
                ("The destination begins at byte 2 of the buffer \"b\", and that has to be a multiple of 4.", buffer, 2, 4),
                (null, buffer, 4, 4),
                ("The destination has 20 bytes from 0 on, and the buffer \"b\" has 16.", buffer, 0, 20),
                (null, buffer, 0, 16),
                ("The destination has 8 bytes from 12 on, and the buffer \"b\" has 16.", buffer, 12, 8),
                (null, buffer, 12, 4),

                // Nothing is something too, as far as the rules go.
                ("The destination has 0 bytes from 20 on, and the buffer \"b\" has 16.", buffer, 20, 0),
                (null, buffer, 16, 0),
                ("The destination has 4 bytes from 18446744073709551612 on, and the buffer \"b\" has 16.", buffer, ulong.MaxValue - 3, 4),
                ("The destination needs the usage CopyDst, and the buffer \"b\" has CopySrc.", Buffer(device, "b", usage: GpuBufferUsage.CopySrc), 0, 4),
                (null, Buffer(device, "b", usage: GpuBufferUsage.CopyDst), 0, 4),
                ("The buffer \"b\" is invalid. It is to be the destination.", broken, 0, 4),
                ("The buffer \"b\" belongs to another device. It is to be the destination.", Buffer(other, "b"), 0, 4),
                ("The buffer \"b\" was destroyed.", destroyed, 0, 4),
                ("The buffer \"b\" is mapped.", mapped, 0, 4),
                ("The buffer \"b\" is mapped.", Buffer(device, "b", isMapped: true), 0, 4),
                (null, pending, 0, 4),
            })
            {
                Check.Equal(
                    problem is null ? null : $"The data could not be written into the buffer \"b\". {problem}",
                    ErrorOf(device, () => device.Queue.WriteBuffer(destination, offset, new byte[length])),
                    $"What the device says of {length} bytes at {offset}");
            }

            Check.Equal("The data could not be written into the buffer \"b\". The buffer \"b\" is about to be mapped.", ErrorOf(device, () =>
            {
                pending.MapAsync(GpuMapMode.Read);
                device.Queue.WriteBuffer(pending, 0, new byte[4]);
            }), "What it says while the buffer is about to be mapped");
            foreach (int length in (int[])[1, 2, 3, 5, 18])
                Check.Throws<InvalidOperationException>(() => device.Queue.WriteBuffer(buffer, 0, new byte[length]), $"{length} bytes");
            Check.Throws<InvalidOperationException>(() => device.Queue.WriteBuffer(broken, 0, new byte[3]), "3 bytes, which counts before anything else");
            Check.Throws<ArgumentNullException>(() => device.Queue.WriteBuffer(null!, 0, new byte[4]), "No buffer");

            // The rules for texels are the same as for a copy, and the tests for copies have them. These are the ones on the texture itself.
            GpuTexture texture = Texture(device, "t"), brokenTexture = null!, destroyedTexture = Texture(device, "t");
            Check.True(ErrorOf(device, () => brokenTexture = Texture(device, "t", 0)) is not null, "There is no such texture.");
            destroyedTexture.Destroy();
            foreach ((string? problem, GpuTexture destination) in new (string?, GpuTexture)[]
            {
                (null, texture),
                ("The texture \"t\" is invalid. It is to be the destination.", brokenTexture),
                ("The texture \"t\" belongs to another device. It is to be the destination.", Texture(other, "t")),
                ("The texture \"t\" was destroyed.", destroyedTexture),
                ("The destination needs the usage CopyDst, and the texture \"t\" has CopySrc.", device.CreateTexture(TextureTests.Describe(usage: GpuTextureUsage.CopySrc))),
            })
            {
                Check.Equal(
                    problem is null ? null : $"The data could not be written into the texture \"t\". {problem}",
                    ErrorOf(device, () => device.Queue.WriteTexture(new(destination), new byte[4], default, new(1))),
                    "What the device says of a texel");
            }

            Check.Throws<ArgumentNullException>(() => device.Queue.WriteTexture(default, new byte[4], default, new(1)), "No texture");
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    private static void WritesAreGathered()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            backend.Dumps = [];
            GpuBuffer first = Buffer(device, "first"), second = Buffer(device, "second");
            GpuBuffer filled = Buffer(device, "filled", usage: GpuBufferUsage.Vertex, isMapped: true);
            GpuTexture picture = Texture(device, "picture", 4, 4);
            int asked = backend.Asked.Count;
            for (int round = 0; round < 2; round++)
            {
                // Where there is nothing to write, there is nothing to do.
                device.Queue.WriteBuffer(second, 16, []);
                device.Queue.WriteTexture(new(picture), [], default, new(0, 0, 0));
                device.Queue.WriteTexture(new(picture), new byte[64], new(0, 16, 4), new(0, 4));
                device.Queue.WriteTexture(new(picture), new byte[64], new(0, 16, 4), new(4, 0));
                device.Queue.WriteTexture(new(picture), new byte[64], new(4, 16, 4), new(4, 4, 0));
                Check.Equal((asked, 0ul), (backend.Asked.Count, CountSubmissions(backend, device.Queue.SubmitUploads)), "What the backend was asked for by now, and submissions");

                device.Queue.WriteBuffer(first, 0, new byte[8]);
                device.Queue.WriteBuffer(second, 4, new byte[4]);
                device.Queue.WriteTexture(new(picture), new byte[64], new(0, 16, 4), new(4, 4));
                device.Queue.WriteBuffer(first, 8, new byte[4]);

                // The first contents of a buffer go the same way.
                filled.GetMappedRange(0, 4);
                filled.GetMappedRange(8, 8);
                filled.Unmap();
                Check.Equal((ulong)round, backend.Submitted, "Submissions before the application makes one");
                device.Queue.Submit(Record(device, "c", static encoder => encoder.InsertDebugMarker("commands")));
                Check.Equal(
                    """
                    CopyBufferToBuffer("first", 0, "first" #1, 0, 8)
                    CopyBufferToBuffer("first", 8, "second", 4, 4)
                    CopyBufferToTexture("first", at 512, 256 a row, 4 rows an image, "picture", level 0, layer 0, (0, 0, 0), 4 x 4 x 1)
                    CopyBufferToBuffer("first", 1536, "first" #1, 8, 4)
                    CopyBufferToBuffer("first", 1540, "filled", 0, 4)
                    CopyBufferToBuffer("first", 1544, "filled", 8, 8)
                    InsertDebugMarker("commands")
                    """.ReplaceLineEndings("\n"),
                    LastCommands(backend),
                    "What the submission does");
                Check.Equal(((object)new BufferPlan(65536, GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc), "first"), backend.Asked[^1], "What the backend was asked for");
                Check.Equal(asked + 1, backend.Asked.Count, "How often it was asked for anything");
                asked += 2;
                filled = Buffer(device, "filled", usage: GpuBufferUsage.Vertex, isMapped: true);
            }

            // The memory goes back as soon as the GPU has made the copies.
            Check.Equal(6 + 2, backend.Alive, "Six things, and the memory for two submissions");
            backend.Finish(1);
            instance.Sweep();
            Check.Equal(6 + 1, backend.Alive, "What is left when the first submission has finished");
            backend.Finish(2);
            instance.Sweep();
            Check.Equal(6, backend.Alive, "What is left when the second one has finished");
        }

        AssertClean(backend);
    }

    private static void MemoryGrows()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer buffer = Buffer(device, "b", 32 << 20);
            Check.Equal("64", Write(32, 32), "Memory for 64 KiB");
            Check.Equal("64 64", Write(32, 32, 4), "Memory for a little more than that");
            Check.Equal("64 64 128 256 512", Write([.. Enumerable.Repeat(16, 40)]), "Memory for 40 times 16 KiB");
            Check.Equal("64 100", Write(4, 100, 4, 56), "Memory for a large thing among small ones, which still have room in theirs");
            Check.Equal("64 33 100 197", Write(4, 60, 33, 100, 16, 48, 40), "Memory for large things among small ones");
            Check.Equal("20480 2049 4096 4096", Write(20480, 2049, 2048, 2048, 100), "Memory for a very large one, and for others after that");

            string Write(params int[] sizes)
            {
                int before = backend.Asked.Count;
                foreach (int size in sizes)
                    device.Queue.WriteBuffer(buffer, 0, new byte[size << 10]);
                Check.True(backend.Asked.Skip(before).All(static asked => asked is (BufferPlan { Usage: GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc }, "b")), "All of it is for the CPU to write and the GPU to copy.");
                device.Queue.Submit();
                backend.Finish(backend.Submitted);
                return string.Join(' ', backend.Asked.Skip(before).Select(static asked => ((BufferPlan)asked.Plan).Size >> 10));
            }
        }

        AssertClean(backend);
    }

    private static void LargeWritesAreCut()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureCompressionBc);
        using (instance)
        {
            // In 4096 bytes there is room for 16 rows, however short they are.
            AssertCopies(["layer 0, (0, 0, 0), 16 x 16 x 1"], Texture(device, "t"), new(16, 16), "What just fits");
            AssertCopies(["layer 0, (0, 0, 0), 16 x 8 x 1", "layer 0, (0, 8, 0), 16 x 9 x 1"], Texture(device, "t", 16, 17), new(16, 17), "One row more");
            AssertCopies(["layers 0 to 1, (0, 0, 0), 1 x 8 x 1"], Texture(device, "t", 1, 8, 2), new(1, 8, 2), "Two layers that just fit");
            AssertCopies(["layer 0, (0, 0, 0), 1 x 8 x 1", "layers 1 to 2, (0, 0, 0), 1 x 8 x 1"], Texture(device, "t", 1, 8, 3), new(1, 8, 3), "One layer more");
            AssertCopies(
                ["layer 1, (2, 3, 0), 1 x 8 x 1", "layer 1, (2, 11, 0), 1 x 9 x 1", "layer 2, (2, 3, 0), 1 x 8 x 1", "layer 2, (2, 11, 0), 1 x 9 x 1"],
                Texture(device, "t", 16, 24, 4), new(1, 17, 2), "Layers that are too large by themselves", new(2, 3, 1));
            AssertCopies(["layer 0, (0, 0, 0), 1 x 9 x 1", "layer 0, (0, 0, 1), 1 x 9 x 1"], Texture(device, "t", 1, 9, 2, Dimension.D3), new(1, 9, 2), "Slices of a 3D texture");

            // Rows are rows of blocks, and depth and stencil are only cut between layers, because a layer of them has to be copied as a whole.
            AssertCopies(["layer 0, (0, 0, 0), 4 x 32 x 1", "layer 0, (0, 32, 0), 4 x 36 x 1"], Texture(device, "t", 4, 68, format: Bc1RgbaUnorm), new(4, 68), "A compressed texture");
            AssertCopies(["layer 0, (0, 0, 0), 4 x 16 x 1", "layer 1, (0, 0, 0), 4 x 16 x 1", "layer 2, (0, 0, 0), 4 x 16 x 1"], Texture(device, "t", 4, 16, 3, format: Stencil8), new(4, 16, 3), "Three layers of stencil");
        }

        AssertClean(backend);

        void AssertCopies(string[] expected, GpuTexture texture, GpuExtent3D size, string what, GpuOrigin3D origin = default)
        {
            TexelBlock block = TexelBlock.Of(texture.Format, All);
            (uint rowBytes, uint rows) = (size.Width / block.Width * block.Bytes, size.Height / block.Height);
            backend.Dumps = [];
            device.Queue.MostMemory = 4096;
            Check.Equal(null, ErrorOf(device, () => device.Queue.WriteTexture(new(texture, 0, origin), new byte[rowBytes * rows * size.DepthOrArrayLayers], new(0, rowBytes, rows), size)), $"What is wrong with this: {what}");
            device.Queue.Submit();

            // Only where the texels go.
            const string Level = "level 0, ";
            Check.Equal(
                string.Join('\n', expected),
                string.Join('\n', string.Concat(backend.Dumps).Split('\n').Where(static line => line.StartsWith("Copy", StringComparison.Ordinal)).Select(static line => line[(line.IndexOf(Level, StringComparison.Ordinal) + Level.Length)..^1])),
                what);
        }
    }

    private static void ManyWritesDoNotWait()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer small = Buffer(device, "small", 4), large = Buffer(device, "large", 64 << 20);
            GpuTexture picture = Texture(device, "picture", 4096, 4096);
            for (int i = 1; i < 10_000; i++)
            {
                if (i % 2 == 0)
                    device.Queue.WriteBuffer(small, 0, new byte[4]);
                else
                    device.Queue.WriteTexture(new(picture), new byte[4], default, new(1));
            }

            Check.Equal(0ul, backend.Submitted, "Submissions after 9,999 writes");
            device.Queue.WriteBuffer(small, 0, new byte[4]);
            Check.Equal(1ul, backend.Submitted, "Submissions after one more");

            byte[] much = GC.AllocateUninitializedArray<byte>(64 << 20);
            device.Queue.WriteBuffer(large, 0, much.AsSpan(4));
            Check.Equal(1ul, backend.Submitted, "Submissions after almost 64 MiB");
            device.Queue.WriteBuffer(large, 0, new byte[4]);
            Check.Equal(2ul, backend.Submitted, "Submissions after all of that");
            device.Queue.WriteBuffer(small, 0, new byte[4]);
            Check.Equal(2ul, backend.Submitted, "Submissions after a small one, because it all begins again");
            device.Queue.WriteTexture(new(picture), much, new(0, 4096 * 4), new(4096, 4096));
            Check.Equal(3ul, backend.Submitted, "Submissions after a large picture");
        }

        AssertClean(backend);
    }

    private static void WritesAreSubmittedInTime()
    {
        var host = new ManualHost();
        var clock = new ManualClock();
        var fake = new FakeBackend();
        using (GpuInstance instance = Open(host, clock, fake))
        {
            GpuDevice device = RunDevice(host, instance);
            FakeDevice backend = fake.Devices[0];
            GpuBuffer result = Buffer(device, "result", 8, GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst), idle = Buffer(device, "idle", 8, GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst);
            GpuBuffer doomed = Buffer(device, "doomed"), other = Buffer(device, "other");
            GpuTexture texture = Texture(device, "texture");
            Task idleMap = null!, map = null!, wait = null!;
            Task<GpuError?> refusal = null!;

            // Each of these either has the writes submitted or not. A map only has to do with its own buffer.
            AssertSubmits(0, () => idleMap = idle.MapAsync(GpuMapMode.Read), "A map of another buffer");
            AssertSubmits(1, () => map = result.MapAsync(GpuMapMode.Read), "A map of the buffer");
            AssertSubmits(0, other.Destroy, "The end of another buffer");
            AssertSubmits(0, () => device.Queue.OnSubmittedWorkDoneAsync(), "A wait for the queue without anything written", hasWrites: false);
            AssertSubmits(1, () => wait = device.Queue.OnSubmittedWorkDoneAsync(), "A wait for the queue");
            AssertSubmits(1, doomed.Destroy, "The end of the buffer");
            AssertSubmits(1, texture.Destroy, "The end of the texture");
            AssertSubmits(0, () =>
            {
                device.PushErrorScope(GpuErrorFilter.Validation);
                device.Queue.Submit(new GpuCommandBuffer(device, "", null));
                refusal = device.PopErrorScopeAsync();
            }, "A submission that is refused");
            AssertSubmits(1, host.Run, "A call of the host");
            Check.True(refusal.Result is not null, "The submission was refused.");
            Check.True(idleMap.IsCompletedSuccessfully && !map.IsCompleted && !wait.IsCompleted, "Only the idle buffer is mapped by now.");

            // What was destroyed stays until the GPU has finished with it, and then it goes back.
            Check.Equal("other", string.Join(' ', backend.Returned.Where(static name => name is "other" or "doomed" or "texture").Distinct()), "What has gone back while the GPU works");
            backend.Finish(2);
            host.RunNext();
            Check.Equal("0102030400000000", Convert.ToHexString(result.GetMappedRange().Span), "What was written into the buffer that is mapped");
            result.Unmap();
            backend.Finish(backend.Submitted);
            while (!wait.IsCompleted)
                host.RunNext();
            instance.Sweep();
            Check.True(backend.Returned.Contains("doomed") && backend.Returned.Contains("texture"), "They have gone back.");

            // A page may write something, and then do nothing any more. After a while the clock sees to it.
            host.Run();
            clock.Advance(TimeSpan.FromSeconds(2));
            host.Run();
            int calls = host.Calls;
            ulong submitted = backend.Submitted;
            device.Queue.WriteBuffer(result, 0, [1, 2, 3, 4]);
            clock.Advance(TimeSpan.FromSeconds(1.9));
            Check.Equal((calls, submitted), (host.Calls, backend.Submitted), "Calls of the host and submissions after almost two seconds");
            clock.Advance(TimeSpan.FromSeconds(0.1));
            host.Run();
            Check.Equal((calls + 1, submitted + 1), (host.Calls, backend.Submitted), "These after two seconds");
            backend.Finish(backend.Submitted);
            int alive = backend.Alive;
            clock.Advance(TimeSpan.FromSeconds(2));
            host.Run();
            Check.Equal(alive - 1, backend.Alive, "Things that are left two seconds later, when the memory for that has gone back");

            void AssertSubmits(ulong submissions, Action action, string what, bool hasWrites = true)
            {
                if (hasWrites)
                {
                    foreach (GpuBuffer buffer in (GpuBuffer[])[result, doomed])
                    {
                        if (IsAvailable(buffer))
                            device.Queue.WriteBuffer(buffer, 0, [1, 2, 3, 4]);
                    }

                    if (!texture.IsDestroyed)
                        device.Queue.WriteTexture(new(texture), new byte[4], default, new(1));
                    if (!IsAvailable(doomed) && texture.IsDestroyed)
                        device.Queue.WriteBuffer(Buffer(device, "one more"), 0, new byte[4]);
                }

                ulong before = backend.Submitted;
                action();
                Check.Equal(submissions, backend.Submitted - before, $"Submissions that this brings: {what}");
                device.Queue.SubmitUploads();
            }
        }

        AssertClean(fake.Devices[0]);
    }

    private static void WritesMakeRoom()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // The memory that was written is all that can go back.
            GpuBuffer buffer = Buffer(device, "b", 1 << 20);
            device.Queue.WriteBuffer(buffer, 0, [1, 2, 3, 4]);
            backend.Room = 2;
            GpuBuffer second = null!;
            Check.Equal(null, ErrorOf(device, () => second = Buffer(device, "second"), GpuErrorFilter.OutOfMemory), "What is wrong with another buffer");
            Check.Equal((1ul, 1ul, 2), (backend.Submitted, backend.Finished, backend.Alive), "Submissions, how many of them have finished, and what there is");

            // The same if it is needed for writing.
            backend.Room = 3;
            device.Queue.WriteBuffer(buffer, 4, [5, 6, 7, 8]);
            ulong submissions = 0;
            Check.Equal(null, ErrorOf(device, () => submissions = CountSubmissions(backend, () => device.Queue.WriteBuffer(buffer, 8, new byte[1 << 17])), GpuErrorFilter.OutOfMemory), "What is wrong with writing more");
            Check.Equal((1ul, 2ul), (submissions, backend.Finished), "Submissions that this brings, and how many have finished by now");
            device.Queue.Submit();
            backend.Finish(backend.Submitted);
            Check.Equal("0102030405060708000000000000", Convert.ToHexString(((FakeDevice.Buffer)buffer.Backend).Bytes.AsSpan(0, 14)), "What was written");

            // If that does not help, only the last one is lost.
            backend.Room = 2;
            instance.Sweep();
            Check.Equal("The copy of the data for the buffer \"b\" could not be created. There is not enough memory.",
                ErrorOf(device, () => device.Queue.WriteBuffer(buffer, 0, new byte[4]), GpuErrorFilter.OutOfMemory), "What is wrong with writing into a buffer");
            Check.Equal("The copy of the data for the texture \"t\" could not be created. There is not enough memory.",
                ErrorOf(device, () =>
                {
                    backend.Room = 3;
                    GpuTexture texture = Texture(device, "t");
                    device.Queue.WriteTexture(new(texture), new byte[4], default, new(1));
                }, GpuErrorFilter.OutOfMemory), "What is wrong with writing into a texture");
            backend.Room = 4;
            device.Queue.WriteBuffer(buffer, 0, [9, 9, 9, 9]);
            device.Queue.Submit();
            backend.Finish(backend.Submitted);
            Check.Equal("0909090905060708", Convert.ToHexString(((FakeDevice.Buffer)buffer.Backend).Bytes.AsSpan(0, 8)), "What was written then");
            GC.KeepAlive(second);
        }

        AssertClean(backend);

        // If a copy goes in pieces, and there is no memory for one of them, there is no use in trying the others.
        (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuTexture texture = Texture(device, "t", 64, 64, 4);
            GpuBuffer buffer = Buffer(device, "b", usage: GpuBufferUsage.Vertex, isMapped: true);
            device.Queue.MostMemory = 4096;
            backend.Room = 2;
            foreach (Action write in (Action[])
            [
                () => device.Queue.WriteTexture(new(texture), new byte[65536], new(0, 256, 64), new(64, 64, 4)),
                () => device.Queue.WriteTexture(new(texture), new byte[16384], new(0, 256), new(64, 64)),
                () =>
                {
                    buffer.GetMappedRange(0, 4);
                    buffer.GetMappedRange(8, 4);
                    buffer.Unmap();
                },
            ])
            {
                int asked = backend.Asked.Count;
                Check.True(ErrorOf(device, write, GpuErrorFilter.OutOfMemory) is not null, "There is not enough memory.");
                Check.Equal(asked + 2, backend.Asked.Count, "What the backend was asked for: one piece, twice");
            }
        }

        AssertClean(backend);

        // Texels of one image can take more memory than any buffer may have. Color goes in pieces, but depth and stencil cannot.
        var limits = new GpuSupportedLimits { MaxTextureDimension2D = 65536 };
        (instance, device, backend) = OpenDevice(limits: limits);
        using (instance)
        {
            GpuTexture stencil = Texture(device, "s", 65536, 4097, format: Stencil8);
            Check.Equal("The copy of the data for the texture \"s\" could not be created. There is not enough memory.",
                ErrorOf(device, () => device.Queue.WriteTexture(new(stencil), GC.AllocateUninitializedArray<byte>(65536 * 4097), new(0, 65536), new(65536, 4097)), GpuErrorFilter.OutOfMemory), "What is wrong with so much stencil");
            Check.Equal(1, backend.Asked.Count, "What the backend was asked for: only the texture");
        }

        AssertClean(backend);
    }

    private static void WaitsFinishInOrder()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using (GpuInstance instance = Open(host, null, fake))
        {
            GpuDevice device = RunDevice(host, instance);
            FakeDevice backend = fake.Devices[0];
            GpuBuffer buffer = Buffer(device, "b");
            string order = "";

            // Each capital letter is a submission, and each small one a wait.
            Wait('a');
            Wait('b');
            Submit();
            Wait('c');
            Wait('d');
            Submit();
            Submit();
            Wait('e');
            Submit();
            Wait('f');
            Wait('g');
            Submit();
            Check.Equal("", order, "What has come before the host is called");
            host.Run();
            Check.Equal("ab", order, "What has come before the GPU has finished anything");
            foreach ((ulong finished, string expected) in ((ulong, string)[])[(1, "abcd"), (3, "abcde"), (5, "abcdefg")])
            {
                backend.Finish(finished);
                while (order.Length < expected.Length)
                    host.RunNext();
                Check.Equal(expected, order, $"What has come when the GPU has finished {finished} submissions");
            }

            // If all of them are ready at the same time, it is the same.
            order = "";
            for (char name = 'a'; name < 'k'; name++)
            {
                if (name % 3 != 0)
                    Submit();
                Wait(name);
            }

            backend.Finish(backend.Submitted);
            while (order.Length < 10)
                host.RunNext();
            Check.Equal("abcdefghij", order, "The order of those that are ready together");

            // Now the GPU has nothing left to do.
            Task last = device.Queue.OnSubmittedWorkDoneAsync();
            host.Run();
            Check.True(last.IsCompletedSuccessfully, "The wait is over with the next call of the host.");
            Check.Equal(0, host.Expected[^1], "Results that the host waits for");

            async void Wait(char name)
            {
                await device.Queue.OnSubmittedWorkDoneAsync();
                order += name;
            }

            void Submit() => device.Queue.Submit(Record(device, "c", encoder => encoder.ClearBuffer(buffer)));
        }

        AssertClean(fake.Devices[0]);
    }

    private static void MapsComeBeforeLaterWaits()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        using (GpuInstance instance = Open(host, null, fake))
        {
            GpuDevice device = RunDevice(host, instance);
            FakeDevice backend = fake.Devices[0];
            GpuBuffer[] buffers = [.. Enumerable.Range(0, 4).Select(i => Buffer(device, $"{i}", usage: GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst))];
            var order = new List<string>();

            // Before the first submission, everything is ready at once. The order is the same.
            Note(buffers[0].MapAsync(GpuMapMode.Read), "map");
            Note(device.Queue.OnSubmittedWorkDoneAsync(), "wait");
            Note(buffers[1].MapAsync(GpuMapMode.Write), "refused map");
            Note(device.Queue.OnSubmittedWorkDoneAsync(), "second wait");
            host.Run();
            Check.Equal("map, wait, second wait", string.Join(", ", order.Where(static name => name != "refused map")), "What has come without any submission");
            Check.True(order.IndexOf("refused map") < order.IndexOf("second wait"), "A map that is refused comes before a later wait as well.");
            buffers[0].Unmap();
            order.Clear();

            // Submission 1 uses the first two buffers, and submission 2 the second one. The third is only written to, and the last one idle.
            device.Queue.Submit(Record(device, "c", encoder =>
            {
                encoder.ClearBuffer(buffers[0]);
                encoder.ClearBuffer(buffers[1]);
            }));
            device.Queue.Submit(Record(device, "c", encoder => encoder.ClearBuffer(buffers[1])));
            Note(buffers[1].MapAsync(GpuMapMode.Read), "map 1");
            Note(device.Queue.OnSubmittedWorkDoneAsync(), "wait after 1");
            Note(buffers[0].MapAsync(GpuMapMode.Read), "map 0");
            device.Queue.WriteBuffer(buffers[2], 0, new byte[4]);
            Note(buffers[2].MapAsync(GpuMapMode.Read), "map 2");
            Note(device.Queue.OnSubmittedWorkDoneAsync(), "wait after 2");
            Note(buffers[3].MapAsync(GpuMapMode.Read), "map 3");
            Note(buffers[3].MapAsync(GpuMapMode.Read), "refused");
            Check.Equal(3ul, backend.Submitted, "Submissions");

            // A map waits for no more than its buffer. So it may come before a wait that was asked for earlier, but never after a later one.
            host.Run();
            AssertOrder("refused, map 3", "before the GPU has finished anything");
            backend.Finish(1);
            host.RunNext();
            AssertOrder("refused, map 3, map 0", "after the first submission");
            backend.Finish(2);
            host.RunNext();
            AssertOrder("refused, map 3, map 0, map 1, wait after 1", "after the second one");
            backend.Finish(3);
            host.RunNext();
            AssertOrder("refused, map 3, map 0, map 1, wait after 1, map 2, wait after 2", "after the third one");

            // The same if everything is ready at once, and if a map is refused later.
            order.Clear();
            Array.ForEach(buffers, static buffer => buffer.Unmap());
            for (int i = 0; i < 4; i++)
            {
                device.Queue.WriteBuffer(buffers[i], 0, new byte[4]);
                Note(buffers[i].MapAsync(i == 2 ? GpuMapMode.Write : GpuMapMode.Read), $"map {i}");
                Note(device.Queue.OnSubmittedWorkDoneAsync(), $"wait {i}");
            }

            backend.Finish(backend.Submitted);
            while (order.Count < 8)
                host.RunNext();
            Check.Equal("0 1 2 3", string.Join(' ', order.Where(static name => name.StartsWith("wait", StringComparison.Ordinal)).Select(static name => name[5..])), "The order of the waits");
            for (int i = 0; i < 4; i++)
                Check.True(order.IndexOf($"map {i}") < order.IndexOf($"wait {i}"), $"Map {i} comes before the wait after it. The order is {string.Join(", ", order)}.");

            async void Note(Task task, string name)
            {
                try
                {
                    await task;
                }
                catch (InvalidOperationException)
                {
                    // It was refused. That is an answer too.
                }

                order.Add(name);
            }

            void AssertOrder(string expected, string when) => Check.Equal(expected, string.Join(", ", order), $"What has come {when}");
        }

        AssertClean(fake.Devices[0]);
    }

    private static void LostDeviceDoesNothing()
    {
        var host = new ManualHost();
        var fake = new FakeBackend();
        GpuInstance instance = Open(host, null, fake);
        GpuDevice device = RunDevice(host, instance);
        FakeDevice backend = fake.Devices[0];
        GpuBuffer buffer = Buffer(device, "b");
        GpuTexture texture = Texture(device, "t");
        GpuCommandBuffer Commands() => Record(device, "c", encoder => encoder.ClearBuffer(buffer));

        // What is on its way when the device ends comes to an end with it, in the same order.
        GpuCommandBuffer first = Commands(), second = Commands();
        device.Queue.Submit(first);
        string order = "";
        Note(device.Queue.OnSubmittedWorkDoneAsync(), 'a');
        device.Queue.WriteBuffer(buffer, 0, new byte[4]);
        Note(device.Queue.OnSubmittedWorkDoneAsync(), 'b');
        device.Queue.WriteBuffer(buffer, 0, new byte[4]);
        device.Destroy();
        int asked = backend.Asked.Count;
        Task<GpuError?> error = null!;
        device.PushErrorScope(GpuErrorFilter.Validation);
        device.Queue.Submit(second);
        device.Queue.Submit(second, first);
        device.Queue.WriteBuffer(buffer, 0, new byte[4]);
        device.Queue.WriteBuffer(buffer, 1, new byte[400]);
        device.Queue.WriteTexture(new(texture), new byte[4], default, new(1));
        Note(device.Queue.OnSubmittedWorkDoneAsync(), 'c');
        Note(device.Queue.OnSubmittedWorkDoneAsync(), 'd');
        error = device.PopErrorScopeAsync();
        host.Run();
        host.Run();
        Check.Equal(("abcd", true), (order, error is { IsCompletedSuccessfully: true, Result: null }), "The waits that have come, and whether there is no error");
        Check.Equal((2ul, asked, false), (backend.Submitted, backend.Asked.Count, second.IsValid), "Submissions, what the backend was asked for, and whether a command buffer is still of use");
        instance.Dispose();
        AssertClean(backend);

        // Nobody waits for an instance that has ended either.
        Check.True(device.Queue.OnSubmittedWorkDoneAsync().IsCanceled, "The wait is cancelled.");

        // The backend may be the first to know of a loss.
        fake = new FakeBackend();
        instance = Open(host, null, fake);
        device = RunDevice(host, instance);
        backend = fake.Devices[0];
        buffer = Buffer(device, "b");
        device.Queue.WriteBuffer(buffer, 0, new byte[4]);
        backend.Lose("The GPU was reset.");
        Task wait = device.Queue.OnSubmittedWorkDoneAsync();
        Check.True(!device.IsValid, "The submission shows that the device is lost.");
        host.Run();
        host.Run();
        Check.True(wait.IsCompletedSuccessfully && device.Lost.IsCompletedSuccessfully, "Nobody waits any longer.");
        instance.Dispose();
        AssertClean(backend);

        // One that never worked has no books at all.
        fake = new FakeBackend();
        instance = Open(host, null, fake);
        Task<GpuAdapter?> adapter = instance.RequestAdapterAsync();
        host.Run();
        fake.IsUnplugged = true;
        device = RunDevice(host, adapter.Result!);
        buffer = Buffer(device, "b");
        device.Queue.WriteBuffer(buffer, 0, new byte[4]);
        device.Queue.WriteTexture(new(Texture(device, "t")), new byte[4], default, new(1));
        device.Queue.Submit(Commands());
        device.Queue.Submit();
        wait = device.Queue.OnSubmittedWorkDoneAsync();
        host.Run();
        Check.True(wait.IsCompletedSuccessfully, "It has nothing to do, and that is done.");
        instance.Dispose();

        async void Note(Task task, char name)
        {
            await task;
            order += name;
        }
    }

    private static void UnwrittenBuffersAreCleared()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            backend.Dumps = [];
            GpuBuffer from = Buffer(device, "from", 32), to = Buffer(device, "to", 4096), texels = Buffer(device, "texels", 1027, AnyCopy);
            GpuTexture picture = Texture(device, "picture", 3, 2, format: R8Unorm), wide = Texture(device, "wide", 256, 2, format: R8Unorm);
            AssertCommands("""
                ClearBuffer("from", 8, 12)
                CopyBufferToBuffer("from", 8, "to", 0, 12)
                """, encoder => encoder.CopyBufferToBuffer(from, 8, to, 0, 12), "The first copy from a buffer");
            AssertCommands("""
                CopyBufferToBuffer("from", 8, "to", 16, 12)
                """, encoder => encoder.CopyBufferToBuffer(from, 8, to, 16, 12), "The same copy once more");
            AssertCommands("""
                ClearBuffer("from", 0, 8)
                ClearBuffer("from", 20, 12)
                CopyBufferToBuffer("from", 0, "to", 0, 32)
                CopyBufferToBuffer("from", 0, "to", 64, 32)
                """, encoder =>
            {
                encoder.CopyBufferToBuffer(from, to);
                encoder.CopyBufferToBuffer(from, 0, to, 64);
            }, "Two copies of all of it");

            // What was written needs no clear, whoever has written it.
            AssertCommands("""
                CopyBufferToBuffer("to", 64, "from", 0, 32)
                ClearBuffer("to", 512, 4)
                CopyBufferToBuffer("to", 512, "from", 0, 4)
                """, encoder =>
            {
                encoder.CopyBufferToBuffer(to, 64, from, 0, 32);
                encoder.ClearBuffer(to, 512, 4);
                encoder.CopyBufferToBuffer(to, 512, from, 0, 4);
            }, "Copies from what was written");
            device.Queue.WriteBuffer(to, 1024, new byte[8]);
            AssertCommands("""
                CopyBufferToBuffer("to", 0, "to" #1, 1024, 8)
                ClearBuffer("to", 1020, 4)
                ClearBuffer("to", 1032, 4)
                CopyBufferToBuffer("to", 1020, "from", 0, 16)
                """, encoder => encoder.CopyBufferToBuffer(to, 1020, from, 0, 16), "A copy of what was written and what is around it");
            GpuQuerySet queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Label = "queries", Type = GpuQueryType.Occlusion, Count = 4 });
            GpuBuffer answers = Buffer(device, "answers", 1024, AnyCopy | GpuBufferUsage.QueryResolve);
            AssertCommands("""
                ResolveQuerySet("queries", 0, 3, "answers", 256)
                CopyBufferToBuffer("answers", 256, "from", 0, 24)
                ClearBuffer("answers", 280, 8)
                CopyBufferToBuffer("answers", 272, "from", 0, 16)
                """, encoder =>
            {
                encoder.ResolveQuerySet(queries, 0, 3, answers, 256);
                encoder.CopyBufferToBuffer(answers, 256, from, 0, 24);
                encoder.CopyBufferToBuffer(answers, 272, from, 0, 16);
            }, "Copies of the answers to queries");

            // A copy of texels reads from the first one to the last one. Only multiples of 4 can be cleared.
            AssertCommands("""
                ClearBuffer("texels", 4, 264)
                CopyBufferToTexture("texels", at 7, 256 a row, 2 rows an image, "picture", level 0, layer 0, (0, 0, 0), 3 x 2 x 1)
                """, encoder => encoder.CopyBufferToTexture(new(texels, 7, 256), new(picture), new(3, 2)), "A copy from a buffer into a texture");

            // On the way back, it leaves out what is between the rows. That has to be zero, and then all of it is written.
            AssertCommands("""
                ClearBuffer("texels", 768, 260)
                CopyTextureToBuffer("picture", level 0, layer 0, (0, 0, 0), 3 x 2 x 1, "texels", at 768, 256 a row, 2 rows an image)
                CopyBufferToBuffer("texels", 768, "to", 0, 256)
                """, encoder =>
            {
                encoder.CopyTextureToBuffer(new(picture), new(texels, 768, 256), new(3, 2));
                encoder.CopyBufferToBuffer(texels, 768, to, 0, 256);
            }, "A copy from a texture into a buffer, with gaps");
            device.Queue.WriteTexture(new(wide), new byte[512], new(0, 256), new(256, 2));
            device.Queue.Submit();
            AssertCommands("""
                CopyTextureToBuffer("wide", level 0, layer 0, (0, 0, 0), 256 x 2 x 1, "texels", at 256, 256 a row, 2 rows an image)
                CopyBufferToBuffer("texels", 256, "to", 0, 512)
                """, encoder =>
            {
                encoder.CopyTextureToBuffer(new(wide), new(texels, 256, 256), new(256, 2));
                encoder.CopyBufferToBuffer(texels, 256, to, 0, 512);
            }, "One without gaps");

            // One that the page only reads is cleared by nobody, because the core knows what to show.
            GpuBuffer result = Buffer(device, "result", 16, GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst);
            AssertCommands("""
                CopyBufferToBuffer("from", 0, "result", 4, 4)
                """, encoder => encoder.CopyBufferToBuffer(from, 0, result, 4, 4), "A copy into a part of a buffer that can be mapped");

            // If one of two command buffers is written by the other one, or the submission is refused, that counts as well.
            GpuBuffer late = Buffer(device, "late");
            Check.True(ErrorOf(device, () => device.Queue.Submit(Record(device, "c", encoder => encoder.ClearBuffer(late)), new GpuCommandBuffer(device, "", null))) is not null, "That is refused.");
            GpuCommandBuffer first = Record(device, "c", encoder => encoder.ClearBuffer(late, 0, 8)), second = Record(device, "c", encoder => encoder.CopyBufferToBuffer(late, to));
            device.Queue.Submit(first, second);
            Check.Equal("""
                ClearBuffer("late", 0, 8)
                ClearBuffer("late", 8, 8)
                CopyBufferToBuffer("late", 0, "to", 0, 16)
                """.ReplaceLineEndings("\n"), LastCommands(backend), "What the GPU does with both");
        }

        AssertClean(backend);

        void AssertCommands(string expected, Action<GpuCommandEncoder> record, string what)
        {
            device.Queue.Submit(Record(device, "c", record));
            Check.Equal(expected.ReplaceLineEndings("\n"), LastCommands(backend), what);
        }
    }

    private static void UnwrittenTexturesAreCleared()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureCompressionBc);
        backend.BeStrict();
        using (instance)
        {
            backend.Dumps = [];
            GpuBuffer buffer = Buffer(device, "b", 1 << 20);
            device.Queue.WriteBuffer(buffer, 0, new byte[1 << 20]);
            device.Queue.Submit();
            GpuTexture layers = Texture(device, "layers", depth: 6, levels: 3), other = Texture(device, "other", depth: 6, levels: 3);
            AssertCommands("""
                ClearTexture("layers", level 1, layers 2 to 4)
                CopyTextureToBuffer("layers", level 1, layers 2 to 4, (4, 4, 0), 1 x 1 x 1, "b", at 0, 256 a row, 1 rows an image)
                CopyTextureToBuffer("layers", level 1, layers 2 to 4, (0, 0, 0), 1 x 1 x 1, "b", at 0, 256 a row, 1 rows an image)
                """, encoder =>
            {
                encoder.CopyTextureToBuffer(new(layers, 1, new(4, 4, 2)), new(buffer, 0, 256, 1), new(1, 1, 3));
                encoder.CopyTextureToBuffer(new(layers, 1, new(0, 0, 2)), new(buffer, 0, 256, 1), new(1, 1, 3));
            }, "Two copies of a few texels");
            AssertCommands("""
                ClearTexture("layers", level 1, layers 0 to 1)
                ClearTexture("layers", level 1, layer 5)
                CopyTextureToTexture("layers", level 1, layers 0 to 5, (0, 0, 0), 8 x 8 x 1, "other", level 1, layers 0 to 5, (0, 0, 0), 8 x 8 x 1)
                """, encoder => encoder.CopyTextureToTexture(new(layers, 1), new(other, 1), new(8, 8, 6)), "A copy of all of the level");

            // What a copy fills needs no clear, and what it fills only in part does.
            AssertCommands("""
                CopyBufferToTexture("b", at 0, 256 a row, 16 rows an image, "layers", level 0, layer 0, (0, 0, 0), 16 x 16 x 1)
                ClearTexture("layers", level 0, layer 1)
                CopyBufferToTexture("b", at 0, 256 a row, 16 rows an image, "layers", level 0, layer 1, (0, 0, 0), 15 x 16 x 1)
                CopyBufferToTexture("b", at 0, 256 a row, 1 rows an image, "layers", level 0, layer 1, (0, 0, 0), 16 x 1 x 1)
                ClearTexture("layers", level 0, layers 2 to 3)
                CopyBufferToTexture("b", at 0, 256 a row, 15 rows an image, "layers", level 0, layers 1 to 3, (0, 0, 0), 16 x 15 x 1)
                CopyTextureToTexture("layers", level 0, layers 0 to 1, (0, 0, 0), 16 x 16 x 1, "other", level 0, layers 0 to 1, (0, 0, 0), 16 x 16 x 1)
                ClearTexture("other", level 0, layer 5)
                CopyTextureToTexture("layers", level 0, layer 0, (0, 0, 0), 4 x 4 x 1, "other", level 0, layer 5, (4, 0, 0), 4 x 4 x 1)
                """, encoder =>
            {
                encoder.CopyBufferToTexture(new(buffer, 0, 256), new(layers), new(16, 16));
                encoder.CopyBufferToTexture(new(buffer, 0, 256), new(layers, 0, new(0, 0, 1)), new(15, 16));
                encoder.CopyBufferToTexture(new(buffer), new(layers, 0, new(0, 0, 1)), new(16));
                encoder.CopyBufferToTexture(new(buffer, 0, 256, 15), new(layers, 0, new(0, 0, 1)), new(16, 15, 3));
                encoder.CopyTextureToTexture(new(layers), new(other), new(16, 16, 2));
                encoder.CopyTextureToTexture(new(layers), new(other, 0, new(4, 0, 5)), new(4, 4));
            }, "Copies into all of a layer, and into parts");

            // The queue is no different when it writes something itself.
            GpuTexture written = Texture(device, "written", depth: 2);
            device.Queue.WriteTexture(new(written), new byte[1024], new(0, 64), new(16, 16));
            device.Queue.WriteTexture(new(written, 0, new(0, 0, 1)), new byte[4], default, new(1));
            device.Queue.WriteTexture(new(written, 0, new(0, 0, 1)), new byte[4], default, new(1));
            device.Queue.Submit();
            Check.Equal("""
                CopyBufferToTexture("written", at 0, 256 a row, 16 rows an image, "written" #1, level 0, layer 0, (0, 0, 0), 16 x 16 x 1)
                ClearTexture("written" #1, level 0, layer 1)
                CopyBufferToTexture("written", at 4096, 256 a row, 1 rows an image, "written" #1, level 0, layer 1, (0, 0, 0), 1 x 1 x 1)
                CopyBufferToTexture("written", at 4608, 256 a row, 1 rows an image, "written" #1, level 0, layer 1, (0, 0, 0), 1 x 1 x 1)
                """.ReplaceLineEndings("\n"), LastCommands(backend), "What it does when it writes texels");

            // A level of a 3D texture is one thing. So only a copy as deep as that fills it.
            GpuTexture deep = Texture(device, "deep", depth: 8, dimension: Dimension.D3, levels: 2);
            AssertCommands("""
                CopyBufferToTexture("b", at 0, 256 a row, 8 rows an image, "deep", level 1, layer 0, (0, 0, 0), 8 x 8 x 4)
                ClearTexture("deep", level 0, layer 0)
                CopyBufferToTexture("b", at 0, 256 a row, 16 rows an image, "deep", level 0, layer 0, (0, 0, 0), 16 x 16 x 7)
                """, encoder =>
            {
                encoder.CopyBufferToTexture(new(buffer, 0, 256, 8), new(deep, 1), new(8, 8, 4));
                encoder.CopyBufferToTexture(new(buffer, 0, 256, 16), new(deep), new(16, 16, 7));
            }, "Copies into a 3D texture");

            // Small levels of a compressed format have whole blocks as well.
            GpuTexture blocks = Texture(device, "blocks", format: Bc1RgbaUnorm, levels: 5);
            AssertCommands("""
                CopyBufferToTexture("b", at 0, 256 a row, 1 rows an image, "blocks", level 4, layer 0, (0, 0, 0), 4 x 4 x 1)
                """, encoder => encoder.CopyBufferToTexture(new(buffer), new(blocks, 4), new(4, 4)), "A copy into the last level of a compressed texture");

            // Depth and stencil are apart.
            GpuTexture both = Texture(device, "both", format: Depth24PlusStencil8), second = new PassThings(device).Texture("second", Depth24PlusStencil8);
            AssertCommands("""
                CopyBufferToTexture("b", at 0, 256 a row, 16 rows an image, "both", level 0, layer 0, StencilOnly, (0, 0, 0), 16 x 16 x 1)
                CopyTextureToBuffer("both", level 0, layer 0, StencilOnly, (0, 0, 0), 16 x 16 x 1, "b", at 0, 256 a row, 16 rows an image)
                ClearTexture("both", level 0, layer 0, DepthOnly)
                CopyTextureToTexture("both", level 0, layer 0, (0, 0, 0), 16 x 16 x 1, "second", level 0, layer 0, (0, 0, 0), 16 x 16 x 1)
                CopyTextureToTexture("second", level 0, layer 0, (0, 0, 0), 16 x 16 x 1, "both", level 0, layer 0, (0, 0, 0), 16 x 16 x 1)
                """, encoder =>
            {
                encoder.CopyBufferToTexture(new(buffer, 0, 256), new(both, Aspect: StencilOnly), new(16, 16));
                encoder.CopyTextureToBuffer(new(both, Aspect: StencilOnly), new(buffer, 0, 256), new(16, 16));
                encoder.CopyTextureToTexture(new(both), new(second), new(16, 16));
                encoder.CopyTextureToTexture(new(second), new(both), new(16, 16));
            }, "Copies of depth and stencil");

            // What a pass has discarded is as if nobody had ever written it.
            device.Queue.Submit(Record(device, "c", encoder => encoder.BeginRenderPass(new()
            {
                ColorAttachments = [],
                DepthStencilAttachment = new()
                {
                    View = second.CreateView(), DepthLoadOp = GpuLoadOp.Load, DepthStoreOp = GpuStoreOp.Discard, StencilLoadOp = GpuLoadOp.Load, StencilStoreOp = GpuStoreOp.Discard,
                },
            }).End()));
            AssertCommands("""
                ClearTexture("second", level 0, layer 0, DepthOnly)
                ClearTexture("second", level 0, layer 0, StencilOnly)
                CopyTextureToTexture("second", level 0, layer 0, (0, 0, 0), 16 x 16 x 1, "both", level 0, layer 0, (0, 0, 0), 16 x 16 x 1)
                """, encoder => encoder.CopyTextureToTexture(new(second), new(both), new(16, 16)), "A copy of what was discarded");
        }

        AssertClean(backend);

        void AssertCommands(string expected, Action<GpuCommandEncoder> record, string what)
        {
            device.Queue.Submit(Record(device, "c", record));
            Check.Equal(expected.ReplaceLineEndings("\n"), LastCommands(backend), what);
        }
    }

    private static void CpuClearsItsBuffers()
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            // This is so large that it cannot be cleared in one go, and its size is no multiple of 4.
            const int Size = 200_002;
            backend.Dumps = [];
            GpuBuffer buffer = Buffer(device, "b", Size, GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc), to = Buffer(device, "to");
            Loop.Run(() => buffer.MapAsync(GpuMapMode.Write, 100_000, 8));
            buffer.GetMappedRange(100_000, 8).Span.Fill(1);
            buffer.Unmap();
            byte[] memory = ((FakeDevice.Buffer)buffer.Backend).Bytes;
            Check.Equal((200_004, FakeDevice.Buffer.Junk), (memory.Length, memory[0]), "How many bytes the backend has, and the first of them");

            // It may be that the GPU only reads what was written. Later the CPU would have to wait for it, so everything is cleared now.
            device.Queue.Submit(Record(device, "c", encoder => encoder.CopyBufferToBuffer(buffer, 100_000, to, 0, 8)));
            Check.Equal("CopyBufferToBuffer(\"b\", 100000, \"to\", 0, 8)", LastCommands(backend), "What the GPU has to do");
            Check.True(memory.Index().All(static item => item.Item == (item.Index is >= 100_000 and < 100_008 ? 1 : 0)), "All that nobody has written is zero.");

            // The GPU still works with the first copy, and the CPU keeps away from the buffer.
            device.Queue.Submit(Record(device, "c", encoder => encoder.CopyBufferToBuffer(buffer, 4, to, 0, 8)));
            Check.Equal((2ul, 0ul, ""), (backend.Submitted, backend.Finished, string.Join(' ', backend.Complaints)), "Submissions, how many of them have finished, and complaints");
            Check.Equal("CopyBufferToBuffer(\"b\", 4, \"to\", 0, 8)", LastCommands(backend), "What the GPU has to do for the second one");

            // One that is written from the beginning to the end is left alone, and an empty one has nothing to clear.
            GpuBuffer full = Buffer(device, "full", 8, GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc, isMapped: true), empty = Buffer(device, "empty", 0, GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc);
            full.GetMappedRange().Span.Fill(7);
            full.Unmap();
            device.Queue.Submit(Record(device, "c", encoder =>
            {
                encoder.CopyBufferToBuffer(full, to);
                encoder.CopyBufferToBuffer(empty, to);
            }));
            Check.Equal("0707070707070707", Convert.ToHexString(((FakeDevice.Buffer)full.Backend).Bytes), "What is in the buffer that was filled");
        }

        AssertClean(backend);
    }

    private static void WritingAllocatesNothing()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer buffer = Buffer(device, "b", 256), mapped = Buffer(device, "m", usage: GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc);
            GpuTexture texture = Texture(device, "t");
            var bytes = new byte[256];
            long few = Measure(1), many = Measure(50);
            Check.Equal(few, many, "The bytes that a frame allocates with 50 writes of each kind, and with 1");

            long Measure(int count)
            {
                long least = long.MaxValue;
                for (int frame = 0; frame < 20; frame++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < count; i++)
                    {
                        device.Queue.WriteBuffer(buffer, (ulong)(i % 32 * 8), bytes.AsSpan(0, 8));
                        device.Queue.WriteTexture(new(texture, 0, new(1, 2)), bytes, new(3, 17), new(2, 1));
                    }

                    device.Queue.Submit();
                    backend.Finish(backend.Submitted);
                    instance.Sweep();
                    least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                }

                return least;
            }
        }

        AssertClean(backend);
    }

    private static void WritesHoldOnToNothing()
    {
        var host = new ManualHost();
        var clock = new ManualClock();
        var fake = new FakeBackend();
        using (GpuInstance instance = Open(host, clock, fake))
        {
            GpuDevice device = RunDevice(host, instance);
            FakeDevice backend = fake.Devices[0];
            WriteAndDrop(device, 1000);
            Check.True(backend.MostAlive > 1000, "All of them are there as long as nothing is submitted.");
            CountAlive();
            backend.Finish(backend.Submitted);
            Check.Equal(0, CountAlive(), "What is left of them when the GPU has finished");
            WriteAndDrop(device, 25_000);
            backend.Finish(backend.Submitted);
            Check.True(CountAlive() <= 10_000, "So many are not written before the first ones go back.");

            int CountAlive()
            {
                clock.Advance(TimeSpan.FromSeconds(2));
                host.Run();
                CollectGarbage();
                host.Run();
                return backend.Alive;
            }
        }

        AssertClean(fake.Devices[0]);

        // A device can be dropped at any time. What was written is of no use to anybody then.
        fake = new FakeBackend();
        using (GpuInstance instance = Open(host, null, fake))
        {
            OpenWriteAndDrop(host, instance);
            CollectGarbage();
            host.Run();
            Check.Equal((true, 0ul), (fake.Devices[0].IsDisposed, fake.Devices[0].Submitted), "Whether the device has gone back, and submissions");
        }

        AssertClean(fake.Devices[0]);

        // Neither is inlined, so that nothing of the lines above keeps these alive.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void OpenWriteAndDrop(ManualHost host, GpuInstance instance) => WriteAndDrop(RunDevice(host, instance), 1);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void WriteAndDrop(GpuDevice device, int count)
        {
            for (int i = 0; i < count; i++)
                device.Queue.WriteBuffer(Buffer(device, "", 4), 0, new byte[4]);
        }
    }
}
