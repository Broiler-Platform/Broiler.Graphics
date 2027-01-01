using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>A buffer, or a part of a texture, and what is done with it.</summary>
/// <param name="Range">The part of the texture. A buffer has none.</param>
internal readonly record struct ResourceUse(GpuResource Resource, TextureRange Range, ResourceUses Uses);

/// <summary>Gathers what a render pass, a render bundle or a dispatch uses, and finds out whether that goes together.</summary>
/// <remarks>https://www.w3.org/TR/webgpu/#programming-model-synchronization</remarks>
internal sealed class UsageScope
{
    /// <summary>A storage texture that shaders only write. To backends, this is <see cref="ResourceUses.Storage"/>.</summary>
    /// <remarks>By the specification, it goes together with one that they also read. But the official suite says no, and so does Chromium.</remarks>
    public const ResourceUses WriteOnlyStorage = (ResourceUses)(1 << 12);

    private const ResourceUses Reading = ResourceUses.Index | ResourceUses.Vertex | ResourceUses.Indirect | ResourceUses.Uniform | ResourceUses.Sampled
        | ResourceUses.StorageRead | ResourceUses.DepthStencilRead;

    private static readonly (ResourceUses Use, string Name)[] Names =
    [
        (ResourceUses.Index, "index buffer"),
        (ResourceUses.Vertex, "vertex buffer"),
        (ResourceUses.Indirect, "indirect buffer"),
        (ResourceUses.Uniform, "uniform buffer"),
        (ResourceUses.Sampled, "sampled texture"),
        (ResourceUses.StorageRead, "read-only storage"),
        (ResourceUses.Storage, "storage"),
        (WriteOnlyStorage, "write-only storage"),
        (ResourceUses.ColorAttachment, "color attachment"),
        (ResourceUses.DepthStencilAttachment, "depth or stencil attachment"),
        (ResourceUses.DepthStencilRead, "read-only depth or stencil attachment"),
    ];

    /// <summary>All that was added, each buffer and each range of a texture once.</summary>
    private readonly List<Item> _items = [];
    private readonly Dictionary<(GpuResource Resource, TextureRange Range), int> _places = [];

    /// <summary>For each texture, which of the items came last.</summary>
    private readonly Dictionary<GpuTexture, int> _lastItems = [];
    private readonly HashSet<GpuBindGroup> _groups = [];

    /// <summary>What <see cref="Resolve"/> has made of the items.</summary>
    private readonly List<ResourceUse> _parts = [];
    private ResourceUses[] _cells = [];

    /// <summary>How many things there are in it.</summary>
    public int Count => _items.Count;

    public void Add(GpuBuffer buffer, ResourceUses use) => Add(buffer, default, use);

    public void Add(GpuResource resource, in TextureRange range, ResourceUses use)
    {
        ref int place = ref CollectionsMarshal.GetValueRefOrAddDefault(_places, (resource, range), out bool isKnown);
        if (isKnown)
        {
            CollectionsMarshal.AsSpan(_items)[place].Uses |= use;
            return;
        }

        place = _items.Count;
        int previous = -1;
        if (resource is GpuTexture texture)
        {
            ref int last = ref CollectionsMarshal.GetValueRefOrAddDefault(_lastItems, texture, out bool hasOthers);
            previous = hasOthers ? last : -1;
            last = place;
        }

        _items.Add(new Item { Resource = resource, Range = range, Uses = use, Previous = previous });
    }

    /// <summary>Adds all that is in a bind group. A group never changes, so once is enough.</summary>
    public void Add(GpuBindGroup group)
    {
        if (!_groups.Add(group))
            return;
        foreach ((GpuResource resource, TextureRange range, ResourceUses use) in group.Uses)
            Add(resource, range, use);
    }

    /// <summary>Adds all that is in another one.</summary>
    public void Add(UsageScope other)
    {
        foreach (ref readonly Item item in CollectionsMarshal.AsSpan(other._items))
            Add(item.Resource, item.Range, item.Uses);
    }

    /// <summary>Finds out whether all of it goes together. Where ranges of a texture overlap, this makes others of them that do not.</summary>
    /// <param name="what">What uses all this, for the message.</param>
    /// <returns>What does not go together. Null if everything does.</returns>
    public string? Resolve(string what)
    {
        _parts.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            Item item = _items[i];

            // The first range of a texture has taken care of the others.
            if (item.Previous >= 0)
                continue;
            if (item.Resource is GpuTexture texture && _lastItems[texture] is var last && last != i)
            {
                if (Merge(texture, last, what) is { } problem)
                    return problem;
            }
            else if (!GoTogether(item.Uses))
            {
                return Describe(new ResourceUse(item.Resource, item.Range, item.Uses), what);
            }
            else
            {
                _parts.Add(new ResourceUse(item.Resource, item.Range, item.Uses));
            }
        }

