using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What can be used in several ways at the same time, and how the backend hears of it.</summary>
internal static partial class UsageScopeTests
{
    private const ResourceUses Reading =
        ResourceUses.Index | ResourceUses.Vertex | ResourceUses.Indirect | ResourceUses.Uniform | ResourceUses.Sampled | ResourceUses.StorageRead | ResourceUses.DepthStencilRead;

    private static readonly (ResourceUses Use, string Name)[] TextureUses =
    [
        (ResourceUses.Sampled, "sampled texture"), (ResourceUses.StorageRead, "read-only storage"), (ResourceUses.Storage, "storage"), (UsageScope.WriteOnlyStorage, "write-only storage"),
        (ResourceUses.ColorAttachment, "color attachment"), (ResourceUses.DepthStencilAttachment, "depth or stencil attachment"), (ResourceUses.DepthStencilRead, "read-only depth or stencil attachment"),
    ];

    private static readonly (ResourceUses Use, string Name)[] BufferUses =
    [
        (ResourceUses.Index, "index buffer"), (ResourceUses.Vertex, "vertex buffer"), (ResourceUses.Indirect, "indirect buffer"), (ResourceUses.Uniform, "uniform buffer"),
        (ResourceUses.StorageRead, "read-only storage"), (ResourceUses.Storage, "storage"),
    ];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("two uses go together if nothing is written, or if they are the same", UsesGoTogether));
        tests.Add(("two parts of a texture overlap if they have a mip level, a layer and an aspect in common", PartsOverlap));
        tests.Add(("whatever parts of some textures are used, it is the same as looking at each mip level and layer alone", AnyPartsOfTextures));
    }

    private static void UsesGoTogether()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var make = new PassThings(device);
            var scope = new UsageScope();
            foreach ((GpuResource thing, (ResourceUses Use, string Name)[] uses) in ((GpuResource, (ResourceUses, string)[])[])[(make.Buffer("x"), BufferUses), (make.Texture("x"), TextureUses)])
            {
                foreach (((ResourceUses use, string name), (ResourceUses otherUse, string otherName)) in from one in uses from other in uses select (one, other))
                {
                    scope.Clear();
                    scope.Add(thing, thing is GpuTexture ? new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1) : default, use);
                    scope.Add(thing, thing is GpuTexture ? new TextureRange(GpuTextureAspect.All, 0, 1, 0, 1) : default, otherUse);
                    bool isRight = use == otherUse || ((use | otherUse) & ~Reading) == 0;
                    (string first, string second) = Array.IndexOf(uses, (use, name)) < Array.IndexOf(uses, (otherUse, otherName)) ? (name, otherName) : (otherName, name);
                    Check.Equal(
                        isRight ? null : $"The {thing} is used as {first} and as {second} in the same test{(thing is GpuTexture ? ", in mip level 0" : "")}. What is written there can be used in no other way at the same time.",
                        scope.Resolve("test"), $"What is wrong with {name} and {otherName}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void PartsOverlap()
    {
        var middle = new TextureRange(GpuTextureAspect.DepthOnly, 2, 2, 4, 3);
        foreach ((bool overlaps, TextureRange other) in ((bool, TextureRange)[])
        [
            (true, middle), (true, middle with { Aspect = GpuTextureAspect.All }), (false, middle with { Aspect = GpuTextureAspect.StencilOnly }),
            (false, middle with { BaseMipLevel = 0 }), (true, middle with { BaseMipLevel = 1 }), (true, middle with { BaseMipLevel = 3 }), (false, middle with { BaseMipLevel = 4 }),
            (false, middle with { BaseArrayLayer = 1 }), (true, middle with { BaseArrayLayer = 2 }), (true, middle with { BaseArrayLayer = 6 }), (false, middle with { BaseArrayLayer = 7 }),
            (true, new(GpuTextureAspect.All, 0, 9, 0, 9)), (true, new(GpuTextureAspect.DepthOnly, 3, 1, 5, 1)), (false, middle with { BaseMipLevel = 4, BaseArrayLayer = 7 }),
        ])
        {
            Check.Equal((overlaps, overlaps), (middle.Overlaps(other), other.Overlaps(middle)), $"Whether {middle} and {other} overlap, and the other way round");
        }

        TextureRange all = middle with { Aspect = GpuTextureAspect.All };
        Check.True(all.Overlaps(all) && all.Overlaps(middle) && !all.Overlaps(middle with { BaseMipLevel = 0 }), "All aspects are as good as one.");
    }

    /// <summary>A part of a texture that is the same everywhere: one mip level, one layer, and depth or stencil.</summary>
    private readonly record struct Cell(GpuTexture Texture, bool IsStencil, uint Level, uint Layer);

    private static void AnyPartsOfTextures()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var make = new PassThings(device);
            GpuTexture[] textures = [make.Texture("flat", layers: 6, levels: 4), make.Texture("both", GpuTextureFormat.Depth24PlusStencil8, layers: 4, levels: 3), make.Texture("single")];
            GpuBuffer[] buffers = [make.Buffer("first"), make.Buffer("second")];
            var random = new Random(1);
            CommandStream stream = device.Resources!.Streams.Rent();
            UsageScope scope = stream.Scope;
            (int right, int wrong, int merged) = (0, 0, 0);
            for (int round = 0; round < 5000; round++)
            {
                var cells = new Dictionary<Cell, ResourceUses>();
                var ofBuffers = new Dictionary<GpuBuffer, ResourceUses>();
                int count = random.Next(1, 9);

                // Often nothing is written, or only little. Otherwise, hardly anything would go together.
                int writes = random.Next(6);
                for (int i = 0; i < count; i++)
                {
                    if (random.Next(5) == 0)
                    {
                        GpuBuffer buffer = buffers[random.Next(2)];
                        ResourceUses use = random.Next(12) < writes ? ResourceUses.Storage : BufferUses[random.Next(5)].Use;
                        ofBuffers[buffer] = ofBuffers.GetValueOrDefault(buffer) | use;
                        scope.Add(buffer, use);
                        continue;
                    }

                    GpuTexture texture = textures[random.Next(8) switch { 0 => 2, < 4 => 1, _ => 0 }];
                    uint level = (uint)random.Next((int)texture.MipLevelCount), levels = (uint)random.Next(1, (int)(texture.MipLevelCount - level) + 1);
                    uint layer = (uint)random.Next((int)texture.DepthOrArrayLayers), layers = (uint)random.Next(1, (int)(texture.DepthOrArrayLayers - layer) + 1);
                    GpuTextureAspect aspect = texture != textures[1] ? GpuTextureAspect.All : (GpuTextureAspect[])[GpuTextureAspect.All, GpuTextureAspect.DepthOnly, GpuTextureAspect.StencilOnly] is var aspects ? aspects[random.Next(3)] : default;
                    ResourceUses uses = random.Next(12) < writes ? TextureUses[random.Next(2, 6)].Use : random.Next(3) == 0 ? ResourceUses.StorageRead : ResourceUses.Sampled;
                    scope.Add(texture, new TextureRange(aspect, level, levels, layer, layers), uses);
                    foreach (Cell cell in GetCells(texture, aspect, level, levels, layer, layers))
                        cells[cell] = cells.GetValueOrDefault(cell) | uses;
                }

                string[] conflicts =
                [
                    .. ofBuffers.Where(static buffer => IsConflict(buffer.Value)).Select(static buffer => $"The {buffer.Key} is used as {NameOf(BufferUses, buffer.Value)} in the same test."),
                    .. cells.Where(static cell => IsConflict(cell.Value)).Select(static cell =>
                        $"The {cell.Key.Texture} is used as {NameOf(TextureUses, cell.Value)} in the same test, in mip level {cell.Key.Level}{(cell.Key.Texture.DepthOrArrayLayers > 1 ? $" and layer {cell.Key.Layer}" : "")}."),
                ];
                string? problem = scope.Resolve("test");
                if (conflicts.Length > 0)
                {
                    wrong++;
                    Check.True(conflicts.Any(conflict => problem == $"{conflict} What is written there can be used in no other way at the same time."), $"The message is one of these, in round {round}: {string.Join(" | ", conflicts)}. It is: {problem}");
                }
                else
                {
                    right++;
                    Check.Equal(null, problem, $"What is wrong in round {round}");
                    stream.BeginRenderPass("", 1, 1, null);
                    scope.Announce(stream);
                    stream.EndRenderPass();
                    foreach (string line in stream.Dump().Split('\n').Where(static line => line.StartsWith("Use", StringComparison.Ordinal)))
                    {
                        Match part = Announcement().Match(line);
                        Check.True(part.Success, line);
                        ResourceUses uses = Enum.Parse<ResourceUses>(part.Groups["uses"].Value);
                        if (part.Groups["kind"].Value == "Buffer")
                        {
                            Check.True(ofBuffers.Remove(buffers.Single(buffer => buffer.Label == part.Groups["name"].Value), out ResourceUses wanted) && wanted == uses, $"In round {round}, this is right: {line}");
                            continue;
                        }

                        // Each part has the same uses everywhere, and no two of them have anything in common.
                        uint number(string group, string other) => part.Groups[group].Success ? uint.Parse(part.Groups[group].Value, CultureInfo.InvariantCulture) : uint.Parse(part.Groups[other].Value, CultureInfo.InvariantCulture);
                        (uint level, uint lastLevel, uint layer, uint lastLayer) = (number("level", "level"), number("lastLevel", "level"), number("layer", "layer"), number("lastLayer", "layer"));
                        GpuTextureAspect aspect = part.Groups["aspect"].Success ? Enum.Parse<GpuTextureAspect>(part.Groups["aspect"].Value) : GpuTextureAspect.All;
                        foreach (Cell cell in GetCells(textures.Single(texture => texture.Label == part.Groups["name"].Value), aspect, level, lastLevel - level + 1, layer, lastLayer - layer + 1))
                            Check.True(cells.Remove(cell, out ResourceUses wanted) && (wanted == UsageScope.WriteOnlyStorage ? ResourceUses.Storage : wanted) == uses, $"In round {round}, this is right: {line}");
                        if (lastLevel > level && lastLayer > layer)
                            merged++;
                    }

                    Check.Equal((0, 0), (ofBuffers.Count, cells.Count), $"What was not announced in round {round}");
                }

                stream.Clear();
                Check.Equal(0, scope.Count, "What is left when the stream is cleared");
            }

            device.Resources.Streams.Return(stream);
            Check.True(right > 1000 && wrong > 1000 && merged > 1000, $"In {right} rounds everything went together, in {wrong} it did not, and there were {merged} parts with several mip levels and layers.");
        }

        AssertClean(backend);

        static bool IsConflict(ResourceUses uses) => (uses & ~Reading) != 0 && (uses & (uses - 1)) != 0;

        static string NameOf((ResourceUses Use, string Name)[] names, ResourceUses uses) => string.Join(" and as ", names.Where(name => (uses & name.Use) != 0).Select(static name => name.Name));

        static IEnumerable<Cell> GetCells(GpuTexture texture, GpuTextureAspect aspect, uint level, uint levels, uint layer, uint layers) =>
            from isStencil in aspect switch { GpuTextureAspect.DepthOnly => (bool[])[false], GpuTextureAspect.StencilOnly => [true], _ when texture.Format == GpuTextureFormat.Depth24PlusStencil8 => [false, true], _ => [false] }
            from i in Enumerable.Range((int)level, (int)levels)
            from j in Enumerable.Range((int)layer, (int)layers)
            select new Cell(texture, isStencil, (uint)i, (uint)j);
    }

    [GeneratedRegex("""^Use(?<kind>Buffer|Texture)\("(?<name>\w+)", (levels? (?<level>\d+)( to (?<lastLevel>\d+))?, layers? (?<layer>\d+)( to (?<lastLayer>\d+))?, ((?<aspect>DepthOnly|StencilOnly), )?)?(?<uses>.*)\)$""", RegexOptions.ExplicitCapture)]
    private static partial Regex Announcement();
}
