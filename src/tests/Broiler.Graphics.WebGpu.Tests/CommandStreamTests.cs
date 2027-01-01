using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What is recorded into a stream, and what a target gets out of it.</summary>
internal static class CommandStreamTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("every kind of command reads as it was recorded", EveryCommandReadsAsRecorded));
        tests.Add(("a backend can carry out every kind of command", BackendCarriesOutEveryCommand));
        tests.Add(("what does nothing is no command, but what it names is kept", EmptyCommandsAreLeftOut));
        tests.Add(("a dump tells objects apart that have no label, or the same", DumpTellsObjectsApart));
        tests.Add(("a long stream comes out whole", LongStreamComesOutWhole));
        tests.Add(("a frame of 10,000 commands allocates nothing once the pools are warm", WarmFrameAllocatesNothing));
        tests.Add(("a stream is used again when the GPU has finished with it, and is empty then", StreamsAreUsedAgain));
        tests.Add(("a stream that comes back holds on to nothing", ClearedStreamIsEmpty));
        tests.Add(("a pool gives up what nobody has needed for a while", PoolGivesUpWhatIsNotNeeded));
        tests.Add(("the test backend notices when the core breaks a promise", BrokenPromisesAreNoticed));
    }

    private static void EveryCommandReadsAsRecorded()
    {
        var (instance, device, _) = OpenDevice();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            var things = new Things(device);
            things.RecordEveryCommand(stream);
            AssertText("""
                PushDebugGroup("copies")
                    UseBuffer("numbers", CopySource)
                    UseBuffer("results", CopyDestination)
                    CopyBufferToBuffer("numbers", 16, "results", 32, 64)
                    UseBuffer("numbers", CopySource)
                    UseTexture("picture", level 1, layers 2 to 4, CopyDestination)
                    CopyBufferToTexture("numbers", at 256, 512 a row, 7 rows an image, "picture", level 1, layers 2 to 4, (4, 5, 0), 6 x 7 x 1)
                    UseTexture("depth", level 0, layer 0, DepthOnly, CopySource)
                    UseBuffer("results", CopyDestination)
                    CopyTextureToBuffer("depth", level 0, layer 0, DepthOnly, (0, 0, 0), 64 x 32 x 1, "results", at 0, 256 a row, 32 rows an image)
                    UseTexture("picture", level 0, layers 0 to 1, CopySource)
                    UseTexture("volume", level 0, layer 0, CopyDestination)
                    CopyTextureToTexture("picture", level 0, layers 0 to 1, (1, 2, 0), 3 x 4 x 1, "volume", level 0, layer 0, (5, 6, 7), 3 x 4 x 2)
                    UseBuffer("results", CopyDestination)
                    ClearBuffer("results", 8, 12)
                    ClearTexture("depth", levels 0 to 1, layer 0, StencilOnly)
                PopDebugGroup()
                WriteTimestamp("queries", 0)
                BeginComputePass("work")
                    SetComputePipeline("compute")
                    SetBindGroup(1, "group", [256, 512])
                    SetImmediates(4, 0102030405060708)
                    UseBuffer("results", Storage)
                    UseTexture("picture", levels 0 to 1, layers 0 to 4, Sampled)
                    DispatchWorkgroups(1, 2, 3)
                    UseBuffer("results", Storage)
                    UseBuffer("numbers", Indirect, Uniform)
                    DispatchWorkgroupsIndirect("numbers", 12)
                EndComputePass()
                WriteTimestamp("queries", 1)
                UseQuery("queries", 5)
                UseBuffer("numbers", Index, Vertex, Indirect)
                UseTexture("picture", level 0, layer 0, ColorAttachment)
                UseTexture("volume", level 0, layer 0, ColorAttachment)
                UseTexture("depth", level 0, layer 0, DepthOnly, DepthStencilAttachment)
                UseTexture("depth", level 0, layer 0, StencilOnly, Sampled, DepthStencilRead)
                BeginRenderPass("main", 64 x 32)
                    color 0: "picture view", Clear to (0, 0.25, 0.5, 1), Store, resolve to "volume view"
                    color 2: "volume view", slice 3, Load, Discard
                    depth: "depth view", Clear to 0.75, Store
                    stencil: "depth view", read-only
                    occlusion queries: "queries"
                    SetViewport(0, 0, 64, 32, 0, 1)
                    SetScissorRect(0, 0, 64, 32)
                    SetBlendConstant((0, 0, 0, 0))
                    SetStencilReference(0)
                    InsertDebugMarker("here")
                    SetViewport(1, 2, 3.5, 4, 0.125, 0.875)
                    SetScissorRect(5, 6, 7, 8)
                    SetBlendConstant((0.1, 0.2, 0.3, 0.4))
                    SetStencilReference(9)
                    SetRenderPipeline("render")
                    SetIndexBuffer("numbers", Uint32, 4, 8)
                    SetVertexBuffer(2, "numbers", 16, 48)
                    BeginOcclusionQuery(5)
                    Draw(1, 2, 3, 4)
                    EndOcclusionQuery(5)
                    DrawIndexed(5, 6, 7, -8, 9)
                    DrawIndirect("numbers", 20)
                    DrawIndexedIndirect("numbers", 40)
                    SetRenderPipeline("render of the bundle")
                    Draw(11, 12, 13, 14)
                EndRenderPass()
                UseBuffer("results", CopyDestination)
                ResolveQuerySet("queries", 2, 3, "results", 256)

                """, stream.Dump());

            // Each object is in the table once, those of the bundle included.
            Check.Equal(string.Join(' ', things.All.Order()), string.Join(' ', stream.Objects.ToArray().Select(static resource => resource.Label).Order()), "What the stream names");
        }
    }

    private static void BackendCarriesOutEveryCommand()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            new Things(device).RecordEveryCommand(stream);
            Check.Equal(1UL, SubmitAsIs(device, stream), "The number of the submission");
            Check.Equal(
                string.Join(' ', typeof(ICommandTarget).GetMethods().Select(static method => method.Name).Order()),
                string.Join(' ', backend.Commands.Order()),
                "The kinds of commands that the backend has carried out");
        }

        AssertClean(backend);
    }

    private static void EmptyCommandsAreLeftOut()
    {
        var (instance, device, _) = OpenDevice();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            var things = new Things(device);
            var region = new TexelRegion(new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1), 0, 0, 0, 1, 1, 1);
            stream.CopyBufferToBuffer(things.Numbers, 0, things.Results, 0, 0);
            stream.CopyBufferToTexture(things.Numbers, default, things.Picture, region with { Width = 0 });
            stream.CopyTextureToBuffer(things.Depth, region with { Height = 0 }, things.Numbers, default);
            stream.CopyTextureToTexture(things.Picture, region with { Range = region.Range with { ArrayLayerCount = 0 } }, things.Volume, region with { Depth = 0 });
            stream.ClearBuffer(things.Results, 0, 0);
            stream.ResolveQuerySet(things.Queries, 0, 0, things.Results, 0);
            stream.SetImmediates(0, []);
            Check.Equal("", stream.Dump(), "The commands");
            Check.Equal("numbers results picture depth volume queries", string.Join(' ', stream.Objects.ToArray().Select(static resource => resource.Label)), "What the stream names");
        }
    }

    private static void DumpTellsObjectsApart()
    {
        var (instance, device, _) = OpenDevice();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            foreach (string label in (string[])["same", "", "same", "other", ""])
                stream.ClearBuffer(Thing.Make(device, label), 0, 4);
            Check.Equal(
                "ClearBuffer(\"same\", 0, 4) ClearBuffer(#1, 0, 4) ClearBuffer(\"same\" #2, 0, 4) ClearBuffer(\"other\", 0, 4) ClearBuffer(#4, 0, 4)",
                string.Join(' ', stream.Dump().Split('\n').Where(static line => line.StartsWith("Clear", StringComparison.Ordinal))),
                "The commands");
        }
    }

    /// <summary>Memory comes in chunks. This runs over the ends of many, with lists of every length and with one that no chunk can hold.</summary>
    private static void LongStreamComesOutWhole()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            var things = new Things(device);
            var expected = new StringBuilder("BeginComputePass(\"\")\n    SetComputePipeline(\"compute\")\n");
            stream.BeginComputePass("");
            stream.SetComputePipeline(things.Compute);
            for (int i = 0; i < 1000; i++)
            {
                uint[] offsets = [.. Enumerable.Range(i, i == 500 ? 5000 : i % 20).Select(static offset => (uint)offset)];
                stream.SetBindGroup((uint)i, things.Group, offsets);
                expected.Append($"    SetBindGroup({i}, \"group\", [{string.Join(", ", offsets)}])\n");
                for (uint level = 0; level < i % 3; level++)
                {
                    stream.UseTexture(things.Picture, new TextureRange(GpuTextureAspect.All, level, 1, (uint)i, 1), ResourceUses.Sampled);
                    expected.Append($"    UseTexture(\"picture\", level {level}, layer {i}, Sampled)\n");
                }

                stream.DispatchWorkgroups((uint)i, 1, 1);
                expected.Append($"    DispatchWorkgroups({i}, 1, 1)\n");
            }

            stream.EndComputePass();
            expected.Append("EndComputePass()\n");
            AssertText(expected.ToString(), stream.Dump());

            // The memory of a stream is what the next one gets, so what was in it must not show.
            SubmitAsIs(device, stream);
            backend.Finish(1);
            instance.Sweep();
            stream = device.Resources!.Streams.Rent();
            for (uint i = 0; i < 600; i++)
                stream.Draw(i, 0, 0, 0);
            AssertText(string.Concat(Enumerable.Range(0, 600).Select(static i => $"Draw({i}, 0, 0, 0)\n")), stream.Dump());
        }

        AssertClean(backend);
    }

    private static void WarmFrameAllocatesNothing()
    {
        Check.Equal(40, Unsafe.SizeOf<CommandStream.Record>(), "The size of a command in bytes");

        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var things = new Things(device);
            long least = long.MaxValue;

            // The first frames fill the pools, and what .NET sets up once may come a little later.
            for (int frame = 0; frame < 10; frame++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                CommandStream stream = device.Resources!.Streams.Rent();
                for (int recorded = 0; recorded < 10_000; recorded += Things.CommandCount)
                    things.RecordEveryCommand(stream);
                backend.Finish(SubmitAsIs(device, stream));
                instance.Sweep();
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            Check.Equal(0, least, "The bytes that a frame allocates");
        }

        AssertClean(backend);
    }

    private static void StreamsAreUsedAgain()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            CommandStreamPool streams = device.Resources!.Streams;
            CommandStream first = streams.Rent(), second = streams.Rent();
            Record(first);
            Record(second);
            SubmitAsIs(device, first);
            SubmitAsIs(device, second);
            CommandStream third = streams.Rent();
            Check.True(third != first && third != second, "Neither comes back while the GPU works with it.");

            backend.Finish(1);
            instance.Sweep();
            Check.True(streams.Rent() == first, "The first one comes back when the GPU has finished with it.");
            Check.Equal(("", 0), (first.Dump(), first.Objects.Length), "What is in it then");
            Check.True(streams.Rent() != second, "The second one does not yet.");

            // It has forgotten the object as well, so that this can go back.
            backend.Finish(2);
            instance.Sweep();
            CollectGarbage();
            instance.Sweep();
            Check.Equal(0, backend.Alive, "Things that the backend has");
        }

        AssertClean(backend);

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Record(CommandStream stream) => stream.ClearBuffer(Thing.Make(device, "dropped"), 0, 4);
    }

    private static void ClearedStreamIsEmpty()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // What a copy reads and nobody has written is cleared, and that has a table of its own.
            CommandStream stream = device.Resources!.Streams.Rent();
            stream.CopyBufferToBuffer(BufferTests.Create(device, 4, GpuBufferUsage.CopySrc), 0, BufferTests.Create(device, 4, GpuBufferUsage.CopyDst), 0, 4);
            stream.ClearUnwritten();
            var things = new Things(device);
            things.RecordEveryCommand(stream);

            // The encoders use some tables in their own way.
            GpuTexture texture = device.CreateTexture(new() { Size = new(1), Format = GpuTextureFormat.R8Unorm, Usage = GpuTextureUsage.RenderAttachment });
            stream.NoteContent(texture, new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1), isLoaded: false, isStored: true);
            stream.Scope.Add(texture, default, ResourceUses.ColorAttachment);
            Check.True(CountTables().All(static table => table.Count > 0), "Each table of the stream has something in it.");
            backend.Finish(SubmitAsIs(device, stream));
            instance.Sweep();
            Check.Equal("", string.Join(' ', CountTables().Where(static table => table.Count > 0).Select(static table => table.Name)), "Tables that are not empty");

            // Whatever tables there are, so that one that is added later is not forgotten.
            (string Name, int Count)[] CountTables() =>
            [
                .. from field in typeof(CommandStream).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                   let count = field.FieldType.GetProperty("Count")
                   where count is not null
                   select (field.Name, (int)count.GetValue(field.GetValue(stream))!),
            ];
        }

        // Memory that is larger than a chunk was made for one list, and is of no use to others.
        var pool = ChunkedList<uint>.CreatePool();
        int chunk = pool.Rent().Length;
        var list = new ChunkedList<uint>(pool);
        list.AddRange(new uint[chunk + 1]);
        list.Clear();
        Check.Equal(chunk, pool.Rent().Length, "The length of what comes out of the pool");
    }

    private static void PoolGivesUpWhatIsNotNeeded()
    {
        int created = 0;
        var pool = new Pool<object>(() => ++created);
        Use(10);
        Check.Equal(10, created, "Things after a large frame");
        pool.Trim();

        // While only three of them are needed, the others go.
        Use(3);
        Use(2);
        pool.Trim();
        Use(3);
        Check.Equal(10, created, "Things after some small frames");
        Use(4);
        Check.Equal(11, created, "Things after a frame that needs one more");

        // Whoever needs all of them all the time keeps them.
        pool.Trim();
        for (int i = 0; i < 5; i++)
        {
            Use(4);
            pool.Trim();
        }

        Check.Equal(11, created, "Things after more frames like that");

        void Use(int count) => Array.ForEach([.. Enumerable.Range(0, count).Select(_ => pool.Rent())], pool.Return);
    }

    private static void BrokenPromisesAreNoticed()
    {
        AssertNoticed("", static (stream, things) => { });
        AssertNoticed("A compute pass did not end.", static (stream, things) => stream.BeginComputePass(""));
        AssertNoticed("A render pass began in a compute pass.", static (stream, things) =>
        {
            stream.BeginComputePass("");
            stream.BeginRenderPass("", 1, 1, null);
            stream.EndRenderPass();
        });
        AssertNoticed("Draw came outside of a render pass.", static (stream, things) => stream.Draw(1, 1, 0, 0));
        AssertNoticed("DispatchWorkgroups came outside of a compute pass.", static (stream, things) => stream.DispatchWorkgroups(1, 1, 1));
        AssertNoticed("ClearBuffer came inside of a compute pass.", static (stream, things) =>
        {
            stream.BeginComputePass("");
            stream.ClearBuffer(things.Results, 0, 4);
            stream.EndComputePass();
        });
        AssertNoticed("A debug group did not end in its pass.", static (stream, things) =>
        {
            stream.BeginComputePass("");
            stream.PushDebugGroup("");
            stream.EndComputePass();
            stream.PopDebugGroup();
        });
        AssertNoticed("A debug group ended in a pass that began outside.", static (stream, things) =>
        {
            stream.PushDebugGroup("");
            stream.BeginComputePass("");
            stream.PopDebugGroup();
            stream.PushDebugGroup("");
            stream.EndComputePass();
            stream.PopDebugGroup();
        });
        AssertNoticed("Something was not announced: Indirect.", static (stream, things) => Dispatch(stream, things, ResourceUses.Storage));
        AssertNoticed("Something is used in ways that do not go together: Indirect, Storage.", static (stream, things) =>
            Dispatch(stream, things, ResourceUses.Storage | ResourceUses.Indirect));
        AssertNoticed("Something was announced twice.", static (stream, things) =>
            Dispatch(stream, things, ResourceUses.Indirect, ResourceUses.Uniform));
        AssertNoticed("Something was not announced: ColorAttachment.", static (stream, things) =>
        {
            stream.BeginRenderPass("", 1, 1, null);
            stream.AddColorAttachment(things.PictureView, 0, null, GpuLoadOp.Load, GpuStoreOp.Store, default);
            stream.EndRenderPass();
        });
        AssertNoticed("Something of another device was used.", static (stream, things) =>
            stream.ClearBuffer(Thing.Make(Device(Request(Open(new FakeBackend())))), 0, 4));
        AssertNoticed("results was used after it had gone back.", static (stream, things) =>
        {
            stream.ClearBuffer(things.Results, 0, 4);
            things.Results.Destroy();
        });

        const string NoBytes = "Something was to be done with bytes that are not there.", Crooked = "Bytes did not begin or end at a multiple of 4.", NoQueries = "Something was to be done with queries that are not there.";
        AssertNoticed(NoBytes, static (stream, things) => stream.CopyBufferToBuffer(things.Numbers, 16380, things.Results, 0, 8));
        AssertNoticed(NoBytes, static (stream, things) => stream.CopyBufferToBuffer(things.Numbers, 0, things.Results, 16388, 4));
        AssertNoticed(NoBytes, static (stream, things) => stream.ClearBuffer(things.Results, 16384, 4));
        AssertNoticed(NoBytes, static (stream, things) => stream.ResolveQuerySet(things.Queries, 0, 1, things.Results, 16384));
        AssertNoticed(Crooked, static (stream, things) => stream.CopyBufferToBuffer(things.Numbers, 2, things.Results, 0, 4));
        AssertNoticed(Crooked, static (stream, things) => stream.CopyBufferToBuffer(things.Numbers, 0, things.Results, 2, 4));
        AssertNoticed(Crooked, static (stream, things) => stream.ClearBuffer(things.Results, 0, 6));
        AssertNoticed("Answers to queries did not begin at a place for that.", static (stream, things) => stream.ResolveQuerySet(things.Queries, 0, 1, things.Results, 8));
        AssertNoticed(NoQueries, static (stream, things) => stream.ResolveQuerySet(things.Queries, 7, 2, things.Results, 0));
        AssertNoticed(NoQueries, static (stream, things) => stream.WriteTimestamp(things.Queries, 8));
        AssertNoticed(NoQueries, static (stream, things) =>
        {
            stream.BeginRenderPass("", 1, 1, things.Queries);
            stream.BeginOcclusionQuery(8);
            stream.EndOcclusionQuery(8);
            stream.EndRenderPass();
        });

        // Copies of texels. Both of these are right.
        TexelRegion box = Box(16, 16);
        var layout = new TexelLayout(0, 256, 16);
        AssertCopyNoticed("", box, layout);
        AssertCopyNoticed("A copy was in a mip level that is not there.", box with { Range = box.Range with { BaseMipLevel = 2 }, Width = 8, Height = 8 }, layout);
        AssertCopyNoticed("A copy was in layers that are not there.", box with { Range = box.Range with { BaseArrayLayer = 4, ArrayLayerCount = 2 } }, layout);
        AssertCopyNoticed("A copy was deep in a texture that is flat.", box with { Z = 1 }, layout);
        AssertCopyNoticed("A copy was deep in a texture that is flat.", box with { Depth = 2 }, layout);
        AssertCopyNoticed("A copy went over the edge of a mip level.", box with { X = 49 }, layout);
        AssertCopyNoticed("A copy went over the edge of a mip level.", box with { Y = 17 }, layout);
        AssertCopyNoticed("A copy went over the edge of a mip level.", box with { Z = 15, Depth = 2 }, layout, static things => things.Volume);
        AssertCopyNoticed("Texels did not begin at a place for that.", box, layout with { Offset = 2 });
        AssertCopyNoticed("A row of texels was not where it has to be.", box, layout with { BytesPerRow = 128 });
        AssertCopyNoticed("A row of texels was not where it has to be.", box with { Height = 1 }, layout with { BytesPerRow = 0 });
        AssertCopyNoticed("The rows of two images were not apart.", box, layout with { RowsPerImage = 15 });
        AssertCopyNoticed("Texels were beyond the end of the buffer.", box, layout with { Offset = 16384 - 3900 });
        foreach (TexelRegion cut in (TexelRegion[])[box with { X = 2, Width = 4 }, box with { Y = 2, Height = 4 }, box with { Width = 2 }, box with { Height = 2 }])
            AssertCopyNoticed("A copy cut through a block.", cut, layout, static things => Texture(things, GpuTextureFormat.Bc1RgbaUnorm));
        foreach (TexelRegion half in (TexelRegion[])[Box(16, 32), Box(32, 16)])
        {
            AssertCopyNoticed("A copy had only a part of something that can only be copied as a whole.", half, layout with { RowsPerImage = 32 }, static things => Texture(things, GpuTextureFormat.Depth16Unorm));
            AssertCopyNoticed("A copy had only a part of something that can only be copied as a whole.", half, layout with { RowsPerImage = 32 }, static things => Texture(things, GpuTextureFormat.Rgba8Unorm, samples: 4));
        }

        foreach (GpuTextureFormat format in (GpuTextureFormat[])[GpuTextureFormat.Depth24Plus, GpuTextureFormat.Depth24PlusStencil8])
            AssertCopyNoticed("Something was copied that has no form in a buffer.", Box(32, 32), layout, things => Texture(things, format));

        AssertNoticed("", (stream, things) => stream.CopyTextureToTexture(things.Picture, box, things.Volume, box));
        AssertNoticed("The two sides of a copy were not of the same size.", (stream, things) => stream.CopyTextureToTexture(things.Picture, box, things.Volume, box with { Width = 8 }));
        AssertNoticed("The two sides of a copy were not of the same size.", (stream, things) => stream.CopyTextureToTexture(things.Picture, box, things.Volume, box with { Depth = 2 }));
        AssertNoticed("A copy had only a part of something that has no parts.", (stream, things) =>
            stream.CopyTextureToTexture(things.Picture, box, things.Volume, box with { Range = box.Range with { Aspect = GpuTextureAspect.StencilOnly } }));
        AssertNoticed("A copy went over the edge of a mip level.", (stream, things) => stream.CopyTextureToTexture(things.Picture, box with { X = 56 }, things.Volume, box));
        AssertNoticed("The two sides of a copy did not have the same kind of texels.", (stream, things) => stream.CopyTextureToTexture(things.Picture, box, Texture(things, GpuTextureFormat.Bgra8Unorm), box));
        AssertNoticed("The two sides of a copy did not have the same kind of texels.", static (stream, things) =>
            stream.CopyTextureToTexture(Texture(things, GpuTextureFormat.Rgba8Unorm), Box(32, 32), Texture(things, GpuTextureFormat.Rgba8Unorm, samples: 4), Box(32, 32)));

        static TexelRegion Box(uint width, uint height) => new(new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1), 0, 0, 0, width, height, 1);

        static Thing Texture(Things things, GpuTextureFormat format, uint samples = 1) => Thing.Make(
            things.Picture.Device, "", new TexturePlan(GpuTextureDimension.D2, new GpuExtent3D(32, 32), format, MipLevelCount: 1, samples, GpuTextureUsage.CopySrc, []),
            static (backend, plan, label) => backend.CreateTexture(plan, label));

        static void AssertCopyNoticed(string complaint, TexelRegion box, TexelLayout layout, Func<Things, Thing>? texture = null)
        {
            texture ??= static things => things.Picture;
            AssertNoticed(complaint, (stream, things) => stream.CopyBufferToTexture(things.Numbers, layout, texture(things), box));
            AssertNoticed(complaint, (stream, things) => stream.CopyTextureToBuffer(texture(things), box, things.Results, layout));
        }

        static void Dispatch(CommandStream stream, Things things, params ResourceUses[] uses)
        {
            stream.BeginComputePass("");
            foreach (ResourceUses use in uses)
                stream.UseBuffer(things.Numbers, use);
            stream.DispatchWorkgroupsIndirect(things.Numbers, 0);
            stream.EndComputePass();
        }

        static void AssertNoticed(string complaint, Action<CommandStream, Things> record)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                CommandStream stream = device.Resources!.Streams.Rent();
                record(stream, new Things(device));
                SubmitAsIs(device, stream);
                Check.Equal(complaint, string.Join(' ', backend.Complaints.Distinct()), "Complaints of the backend");
            }
        }
    }

    /// <summary>Checks the text of a dump, and shows the first line that is not as expected.</summary>
    public static void AssertText(string expected, string actual)
    {
        // The file with the expected text may have the line ends of this machine.
        string[] wanted = expected.ReplaceLineEndings("\n").Split('\n'), found = actual.Split('\n');
        int line = Enumerable.Range(0, Math.Max(wanted.Length, found.Length)).FirstOrDefault(i => wanted.ElementAtOrDefault(i) != found.ElementAtOrDefault(i), -1);
        Check.True(line < 0, $"Line {line + 1} is{Environment.NewLine}  {wanted.ElementAtOrDefault(line)}{Environment.NewLine}It is{Environment.NewLine}  {found.ElementAtOrDefault(line)}");
    }

    /// <summary>One object or more of each kind, and the longest stream that they allow.</summary>
    public sealed class Things
    {
        /// <summary>How many commands <see cref="RecordEveryCommand"/> records at least.</summary>
        public const int CommandCount = 40;

        // Written in place, unoptimized code would make an array of these numbers each time.
        private static readonly uint[] DynamicOffsets = [256, 512];

        private readonly CommandStream _bundle;
        private readonly Thing _bundlePipeline;
        private readonly Thing _sampler;

        public Things(GpuDevice device)
        {
            Numbers = Buffer("numbers");
            Results = Buffer("results");
            Picture = Texture("picture", GpuTextureDimension.D2, new GpuExtent3D(64, 32, 5), GpuTextureFormat.Rgba8Unorm);
            Volume = Texture("volume", GpuTextureDimension.D3, new GpuExtent3D(64, 32, 16), GpuTextureFormat.Rgba8Unorm);
            Depth = Texture("depth", GpuTextureDimension.D2, new GpuExtent3D(64, 32), GpuTextureFormat.Depth32FloatStencil8);
            PictureView = View("picture view", Picture, GpuTextureViewDimension.D2, GpuTextureFormat.Rgba8Unorm);
            VolumeView = View("volume view", Volume, GpuTextureViewDimension.D3, GpuTextureFormat.Rgba8Unorm);
            DepthView = View("depth view", Depth, GpuTextureViewDimension.D2, GpuTextureFormat.Depth32FloatStencil8);
            Queries = Thing.Make(device, "queries", new QuerySetPlan(GpuQueryType.Occlusion, 8), static (backend, plan, label) => backend.CreateQuerySet(plan, label));
            _sampler = Thing.Make(device, "sampler",
                new SamplerPlan(default, default, default, default, default, default, 0, 0, null, 1), static (backend, plan, label) => backend.CreateSampler(plan, label));
            var groupLayout = Thing.Make(device, "",
                new BindGroupLayoutPlan([new() { Binding = 0, Visibility = GpuShaderStage.Fragment, Sampler = new() }]), static (backend, plan, label) => backend.CreateBindGroupLayout(plan, label));
            Group = Thing.Make(device, "group",
                new BindGroupPlan((IGpuBackendBindGroupLayout)groupLayout.Entry!.Resource, [new BoundResource((IGpuBackendSampler)_sampler.Entry!.Resource)]),
                static (backend, plan, label) => backend.CreateBindGroup(plan, label));
            var layout = (IGpuBackendPipelineLayout)Thing.Make(device, "", new PipelineLayoutPlan([], 0), static (backend, plan, label) => backend.CreatePipelineLayout(plan, label)).Entry!.Resource;
            Compute = Thing.Make(device, "compute", new ComputePipelinePlan(layout, ComputeCode), static (backend, plan, label) => backend.CreateComputePipeline(plan, label));
            Render = RenderPipeline("render");
            _bundlePipeline = RenderPipeline("render of the bundle");

            // The stream of a bundle does not come back to the pool, so any stream will do.
            _bundle = new CommandStreamPool().Rent();
            _bundle.SetRenderPipeline(_bundlePipeline);
            _bundle.Draw(11, 12, 13, 14);

            Thing Buffer(string label) =>
                Thing.Make(device, label, new BufferPlan(16384, GpuBufferUsage.CopySrc), static (backend, plan, label) => backend.CreateBuffer(plan, label));
            Thing Texture(string label, GpuTextureDimension dimension, GpuExtent3D size, GpuTextureFormat format) =>
                Thing.Make(device, label, new TexturePlan(dimension, size, format, MipLevelCount: 2, SampleCount: 1, GpuTextureUsage.CopySrc, []),
                    static (backend, plan, label) => backend.CreateTexture(plan, label));
            Thing View(string label, Thing texture, GpuTextureViewDimension dimension, GpuTextureFormat format) =>
                Thing.Make(device, label, new TextureViewPlan((IGpuBackendTexture)texture.Entry!.Resource, dimension, format, new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1), GpuTextureUsage.CopySrc, "rgba"),
                    static (backend, plan, label) => backend.CreateTextureView(plan, label));
            Thing RenderPipeline(string label) =>
                Thing.Make(device, label, new RenderPipelinePlan(layout, VertexCode, null, [], new GpuPrimitiveState(), null, new GpuMultisampleState(), [new() { Format = GpuTextureFormat.Rgba8Unorm }]),
                    static (backend, plan, label) => backend.CreateRenderPipeline(plan, label));
        }

        public Thing Numbers { get; }

        public Thing Results { get; }

        public Thing Picture { get; }

        public Thing Volume { get; }

        public Thing Depth { get; }

        public Thing PictureView { get; }

        public Thing VolumeView { get; }

        public Thing DepthView { get; }

        public Thing Queries { get; }

        public Thing Group { get; }

        public Thing Compute { get; }

        public Thing Render { get; }

        /// <summary>The labels of everything that <see cref="RecordEveryCommand"/> names.</summary>
        public IEnumerable<string> All =>
            new[] { Numbers, Results, Picture, Volume, Depth, PictureView, VolumeView, DepthView, Queries, Group, Compute, Render, _bundlePipeline }.Select(static thing => thing.Label);

        public void RecordEveryCommand(CommandStream stream)
        {
            stream.PushDebugGroup("copies");
            stream.CopyBufferToBuffer(Numbers, 16, Results, 32, 64);
            stream.CopyBufferToTexture(Numbers, new TexelLayout(256, 512, 7), Picture, new TexelRegion(new TextureRange(GpuTextureAspect.All, 1, 1, 2, 3), 4, 5, 0, 6, 7, 1));
            stream.CopyTextureToBuffer(Depth, new TexelRegion(new TextureRange(GpuTextureAspect.DepthOnly, 0, 1, 0, 1), 0, 0, 0, 64, 32, 1), Results, new TexelLayout(0, 256, 32));
            stream.CopyTextureToTexture(
                Picture, new TexelRegion(new TextureRange(GpuTextureAspect.All, 0, 1, 0, 2), 1, 2, 0, 3, 4, 1),
                Volume, new TexelRegion(new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1), 5, 6, 7, 3, 4, 2));
            stream.ClearBuffer(Results, 8, 12);
            stream.ClearTexture(Depth, new TextureRange(GpuTextureAspect.StencilOnly, 0, 2, 0, 1));
            stream.PopDebugGroup();

            stream.WriteTimestamp(Queries, 0);
            stream.BeginComputePass("work");
            stream.SetComputePipeline(Compute);
            stream.SetBindGroup(1, Group, DynamicOffsets);
            stream.SetImmediates(4, [1, 2, 3, 4, 5, 6, 7, 8]);
            stream.UseBuffer(Results, ResourceUses.Storage);
            stream.UseTexture(Picture, new TextureRange(GpuTextureAspect.All, 0, 2, 0, 5), ResourceUses.Sampled);
            stream.DispatchWorkgroups(1, 2, 3);
            stream.UseBuffer(Results, ResourceUses.Storage);
            stream.UseBuffer(Numbers, ResourceUses.Indirect | ResourceUses.Uniform);
            stream.DispatchWorkgroupsIndirect(Numbers, 12);
            stream.EndComputePass();
            stream.WriteTimestamp(Queries, 1);

            stream.BeginRenderPass("main", 64, 32, Queries);
            stream.AddColorAttachment(PictureView, 0, VolumeView, GpuLoadOp.Clear, GpuStoreOp.Store, new GpuColor(0, 0.25, 0.5, 1));
            stream.AddColorAttachment(null, 0, null, GpuLoadOp.Load, GpuStoreOp.Store, default);
            stream.AddColorAttachment(VolumeView, 3, null, GpuLoadOp.Load, GpuStoreOp.Discard, default);
            stream.SetDepthStencilAttachment(DepthView, GpuLoadOp.Clear, GpuStoreOp.Store, 0.75f, false, GpuLoadOp.Load, GpuStoreOp.Store, 0, true);
            stream.InsertDebugMarker("here");
            stream.SetViewport(1, 2, 3.5f, 4, 0.125f, 0.875f);
            stream.SetScissorRect(5, 6, 7, 8);
            stream.SetBlendConstant(new GpuColor(0.1, 0.2, 0.3, 0.4));
            stream.SetStencilReference(9);
            stream.SetRenderPipeline(Render);
            stream.SetIndexBuffer(Numbers, GpuIndexFormat.Uint32, 4, 8);
            stream.SetVertexBuffer(2, Numbers, 16, 48);
            stream.BeginOcclusionQuery(5);
            stream.Draw(1, 2, 3, 4);
            stream.EndOcclusionQuery(5);
            stream.DrawIndexed(5, 6, 7, -8, 9);
            stream.DrawIndirect(Numbers, 20);
            stream.DrawIndexedIndirect(Numbers, 40);
            stream.ExecuteBundle(_bundle);

            // An encoder knows only at the end of a render pass what all of it uses.
            var first = new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1);
            stream.UseBuffer(Numbers, ResourceUses.Index | ResourceUses.Vertex | ResourceUses.Indirect);
            stream.UseTexture(Picture, first, ResourceUses.ColorAttachment);
            stream.UseTexture(Volume, first, ResourceUses.ColorAttachment);
            stream.UseTexture(Depth, first with { Aspect = GpuTextureAspect.DepthOnly }, ResourceUses.DepthStencilAttachment);
            stream.UseTexture(Depth, first with { Aspect = GpuTextureAspect.StencilOnly }, ResourceUses.DepthStencilRead | ResourceUses.Sampled);
            stream.EndRenderPass();
            stream.ResolveQuerySet(Queries, 2, 3, Results, 256);
        }
    }
}
