using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Broiler.Graphics.WebGpu.Demo;

/// <summary>What an application does with WebGPU: bring something into memory of the GPU, copy it there, get it back, and have shaders compute and draw.</summary>
/// <remarks>The tests run these too, and look at what they return.</remarks>
internal static class Samples
{
    /// <summary>A shader for the corners of a picture, one for its pixels, and one that doubles numbers.</summary>
    private const string Shaders = """
        struct Corner {
          @builtin(position) position : vec4f,
          @location(0) place : vec2f,
        }

        @group(0) @binding(0) var<uniform> offset : vec2f;
        @group(0) @binding(1) var picture : texture_2d<f32>;
        @group(0) @binding(2) var soft : sampler;

        @vertex fn find_corner(@location(0) corner : vec2f) -> Corner {
          return Corner(vec4f(corner + offset, 0, 1), vec2f(0.5, -0.5) * corner + 0.5);
        }

        @fragment fn find_color(corner : Corner) -> @location(0) vec4f {
          return textureSample(picture, soft, corner.place);
        }

        override count = 64;
        @group(0) @binding(0) var<storage, read_write> numbers : array<u32>;

        @compute @workgroup_size(count) fn double_number(@builtin(global_invocation_id) id : vec3u) {
          if id.x < arrayLength(&numbers) {
            numbers[id.x] *= 2;
          }
        }
        """;

    /// <summary>Numbers go into one buffer, from there into another one, and back to the application.</summary>
    public static async Task<int[]> CopyNumbersAsync(GpuDevice device, int[] numbers)
    {
        var size = (ulong)(numbers.Length * sizeof(int));
        GpuBuffer source = device.CreateBuffer(new GpuBufferDescriptor { Label = "source", Size = size, Usage = GpuBufferUsage.CopyDst | GpuBufferUsage.CopySrc });
        GpuBuffer result = device.CreateBuffer(new GpuBufferDescriptor { Label = "result", Size = size, Usage = GpuBufferUsage.CopyDst | GpuBufferUsage.MapRead });
        device.Queue.WriteBuffer(source, 0, MemoryMarshal.AsBytes(numbers.AsSpan()));

        GpuCommandEncoder encoder = device.CreateCommandEncoder();
        encoder.CopyBufferToBuffer(source, result);
        device.Queue.Submit(encoder.Finish());

        // The map waits until the GPU has made the copy.
        await result.MapAsync(GpuMapMode.Read);
        int[] copied = MemoryMarshal.Cast<byte, int>(result.GetMappedRange().Span).ToArray();
        source.Destroy();
        result.Destroy();
        return copied;
    }

    /// <summary>The application writes numbers right into memory that the GPU copies from, and later writes others into the same memory.</summary>
    /// <returns>The sum of each of the first numbers and the one of the others that has the same place.</returns>
    public static async Task<int[]> AddNumbersAsync(GpuDevice device, int[] first, int[] second)
    {
        var size = (ulong)(first.Length * sizeof(int));
        GpuBuffer source = device.CreateBuffer(new GpuBufferDescriptor { Label = "source", Size = size, Usage = GpuBufferUsage.MapWrite | GpuBufferUsage.CopySrc, MappedAtCreation = true });
        GpuBuffer result = device.CreateBuffer(new GpuBufferDescriptor { Label = "result", Size = 2 * size, Usage = GpuBufferUsage.CopyDst | GpuBufferUsage.MapRead });
        Write(first);
        CopyTo(0);

        // While the GPU copies the first numbers, nobody can write into the buffer. So this waits for it.
        await source.MapAsync(GpuMapMode.Write);
        Write(second);
        CopyTo(size);

        await result.MapAsync(GpuMapMode.Read);
        var sums = new int[first.Length];
        ReadOnlySpan<int> all = MemoryMarshal.Cast<byte, int>(result.GetMappedRange().Span);
        for (int i = 0; i < sums.Length; i++)
            sums[i] = all[i] + all[i + sums.Length];
        source.Destroy();
        result.Destroy();
        return sums;

        void Write(int[] numbers)
        {
            numbers.CopyTo(MemoryMarshal.Cast<byte, int>(source.GetMappedRange().Span));
            source.Unmap();
        }

        void CopyTo(ulong offset)
        {
            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            encoder.CopyBufferToBuffer(source, 0, result, offset);
            device.Queue.Submit(encoder.Finish());
        }
    }

