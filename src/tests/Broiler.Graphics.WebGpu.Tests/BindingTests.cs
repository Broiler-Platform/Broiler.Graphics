using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuShaderStage;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What shaders get at: bind group layouts, pipeline layouts and bind groups.</summary>
internal static class BindingTests
{
    private const GpuShaderStage AllStages = Vertex | Fragment | Compute;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a bind group layout has its bindings in the order of their numbers", LayoutIsAsDescribed));
        tests.Add(("each rule for bind group layouts can be broken alone, and what comes nearest to that is right", LayoutsFollowTheRules));
        tests.Add(("each limit on slots holds in a bind group layout and across those of a pipeline, up to the last slot", SlotsAreLimited));
        tests.Add(("a binding takes a slot in each stage that sees it, and an external texture takes several", SlotsAreCountedForEachStage));
        tests.Add(("bind group layouts with equal entries can stand in for each other", EqualLayoutsAreEquivalent));
        tests.Add(("a pipeline layout has no group where there is no binding", PipelineLayoutIsAsDescribed));
        tests.Add(("each rule for pipeline layouts can be broken alone, and what comes nearest to that is right", PipelineLayoutsFollowTheRules));
        tests.Add(("a bind group has every kind of resource, in the order of its layout", GroupIsAsDescribed));
        tests.Add(("each rule for bind groups can be broken alone, and what comes nearest to that is right", GroupsFollowTheRules));
        tests.Add(("a texture goes into a binding for the sample types that its format has", SampleTypesGoWithFormats));
        tests.Add(("a bind group holds on to what is in it, as long as somebody or the GPU uses the group", GroupHoldsOnToItsThings));
        tests.Add(("the backend does not hear of groups with destroyed things in them, nor of empty ones", HollowGroupsStayInTheCore));
        tests.Add(("without memory for a view, the group is invalid, and on a lost device nobody says why", GroupsMayFail));
        tests.Add(("the test backend notices layouts and groups that no backend could create", TestBackendNoticesMistakes));
    }

    // One binding of each kind, for compute shaders.

    private static GpuBindGroupLayoutEntry Entry(uint binding, GpuShaderStage stages = Compute) => new() { Binding = binding, Visibility = stages };

    private static GpuBindGroupLayoutEntry Buffer(uint binding, GpuBufferBindingType type = GpuBufferBindingType.Uniform, GpuShaderStage stages = Compute, bool isDynamic = false, ulong least = 0) =>
        Entry(binding, stages) with { Buffer = new() { Type = type, HasDynamicOffset = isDynamic, MinBindingSize = least } };

    private static GpuBindGroupLayoutEntry Sampler(uint binding, GpuSamplerBindingType type = GpuSamplerBindingType.Filtering, GpuShaderStage stages = Compute) =>
        Entry(binding, stages) with { Sampler = new() { Type = type } };

    private static GpuBindGroupLayoutEntry Texture(
        uint binding, GpuTextureSampleType type = GpuTextureSampleType.Float, GpuTextureViewDimension dimension = GpuTextureViewDimension.D2, bool isMultisampled = false, GpuShaderStage stages = Compute) =>
        Entry(binding, stages) with { Texture = new() { SampleType = type, ViewDimension = dimension, Multisampled = isMultisampled } };

    private static GpuBindGroupLayoutEntry Storage(
        uint binding, GpuTextureFormat format = Rgba8Unorm, GpuStorageTextureAccess access = GpuStorageTextureAccess.WriteOnly, GpuTextureViewDimension dimension = GpuTextureViewDimension.D2, GpuShaderStage stages = Compute) =>
        Entry(binding, stages) with { StorageTexture = new() { Format = format, Access = access, ViewDimension = dimension } };

    private static GpuBindGroupLayoutEntry External(uint binding, GpuShaderStage stages = Compute) => Entry(binding, stages) with { ExternalTexture = new() };

    private static GpuBindGroupLayout Layout(GpuDevice device, params GpuBindGroupLayoutEntry[] entries) => device.CreateBindGroupLayout(new GpuBindGroupLayoutDescriptor { Label = "l", Entries = entries });

    private static void LayoutIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // What is left out has a default.
            GpuBindGroupLayout layout = device.CreateBindGroupLayout(new GpuBindGroupLayoutDescriptor
            {
                Entries =
                [
                    new() { Binding = 7, Visibility = Fragment, Sampler = new() },
                    new() { Binding = 999, Visibility = None, StorageTexture = new() { Format = R32Uint } },
                    new() { Binding = 0, Visibility = AllStages, Buffer = new() },
                    new() { Binding = 3, Visibility = Vertex, Texture = new() },
                ],
            });
            Check.True(layout.IsValid && layout.Device == device, "It is valid, and belongs to its device.");
            AssertPlan(
                "",
                new() { Binding = 0, Visibility = AllStages, Buffer = new() { Type = GpuBufferBindingType.Uniform, HasDynamicOffset = false, MinBindingSize = 0 } },
                new() { Binding = 3, Visibility = Vertex, Texture = new() { SampleType = GpuTextureSampleType.Float, ViewDimension = GpuTextureViewDimension.D2, Multisampled = false } },
                new() { Binding = 7, Visibility = Fragment, Sampler = new() { Type = GpuSamplerBindingType.Filtering } },
                new() { Binding = 999, Visibility = None, StorageTexture = new() { Format = R32Uint, Access = GpuStorageTextureAccess.WriteOnly, ViewDimension = GpuTextureViewDimension.D2 } });

            // A backend knows no external textures. It gets what a plain texture in their place needs.
            Check.True(Layout(device, External(5, Fragment), Sampler(4)).IsValid, "It is valid.");
            AssertPlan("l", Sampler(4), Texture(5, stages: Fragment));

            Check.Throws<ArgumentNullException>(() => device.CreateBindGroupLayout(null!), "No descriptor");

            // A format that the device does not have is as good as none, whatever else is wrong.
            int asked = backend.Asked.Count;
            Check.Equal(null, ErrorOf(device, () => Check.Throws<ArgumentException>(() => Layout(device, Sampler(0), Sampler(0), Storage(1, R16Unorm)), "A format that takes a feature")), "What is wrong with that");
            Check.Equal(asked, backend.Asked.Count, "What the backend was asked for");
        }

        AssertClean(backend);

        void AssertPlan(string label, params GpuBindGroupLayoutEntry[] entries)
        {
            Check.Equal(label, backend.Asked[^1].Label, "The label that the backend was asked for");
            Check.Equal(string.Join('\n', (object[])entries), string.Join('\n', ((BindGroupLayoutPlan)backend.Asked[^1].Plan).Entries), "The entries that the backend was asked for");
        }
    }

    /// <summary>A rule for bind group layouts.</summary>
    /// <param name="Problem">What the device says of a layout that breaks it.</param>
    /// <param name="Wrong">Bindings that break this rule and no other.</param>
    /// <param name="Right">Some that differ only a little, and are right.</param>
    /// <param name="Features">What the device has.</param>
    /// <param name="Missing">What it has to have on top of that for the right ones.</param>
    private sealed record LayoutRule(
        string Problem, GpuBindGroupLayoutEntry[] Wrong, GpuBindGroupLayoutEntry[] Right, GpuFeatures Features = GpuFeatures.None, GpuFeatures Missing = GpuFeatures.None);

    private static void LayoutsFollowTheRules()
    {
        const GpuTextureSampleType Unfilterable = GpuTextureSampleType.UnfilterableFloat;
        const GpuStorageTextureAccess ReadOnly = GpuStorageTextureAccess.ReadOnly, WriteOnly = GpuStorageTextureAccess.WriteOnly, ReadWrite = GpuStorageTextureAccess.ReadWrite;
        List<LayoutRule> rules =
        [
            new("It has more than one entry for binding 3.", [Buffer(3), Sampler(3)], [Buffer(3), Sampler(4)]),
            new("It has an entry for binding 1000, and that has to be less than maxBindingsPerBindGroup, which is 1000.", [Buffer(1000)], [Buffer(999)]),
            new("Binding 2 has to be for one kind of resource, and it is for 0.", [Buffer(0), Entry(2)], [Buffer(0), Buffer(2)]),
            new("The visibility of binding 1 has bits that stand for nothing: 0x8.", [Buffer(1, stages: AllStages | (GpuShaderStage)8)], [Buffer(1, stages: AllStages)]),

            new("Shaders can write what is in binding 1, so the stage Vertex cannot see it.", [Buffer(1, GpuBufferBindingType.Storage, Vertex | Fragment)], [Buffer(1, GpuBufferBindingType.ReadOnlyStorage, Vertex | Fragment)]),
            new("Shaders can write what is in binding 1, so the stage Vertex cannot see it.", [Buffer(1, GpuBufferBindingType.Storage, AllStages)], [Buffer(1, GpuBufferBindingType.Storage, Fragment | Compute)]),
            new("Shaders can write what is in binding 1, so the stage Vertex cannot see it.", [Storage(1, R32Uint, WriteOnly, stages: Vertex)], [Storage(1, R32Uint, ReadOnly, stages: Vertex)]),
            new("Shaders can write what is in binding 1, so the stage Vertex cannot see it.", [Storage(1, R32Uint, ReadWrite, stages: Vertex)], [Storage(1, R32Uint, ReadWrite, stages: Fragment)]),

            new("Binding 4 is for a multisampled texture, so its dimension has to be D2, and it is D2Array.", [Texture(4, Unfilterable, GpuTextureViewDimension.D2Array, isMultisampled: true)], [Texture(4, Unfilterable, isMultisampled: true)]),
            new(
                "Binding 4 is for a multisampled texture, which no sampler can filter. So its sample type can be UnfilterableFloat, but not Float.",
                [Texture(4, isMultisampled: true)],
                [Texture(4, Unfilterable, isMultisampled: true), Texture(5, GpuTextureSampleType.Depth, isMultisampled: true), Texture(6, GpuTextureSampleType.Sint, isMultisampled: true), Texture(7, GpuTextureSampleType.Uint, isMultisampled: true)]),

            new("Binding 4 is for a storage texture, and there is none of the dimension Cube.", [Storage(4, dimension: GpuTextureViewDimension.Cube)], [Storage(4, dimension: GpuTextureViewDimension.D2Array)]),
            new("Binding 4 is for a storage texture, and there is none of the dimension CubeArray.", [Storage(4, dimension: GpuTextureViewDimension.CubeArray)], [Storage(4, dimension: GpuTextureViewDimension.D1), Storage(5, dimension: GpuTextureViewDimension.D3)]),
            new("Binding 4 is for a storage texture with the access WriteOnly, and that cannot have the format Rgba8UnormSrgb.", [Storage(4, Rgba8UnormSrgb)], [Storage(4, Rgba8Unorm)]),
            new("Binding 4 is for a storage texture with the access WriteOnly, and that cannot have the format Bgra8Unorm on a device without bgra8unorm-storage.", [Storage(4, Bgra8Unorm)], [Storage(4, Bgra8Unorm)], Missing: GpuFeatures.Bgra8UnormStorage),
            new("Binding 4 is for a storage texture with the access ReadOnly, and that cannot have the format Bgra8Unorm.", [Storage(4, Bgra8Unorm, ReadOnly)], [Storage(4, Bgra8Unorm)], GpuFeatures.Bgra8UnormStorage),
            new("Binding 4 is for a storage texture with the access ReadWrite, and that cannot have the format Rgba8Unorm on a device without texture-formats-tier2.", [Storage(4, Rgba8Unorm, ReadWrite)], [Storage(4, Rgba8Unorm, ReadWrite)], Missing: GpuFeatures.TextureFormatsTier2),
            new("Binding 4 is for a storage texture with the access ReadWrite, and that cannot have the format Rg32Float.", [Storage(4, Rg32Float, ReadWrite)], [Storage(4, Rg32Float, ReadOnly)], GpuFeatures.TextureFormatsTier2),
        ];

        // Two kinds at once are wrong as well, whichever they are.
        GpuBindGroupLayoutEntry[] kinds = [Buffer(2), Sampler(2), Texture(2), Storage(2), External(2)];
        for (int i = 0; i < kinds.Length; i++)
        {
            foreach (GpuBindGroupLayoutEntry other in kinds[(i + 1)..])
            {
                GpuBindGroupLayoutEntry both = kinds[i] with
                {
                    Sampler = kinds[i].Sampler ?? other.Sampler, Texture = kinds[i].Texture ?? other.Texture, StorageTexture = kinds[i].StorageTexture ?? other.StorageTexture, ExternalTexture = other.ExternalTexture,
                };
                rules.Add(new("Binding 2 has to be for one kind of resource, and it is for 2.", [both], [other]));
            }
        }

        foreach (LayoutRule rule in rules)
        {
            var (instance, device, backend) = OpenDevice(rule.Features);
            using (instance)
            {
                GpuBindGroupLayout? layout = null;
                Check.Equal(rule.Problem, string.Join(" ", GpuBindGroupLayout.FindProblems(device, rule.Wrong)), "All that is wrong with a layout");
                Check.Equal($"The bind group layout \"l\" could not be created. {rule.Problem}", ErrorOf(device, () => layout = Layout(device, rule.Wrong)), "What the device says of it");
                Check.Equal((false, 0), (layout!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
            }

            AssertClean(backend);
            (instance, device, backend) = OpenDevice(rule.Features | rule.Missing);
            using (instance)
                Check.Equal(null, ErrorOf(device, () => Layout(device, rule.Right)), $"What is wrong with the counterpart to \"{rule.Problem}\"");
            AssertClean(backend);
        }
    }

    private static void SlotsAreLimited()
    {
        // No two of these are the same, and none is the default.
        var limits = new GpuSupportedLimits
        {
            MaxDynamicUniformBuffersPerPipelineLayout = 9,
            MaxDynamicStorageBuffersPerPipelineLayout = 7,
            MaxSampledTexturesPerShaderStage = 21,
            MaxSamplersPerShaderStage = 17,
            MaxStorageBuffersPerShaderStage = 11,
            MaxStorageTexturesPerShaderStage = 5,
            MaxUniformBuffersPerShaderStage = 14,
        };
        const GpuBufferBindingType Uniform = GpuBufferBindingType.Uniform, Storing = GpuBufferBindingType.Storage, Reading = GpuBufferBindingType.ReadOnlyStorage;
        const GpuStorageTextureAccess ReadOnly = GpuStorageTextureAccess.ReadOnly;
        var (instance, device, backend) = OpenDevice(limits: limits);
        using (instance)
        {
            foreach ((GpuBindGroupLayoutEntry entry, string where, string name, uint most) in new (GpuBindGroupLayoutEntry, string, string, uint)[]
            {
                (Buffer(0, Uniform, isDynamic: true), "", "maxDynamicUniformBuffersPerPipelineLayout", 9),
                (Buffer(0, Storing, isDynamic: true), "", "maxDynamicStorageBuffersPerPipelineLayout", 7),
                (Buffer(0, Reading, isDynamic: true), "", "maxDynamicStorageBuffersPerPipelineLayout", 7),

                // Even if no stage sees it.
                (Buffer(0, Reading, None, isDynamic: true), "", "maxDynamicStorageBuffersPerPipelineLayout", 7),

                (Buffer(0, Uniform, Vertex), " in the stage Vertex", "maxUniformBuffersPerShaderStage", 14),
                (Buffer(0, Uniform, Fragment), " in the stage Fragment", "maxUniformBuffersPerShaderStage", 14),
                (Buffer(0, Uniform, Compute), " in the stage Compute", "maxUniformBuffersPerShaderStage", 14),
                (Buffer(0, Reading, Vertex), " in the stage Vertex", "maxStorageBuffersInVertexStage", 11),
                (Buffer(0, Reading, Fragment), " in the stage Fragment", "maxStorageBuffersInFragmentStage", 11),
                (Buffer(0, Reading, Compute), " in the stage Compute", "maxStorageBuffersPerShaderStage", 11),
                (Buffer(0, Storing, Fragment), " in the stage Fragment", "maxStorageBuffersInFragmentStage", 11),
                (Buffer(0, Storing, Compute), " in the stage Compute", "maxStorageBuffersPerShaderStage", 11),
                (Sampler(0, stages: Vertex), " in the stage Vertex", "maxSamplersPerShaderStage", 17),
                (Sampler(0, stages: Fragment), " in the stage Fragment", "maxSamplersPerShaderStage", 17),
                (Sampler(0, stages: Compute), " in the stage Compute", "maxSamplersPerShaderStage", 17),
                (Texture(0, stages: Vertex), " in the stage Vertex", "maxSampledTexturesPerShaderStage", 21),
                (Texture(0, stages: Fragment), " in the stage Fragment", "maxSampledTexturesPerShaderStage", 21),
                (Texture(0, stages: Compute), " in the stage Compute", "maxSampledTexturesPerShaderStage", 21),
                (Storage(0, R32Uint, ReadOnly, stages: Vertex), " in the stage Vertex", "maxStorageTexturesInVertexStage", 5),
                (Storage(0, R32Uint, ReadOnly, stages: Fragment), " in the stage Fragment", "maxStorageTexturesInFragmentStage", 5),
                (Storage(0, stages: Fragment), " in the stage Fragment", "maxStorageTexturesInFragmentStage", 5),
                (Storage(0, stages: Compute), " in the stage Compute", "maxStorageTexturesPerShaderStage", 5),
            })
            {
                string problem = $"Its bindings take {most + 1} slots{where}, and {name} is {most}.";
                GpuBindGroupLayoutEntry[] full = Repeat(entry, most), tooMany = Repeat(entry, most + 1);
                Check.Equal(null, ErrorOf(device, () => Layout(device, full)), $"What is wrong with {most} of {entry}");
                Check.Equal(problem, string.Join(" ", GpuBindGroupLayout.FindProblems(device, tooMany)), $"All that is wrong with {most + 1} of {entry}");
                Check.Equal($"The bind group layout \"l\" could not be created. {problem}", ErrorOf(device, () => Layout(device, tooMany)), $"What the device says of {most + 1} of {entry}");

                // The groups of a pipeline share the slots.
                GpuBindGroupLayout some = Layout(device, Repeat(entry, most - 3)), three = Layout(device, Repeat(entry, 3)), four = Layout(device, Repeat(entry, 4));
                Check.Equal(null, ErrorOf(device, () => Pipeline(device, some, null, three)), $"What is wrong with {most} of {entry} in two groups");
                Check.Equal(problem, string.Join(" ", GpuPipelineLayout.FindProblems(device, new() { BindGroupLayouts = [some, null, four] })), $"All that is wrong with {most + 1} of {entry} in two groups");
                Check.Equal($"The pipeline layout \"p\" could not be created. {problem}", ErrorOf(device, () => Pipeline(device, some, null, four)), $"What the device says of {most + 1} of {entry} in two groups");
            }

            // Those that shaders write and those that they only read take the same slots.
            GpuBindGroupLayoutEntry[] mixed = [.. Repeat(Buffer(0, Storing), 6), .. Repeat(Buffer(0, Reading), 5).Select(static entry => entry with { Binding = entry.Binding + 6 })];
            Check.Equal("", string.Join(" ", GpuBindGroupLayout.FindProblems(device, mixed)), "What is wrong with 11 storage buffers of both kinds");
            Check.Equal("Its bindings take 12 slots in the stage Compute, and maxStorageBuffersPerShaderStage is 11.", string.Join(" ", GpuBindGroupLayout.FindProblems(device, [.. mixed, Buffer(11, Reading)])), "What is wrong with 12 of them");
        }

        AssertClean(backend);
    }

    private static GpuBindGroupLayoutEntry[] Repeat(GpuBindGroupLayoutEntry entry, uint count) => [.. Enumerable.Range(0, (int)count).Select(number => entry with { Binding = (uint)number })];

    private static void SlotsAreCountedForEachStage()
    {
        // Seen by all stages, one too many is one too many three times.
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            Check.Equal("", string.Join(" ", GpuBindGroupLayout.FindProblems(device, Repeat(Sampler(0, stages: AllStages), 16))), "What is wrong with 16 samplers for all stages");
            Check.Equal(
                "Vertex Fragment Compute",
                string.Join(' ', GpuBindGroupLayout.FindProblems(device, Repeat(Sampler(0, stages: AllStages), 17)).Select(static problem => problem.Split("in the stage ")[1].Split(',')[0])),
                "The stages with too many samplers");

            // Every stage has slots of its own, and so has every kind.
            Check.Equal(
                "",
                string.Join(" ", GpuBindGroupLayout.FindProblems(device,
                [
                    .. new[] { Vertex, Fragment, Compute }.SelectMany(static stage => Repeat(Sampler(0, stages: stage), 16).Concat(Repeat(Texture(0, stages: stage), 16)).Concat(Repeat(Buffer(0, stages: stage), 12)))
                        .Select(static (entry, number) => entry with { Binding = (uint)number }),
                ])),
                "What is wrong with as many as there can be in each stage");

            // Four sampled textures for each external one: there are 16.
            Check.Equal("", string.Join(" ", GpuBindGroupLayout.FindProblems(device, Repeat(External(0), 4))), "What is wrong with 4 external textures");
            Check.Equal("Its bindings take 17 slots in the stage Compute, and maxSampledTexturesPerShaderStage is 16.", string.Join(" ", GpuBindGroupLayout.FindProblems(device, [.. Repeat(External(0), 4), Texture(4)])), "What is wrong with one more texture");
        }

        AssertClean(backend);

        // With enough of these, the other two limits are the first to end.
        foreach ((uint samplers, uint buffers, string problem) in new[]
        {
            (17u, 20u, "Its bindings take 18 slots in the stage Compute, and maxSamplersPerShaderStage is 17."),
            (20u, 17u, "Its bindings take 18 slots in the stage Compute, and maxUniformBuffersPerShaderStage is 17."),
        })
        {
            (instance, device, backend) = OpenDevice(limits: new GpuSupportedLimits { MaxSampledTexturesPerShaderStage = 100, MaxSamplersPerShaderStage = samplers, MaxUniformBuffersPerShaderStage = buffers });
            using (instance)
            {
                Check.Equal("", string.Join(" ", GpuBindGroupLayout.FindProblems(device, Repeat(External(0), 17))), "What is wrong with 17 external textures");
                Check.Equal(problem, string.Join(" ", GpuBindGroupLayout.FindProblems(device, Repeat(External(0), 18))), "What is wrong with 18 of them");
            }

            AssertClean(backend);
        }
    }

    private static GpuPipelineLayout Pipeline(GpuDevice device, params GpuBindGroupLayout?[] groups) => device.CreatePipelineLayout(new GpuPipelineLayoutDescriptor { Label = "p", BindGroupLayouts = groups });

    private static void EqualLayoutsAreEquivalent()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // One of each kind, with nothing left at its default.
            GpuBindGroupLayoutEntry[] entries =
            [
                Buffer(0, GpuBufferBindingType.ReadOnlyStorage, Fragment, isDynamic: true, least: 16),
                Sampler(1, GpuSamplerBindingType.Comparison, Fragment),
                Texture(2, GpuTextureSampleType.Depth, GpuTextureViewDimension.Cube, stages: Fragment),
                Storage(3, R32Float, GpuStorageTextureAccess.ReadOnly, GpuTextureViewDimension.D3, Fragment),
                External(4, Fragment),
            ];
            GpuBindGroupLayout layout = Layout(device, entries);
            GpuBindGroupLayout same = device.CreateBindGroupLayout(new() { Label = "another one", Entries = [.. entries.Select(static entry => Copy(entry)).Reverse()] });
            Check.True(layout.IsEquivalentTo(layout) && layout.IsEquivalentTo(same) && same.IsEquivalentTo(layout), "Neither the order nor the label makes a difference.");
            Check.True(((BindGroupLayoutPlan)backend.Asked[0].Plan).Entries.SequenceEqual(((BindGroupLayoutPlan)backend.Asked[1].Plan).Entries), "To the backend they are equal as well.");

            // Every single thing about a binding does.
            GpuBindGroupLayoutEntry[] others =
            [
                entries[0] with { Binding = 5 },
                entries[0] with { Visibility = Compute },
                entries[0] with { Buffer = entries[0].Buffer! with { Type = GpuBufferBindingType.Uniform } },
                entries[0] with { Buffer = entries[0].Buffer! with { HasDynamicOffset = false } },
                entries[0] with { Buffer = entries[0].Buffer! with { MinBindingSize = 0 } },
                entries[1] with { Sampler = new() },
                entries[2] with { Texture = entries[2].Texture! with { SampleType = GpuTextureSampleType.Float } },
                entries[2] with { Texture = entries[2].Texture! with { ViewDimension = GpuTextureViewDimension.CubeArray } },
                entries[2] with { Texture = new() { SampleType = GpuTextureSampleType.Depth, Multisampled = true } },
                entries[3] with { StorageTexture = entries[3].StorageTexture! with { Format = R32Uint } },
                entries[3] with { StorageTexture = entries[3].StorageTexture! with { Access = GpuStorageTextureAccess.WriteOnly } },
                entries[3] with { StorageTexture = entries[3].StorageTexture! with { ViewDimension = GpuTextureViewDimension.D2 } },
                Texture(4, stages: Fragment),
            ];
            foreach (GpuBindGroupLayoutEntry other in others)
            {
                GpuBindGroupLayout different = Layout(device, [.. entries.Where(entry => entry.Binding != (other.Binding == 5 ? 0 : other.Binding)), other]);
                Check.True(different.IsValid && !layout.IsEquivalentTo(different) && !different.IsEquivalentTo(layout), $"A layout with {other} is another one.");
            }

            Check.True(!layout.IsEquivalentTo(Layout(device, entries[..4])) && !layout.IsEquivalentTo(Layout(device, [.. entries, Sampler(9)])), "So is one with less or more.");
            Check.True(Layout(device).IsEquivalentTo(Layout(device)), "Two empty ones are the same.");
        }

        AssertClean(backend);

        // The same once more, and not only another reference to it.
        static GpuBindGroupLayoutEntry Copy(GpuBindGroupLayoutEntry entry) => new()
        {
            Binding = entry.Binding,
            Visibility = entry.Visibility,
            Buffer = entry.Buffer is { } buffer ? buffer with { } : null,
            Sampler = entry.Sampler is { } sampler ? sampler with { } : null,
            Texture = entry.Texture is { } texture ? texture with { } : null,
            StorageTexture = entry.StorageTexture is { } storage ? storage with { } : null,
            ExternalTexture = entry.ExternalTexture is null ? null : new(),
        };
    }

    private static void PipelineLayoutIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBindGroupLayout first = Layout(device, Buffer(0)), second = Layout(device, Sampler(0)), empty = Layout(device);
            GpuPipelineLayout layout = device.CreatePipelineLayout(new() { Label = "p", BindGroupLayouts = [null, first, empty, second], ImmediateSize = 16 });
            Check.True(layout.IsValid && layout.Device == device, "It is valid, and belongs to its device.");
            Check.Equal((4, 16u), (layout.Groups.Count, layout.ImmediateSize), "How many groups there may be, and bytes of immediate data");
            Check.True(layout.Groups[0] is null && layout.Groups[1] == first && layout.Groups[2] is null && layout.Groups[3] == second, "An empty layout counts as none.");
            AssertPlan(16, null, first, null, second);

            // Nothing comes after the last one that has a binding.
            Check.True(Pipeline(device, first, null, empty, null).IsValid, "It is valid.");
            AssertPlan(0, first);
            Check.True(Pipeline(device, null, empty).IsValid && Pipeline(device).IsValid, "There need not be any group.");
            AssertPlan(0);
            Check.Throws<ArgumentNullException>(() => device.CreatePipelineLayout(null!), "No descriptor");
        }

        AssertClean(backend);

        void AssertPlan(uint immediateSize, params GpuBindGroupLayout?[] groups)
        {
            var plan = (PipelineLayoutPlan)backend.Asked[^1].Plan;
            Check.Equal(immediateSize, plan.ImmediateSize, "The immediate data that the backend was asked for");
            Check.True(plan.Groups.SequenceEqual(groups.Select(static group => (IGpuBackendBindGroupLayout?)group?.Entry!.Resource)), "The backend gets its own layouts, in the same places.");
        }
    }

    private static void PipelineLayoutsFollowTheRules()
    {
        var (instance, device, backend) = OpenDevice();
        var (elsewhere, stranger, _) = OpenDevice();
        using (elsewhere)
        using (instance)
        {
            GpuBindGroupLayout? invalid = null;
            ErrorOf(device, () => invalid = Layout(device, Buffer(1000)));
            foreach ((string problem, GpuPipelineLayoutDescriptor wrong, GpuPipelineLayoutDescriptor right) in new (string, GpuPipelineLayoutDescriptor, GpuPipelineLayoutDescriptor)[]
            {
                ("The bind group layout \"l\" is invalid.", Describe(0, Layout(device, Buffer(0)), invalid), Describe(0, Layout(device, Buffer(0)), Layout(device, Buffer(999)))),
                ("The bind group layout \"l\" belongs to another device.", Describe(0, null, Layout(stranger, Buffer(0))), Describe(0, null, Layout(device, Buffer(0)))),
                ("The bind group layout \"l\" belongs to another device.", Describe(0, Layout(stranger)), Describe(0, Layout(device))),
                ("It has 5 bind group layouts, and maxBindGroups is 4.", Describe(0, null, null, null, null, null), Describe(0, null, null, null, null)),
                ("Its immediate data has 68 bytes, and maxImmediateSize is 64.", Describe(68), Describe(64)),
                ("The size of its immediate data has to be a multiple of 4, and it is 6.", Describe(6), Describe(8)),
            })
            {
                GpuPipelineLayout? layout = null;
                int asked = backend.Asked.Count;
                Check.Equal(problem, string.Join(" ", GpuPipelineLayout.FindProblems(device, wrong)), "All that is wrong with a pipeline layout");
                Check.Equal($"The pipeline layout \"p\" could not be created. {problem}", ErrorOf(device, () => layout = device.CreatePipelineLayout(wrong)), "What the device says of it");
                Check.Equal((false, asked), (layout!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
                Check.Equal(null, ErrorOf(device, () => device.CreatePipelineLayout(right)), $"What is wrong with the counterpart to \"{problem}\"");
            }
        }

        AssertClean(backend);

        static GpuPipelineLayoutDescriptor Describe(uint immediateSize, params GpuBindGroupLayout?[] groups) => new() { Label = "p", BindGroupLayouts = groups, ImmediateSize = immediateSize };
    }

    private static GpuBindGroup Group(GpuDevice device, GpuBindGroupLayout layout, params GpuBindGroupEntry[] entries) => device.CreateBindGroup(Describe(layout, entries));

    private static GpuBindGroupDescriptor Describe(GpuBindGroupLayout layout, params GpuBindGroupEntry[] entries) => new() { Label = "g", Layout = layout, Entries = entries };

    private static void GroupIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer uniforms = BufferTests.Create(device, 1000, GpuBufferUsage.Uniform), numbers = BufferTests.Create(device, 1024, GpuBufferUsage.Storage);
            GpuSampler sampler = device.CreateSampler();
            GpuTexture picture = device.CreateTexture(TextureTests.Describe(16, 16, 6, levels: 5)), canvas = device.CreateTexture(TextureTests.Describe(usage: GpuTextureUsage.StorageBinding));
            GpuTexture video = device.CreateTexture(TextureTests.Describe(format: Bgra8Unorm));
            GpuTextureView cube = picture.CreateView(new() { Dimension = GpuTextureViewDimension.Cube }), painted = canvas.CreateView(), frame = video.CreateView();
            GpuBindGroupLayout layout = Layout(
                device,
                Buffer(0),
                Buffer(1),
                Buffer(2, GpuBufferBindingType.Storage),
                Buffer(10, GpuBufferBindingType.ReadOnlyStorage),
                Sampler(20),
                Texture(30, dimension: GpuTextureViewDimension.Cube),
                Texture(31, dimension: GpuTextureViewDimension.D2Array),
                Storage(40),
                External(50));

            // The order of the entries does not matter.
            GpuBindGroup group = Group(
                device, layout, new(50, frame), new(40, painted), new(31, picture), new(30, cube), new(20, sampler), new(10, new GpuBufferBinding(numbers, 512, 256)), new(2, new GpuBufferBinding(numbers, 768)), new(1, new GpuBufferBinding(uniforms, 256)),
                new(0, uniforms));
            Check.True(group.IsValid && group.Device == device && group.Layout == layout && group.Label == "g", "It is valid, and belongs to its device.");

            // The one texture that was given as such got a view for this.
            Check.Equal("a view, then the group", string.Join(", then ", backend.Asked.TakeLast(2).Select(static asked => asked.Plan is TextureViewPlan ? "a view" : asked.Plan is BindGroupPlan ? "the group" : "something else")), "What the backend was asked for last");
            var view = (TextureViewPlan)backend.Asked[^2].Plan;
            Check.Equal((Behind<IGpuBackendTexture>(picture), GpuTextureViewDimension.D2Array, new TextureRange(GpuTextureAspect.All, 0, 5, 0, 6)), (view.Texture, view.Dimension, view.Range), "The view of the texture");
            var plan = (BindGroupPlan)backend.Asked[^1].Plan;
            Check.True(plan.Layout == layout.Entry!.Resource, "The backend gets its own layout.");
            IGpuBackendTextureView made = plan.Resources[6].TextureView!;
            BoundResource[] expected =
            [
                new(Behind<IGpuBackendBuffer>(uniforms), 0, 1000),
                new(Behind<IGpuBackendBuffer>(uniforms), 256, 744),
                new(Behind<IGpuBackendBuffer>(numbers), 768, 256),
                new(Behind<IGpuBackendBuffer>(numbers), 512, 256),
                new(Behind<IGpuBackendSampler>(sampler)),
                new(Behind<IGpuBackendTextureView>(cube)),
                new(made),
                new(Behind<IGpuBackendTextureView>(painted)),
                new(Behind<IGpuBackendTextureView>(frame)),
            ];
            for (int i = 0; i < expected.Length; i++)
                Check.Equal(expected[i], plan.Resources[i], $"What the backend gets for entry {i}");
            Check.Equal((expected.Length, view), (plan.Resources.Count, ((FakeDevice.TextureView)made).Plan), "How many there are, and the view among them that was made for this");

            Check.Throws<ArgumentNullException>(() => device.CreateBindGroup(null!), "No descriptor");
        }

        AssertClean(backend);

        static T Behind<T>(GpuResource thing) => (T)thing.Entry!.Resource;
    }

    /// <summary>A rule for what goes into a binding.</summary>
    /// <param name="Problem">What the device says of a group that breaks it.</param>
    /// <param name="Entry">The binding, which has the number 3.</param>
    /// <param name="Wrong">Something that breaks this rule and no other.</param>
    /// <param name="Right">Something that differs only a little, and is right.</param>
    private sealed record GroupRule(string Problem, GpuBindGroupLayoutEntry Entry, Func<GpuDevice, GpuBindingResource> Wrong, Func<GpuDevice, GpuBindingResource> Right)
    {
        /// <summary>What the device has.</summary>
        public GpuFeatures Features { get; init; }

        /// <summary>What it has to have on top of that for the right one.</summary>
        public GpuFeatures Missing { get; init; }
    }

    private static void GroupsFollowTheRules()
    {
        const GpuTextureUsage Sampled = GpuTextureUsage.TextureBinding, Stored = GpuTextureUsage.StorageBinding, Rendered = GpuTextureUsage.RenderAttachment;
        const GpuTextureSampleType Unfilterable = GpuTextureSampleType.UnfilterableFloat;
        const GpuBufferUsage Uniform = GpuBufferUsage.Uniform, Storing = GpuBufferUsage.Storage;
        GpuBindGroupLayoutEntry storage = Buffer(3, GpuBufferBindingType.Storage), reading = Buffer(3, GpuBufferBindingType.ReadOnlyStorage);
        GroupRule[] rules =
        [
            new("Binding 3 takes a buffer, and it gets nothing.", Buffer(3), static _ => default, static device => NewBuffer(device, 16, Uniform)),
            new("Binding 3 takes a buffer, and it gets the sampler \"s\".", Buffer(3), static device => NewSampler(device), static device => NewBuffer(device, 16, Uniform)),
            new("Binding 3 takes a sampler, and it gets the buffer \"b\".", Sampler(3), static device => NewBuffer(device, 16, Uniform), static device => NewSampler(device)),
            new("Binding 3 takes a sampler, and it gets the texture view \"v\".", Sampler(3), static device => NewView(device, TextureTests.Describe()), static device => NewSampler(device)),
            new("Binding 3 takes a texture, and it gets the sampler \"s\".", Texture(3), static device => NewSampler(device), static device => NewView(device, TextureTests.Describe())),
            new("Binding 3 takes a texture, and it gets the buffer \"b\".", Storage(3), static device => NewBuffer(device, 16, Storing), static device => device.CreateTexture(TextureTests.Describe(usage: Stored))),
            new("Binding 3 takes a texture, and it gets the sampler \"s\".", External(3), static device => NewSampler(device), static device => device.CreateTexture(TextureTests.Describe())),

            new("The buffer \"b\" is invalid. It is to go into binding 3.", Buffer(3), static device => Break(device, () => NewBuffer(device, 1ul << 40, Uniform)), static device => NewBuffer(device, 16, Uniform)),
            new("The sampler \"s\" is invalid. It is to go into binding 3.", Sampler(3), static device => Break(device, () => NewSampler(device, new() { Label = "s", LodMinClamp = -1 })), static device => NewSampler(device)),
            new("The texture \"t\" is invalid. It is to go into binding 3.", Texture(3), static device => Break(device, () => device.CreateTexture(TextureTests.Describe(0))), static device => device.CreateTexture(TextureTests.Describe())),
            new("The texture view \"v\" is invalid. It is to go into binding 3.", Texture(3), static device => Break(device, () => NewView(device, TextureTests.Describe(0))), static device => NewView(device, TextureTests.Describe())),

            // Buffers
            new("Binding 3 takes a buffer with the usage Uniform, and the buffer \"b\" has Storage.", Buffer(3), static device => NewBuffer(device, 16, Storing), static device => NewBuffer(device, 16, Uniform | Storing)),
            new("Binding 3 takes a buffer with the usage Storage, and the buffer \"b\" has Uniform.", storage, static device => NewBuffer(device, 16, Uniform), static device => NewBuffer(device, 16, Uniform | Storing)),
            new("Binding 3 takes a buffer with the usage Storage, and the buffer \"b\" has Uniform.", reading, static device => NewBuffer(device, 16, Uniform), static device => NewBuffer(device, 16, Storing)),
            new("Binding 3 gets nothing of the buffer \"b\", which has 512 bytes, from 256 on.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), 256, 0), static device => Part(NewBuffer(device, 512, Uniform), 256, 1)),
            new("Binding 3 gets nothing of the buffer \"b\", which has 512 bytes, from 512 on.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), 512), static device => Part(NewBuffer(device, 513, Uniform), 512)),
            new("Binding 3 gets nothing of the buffer \"b\", which has 512 bytes, from 768 on.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), 768), static device => Part(NewBuffer(device, 769, Uniform), 768)),
            new("Binding 3 gets nothing of the buffer \"b\", which has 0 bytes, from 0 on.", Buffer(3), static device => NewBuffer(device, 0, Uniform), static device => NewBuffer(device, 1, Uniform)),
            new("Binding 3 gets 257 bytes from 256 on, and the buffer \"b\" has 512.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), 256, 257), static device => Part(NewBuffer(device, 512, Uniform), 256, 256)),
            new("Binding 3 gets 16 bytes from 768 on, and the buffer \"b\" has 512.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), 768, 16), static device => Part(NewBuffer(device, 784, Uniform), 768, 16)),

            // The sum of these two is 256, unless somebody is careful.
            new("Binding 3 gets 512 bytes from 18446744073709551360 on, and the buffer \"b\" has 512.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), ulong.MaxValue - 255, 512), static device => Part(NewBuffer(device, 512, Uniform), 0, 512)),
            new("Binding 3 takes 64 bytes at least, and it gets 60.", Buffer(3, least: 64), static device => NewBuffer(device, 60, Uniform), static device => NewBuffer(device, 64, Uniform)),
            new("Binding 3 gets 65537 bytes, and maxUniformBufferBindingSize is 65536.", Buffer(3), static device => NewBuffer(device, 65537, Uniform), static device => Part(NewBuffer(device, 65537, Uniform), 0, 65536)),
            new("Binding 3 gets 134217732 bytes, and maxStorageBufferBindingSize is 134217728.", storage, static device => NewBuffer(device, (1 << 27) + 4, Storing), static device => NewBuffer(device, 1 << 27, Storing)),
            new("Binding 3 gets the buffer \"b\" from 128 on, and that has to be a multiple of minUniformBufferOffsetAlignment, which is 256.", Buffer(3), static device => Part(NewBuffer(device, 512, Uniform), 128), static device => Part(NewBuffer(device, 512, Uniform), 256)),
            new("Binding 3 gets the buffer \"b\" from 128 on, and that has to be a multiple of minStorageBufferOffsetAlignment, which is 256.", reading, static device => Part(NewBuffer(device, 512, Storing), 128), static device => Part(NewBuffer(device, 512, Storing), 256)),
            new("Binding 3 is for a storage buffer, so it gets a multiple of 4 bytes, and not 6.", storage, static device => Part(NewBuffer(device, 16, Storing), 0, 6), static device => Part(NewBuffer(device, 16, Storing), 0, 8)),
            new("Binding 3 is for a storage buffer, so it gets a multiple of 4 bytes, and not 10.", reading, static device => NewBuffer(device, 10, Storing), static device => NewBuffer(device, 12, Storing)),

            // Samplers
            new("Binding 3 takes a sampler that does not compare, and the sampler \"s\" does.", Sampler(3), static device => NewSampler(device, new() { Label = "s", Compare = GpuCompareFunction.Less }), static device => NewSampler(device, new() { MagFilter = GpuFilterMode.Linear })),
            new("Binding 3 takes a sampler that does not compare, and the sampler \"s\" does.", Sampler(3, GpuSamplerBindingType.NonFiltering), static device => NewSampler(device, new() { Label = "s", Compare = GpuCompareFunction.Less }), static device => NewSampler(device)),
            new("Binding 3 takes a sampler that does not filter, and the sampler \"s\" does.", Sampler(3, GpuSamplerBindingType.NonFiltering), static device => NewSampler(device, new() { Label = "s", MagFilter = GpuFilterMode.Linear }), static device => NewSampler(device)),
            new("Binding 3 takes a sampler that compares, and the sampler \"s\" does not.", Sampler(3, GpuSamplerBindingType.Comparison), static device => NewSampler(device), static device => NewSampler(device, new() { Compare = GpuCompareFunction.Less, MagFilter = GpuFilterMode.Linear })),

            // Textures
            new("Binding 3 takes a texture with the usage TextureBinding, and the texture \"t\" has CopySrc.", Texture(3), static device => device.CreateTexture(TextureTests.Describe(usage: GpuTextureUsage.CopySrc)), static device => device.CreateTexture(TextureTests.Describe())),
            new("Binding 3 takes a texture with the usage TextureBinding, and the texture view \"v\" has CopySrc.", Texture(3), static device => NewView(device, TextureTests.Describe(usage: Sampled | GpuTextureUsage.CopySrc), new() { Label = "v", Usage = GpuTextureUsage.CopySrc }), static device => NewView(device, TextureTests.Describe(usage: Sampled | GpuTextureUsage.CopySrc))),
            new("Binding 3 takes a texture as Cube, and the texture view \"v\" is one as D2.", Texture(3, dimension: GpuTextureViewDimension.Cube), static device => NewView(device, TextureTests.Describe()), static device => NewView(device, TextureTests.Describe(16, 16, 6), new() { Dimension = GpuTextureViewDimension.Cube })),
            new("Binding 3 takes a texture as D2, and the texture \"t\" is one as D2Array.", Texture(3), static device => device.CreateTexture(TextureTests.Describe(16, 16, 2)), static device => device.CreateTexture(TextureTests.Describe(16, 16, 1))),
            new("Binding 3 takes a texture with one sample of each texel, and the texture \"t\" has 4.", Texture(3), static device => device.CreateTexture(TextureTests.Describe(usage: Sampled | Rendered, samples: 4)), static device => device.CreateTexture(TextureTests.Describe(usage: Sampled | Rendered))),
            new("Binding 3 takes a texture with several samples of each texel, and the texture \"t\" has 1.", Texture(3, Unfilterable, isMultisampled: true), static device => device.CreateTexture(TextureTests.Describe(usage: Sampled | Rendered)), static device => device.CreateTexture(TextureTests.Describe(usage: Sampled | Rendered, samples: 4))),
            new("Binding 3 takes the sample type Float, which the format R32Uint does not have.", Texture(3), static device => device.CreateTexture(TextureTests.Describe(format: R32Uint)), static device => device.CreateTexture(TextureTests.Describe(format: R16Float))),
            new("Binding 3 takes the sample type Float, which the format R32Float does not have on a device without float32-filterable.", Texture(3), static device => device.CreateTexture(TextureTests.Describe(format: R32Float)), static device => device.CreateTexture(TextureTests.Describe(format: R32Float))) { Missing = GpuFeatures.Float32Filterable },
            new("Binding 3 takes the sample type Depth, which the format R32Float does not have.", Texture(3, GpuTextureSampleType.Depth), static device => device.CreateTexture(TextureTests.Describe(format: R32Float)), static device => device.CreateTexture(TextureTests.Describe(format: Depth32Float))),
            new("Binding 3 takes either depth or stencil, and the texture \"t\" shows both.", Texture(3, GpuTextureSampleType.Depth), static device => device.CreateTexture(TextureTests.Describe(format: Depth24PlusStencil8)), static device => NewView(device, TextureTests.Describe(format: Depth24PlusStencil8), new() { Aspect = GpuTextureAspect.DepthOnly })),

            // Storage textures
            new("Binding 3 takes a texture with the usage StorageBinding, and the texture \"t\" has TextureBinding.", Storage(3), static device => device.CreateTexture(TextureTests.Describe()), static device => device.CreateTexture(TextureTests.Describe(usage: Stored))),
            new("Binding 3 takes a texture as D3, and the texture \"t\" is one as D2.", Storage(3, dimension: GpuTextureViewDimension.D3), static device => device.CreateTexture(TextureTests.Describe(usage: Stored)), static device => device.CreateTexture(TextureTests.Describe(usage: Stored, dimension: GpuTextureDimension.D3))),
            new("Binding 3 takes the format Rgba8Unorm, and the texture \"t\" has Rgba8Uint.", Storage(3), static device => device.CreateTexture(TextureTests.Describe(usage: Stored, format: Rgba8Uint)), static device => device.CreateTexture(TextureTests.Describe(usage: Stored))),
            new("Binding 3 takes one mip level, and the texture \"t\" shows 2.", Storage(3), static device => device.CreateTexture(TextureTests.Describe(usage: Stored, levels: 2)), static device => NewView(device, TextureTests.Describe(usage: Stored, levels: 2), new() { BaseMipLevel = 1 })),
            new("Binding 3 is for a storage texture, so the swizzle has to be rgba, and that of the texture view \"v\" is bgra.", Storage(3), static device => NewView(device, TextureTests.Describe(usage: Stored), new() { Label = "v", Swizzle = "bgra" }), static device => NewView(device, TextureTests.Describe(usage: Stored))) { Features = GpuFeatures.TextureComponentSwizzle },

            // Plain textures in the place of external ones
            new("Binding 3 takes a texture with the usage TextureBinding, and the texture \"t\" has StorageBinding.", External(3), static device => device.CreateTexture(TextureTests.Describe(usage: Stored)), static device => device.CreateTexture(TextureTests.Describe())),
            new("Binding 3 takes a texture as D2, and the texture \"t\" is one as D2Array.", External(3), static device => device.CreateTexture(TextureTests.Describe(16, 16, 2)), static device => NewView(device, TextureTests.Describe(16, 16, 2), new() { Dimension = GpuTextureViewDimension.D2 })),
            new("Binding 3 takes a texture with one sample of each texel, and the texture \"t\" has 4.", External(3), static device => device.CreateTexture(TextureTests.Describe(usage: Sampled | Rendered, samples: 4)), static device => device.CreateTexture(TextureTests.Describe(format: Bgra8Unorm))),
            new("Binding 3 takes the format Rgba8Unorm or Bgra8Unorm or Rgba16Float, and the texture \"t\" has Rgba8UnormSrgb.", External(3), static device => device.CreateTexture(TextureTests.Describe(format: Rgba8UnormSrgb)), static device => device.CreateTexture(TextureTests.Describe(format: Rgba16Float))),
            new("Binding 3 takes one mip level, and the texture \"t\" shows 5.", External(3), static device => device.CreateTexture(TextureTests.Describe(levels: 5)), static device => NewView(device, TextureTests.Describe(levels: 5), new() { MipLevelCount = 1, Swizzle = "bgra" })) { Features = GpuFeatures.TextureComponentSwizzle },
        ];

        foreach (GroupRule rule in rules)
        {
            var (instance, device, backend) = OpenDevice(rule.Features);
            using (instance)
                AssertWrong(device, backend, rule.Problem, Describe(Layout(device, rule.Entry), new GpuBindGroupEntry(3, rule.Wrong(device))));
            AssertClean(backend);
            (instance, device, backend) = OpenDevice(rule.Features | rule.Missing);
            using (instance)
                AssertRight(device, rule.Problem, Describe(Layout(device, rule.Entry), new GpuBindGroupEntry(3, rule.Right(device))));
            AssertClean(backend);
        }

        // Then those about the group as a whole, and about other devices.
        var (home, here, asked) = OpenDevice();
        var (elsewhere, there, _) = OpenDevice();
        using (elsewhere)
        using (home)
        {
            GpuSampler sampler = NewSampler(here), stranger = NewSampler(there);
            GpuBindGroupLayout two = Layout(here, Sampler(0), Sampler(5)), invalid = Break(here, () => Layout(here, Sampler(1000)));
            foreach ((string problem, GpuBindGroupDescriptor wrong, GpuBindGroupDescriptor right) in new[]
            {
                ("The number of its entries is 1, and that of its layout is 2.", Describe(two, new GpuBindGroupEntry(0, sampler)), Describe(two, new(0, sampler), new(5, sampler))),
                ("It has more than one entry for binding 5.", Describe(two, new(5, sampler), new(5, sampler)), Describe(two, new(5, sampler), new(0, sampler))),
                ("Its layout has no binding 4.", Describe(two, new(0, sampler), new(4, sampler)), Describe(two, new(0, sampler), new(5, sampler))),
                ("The bind group layout \"l\" is invalid.", Describe(invalid, new GpuBindGroupEntry(0, sampler)), Describe(Layout(here, Sampler(0)), new GpuBindGroupEntry(0, sampler))),
                ("The bind group layout \"l\" belongs to another device.", Describe(Layout(there, Sampler(0)), new GpuBindGroupEntry(0, sampler)), Describe(Layout(here, Sampler(0)), new GpuBindGroupEntry(0, sampler))),
                ("The sampler \"s\" belongs to another device. It is to go into binding 5.", Describe(two, new(0, sampler), new(5, stranger)), Describe(two, new(0, sampler), new(5, sampler))),
            })
            {
                AssertWrong(here, asked, problem, wrong);
                AssertRight(here, problem, right);
            }
        }

        AssertClean(asked);

        static void AssertWrong(GpuDevice device, FakeDevice backend, string problem, GpuBindGroupDescriptor wrong)
        {
            GpuBindGroup? group = null;
            int asked = backend.Asked.Count;
            Check.Equal(problem, string.Join(" ", GpuBindGroup.FindProblems(device, wrong)), "All that is wrong with a group");
            Check.Equal($"The bind group \"g\" could not be created. {problem}", ErrorOf(device, () => group = device.CreateBindGroup(wrong)), "What the device says of it");
            Check.Equal((false, asked), (group!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
        }

        static void AssertRight(GpuDevice device, string problem, GpuBindGroupDescriptor right) =>
            Check.Equal(null, ErrorOf(device, () => Check.True(device.CreateBindGroup(right).IsValid, "It is valid.")), $"What is wrong with the counterpart to \"{problem}\"");

        static GpuBuffer NewBuffer(GpuDevice device, ulong size, GpuBufferUsage usage) => device.CreateBuffer(new GpuBufferDescriptor { Label = "b", Size = size, Usage = usage });

        static GpuBufferBinding Part(GpuBuffer buffer, ulong offset, ulong? size = null) => new(buffer, offset, size);

        static GpuSampler NewSampler(GpuDevice device, GpuSamplerDescriptor? descriptor = null) => device.CreateSampler(descriptor ?? new GpuSamplerDescriptor { Label = "s" });

        static GpuTextureView NewView(GpuDevice device, GpuTextureDescriptor texture, GpuTextureViewDescriptor? view = null) => device.CreateTexture(texture).CreateView(view ?? new GpuTextureViewDescriptor { Label = "v" });

        // The error about the thing itself is not what these are about.
        static T Break<T>(GpuDevice device, Func<T> create)
            where T : GpuResource
        {
            T? thing = null;
            ErrorOf(device, () => thing = create());
            Check.True(!thing!.IsValid, "It is invalid.");
            return thing;
        }
    }

    private static void SampleTypesGoWithFormats()
    {
        const GpuTextureSampleType Float = GpuTextureSampleType.Float, Unfilterable = GpuTextureSampleType.UnfilterableFloat, Depth = GpuTextureSampleType.Depth, Sint = GpuTextureSampleType.Sint, Uint = GpuTextureSampleType.Uint;
        const GpuTextureAspect All = GpuTextureAspect.All, DepthOnly = GpuTextureAspect.DepthOnly, StencilOnly = GpuTextureAspect.StencilOnly;

        // Some of each kind, from the tables of the specification: https://www.w3.org/TR/webgpu/#texture-format-caps.
        (GpuTextureFormat Format, GpuTextureAspect Aspect, GpuTextureSampleType[] Types)[] formats =
        [
            (R8Unorm, All, [Float, Unfilterable]),
            (Rgba8UnormSrgb, All, [Float, Unfilterable]),
            (Rgba16Float, All, [Float, Unfilterable]),
            (Rgb9e5Ufloat, All, [Float, Unfilterable]),
            (Bc1RgbaUnorm, All, [Float, Unfilterable]),
            (R32Float, All, [Unfilterable]),
            (Rgba32Float, All, [Unfilterable]),
            (R8Sint, All, [Sint]),
            (Rgba32Sint, All, [Sint]),
            (R8Uint, All, [Uint]),
            (Rgb10a2Uint, All, [Uint]),
            (Depth16Unorm, All, [Depth, Unfilterable]),
            (Depth24Plus, All, [Depth, Unfilterable]),
            (Depth32Float, DepthOnly, [Depth, Unfilterable]),
            (Stencil8, All, [Uint]),
            (Depth24PlusStencil8, DepthOnly, [Depth, Unfilterable]),
            (Depth24PlusStencil8, StencilOnly, [Uint]),
            (Depth24PlusStencil8, All, []),
        ];
        foreach (GpuFeatures features in new[] { GpuFeatures.TextureCompressionBc, GpuFeatures.TextureCompressionBc | GpuFeatures.Float32Filterable })
        {
            var (instance, device, backend) = OpenDevice(features);
            using (instance)
            {
                foreach ((GpuTextureFormat format, GpuTextureAspect aspect, GpuTextureSampleType[] types) in formats)
                {
                    GpuTextureView view = device.CreateTexture(TextureTests.Describe(format: format)).CreateView(new() { Aspect = aspect });
                    foreach (GpuTextureSampleType type in Enum.GetValues<GpuTextureSampleType>())
                    {
                        bool isRight = types.Contains(type) || (type == Float && format is R32Float or Rgba32Float && features.HasFlag(GpuFeatures.Float32Filterable));
                        Check.Equal(isRight, ErrorOf(device, () => Group(device, Layout(device, Texture(0, type)), new GpuBindGroupEntry(0, view))) is null, $"Whether {aspect} of {format} is {type}, with {features}");
                    }
                }
            }

            AssertClean(backend);
        }
    }

    /// <summary>Puts a sampler or a view into a group of its own, whether that can be used or not.</summary>
    public static GpuBindGroup Wrap(GpuResource thing) =>
        thing is GpuTextureView view ? Group(thing.Device, Layout(thing.Device, Texture(0, dimension: view.Shape.Dimension)), new GpuBindGroupEntry(0, view))
        : Group(thing.Device, Layout(thing.Device, Sampler(0)), new GpuBindGroupEntry(0, (GpuSampler)thing));

    /// <summary>Has the GPU use a group in a dispatch.</summary>
    /// <returns>The number of the submission.</returns>
    public static ulong Use(GpuDevice device, GpuBindGroup group)
    {
        CommandStream stream = device.Resources!.Streams.Rent();
        stream.BeginComputePass("");
        foreach (GroupBinding binding in group.Bindings)
        {
            if (binding.Buffer is { } buffer)
                stream.UseBuffer(buffer, binding.Entry.Buffer!.Type == GpuBufferBindingType.Uniform ? ResourceUses.Uniform : ResourceUses.Storage);
            if (binding.TextureView is { } view)
                stream.UseTexture(view.Texture, view.Shape.Range, binding.Entry.StorageTexture is null ? ResourceUses.Sampled : ResourceUses.Storage);
        }

        stream.SetBindGroup(0, group, []);
        stream.DispatchWorkgroups(1, 1, 1);
        stream.EndComputePass();
        return device.Queue.Submit(stream);
    }

    private static void GroupHoldsOnToItsThings()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            var held = new GpuBindGroup?[1];
            Make(device, held);
            Collect();
            Check.Equal("", string.Join(' ', backend.Returned), "What has gone back while somebody has the group");

            // Now only the GPU uses it. The stream names the group, and not the sampler and the view in it.
            UseAndDrop(device, held);
            Collect();
            Check.Equal("", string.Join(' ', backend.Returned), "What has gone back while the GPU uses the group");
            backend.Finish(1);
            Collect();
            Check.Equal("b g l s t v", string.Join(' ', backend.Returned.Order()), "What has gone back once nobody needs the group");

            void Collect()
            {
                // What the GPU has finished with is let go first, and what was dropped is found then.
                instance.Sweep();
                CollectGarbage();
                instance.Sweep();
            }
        }

        AssertClean(backend);

        // Neither of these is inlined, so that nothing of this method keeps the group alive.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Make(GpuDevice device, GpuBindGroup?[] held) => held[0] = Group(
            device,
            Layout(device, Buffer(0), Sampler(1), Texture(2)),
            new(0, device.CreateBuffer(new GpuBufferDescriptor { Label = "b", Size = 16, Usage = GpuBufferUsage.Uniform })),
            new(1, device.CreateSampler(new GpuSamplerDescriptor { Label = "s" })),
            new(2, device.CreateTexture(TextureTests.Describe()).CreateView(new GpuTextureViewDescriptor { Label = "v" })));

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void UseAndDrop(GpuDevice device, GpuBindGroup?[] held)
        {
            Use(device, held[0]!);
            held[0] = null;
        }
    }

    private static void HollowGroupsStayInTheCore()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuBuffer buffer = BufferTests.Create(device, 16, GpuBufferUsage.Uniform);
            GpuTexture texture = device.CreateTexture(TextureTests.Describe());
            GpuTextureView view = texture.CreateView();
            GpuBindGroupLayout forBuffer = Layout(device, Buffer(0)), forTexture = Layout(device, Texture(0));
            GpuBindGroup before = Group(device, forBuffer, new GpuBindGroupEntry(0, buffer));
            int asked = backend.Asked.Count;
            buffer.Destroy();
            texture.Destroy();
            Check.Equal(null, ErrorOf(device, () =>
            {
                GpuBindGroup[] hollow =
                [
                    Group(device, forBuffer, new GpuBindGroupEntry(0, buffer)),
                    Group(device, forTexture, new GpuBindGroupEntry(0, view)),
                    Group(device, forTexture, new GpuBindGroupEntry(0, texture)),
                    Group(device, Layout(device)),
                ];
                Check.True(before.IsValid && hollow.All(static group => group.IsValid), "All of them are valid. It is the queue that refuses those with something destroyed.");
            }), "What is wrong with them");
            Check.Equal(asked, backend.Asked.Count, "What the backend was asked for");
        }

        AssertClean(backend);
    }

    private static void GroupsMayFail()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuTexture texture = device.CreateTexture(TextureTests.Describe());
            GpuBindGroupLayout layout = Layout(device, Texture(0));
            GpuBindGroup? group = null;

            // There is no memory for the view that the texture is to get, and so there is none to put into the group.
            backend.Failure = CreationFailure.OutOfMemory;
            string? validation = ErrorOf(device, () => Check.Equal(
                "The texture view without a label could not be created. There is not enough memory.",
                ErrorOf(device, () => group = Group(device, layout, new GpuBindGroupEntry(0, texture)), GpuErrorFilter.OutOfMemory),
                "What the device says of the memory"));
            Check.Equal(("The bind group \"g\" could not be created. The texture view without a label is invalid.", false), (validation, group!.IsValid), "What it says of the group, and whether that is valid");

            GpuTextureView? view = null;
            backend.Failure = null;
            Check.Equal(null, ErrorOf(device, () => view = texture.CreateView()), "What is wrong with a view when there is memory");
            backend.Failure = CreationFailure.OutOfMemory;
            Check.Equal("The bind group \"g\" could not be created. There is not enough memory.", ErrorOf(device, () => group = Group(device, layout, new GpuBindGroupEntry(0, view!)), GpuErrorFilter.OutOfMemory), "What is wrong with a group without memory");
            Check.Equal("The bind group layout \"l\" could not be created. There is not enough memory.", ErrorOf(device, () => Layout(device, Sampler(0)), GpuErrorFilter.OutOfMemory), "What is wrong with a layout without memory");
            Check.Equal("The pipeline layout \"p\" could not be created. There is not enough memory.", ErrorOf(device, () => Pipeline(device), GpuErrorFilter.OutOfMemory), "What is wrong with a pipeline layout without memory");
            backend.Failure = null;

            device.Destroy();
            int asked = backend.Asked.Count;
            Check.Equal(null, ErrorOf(device, () =>
            {
                Check.True(!Layout(device, Sampler(0)).IsValid && !Layout(device).IsValid && !Pipeline(device, layout).IsValid && !Pipeline(device).IsValid, "No layout of a lost device is valid.");
                Check.True(!Group(device, layout, new GpuBindGroupEntry(0, view!)).IsValid && !Group(device, Layout(device)).IsValid, "Nor is a group.");
            }), "What is wrong with that");
            Check.Equal(asked, backend.Asked.Count, "What the backend was asked for");
        }

        AssertClean(backend);
    }

    private static void TestBackendNoticesMistakes()
    {
        AssertNoticed("x was to be a layout of nothing.", static device => PlanLayout(device));
        AssertNoticed("x was to have its bindings out of order.", static device => PlanLayout(device, Sampler(1), Sampler(0)));
        AssertNoticed("x was to have its bindings out of order.", static device => PlanLayout(device, Sampler(1), Sampler(1)));
        AssertNoticed("x was to have a binding for something that a backend does not know.", static device => PlanLayout(device, External(0)));
        AssertNoticed("x was to have a binding for something that a backend does not know.", static device => PlanLayout(device, Entry(0)));

        AssertNoticed("", static device => PlanGroup(device, Layout(device, Sampler(0)), new BoundResource(NewSampler(device))));
        AssertNoticed("x was to have 0 things for 1 bindings.", static device => PlanGroup(device, Layout(device, Sampler(0))));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device => PlanGroup(device, Layout(device, Buffer(7)), new BoundResource(NewSampler(device))));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device => PlanGroup(device, Layout(device, Sampler(7)), new BoundResource(NewBuffer(device), 0, 16)));
        AssertNoticed("", static device => PlanGroup(device, Layout(device, Buffer(7)), new BoundResource(NewBuffer(device), 0, 16)));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device => PlanGroup(device, Layout(device, Buffer(7)), new BoundResource(NewBuffer(device), 0, 0)));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device => PlanGroup(device, Layout(device, Buffer(7)), new BoundResource(NewBuffer(device), 4, 16)));
        AssertNoticed("", static device => PlanGroup(device, Layout(device, Texture(7)), new BoundResource(NewView(device))));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device => PlanGroup(device, Layout(device, Storage(7)), new BoundResource(NewView(device))));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device => PlanGroup(device, Layout(device, Texture(7, dimension: GpuTextureViewDimension.D2Array)), new BoundResource(NewView(device))));
        AssertNoticed("x was to have something in binding 7 that has no place there.", static device =>
        {
            GpuTexture texture = device.CreateTexture(TextureTests.Describe());
            GpuTextureView view = texture.CreateView();
            texture.Destroy();
            PlanGroup(device, Layout(device, Texture(7)), new BoundResource((IGpuBackendTextureView)view.Entry!.Resource));
        });

        AssertNoticed("", static device => PlanPipeline(device, 4, null, Layout(device, Sampler(0))));
        AssertNoticed("x was to end with no group.", static device => PlanPipeline(device, 0, Layout(device, Sampler(0)), null));
        AssertNoticed("x was to have 6 bytes of immediate data.", static device => PlanPipeline(device, 6));

        static void PlanLayout(GpuDevice device, params GpuBindGroupLayoutEntry[] entries) =>
            Thing.Make(device, "x", new BindGroupLayoutPlan(entries), static (backend, plan, label) => backend.CreateBindGroupLayout(plan, label));

        static void PlanGroup(GpuDevice device, GpuBindGroupLayout layout, params BoundResource[] resources) =>
            Thing.Make(device, "x", new BindGroupPlan((IGpuBackendBindGroupLayout)layout.Entry!.Resource, resources), static (backend, plan, label) => backend.CreateBindGroup(plan, label));

        static void PlanPipeline(GpuDevice device, uint immediateSize, params GpuBindGroupLayout?[] groups) =>
            Thing.Make(device, "x", new PipelineLayoutPlan([.. groups.Select(static group => (IGpuBackendBindGroupLayout?)group?.Entry!.Resource)], immediateSize), static (backend, plan, label) => backend.CreatePipelineLayout(plan, label));

        static IGpuBackendSampler NewSampler(GpuDevice device) => (IGpuBackendSampler)device.CreateSampler().Entry!.Resource;

        static IGpuBackendBuffer NewBuffer(GpuDevice device) => (IGpuBackendBuffer)BufferTests.Create(device, 16, GpuBufferUsage.Uniform).Entry!.Resource;

        static IGpuBackendTextureView NewView(GpuDevice device) => (IGpuBackendTextureView)device.CreateTexture(TextureTests.Describe()).CreateView().Entry!.Resource;

        static void AssertNoticed(string complaint, Action<GpuDevice> mistake)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
                mistake(device);
            Check.Equal(complaint, string.Join(' ', backend.Complaints), "Complaints of the backend");
        }
    }
}
