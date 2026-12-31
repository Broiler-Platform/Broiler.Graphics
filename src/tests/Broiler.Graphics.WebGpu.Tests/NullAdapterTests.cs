using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Null;
using static Broiler.Graphics.WebGpu.GpuTextureAspect;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.Setup;
using Dimension = Broiler.Graphics.WebGpu.GpuTextureDimension;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The null adapter, on which tests and samples run.</summary>
internal static class NullAdapterTests
{
    private const byte Junk = 0xEE;

    private static readonly GpuFeatures Everything = Enum.GetValues<GpuFeatures>().Aggregate(static (all, feature) => all | feature);

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the null adapter creates every kind of thing, and takes every kind of command", EverythingIsTaken));
        tests.Add(("the null adapter copies and clears bytes as it is told", BytesAreCopied));
        tests.Add(("texels of every format survive the way into a texture, on to another one and back", TexelsSurvive));
        tests.Add(("a clear takes the levels, the layers and the part that it names, and no other", ClearTakesWhatItNames));
        tests.Add(("nothing finishes on the null adapter before the test says so", TestIsInControlOfTime));
        tests.Add(("another thread can wait for the null adapter, and its time may be up before that", OtherThreadsWait));
        tests.Add(("the thread that uses the null adapter never waits for itself", OwnThreadDoesNotWait));
        tests.Add(("whoever asks for a fallback adapter never gets the null adapter", NullAdapterIsNoFallback));
        tests.Add(("memory holds junk until it is written, is there only when it is needed, and may be too small", MemoryIsLikeThatOfAGpu));
        tests.Add(("the null adapter knows its devices as long as they are open", DevicesAreKnown));
        tests.Add(("a backend can find out how large a block of each format is", BlocksAreKnown));
    }

    private static (GpuInstance Instance, GpuDevice Device, NullDevice Backend) OpenNull(bool finishesAtOnce = true, GpuFeatures features = GpuFeatures.None, GpuSupportedLimits? limits = null)
    {
        limits ??= new GpuSupportedLimits();
        var backend = new NullBackend { FinishesAtOnce = finishesAtOnce, Limits = limits };
        GpuInstance instance = Open(backend);
        GpuDevice device = Device(Request(instance), new GpuDeviceDescriptor { RequiredFeatures = features, RequiredLimits = limits });
        return (instance, device, backend.Devices[0]);
    }

    private static GpuBuffer CreateBuffer(GpuDevice device, ReadOnlySpan<byte> bytes)
    {
        GpuBuffer buffer = device.CreateBuffer(new GpuBufferDescriptor { Size = (ulong)bytes.Length, Usage = GpuBufferUsage.CopySrc | GpuBufferUsage.CopyDst });
        Memory(buffer).Write(0, bytes);
        return buffer;
    }

    /// <summary>What the backend has behind a buffer. The core lets nobody get at that, but the null adapter does not mind.</summary>
    private static IGpuBackendBuffer Memory(GpuBuffer buffer) => (IGpuBackendBuffer)buffer.Entry!.Resource;

    private static byte[] Read(GpuBuffer buffer)
    {
        var bytes = new byte[buffer.Size];
        Memory(buffer).Read(0, bytes);
        return bytes;
    }

    /// <summary>Records commands and hands them to the queue.</summary>
    private static void Run(GpuDevice device, Action<GpuCommandEncoder> record)
    {
        GpuCommandBuffer? commands = null;
        Check.Equal(null, ErrorOf(device, () =>
        {
            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            record(encoder);
            commands = encoder.Finish();
        }), "What is wrong with the commands");
        device.Queue.Submit(commands!.Take()!);
    }

    private static byte[] CreateNoise(Random random, uint length)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    /// <summary>Checks bytes, and shows the first one that is not as expected.</summary>
    private static void AssertBytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string what)
    {
        int same = expected.CommonPrefixLength(actual);
        Check.True(same == expected.Length && same == actual.Length, $"{what}. Byte {same} of {expected.Length} is another one.");
    }

    private static void EverythingIsTaken()
    {
        // Without any wishes, the adapter has all features, and its work finishes at once.
        var backend = new NullBackend();
        using GpuInstance instance = Open(backend);
        GpuAdapter adapter = Request(instance)!;
        Check.Equal(Everything, adapter.Features, "The features of the adapter");
        GpuDevice device = Device(adapter);
        CommandStream stream = device.Resources!.Streams.Rent();
        new CommandStreamTests.Things(device).RecordEveryCommand(stream);
        device.Queue.Submit(stream);
        NullDevice gpu = backend.Devices[0];
        Check.Equal((1ul, 1ul, null), (gpu.SubmittedSerial, gpu.FinishedSerial, gpu.Loss), "The last submission, the last one that has finished, and what has happened to the GPU");

        using GpuInstance other = Open(new NullBackend { Features = GpuFeatures.TextureCompressionBc | GpuFeatures.ShaderF16 });
        Check.Equal(GpuFeatures.CoreFeaturesAndLimits | GpuFeatures.TextureCompressionBc | GpuFeatures.ShaderF16, Request(other)!.Features, "The features of an adapter that is to have only these");
    }

    private static void BytesAreCopied()
    {
        const int Size = 64;
        (GpuInstance instance, GpuDevice device, _) = OpenNull();
        using (instance)
        {
            var random = new Random(1);
            for (int round = 0; round < 100; round++)
            {
                byte[][] expected = [.. Enumerable.Range(0, 3).Select(_ => CreateNoise(random, Size))];
                GpuBuffer[] buffers = [.. expected.Select(bytes => CreateBuffer(device, bytes))];
                Run(device, encoder =>
                {
                    for (int i = 0; i < 10; i++)
                    {
                        int from = random.Next(3), to = (from + random.Next(1, 3)) % 3;
                        int length = 4 * random.Next(Size / 4 + 1), start = 4 * random.Next((Size - length) / 4 + 1), end = 4 * random.Next((Size - length) / 4 + 1);
                        if (random.Next(3) == 0)
                        {
                            encoder.ClearBuffer(buffers[to], (ulong)end, (ulong)length);
                            Array.Clear(expected[to], end, length);
                        }
                        else
                        {
                            encoder.CopyBufferToBuffer(buffers[from], (ulong)start, buffers[to], (ulong)end, (ulong)length);
                            Array.Copy(expected[from], start, expected[to], end, length);
                        }
                    }
                });
                for (int i = 0; i < buffers.Length; i++)
                    AssertBytes(expected[i], Read(buffers[i]), $"Round {round}, buffer {i}");
            }

            // The streams of a submission are carried out one after the other.
            GpuBuffer[] chain = [CreateBuffer(device, [1, 2, 3, 4]), CreateBuffer(device, [5, 6, 7, 8]), CreateBuffer(device, [9, 9, 9, 9])];
            CommandStream[] streams = [device.Resources!.Streams.Rent(), device.Resources.Streams.Rent()];
            streams[0].CopyBufferToBuffer(chain[0], 0, chain[1], 0, 4);
            streams[1].CopyBufferToBuffer(chain[1], 0, chain[2], 0, 4);
            device.Queue.Submit(streams);
            Check.Equal("01020304", Convert.ToHexString(Read(chain[2])), "What has come through two streams");

            // No draw counts here, so every query gives 0.
            GpuQuerySet queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Type = GpuQueryType.Occlusion, Count = 4 });
            GpuBuffer answers = device.CreateBuffer(new GpuBufferDescriptor { Size = 280, Usage = GpuBufferUsage.QueryResolve });
            Run(device, encoder => encoder.ResolveQuerySet(queries, 1, 2, answers, 256));
            Check.Equal($"{new string('E', 512)}{new string('0', 32)}{new string('E', 16)}", Convert.ToHexString(Read(answers)), "The answers to two queries, and what is around them");
        }
    }

    /// <summary>Where blocks lie in an array.</summary>
    /// <param name="Origin">The first of them, counted in blocks and images.</param>
    /// <param name="Bytes">How many bytes each of them has.</param>
    private readonly record struct Blocks(uint Offset, uint BytesPerRow, uint RowsPerImage, GpuOrigin3D Origin, uint Bytes)
    {
        /// <summary>How long an array has to be for them.</summary>
        public uint GetLength(GpuExtent3D count) => (uint)At(count.Width - 1, count.Height - 1, count.DepthOrArrayLayers - 1) + Bytes;

        /// <summary>Copies them one by one, by the formula of the specification.</summary>
        /// <remarks>https://www.w3.org/TR/webgpu/#abstract-opdef-texel-block-byte-offset</remarks>
        public static void Copy(byte[] source, Blocks from, byte[] destination, Blocks to, GpuExtent3D count)
        {
            for (uint z = 0; z < count.DepthOrArrayLayers; z++)
            {
                for (uint y = 0; y < count.Height; y++)
                {
                    for (uint x = 0; x < count.Width; x++)
                        source.AsSpan(from.At(x, y, z), (int)from.Bytes).CopyTo(destination.AsSpan(to.At(x, y, z)));
                }
            }
        }

        private int At(uint x, uint y, uint z) => (int)(Offset + ((Origin.Z + z) * RowsPerImage + Origin.Y + y) * BytesPerRow + (Origin.X + x) * Bytes);
    }

    private static void TexelsSurvive()
    {
        (GpuInstance instance, GpuDevice device, _) = OpenNull(features: Everything);
        using (instance)
        {
            var random = new Random(1);
            var seen = new HashSet<GpuTextureFormat>();
            foreach (GpuTextureFormat format in Enum.GetValues<GpuTextureFormat>())
            {
                TextureFormatInfo info = TextureFormats.Get(format);
                foreach (GpuTextureAspect aspect in info.HasDepthAndStencil ? (GpuTextureAspect[])[DepthOnly, StencilOnly] : [All])
                {
                    TextureAspectInfo part = info.GetPart(aspect) ?? info.OnlyPart;
                    if (!part.CanCopyFromBuffer || !part.CanCopyToBuffer)
                        continue;

                    seen.Add(format);
                    for (int round = 0; round < 4; round++)
                    {
                        MakeTheTrip(device, random, format, aspect, Dimension.D2);
                        if (Everything.Has(info.In3D))
                            MakeTheTrip(device, random, format, aspect, Dimension.D3);
                        if (info.Color is not null && info.BlockWidth == 1)
                            MakeTheTrip(device, random, format, aspect, Dimension.D1);
                    }
                }
            }

            Check.Equal(
                "Depth24Plus Depth32Float",
                string.Join(' ', Enum.GetValues<GpuTextureFormat>().Except(seen).Order()),
                "The formats without a part that can be copied both ways");
        }
    }

    /// <summary>Copies blocks from a buffer into a texture, from there to other places in another one, and into a buffer again.</summary>
    private static void MakeTheTrip(GpuDevice device, Random random, GpuTextureFormat format, GpuTextureAspect aspect, Dimension dimension)
    {
        string what = $"{aspect} of {format} in {dimension}";
        TexelBlock block = TexelBlock.Of(format, aspect);
        var count = new GpuExtent3D(Pick(1, 6), dimension == Dimension.D1 ? 1 : Pick(1, 5), dimension == Dimension.D1 ? 1 : Pick(1, 4));
        var size = new GpuExtent3D(count.Width * block.Width, count.Height * block.Height, count.DepthOrArrayLayers);

        // The buffers have the blocks in different places, and something else around them.
        (Blocks inSource, Blocks inResult) = (PickLayout(), PickLayout());
        byte[] texels = CreateNoise(random, inSource.GetLength(count)), expected = CreateNoise(random, inResult.GetLength(count));
        GpuBuffer source = CreateBuffer(device, texels), result = CreateBuffer(device, expected);
        (GpuTexture first, uint firstLevel, GpuOrigin3D firstOrigin) = CreateTexture();
        (GpuTexture second, uint secondLevel, GpuOrigin3D secondOrigin) = CreateTexture();
        Run(device, encoder =>
        {
            encoder.CopyBufferToTexture(new(source, inSource.Offset, inSource.BytesPerRow, inSource.RowsPerImage), new(first, firstLevel, ToTexels(firstOrigin), aspect), size);
            encoder.CopyTextureToTexture(new(first, firstLevel, ToTexels(firstOrigin)), new(second, secondLevel, ToTexels(secondOrigin)), size);
            encoder.CopyTextureToBuffer(new(second, secondLevel, ToTexels(secondOrigin), aspect), new(result, inResult.Offset, inResult.BytesPerRow, inResult.RowsPerImage), size);
        });
        Blocks.Copy(texels, inSource, expected, inResult, count);
        AssertBytes(expected, Read(result), $"{what} after the trip");

        // On the way, they were in the right places, and nowhere else.
        AssertLevel(first, firstLevel, firstOrigin);
        AssertLevel(second, secondLevel, secondOrigin);

        uint Pick(int least, int end) => (uint)random.Next(least, end);

        Blocks PickLayout() => new(
            Pick(0, 5) * (TextureFormats.Get(format).Color is null ? 4 : block.Bytes),
            256 * ((count.Width * block.Bytes + 255) / 256 + Pick(0, 2)),
            count.Height + Pick(0, 3),
            default,
            block.Bytes);

        GpuOrigin3D ToTexels(GpuOrigin3D blocks) => new(blocks.X * block.Width, blocks.Y * block.Height, blocks.Z);

        // One with a mip level that has room for the blocks at some place. Depth and stencil are copied as a whole, so there they have to fill it.
        (GpuTexture Texture, uint Level, GpuOrigin3D Origin) CreateTexture()
        {
            bool isLoose = TextureFormats.Get(format).Color is not null;
            uint level = dimension == Dimension.D1 ? 0 : Pick(0, 3);
            var origin = new GpuOrigin3D(isLoose ? Pick(0, 4) : 0, isLoose && dimension != Dimension.D1 ? Pick(0, 4) : 0, dimension == Dimension.D1 ? 0 : Pick(0, 3));
            uint depth = origin.Z + count.DepthOrArrayLayers;
            GpuTexture texture = device.CreateTexture(new GpuTextureDescriptor
            {
                Size = new(
                    (origin.X + count.Width) * block.Width << (int)level,
                    (origin.Y + count.Height) * block.Height << (int)level,
                    dimension == Dimension.D3 ? depth << (int)level : depth),
                Dimension = dimension,
                Format = format,
                Usage = GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst,
                MipLevelCount = level + 1,
            });
            Check.True(texture.IsValid, $"There is a texture for {what}.");
            return (texture, level, origin);
        }

        void AssertLevel(GpuTexture texture, uint level, GpuOrigin3D origin)
        {
            GpuExtent3D whole = texture.GetLevelSize(level);
            var all = new GpuExtent3D(whole.Width / block.Width, whole.Height / block.Height, whole.DepthOrArrayLayers);
            var layout = new Blocks(0, (all.Width * block.Bytes + 255) / 256 * 256, all.Height, default, block.Bytes);
            byte[] found = CreateNoise(random, layout.GetLength(all)), wanted = [.. found];
            GpuBuffer buffer = CreateBuffer(device, found);
            Run(device, encoder => encoder.CopyTextureToBuffer(new(texture, level, Aspect: aspect), new(buffer, 0, layout.BytesPerRow, layout.RowsPerImage), whole));

            byte[] junk = new byte[wanted.Length];
            Array.Fill(junk, Junk);
            Blocks.Copy(junk, layout, wanted, layout, all);
            Blocks.Copy(texels, inSource, wanted, layout with { Origin = origin }, count);
            AssertBytes(wanted, Read(buffer), $"Mip level {level} with {what}");
        }
    }

    private static void ClearTakesWhatItNames()
    {
        (GpuInstance instance, GpuDevice device, _) = OpenNull(features: GpuFeatures.Depth32FloatStencil8 | GpuFeatures.TextureCompressionBc);
        using (instance)
        {
            // Each letter is a layer or a slice: one that has been cleared, or one with junk. The levels come one after the other.
            Check.Equal("jjjj jccj jccj", Clear(Create(4), new TextureRange(All, 1, 2, 1, 2)), "Two layers of two levels");
            Check.Equal("cccc jjjj jjjj", Clear(Create(4), new TextureRange(All, 0, 1, 0, 4)), "All layers of the first level");
            Check.Equal("jjjjjjjj cccc jj", Clear(Create(8, Dimension.D3), new TextureRange(All, 1, 1, 0, 1)), "One level of a 3D texture");
            Check.Equal("jjjj jjjj cccc", Clear(Create(4, format: Bc1RgbaUnorm), new TextureRange(All, 2, 1, 0, 4)), "A level that is smaller than what one sees of it");
            Check.Equal("cc cc cc", Clear(Create(2, format: Depth32FloatStencil8), new TextureRange(All, 0, 3, 0, 2)), "Depth, if both parts are cleared");
            Check.Equal("cc cc cc", Clear(Create(2, format: Depth32FloatStencil8), new TextureRange(All, 0, 3, 0, 2), StencilOnly), "Stencil, if both parts are cleared");
            Check.Equal("jj jj jj", Clear(Create(2, format: Depth32FloatStencil8), new TextureRange(StencilOnly, 0, 3, 0, 2), DepthOnly), "Depth, if only the stencil is cleared");
            Check.Equal("jj cj jj", Clear(Create(2, format: Depth32FloatStencil8), new TextureRange(StencilOnly, 1, 1, 0, 1), StencilOnly), "Stencil, if one layer of it is cleared");

            // One with several samples has all of them cleared. Nobody can read these, but it can be copied.
            GpuTexture samples = device.CreateTexture(TextureTests.Describe(usage: GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst | GpuTextureUsage.RenderAttachment, samples: 4));
            CommandStream stream = device.Resources!.Streams.Rent();
            stream.ClearTexture(samples, new TextureRange(All, 0, 1, 0, 1));
            device.Queue.Submit(stream);
            Run(device, encoder => encoder.CopyTextureToTexture(new(samples), new(device.CreateTexture(TextureTests.Describe(usage: samples.Usage, samples: 4))), new(16, 16)));
        }

        GpuTexture Create(uint depth, Dimension dimension = Dimension.D2, GpuTextureFormat format = Rgba8Unorm) =>
            device.CreateTexture(TextureTests.Describe(12, 12, depth, dimension, format, GpuTextureUsage.CopySrc, levels: 3));

        string Clear(GpuTexture texture, TextureRange range, GpuTextureAspect aspect = All)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            stream.ClearTexture(texture, range);
            device.Queue.Submit(stream);
            if (texture.Info.HasDepthAndStencil && aspect == All)
                aspect = DepthOnly;
            return string.Join(' ', Enumerable.Range(0, 3).Select(level => ShowLevel(texture, (uint)level, aspect)));
        }

        string ShowLevel(GpuTexture texture, uint level, GpuTextureAspect aspect)
        {
            GpuExtent3D whole = texture.GetLevelSize(level);
            uint rows = whole.Height / texture.Info.BlockHeight;
            byte[] images = new byte[256 * rows * whole.DepthOrArrayLayers];
            GpuBuffer buffer = CreateBuffer(device, images);
            Run(device, encoder => encoder.CopyTextureToBuffer(new(texture, level, Aspect: aspect), new(buffer, 0, 256, rows), whole));
            images = Read(buffer);
            int rowLength = (int)(whole.Width / texture.Info.BlockWidth * TexelBlock.Of(texture.Format, aspect).Bytes);
            return string.Concat(Enumerable.Range(0, (int)whole.DepthOrArrayLayers).Select(image =>
            {
                byte[] texels = [.. Enumerable.Range(0, (int)rows).SelectMany(row => images.AsSpan((int)(image * rows + row) * 256, rowLength).ToArray())];
                return texels.All(static value => value == 0) ? 'c' : texels.All(static value => value == Junk) ? 'j' : '?';
            }));
        }
    }

    private static void TestIsInControlOfTime()
    {
        var host = new ManualHost();
        var backend = new NullBackend { FinishesAtOnce = false };
        using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [backend], Host = host });
        GpuDevice device = RunDevice(host, instance);
        NullDevice gpu = backend.Devices[0];

        // Three submissions copy the same bytes into a buffer each.
        GpuBuffer source = CreateBuffer(device, [1, 2, 3, 4]);
        GpuBuffer[] results = [.. Enumerable.Range(0, 3).Select(_ => device.CreateBuffer(new GpuBufferDescriptor { Size = 4, Usage = GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst }))];
        foreach (GpuBuffer result in results)
        {
            Submit(encoder => encoder.CopyBufferToBuffer(source, result));

            // The queue will note this.
            result.AddWritten(new ByteRange(0, 4));
        }

        Task map = results[1].MapAsync(GpuMapMode.Read);
        host.Run();
        AssertState(submitted: 3, finished: 0, "EEEEEEEE EEEEEEEE EEEEEEEE", isMapped: false, "Before the test has said anything");
        gpu.Finish(1);
        host.Run();
        AssertState(submitted: 3, finished: 1, "01020304 EEEEEEEE EEEEEEEE", isMapped: false, "When the first submission has finished");
        gpu.Finish(1);
        AssertState(submitted: 3, finished: 1, "01020304 EEEEEEEE EEEEEEEE", isMapped: false, "When that is said again");
        gpu.Finish(2);
        host.RunNext();
        AssertState(submitted: 3, finished: 2, "01020304 01020304 EEEEEEEE", isMapped: true, "When the second one has finished");
        Check.Equal("01020304", Convert.ToHexString(results[1].GetMappedRange().Span), "What the application reads");

        // What does not exist yet does not finish in advance.
        gpu.Finish(100);
        AssertState(submitted: 3, finished: 3, "01020304 01020304 01020304", isMapped: true, "When all have finished");
        Submit(encoder => encoder.ClearBuffer(results[0]));
        AssertState(submitted: 4, finished: 3, "01020304 01020304 01020304", isMapped: true, "When there is one more");
        Submit(encoder => encoder.ClearBuffer(results[2]));
        gpu.Finish();
        AssertState(submitted: 5, finished: 5, "00000000 01020304 00000000", isMapped: true, "When everything is to finish");

        void Submit(Action<GpuCommandEncoder> record)
        {
            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            record(encoder);
            device.Queue.Submit(encoder.Finish().Take()!);
        }

        void AssertState(ulong submitted, ulong finished, string bytes, bool isMapped, string when) => Check.Equal(
            (submitted, finished, bytes, isMapped),
            (gpu.SubmittedSerial, gpu.FinishedSerial, string.Join(' ', results.Select(static result => Convert.ToHexString(Read(result)))), map.IsCompletedSuccessfully),
            when);
    }

    private static void OtherThreadsWait()
    {
        (GpuInstance instance, GpuDevice device, NullDevice backend) = OpenNull(finishesAtOnce: false);
        using (instance)
        {
            Run(device, static _ => { });
            Run(device, static _ => { });
            Check.Equal((false, 0ul), (WaitElsewhere(1, TimeSpan.FromMilliseconds(5)).Result, backend.FinishedSerial), "Whether it was done in time, and what has finished then");
            Check.Equal(false, WaitElsewhere(1, TimeSpan.Zero).Result, "Whether it was done at once");

            Task<bool> first = WaitElsewhere(1, Timeout.InfiniteTimeSpan), second = WaitElsewhere(2, TimeSpan.FromMinutes(1));
            backend.Finish(1);
            Check.True(first.Result && !second.IsCompleted, "Only the first one is done.");
            backend.Finish(2);
            Check.True(second.Result, "The second one is done.");
            Check.Equal(true, WaitElsewhere(2, TimeSpan.Zero).Result, "Whether that is known at once from then on");
        }

        // On a thread of its own, because a thread of the pool might turn out to be this one.
        Task<bool> WaitElsewhere(ulong serial, TimeSpan timeout) =>
            Task.Factory.StartNew(() => backend.WaitFor(serial, timeout), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static void OwnThreadDoesNotWait()
    {
        (GpuInstance instance, GpuDevice device, NullDevice backend) = OpenNull(finishesAtOnce: false, limits: new GpuSupportedLimits { MaxBufferSize = 1ul << 40 });
        using (instance)
        {
            // It gets what it asks for, and no more.
            Run(device, static _ => { });
            Run(device, static _ => { });
            Check.True(backend.WaitFor(1, Timeout.InfiniteTimeSpan), "The first submission has finished.");
            Check.Equal(1ul, backend.FinishedSerial, "What has finished");
            backend.Finish();

            // Without enough memory, the core lets the GPU finish first, because something may go back then.
            Run(device, static _ => { });
            Check.Equal(2ul, backend.FinishedSerial, "What has finished");
            Check.True(ErrorOf(device, () => device.CreateBuffer(new GpuBufferDescriptor { Size = 1ul << 40, Usage = GpuBufferUsage.CopyDst }), GpuErrorFilter.OutOfMemory) is not null, "There is not enough memory.");
            Check.Equal(3ul, backend.FinishedSerial, "What has finished then");
            Run(device, static _ => { });
            Run(device, static _ => { });
        }

        Check.Equal(5ul, backend.FinishedSerial, "What has finished when the instance is gone");
    }

    private static void NullAdapterIsNoFallback()
    {
        var fallback = new GpuRequestAdapterOptions { ForceFallbackAdapter = true };
        using (GpuInstance alone = Open(new NullBackend()))
        {
            Check.True(Request(alone, fallback) is null, "There is no fallback adapter.");
            Check.Equal(false, Request(alone)!.Info.IsFallbackAdapter, "Whether the null adapter says that it is one");
        }

        var empty = new NullBackend();
        using GpuInstance both = Open(empty, new FakeBackend(isFallback: true));
        GpuDevice device = Device(Request(both, fallback));
        Check.Equal((true, 0), (device.AdapterInfo.IsFallbackAdapter, empty.Devices.Count), "Whether the device is from a fallback adapter, and how many the null adapter has opened");
    }

    private static void MemoryIsLikeThatOfAGpu()
    {
        const ulong Large = 1ul << 30, TooLarge = 1ul << 31;
        (GpuInstance instance, GpuDevice device, _) = OpenNull(
            features: GpuFeatures.Depth32FloatStencil8 | GpuFeatures.TextureCompressionBc, limits: new GpuSupportedLimits { MaxBufferSize = TooLarge, MaxTextureDimension2D = 65536 });
        using (instance)
        {
            GpuBuffer small = device.CreateBuffer(new GpuBufferDescriptor { Size = 8, Usage = GpuBufferUsage.CopyDst });
            Memory(small).Write(2, [1, 2]);
            Check.Equal("EEEE0102EEEEEEEE", Convert.ToHexString(Read(small)), "What is in a buffer of which only a part was written");
            var part = new byte[3];
            Memory(small).Read(2, part);
            Check.Equal("0102EE", Convert.ToHexString(part), "What is in a part of it");

            // Many tests create something large and do nothing with it, or not with all of it.
            Check.True(CountAllocated(() => Check.True(CanCreateBuffer(Large), "There is enough memory for the buffer.")) < 100_000, "The memory of the buffer is not there yet.");
            GpuTexture flat = device.CreateTexture(TextureTests.Describe(16384, 16384, levels: 15)), deep = device.CreateTexture(TextureTests.Describe(2048, 2048, 2048, Dimension.D3, levels: 12));
            foreach ((GpuTexture texture, uint last) in ((GpuTexture, uint)[])[(flat, 14), (deep, 11)])
            {
                CommandStream stream = device.Resources!.Streams.Rent();
                stream.ClearTexture(texture, new TextureRange(All, last, 1, 0, 1));
                Check.True(CountAllocated(() => device.Queue.Submit(stream)) < 50_000, "A single texel of a large texture takes little memory.");
            }

            // What does not fit into an array is too large. All samples of a texel lie together, and depth and stencil do not.
            Check.True(!CanCreateBuffer(TooLarge), "There is not enough memory for the buffer.");
            Check.True(CanCreateTexture(16384, 8191, Rgba32Float) && !CanCreateTexture(16384, 8192, Rgba32Float), "There is enough memory for the first texture, and not for the second one.");
            Check.True(CanCreateTexture(16384, 8192, Rgba8Unorm) && !CanCreateTexture(16384, 8192, Rgba8Unorm, samples: 4), "There is enough for a sample of each texel, but not for four.");
            Check.True(CanCreateTexture(32768, 16380, Depth32FloatStencil8) && !CanCreateTexture(32768, 16384, Depth32FloatStencil8), "There is enough for depth and stencil, but not with four more rows.");
            Check.True(CanCreateTexture(65536, 32764, Depth24PlusStencil8) && !CanCreateTexture(65536, 32768, Depth24PlusStencil8), "Of this one, only the stencil counts.");
            Check.True(CanCreateTexture(32768, 32764, Bc1RgbaUnorm) && !CanCreateTexture(65536, 65536, Bc1RgbaUnorm), "A block counts for what it has, and not for its texels.");

            long CountAllocated(Action action)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                action();
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }

            bool CanCreateBuffer(ulong size) => IsCreated(() => device.CreateBuffer(new GpuBufferDescriptor { Size = size, Usage = GpuBufferUsage.CopyDst }));

            bool CanCreateTexture(uint width, uint height, GpuTextureFormat format, uint samples = 1) =>
                IsCreated(() => device.CreateTexture(TextureTests.Describe(width, height, format: format, usage: samples > 1 ? GpuTextureUsage.RenderAttachment : GpuTextureUsage.CopyDst, samples: samples)));

            bool IsCreated(Func<GpuResource> create)
            {
                GpuResource? thing = null;
                string? error = null;
                Check.Equal(null, ErrorOf(device, () => error = ErrorOf(device, () => thing = create(), GpuErrorFilter.OutOfMemory)), "What else is wrong with it");
                Check.Equal(error is null, thing!.IsValid, "Whether it is valid");
                return thing.IsValid;
            }
        }
    }

    private static void DevicesAreKnown()
    {
        var backend = new NullBackend { FinishesAtOnce = false };
        using (GpuInstance instance = Open(backend))
        {
            GpuDevice first = Device(Request(instance)), second = Device(Request(instance));
            NullDevice[] opened = [.. backend.Devices];
            Check.Equal(2, opened.Length, "Devices that are open");
            Run(second, static _ => { });
            Check.Equal((0ul, 1ul), (opened[0].SubmittedSerial, opened[1].SubmittedSerial), "Submissions of the first and of the second one");

            // A device ends when its GPU has finished.
            second.Destroy();
            Check.True(backend.Devices.SequenceEqual(opened), "Both are still open.");
            opened[1].Finish();
            instance.Sweep();
            Check.True(backend.Devices.SequenceEqual(opened[..1]), "Only the first one is left.");
            Check.True(first.IsValid, "That is as good as before.");
        }

        Check.Equal(0, backend.Devices.Count, "Devices that are open when the instance is gone");
    }

    private static void BlocksAreKnown()
    {
        foreach ((GpuTextureFormat format, GpuTextureAspect aspect, uint width, uint height, uint bytes) in new (GpuTextureFormat, GpuTextureAspect, uint, uint, uint)[]
        {
            (R8Unorm, All, 1, 1, 1),
            (Rgba8UnormSrgb, All, 1, 1, 4),
            (Rgba32Float, All, 1, 1, 16),
            (Bc1RgbaUnorm, All, 4, 4, 8),
            (Bc7RgbaUnorm, All, 4, 4, 16),
            (Astc10x5Unorm, All, 10, 5, 16),
            (Stencil8, All, 1, 1, 1),
            (Depth16Unorm, All, 1, 1, 2),
            (Depth32Float, All, 1, 1, 4),
            (Depth32FloatStencil8, DepthOnly, 1, 1, 4),
            (Depth32FloatStencil8, StencilOnly, 1, 1, 1),
            (Depth24PlusStencil8, StencilOnly, 1, 1, 1),

            // No buffer has these.
            (Depth32FloatStencil8, All, 1, 1, 0),
            (Depth24PlusStencil8, All, 1, 1, 0),
            (Depth24PlusStencil8, DepthOnly, 1, 1, 0),
            (Depth24Plus, All, 1, 1, 0),
        })
        {
            Check.Equal(new TexelBlock(width, height, bytes), TexelBlock.Of(format, aspect), $"A block of {format}, {aspect}");
        }
    }
}
