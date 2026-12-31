using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;
using Broiler.Graphics.WebGpu.Null;
using static Broiler.Graphics.WebGpu.GpuTextureAspect;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.Setup;
using Dimension = Broiler.Graphics.WebGpu.GpuTextureDimension;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>An application that does anything with a queue, next to the simplest thing that behaves as the specification says.</summary>
/// <remarks>
/// It runs on the null adapter, which has memory for everything. There is junk in it at first, so whatever nobody clears shows. The GPU finishes
/// its work at any time.
/// </remarks>
internal static class QueueModelTests
{
    private const GpuFeatures Features = GpuFeatures.TextureCompressionBc | GpuFeatures.TextureCompressionBcSliced3d | GpuFeatures.Depth32FloatStencil8;

    /// <summary>Formats with blocks of every size, and all that there is for depth and stencil. For each, how it can be used.</summary>
    private static readonly (GpuTextureFormat Format, Dimension[] Dimensions)[] Formats =
    [
        (R8Unorm, [Dimension.D1, Dimension.D2, Dimension.D3]),
        (Rg8Unorm, [Dimension.D2, Dimension.D3]),
        (Rgba8Unorm, [Dimension.D1, Dimension.D2, Dimension.D3]),
        (Rgba32Float, [Dimension.D2, Dimension.D3]),
        (Bc1RgbaUnorm, [Dimension.D2, Dimension.D3]),
        (Bc7RgbaUnorm, [Dimension.D2]),
        (Stencil8, [Dimension.D2]),
        (Depth16Unorm, [Dimension.D2]),
        (Depth24PlusStencil8, [Dimension.D2]),
        (Depth32FloatStencil8, [Dimension.D2]),
    ];

    public static void Register(List<(string Name, Action Body)> tests) =>
        tests.Add(("whatever an application does with the queue, a simple model has the same bytes, and refuses the same", AnythingInAnyOrder));

    private static void AnythingInAnyOrder()
    {
        for (int seed = 0; seed < 400; seed++)
        {
            try
            {
                using var application = new Application(new Random(seed));
                application.Run(steps: 100);
            }
            catch (Exception exception)
            {
                throw new CheckFailedException($"With seed {seed}: {exception}");
            }
        }
    }