    /// <summary>Puts a small picture into a larger one, once in each corner, and leaves the rest as it is, which is transparent.</summary>
    /// <param name="picture">Its texels, row by row. They have 4 bytes each.</param>
    /// <returns>The texels of the larger picture.</returns>
    public static async Task<uint[]> TilePictureAsync(GpuDevice device, uint[] picture, GpuExtent3D size, GpuExtent3D largerSize)
    {
        const GpuTextureFormat Format = GpuTextureFormat.Rgba8Unorm;
        GpuTexture tile = device.CreateTexture(new GpuTextureDescriptor { Label = "tile", Size = size, Format = Format, Usage = GpuTextureUsage.CopyDst | GpuTextureUsage.CopySrc });
        GpuTexture larger = device.CreateTexture(new GpuTextureDescriptor { Label = "larger", Size = largerSize, Format = Format, Usage = GpuTextureUsage.CopyDst | GpuTextureUsage.CopySrc });
        device.Queue.WriteTexture(new(tile), MemoryMarshal.AsBytes(picture.AsSpan()), new(BytesPerRow: size.Width * sizeof(uint)), size);

        GpuCommandEncoder encoder = device.CreateCommandEncoder();
        foreach (uint y in (uint[])[0, largerSize.Height - size.Height])
        {
            foreach (uint x in (uint[])[0, largerSize.Width - size.Width])
                encoder.CopyTextureToTexture(new(tile), new(larger, Origin: new(x, y)), size);
        }

        // In a buffer, each row begins at a multiple of 256 bytes.
        uint bytesPerRow = (largerSize.Width * sizeof(uint) + 255) / 256 * 256;
        GpuBuffer result = device.CreateBuffer(new GpuBufferDescriptor { Label = "result", Size = (ulong)bytesPerRow * largerSize.Height, Usage = GpuBufferUsage.CopyDst | GpuBufferUsage.MapRead });
        encoder.CopyTextureToBuffer(new(larger), new(result, BytesPerRow: bytesPerRow), largerSize);
        device.Queue.Submit(encoder.Finish());

        await result.MapAsync(GpuMapMode.Read);
        var texels = new uint[largerSize.Width * largerSize.Height];
        Span<byte> rows = result.GetMappedRange().Span;
        for (int y = 0; y < largerSize.Height; y++)
            MemoryMarshal.Cast<byte, uint>(rows.Slice(y * (int)bytesPerRow, (int)largerSize.Width * sizeof(uint))).CopyTo(texels.AsSpan(y * (int)largerSize.Width));
        tile.Destroy();
        larger.Destroy();
        result.Destroy();
        return texels;
    }

    /// <summary>Creates one of every object that needs no shader.</summary>
    /// <returns>What is wrong with any of them. Null if nothing is.</returns>
    public static async Task<string?> CreateEverythingAsync(GpuDevice device)
    {
        device.PushErrorScope(GpuErrorFilter.Validation);
        GpuBuffer numbers = device.CreateBuffer(new GpuBufferDescriptor { Label = "numbers", Size = 256, Usage = GpuBufferUsage.Uniform });
        GpuTexture picture = device.CreateTexture(new GpuTextureDescriptor { Label = "picture", Size = new(64, 64), Format = GpuTextureFormat.Rgba8Unorm, Usage = GpuTextureUsage.TextureBinding });
        GpuTextureView view = picture.CreateView();
        GpuSampler sampler = device.CreateSampler(new GpuSamplerDescriptor { MagFilter = GpuFilterMode.Linear, MinFilter = GpuFilterMode.Linear });
        GpuBindGroupLayout layout = device.CreateBindGroupLayout(new GpuBindGroupLayoutDescriptor
        {
            Entries =
            [
                new() { Binding = 0, Visibility = GpuShaderStage.Vertex | GpuShaderStage.Fragment, Buffer = new() },
                new() { Binding = 1, Visibility = GpuShaderStage.Fragment, Texture = new() },
                new() { Binding = 2, Visibility = GpuShaderStage.Fragment, Sampler = new() },
            ],
        });
        device.CreatePipelineLayout(new GpuPipelineLayoutDescriptor { BindGroupLayouts = [layout] });
        device.CreateBindGroup(new GpuBindGroupDescriptor { Layout = layout, Entries = [new(0, numbers), new(1, view), new(2, sampler)] });

        // The answers to queries that nobody has made are 0.
        GpuQuerySet queries = device.CreateQuerySet(new GpuQuerySetDescriptor { Label = "queries", Type = GpuQueryType.Occlusion, Count = 8 });
        GpuBuffer answers = device.CreateBuffer(new GpuBufferDescriptor { Label = "answers", Size = 64, Usage = GpuBufferUsage.QueryResolve });
        GpuCommandEncoder encoder = device.CreateCommandEncoder();
        encoder.ResolveQuerySet(queries, 0, 8, answers, 0);
        device.Queue.Submit(encoder.Finish());
        await device.Queue.OnSubmittedWorkDoneAsync();
        return (await device.PopErrorScopeAsync())?.Message;
    }

