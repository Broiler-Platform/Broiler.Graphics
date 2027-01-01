using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>Takes the commands of a render pass, which draws to some textures.</summary>
/// <remarks>All that is set here counts for the whole pass, whether a draw needs it or not. Nothing in it can be written by one of these and used in some other way as well.</remarks>
public sealed class GpuRenderPassEncoder : GpuRenderEncoder
{
    /// <summary>The bits that a stencil value has.</summary>
    private const uint StencilMask = 0xFF;

    private readonly GpuCommandEncoder _encoder;
    private uint _width;
    private uint _height;
    private ulong _maxDrawCount;
    private GpuPassTimestampWrites? _timestampWrites;

    /// <summary>Where occlusion queries write. Null if nobody has said that, or if there are no queries in it.</summary>
    private GpuQuerySet? _querySet;
    private HashSet<uint>? _madeQueries;
    private uint? _openQuery;

    /// <summary>Slices of 3D textures that are discarded, while others in the same mip level stay. Null if there are none.</summary>
    private List<(GpuTextureView View, uint Slice)>? _discardedSlices;

    internal GpuRenderPassEncoder(GpuCommandEncoder encoder, string label)
        : base(encoder.Device, label) => _encoder = encoder;

    private protected override string Kind => "render pass";

    private protected override CommandStream? Stream => IsValid ? _encoder.GetStream(this) : null;

