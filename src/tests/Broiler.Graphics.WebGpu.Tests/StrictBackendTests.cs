using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.PassThings;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The checks of <see cref="FakePass"/> and <see cref="FakeContents"/>: streams that an encoder would never make, and what the strict test backend says of them.</summary>
internal static class StrictBackendTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a strict test backend notices what a draw or a dispatch lacks", MissingStateIsNoticed));
        tests.Add(("a strict test backend notices what no render pass can draw to", WrongAttachmentsAreNoticed));
        tests.Add(("a strict test backend notices that something is read that nobody has written", MissingContentIsNoticed));
    }

    private static readonly TextureRange First = new(GpuTextureAspect.All, 0, 1, 0, 1);

    /// <summary>Has a new device carry out a stream that a test puts together by hand.</summary>
    /// <param name="complaint">What the device says of it. Empty if nothing.</param>
    private static void Assert(string complaint, Action<PassThings, CommandStream> record)
    {
        var (instance, device, backend) = OpenDevice();
        backend.BeStrict();
        using (instance)
        {
            CommandStream stream = device.Resources!.Streams.Rent();
            record(new PassThings(device), stream);
            SubmitAsIs(device, stream);
            backend.Finish(1);
        }

        Check.Equal(complaint, string.Join(' ', backend.Complaints.Distinct()), "What the backend says");
    }

    /// <summary>A buffer with something in it.</summary>
    private static GpuBuffer Filled(PassThings make, CommandStream stream, string label = "buffer", ulong size = 1024)
    {
        GpuBuffer buffer = make.Buffer(label, size: size);
        stream.ClearBuffer(buffer, 0, size);
        return buffer;
    }

    private static void BeginPass(PassThings make, CommandStream stream)
    {
        GpuTexture target = make.Texture("target");
        stream.BeginRenderPass("", 16, 16, null);
        stream.AddColorAttachment(View(target), 0, null, GpuLoadOp.Clear, GpuStoreOp.Store, default);
        stream.UseTexture(target, First, ResourceUses.ColorAttachment);
    }

    private static void MissingStateIsNoticed()
    {
        // Nothing is wrong here, and each of the others differs in one thing.
        AssertCompute("", static s => s.DoAsUsual());
        AssertDraw("", static s => s.DoAsUsual());

        AssertCompute("Nothing was set that could run.", static s => s.Stream.DispatchWorkgroups(1, 1, 1));
        AssertCompute("A dispatch was empty.", static s =>
        {
            s.DoAsUsual();
            s.Dispatch(1, 0, 1);
        });
        AssertCompute("A dispatch was larger than the device allows.", static s =>
        {
            s.DoAsUsual();
            s.Dispatch(1, 1, 65536);
        });
        AssertCompute("The numbers of a draw or dispatch were not where they can be.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", []));
            s.Stream.UseBuffer(s.Buffer, ResourceUses.Indirect);
            s.Stream.DispatchWorkgroupsIndirect(s.Buffer, 2);
            s.Stream.UseBuffer(s.Buffer, ResourceUses.Indirect);
            s.Stream.DispatchWorkgroupsIndirect(s.Buffer, 1016);
        });

        // Bind groups and immediate data.
        AssertCompute("A bind group was set for a pipeline that has no such group.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", []));
            s.Stream.SetBindGroup(0, s.Make.Group("g", (Uniform, s.Buffer)), []);
        });
        AssertCompute("A bind group was set for a pipeline that has another layout there.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", s.Make.Group("g", (Uniform, s.Buffer))));
            s.Stream.SetBindGroup(0, s.Make.Group("g", (StorageRead, s.Buffer)), []);
        });
        AssertCompute("A bind group came with 1 dynamic offsets, and it takes 0.", static s =>
        {
            GpuBindGroup group = s.Make.Group("g", (Uniform, s.Buffer));
            s.Stream.SetComputePipeline(s.Make.Compute("p", group));
            s.Stream.SetBindGroup(0, group, [0]);
        });
        AssertCompute("A dynamic offset was not where a buffer can begin.", static s => s.SetMoving(128));
        AssertCompute("A dynamic offset led beyond the end of a buffer.", static s => s.SetMoving(1024));
        AssertCompute("A bind group was missing.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", s.Make.Group("g", (Uniform, s.Buffer))));
            s.Stream.DispatchWorkgroups(1, 1, 1);
        });
        AssertCompute("A bind group was missing.", static s =>
        {
            // With another layout, what was set before is gone.
            GpuBindGroup group = s.Make.Group("g", (Uniform, s.Buffer));
            s.Stream.SetComputePipeline(s.Make.Compute("p", group));
            s.Stream.SetBindGroup(0, group, []);
            s.Stream.SetComputePipeline(s.Make.Compute("q", group));
            s.Stream.DispatchWorkgroups(1, 1, 1);
        });
        AssertCompute("Something in a bind group was not announced: Storage.", static s =>
        {
            GpuBindGroup group = s.Make.Group("g", (Storage, s.Buffer));
            s.Stream.SetComputePipeline(s.Make.Compute("p", group));
            s.Stream.SetBindGroup(0, group, []);
            s.Stream.UseBuffer(s.Buffer, ResourceUses.StorageRead);
            s.Stream.DispatchWorkgroups(1, 1, 1);
        });
        AssertCompute("There was more immediate data than the pipeline has room for.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", s.Make.PipelineLayout(8, [])));
            s.Stream.SetImmediates(4, [1, 2, 3, 4, 5, 6, 7, 8]);
        });
        AssertCompute("Immediate data did not begin or end at a multiple of 4.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", s.Make.PipelineLayout(8, [])));
            s.Stream.SetImmediates(2, [1, 2, 3, 4]);
        });
        AssertCompute("Some immediate data was missing.", static s =>
        {
            s.Stream.SetComputePipeline(s.Make.Compute("p", s.Make.PipelineLayout(8, [])));
            s.Stream.SetImmediates(4, [1, 2, 3, 4]);
            s.Stream.DispatchWorkgroups(1, 1, 1);
        });

        // Draws.
        AssertDraw("A draw was empty.", static s =>
        {
            s.DoAsUsual();
            s.Stream.Draw(0, 1, 0, 0);
            s.Stream.DrawIndexed(1, 0, 0, 0, 0);
        });
        AssertDraw("A vertex buffer was missing.", static s =>
        {
            s.Stream.SetRenderPipeline(s.Make.Render("r", s.Make.PipelineLayout(), [null, Vertices(16)]));
            s.Stream.Draw(1, 1, 0, 0);
        });
        AssertDraw("A draw went beyond the end of a vertex buffer.", static s => s.DrawVertices(GpuVertexStepMode.Vertex, 5, 1));
        AssertDraw("A draw went beyond the end of a vertex buffer.", static s => s.DrawVertices(GpuVertexStepMode.Instance, 1, 5));
        AssertDraw("", static s => s.DrawVertices(GpuVertexStepMode.Vertex, 4, 5));
        AssertDraw("A vertex buffer was not where one can be. There was a vertex buffer that no device has.", static s =>
        {
            s.Stream.SetVertexBuffer(0, s.Buffer, 2, 4);
            s.Stream.SetVertexBuffer(0, s.Buffer, 1020, 8);
            s.Stream.SetVertexBuffer(8, s.Buffer, 0, 4);
        });
        AssertDraw("An index buffer was not where one can be.", static s =>
        {
            s.Stream.SetIndexBuffer(s.Buffer, GpuIndexFormat.Uint32, 2, 4);
            s.Stream.SetIndexBuffer(s.Buffer, GpuIndexFormat.Uint16, 1020, 8);
        });
        AssertDraw("The index buffer was missing.", static s =>
        {
            s.Stream.SetRenderPipeline(s.Make.Render("r", []));
            s.Stream.DrawIndexed(1, 1, 0, 0, 0);
        });
        AssertDraw("A draw went beyond the end of the index buffer.", static s =>
        {
            s.Stream.SetRenderPipeline(s.Make.Render("r", []));
            s.Stream.SetIndexBuffer(s.Buffer, GpuIndexFormat.Uint16, 0, 16);
            s.Stream.DrawIndexed(8, 1, 1, 0, 0);
        });
        AssertDraw("Strips were drawn with indices of another format.", static s =>
        {
            s.Stream.SetRenderPipeline(s.Make.Render("r", s.Make.PipelineLayout(), primitive: new() { Topology = GpuPrimitiveTopology.LineStrip, StripIndexFormat = GpuIndexFormat.Uint32 }));
            s.Stream.SetIndexBuffer(s.Buffer, GpuIndexFormat.Uint16, 0, 16);
            s.Stream.DrawIndexed(1, 1, 0, 0, 0);
        });
        AssertDraw("The numbers of a draw or dispatch were not where they can be.", static s =>
        {
            s.Stream.SetRenderPipeline(s.Make.Render("r", []));
            s.Stream.DrawIndirect(s.Buffer, 1012);
            s.Stream.SetIndexBuffer(s.Buffer, GpuIndexFormat.Uint16, 0, 16);
            s.Stream.DrawIndexedIndirect(s.Buffer, 1008);
        });
        AssertDraw("A pipeline was for other colors than the pass has.", static s => s.Stream.SetRenderPipeline(s.Make.Render("r", s.Make.PipelineLayout(), targets: [Any, Any])));
        AssertDraw("A pipeline was for another depth or stencil than the pass has.", static s =>
            s.Stream.SetRenderPipeline(s.Make.Render("r", s.Make.PipelineLayout(), depthStencil: new() { Format = Stencil8 })));
        AssertDraw("A pipeline was for another number of samples than the pass has.", static s => s.Stream.SetRenderPipeline(s.Make.Render("r", s.Make.PipelineLayout(), samples: 4)));

        // What else a pass has.
        AssertDraw("A viewport had a size that no GPU has.", static s =>
        {
            s.Stream.SetViewport(0, 0, -1, 1, 0, 1);
            s.Stream.SetViewport(0, 0, 1, 8193, 0, 1);
        });
        AssertDraw("A viewport was too far away.", static s =>
        {
            s.Stream.SetViewport(-16385, 0, 1, 1, 0, 1);
            s.Stream.SetViewport(0, 8192, 1, 8192, 0, 1);
        });
        AssertDraw("A viewport had depths that there are not.", static s =>
        {
            s.Stream.SetViewport(0, 0, 1, 1, 0.5f, 0.25f);
            s.Stream.SetViewport(0, 0, 1, 1, 0, 1.5f);
        });
        AssertDraw("A scissor rectangle went beyond the attachments.", static s => s.Stream.SetScissorRect(8, 0, 9, 1));
        AssertDraw("A stencil value had more than 8 bits.", static s => s.Stream.SetStencilReference(256));
        foreach ((string complaint, Action<CommandStream> ask) in ((string, Action<CommandStream>)[])
        [
            ("An occlusion query began in another one. An occlusion query ended that had not begun.", static stream =>
            {
                stream.BeginOcclusionQuery(0);
                stream.BeginOcclusionQuery(1);
                stream.EndOcclusionQuery(0);
            }),
            ("An occlusion query did not end.", static stream => stream.BeginOcclusionQuery(0)),
        ])
        {
            Assert(complaint, (make, stream) =>
            {
                GpuTexture target = make.Texture("target");
                stream.BeginRenderPass("", 16, 16, make.Queries("queries"));
                stream.AddColorAttachment(View(target), 0, null, GpuLoadOp.Clear, GpuStoreOp.Store, default);
                stream.UseTexture(target, First, ResourceUses.ColorAttachment);
                ask(stream);
                stream.EndRenderPass();
            });
        }

        static void AssertCompute(string complaint, Action<Scene> record) => Assert(complaint, (make, stream) =>
        {
            GpuBuffer buffer = Filled(make, stream);
            stream.BeginComputePass("");
            record(new Scene(make, stream, buffer, isDrawing: false));
            stream.EndComputePass();
        });

        static void AssertDraw(string complaint, Action<Scene> record) => Assert(complaint, (make, stream) =>
        {
            GpuBuffer buffer = Filled(make, stream);
            BeginPass(make, stream);
            stream.UseBuffer(buffer, ResourceUses.Vertex | ResourceUses.Index | ResourceUses.Indirect | ResourceUses.Uniform);
            record(new Scene(make, stream, buffer, isDrawing: true));
            stream.EndRenderPass();
        });
    }

    /// <summary>A pass that is open, and a buffer with something in it.</summary>
    private sealed class Scene(PassThings make, CommandStream stream, GpuBuffer buffer, bool isDrawing)
    {
        public PassThings Make => make;

        public CommandStream Stream => stream;

        public GpuBuffer Buffer => buffer;

        /// <summary>Dispatches or draws, and everything is as it should be.</summary>
        public void DoAsUsual()
        {
            if (isDrawing)
            {
                stream.SetRenderPipeline(make.Render("r", make.PipelineLayout(), [Vertices(16)]));
                stream.SetVertexBuffer(0, buffer, 0, 64);
                stream.SetIndexBuffer(buffer, GpuIndexFormat.Uint16, 2, 16);
                stream.Draw(4, 1, 0, 0);
                stream.DrawIndexed(8, 1, 0, 0, 0);
                stream.DrawIndirect(buffer, 0);
                stream.DrawIndexedIndirect(buffer, 0);
                return;
            }

            GpuBindGroup group = make.Group("g", (DynamicUniform, new GpuBufferBinding(buffer, 256, 256)));
            stream.SetComputePipeline(make.Compute("p", make.PipelineLayout(4, null, group.Layout)));
            stream.SetBindGroup(1, group, [512]);
            stream.SetImmediates(0, [1, 2, 3, 4]);
            Dispatch(1, 1, 1);
        }

        public void Dispatch(uint x, uint y, uint z)
        {
            stream.UseBuffer(buffer, ResourceUses.Uniform);
            stream.DispatchWorkgroups(x, y, z);
        }

        public void SetMoving(uint offset)
        {
            GpuBindGroup group = make.Group("g", (DynamicUniform, new GpuBufferBinding(buffer, 0, 256)));
            stream.SetComputePipeline(make.Compute("p", group));
            stream.SetBindGroup(0, group, [offset]);
        }

        public void DrawVertices(GpuVertexStepMode stepMode, uint vertices, uint instances)
        {
            stream.SetRenderPipeline(make.Render("r", make.PipelineLayout(), [Vertices(16, stepMode)]));
            stream.SetVertexBuffer(0, buffer, 0, 64);
            stream.Draw(vertices, instances, 0, 0);
        }
    }

    private static void WrongAttachmentsAreNoticed()
    {
        const GpuLoadOp Load = GpuLoadOp.Load, Clear = GpuLoadOp.Clear;
        const GpuStoreOp Store = GpuStoreOp.Store, Discard = GpuStoreOp.Discard;
        AssertColor("", static make => make.Texture("t"));
        AssertColor("The colors of a render pass ended with nothing.", static make => make.Texture("t"), static (stream, _) => stream.AddColorAttachment(null, 0, null, Load, Store, default));
        AssertColor("An empty place among the colors had a resolve target.", static make => make.Texture("t"), static (stream, view) =>
        {
            stream.AddColorAttachment(null, 0, view, Load, Store, default);
            stream.AddColorAttachment(view, 0, null, Clear, Store, default);
        });
        AssertColor("A render pass drew colors to something that has none.", static make => make.Texture("t", Depth32Float));
        AssertColor("A render pass drew to a slice that is not there.", static make => make.Texture("t"), slice: 1);
        AssertColor("An attachment had another size than the pass.", static make => make.Texture("t", width: 8));
        AssertColor("An attachment had another size than the pass.", static make => make.Texture("t", height: 32));
        AssertColor("An attachment was a view that nobody can draw to.", static make => make.Texture("t", levels: 2), view: static texture => View(texture, 0, levels: 2));
        AssertColor("An attachment was a view that nobody can draw to.", static make => make.Texture("t", layers: 2), view: static texture => View(texture, 0, layers: 2));
        AssertColor("An attachment was not announced: ColorAttachment. Something was not announced: ColorAttachment.", static make => make.Texture("t"), uses: ResourceUses.Sampled);
        AssertColor("There was a color to clear with, and nothing was to be cleared.", static make => make.Texture("t"), static (stream, view) => stream.AddColorAttachment(view, 0, null, Load, Store, new(1, 0, 0, 0)));
        AssertColor("A texture of integers was to be cleared to something else.", static make => make.Texture("t", Rgba8Uint), color: new(0.5, 0, 0, 0));
        AssertColor("A texture of integers was to be cleared to something else.", static make => make.Texture("t", Rgba8Uint), color: new(-1, 0, 0, 0));
        AssertColor("", static make => make.Texture("t", Rgba8Sint), color: new(-1, 0, 0, 0));
        AssertColor("A texture of integers was to be cleared to something else.", static make => make.Texture("t", Rgba8Sint), color: new(4294967295, 0, 0, 0));

        AssertResolve("", Rgba8Unorm, 4, Rgba8Unorm, 1);
        AssertResolve("Something was to be resolved into another format.", Rgba8Unorm, 4, Bgra8Unorm, 1);
        AssertResolve("Something was to be resolved that has not several samples, or into something that has.", Rgba8Unorm, 1, Rgba8Unorm, 1);
        AssertResolve("Something was to be resolved that has not several samples, or into something that has.", Rgba8Unorm, 4, Rgba8Unorm, 4);

        AssertDepth("", Depth24PlusStencil8, Clear, Store, 1, false, Clear, Discard, 255, false);
        AssertDepth("", Depth32Float, Clear, Store, 1, false, Load, Store, 0, true);
        AssertDepth("There was something to clear with, and nothing was to be cleared.", Depth24PlusStencil8, Load, Store, 1, false, Clear, Store, 0, false);
        AssertDepth("There was something to clear with, and nothing was to be cleared.", Depth24PlusStencil8, Clear, Store, 1, false, Load, Store, 1, false);
        AssertDepth("A render pass was to write something that the format does not have.", Depth32Float, Clear, Store, 1, false, Load, Store, 0, false);
        AssertDepth("A render pass was to write something that the format does not have.", Stencil8, Load, Store, 0, false, Clear, Store, 0, false);
        AssertDepth("Something that is only read was not loaded and stored.", Depth24PlusStencil8, Clear, Store, 1, false, Clear, Store, 0, true);
        AssertDepth("Something that is only read was not loaded and stored.", Depth24PlusStencil8, Load, Discard, 0, true, Clear, Store, 0, false);
        AssertDepth("Depths were to be cleared to something that is none.", Depth32Float, Clear, Store, 1.5f, false, Load, Store, 0, true);
        AssertDepth("A stencil value had more than 8 bits.", Stencil8, Load, Store, 0, true, Clear, Store, 256, false);

        // A pipeline that writes what is only to be read.
        foreach ((string complaint, bool keepsDepth, GpuStencilOperation operation, GpuCullMode cull, uint mask) in ((string, bool, GpuStencilOperation, GpuCullMode, uint)[])
        [
            ("A pipeline writes depths that are only to be read.", true, GpuStencilOperation.Keep, GpuCullMode.None, 255),
            ("A pipeline writes stencil values that are only to be read.", false, GpuStencilOperation.Zero, GpuCullMode.None, 255),
            ("", false, GpuStencilOperation.Zero, GpuCullMode.Front, 255),
            ("", false, GpuStencilOperation.Zero, GpuCullMode.None, 0),
        ])
        {
            Assert(complaint, (make, stream) =>
            {
                GpuTexture depth = make.Texture("t", Depth24PlusStencil8);
                stream.ClearTexture(depth, First);
                stream.BeginRenderPass("", 16, 16, null);
                stream.SetDepthStencilAttachment(View(depth), Load, Store, 0, keepsDepth, Load, Store, 0, isStencilReadOnly: true);
                UseDepth(stream, depth, keepsDepth, keepsStencil: true);
                stream.SetRenderPipeline(make.Render(
                    "r", make.PipelineLayout(), targets: [], primitive: new() { CullMode = cull },
                    depthStencil: new() { Format = Depth24PlusStencil8, DepthWriteEnabled = true, DepthCompare = GpuCompareFunction.Always, StencilFront = new() { PassOp = operation }, StencilWriteMask = mask }));
                stream.EndRenderPass();
            });
        }

        static void AssertColor(
            string complaint, Func<PassThings, GpuTexture> create, Action<CommandStream, GpuTextureView>? more = null, uint slice = 0, GpuColor color = default, ResourceUses uses = ResourceUses.ColorAttachment, Func<GpuTexture, GpuTextureView>? view = null) =>
            Assert(complaint, (make, stream) =>
            {
                GpuTexture texture = create(make);
                GpuTextureView shown = view is null ? View(texture) : view(texture);
                stream.ClearTexture(texture, shown.Shape.Range);
                stream.BeginRenderPass("", 16, 16, null);
                if (more is null || complaint.StartsWith("The colors", StringComparison.Ordinal))
                    stream.AddColorAttachment(shown, slice, null, Clear, Store, color);
                more?.Invoke(stream, shown);
                stream.UseTexture(texture, shown.Shape.Range, uses);
                stream.EndRenderPass();
            });

        static void AssertResolve(string complaint, GpuTextureFormat format, uint samples, GpuTextureFormat targetFormat, uint targetSamples) => Assert(complaint, (make, stream) =>
        {
            GpuTexture texture = make.Texture("t", format, samples: samples), target = make.Texture("target", targetFormat, samples: targetSamples);
            stream.BeginRenderPass("", 16, 16, null);
            stream.AddColorAttachment(View(texture), 0, View(target), Clear, Store, default);
            stream.UseTexture(texture, First, ResourceUses.ColorAttachment);
            stream.UseTexture(target, First, ResourceUses.ColorAttachment);
            stream.EndRenderPass();
        });

        static void UseDepth(CommandStream stream, GpuTexture texture, bool keepsDepth, bool keepsStencil)
        {
            bool hasBoth = texture.Format == Depth24PlusStencil8;
            if (texture.Format != Stencil8)
                stream.UseTexture(texture, First with { Aspect = hasBoth ? GpuTextureAspect.DepthOnly : GpuTextureAspect.All }, keepsDepth ? ResourceUses.DepthStencilRead : ResourceUses.DepthStencilAttachment);
            if (texture.Format != Depth32Float)
                stream.UseTexture(texture, First with { Aspect = hasBoth ? GpuTextureAspect.StencilOnly : GpuTextureAspect.All }, keepsStencil ? ResourceUses.DepthStencilRead : ResourceUses.DepthStencilAttachment);
        }

        static void AssertDepth(
            string complaint, GpuTextureFormat format, GpuLoadOp depthLoad, GpuStoreOp depthStore, float depthValue, bool keepsDepth, GpuLoadOp stencilLoad, GpuStoreOp stencilStore, uint stencilValue, bool keepsStencil) =>
            Assert(complaint, (make, stream) =>
            {
                GpuTexture depth = make.Texture("t", format);
                stream.ClearTexture(depth, First);
                stream.BeginRenderPass("", 16, 16, null);
                stream.SetDepthStencilAttachment(View(depth), depthLoad, depthStore, depthValue, keepsDepth, stencilLoad, stencilStore, stencilValue, keepsStencil);
                UseDepth(stream, depth, keepsDepth, keepsStencil);
                stream.EndRenderPass();
            });
    }

    private static void MissingContentIsNoticed()
    {
        const string Buffer = "Something was read from a buffer that nobody has written.", Texture = "Something was read from a texture that nobody has written.", Part = "Only a part of something was written that had nothing in it.";
        var layout = new TexelLayout(0, 256, 16);
        var all = new TexelRegion(First, 0, 0, 0, 16, 16, 1);

        // Buffers count byte by byte, and textures by mip levels, layers, aspects and slices.
        Assert("", static (make, stream) => CopyBuffer(stream, Filled(make, stream), make.Buffer("other"), 0));
        Assert(Buffer, static (make, stream) => CopyBuffer(stream, make.Buffer("buffer"), make.Buffer("other"), 0));
        Assert(Buffer, static (make, stream) =>
        {
            GpuBuffer buffer = make.Buffer("buffer");
            stream.ClearBuffer(buffer, 0, 260);
            CopyBuffer(stream, buffer, make.Buffer("other"), 8);
        });
        Assert(Buffer, static (make, stream) =>
        {
            stream.BeginComputePass("");
            stream.SetComputePipeline(make.Compute("p", []));
            stream.UseBuffer(make.Buffer("buffer"), ResourceUses.Storage);
            stream.DispatchWorkgroups(1, 1, 1);
            stream.EndComputePass();
        });
        Assert("", (make, stream) => CopyTexture(make, stream, make.Texture("t"), all, all));
        Assert(Part, (make, stream) => CopyTexture(make, stream, make.Texture("t"), all with { Width = 15 }, all));
        Assert(Part, (make, stream) => CopyTexture(make, stream, make.Texture("t"), all with { Height = 15 }, all));
        Assert(Texture, (make, stream) => CopyTexture(make, stream, make.Texture("t", layers: 2), all, all with { Range = First with { BaseArrayLayer = 1 } }));
        Assert(Texture, (make, stream) => CopyTexture(make, stream, make.Texture("t", layers: 2, dimension: GpuTextureDimension.D3), all with { Z = 1 }, all));
        Assert("A texture was cleared that had something in it.", static (make, stream) =>
        {
            GpuTexture texture = make.Texture("t", layers: 2);
            stream.ClearTexture(texture, First with { BaseArrayLayer = 1 });
            stream.ClearTexture(texture, First with { ArrayLayerCount = 2 });
        });

        // A pass can write a texture, and take away what is in it.
        Assert("", static (make, stream) => Draw(make, stream, GpuLoadOp.Clear, GpuStoreOp.Store, GpuLoadOp.Load));
        Assert("A render pass loaded something that nobody has written.", static (make, stream) => Draw(make, stream, GpuLoadOp.Clear, GpuStoreOp.Discard, GpuLoadOp.Load));
        Assert("A render pass loaded something that nobody has written.", static (make, stream) => Draw(make, stream, GpuLoadOp.Load, GpuStoreOp.Store, GpuLoadOp.Clear));
        Assert("", static (make, stream) => Draw(make, stream, GpuLoadOp.Clear, GpuStoreOp.Discard, GpuLoadOp.Clear));
        Assert(Texture, static (make, stream) =>
        {
            BeginPass(make, stream);
            stream.UseTexture(make.Texture("t"), First, ResourceUses.Sampled);
            stream.EndRenderPass();
        });

        static void CopyBuffer(CommandStream stream, GpuBuffer source, GpuBuffer destination, ulong offset)
        {
            stream.CopyBufferToBuffer(source, offset, destination, 0, 256);
        }

        void CopyTexture(PassThings make, CommandStream stream, GpuTexture texture, TexelRegion written, TexelRegion read)
        {
            GpuBuffer buffer = Filled(make, stream, size: 8192);
            stream.CopyBufferToTexture(buffer, layout, texture, written);
            stream.CopyTextureToBuffer(texture, read, buffer, layout);
        }

        static void Draw(PassThings make, CommandStream stream, GpuLoadOp load, GpuStoreOp store, GpuLoadOp next)
        {
            GpuTexture texture = make.Texture("t");
            foreach ((GpuLoadOp loadOp, GpuStoreOp storeOp) in ((GpuLoadOp, GpuStoreOp)[])[(load, store), (next, GpuStoreOp.Store)])
            {
                stream.BeginRenderPass("", 16, 16, null);
                stream.AddColorAttachment(View(texture), 0, null, loadOp, storeOp, default);
                stream.UseTexture(texture, First, ResourceUses.ColorAttachment);
                stream.EndRenderPass();
            }
        }
    }
}