    private static byte[] CreateNoise(Random random, int length)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }

    /// <summary>What a buffer or a texture has to be.</summary>
    private abstract class Model
    {
        public bool IsDestroyed { get; set; }

        /// <summary>Whether the queue may use it now.</summary>
        public virtual bool IsAvailable => !IsDestroyed;
    }

    private sealed class BufferModel(GpuBuffer buffer) : Model
    {
        public GpuBuffer Buffer { get; } = buffer;

        /// <summary>What is in it. In the beginning, that is zeros.</summary>
        public byte[] Bytes { get; } = new byte[buffer.Size];

        /// <summary>A map that was asked for and has not ended.</summary>
        public Task? Map { get; set; }

        /// <summary>Where the mapped part begins and ends.</summary>
        public (int Start, int End) Part { get; set; }

        public override bool IsAvailable => base.IsAvailable && Map is null;
    }

    private sealed class TextureModel : Model
    {
        public TextureModel(GpuTexture texture)
        {
            Texture = texture;
            Parts = texture.Info.HasDepthAndStencil ? [DepthOnly, StencilOnly] : [All];
            for (uint level = 0; level < texture.MipLevelCount; level++)
            {
                foreach (GpuTextureAspect part in Parts)
                {
                    GpuExtent3D count = Count(level);
                    Bytes[(part, level)] = new byte[count.Width * count.Height * count.DepthOrArrayLayers * Block(part).Bytes];
                }
            }
        }

        public GpuTexture Texture { get; }

        public GpuTextureAspect[] Parts { get; }

        /// <summary>The blocks of each part of each mip level, with nothing between them. A part that has no form in a buffer has no bytes.</summary>
        public Dictionary<(GpuTextureAspect Part, uint Level), byte[]> Bytes { get; } = [];

        /// <summary>Whether a part of an image can be copied, and not only all of it.</summary>
        public bool IsLoose => Texture.Info.Color is not null;

        public TexelBlock Block(GpuTextureAspect part) => TexelBlock.Of(Texture.Format, part);

        /// <summary>How many blocks a mip level has.</summary>
        public GpuExtent3D Count(uint level)
        {
            GpuExtent3D size = Texture.GetLevelSize(level);
            return new(size.Width / Texture.Info.BlockWidth, size.Height / Texture.Info.BlockHeight, size.DepthOrArrayLayers);
        }

        /// <summary>Where they lie in <see cref="Bytes"/>.</summary>
        public Blocks Layout(GpuTextureAspect part, uint level, GpuOrigin3D origin = default) =>
            new(0, Count(level).Width * Block(part).Bytes, Count(level).Height, origin, Block(part).Bytes);

        public GpuOrigin3D ToTexels(GpuOrigin3D blocks) => new(blocks.X * Texture.Info.BlockWidth, blocks.Y * Texture.Info.BlockHeight, blocks.Z);

        public GpuExtent3D ToTexels(GpuExtent3D blocks) => new(blocks.Width * Texture.Info.BlockWidth, blocks.Height * Texture.Info.BlockHeight, blocks.DepthOrArrayLayers);
    }

    /// <summary>Commands that were recorded.</summary>
    /// <param name="Uses">What they use, also if the GPU has nothing to do with it.</param>
    /// <param name="Effects">What they do to the models, once they are submitted.</param>
    private sealed record Recorded(GpuCommandBuffer Commands, List<Model> Uses, List<Action> Effects);

    private sealed class Application : IDisposable
    {
        private readonly Random _random;
        private readonly ManualHost _host = new();
        private readonly GpuInstance _instance;
        private readonly GpuDevice _device;
        private readonly NullDevice _gpu;
        private readonly List<BufferModel> _buffers = [];
        private readonly List<TextureModel> _textures = [];
        private readonly List<Recorded> _recorded = [];
        private int _errors;
        private int _expectedErrors;

        public Application(Random random)
        {
            _random = random;
            var backend = new NullBackend { FinishesAtOnce = false, Features = Features };
            _instance = new GpuInstance(new GpuInstanceOptions { Backends = [backend], Host = _host });
            Task<GpuAdapter?> adapter = _instance.RequestAdapterAsync();
            _host.Run();
            _device = RunDevice(_host, adapter.Result!, new GpuDeviceDescriptor { RequiredFeatures = Features });
            _device.UncapturedError += (_, error) =>
            {
                _errors++;
                error.Handled = true;
            };
            _gpu = backend.Devices[0];

            // Often the queue cannot get much memory at a time, so it has to cut some copies into pieces.
            if (random.Next(2) == 0)
                _device.Queue.MostMemory = (ulong)random.Next(2, 5) << 10;
        }

        public void Run(int steps)
        {
            for (int i = 0; i < 4; i++)
            {
                CreateBuffer();
                CreateTextures();
            }

            for (int i = 0; i < steps; i++)
                DoAnything();
            CompareAll();
            _host.Run();
            Check.Equal(_expectedErrors, _errors, "Errors");
        }

        public void Dispose() => _instance.Dispose();

        private void DoAnything()
        {
            BufferModel buffer = Pick(_buffers);
            TextureModel texture = Pick(_textures);
            switch (_random.Next(20))
            {
                case 0 or 1 or 2:
                    WriteBuffer(PickBuffer(GpuBufferUsage.CopyDst));
                    break;
                case 3 or 4 or 5:
                    WriteTexture(texture);
                    break;
                case 6 or 7 or 8 or 9:
                    Record();
                    break;
                case 10 or 11 or 12:
                    Submit();
                    break;
                case 13 or 14:
                    // Mostly one that has a map already, so that this comes to an end and the queue can use it again.
                    Map(_buffers.Find(static buffer => buffer.Map is not null) ?? buffer);
                    break;
                case 15:
                    // Its place is taken by a new one, which has zeros in it, whatever is in the memory.
                    if (_random.Next(2) == 0)
                    {
                        buffer.Buffer.Destroy();
                        buffer.IsDestroyed = true;
                        buffer.Map = null;
                        _buffers.Remove(buffer);
                        CreateBuffer();
                    }
                    else
                    {
                        texture.Texture.Destroy();
                        texture.IsDestroyed = true;
                        _textures.Remove(texture);
                        CreateTextures();
                    }

                    break;
                case 16:
                    _device.Queue.OnSubmittedWorkDoneAsync();
                    break;
                case 17:
                    _gpu.Finish((ulong)_random.NextInt64((long)_gpu.SubmittedSerial + 1));
                    break;
                default:
                    // A thread waits for the GPU, so what is ready may come a little later. That makes no difference to the bytes.
                    _gpu.Finish();
                    _host.Run();
                    break;
            }
        }

        private T Pick<T>(IReadOnlyList<T> list) => list[_random.Next(list.Count)];

        private uint Pick(uint least, uint most) => (uint)_random.NextInt64(least, most + 1L);

        /// <summary>Mostly one that can be used for something now. Sometimes it is just any.</summary>
        private BufferModel PickBuffer(GpuBufferUsage usage) =>
            _random.Next(8) > 0 && _buffers.FindAll(buffer => buffer.IsAvailable && buffer.Buffer.Usage.HasFlag(usage)) is { Count: > 0 } fitting ? Pick(fitting) : Pick(_buffers);

        private void CreateBuffer()
        {
            // The first two are as they come. After that, any will do.
            int kind = _buffers.Count < 3 ? _buffers.Count : _random.Next(3);
            GpuBufferUsage usage = kind switch
            {
                0 => GpuBufferUsage.CopySrc | GpuBufferUsage.CopyDst | GpuBufferUsage.QueryResolve,
                1 => GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc,
                _ => GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst,
            };
            _buffers.Add(new BufferModel(_device.CreateBuffer(new GpuBufferDescriptor { Size = Pick(256, 2048) * 4 + Pick(0, 3), Usage = usage })));
        }

        /// <summary>Creates two of the same kind, so that each can be copied to the other one.</summary>
        private void CreateTextures()
        {
            (GpuTextureFormat format, Dimension[] dimensions) = Pick(Formats);
            Dimension dimension = Pick(dimensions);
            TextureFormatInfo info = TextureFormats.Get(format);
            uint levels = dimension == Dimension.D1 ? 1 : Pick(1, 3);

            // Depth and stencil always go as a whole, so these have few rows. They have to fit into the memory that there is.
            uint most = info.Color is null ? 8u : 24u;
            var descriptor = new GpuTextureDescriptor
            {
                Size = new(
                    Pick(4 / info.BlockWidth, most / info.BlockWidth) * info.BlockWidth,
                    dimension == Dimension.D1 ? 1 : Pick(4 / info.BlockHeight, most / info.BlockHeight) * info.BlockHeight,
                    dimension == Dimension.D1 ? 1 : Pick(1, 5)),
                Dimension = dimension,
                Format = format,
                Usage = GpuTextureUsage.CopySrc | GpuTextureUsage.CopyDst,
                MipLevelCount = levels,
            };
            for (int i = 0; i < 2; i++)
                _textures.Add(new TextureModel(_device.CreateTexture(descriptor)));
        }

        /// <summary>Whether something is refused. If so, there has to be an error for it.</summary>
        private bool IsRefused(bool isRight)
        {
            if (!isRight)
                _expectedErrors++;
            return !isRight;
        }

        private void WriteBuffer(BufferModel to)
        {
            int length = (int)Pick(0, 256) * 4, offset = (int)Pick(0, (uint)(to.Bytes.Length - length) / 4) * 4;
            byte[] bytes = CreateNoise(_random, length);
            _device.Queue.WriteBuffer(to.Buffer, (ulong)offset, bytes);
            if (!IsRefused(to.IsAvailable && to.Buffer.Usage.HasFlag(GpuBufferUsage.CopyDst)))
                bytes.CopyTo(to.Bytes, offset);
        }

        private void WriteTexture(TextureModel to)
        {
            GpuTextureAspect part = Pick(to.Parts);
            (uint level, GpuOrigin3D origin, GpuExtent3D count) = PickBlocks(to);
            uint bytes = to.Block(part).Bytes, bytesPerRow = count.Width * bytes + Pick(0, 9), rowsPerImage = count.Height + Pick(0, 3);
            var layout = new Blocks(Pick(0, 9), bytesPerRow, rowsPerImage, default, bytes);
            bool canBe = (to.Texture.Info.GetPart(part) ?? to.Texture.Info.OnlyPart).CanCopyFromBuffer;
            byte[] data = CreateNoise(_random, canBe ? (int)layout.GetLength(count) : 1 << 14);
            bool isOneRow = count is { Height: 1, DepthOrArrayLayers: 1 };
            _device.Queue.WriteTexture(
                new(to.Texture, level, to.ToTexels(origin), part),
                data,
                new(layout.Offset, isOneRow && _random.Next(2) == 0 ? null : bytesPerRow, count.DepthOrArrayLayers == 1 && _random.Next(2) == 0 ? null : rowsPerImage),
                to.ToTexels(count));
            if (!IsRefused(to.IsAvailable && canBe))
                Blocks.Copy(data, layout, to.Bytes[(part, level)], to.Layout(part, level, origin), count);
        }

        /// <summary>Chooses some blocks of a mip level, or all of them if there are no parts.</summary>
        private (uint Level, GpuOrigin3D Origin, GpuExtent3D Count) PickBlocks(TextureModel texture)
        {
            uint level = Pick(0, texture.Texture.MipLevelCount - 1);
            GpuExtent3D all = texture.Count(level);
            bool isWhole = !texture.IsLoose || _random.Next(3) == 0;
            (uint x, uint width) = isWhole ? (0, all.Width) : PickRange(all.Width);
            (uint y, uint height) = isWhole ? (0, all.Height) : PickRange(all.Height);
            (uint z, uint depth) = PickRange(all.DepthOrArrayLayers);
            return (level, new(x, y, z), new(width, height, depth));

            (uint Start, uint Length) PickRange(uint most)
            {
                uint length = Pick(1, most);
                return (Pick(0, most - length), length);
            }
        }

        /// <summary>Records a few commands. All of them are right, unless something is destroyed or mapped when they are submitted.</summary>
        private void Record()
        {
            GpuCommandEncoder encoder = _device.CreateCommandEncoder();
            var uses = new List<Model>();
            var effects = new List<Action>();
            for (int i = _random.Next(5); i > 0; i--)
            {
                switch (_random.Next(6))
                {
                    case 0:
                        RecordBufferCopy();
                        break;
                    case 1:
                        RecordTexelCopy(isToBuffer: false);
                        break;
                    case 2:
                        RecordTexelCopy(isToBuffer: true);
                        break;
                    case 3:
                        RecordTextureCopy();
                        break;
                    case 4 when PickFor(GpuBufferUsage.CopyDst) is { } buffer:
                        (int start, int length) = PickBytes(buffer.Bytes.Length);
                        encoder.ClearBuffer(buffer.Buffer, (ulong)start, (ulong)length);
                        uses.Add(buffer);
                        effects.Add(() => Array.Clear(buffer.Bytes, start, length));
                        break;
                    case 5 when PickFor(GpuBufferUsage.QueryResolve) is { } buffer:
                        // Nobody has made these queries, so the answers are 0.
                        GpuQuerySet queries = _device.CreateQuerySet(new GpuQuerySetDescriptor { Type = GpuQueryType.Occlusion, Count = 32 });
                        encoder.ResolveQuerySet(queries, 0, 32, buffer.Buffer, 256);
                        uses.Add(buffer);
                        effects.Add(() => Array.Clear(buffer.Bytes, 256, 256));
                        break;
                }
            }

            _recorded.Add(new Recorded(encoder.Finish(), uses, effects));

            void RecordBufferCopy()
            {
                if (PickFor(GpuBufferUsage.CopySrc) is not { } from || PickFor(GpuBufferUsage.CopyDst) is not { } to || from == to)
                    return;

                (int start, int length) = PickBytes(Math.Min(from.Bytes.Length, to.Bytes.Length));
                int end = (int)Pick(0, (uint)(to.Bytes.Length - length) / 4) * 4;
                encoder.CopyBufferToBuffer(from.Buffer, (ulong)start, to.Buffer, (ulong)end, (ulong)length);
                uses.AddRange([from, to]);
                effects.Add(() => from.Bytes.AsSpan(start, length).CopyTo(to.Bytes.AsSpan(end)));
            }

            void RecordTexelCopy(bool isToBuffer)
            {
                TextureModel texture = Pick(_textures);
                GpuTextureAspect part = Pick(texture.Parts);
                TextureAspectInfo info = texture.Texture.Info.GetPart(part) ?? texture.Texture.Info.OnlyPart;
                if (PickFor(isToBuffer ? GpuBufferUsage.CopyDst : GpuBufferUsage.CopySrc) is not { } buffer || !(isToBuffer ? info.CanCopyToBuffer : info.CanCopyFromBuffer))
                    return;

                (uint level, GpuOrigin3D origin, GpuExtent3D count) = PickBlocks(texture);
                uint bytes = texture.Block(part).Bytes;
                var layout = new Blocks(Pick(0, 5) * (texture.IsLoose ? bytes : 4), 256 * ((count.Width * bytes + 255) / 256 + Pick(0, 1)), count.Height + Pick(0, 1), default, bytes);
                if (layout.GetLength(count) > buffer.Bytes.Length)
                    return;

                var inTexture = new GpuTexelCopyTextureInfo(texture.Texture, level, texture.ToTexels(origin), part);
                var inBuffer = new GpuTexelCopyBufferInfo(buffer.Buffer, layout.Offset, layout.BytesPerRow, layout.RowsPerImage);
                byte[] texels = texture.Bytes[(part, level)];
                Blocks blocks = texture.Layout(part, level, origin);
                uses.AddRange([buffer, texture]);
                if (isToBuffer)
                {
                    encoder.CopyTextureToBuffer(inTexture, inBuffer, texture.ToTexels(count));
                    effects.Add(() => Blocks.Copy(texels, blocks, buffer.Bytes, layout, count));
                }
                else
                {
                    encoder.CopyBufferToTexture(inBuffer, inTexture, texture.ToTexels(count));
                    effects.Add(() => Blocks.Copy(buffer.Bytes, layout, texels, blocks, count));
                }
            }

            void RecordTextureCopy()
            {
                TextureModel from = Pick(_textures);
                TextureModel to = Pick(_textures.FindAll(texture => texture.Texture.Format == from.Texture.Format && !texture.IsDestroyed) is { Count: > 0 } fitting ? fitting : [from]);
                (uint level, GpuOrigin3D origin, GpuExtent3D count) = PickBlocks(from);
                uint toLevel = Pick(0, to.Texture.MipLevelCount - 1);
                GpuExtent3D all = to.Count(toLevel);
                if (count.Width > all.Width || count.Height > all.Height || count.DepthOrArrayLayers > all.DepthOrArrayLayers || (!to.IsLoose && (count.Width, count.Height) != (all.Width, all.Height)))
                    return;

                // Within the same level, no part of a texture can be copied onto itself, and a 3D texture not at all.
                var toOrigin = new GpuOrigin3D(Pick(0, all.Width - count.Width), Pick(0, all.Height - count.Height), Pick(0, all.DepthOrArrayLayers - count.DepthOrArrayLayers));
                if (from == to && level == toLevel && (from.Texture.Dimension != Dimension.D2 || (origin.Z < toOrigin.Z + count.DepthOrArrayLayers && toOrigin.Z < origin.Z + count.DepthOrArrayLayers)))
                    return;

                encoder.CopyTextureToTexture(new(from.Texture, level, from.ToTexels(origin)), new(to.Texture, toLevel, to.ToTexels(toOrigin)), from.ToTexels(count));
                uses.AddRange([from, to]);
                effects.Add(() =>
                {
                    foreach (GpuTextureAspect part in from.Parts)
                        Blocks.Copy(from.Bytes[(part, level)], from.Layout(part, level, origin), to.Bytes[(part, toLevel)], to.Layout(part, toLevel, toOrigin), count);
                });
            }

            BufferModel? PickFor(GpuBufferUsage usage) => PickBuffer(usage) is { } buffer && buffer.Buffer.Usage.HasFlag(usage) ? buffer : null;

            (int Start, int Length) PickBytes(int most)
            {
                int length = (int)Pick(0, (uint)most / 4) * 4;
                return ((int)Pick(0, (uint)(most - length) / 4) * 4, length);
            }
        }

        /// <summary>Submits some of what was recorded, in any order. If there is something wrong with any of it, nothing happens at all.</summary>
        private void Submit()
        {
            Recorded[] submitted = [.. _recorded.OrderBy(_ => _random.Next()).Take(_random.Next(4))];
            ulong before = _gpu.SubmittedSerial;
            _device.Queue.Submit([.. submitted.Select(static recorded => recorded.Commands)]);
            _recorded.RemoveAll(submitted.Contains);
            bool isRefused = IsRefused(submitted.All(static recorded => recorded.Uses.TrueForAll(static thing => thing.IsAvailable)));
            Check.Equal(before + (isRefused ? 0ul : 1ul), _gpu.SubmittedSerial, "Submissions");
            if (isRefused)
                return;

            foreach (Recorded recorded in submitted)
                recorded.Effects.ForEach(static effect => effect());
        }

        /// <summary>Goes on with the map of a buffer: asks for one, or uses it once it is there. Sometimes it is given up before.</summary>
        private void Map(BufferModel buffer)
        {
            bool isForWriting = buffer.Buffer.Usage.HasFlag(GpuBufferUsage.MapWrite);
            if (!isForWriting && !buffer.Buffer.Usage.HasFlag(GpuBufferUsage.MapRead))
                return;

            if (buffer.Map is null)
            {
                int start = (int)Pick(0, (uint)buffer.Bytes.Length / 8) * 8, length = (int)Pick(0, (uint)(buffer.Bytes.Length - start) / 4) * 4;
                buffer.Part = (start, start + length);
                buffer.Map = buffer.Buffer.MapAsync(isForWriting ? GpuMapMode.Write : GpuMapMode.Read, (ulong)start, (ulong)length);
            }
            else if (buffer.Map.IsCompleted)
            {
                Check.True(buffer.Map.IsCompletedSuccessfully, "It is mapped.");
                UseMap(buffer, isForWriting);
            }
            else if (_random.Next(4) == 0)
            {
                buffer.Buffer.Unmap();
                buffer.Map = null;
            }
        }

        private void UseMap(BufferModel buffer, bool isForWriting)
        {
            (int start, int end) = buffer.Part;
            int position = start + (int)Pick(0, (uint)(end - start) / 8) * 8, length = (int)Pick(0, (uint)(end - position) / 4) * 4;
            Memory<byte> bytes = buffer.Buffer.GetMappedRange((ulong)position, (ulong)length);
            AssertBytes(buffer.Bytes.AsSpan(position, length), bytes.Span, "What is mapped");
            if (isForWriting)
            {
                _random.NextBytes(bytes.Span);
                bytes.Span.CopyTo(buffer.Bytes.AsSpan(position));
            }

            buffer.Buffer.Unmap();
            buffer.Map = null;
        }

        /// <summary>Has everything read back in the ways that there are for an application, and compares it with the models.</summary>
        private void CompareAll()
        {
            foreach (BufferModel buffer in _buffers)
            {
                buffer.Buffer.Unmap();
                buffer.Map = null;
                int length = buffer.Bytes.Length / 4 * 4;
                GpuBuffer result = buffer.Buffer;
                if (!buffer.Buffer.Usage.HasFlag(GpuBufferUsage.MapRead))
                    result = Copy(length, (encoder, result) => encoder.CopyBufferToBuffer(buffer.Buffer, result, (ulong)length));
                AssertBytes(buffer.Bytes.AsSpan(0, length), Read(result, length), "What is in a buffer in the end");
            }

            foreach (TextureModel texture in _textures)
            {
                foreach (((GpuTextureAspect part, uint level), byte[] expected) in texture.Bytes)
                {
                    if (!(texture.Texture.Info.GetPart(part) ?? texture.Texture.Info.OnlyPart).CanCopyToBuffer)
                        continue;

                    GpuExtent3D count = texture.Count(level);
                    Blocks tight = texture.Layout(part, level), layout = tight with { BytesPerRow = (tight.BytesPerRow + 255) / 256 * 256 };
                    int length = ((int)layout.GetLength(count) + 3) / 4 * 4;
                    GpuBuffer result = Copy(length, (encoder, result) => encoder.CopyTextureToBuffer(new(texture.Texture, level, default, part), new(result, 0, layout.BytesPerRow, layout.RowsPerImage), texture.ToTexels(count)));

                    // Between the rows there are zeros, because nobody has written anything there.
                    var wanted = new byte[length];
                    Blocks.Copy(expected, tight, wanted, layout, count);
                    AssertBytes(wanted, Read(result, length), $"What is in the {part} of mip level {level} of a texture with the format {texture.Texture.Format} in the end");
                }
            }

            GpuBuffer Copy(int length, Action<GpuCommandEncoder, GpuBuffer> record)
            {
                GpuBuffer result = _device.CreateBuffer(new GpuBufferDescriptor { Size = (ulong)length, Usage = GpuBufferUsage.MapRead | GpuBufferUsage.CopyDst });
                GpuCommandEncoder encoder = _device.CreateCommandEncoder();
                record(encoder, result);
                _device.Queue.Submit(encoder.Finish());
                return result;
            }

            ReadOnlySpan<byte> Read(GpuBuffer result, int length)
            {
                Task map = result.MapAsync(GpuMapMode.Read, 0, (ulong)length);
                _gpu.Finish();
                while (!map.IsCompleted)
                    _host.RunNext();
                return result.GetMappedRange(0, (ulong)length).Span;
            }
        }

        private static void AssertBytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string what)
        {
            int same = expected.CommonPrefixLength(actual);
            Check.True(
                same == expected.Length && same == actual.Length,
                $"{what}. Of {expected.Length} bytes, number {same} is {(same < actual.Length ? actual[same] : null)} and has to be {(same < expected.Length ? expected[same] : null)}.");
        }
    }
}