        return null;
    }

    /// <summary>Tells a stream of everything that <see cref="Resolve"/> has found to go together.</summary>
    public void Announce(CommandStream stream)
    {
        foreach ((GpuResource resource, TextureRange range, ResourceUses uses) in _parts)
        {
            if (resource is GpuTexture)
                stream.UseTexture(resource, range, uses == WriteOnlyStorage ? ResourceUses.Storage : uses);
            else
                stream.UseBuffer(resource, uses);
        }
    }

    public void Clear()
    {
        _items.Clear();
        _places.Clear();
        _lastItems.Clear();
        _groups.Clear();
        _parts.Clear();
    }

    /// <summary>Whether something can be used in all of these ways at the same time: either nobody writes it, or all do so in the same way.</summary>
    private static bool GoTogether(ResourceUses uses) => (uses & ~Reading) == 0 || (uses & (uses - 1)) == 0;

    private static string Describe(in ResourceUse use, string what)
    {
        ResourceUses uses = use.Uses;
        string names = string.Join(" and as ", Names.Where(name => (uses & name.Use) != 0).Select(static name => name.Name));
        string place = use.Resource is GpuTexture texture
            ? $", in mip level {use.Range.BaseMipLevel}{(texture.ArrayLayerCount > 1 ? $" and layer {use.Range.BaseArrayLayer}" : "")}"
            : "";
        return $"The {use.Resource} is used as {names} in the same {what}{place}. What is written there can be used in no other way at the same time.";
    }

    /// <summary>Puts all ranges of a texture together: it counts through the levels and layers that they have.</summary>
    /// <param name="last">The last of these items. Each one leads to the one before.</param>
    /// <returns>What does not go together. Null if everything does.</returns>
    private string? Merge(GpuTexture texture, int last, string what)
    {
        (uint firstLevel, uint endLevel, uint firstLayer, uint endLayer) = (uint.MaxValue, 0, uint.MaxValue, 0);
        for (int i = last; i >= 0; i = _items[i].Previous)
        {
            TextureRange range = _items[i].Range;
            (firstLevel, endLevel) = (Math.Min(firstLevel, range.BaseMipLevel), Math.Max(endLevel, range.BaseMipLevel + range.MipLevelCount));
            (firstLayer, endLayer) = (Math.Min(firstLayer, range.BaseArrayLayer), Math.Max(endLayer, range.BaseArrayLayer + range.ArrayLayerCount));
        }

        // Where a format has depth and stencil, each of them has cells of its own.
        int aspects = texture.Info.HasDepthAndStencil ? 2 : 1, levels = (int)(endLevel - firstLevel), layers = (int)(endLayer - firstLayer);
        int count = aspects * levels * layers;
        if (_cells.Length < count)
            _cells = new ResourceUses[count];
        Array.Clear(_cells, 0, count);
        for (int i = last; i >= 0; i = _items[i].Previous)
        {
            TextureRange range = _items[i].Range;
            for (int aspect = aspects == 2 && range.Aspect == GpuTextureAspect.StencilOnly ? 1 : 0; aspect < (range.Aspect == GpuTextureAspect.DepthOnly ? 1 : aspects); aspect++)
            {
                for (uint level = range.BaseMipLevel; level < range.BaseMipLevel + range.MipLevelCount; level++)
                {
                    foreach (ref ResourceUses cell in GetCells(aspect, (int)(level - firstLevel), (int)(range.BaseArrayLayer - firstLayer), (int)range.ArrayLayerCount))
                        cell |= _items[i].Uses;
                }
            }
        }

        // Now each cell that is used goes into a box with as many others as possible.
        for (int aspect = 0; aspect < aspects; aspect++)
        {
            for (int level = 0; level < levels; level++)
            {
                for (int layer = 0; layer < layers; layer++)
                {
                    ResourceUses uses = GetCells(aspect, level, layer, 1)[0];
                    if (uses == ResourceUses.None)
                        continue;

                    Span<ResourceUses> rest = GetCells(aspect, level, layer, layers - layer);
                    int width = rest.IndexOfAnyExcept(uses) is var end && end < 0 ? rest.Length : end, height = 1;
                    while (level + height < levels && !GetCells(aspect, level + height, layer, width).ContainsAnyExcept(uses))
                        height++;
                    var range = new TextureRange(
                        aspects == 1 ? GpuTextureAspect.All : aspect == 0 ? GpuTextureAspect.DepthOnly : GpuTextureAspect.StencilOnly,
                        firstLevel + (uint)level, (uint)height, firstLayer + (uint)layer, (uint)width);
                    if (!GoTogether(uses))
                        return Describe(new ResourceUse(texture, range, uses), what);

                    _parts.Add(new ResourceUse(texture, range, uses));
                    for (int i = 0; i < height; i++)
                        GetCells(aspect, level + i, layer, width).Clear();
                }
            }
        }

        return null;

        Span<ResourceUses> GetCells(int aspect, int level, int layer, int length) => _cells.AsSpan((aspect * levels + level) * layers + layer, length);
    }

    private struct Item
    {
        public required GpuResource Resource;
        public required TextureRange Range;
        public required ResourceUses Uses;

        /// <summary>The item for the same texture that came before this. It is less than 0 if there is none.</summary>
        public required int Previous;
    }
}
