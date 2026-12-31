using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuTextureAspect;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.GpuTextureUsage;
using static Broiler.Graphics.WebGpu.Tests.Setup;
using Dimension = Broiler.Graphics.WebGpu.GpuTextureDimension;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Copies from and to textures: which ones there can be, and what the backend gets to see of them.</summary>
internal static class TexelCopyTests
{
    private const GpuTextureUsage AnyCopy = CopySrc | CopyDst;

    /// <summary>It makes a texture invalid that has nothing else wrong with it.</summary>
    private const GpuTextureUsage NoSuchUsage = (GpuTextureUsage)0x40;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a backend gets boxes of texels, and a layout with nothing left out", BoxesAndLayoutsAreComplete));
        tests.Add(("each rule for copies between buffers and textures can be broken alone, also when the queue writes texels, and what comes nearest to that is right", BufferCopiesFollowTheRules));
        tests.Add(("each rule for copies between textures can be broken alone, and what comes nearest to that is right", TextureCopiesFollowTheRules));
        tests.Add(("depth and stencil are copied from and to buffers as far as their formats allow", DepthAndStencilAreCopied));
        tests.Add(("a copy needs a buffer up to the last byte of its last block, and not further", CopyEndsWithItsLastBlock));
        tests.Add(("a texture can be copied into itself where the two parts have nothing in common", PartsMustNotOverlap));
    }

    /// <summary>A copy between a buffer and a texture. It is right, but for what is said about it: all of a small texture, and a buffer with more than enough room.</summary>
    private sealed record Copy
    {
        public GpuTextureDescriptor Texture { get; init; } = TextureTests.Describe(usage: AnyCopy);

        public ulong BufferSize { get; init; } = 65536;

        public ulong Offset { get; init; }

        public uint? BytesPerRow { get; init; } = 256;

        public uint? RowsPerImage { get; init; } = 16;

        public uint Level { get; init; }

        public GpuOrigin3D Origin { get; init; }

        public GpuTextureAspect Aspect { get; init; } = All;

        public GpuExtent3D Size { get; init; } = new(16, 16);

        /// <summary>Records it, with things made for that.</summary>
        public void Record(GpuCommandEncoder encoder, bool isToBuffer) =>
            Record(encoder, isToBuffer, CreateBuffer(encoder.Device, "b", isToBuffer ? GpuBufferUsage.CopyDst : GpuBufferUsage.CopySrc), encoder.Device.CreateTexture(Texture));

        public void Record(GpuCommandEncoder encoder, bool isToBuffer, GpuBuffer buffer, GpuTexture texture)
        {
            var inBuffer = new GpuTexelCopyBufferInfo(buffer, Offset, BytesPerRow, RowsPerImage);
            var inTexture = new GpuTexelCopyTextureInfo(texture, Level, Origin, Aspect);
            if (isToBuffer)
                encoder.CopyTextureToBuffer(inTexture, inBuffer, Size);
            else
                encoder.CopyBufferToTexture(inBuffer, inTexture, Size);
        }

        /// <summary>Has the queue write the texels, from memory that is as large as the buffer would be.</summary>
        /// <returns>What the device says of that.</returns>
        public string? Write(GpuDevice device)
        {
            GpuTexture texture = device.CreateTexture(Texture);
            return ErrorOf(device, () => device.Queue.WriteTexture(new(texture, Level, Origin, Aspect), new byte[BufferSize], new(Offset, BytesPerRow, RowsPerImage), Size));
        }

        public GpuBuffer CreateBuffer(GpuDevice device, string label, GpuBufferUsage usage) => device.CreateBuffer(new GpuBufferDescriptor { Label = label, Size = BufferSize, Usage = usage });
    }

    /// <summary>What the device says of commands once the encoder is finished. If they are right, a backend carries them out.</summary>
    private static string? Play(GpuDevice device, FakeDevice backend, Action<GpuCommandEncoder> record)
    {
        GpuCommandBuffer? commands = null;
        string? error = ErrorOf(device, () =>
        {
            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            record(encoder);
            commands = encoder.Finish();
        });
        Check.Equal(error is null, commands!.IsValid, "Whether the command buffer is valid");
        if (error is null)
            device.Queue.Submit(commands);
        backend.Finish(backend.Submitted);
        return error;
    }

    /// <summary>What the device says if the first command is wrong.</summary>
    private static string Refuse(string command, string problem) =>
        $"The command buffer without a label could not be created. Command 1 of the command encoder without a label, {command}, is wrong. {problem}";

    private static void BoxesAndLayoutsAreComplete()
    {
        const GpuFeatures Features = GpuFeatures.Depth32FloatStencil8 | GpuFeatures.TextureCompressionBc | GpuFeatures.TextureCompressionAstc | GpuFeatures.TextureCompressionUnaligned;
        var (instance, device, backend) = OpenDevice(Features);
        using (instance)
        {
            var layers = new Copy { Texture = TextureTests.Describe(64, 32, 6, usage: AnyCopy, levels: 3), Size = new(8, 4, 3), Level = 1, Origin = new(4, 8, 2), Offset = 12, BytesPerRow = 512, RowsPerImage = 7 };
            var line = new Copy { Texture = TextureTests.Describe(100, 1, 1, Dimension.D1, usage: AnyCopy), Size = new(7), Origin = new(5), BytesPerRow = null, RowsPerImage = null };
            var blocks = new Copy { Texture = TextureTests.Describe(32, 32, format: Bc1RgbaUnorm, usage: AnyCopy), Size = new(8, 12), Origin = new(4, 16), RowsPerImage = null };
            foreach ((Copy copy, string layout, string box) in new (Copy, string, string)[]
            {
                // What is said is passed on. Layers and slices are not the same to a backend.
                (new Copy(), "at 0, 256 a row, 16 rows an image", "level 0, layer 0, (0, 0, 0), 16 x 16 x 1"),
                (layers, "at 12, 512 a row, 7 rows an image", "level 1, layers 2 to 4, (4, 8, 0), 8 x 4 x 1"),
                (layers with { Texture = TextureTests.Describe(64, 32, 12, Dimension.D3, usage: AnyCopy, levels: 3) }, "at 12, 512 a row, 7 rows an image", "level 1, layer 0, (4, 8, 2), 8 x 4 x 3"),

                // What is left out is the least that fits. Rows are rows of blocks.
                (line, "at 0, 256 a row, 1 rows an image", "level 0, layer 0, (5, 0, 0), 7 x 1 x 1"),
                (line with { Texture = TextureTests.Describe(100, 1, 1, Dimension.D1, usage: AnyCopy, format: Rgba32Float), Size = new(17) }, "at 0, 512 a row, 1 rows an image", "level 0, layer 0, (5, 0, 0), 17 x 1 x 1"),
                (line with { Texture = TextureTests.Describe(100, 1, 1, Dimension.D1, usage: AnyCopy, format: Rgba32Float), Size = new(16) }, "at 0, 256 a row, 1 rows an image", "level 0, layer 0, (5, 0, 0), 16 x 1 x 1"),
                (blocks, "at 0, 256 a row, 3 rows an image", "level 0, layer 0, (4, 16, 0), 8 x 12 x 1"),
                (new Copy { Texture = TextureTests.Describe(132, 4, format: Bc1RgbaUnorm, usage: AnyCopy), Size = new(128, 4), BytesPerRow = null, RowsPerImage = null }, "at 0, 256 a row, 1 rows an image", "level 0, layer 0, (0, 0, 0), 128 x 4 x 1"),
                (new Copy { Texture = TextureTests.Describe(132, 4, format: Bc1RgbaUnorm, usage: AnyCopy), Size = new(132, 4), BytesPerRow = null, RowsPerImage = null }, "at 0, 512 a row, 1 rows an image", "level 0, layer 0, (0, 0, 0), 132 x 4 x 1"),
                (new Copy { Texture = TextureTests.Describe(40, 30, format: Astc10x5Unorm, usage: AnyCopy), Size = new(20, 15), RowsPerImage = null }, "at 0, 256 a row, 3 rows an image", "level 0, layer 0, (0, 0, 0), 20 x 15 x 1"),

                // So is what has no meaning, because there is no second row or no second image. A backend might stumble over it.
                (line with { BytesPerRow = uint.MaxValue - 255, RowsPerImage = uint.MaxValue }, "at 0, 256 a row, 1 rows an image", "level 0, layer 0, (5, 0, 0), 7 x 1 x 1"),
                (new Copy { BytesPerRow = 1024, RowsPerImage = uint.MaxValue }, "at 0, 1024 a row, 16 rows an image", "level 0, layer 0, (0, 0, 0), 16 x 16 x 1"),
                (layers with { Size = new(8, 1, 3) }, "at 12, 512 a row, 7 rows an image", "level 1, layers 2 to 4, (4, 8, 0), 8 x 1 x 1"),

                // Blocks at the edge of a small level are whole, even though one does not see all of them.
                (new Copy { Texture = TextureTests.Describe(16, 16, format: Bc1RgbaUnorm, usage: AnyCopy, levels: 5), Level = 4, Size = new(4, 4), RowsPerImage = null }, "at 0, 256 a row, 1 rows an image", "level 4, layer 0, (0, 0, 0), 4 x 4 x 1"),
                (new Copy { Texture = TextureTests.Describe(10, 7, format: Bc1RgbaUnorm, usage: AnyCopy), Size = new(12, 8), RowsPerImage = null }, "at 0, 256 a row, 2 rows an image", "level 0, layer 0, (0, 0, 0), 12 x 8 x 1"),

                // Depth and stencil are named only where there are both.
                (new Copy { Texture = TextureTests.Describe(format: Depth32FloatStencil8, usage: AnyCopy), Aspect = StencilOnly }, "at 0, 256 a row, 16 rows an image", "level 0, layer 0, StencilOnly, (0, 0, 0), 16 x 16 x 1"),
                (new Copy { Texture = TextureTests.Describe(100, 1, format: Depth32FloatStencil8, usage: AnyCopy), Aspect = StencilOnly, Size = new(100), BytesPerRow = null, RowsPerImage = null }, "at 0, 256 a row, 1 rows an image", "level 0, layer 0, StencilOnly, (0, 0, 0), 100 x 1 x 1"),
                (new Copy { Texture = TextureTests.Describe(format: Stencil8, usage: AnyCopy), Aspect = StencilOnly }, "at 0, 256 a row, 16 rows an image", "level 0, layer 0, (0, 0, 0), 16 x 16 x 1"),
                (new Copy { Texture = TextureTests.Describe(format: Depth16Unorm, usage: AnyCopy), Aspect = DepthOnly }, "at 0, 256 a row, 16 rows an image", "level 0, layer 0, (0, 0, 0), 16 x 16 x 1"),
            })
            {
                Check.Equal($"CopyBufferToTexture(\"b\", {layout}, \"t\", {box})", Dump(encoder => copy.Record(encoder, isToBuffer: false)), "What a backend gets of a copy from a buffer");
                Check.Equal($"CopyTextureToBuffer(\"t\", {box}, \"b\", {layout})", Dump(encoder => copy.Record(encoder, isToBuffer: true)), "What it gets of the way back");
            }

            // A buffer has room for depth alone as well, if that can be copied into one.
            Check.Equal(
                "CopyTextureToBuffer(\"t\", level 0, layer 0, DepthOnly, (0, 0, 0), 16 x 16 x 1, \"b\", at 0, 256 a row, 16 rows an image)",
                Dump(static encoder => new Copy { Texture = TextureTests.Describe(format: Depth32FloatStencil8, usage: AnyCopy), Aspect = DepthOnly }.Record(encoder, isToBuffer: true)),
                "What it gets of depth");

            // Layers can become slices. The size of the copy is the same on both sides.
            GpuTexture flat = device.CreateTexture(TextureTests.Describe(64, 32, 6, usage: AnyCopy, levels: 3)), deep = device.CreateTexture(TextureTests.Describe(64, 32, 12, Dimension.D3, usage: AnyCopy, levels: 3));
            Check.Equal(
                "CopyTextureToTexture(\"t\", level 1, layers 2 to 4, (4, 8, 0), 8 x 3 x 1, \"t\" #1, level 2, layer 0, (1, 5, 0), 8 x 3 x 3)",
                Dump(encoder => encoder.CopyTextureToTexture(new(flat, 1, new(4, 8, 2)), new(deep, 2, new(1, 5)), new(8, 3, 3))),
                "What it gets of a copy between textures");
            GpuTexture both = device.CreateTexture(TextureTests.Describe(16, 16, 3, format: Depth32FloatStencil8, usage: AnyCopy));
            Check.Equal(
                "CopyTextureToTexture(\"t\", level 0, layer 0, (0, 0, 0), 16 x 16 x 1, \"t\", level 0, layer 2, (0, 0, 0), 16 x 16 x 1)",
                Dump(encoder => encoder.CopyTextureToTexture(new(both), new(both, 0, new(0, 0, 2)), new(16, 16))),
                "What it gets of depth and stencil together");

            // An empty copy is none, whichever way it is empty.
            foreach (GpuExtent3D nothing in (GpuExtent3D[])[new(0, 16, 1), new(16, 0, 1), new(16, 16, 0)])
            {
                Check.Equal("", Dump(encoder => new Copy { Size = nothing }.Record(encoder, isToBuffer: false)), $"What it gets of {nothing} from a buffer");
                Check.Equal("", Dump(encoder => new Copy { Size = nothing }.Record(encoder, isToBuffer: true)), $"What it gets of {nothing} to a buffer");
                Check.Equal("", Dump(encoder => encoder.CopyTextureToTexture(new(flat), new(deep), nothing)), $"What it gets of {nothing} between textures");
            }

            string Dump(Action<GpuCommandEncoder> record)
            {
                string dump = "";
                Check.Equal(null, Play(device, backend, encoder =>
                {
                    record(encoder);

                    // The encoder gives its commands away only when it is finished, so this looks at a second one.
                    GpuCommandEncoder second = device.CreateCommandEncoder();
                    record(second);
                    dump = second.Finish().Commands!.Dump();
                }), "What the device says");
                return string.Join('\n', dump.Split('\n').Where(static line => line.StartsWith("Copy", StringComparison.Ordinal)));
            }
        }

        AssertClean(backend);
    }

    /// <summary>A rule for copies between buffers and textures.</summary>
    /// <param name="Problem">What the device says of a copy that breaks it. There, {0} is the side of the texture, and {1} that of the buffer.</param>
    /// <param name="Wrong">A copy that breaks this rule and no other, from the buffer as well as to it.</param>
    /// <param name="Right">One that differs only a little, and is right both ways.</param>
    /// <param name="IsOnlyForBuffers">Whether the queue does not have it, because the texels come from memory of the application there.</param>
    private sealed record CopyRule(string Problem, Copy Wrong, Copy Right, bool IsOnlyForBuffers = false);

    private static void BufferCopiesFollowTheRules()
    {
        static GpuTextureDescriptor Texture(uint width = 16, uint height = 16, uint depth = 1, Dimension dimension = Dimension.D2, GpuTextureFormat format = Rgba8Unorm, uint levels = 1, uint samples = 1) =>
            TextureTests.Describe(width, height, depth, dimension, format, samples > 1 ? AnyCopy | RenderAttachment : AnyCopy, levels, samples);

        const uint AlmostAll = uint.MaxValue - 7;
        var plain = new Copy();
        Copy levels = plain with { Texture = Texture(levels: 2), Size = new(4, 4) };
        Copy layers = plain with { Texture = Texture(depth: 3), Size = new(16, 16, 2) }, slices = plain with { Texture = Texture(16, 16, 8, Dimension.D3, levels: 2), Level = 1, Size = new(8, 8, 2) };
        Copy blocks = plain with { Texture = Texture(format: Bc1RgbaUnorm, levels: 5), Size = new(4, 4) }, wide = plain with { Texture = Texture(40, 30, format: Astc10x5Unorm), Size = new(10, 5) };
        Copy depth = plain with { Texture = Texture(format: Depth16Unorm) }, stencil = plain with { Texture = Texture(format: Depth24PlusStencil8), Aspect = StencilOnly };
        Copy row = plain with { Size = new(16, 1) }, columns = plain with { Texture = Texture(128) }, many = plain with { Texture = Texture(depth: 5), Size = new(16, 1, 5) };
        CopyRule[] rules =
        [
            // Where the texels are in the texture.
            new("The {0} is in mip level 2, and the texture \"t\" has only 2, counted from 0.", levels with { Level = 2 }, levels with { Level = 1 }),
            new("The {0} is StencilOnly, which the format Rgba8Unorm does not have.", plain with { Aspect = StencilOnly }, plain),
            new("The {0} is DepthOnly, which the format Rgba8Unorm does not have.", plain with { Aspect = DepthOnly }, plain),
            new("The {0} is StencilOnly, which the format Depth16Unorm does not have.", depth with { Aspect = StencilOnly, BytesPerRow = 256 }, depth with { Aspect = DepthOnly }),
            new("The {0} begins at (2, 0) in the texture \"t\", and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Origin = new(2) }, blocks with { Origin = new(4) }),
            new("The {0} begins at (0, 2) in the texture \"t\", and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Origin = new(0, 2) }, blocks with { Origin = new(0, 4) }),
            new("The {0} begins at (5, 0) in the texture \"t\", and that has to be a multiple of 10x5, which is a block of the format Astc10x5Unorm.", wide with { Origin = new(5) }, wide with { Origin = new(0, 5) }),
            new("The size is 2x4, and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Size = new(2, 4) }, blocks with { Size = new(8, 4) }),
            new("The size is 4x2, and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Size = new(4, 2) }, blocks with { Size = new(4, 8) }),
            new("The size is 5x10, and that has to be a multiple of 10x5, which is a block of the format Astc10x5Unorm.", wide with { Size = new(5, 10) }, wide with { Size = new(10, 10) }),
            new("The {0} has 8x16x1 texels from (9, 0, 0) on, and mip level 0 of the texture \"t\" has 16x16x1.", plain with { Origin = new(9), Size = new(8, 16) }, plain with { Origin = new(8), Size = new(8, 16) }),
            new("The {0} has 16x8x1 texels from (0, 9, 0) on, and mip level 0 of the texture \"t\" has 16x16x1.", plain with { Origin = new(0, 9), Size = new(16, 8) }, plain with { Origin = new(0, 8), Size = new(16, 8) }),
            new("The {0} has 16x16x2 texels from (0, 0, 2) on, and mip level 0 of the texture \"t\" has 16x16x3.", layers with { Origin = new(0, 0, 2) }, layers with { Origin = new(0, 0, 1) }),
            new("The {0} has 8x8x2 texels from (0, 0, 3) on, and mip level 1 of the texture \"t\" has 8x8x4.", slices with { Origin = new(0, 0, 3) }, slices with { Origin = new(0, 0, 2) }),
            new("The {0} has 16x16x1 texels from (0, 0, 0) on, and mip level 1 of the texture \"t\" has 8x8x1.", levels with { Level = 1, Size = new(16, 16) }, levels with { Level = 1, Size = new(8, 8) }),
            new("The {0} has 16x2x1 texels from (0, 0, 0) on, and mip level 0 of the texture \"t\" has 16x1x1.", plain with { Texture = Texture(16, 1, 1, Dimension.D1), Size = new(16, 2) }, plain with { Texture = Texture(16, 1, 1, Dimension.D1), Size = new(16, 1) }),
            new("The {0} has 8x4x1 texels from (0, 0, 0) on, and mip level 3 of the texture \"t\" has 4x4x1.", blocks with { Level = 3, Size = new(8, 4) }, blocks with { Level = 3, Size = new(4, 4) }),
            new($"The {{0}} has 8x16x1 texels from ({AlmostAll}, 0, 0) on, and mip level 0 of the texture \"t\" has 16x16x1.", plain with { Origin = new(AlmostAll), Size = new(8, 16) }, plain with { Size = new(8, 16) }),
            new($"The {{0}} has 16x8x1 texels from (0, {AlmostAll}, 0) on, and mip level 0 of the texture \"t\" has 16x16x1.", plain with { Origin = new(0, AlmostAll), Size = new(16, 8) }, plain with { Size = new(16, 8) }),
            new($"The {{0}} has 0x0x8 texels from (0, 0, {AlmostAll}) on, and mip level 0 of the texture \"t\" has 16x16x3.", layers with { Origin = new(0, 0, AlmostAll), Size = new(0, 0, 8) }, layers with { Origin = new(0, 0, 3), Size = new(0, 0, 0) }),

            // Depth and stencil are copied as a whole. But any of the layers will do.
            new("The size is 8x16, and mip level 0 of the texture \"t\" has 16x16. With the format Depth16Unorm, only all of this can be copied.", depth with { Size = new(8, 16) }, depth),
            new("The size is 16x8, and mip level 0 of the texture \"t\" has 16x16. With the format Depth16Unorm, only all of this can be copied.", depth with { Size = new(16, 8) }, depth),
            new("The size is 8x8, and mip level 0 of the texture \"t\" has 16x16. With the format Depth16Unorm, only all of this can be copied.", depth with { Texture = Texture(depth: 4, format: Depth16Unorm, levels: 2), Origin = new(0, 0, 1), Size = new(8, 8, 2) }, depth with { Texture = Texture(depth: 4, format: Depth16Unorm, levels: 2), Origin = new(0, 0, 1), Size = new(8, 8, 2), Level = 1 }),
            new("The texture \"t\" has 4 samples of each texel, and these cannot be copied from or to a buffer.", plain with { Texture = Texture(samples: 4) }, plain),
            new("The format Depth24PlusStencil8 has both depth and stencil, and only one of them can be copied from or to a buffer at a time.", stencil with { Aspect = All }, stencil),
            new("The format Depth32FloatStencil8 has both depth and stencil, and only one of them can be copied from or to a buffer at a time.", stencil with { Texture = Texture(format: Depth32FloatStencil8), Aspect = All }, stencil with { Texture = Texture(format: Depth32FloatStencil8) }),

            // Where they are in the buffer.
            new("The texels begin at byte 2 of the buffer \"b\", and for the format Rgba8Unorm that has to be a multiple of 4.", plain with { Offset = 2 }, plain with { Offset = 4 }, IsOnlyForBuffers: true),
            new("The texels begin at byte 4 of the buffer \"b\", and for the format Bc1RgbaUnorm that has to be a multiple of 8.", blocks with { Offset = 4 }, blocks with { Offset = 8 }, IsOnlyForBuffers: true),
            new("The texels begin at byte 1 of the buffer \"b\", and for the format R16Uint that has to be a multiple of 2.", plain with { Texture = Texture(format: R16Uint), Offset = 1 }, plain with { Texture = Texture(format: R8Unorm), Offset = 1 }, IsOnlyForBuffers: true),
            new("The texels begin at byte 2 of the buffer \"b\", and for the format Depth16Unorm that has to be a multiple of 4.", depth with { Offset = 2 }, depth with { Offset = 4 }, IsOnlyForBuffers: true),
            new("The texels begin at byte 2 of the buffer \"b\", and for the format Depth24PlusStencil8 that has to be a multiple of 4.", stencil with { Offset = 2 }, stencil with { Offset = 4 }, IsOnlyForBuffers: true),
            new("BytesPerRow is 128, and it has to be a multiple of 256.", plain with { BytesPerRow = 128 }, plain with { BytesPerRow = 256 }, IsOnlyForBuffers: true),
            new("BytesPerRow is 384, and it has to be a multiple of 256.", plain with { BytesPerRow = 384 }, plain with { BytesPerRow = 512 }, IsOnlyForBuffers: true),
            new("BytesPerRow is 255, and it has to be a multiple of 256.", row with { BytesPerRow = 255 }, row with { BytesPerRow = null }, IsOnlyForBuffers: true),
            new("There is more than one row of blocks, so BytesPerRow is needed.", plain with { BytesPerRow = null, Size = new(16, 2) }, plain with { BytesPerRow = null, Size = new(16, 1) }),
            new("There is more than one row of blocks, so BytesPerRow is needed.", layers with { BytesPerRow = null, Size = new(16, 1, 2) }, layers with { BytesPerRow = null, Size = new(16, 1, 1) }),
            new("There is more than one row of blocks, so BytesPerRow is needed.", blocks with { BytesPerRow = null, Size = new(4, 8) }, blocks with { BytesPerRow = null, Size = new(4, 4) }),
            new("There is more than one image, so RowsPerImage is needed.", layers with { RowsPerImage = null }, layers with { RowsPerImage = null, Size = new(16, 16, 1) }),
            new("BytesPerRow is 256, and a row of what is copied has 512 bytes.", columns with { Size = new(128, 16) }, columns with { Size = new(128, 16), BytesPerRow = 512 }),
            new("BytesPerRow is 0, and a row of what is copied has 4 bytes.", row with { BytesPerRow = 0, Size = new(1, 1) }, row with { BytesPerRow = 0, Size = new(0, 1) }),
            new("BytesPerRow is 256, and a row of what is copied has 260 bytes.", columns with { Size = new(65, 1) }, columns with { Size = new(64, 1) }),
            new("RowsPerImage is 15, and what is copied has 16 rows of blocks.", plain with { RowsPerImage = 15 }, plain with { RowsPerImage = 16 }),
            new("RowsPerImage is 3, and what is copied has 4 rows of blocks.", blocks with { RowsPerImage = 3, Size = new(16, 16) }, blocks with { RowsPerImage = 4, Size = new(16, 16) }),

            // How much of the buffer they take. The last row and the last image are not filled up.
            new("The texels reach up to byte 3904 of the buffer \"b\", and that has 3903.", plain with { BufferSize = 3903 }, plain with { BufferSize = 3904 }),
            new("The texels reach up to byte 3908 of the buffer \"b\", and that has 3904.", plain with { BufferSize = 3904, Offset = 4 }, plain with { BufferSize = 3908, Offset = 4 }),
            new("The texels reach up to byte 9024 of the buffer \"b\", and that has 9023.", layers with { RowsPerImage = 20, BufferSize = 9023 }, layers with { RowsPerImage = 20, BufferSize = 9024 }),
            new("The texels reach up to byte 800 of the buffer \"b\", and that has 799.", blocks with { Size = new(16, 16), BufferSize = 799 }, blocks with { Size = new(16, 16), BufferSize = 800 }),
            new("The texels reach up to byte 64 of the buffer \"b\", and that has 63.", row with { BytesPerRow = null, BufferSize = 63 }, row with { BytesPerRow = null, BufferSize = 64 }),

            // Four images with 2^62 bytes each: in 64 bits, that would be nothing.
            new("The texels reach up to byte 18446744073709551680 of the buffer \"b\", and that has 65536.", many with { BytesPerRow = 1u << 31, RowsPerImage = 1u << 31 }, many with { RowsPerImage = 63 }),

            // Without columns, there are still rows, and without rows still images. Only without images is there nothing but the place where they would begin.
            new("The texels reach up to byte 3840 of the buffer \"b\", and that has 3839.", plain with { Size = new(0, 16), BufferSize = 3839 }, plain with { Size = new(0, 16), BufferSize = 3840 }),
            new("The texels reach up to byte 4096 of the buffer \"b\", and that has 4095.", layers with { Size = new(16, 0, 2), BufferSize = 4095 }, layers with { Size = new(16, 0, 2), BufferSize = 4096 }),
            new("The texels reach up to byte 8 of the buffer \"b\", and that has 4.", plain with { Size = new(16, 16, 0), Offset = 8, BufferSize = 4 }, plain with { Size = new(16, 16, 0), Offset = 4, BufferSize = 4 }),
        ];

        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureCompressionBc | GpuFeatures.TextureCompressionAstc | GpuFeatures.Depth32FloatStencil8);
        var (elsewhere, other, otherBackend) = OpenDevice();
        using (instance)
        using (elsewhere)
        {
            foreach ((string problem, Copy wrong, Copy right, bool isOnlyForBuffers) in rules)
            {
                Check.Equal(
                    Refuse("CopyBufferToTexture", string.Format(null, problem, "destination", "source")), Play(device, backend, encoder => wrong.Record(encoder, isToBuffer: false)), "What the device says of a copy from a buffer");
                Check.Equal(
                    Refuse("CopyTextureToBuffer", string.Format(null, problem, "source", "destination")), Play(device, backend, encoder => wrong.Record(encoder, isToBuffer: true)), "What it says of the way back");
                Check.Equal(null, Play(device, backend, encoder => right.Record(encoder, isToBuffer: false)), $"What is wrong with the counterpart to \"{problem}\", from a buffer");
                Check.Equal(null, Play(device, backend, encoder => right.Record(encoder, isToBuffer: true)), $"What is wrong with the counterpart to \"{problem}\", to a buffer");
                Check.Equal(
                    isOnlyForBuffers ? null : $"The data could not be written into the texture \"t\". {string.Format(null, problem, "destination", "source").Replace("buffer \"b\"", "data", StringComparison.Ordinal)}",
                    wrong.Write(device),
                    "What it says when the queue is to write the texels");
                Check.Equal(null, right.Write(device), $"What is wrong with the counterpart to \"{problem}\", for the queue");
            }

            // The rules on the things themselves.
            foreach (bool isToBuffer in (bool[])[false, true])
            {
                (string command, string inTexture, string inBuffer) = isToBuffer ? ("CopyTextureToBuffer", "source", "destination") : ("CopyBufferToTexture", "destination", "source");
                (GpuTextureUsage neededOfTexture, GpuTextureUsage otherOfTexture) = isToBuffer ? (CopySrc, CopyDst) : (CopyDst, CopySrc);
                (GpuBufferUsage neededOfBuffer, GpuBufferUsage otherOfBuffer) = isToBuffer ? (GpuBufferUsage.CopyDst, GpuBufferUsage.CopySrc) : (GpuBufferUsage.CopySrc, GpuBufferUsage.CopyDst);
                GpuBuffer buffer = plain.CreateBuffer(device, "b", neededOfBuffer), brokenBuffer = null!;
                GpuTexture texture = device.CreateTexture(TextureTests.Describe(usage: neededOfTexture)), brokenTexture = null!;
                Check.True(ErrorOf(device, () => brokenBuffer = plain.CreateBuffer(device, "b", neededOfBuffer | GpuBufferUsage.MapRead | GpuBufferUsage.MapWrite)) is not null, "There is no such buffer.");
                Check.True(ErrorOf(device, () => brokenTexture = device.CreateTexture(TextureTests.Describe(usage: AnyCopy | NoSuchUsage))) is not null, "There is no such texture.");
                foreach ((string? problem, GpuBuffer thisBuffer, GpuTexture thisTexture) in new (string?, GpuBuffer, GpuTexture)[]
                {
                    (null, buffer, texture),
                    ($"The buffer \"b\" is invalid. It is to be the {inBuffer}.", brokenBuffer, texture),
                    ($"The buffer \"b\" belongs to another device. It is to be the {inBuffer}.", plain.CreateBuffer(other, "b", neededOfBuffer), texture),
                    ($"The {inBuffer} needs the usage {neededOfBuffer}, and the buffer \"b\" has {otherOfBuffer}.", plain.CreateBuffer(device, "b", otherOfBuffer), texture),
                    ($"The texture \"t\" is invalid. It is to be the {inTexture}.", buffer, brokenTexture),
                    ($"The texture \"t\" belongs to another device. It is to be the {inTexture}.", buffer, other.CreateTexture(TextureTests.Describe(usage: neededOfTexture))),
                    ($"The {inTexture} needs the usage {neededOfTexture}, and the texture \"t\" has {otherOfTexture}.", buffer, device.CreateTexture(TextureTests.Describe(usage: otherOfTexture))),
                })
                {
                    Check.Equal(problem is null ? null : Refuse(command, problem), Play(device, backend, encoder => plain.Record(encoder, isToBuffer, thisBuffer, thisTexture)), "What the device says of such things");
                }
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    /// <summary>A rule for copies between textures.</summary>
    /// <param name="Problem">What the device says of a copy that breaks it.</param>
    /// <param name="Wrong">A copy that breaks this rule and no other.</param>
    /// <param name="Right">One that differs only a little, and is right.</param>
    private sealed record TextureCopyRule(string Problem, TextureCopy Wrong, TextureCopy Right);

    /// <summary>A copy between two textures. It is right, but for what is said about it: all of a small one into another one like it.</summary>
    private sealed record TextureCopy
    {
        public GpuTextureDescriptor From { get; init; } = Describe("from");

        public GpuTextureDescriptor To { get; init; } = Describe("to");

        public (uint Level, GpuOrigin3D Origin, GpuTextureAspect Aspect) Source { get; init; }

        public (uint Level, GpuOrigin3D Origin, GpuTextureAspect Aspect) Destination { get; init; }

        public GpuExtent3D Size { get; init; } = new(16, 16);

        public static GpuTextureDescriptor Describe(
            string label, uint width = 16, uint height = 16, uint depth = 1, Dimension dimension = Dimension.D2, GpuTextureFormat format = Rgba8Unorm, GpuTextureUsage usage = AnyCopy, uint levels = 1, uint samples = 1) =>
            new() { Label = label, Size = new(width, height, depth), Dimension = dimension, Format = format, Usage = samples > 1 ? usage | RenderAttachment : usage, MipLevelCount = levels, SampleCount = samples };

        public void Record(GpuCommandEncoder encoder) => Record(encoder, encoder.Device.CreateTexture(From), encoder.Device.CreateTexture(To));

        public void Record(GpuCommandEncoder encoder, GpuTexture from, GpuTexture to) => encoder.CopyTextureToTexture(
            new(from, Source.Level, Source.Origin, Source.Aspect), new(to, Destination.Level, Destination.Origin, Destination.Aspect), Size);
    }

    private static void TextureCopiesFollowTheRules()
    {
        // Two textures of the same kind.
        static TextureCopy Pair(GpuTextureFormat format, uint depth = 1, uint levels = 1, uint samples = 1) => new()
        {
            From = TextureCopy.Describe("from", depth: depth, format: format, levels: levels, samples: samples), To = TextureCopy.Describe("to", depth: depth, format: format, levels: levels, samples: samples),
        };

        var plain = new TextureCopy();
        TextureCopy levels = Pair(Rgba8Unorm, levels: 2) with { Size = new(8, 8) }, layers = Pair(Rgba8Unorm, depth: 3) with { Size = new(16, 16, 2) }, blocks = Pair(Bc1RgbaUnorm) with { Size = new(8, 8) };
        TextureCopy depth = Pair(Depth32Float, depth: 3, levels: 2), both = Pair(Depth24PlusStencil8), samples = Pair(Rgba8Unorm, samples: 4);
        TextureCopyRule[] rules =
        [
            new("The source needs the usage CopySrc, and the texture \"from\" has CopyDst.", plain with { From = TextureCopy.Describe("from", usage: CopyDst) }, plain with { From = TextureCopy.Describe("from", usage: CopySrc) }),
            new("The destination needs the usage CopyDst, and the texture \"to\" has CopySrc.", plain with { To = TextureCopy.Describe("to", usage: CopySrc) }, plain with { To = TextureCopy.Describe("to", usage: CopyDst) }),
            new("The source is in mip level 2, and the texture \"from\" has only 2, counted from 0.", levels with { Source = (2, default, All) }, levels with { Source = (1, default, All) }),
            new("The destination is in mip level 2, and the texture \"to\" has only 2, counted from 0.", levels with { Destination = (2, default, All) }, levels with { Destination = (1, default, All) }),
            new("The source is DepthOnly, which the format Rgba8Unorm does not have.", plain with { Source = (0, default, DepthOnly) }, plain),
            new("The destination is StencilOnly, which the format Rgba8Unorm does not have.", plain with { Destination = (0, default, StencilOnly) }, plain),
            new("The source is StencilOnly, which the format Depth32Float does not have.", depth with { Source = (0, default, StencilOnly) }, depth with { Source = (0, default, DepthOnly) }),
            new("The source begins at (2, 0) in the texture \"from\", and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Source = (0, new(2), All) }, blocks with { Source = (0, new(4), All) }),
            new("The destination begins at (0, 6) in the texture \"to\", and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Destination = (0, new(0, 6), All) }, blocks with { Destination = (0, new(0, 8), All) }),
            new("The size is 6x8, and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", blocks with { Size = new(6, 8) }, blocks with { Size = new(4, 8) }),
            new("The source has 16x16x1 texels from (1, 0, 0) on, and mip level 0 of the texture \"from\" has 16x16x1.", plain with { Source = (0, new(1), All) }, plain with { Source = (0, new(1), All), Size = new(15, 16) }),
            new("The destination has 16x16x1 texels from (0, 1, 0) on, and mip level 0 of the texture \"to\" has 16x16x1.", plain with { Destination = (0, new(0, 1), All) }, plain with { Destination = (0, new(0, 1), All), Size = new(16, 15) }),
            new("The source has 16x16x2 texels from (0, 0, 2) on, and mip level 0 of the texture \"from\" has 16x16x3.", layers with { Source = (0, new(0, 0, 2), All) }, layers with { Source = (0, new(0, 0, 1), All) }),
            new("The destination has 16x16x2 texels from (0, 0, 2) on, and mip level 0 of the texture \"to\" has 16x16x3.", layers with { Destination = (0, new(0, 0, 2), All) }, layers with { Destination = (0, new(0, 0, 1), All) }),

            // What can only be copied as a whole has to be that on both sides. But any of the layers will do.
            new("The size is 8x8, and mip level 0 of the texture \"from\" has 16x16. With the format Depth32Float, only all of this can be copied.", depth with { Size = new(8, 8), Destination = (1, default, All) }, depth with { Size = new(8, 8), Source = (1, default, All), Destination = (1, default, All) }),
            new("The size is 8x8, and mip level 0 of the texture \"to\" has 16x16. With the format Depth32Float, only all of this can be copied.", depth with { Size = new(8, 8), Source = (1, default, All) }, depth with { Size = new(16, 16, 2), Source = (0, new(0, 0, 1), All) }),
            new("The size is 8x16, and mip level 0 of the texture \"from\" has 16x16. With 4 samples of each texel, only all of this can be copied.", samples with { Size = new(8, 16) }, samples),
            new("The size is 16x8, and mip level 0 of the texture \"from\" has 16x16. With 4 samples of each texel, only all of this can be copied.", samples with { Size = new(16, 8) }, samples),
            new("The texture \"from\" has 4 samples of each texel, and the texture \"to\" has 1.", samples with { To = plain.To }, samples),
            new("The texture \"from\" has 1 samples of each texel, and the texture \"to\" has 4.", samples with { From = plain.From }, plain),

            new("The texture \"from\" has the format Rgba8Unorm, and the texture \"to\" has Bgra8Unorm. These may differ only in whether they are sRGB.", plain with { To = TextureCopy.Describe("to", format: Bgra8Unorm) }, plain with { To = TextureCopy.Describe("to", format: Rgba8UnormSrgb) }),
            new("The texture \"from\" has the format R32Float, and the texture \"to\" has R32Uint. These may differ only in whether they are sRGB.", plain with { From = TextureCopy.Describe("from", format: R32Float), To = TextureCopy.Describe("to", format: R32Uint) }, plain with { From = TextureCopy.Describe("from", format: Bgra8UnormSrgb), To = TextureCopy.Describe("to", format: Bgra8Unorm) }),
            new("The texture \"from\" has the format Depth32Float, and the texture \"to\" has Depth24Plus. These may differ only in whether they are sRGB.", plain with { From = TextureCopy.Describe("from", format: Depth32Float), To = TextureCopy.Describe("to", format: Depth24Plus) }, Pair(Depth24Plus)),
            new("The format Depth24PlusStencil8 has both depth and stencil, and from texture to texture only both can be copied together.", both with { Source = (0, default, DepthOnly) }, both),
            new("The format Depth24PlusStencil8 has both depth and stencil, and from texture to texture only both can be copied together.", both with { Destination = (0, default, StencilOnly) }, both),

            // Where there is only one of the two, it can be named.
            new("The destination is DepthOnly, which the format Stencil8 does not have.", Pair(Stencil8) with { Destination = (0, default, DepthOnly) }, Pair(Stencil8) with { Destination = (0, default, StencilOnly) }),
        ];

        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureCompressionBc);
        var (elsewhere, other, otherBackend) = OpenDevice();
        using (instance)
        using (elsewhere)
        {
            const string Command = "CopyTextureToTexture";
            foreach ((string problem, TextureCopy wrong, TextureCopy right) in rules)
            {
                Check.Equal(Refuse(Command, problem), Play(device, backend, wrong.Record), "What the device says");
                Check.Equal(null, Play(device, backend, right.Record), $"What is wrong with the counterpart to \"{problem}\"");
            }

            GpuTexture from = device.CreateTexture(plain.From), to = device.CreateTexture(plain.To), broken = null!, foreign = other.CreateTexture(TextureCopy.Describe("foreign"));
            Check.True(ErrorOf(device, () => broken = device.CreateTexture(TextureCopy.Describe("broken", usage: AnyCopy | NoSuchUsage))) is not null, "There is no such texture.");
            foreach ((string? problem, GpuTexture source, GpuTexture destination) in new (string?, GpuTexture, GpuTexture)[]
            {
                (null, from, to),
                ("The texture \"broken\" is invalid. It is to be the source.", broken, to),
                ("The texture \"broken\" is invalid. It is to be the destination.", from, broken),
                ("The texture \"foreign\" belongs to another device. It is to be the source.", foreign, to),
                ("The texture \"foreign\" belongs to another device. It is to be the destination.", from, foreign),
            })
            {
                Check.Equal(problem is null ? null : Refuse(Command, problem), Play(device, backend, encoder => plain.Record(encoder, source, destination)), "What the device says of such things");
            }
        }

        AssertClean(backend);
        AssertClean(otherBackend);
    }

    private static void DepthAndStencilAreCopied()
    {
        // The table of the specification: https://www.w3.org/TR/webgpu/#depth-formats.
        var (instance, device, backend) = OpenDevice(GpuFeatures.Depth32FloatStencil8);
        using (instance)
        {
            foreach ((GpuTextureFormat format, GpuTextureAspect aspect, string toBuffer, string fromBuffer) in new (GpuTextureFormat, GpuTextureAspect, string, string)[]
            {
                (Stencil8, StencilOnly, "", ""),
                (Depth16Unorm, DepthOnly, "", ""),
                (Depth24Plus, DepthOnly, "The depth of the format Depth24Plus cannot be copied to a buffer.", "The depth of the format Depth24Plus cannot be copied from a buffer."),
                (Depth24PlusStencil8, DepthOnly, "The depth of the format Depth24PlusStencil8 cannot be copied to a buffer.", "The depth of the format Depth24PlusStencil8 cannot be copied from a buffer."),
                (Depth24PlusStencil8, StencilOnly, "", ""),
                (Depth32Float, DepthOnly, "", "The depth of the format Depth32Float cannot be copied from a buffer."),
                (Depth32FloatStencil8, DepthOnly, "", "The depth of the format Depth32FloatStencil8 cannot be copied from a buffer."),
                (Depth32FloatStencil8, StencilOnly, "", ""),
            })
            {
                // Where there is only one of the two, it is all there is.
                foreach (GpuTextureAspect name in TextureFormats.Get(format).HasDepthAndStencil ? (GpuTextureAspect[])[aspect] : [aspect, All])
                {
                    var copy = new Copy { Texture = TextureTests.Describe(format: format, usage: AnyCopy), Aspect = name };
                    Check.Equal(toBuffer.Length == 0 ? null : Refuse("CopyTextureToBuffer", toBuffer), Play(device, backend, encoder => copy.Record(encoder, isToBuffer: true)), $"What the device says of {name} of {format} on the way to a buffer");
                    Check.Equal(fromBuffer.Length == 0 ? null : Refuse("CopyBufferToTexture", fromBuffer), Play(device, backend, encoder => copy.Record(encoder, isToBuffer: false)), $"What it says on the way back");
                }
            }
        }

        AssertClean(backend);
    }

    private static void CopyEndsWithItsLastBlock()
    {
        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureCompressionBc | GpuFeatures.TextureCompressionAstc);
        using (instance)
        {
            var random = new Random(1);
            for (int round = 0; round < 1000; round++)
            {
                // Depth and stencil are copied as a whole, so every texture is just as large as the copy.
                (GpuTextureFormat format, uint blockWidth, uint blockHeight, uint bytes) = random.Next(8) switch
                {
                    0 => (R8Unorm, 1u, 1u, 1u),
                    1 => (Rg16Float, 1u, 1u, 4u),
                    2 => (Rgba32Uint, 1u, 1u, 16u),
                    3 => (Bc4RUnorm, 4u, 4u, 8u),
                    4 => (Bc7RgbaUnorm, 4u, 4u, 16u),
                    5 => (Astc10x5Unorm, 10u, 5u, 16u),
                    6 => (Stencil8, 1u, 1u, 1u),
                    _ => (Depth16Unorm, 1u, 1u, 2u),
                };
                (uint columns, uint rows, uint images) = ((uint)random.Next(1, 40), (uint)random.Next(1, 5), (uint)random.Next(1, 4));
                Dimension dimension = random.Next(2) == 0 && format is R8Unorm or Rg16Float or Rgba32Uint ? Dimension.D3 : Dimension.D2;
                var copy = new Copy
                {
                    Texture = TextureTests.Describe(columns * blockWidth, rows * blockHeight, images, dimension, format, AnyCopy),
                    Size = new(columns * blockWidth, rows * blockHeight, images),
                    Offset = (uint)random.Next(5) * (format is Stencil8 or Depth16Unorm ? 4 : bytes),
                    BytesPerRow = 256 * ((columns * bytes + 255) / 256 + (uint)random.Next(2)),
                    RowsPerImage = rows + (uint)random.Next(3),
                };

                // By the formula of the specification: https://www.w3.org/TR/webgpu/#abstract-opdef-texel-block-byte-offset.
                ulong end = 0;
                for (uint z = 0; z < images; z++)
                {
                    for (uint y = 0; y < rows; y++)
                    {
                        for (uint x = 0; x < columns; x++)
                            end = Math.Max(end, z * copy.RowsPerImage!.Value * copy.BytesPerRow!.Value + copy.Offset + y * copy.BytesPerRow.Value + x * bytes + bytes);
                    }
                }

                bool isToBuffer = random.Next(2) == 0;
                Check.Equal(null, Play(device, backend, encoder => (copy with { BufferSize = end }).Record(encoder, isToBuffer)), $"What is wrong with {copy} if the buffer has {end} bytes");
                Check.Equal(
                    Refuse(isToBuffer ? "CopyTextureToBuffer" : "CopyBufferToTexture", $"The texels reach up to byte {end} of the buffer \"b\", and that has {end - 1}."),
                    Play(device, backend, encoder => (copy with { BufferSize = end - 1 }).Record(encoder, isToBuffer)),
                    $"What the device says of {copy} if it has one byte less");
            }
        }

        AssertClean(backend);
    }

    private static void PartsMustNotOverlap()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // Each layer of each level stands for itself.
            GpuTexture flat = device.CreateTexture(TextureTests.Describe(depth: 6, usage: AnyCopy, levels: 2)), second = device.CreateTexture(TextureTests.Describe(depth: 6, usage: AnyCopy, levels: 2));
            for (int first = 0; first < 6; first++)
            {
                for (int other = 0; other < 6; other++)
                {
                    for (int count = 0; count <= 6 - Math.Max(first, other); count++)
                    {
                        bool haveCommon = Enumerable.Range(first, count).Intersect(Enumerable.Range(other, count)).Any();
                        var size = new GpuExtent3D(8, 8, (uint)count);
                        GpuTexelCopyTextureInfo source = new(flat, 1, new(0, 0, (uint)first)), destination = new(flat, 1, new(0, 0, (uint)other));
                        AssertOverlap(haveCommon, source, destination, size, $"{count} layers from {first} on to {other}");
                        AssertOverlap(false, source, destination with { MipLevel = 0 }, size, $"{count} layers from {first} on to {other} of another level");
                        AssertOverlap(false, source, destination with { Texture = second }, size, $"{count} layers from {first} on to {other} of another texture");
                    }
                }
            }

            // Where they are in the layer does not count, and neither does a size of 0.
            AssertOverlap(true, new(flat), new(flat, 0, new(8, 8)), new(8, 8), "two corners of a layer");
            AssertOverlap(true, new(flat), new(flat), new(0, 0), "nothing of a layer");

            // A level of a 3D texture is one thing, however far apart the slices are.
            GpuTexture deep = device.CreateTexture(TextureTests.Describe(16, 16, 8, Dimension.D3, usage: AnyCopy, levels: 2));
            AssertOverlap(true, new(deep), new(deep, 0, new(0, 0, 6)), new(16, 16, 2), "slices that are apart");
            AssertOverlap(true, new(deep), new(deep, 0, new(0, 0, 6)), new(16, 16, 0), "no slices at all");
            AssertOverlap(false, new(deep), new(deep, 1), new(8, 8, 4), "slices of two levels");
            GpuTexture line = device.CreateTexture(TextureTests.Describe(16, 1, 1, Dimension.D1, usage: AnyCopy)), another = device.CreateTexture(TextureTests.Describe(16, 1, 1, Dimension.D1, usage: AnyCopy));
            AssertOverlap(true, new(line), new(line, 0, new(8)), new(4), "two parts of a line");
            AssertOverlap(true, new(line), new(line), new(16, 1, 0), "nothing of a line");
            AssertOverlap(false, new(line), new(another), new(16), "two lines");
        }

        AssertClean(backend);

        void AssertOverlap(bool isExpected, GpuTexelCopyTextureInfo source, GpuTexelCopyTextureInfo destination, GpuExtent3D size, string what) => Check.Equal(
            isExpected ? Refuse("CopyTextureToTexture", $"The source and the destination overlap, in mip level {source.MipLevel} of the texture \"t\".") : null,
            Play(device, backend, encoder => encoder.CopyTextureToTexture(source, destination, size)),
            $"What the device says of {what}");
    }
}