    /// <summary>Doubles some numbers, and draws a picture. Another thread does most of the work for the two pipelines.</summary>
    /// <returns>What is wrong with any of this. Null if nothing is. On an adapter without a GPU, no shader runs, so there is nothing else to see.</returns>
    public static async Task<string?> ComputeAndDrawAsync(GpuDevice device)
    {
        const GpuTextureFormat ScreenFormat = GpuTextureFormat.Bgra8Unorm;
        GpuShaderModule shaders = device.CreateShaderModule(new GpuShaderModuleDescriptor { Label = "shaders", Code = Shaders });
        if ((await shaders.GetCompilationInfoAsync()).Messages is [var message, ..])
            return $"In line {message.LineNum} of the shaders: {message.Message}";

        try
        {
            GpuRenderPipeline drawing = await device.CreateRenderPipelineAsync(new GpuRenderPipelineDescriptor
            {
                Label = "drawing",
                Vertex = new() { Module = shaders, Buffers = [new() { ArrayStride = 8, Attributes = [new(GpuVertexFormat.Float32x2, 0, 0)] }] },
                Primitive = new() { Topology = GpuPrimitiveTopology.TriangleStrip },
                Fragment = new() { Module = shaders, Targets = [new() { Format = ScreenFormat }] },
            });
            GpuComputePipeline doubling = await device.CreateComputePipelineAsync(new GpuComputePipelineDescriptor
            {
                Label = "doubling",
                Compute = new() { Module = shaders, Constants = new Dictionary<string, double> { ["count"] = 16 } },
            });

            // Neither of them has been told which bind groups it takes. So the layouts for these come from the shaders.
            device.PushErrorScope(GpuErrorFilter.Validation);
            GpuBuffer offset = device.CreateBuffer(new GpuBufferDescriptor { Label = "offset", Size = 8, Usage = GpuBufferUsage.Uniform });
            GpuBuffer numbers = device.CreateBuffer(new GpuBufferDescriptor { Label = "numbers", Size = 64, Usage = GpuBufferUsage.Storage });
            GpuTexture picture = device.CreateTexture(new GpuTextureDescriptor { Label = "picture", Size = new(64, 64), Format = GpuTextureFormat.Rgba8Unorm, Usage = GpuTextureUsage.TextureBinding });
            GpuSampler soft = device.CreateSampler(new GpuSamplerDescriptor { MagFilter = GpuFilterMode.Linear, MinFilter = GpuFilterMode.Linear });
            GpuBindGroup forDrawing = device.CreateBindGroup(new GpuBindGroupDescriptor { Layout = drawing.GetBindGroupLayout(0), Entries = [new(0, offset), new(1, picture.CreateView()), new(2, soft)] });
            GpuBindGroup forDoubling = device.CreateBindGroup(new GpuBindGroupDescriptor { Layout = doubling.GetBindGroupLayout(0), Entries = [new(0, numbers)] });

            GpuCommandEncoder encoder = device.CreateCommandEncoder();
            GpuComputePassEncoder computing = encoder.BeginComputePass();
            computing.SetPipeline(doubling);
            computing.SetBindGroup(0, forDoubling);
            computing.DispatchWorkgroups(1);
            computing.End();

            // Two triangles in a strip cover everything. What is drawn in the same way again and again goes into a bundle.
            GpuBuffer corners = device.CreateBuffer(new GpuBufferDescriptor { Label = "corners", Size = 32, Usage = GpuBufferUsage.Vertex | GpuBufferUsage.CopyDst });
            device.Queue.WriteBuffer(corners, 0, MemoryMarshal.AsBytes((ReadOnlySpan<float>)[-1, -1, 1, -1, -1, 1, 1, 1]));
            GpuRenderBundleEncoder bundles = device.CreateRenderBundleEncoder(new GpuRenderBundleEncoderDescriptor { ColorFormats = [ScreenFormat] });
            bundles.SetPipeline(drawing);
            bundles.SetBindGroup(0, forDrawing);
            bundles.SetVertexBuffer(0, corners);
            bundles.Draw(4);
            GpuRenderBundle bundle = bundles.Finish();

            GpuTexture screen = device.CreateTexture(new GpuTextureDescriptor { Label = "screen", Size = new(320, 200), Format = ScreenFormat, Usage = GpuTextureUsage.RenderAttachment });
            GpuRenderPassEncoder pass = encoder.BeginRenderPass(new GpuRenderPassDescriptor
            {
                ColorAttachments = [new() { View = screen.CreateView(), ClearValue = new(0, 0, 0, 1), LoadOp = GpuLoadOp.Clear, StoreOp = GpuStoreOp.Store }],
            });
            pass.ExecuteBundles(bundle);
            pass.SetViewport(10, 10, 32, 20, 0, 1);
            pass.ExecuteBundles(bundle);
            pass.End();
            device.Queue.Submit(encoder.Finish());
            await device.Queue.OnSubmittedWorkDoneAsync();
            return (await device.PopErrorScopeAsync())?.Message;
        }
        catch (GpuPipelineException exception)
        {
            return exception.Message;
        }
    }
}