    /// <summary>Sets where the corners of what is drawn go. At first, that is all of the attachments, with depths from 0 to 1.</summary>
    /// <param name="x">Where its left side is, in pixels. It can lie outside of the attachments.</param>
    /// <param name="y">Where its upper side is, in pixels.</param>
    /// <param name="minDepth">What becomes of the depth 0. This has to be from 0 to 1.</param>
    /// <param name="maxDepth">What becomes of the depth 1. This has to be from <paramref name="minDepth"/> to 1.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-setviewport</remarks>
    public void SetViewport(float x, float y, float width, float height, float minDepth, float maxDepth)
    {
        // All of this is written so that something that is not a number is wrong as well. The sums need more digits than a float has.
        double most = Device.Limits.MaxTextureDimension2D, range = 2 * most;
        string? problem =
            !(width >= 0 && width <= most && height >= 0 && height <= most)
                ? Invariant($"The viewport has {width} x {height} pixels, and each of these has to be from 0 to {GpuSupportedLimits.NameOf(GpuLimit.MaxTextureDimension2D)}, which is {most}.")
            : !(x >= -range && y >= -range && (double)x + width <= range - 1 && (double)y + height <= range - 1)
                ? Invariant($"The viewport goes from ({x}, {y}) to ({(double)x + width}, {(double)y + height}), and it has to stay between {-range} and {range - 1}.")
            : !(minDepth >= 0 && minDepth <= maxDepth && maxDepth <= 1)
                ? Invariant($"The depths of the viewport go from {minDepth} to {maxDepth}. They have to be from 0 to 1, and the second one must not be less than the first.")
            : null;
        Accept(problem)?.SetViewport(x, y, width, height, minDepth, maxDepth);

        static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Sets which pixels can be drawn. At first, these are all. They have to be within the attachments.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-setscissorrect</remarks>
    public void SetScissorRect(uint x, uint y, uint width, uint height)
    {
        bool isOutside = Stream is not null && ((ulong)x + width > _width || (ulong)y + height > _height);
        Accept(isOutside ? $"The scissor rectangle goes from ({x}, {y}) to ({(ulong)x + width}, {(ulong)y + height}), and the attachments have {_width} x {_height} pixels." : null)
            ?.SetScissorRect(x, y, width, height);
    }

    /// <summary>Sets the color for the blend factors <see cref="GpuBlendFactor.Constant"/> and <see cref="GpuBlendFactor.OneMinusConstant"/>. At first, all of it is 0.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-setblendconstant</remarks>
    public void SetBlendConstant(GpuColor color) => Accept(problem: null)?.SetBlendConstant(color);

    /// <summary>Sets what stencil values are compared with, and what <see cref="GpuStencilOperation.Replace"/> writes. At first, this is 0. Only the lowest 8 bits count.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-setstencilreference</remarks>
    public void SetStencilReference(uint reference) => Accept(problem: null)?.SetStencilReference(reference & StencilMask);

    /// <summary>Begins an occlusion query. Its answer is 0 if no sample is drawn until it ends, and another number if one is.</summary>
    /// <param name="queryIndex">Which query of <see cref="GpuRenderPassDescriptor.OcclusionQuerySet"/> it is. A pass can make each of them only once, and one at a time.</param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-beginocclusionquery</remarks>
    public void BeginOcclusionQuery(uint queryIndex)
    {
        string? problem =
            Stream is null ? null
            : _querySet is null ? "The pass has no query set for that, or none with queries in it."
            : queryIndex >= _querySet.Count ? $"There is no query {queryIndex} in the {_querySet}, which has {_querySet.Count}."
            : _openQuery is not null ? $"Query {_openQuery} has not ended."
            : _madeQueries?.Contains(queryIndex) == true ? $"Query {queryIndex} was made before in this pass."
            : null;
        if (Accept(problem) is not { } stream)
            return;

        (_madeQueries ??= []).Add(queryIndex);
        _openQuery = queryIndex;
        stream.BeginOcclusionQuery(queryIndex);
    }

    /// <summary>Ends the occlusion query that has begun.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-endocclusionquery</remarks>
    public void EndOcclusionQuery()
    {
        uint? query = _openQuery;
        if (Accept(query is null ? "No occlusion query has begun." : null) is not { } stream)
            return;

        _openQuery = null;
        stream.EndOcclusionQuery(query!.Value);
    }

    /// <summary>Carries out the commands of render bundles, one bundle after the other.</summary>
    /// <param name="bundles">
    /// They have to be made for the same formats as the pass. What is set here does not reach them. After them, even if there are none, no pipeline is set any more, and no bind
    /// group, immediate data, vertex buffer or index buffer either.
    /// </param>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-executebundles</remarks>
    public void ExecuteBundles(params ReadOnlySpan<GpuRenderBundle> bundles)
    {
        foreach (GpuRenderBundle bundle in bundles)
            ArgumentNullException.ThrowIfNull(bundle, nameof(bundles));

        string? problem = null;
        foreach (GpuRenderBundle bundle in bundles)
            problem ??= Stream is null ? null : FindBundleProblem(bundle);
        if (Accept(problem) is not { } stream)
            return;

        foreach (GpuRenderBundle bundle in bundles)
        {
            stream.ExecuteBundle(bundle.Commands!);
            stream.Scope.Add(bundle.Commands!.Scope);
            DrawCount += bundle.DrawCount;
        }

        Reset();
    }

    /// <summary>Ends the pass. After that, it takes no commands any more, and the command encoder does again.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#dom-gpurenderpassencoder-end</remarks>
    public void End()
    {
        if (!_encoder.CanEnd(this))
            return;

        string? problem = FindEndProblem();
        if (problem is null && Stream is { } stream)
        {
            problem = FindPassProblem(stream) is { } reason ? $"The {this} is wrong. {reason}" : null;
            if (problem is null)
            {
                stream.Scope.Announce(stream);
                stream.EndRenderPass();
                _timestampWrites?.Record(stream, isEnd: true);
                if (_discardedSlices is not null)
                    ClearSlices(stream, _discardedSlices);
            }
        }

        IsFinished = true;
        Reset();
        (_querySet, _timestampWrites, _discardedSlices) = (null, null, null);
        _encoder.EndPass(problem);
    }

    /// <summary>Begins the pass, which is open now.</summary>
    internal void Begin(GpuRenderPassDescriptor descriptor)
    {
        if (RenderPassRules.FindProblems(Device, descriptor).FirstOrDefault() is { } problem)
            Invalidate($"The {this} cannot begin. {problem}");
        if (Stream is not { } stream)
            return;

        GpuRenderPassColorAttachment?[] colors = [.. descriptor.ColorAttachments];
        colors = colors[..(Array.FindLastIndex(colors, static color => color is not null) + 1)];
        GpuRenderPassDepthStencilAttachment? depthStencil = descriptor.DepthStencilAttachment;
        GpuTextureView view = depthStencil?.View ?? colors[^1]!.View;
        (_width, _height) = RenderPassRules.GetSize(view);
        Targets = new RenderTargets(colors.Select(static color => color?.View.Shape.Format), depthStencil?.View.Shape.Format, view.Texture.SampleCount);
        (IsDepthReadOnly, IsStencilReadOnly) = (depthStencil?.DepthReadOnly == true, depthStencil?.StencilReadOnly == true);
        _maxDrawCount = descriptor.MaxDrawCount;
        if (descriptor.OcclusionQuerySet is { } queries)
        {
            // By the specification, only a query uses it. But the official suite says that it must not be destroyed in any case.
            stream.Hold(queries);
            _querySet = queries.Count > 0 ? queries : null;
        }

        _timestampWrites = descriptor.TimestampWrites;
        _timestampWrites?.Record(stream, isEnd: false);
        stream.BeginRenderPass(Label, _width, _height, _querySet);
        stream.Scope.Clear();
        foreach (GpuRenderPassColorAttachment? color in colors)
            Add(stream, color);
        if (depthStencil is not null)
            Add(stream, depthStencil);
    }

    /// <summary>The command encoder takes care of the commands.</summary>
    private protected override void DropStream()
    {
    }

    private void Add(CommandStream stream, GpuRenderPassColorAttachment? color)
    {
        if (color is null)
        {
            stream.AddColorAttachment(null, 0, null, GpuLoadOp.Load, GpuStoreOp.Store, default);
            return;
        }

        GpuTextureView view = color.View;
        uint slice = color.DepthSlice ?? 0;
        stream.AddColorAttachment(view, slice, color.ResolveTarget, color.LoadOp, color.StoreOp, color.LoadOp == GpuLoadOp.Clear ? ToBackend(color.ClearValue, view.Shape.Format) : default);
        stream.Scope.Add(view.Texture, view.Shape.Range, ResourceUses.ColorAttachment);

        // Nobody keeps count of single slices. So the whole mip level has something in it, before the pass and after it.
        bool isSlice = view.Shape.Dimension == GpuTextureViewDimension.D3 && RenderPassRules.GetDepth(view) > 1;
        stream.NoteContent(view.Texture, view.Shape.Range, isLoaded: isSlice || color.LoadOp == GpuLoadOp.Load, isStored: isSlice || color.StoreOp == GpuStoreOp.Store);
        if (isSlice && color.StoreOp == GpuStoreOp.Discard)
            (_discardedSlices ??= []).Add((view, slice));
        if (color.ResolveTarget is { } target)
        {
            stream.Scope.Add(target.Texture, target.Shape.Range, ResourceUses.ColorAttachment);
            stream.NoteContent(target.Texture, target.Shape.Range, isLoaded: false, isStored: true);
        }
    }

    private static void Add(CommandStream stream, GpuRenderPassDepthStencilAttachment attachment)
    {
        (GpuTextureView view, TextureRange range) = (attachment.View, attachment.View.Shape.Range);
        TextureFormatInfo format = TextureFormats.Get(view.Shape.Format);
        (GpuLoadOp LoadOp, GpuStoreOp StoreOp, bool IsReadOnly) depth = Complete(attachment.DepthLoadOp, attachment.DepthStoreOp), stencil = Complete(attachment.StencilLoadOp, attachment.StencilStoreOp);
        stream.SetDepthStencilAttachment(
            view,
            depth.LoadOp, depth.StoreOp, depth.LoadOp == GpuLoadOp.Clear ? attachment.DepthClearValue!.Value : 0, depth.IsReadOnly,
            stencil.LoadOp, stencil.StoreOp, stencil.LoadOp == GpuLoadOp.Clear ? attachment.StencilClearValue & StencilMask : 0, stencil.IsReadOnly);

        // Shaders can read one part while the pass writes the other.
        if (format.HasDepthAndStencil && depth != stencil)
        {
            Use(range with { Aspect = GpuTextureAspect.DepthOnly }, depth);
            Use(range with { Aspect = GpuTextureAspect.StencilOnly }, stencil);
        }
        else
        {
            Use(range, format.Depth is null ? stencil : depth);
        }

        // By now, the operations are there exactly if a part is there and can be written.
        static (GpuLoadOp, GpuStoreOp, bool) Complete(GpuLoadOp? loadOp, GpuStoreOp? storeOp) => (loadOp ?? GpuLoadOp.Load, storeOp ?? GpuStoreOp.Store, loadOp is null);

        void Use(in TextureRange part, (GpuLoadOp LoadOp, GpuStoreOp StoreOp, bool IsReadOnly) what)
        {
            stream.Scope.Add(view.Texture, part, what.IsReadOnly ? ResourceUses.DepthStencilRead : ResourceUses.DepthStencilAttachment);
            stream.NoteContent(view.Texture, part, isLoaded: what.LoadOp == GpuLoadOp.Load, isStored: what.StoreOp == GpuStoreOp.Store);
        }
    }

    /// <summary>A color as the backend gets it. For integers, what comes behind the point is left out.</summary>
    private static GpuColor ToBackend(in GpuColor color, GpuTextureFormat format) =>
        TextureFormats.Get(format).Color!.SampleType is GpuTextureSampleType.Sint or GpuTextureSampleType.Uint
            ? new GpuColor(Math.Truncate(color.R), Math.Truncate(color.G), Math.Truncate(color.B), Math.Truncate(color.A))
            : color;

    /// <summary>Clears slices of 3D textures, in a pass of its own.</summary>
    /// <remarks>What is discarded reads as zero. The queue sees to that when somebody needs it. But it can only clear a whole mip level, and here the other slices are still of use.</remarks>
    private void ClearSlices(CommandStream stream, List<(GpuTextureView View, uint Slice)> slices)
    {
        stream.BeginRenderPass(Label, _width, _height, occlusionQuerySet: null);
        stream.Scope.Clear();
        foreach ((GpuTextureView view, uint slice) in slices)
        {
            stream.AddColorAttachment(view, slice, null, GpuLoadOp.Clear, GpuStoreOp.Store, default);
            stream.Scope.Add(view.Texture, view.Shape.Range, ResourceUses.ColorAttachment);
        }

        stream.Scope.Resolve("render pass");
        stream.Scope.Announce(stream);
        stream.EndRenderPass();
    }

    /// <summary>What is wrong with the pass as a whole. Null if nothing is, and then the stream knows all that it uses.</summary>
    private string? FindPassProblem(CommandStream stream) =>
        stream.Scope.Resolve("render pass")
        ?? (_openQuery is not null ? $"Occlusion query {_openQuery} has not ended."
            : DrawCount > _maxDrawCount ? $"It has {DrawCount} draws, and {nameof(GpuRenderPassDescriptor.MaxDrawCount)} is {_maxDrawCount}."
            : null);

    private string? FindBundleProblem(GpuRenderBundle bundle) =>
        bundle.FindProblem(Device)
        ?? (!bundle.Targets!.Matches(Targets!) ? $"The {bundle} draws to {bundle.Targets}, and the {this} has {Targets}."
            : IsDepthReadOnly && !bundle.IsDepthReadOnly ? $"The {this} only reads depths, and the {bundle} does not say that it does so too."
            : IsStencilReadOnly && !bundle.IsStencilReadOnly ? $"The {this} only reads stencil values, and the {bundle} does not say that it does so too."
            : null);
}
