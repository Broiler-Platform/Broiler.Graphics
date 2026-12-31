using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.GpuFeatures;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Limits and features: what adapters offer, and what devices get.</summary>
internal static class CapabilityTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a device that asks for nothing gets the defaults, whatever the adapter has", DeviceGetsDefaults));
        tests.Add(("a device gets the features it asks for, with what they require, and no others", FeaturesBringWhatTheyRequire));
        tests.Add(("a feature that the adapter lacks is refused by its name", MissingFeatureIsRefused));
        tests.Add(("each limit can be raised as far as the adapter goes, and is never below the default", LimitsAreRaisedWithinTheAdapter));
        tests.Add(("an alignment has to be a power of 2", AlignmentsArePowersOfTwo));
        tests.Add(("the vertex and the fragment stage have the limits of every stage", StagesHaveTheSameLimits));
        tests.Add(("a request that was refused does not use the adapter up", RefusedRequestLeavesTheAdapter));
        tests.Add(("an adapter that breaks a guarantee is not offered, and the log says which", BrokenGuaranteesAreNoticed));
        tests.Add(("the table has every texture format in its place", FormatsAreInTheirPlace));
        tests.Add(("the table says what the specification says about some formats", FormatsAreAsSpecified));
        tests.Add(("every storage texture can be written, whatever else shaders can do with it", StorageTexturesCanBeWritten));
    }

    /// <summary>A backend whose adapters have more than they need.</summary>
    private static FakeBackend Rich() => new()
    {
        Features = TextureCompressionBc | TextureFormatsTier2 | TextureFormatsTier1 | Rg11b10UfloatRenderable | ShaderF16,
        Limits = new GpuSupportedLimits { MaxTextureDimension2D = 16384, MaxBufferSize = 1UL << 32, MinUniformBufferOffsetAlignment = 64 },
    };

    private static void DeviceGetsDefaults()
    {
        FakeBackend backend = Rich();
        using var instance = Open(backend);
        GpuAdapter adapter = Request(instance)!;
        Check.Equal(backend.Features | CoreFeaturesAndLimits, adapter.Features, "The features of the adapter");
        Check.Equal((16384u, 1UL << 32, 64u), (adapter.Limits.MaxTextureDimension2D, adapter.Limits.MaxBufferSize, adapter.Limits.MinUniformBufferOffsetAlignment), "The limits of the adapter that are not the defaults");

        GpuDevice device = Device(adapter, new GpuDeviceDescriptor { Label = "plain" });
        Check.Equal(CoreFeaturesAndLimits, device.Features, "The features of the device");
        AssertLimits(new GpuSupportedLimits(), device.Limits);
        Check.Equal(("plain", device.Features, device.Limits), (backend.Devices[0].Label, backend.Devices[0].Plan.Features, backend.Devices[0].Plan.Limits), "What the backend was asked for");

        Check.Equal(new GpuAdapterInfo { IsFallbackAdapter = false }, device.AdapterInfo, "What the device says about its adapter");
        using var software = Open(new FakeBackend(isFallback: true));
        Check.True(Request(software)!.Info.IsFallbackAdapter, "A fallback adapter says so.");
    }

    private static void FeaturesBringWhatTheyRequire()
    {
        using var instance = Open(Rich());
        Check.Equal(CoreFeaturesAndLimits | ShaderF16, RequestDevice(ShaderF16).Features, "The features of a device that asks for one");
        Check.Equal(
            CoreFeaturesAndLimits | TextureFormatsTier2 | TextureFormatsTier1 | Rg11b10UfloatRenderable,
            RequestDevice(TextureFormatsTier2).Features,
            "The features of a device that asks for one that requires another, which requires a third");

        GpuDevice RequestDevice(GpuFeatures features) => Device(Request(instance), new GpuDeviceDescriptor { RequiredFeatures = features });
    }

    private static void MissingFeatureIsRefused()
    {
        using var instance = Open(Rich());
        AssertRefused<ArgumentException>(
            "This adapter lacks a feature that is required: timestamp-query, subgroups.",
            Request(instance)!, new GpuDeviceDescriptor { RequiredFeatures = ShaderF16 | Subgroups | TimestampQuery });
    }

    private static void LimitsAreRaisedWithinTheAdapter()
    {
        var defaults = new GpuSupportedLimits();
        foreach (GpuLimit limit in Enum.GetValues<GpuLimit>())
        {
            // An adapter that is better in this one, and in those that it cannot do without.
            ulong best = GpuSupportedLimits.IsAlignment(limit) ? defaults[limit] / 4 : defaults[limit] * 4;
            using var instance = Open(new FakeBackend { Limits = Raise(limit, best) });
            string name = GpuSupportedLimits.NameOf(limit);

            Check.Equal(best, Request(best), $"{name} at its best");
            ulong between = GpuSupportedLimits.IsAlignment(limit) ? best * 2 : best / 2;
            Check.Equal(between, Request(between), $"{name} between the default and the best");
            ulong worse = GpuSupportedLimits.IsAlignment(limit) ? defaults[limit] * 2 : defaults[limit] - 1;
            Check.Equal(defaults[limit], Request(worse), $"{name} below the default");
            ulong beyond = GpuSupportedLimits.IsAlignment(limit) ? best / 2 : best + 1;
            AssertRefused<InvalidOperationException>(
                $"{name} is {best} at best on this adapter, and {beyond} is required.", Setup.Request(instance)!, Require(limit, beyond));

            ulong Request(ulong value) => Device(Setup.Request(instance), Require(limit, value)).Limits[limit];
        }

        static GpuSupportedLimits Raise(GpuLimit limit, ulong value) => new()
        {
            MaxBufferSize = 1UL << 40,
            MaxBindGroupsPlusVertexBuffers = 100,
            MaxBindingsPerBindGroup = 4000,
            MaxComputeInvocationsPerWorkgroup = 1024,

            // An adapter has more for one stage only if it has more for every stage.
            [limit switch
            {
                GpuLimit.MaxStorageBuffersInVertexStage or GpuLimit.MaxStorageBuffersInFragmentStage => GpuLimit.MaxStorageBuffersPerShaderStage,
                GpuLimit.MaxStorageTexturesInVertexStage or GpuLimit.MaxStorageTexturesInFragmentStage => GpuLimit.MaxStorageTexturesPerShaderStage,
                _ => limit,
            }] = value,
        };
    }

    private static void AlignmentsArePowersOfTwo()
    {
        using var instance = Open(Rich());
        foreach (ulong value in (ulong[])[0, 96, 300, 1UL << 32, ulong.MaxValue])
        {
            AssertRefused<InvalidOperationException>(
                $"minUniformBufferOffsetAlignment has to be a power of 2 that fits into 32 bits, and {value} is required.",
                Request(instance)!, Require(GpuLimit.MinUniformBufferOffsetAlignment, value));
        }
    }

    private static void StagesHaveTheSameLimits()
    {
        using var instance = Open(new FakeBackend { Limits = new GpuSupportedLimits { MaxStorageBuffersPerShaderStage = 16, MaxStorageTexturesPerShaderStage = 12 } });
        GpuAdapter adapter = Request(instance)!;
        Check.Equal((16u, 16u, 12u, 12u), Stages(adapter.Limits), "The limits of the adapter for one stage");

        // What a backend reports for one stage does not make every stage better.
        using var odd = Open(new FakeBackend { Limits = new GpuSupportedLimits { MaxStorageBuffersPerShaderStage = 10, MaxStorageBuffersInVertexStage = 16 } });
        Check.Equal((10u, 10u, 4u, 4u), Stages(Request(odd)!.Limits), "The limits of an adapter that reports more for one stage");

        // Asking for more in one stage gives more in all of them.
        GpuDevice device = Device(adapter, new GpuDeviceDescriptor
        {
            RequiredLimits = new() { MaxStorageBuffersInVertexStage = 10, MaxStorageTexturesPerShaderStage = 6 },
        });
        Check.Equal((10u, 10u, 6u, 6u), Stages(device.Limits), "The limits of the device for one stage");
        Check.Equal((10u, 6u), (device.Limits.MaxStorageBuffersPerShaderStage, device.Limits.MaxStorageTexturesPerShaderStage), "The limits of the device for every stage");

        static (uint, uint, uint, uint) Stages(GpuSupportedLimits limits) =>
            (limits.MaxStorageBuffersInVertexStage, limits.MaxStorageBuffersInFragmentStage, limits.MaxStorageTexturesInVertexStage, limits.MaxStorageTexturesInFragmentStage);
    }

    private static void RefusedRequestLeavesTheAdapter()
    {
        FakeBackend backend = Rich();
        using var instance = Open(backend);
        GpuAdapter adapter = Request(instance)!;
        Check.Throws<ArgumentException>(() => Device(adapter, new GpuDeviceDescriptor { RequiredFeatures = Subgroups }), "A feature that is missing");
        Check.Throws<InvalidOperationException>(() => Device(adapter, Require(GpuLimit.MaxBindGroups, 5)), "A limit beyond the adapter");
        Check.Equal(0, backend.Devices.Count, "Devices of the backend");
        Check.True(Device(adapter).IsValid, "It still gives its device.");
    }

    private static void BrokenGuaranteesAreNoticed()
    {
        const string Compression = "It has neither texture-compression-bc nor both of texture-compression-etc2 and texture-compression-astc.";
        AssertOffered(TextureCompressionBc);
        AssertOffered(TextureCompressionEtc2 | TextureCompressionAstc);
        AssertLeftOut(Compression, None);
        AssertLeftOut(Compression, TextureCompressionEtc2);
        AssertLeftOut(Compression, TextureCompressionAstc);
        AssertLeftOut("Its features require others that it lacks: rg11b10ufloat-renderable, texture-formats-tier1.", TextureCompressionBc | TextureFormatsTier2);

        var defaults = new GpuSupportedLimits();
        foreach (GpuLimit limit in Enum.GetValues<GpuLimit>().Except([GpuLimit.MaxBufferSize, GpuLimit.MaxComputeWorkgroupSizeX, GpuLimit.MaxComputeWorkgroupSizeY, GpuLimit.MaxComputeInvocationsPerWorkgroup]))
        {
            ulong worse = GpuSupportedLimits.IsAlignment(limit) ? defaults[limit] * 2 : defaults[limit] - 4;
            AssertBroken($"{GpuSupportedLimits.NameOf(limit)} is {worse} and falls short of the default, {defaults[limit]}.", (limit, worse));
        }

        AssertBroken("maxBufferSize is 268435452 and falls short of the default, 268435456.", (GpuLimit.MaxBufferSize, (256 << 20) - 4));
        AssertBroken("minUniformBufferOffsetAlignment is 100 and no power of 2.", (GpuLimit.MinUniformBufferOffsetAlignment, 100));
        AssertBroken("minStorageBufferOffsetAlignment is 16 and below 32.", (GpuLimit.MinStorageBufferOffsetAlignment, 16));
        AssertBroken("maxBindingsPerBindGroup is 1000 and below 1002, which is what two stages can use.", (GpuLimit.MaxSampledTexturesPerShaderStage, 16 + 445));
        AssertBroken("maxBindGroups is 25 and beyond maxBindGroupsPlusVertexBuffers is 24.", (GpuLimit.MaxBindGroups, 25));
        AssertBroken("maxVertexBuffers is 25 and beyond maxBindGroupsPlusVertexBuffers is 24.", (GpuLimit.MaxVertexBuffers, 25));
        AssertBroken("maxUniformBufferBindingSize is 268435460 and beyond maxBufferSize is 268435456.", (GpuLimit.MaxUniformBufferBindingSize, (256 << 20) + 4));
        AssertBroken("maxStorageBufferBindingSize is 268435460 and beyond maxBufferSize is 268435456.", (GpuLimit.MaxStorageBufferBindingSize, (256 << 20) + 4));
        AssertBroken("maxComputeWorkgroupSizeX is 257 and beyond maxComputeInvocationsPerWorkgroup is 256.", (GpuLimit.MaxComputeWorkgroupSizeX, 257));
        AssertBroken("maxComputeWorkgroupSizeY is 257 and beyond maxComputeInvocationsPerWorkgroup is 256.", (GpuLimit.MaxComputeWorkgroupSizeY, 257));
        AssertBroken("maxComputeWorkgroupSizeZ is 257 and beyond maxComputeInvocationsPerWorkgroup is 256.", (GpuLimit.MaxComputeWorkgroupSizeZ, 257));
        AssertBroken("maxComputeInvocationsPerWorkgroup is 4194305 and beyond what the three sizes of a workgroup allow together.", (GpuLimit.MaxComputeInvocationsPerWorkgroup, 256 * 256 * 64 + 1));
        AssertBroken("maxStorageBufferBindingSize is 134217730 and no multiple of 4.", (GpuLimit.MaxStorageBufferBindingSize, (128 << 20) + 2));
        AssertBroken("maxVertexBufferArrayStride is 2050 and no multiple of 4.", (GpuLimit.MaxVertexBufferArrayStride, 2050));
        AssertBroken("maxImmediateSize is 66 and no multiple of 4.", (GpuLimit.MaxImmediateSize, 66));

        static void AssertOffered(GpuFeatures features)
        {
            using var instance = Open(new FakeBackend { Features = features });
            Check.True(Request(instance) is not null, $"An adapter with {features} is offered.");
        }

        static void AssertLeftOut(string reason, GpuFeatures features, GpuSupportedLimits? limits = null)
        {
            // The next one is taken instead, so one bad driver does not take WebGPU from the page.
            var log = new List<string>();
            FakeBackend broken = new() { Features = features, Limits = limits ?? new() }, good = new();
            using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [broken, good], Host = Loop, Log = log.Add });
            Device(Request(instance));
            Check.Equal((0, 1), (broken.Devices.Count, good.Devices.Count), "Devices of the broken adapter and of the good one");
            Check.Equal($"The adapter Fake is not offered. {reason}", string.Join(" | ", log), "The log");
        }

        static void AssertBroken(string reason, (GpuLimit Limit, ulong Value) limit) =>
            AssertLeftOut(reason, TextureCompressionBc, new GpuSupportedLimits { [limit.Limit] = limit.Value });
    }

    private static void FormatsAreInTheirPlace()
    {
        foreach (GpuTextureFormat format in Enum.GetValues<GpuTextureFormat>())
            Check.Equal(format, TextureFormats.Get(format).Format, "The entry of a format");
    }

    private static void StorageTexturesCanBeWritten()
    {
        // The core relies on this: to see whether there are storage textures with a format, it only asks whether they can be written.
        foreach (TextureFormatInfo format in Enum.GetValues<GpuTextureFormat>().Select(TextureFormats.Get))
        {
            foreach (GpuFeatures other in new[] { format.ReadOnly, format.ReadWrite })
                Check.True(other == TextureFormatInfo.Never || Capabilities.WithRequired(other).Has(format.WriteOnly), $"Shaders can write {format.Format} if they can read it.");
        }
    }

    private static void FormatsAreAsSpecified()
    {
        // A few of each kind, by hand. The conformance program compares all of them with the tables of the official suite.
        const GpuFeatures Always = TextureFormatInfo.Always, Never = TextureFormatInfo.Never;
        Check.Equal(
            new TextureFormatInfo
            {
                Format = GpuTextureFormat.Bgra8Unorm,
                Linear = GpuTextureFormat.Bgra8Unorm,
                Memory = 4,
                Components = 4,
                Color = new() { Format = GpuTextureFormat.Bgra8Unorm, Filterable = Always, Bytes = 4 },
                Render = Always,
                Blend = Always,
                Multisample = Always,
                Resolve = Always,
                WriteOnly = Bgra8UnormStorage,
                In3D = Always,
                RenderCost = 8,
                RenderAlignment = 1,
            },
            TextureFormats.Get(GpuTextureFormat.Bgra8Unorm),
            "A plain format");
        Check.Equal(
            new TextureFormatInfo
            {
                Format = GpuTextureFormat.Astc12x10UnormSrgb,
                Linear = GpuTextureFormat.Astc12x10Unorm,
                Feature = TextureCompressionAstc,
                BlockWidth = 12,
                BlockHeight = 10,
                Memory = 16,
                Components = 4,
                Color = new() { Format = GpuTextureFormat.Astc12x10UnormSrgb, Filterable = Always, Bytes = 16 },
                In3D = TextureCompressionAstcSliced3d,
            },
            TextureFormats.Get(GpuTextureFormat.Astc12x10UnormSrgb),
            "A compressed format");
        Check.Equal(
            new TextureFormatInfo
            {
                Format = GpuTextureFormat.Depth32FloatStencil8,
                Linear = GpuTextureFormat.Depth32FloatStencil8,
                Feature = Depth32FloatStencil8,
                Memory = 8,
                Depth = new() { Format = GpuTextureFormat.Depth32Float, SampleType = GpuTextureSampleType.Depth, Bytes = 4, CanCopyFromBuffer = false },
                Stencil = new() { Format = GpuTextureFormat.Stencil8, SampleType = GpuTextureSampleType.Uint, Bytes = 1 },
                Render = Always,
                Multisample = Always,
            },
            TextureFormats.Get(GpuTextureFormat.Depth32FloatStencil8),
            "A format of depth and stencil");

        Check.Equal(
            "1 2 3 4 3 4 3 4 1 2 0",
            string.Join(' ', ((GpuTextureFormat[])
            [
                GpuTextureFormat.R16Float, GpuTextureFormat.Rg8Uint, GpuTextureFormat.Rg11b10Ufloat, GpuTextureFormat.Rgb10a2Unorm, GpuTextureFormat.Rgb9e5Ufloat, GpuTextureFormat.Bgra8Unorm,
                GpuTextureFormat.Bc6hRgbFloat, GpuTextureFormat.Etc2Rgb8a1Unorm, GpuTextureFormat.EacR11Snorm, GpuTextureFormat.Bc5RgUnorm, GpuTextureFormat.Depth16Unorm,
            ]).Select(static format => TextureFormats.Get(format).Components)),
            "How many channels some formats have");

        // Nothing is ever so that takes a feature which does not exist, not even with all the features that do.
        GpuFeatures all = Enum.GetValues<GpuFeatures>().Aggregate(static (one, other) => one | other);
        Check.Equal((true, false, false, true), (None.Has(Always), all.Has(Never), ShaderF16.Has(ShaderF16 | Subgroups), all.Has(ShaderF16 | Subgroups)), "Whether features include others");
    }

    private static GpuDeviceDescriptor Require(GpuLimit limit, ulong value) => new() { RequiredLimits = new() { [limit] = value } };

    private static void AssertRefused<TException>(string message, GpuAdapter adapter, GpuDeviceDescriptor descriptor)
        where TException : Exception
    {
        Exception? exception = null;
        try
        {
            Device(adapter, descriptor);
        }
        catch (Exception refusal)
        {
            exception = refusal;
        }

        Check.Equal((typeof(TException), message), (exception?.GetType(), exception?.Message), "How the request was refused");
    }

    private static void AssertLimits(GpuSupportedLimits expected, GpuSupportedLimits actual)
    {
        foreach (GpuLimit limit in Enum.GetValues<GpuLimit>())
            Check.Equal(expected[limit], actual[limit], GpuSupportedLimits.NameOf(limit));
    }
}
