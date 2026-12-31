using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Backends;
using static Broiler.Graphics.WebGpu.GpuTextureAspect;
using static Broiler.Graphics.WebGpu.GpuTextureFormat;
using static Broiler.Graphics.WebGpu.GpuTextureUsage;
using static Broiler.Graphics.WebGpu.Tests.Setup;
using Dimension = Broiler.Graphics.WebGpu.GpuTextureDimension;
using ViewDimension = Broiler.Graphics.WebGpu.GpuTextureViewDimension;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Textures, their views, and samplers: which ones there can be, and what the backend is asked for.</summary>
internal static class TextureTests
{
    private const GpuTextureUsage Transient = RenderAttachment | TransientAttachment;

    private const GpuFeatures Bc = GpuFeatures.TextureCompressionBc;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a texture is what was asked for, and so is what the backend creates", TextureIsAsDescribed));
        tests.Add(("each rule for textures can be broken alone, and what comes nearest to that is right", TexturesFollowTheRules));
        tests.Add(("a texture has mip levels down to a single texel, and no more", LevelsEndWithOneTexel));
        tests.Add(("a format or a swizzle that there is not makes the call throw, and nothing else happens", UnknownValuesThrow));
        tests.Add(("what a view leaves out follows from its texture", ViewsAreCompleted));
        tests.Add(("each rule for views can be broken alone, and what comes nearest to that is right", ViewsFollowTheRules));
        tests.Add(("a texture is shown with as many dimensions as it has", DimensionsGoTogether));
        tests.Add(("a destroyed texture still has views, but the backend does not hear of them", DestroyedTexturesHaveViews));
        tests.Add(("an invalid texture has only invalid views, and on a lost device nobody says why", InvalidTexturesHaveNoViews));
        tests.Add(("a sampler is what was asked for, within the levels that there can be", SamplerIsAsDescribed));
        tests.Add(("each rule for samplers can be broken alone, and what comes nearest to that is right", SamplersFollowTheRules));
        tests.Add(("a texture counts for the memory that it takes up", TexturesCountForTheirMemory));
        tests.Add(("each layer of each level is written for itself, and so are depth and stencil", WrittenLayersAreCounted));
        tests.Add(("the test backend notices a view or a sampler that no backend could create", TestBackendNoticesMistakes));
    }

    /// <summary>A texture that can be created, but for what is said about it here.</summary>
    public static GpuTextureDescriptor Describe(
        uint width = 16,
        uint height = 16,
        uint depth = 1,
        Dimension dimension = Dimension.D2,
        GpuTextureFormat format = Rgba8Unorm,
        GpuTextureUsage usage = TextureBinding,
        uint levels = 1,
        uint samples = 1,
        params GpuTextureFormat[] views) => new()
    {
        Label = "t",
        Size = new GpuExtent3D(width, height, depth),
        Dimension = dimension,
        Format = format,
        Usage = usage,
        MipLevelCount = levels,
        SampleCount = samples,
        ViewFormats = views,
    };

    private static void TextureIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            // What is left out has a default.
            var descriptor = new GpuTextureDescriptor { Size = new GpuExtent3D(640, 480), Format = Rgba8Unorm, Usage = TextureBinding | CopyDst };
            GpuTexture texture = device.CreateTexture(descriptor);
            Check.True(texture.IsValid && texture.Device == device, "It is valid, and belongs to its device.");
            AssertIsAsDescribed(descriptor, texture);
            AssertPlan(new TexturePlan(Dimension.D2, new GpuExtent3D(640, 480, 1), Rgba8Unorm, 1, 1, TextureBinding | CopyDst, []), "");

            descriptor = Describe(32, 8, 5, Dimension.D3, R32Float, CopySrc | StorageBinding, levels: 6);
            AssertIsAsDescribed(descriptor, device.CreateTexture(descriptor));
            AssertPlan(new TexturePlan(Dimension.D3, new GpuExtent3D(32, 8, 5), R32Float, 6, 1, CopySrc | StorageBinding, []), "t");
            device.CreateTexture(Describe(usage: RenderAttachment, samples: 4));
            AssertPlan(new TexturePlan(Dimension.D2, new GpuExtent3D(16, 16), Rgba8Unorm, 1, 4, RenderAttachment, []), "t");

            // The backend hears only of the other formats, and of each of them once. What the application does with its list afterwards is its business.
            var formats = new List<GpuTextureFormat> { Rgba8UnormSrgb, Rgba8Unorm, Rgba8UnormSrgb };
            texture = device.CreateTexture(new GpuTextureDescriptor { Size = new GpuExtent3D(4), Format = Rgba8Unorm, Usage = CopySrc, ViewFormats = formats });
            AssertPlan(new TexturePlan(Dimension.D2, new GpuExtent3D(4), Rgba8Unorm, 1, 1, CopySrc, [Rgba8UnormSrgb]), "");
            formats.Clear();
            Check.Equal(null, ErrorOf(device, () => texture.CreateView(new GpuTextureViewDescriptor { Format = Rgba8UnormSrgb })), "What is wrong with a view in one of them");

            Check.Throws<ArgumentNullException>(() => device.CreateTexture(null!), "No descriptor");
        }

        AssertClean(backend);

        void AssertPlan(TexturePlan expected, string label)
        {
            var plan = (TexturePlan)backend.Asked[^1].Plan;
            Check.Equal((expected, label), (plan with { ViewFormats = expected.ViewFormats }, backend.Asked[^1].Label), "What the backend was asked for");
            Check.Equal(string.Join(' ', expected.ViewFormats), string.Join(' ', plan.ViewFormats), "The view formats that it was asked for");
        }
    }

    private static void AssertIsAsDescribed(GpuTextureDescriptor descriptor, GpuTexture texture) =>
        Check.Equal(
            (descriptor.Label, descriptor.Size, descriptor.MipLevelCount, descriptor.SampleCount, descriptor.Dimension, descriptor.Format, descriptor.Usage),
            (texture.Label, new GpuExtent3D(texture.Width, texture.Height, texture.DepthOrArrayLayers), texture.MipLevelCount, texture.SampleCount, texture.Dimension, texture.Format, texture.Usage),
            "The texture");

    /// <summary>A rule for textures.</summary>
    /// <param name="Problem">What the device says of a texture that breaks it.</param>
    /// <param name="Wrong">A texture that breaks this rule and no other.</param>
    /// <param name="Right">One that differs only a little, and is right.</param>
    /// <param name="Features">What the device has.</param>
    /// <param name="Missing">What it has to have on top of that for the right one.</param>
    private sealed record TextureRule(string Problem, GpuTextureDescriptor Wrong, GpuTextureDescriptor Right, GpuFeatures Features = GpuFeatures.None, GpuFeatures Missing = GpuFeatures.None);

    private static void TexturesFollowTheRules()
    {
        // A texture that lacks only a feature.
        static TextureRule Feature(string problem, GpuTextureDescriptor descriptor, GpuFeatures missing, GpuFeatures features = GpuFeatures.None) => new(problem, descriptor, descriptor, features, missing);

        const GpuTextureUsage Everything = CopySrc | CopyDst | TextureBinding | StorageBinding | RenderAttachment;
        AssertRules(
        [
            new("It has no usage.", Describe(usage: None), Describe(usage: CopySrc)),
            new("Its usage has bits that stand for nothing: 0x40.", Describe(usage: Everything | (GpuTextureUsage)0x40), Describe(usage: Everything)),
            new("Its size is 0x16x1, and none of these may be 0.", Describe(0), Describe(1)),
            new("Its size is 16x0x1, and none of these may be 0.", Describe(16, 0), Describe(16, 1)),
            new("Its size is 16x16x0, and none of these may be 0.", Describe(16, 16, 0), Describe(16, 16, 1)),
            new("It has no mip levels.", Describe(levels: 0), Describe(levels: 1)),
            new("It can have 1 sample or 4 of each texel, and not 0.", Describe(samples: 0), Describe(samples: 1)),
            new("It can have 1 sample or 4 of each texel, and not 2.", Describe(samples: 2, usage: RenderAttachment), Describe(samples: 4, usage: RenderAttachment)),
            new("It can have 1 sample or 4 of each texel, and not 8.", Describe(samples: 8, usage: RenderAttachment), Describe(samples: 4, usage: RenderAttachment)),

            new("Its width is 8193, and maxTextureDimension1D is 8192.", Describe(8193, 1, 1, Dimension.D1), Describe(8192, 1, 1, Dimension.D1)),
            new("Its width is 8193, and maxTextureDimension2D is 8192.", Describe(8193), Describe(8192)),
            new("Its height is 8193, and maxTextureDimension2D is 8192.", Describe(16, 8193), Describe(16, 8192)),
            new("Its number of layers is 257, and maxTextureArrayLayers is 256.", Describe(16, 16, 257), Describe(16, 16, 256)),
            new("Its width is 2049, and maxTextureDimension3D is 2048.", Describe(2049, 16, 16, Dimension.D3), Describe(2048, 16, 16, Dimension.D3)),
            new("Its height is 2049, and maxTextureDimension3D is 2048.", Describe(16, 2049, 16, Dimension.D3), Describe(16, 2048, 16, Dimension.D3)),
            new("Its depth is 2049, and maxTextureDimension3D is 2048.", Describe(16, 16, 2049, Dimension.D3), Describe(16, 16, 2048, Dimension.D3)),

            new("It is 1D, so its height and its number of layers have to be 1, and they are 2 and 1.", Describe(16, 2, 1, Dimension.D1), Describe(16, 1, 1, Dimension.D1)),
            new("It is 1D, so its height and its number of layers have to be 1, and they are 1 and 2.", Describe(16, 1, 2, Dimension.D1), Describe(16, 1, 1, Dimension.D1)),
            new("It is 1D, so it cannot have the format Depth16Unorm, which is compressed, or for depth or stencil.", Describe(16, 1, 1, Dimension.D1, Depth16Unorm), Describe(16, 1, 1, Dimension.D1, R16Uint)),
            new("It is 1D, so it cannot have the format Stencil8, which is compressed, or for depth or stencil.", Describe(16, 1, 1, Dimension.D1, Stencil8), Describe(16, 1, 1, Dimension.D1, R8Uint)),
            new("It is 1D, so it cannot have the format Bc1RgbaUnorm, which is compressed, or for depth or stencil.", Describe(16, 1, 1, Dimension.D1, Bc1RgbaUnorm), Describe(16, 1, format: Bc1RgbaUnorm), Bc | GpuFeatures.TextureCompressionUnaligned),
            new("It is 1D, so it cannot be rendered to.", Describe(16, 1, 1, Dimension.D1, usage: RenderAttachment), Describe(16, 1, usage: RenderAttachment)),
            new("It is 3D, so it cannot have the format Depth32Float.", Describe(dimension: Dimension.D3, format: Depth32Float), Describe(dimension: Dimension.D3, format: R32Float)),
            Feature("It is 3D, so it cannot have the format Bc1RgbaUnorm on a device without texture-compression-bc-sliced-3d.", Describe(dimension: Dimension.D3, format: Bc1RgbaUnorm), GpuFeatures.TextureCompressionBcSliced3d, Bc),
            Feature("It is 3D, so it cannot have the format Astc4x4Unorm on a device without texture-compression-astc-sliced-3d.", Describe(dimension: Dimension.D3, format: Astc4x4Unorm), GpuFeatures.TextureCompressionAstcSliced3d, GpuFeatures.TextureCompressionAstc),
            new("It is 3D, so it cannot have the format Etc2Rgb8Unorm.", Describe(dimension: Dimension.D3, format: Etc2Rgb8Unorm), Describe(format: Etc2Rgb8Unorm), GpuFeatures.TextureCompressionEtc2),

            new("Its size is 18x16, and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", Describe(18, 16, format: Bc1RgbaUnorm), Describe(20, 16, format: Bc1RgbaUnorm), Bc),
            new("Its size is 16x18, and that has to be a multiple of 4x4, which is a block of the format Bc1RgbaUnorm.", Describe(16, 18, format: Bc1RgbaUnorm), Describe(16, 20, format: Bc1RgbaUnorm), Bc),
            new("Its size is 40x16, and that has to be a multiple of 8x5, which is a block of the format Astc8x5Unorm.", Describe(40, 16, format: Astc8x5Unorm), Describe(40, 15, format: Astc8x5Unorm), GpuFeatures.TextureCompressionAstc),
            new("Its size is 15x15, and that has to be a multiple of 8x5, which is a block of the format Astc8x5Unorm.", Describe(15, 15, format: Astc8x5Unorm), Describe(16, 15, format: Astc8x5Unorm), GpuFeatures.TextureCompressionAstc),
            Feature("Its size is 1x1, and that has to be a multiple of 4x4, which is a block of the format Bc7RgbaUnorm.", Describe(1, 1, format: Bc7RgbaUnorm), GpuFeatures.TextureCompressionUnaligned, Bc),

            new("Only a 2D texture can have more than one sample of each texel.", Describe(dimension: Dimension.D3, samples: 4, usage: RenderAttachment), Describe(samples: 4, usage: RenderAttachment)),
            new("With 4 samples, it can only have one mip level, and it has 2.", Describe(levels: 2, samples: 4, usage: RenderAttachment), Describe(levels: 1, samples: 4, usage: RenderAttachment)),
            new("With 4 samples, it can only have one layer, and it has 2.", Describe(16, 16, 2, samples: 4, usage: RenderAttachment), Describe(16, 16, 1, samples: 4, usage: RenderAttachment)),
            new("With 4 samples, it cannot be a storage texture.", Describe(samples: 4, usage: RenderAttachment | StorageBinding), Describe(samples: 4, usage: RenderAttachment | TextureBinding)),
            new("With 4 samples, it needs the usage RenderAttachment. It has TextureBinding.", Describe(samples: 4, usage: TextureBinding), Describe(samples: 4, usage: TextureBinding | RenderAttachment)),
            new("The format Rgba32Float cannot have 4 samples.", Describe(samples: 4, format: Rgba32Float, usage: RenderAttachment), Describe(samples: 4, format: Rgba16Float, usage: RenderAttachment)),

            new("It has 6 mip levels, and a D2 texture of 16x16x1 can have no more than 5.", Describe(levels: 6), Describe(levels: 5)),

            new("The format Rgb9e5Ufloat cannot be rendered to.", Describe(format: Rgb9e5Ufloat, usage: RenderAttachment), Describe(format: Rgba16Float, usage: RenderAttachment)),
            Feature("The format Rg11b10Ufloat cannot be rendered to on a device without rg11b10ufloat-renderable.", Describe(format: Rg11b10Ufloat, usage: RenderAttachment), GpuFeatures.Rg11b10UfloatRenderable),
            new("The format Rgba8UnormSrgb cannot be that of a storage texture.", Describe(format: Rgba8UnormSrgb, usage: StorageBinding), Describe(format: Rgba8Unorm, usage: StorageBinding)),
            Feature("The format Bgra8Unorm cannot be that of a storage texture on a device without bgra8unorm-storage.", Describe(format: Bgra8Unorm, usage: StorageBinding), GpuFeatures.Bgra8UnormStorage),

            new("With TransientAttachment, it needs RenderAttachment, and no other usage. It has TransientAttachment.", Describe(usage: TransientAttachment), Describe(usage: Transient)),
            new("With TransientAttachment, it needs RenderAttachment, and no other usage. It has TextureBinding, RenderAttachment, TransientAttachment.", Describe(usage: Transient | TextureBinding), Describe(usage: Transient)),
            new("With TransientAttachment, it cannot have view formats.", Describe(usage: Transient, views: Rgba8Unorm), Describe(usage: Transient)),
            new("With TransientAttachment, it has to be 2D.", Describe(usage: Transient, dimension: Dimension.D3), Describe(usage: Transient)),
            new("With TransientAttachment, it can only have one mip level and one layer, and it has 2 and 1.", Describe(usage: Transient, levels: 2), Describe(usage: Transient)),
            new("With TransientAttachment, it can only have one mip level and one layer, and it has 1 and 2.", Describe(16, 16, 2, usage: Transient), Describe(16, 16, 1, usage: Transient)),

            new("Its views cannot have the format Bgra8Unorm, because that differs from Rgba8Unorm in more than whether it is sRGB.", Describe(views: [Rgba8UnormSrgb, Bgra8Unorm]), Describe(views: [Rgba8UnormSrgb, Rgba8Unorm])),
            new("Its views cannot have the format R32Uint, because that differs from R32Float in more than whether it is sRGB.", Describe(format: R32Float, views: R32Uint), Describe(format: R32Float, views: R32Float)),
            new("Its views cannot have the format Depth24Plus, because that differs from Depth24PlusStencil8 in more than whether it is sRGB.", Describe(format: Depth24PlusStencil8, views: Depth24Plus), Describe(format: Depth24PlusStencil8)),
        ]);

        // The limits are those of the device, which need not be the defaults.
        var limits = new GpuSupportedLimits { MaxTextureDimension1D = 10_000, MaxTextureDimension2D = 12_000, MaxTextureDimension3D = 4_000, MaxTextureArrayLayers = 300 };
        using GpuInstance instance = Open(new FakeBackend { Limits = limits });
        GpuDevice device = Device(Request(instance), new GpuDeviceDescriptor { RequiredLimits = limits });
        foreach ((uint limit, Func<uint, GpuTextureDescriptor> describe) in new (uint, Func<uint, GpuTextureDescriptor>)[]
        {
            (10_000, static size => Describe(size, 1, 1, Dimension.D1)),
            (12_000, static size => Describe(size)),
            (12_000, static size => Describe(16, size)),
            (300, static size => Describe(16, 16, size)),
            (4_000, static size => Describe(size, 16, 16, Dimension.D3)),
            (4_000, static size => Describe(16, size, 16, Dimension.D3)),
            (4_000, static size => Describe(16, 16, size, Dimension.D3)),
        })
            Check.Equal((0, 1), (GpuTexture.FindProblems(device, describe(limit)).Count(), GpuTexture.FindProblems(device, describe(limit + 1)).Count()), $"What is wrong with {limit}, and with one more");
    }

    private static void AssertRules(TextureRule[] rules)
    {
        foreach (var sameDevice in rules.GroupBy(static rule => rule.Features))
        {
            var (instance, device, backend) = OpenDevice(sameDevice.Key);
            using (instance)
            {
                foreach (TextureRule rule in sameDevice)
                {
                    GpuTexture? texture = null;
                    Check.Equal(rule.Problem, string.Join(" ", GpuTexture.FindProblems(device, rule.Wrong)), "All that is wrong with a texture");
                    int asked = backend.Asked.Count;
                    Check.Equal($"The texture \"t\" could not be created. {rule.Problem}", ErrorOf(device, () => texture = device.CreateTexture(rule.Wrong)), "What the device says of it");
                    Check.Equal((false, asked), (texture!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
                    AssertIsAsDescribed(rule.Wrong, texture);

                    // Even an invalid one can be destroyed, as often as an application likes.
                    texture.Destroy();
                    texture.Destroy();
                }
            }

            AssertClean(backend);
        }

        foreach (var sameDevice in rules.GroupBy(static rule => rule.Features | rule.Missing))
        {
            var (instance, device, backend) = OpenDevice(sameDevice.Key);
            using (instance)
            {
                foreach (TextureRule rule in sameDevice)
                {
                    GpuTexture? texture = null;
                    Check.Equal(null, ErrorOf(device, () => texture = device.CreateTexture(rule.Right)), $"What is wrong with the counterpart to \"{rule.Problem}\"");
                    Check.True(texture!.IsValid, "It is valid.");
                }
            }

            AssertClean(backend);
        }
    }

    private static void LevelsEndWithOneTexel()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            foreach ((uint width, uint height, uint depth, Dimension dimension, uint most) in new (uint, uint, uint, Dimension, uint)[]
            {
                (1, 1, 1, Dimension.D2, 1),
                (2, 1, 1, Dimension.D2, 2),
                (1, 3, 1, Dimension.D2, 2),
                (4, 4, 1, Dimension.D2, 3),
                (31, 32, 1, Dimension.D2, 6),
                (32, 31, 1, Dimension.D2, 6),
                (31, 31, 1, Dimension.D2, 5),
                (32, 8, 1, Dimension.D2, 6),
                (8192, 1, 1, Dimension.D2, 14),

                // Layers stay as they are from level to level, and the depth gets less.
                (1, 1, 64, Dimension.D2, 1),
                (32, 32, 64, Dimension.D2, 6),
                (32, 32, 64, Dimension.D3, 7),
                (31, 32, 31, Dimension.D3, 6),
                (1, 1, 2048, Dimension.D3, 12),

                // There are no others for 1D.
                (32, 1, 1, Dimension.D1, 1),
            })
            {
                Check.Equal(null, ErrorOf(device, () => device.CreateTexture(Describe(width, height, depth, dimension, levels: most))), $"What is wrong with {most} levels");
                foreach (uint levels in new uint[] { most + 1, 100, uint.MaxValue })
                {
                    Check.Equal(
                        $"The texture \"t\" could not be created. It has {levels} mip levels, and a {dimension} texture of {width}x{height}x{depth} can have no more than {most}.",
                        ErrorOf(device, () => device.CreateTexture(Describe(width, height, depth, dimension, levels: levels))),
                        $"What is wrong with {levels} levels");
                }
            }
        }

        AssertClean(backend);
    }

    private static void UnknownValuesThrow()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuTexture texture = device.CreateTexture(Describe());
            GpuTextureFormat[] unknown = [.. Enum.GetValues<GpuTextureFormat>().Where(format => !device.Features.Has(TextureFormats.Get(format).Feature))];
            Check.True(unknown.Length > 50, "Many formats take a feature.");
            int asked = backend.Asked.Count;

            // Whatever else is wrong, an application hears of this first.
            Check.Equal(null, ErrorOf(device, () =>
            {
                foreach (GpuTextureFormat format in unknown)
                {
                    AssertThrows($"There is no format {format} on a device without", () => device.CreateTexture(Describe(0, format: format, usage: None)));
                    AssertThrows($"There is no format {format} on a device without", () => device.CreateTexture(Describe(0, usage: None, views: [Rgba8Unorm, format])));
                    AssertThrows($"There is no format {format} on a device without", () => texture.CreateView(new GpuTextureViewDescriptor { Format = format, MipLevelCount = 0 }));
                }

                foreach (string swizzle in new[] { "", "rgb", "rgbar", "RGBA", "rgbA", "rgbx", "rgb2", "rgb ", "\uFF52\uFF47\uFF42\uFF41" })
                    AssertThrows($"A swizzle has four of the letters rgba01, and this is \"{swizzle}\".", () => texture.CreateView(new GpuTextureViewDescriptor { Swizzle = swizzle, MipLevelCount = 0 }));
            }), "What is wrong with that");
            Check.Equal(asked, backend.Asked.Count, "What the backend was asked for");
            AssertThrows("There is no format Bc1RgbaUnorm on a device without texture-compression-bc.", () => device.CreateTexture(Describe(format: Bc1RgbaUnorm)));

            // It is the same when the device is lost.
            device.Destroy();
            AssertThrows("There is no format Bc1RgbaUnorm on a device without texture-compression-bc.", () => device.CreateTexture(Describe(format: Bc1RgbaUnorm)));
        }

        AssertClean(backend);

        static void AssertThrows(string message, Action action)
        {
            string? found = null;
            try
            {
                action();
            }
            catch (ArgumentException exception) when (exception.GetType() == typeof(ArgumentException))
            {
                // The others of its kind are a RangeError to a page, and this is to be a TypeError.
                found = exception.Message;
            }

            Check.True(found is not null && found.StartsWith(message, StringComparison.Ordinal), $"It throws \"{message}\", and not \"{found}\".");
        }
    }

    private static void ViewsAreCompleted()
    {
        // This is written down from the specification: https://www.w3.org/TR/webgpu/#abstract-opdef-resolving-gputextureviewdescriptor-defaults.
        // First what follows from the dimension: what the view leaves out, and what it then is, with its first level and layer and their numbers.
        (GpuTextureDescriptor Texture, GpuTextureViewDescriptor View, ViewDimension Dimension, (uint, uint) Levels, (uint, uint) Layers)[] shapes =
        [
            (Describe(16, 1, 1, Dimension.D1), new(), ViewDimension.D1, (0, 1), (0, 1)),
            (Describe(16, 16, 1, levels: 5), new(), ViewDimension.D2, (0, 5), (0, 1)),
            (Describe(16, 16, 1, levels: 5), new() { Dimension = ViewDimension.D2Array }, ViewDimension.D2Array, (0, 5), (0, 1)),
            (Describe(16, 16, 18, levels: 5), new(), ViewDimension.D2Array, (0, 5), (0, 18)),
            (Describe(16, 16, 18, levels: 5), new() { BaseArrayLayer = 5 }, ViewDimension.D2Array, (0, 5), (5, 13)),
            (Describe(16, 16, 18, levels: 5), new() { Dimension = ViewDimension.D2 }, ViewDimension.D2, (0, 5), (0, 1)),
            (Describe(16, 16, 18, levels: 5), new() { Dimension = ViewDimension.D2, BaseArrayLayer = 17 }, ViewDimension.D2, (0, 5), (17, 1)),
            (Describe(16, 16, 18, levels: 5), new() { Dimension = ViewDimension.Cube }, ViewDimension.Cube, (0, 5), (0, 6)),
            (Describe(16, 16, 18, levels: 5), new() { Dimension = ViewDimension.Cube, BaseArrayLayer = 7 }, ViewDimension.Cube, (0, 5), (7, 6)),
            (Describe(16, 16, 18, levels: 5), new() { Dimension = ViewDimension.CubeArray }, ViewDimension.CubeArray, (0, 5), (0, 18)),
            (Describe(16, 16, 18, levels: 5), new() { Dimension = ViewDimension.CubeArray, BaseArrayLayer = 6 }, ViewDimension.CubeArray, (0, 5), (6, 12)),

            // The number of layers of the texture decides about the dimension, and not the number of those that the view shows.
            (Describe(16, 16, 18, levels: 5), new() { ArrayLayerCount = 1 }, ViewDimension.D2Array, (0, 5), (0, 1)),
            (Describe(16, 16, 18, levels: 5), new() { BaseArrayLayer = 17 }, ViewDimension.D2Array, (0, 5), (17, 1)),
            (Describe(16, 16, 18, levels: 5), new() { BaseMipLevel = 2 }, ViewDimension.D2Array, (2, 3), (0, 18)),
            (Describe(16, 16, 18, levels: 5), new() { BaseMipLevel = 2, MipLevelCount = 1, BaseArrayLayer = 3, ArrayLayerCount = 4 }, ViewDimension.D2Array, (2, 1), (3, 4)),

            // What is depth in a 3D texture is no layer.
            (Describe(16, 16, 18, Dimension.D3, levels: 5), new(), ViewDimension.D3, (0, 5), (0, 1)),
            (Describe(16, 16, 18, Dimension.D3, levels: 5), new() { BaseMipLevel = 4 }, ViewDimension.D3, (4, 1), (0, 1)),
        ];

        // Then what follows from the format: that of the view, and which part it shows. Where there is only one part, the backend hears of all.
        (GpuTextureFormat Texture, GpuTextureAspect Asked, GpuTextureFormat View, GpuTextureAspect Shown)[] formats =
        [
            (Rgba8Unorm, All, Rgba8Unorm, All),
            (Rgba8UnormSrgb, All, Rgba8UnormSrgb, All),
            (R32Uint, All, R32Uint, All),
            (Bc1RgbaUnorm, All, Bc1RgbaUnorm, All),
            (Bc1RgbaUnormSrgb, All, Bc1RgbaUnormSrgb, All),
            (Depth16Unorm, All, Depth16Unorm, All),
            (Depth16Unorm, DepthOnly, Depth16Unorm, All),
            (Depth24Plus, All, Depth24Plus, All),
            (Depth24Plus, DepthOnly, Depth24Plus, All),
            (Depth32Float, All, Depth32Float, All),
            (Depth32Float, DepthOnly, Depth32Float, All),
            (Stencil8, All, Stencil8, All),
            (Stencil8, StencilOnly, Stencil8, All),
            (Depth24PlusStencil8, All, Depth24PlusStencil8, All),
            (Depth24PlusStencil8, DepthOnly, Depth24Plus, DepthOnly),
            (Depth24PlusStencil8, StencilOnly, Stencil8, StencilOnly),
            (Depth32FloatStencil8, All, Depth32FloatStencil8, All),
            (Depth32FloatStencil8, DepthOnly, Depth32Float, DepthOnly),
            (Depth32FloatStencil8, StencilOnly, Stencil8, StencilOnly),
        ];

        // All of the first with all of the second, as far as there are such textures.
        var (instance, device, backend) = OpenDevice(GpuFeatures.TextureCompressionBcSliced3d | GpuFeatures.Depth32FloatStencil8 | GpuFeatures.TextureComponentSwizzle);
        int combinations = 0;
        using (instance)
        {
            foreach (var shape in shapes)
            {
                foreach (var format in formats)
                {
                    GpuTextureDescriptor descriptor = shape.Texture;
                    bool canBe = descriptor.Dimension == Dimension.D2 || (TextureFormats.Get(format.Texture).Color is not null && (descriptor.Dimension == Dimension.D3 || TextureFormats.Get(format.Texture).BlockWidth == 1));
                    GpuTexture texture = device.CreateTexture(new GpuTextureDescriptor
                    {
                        Size = descriptor.Size, Dimension = descriptor.Dimension, MipLevelCount = descriptor.MipLevelCount, Format = format.Texture, Usage = TextureBinding | CopyDst,
                    });
                    Check.Equal(canBe, texture.IsValid, $"Whether there is a {descriptor.Dimension} texture with the format {format.Texture}");
                    if (!canBe)
                        continue;

                    combinations++;
                    (uint firstLevel, uint levels) = shape.Levels;
                    (uint firstLayer, uint layers) = shape.Layers;
                    string? error = ErrorOf(device, () => texture.CreateView(new GpuTextureViewDescriptor
                    {
                        Label = "v",
                        Dimension = shape.View.Dimension,
                        BaseMipLevel = shape.View.BaseMipLevel,
                        MipLevelCount = shape.View.MipLevelCount,
                        BaseArrayLayer = shape.View.BaseArrayLayer,
                        ArrayLayerCount = shape.View.ArrayLayerCount,
                        Aspect = format.Asked,
                    }));
                    Check.Equal(null, error, "What is wrong with the view");
                    var expected = new TextureViewPlan(
                        (IGpuBackendTexture)texture.Entry!.Resource, shape.Dimension, format.View, new TextureRange(format.Shown, firstLevel, levels, firstLayer, layers), TextureBinding | CopyDst, "rgba");
                    Check.Equal((expected, "v"), ((TextureViewPlan)backend.Asked[^1].Plan, backend.Asked[^1].Label), "What the backend was asked for");
                    texture.Destroy();
                }
            }

            // What an application says stays as it is.
            GpuTexture last = device.CreateTexture(Describe(usage: TextureBinding | StorageBinding | CopyDst, views: Rgba8UnormSrgb));
            GpuTextureView view = last.CreateView(new GpuTextureViewDescriptor { Label = "v", Format = Rgba8UnormSrgb, Usage = TextureBinding, Swizzle = "a01r" });
            Check.Equal((Rgba8UnormSrgb, TextureBinding, "a01r"), backend.Asked[^1].Plan is TextureViewPlan plan ? (plan.Format, plan.Usage, plan.Swizzle) : default, "What the backend was asked for");
            Check.True(view.IsValid && view.Device == device && view.Label == "v", "It is valid, and belongs to its device.");
        }

        // 2D goes with all formats, 1D with three of them, and 3D with five.
        Check.Equal(14 * 19 + 1 * 3 + 2 * 5, combinations, "Combinations that were tried");
        AssertClean(backend);
    }

    /// <summary>A rule for views.</summary>
    /// <param name="Problem">What the device says of a view that breaks it.</param>
    /// <param name="Texture">What it is a view of.</param>
    /// <param name="Wrong">A view that breaks this rule and no other.</param>
    /// <param name="Right">One that differs only a little, and is right. Without this, it is the same view, but of another texture or on another device.</param>
    private sealed record ViewRule(string Problem, GpuTextureDescriptor Texture, GpuTextureViewDescriptor Wrong, GpuTextureViewDescriptor? Right = null)
    {
        public GpuTextureDescriptor? RightTexture { get; init; }

        /// <summary>What the device has to have for the right one.</summary>
        public GpuFeatures Missing { get; init; }
    }

    private static void ViewsFollowTheRules()
    {
        GpuTextureDescriptor both = Describe(format: Depth24PlusStencil8), levels = Describe(levels: 5), layers = Describe(16, 16, 18);
        ViewRule[] rules =
        [
            new("It is to show DepthOnly, which the format Rgba8Unorm does not have.", Describe(), new() { Aspect = DepthOnly }, new() { Aspect = All }),
            new("It is to show StencilOnly, which the format Rgba8Unorm does not have.", Describe(), new() { Aspect = StencilOnly }, new() { Aspect = All }),
            new("It is to show StencilOnly, which the format Depth16Unorm does not have.", Describe(format: Depth16Unorm), new() { Aspect = StencilOnly }, new() { Aspect = DepthOnly }),
            new("It is to show DepthOnly, which the format Stencil8 does not have.", Describe(format: Stencil8), new() { Aspect = DepthOnly }, new() { Aspect = StencilOnly }),
            new("It is to show DepthOnly of the format Depth24PlusStencil8, so its format has to be Depth24Plus, and it is Depth24PlusStencil8.", both, new() { Aspect = DepthOnly, Format = Depth24PlusStencil8 }, new() { Aspect = DepthOnly, Format = Depth24Plus }),
            new("It is to show StencilOnly of the format Depth24PlusStencil8, so its format has to be Stencil8, and it is Depth24Plus.", both, new() { Aspect = StencilOnly, Format = Depth24Plus }, new() { Aspect = StencilOnly, Format = Stencil8 }),
            new("Its format is Depth24Plus, which is neither that of the texture, Depth24PlusStencil8, nor one of its view formats.", both, new() { Format = Depth24Plus }, new() { Format = Depth24PlusStencil8 }),
            new("Its format is Rgba8UnormSrgb, which is neither that of the texture, Rgba8Unorm, nor one of its view formats.", Describe(), new() { Format = Rgba8UnormSrgb }) { RightTexture = Describe(views: Rgba8UnormSrgb) },
            new("Its format is Rgba8Uint, which is neither that of the texture, Rgba8Unorm, nor one of its view formats.", Describe(views: Rgba8UnormSrgb), new() { Format = Rgba8Uint }, new() { Format = Rgba8Unorm }),

            new("Its swizzle is bgra, and there is only rgba on a device without texture-component-swizzle.", Describe(), new() { Swizzle = "bgra" }) { Missing = GpuFeatures.TextureComponentSwizzle },
            new("Its swizzle is 0000, and there is only rgba on a device without texture-component-swizzle.", Describe(), new() { Swizzle = "0000" }, new() { Swizzle = "rgba" }),

            new("It is to be used for CopySrc, and the texture only for TextureBinding.", Describe(), new() { Usage = CopySrc }, new() { Usage = TextureBinding }),
            new("It is to be used for CopyDst, TextureBinding, and the texture only for CopySrc, TextureBinding.", Describe(usage: CopySrc | TextureBinding), new() { Usage = CopyDst | TextureBinding }, new() { Usage = TextureBinding }),
            new("It is to be used for 64, and the texture only for TextureBinding.", Describe(), new() { Usage = (GpuTextureUsage)0x40 }, new()),
            new("It is to be used for RenderAttachment, but it needs all usages of the texture, because TransientAttachment is one of them.", Describe(usage: Transient), new() { Usage = RenderAttachment }, new() { Usage = Transient }),
            new("The format Rgba8UnormSrgb cannot be that of a storage texture.", Describe(usage: StorageBinding | TextureBinding, views: Rgba8UnormSrgb), new() { Format = Rgba8UnormSrgb }, new() { Format = Rgba8UnormSrgb, Usage = TextureBinding }),

            new("It is to show 0 mip levels from 0 on, and the texture has 5.", levels, new() { MipLevelCount = 0 }, new() { MipLevelCount = 1 }),
            new("It is to show 6 mip levels from 0 on, and the texture has 5.", levels, new() { MipLevelCount = 6 }, new() { MipLevelCount = 5 }),
            new("It is to show 3 mip levels from 3 on, and the texture has 5.", levels, new() { BaseMipLevel = 3, MipLevelCount = 3 }, new() { BaseMipLevel = 3, MipLevelCount = 2 }),
            new("It is to show 1 mip levels from 5 on, and the texture has 5.", levels, new() { BaseMipLevel = 5, MipLevelCount = 1 }, new() { BaseMipLevel = 4, MipLevelCount = 1 }),

            // Where nothing is left, a view that leaves the number out has none.
            new("It is to show 0 mip levels from 5 on, and the texture has 5.", levels, new() { BaseMipLevel = 5 }, new() { BaseMipLevel = 4 }),
            new("It is to show 0 mip levels from 7 on, and the texture has 5.", levels, new() { BaseMipLevel = 7 }, new() { BaseMipLevel = 3 }),

            // The sum of these two is 1, unless somebody is careful.
            new("It is to show 2 mip levels from 4294967295 on, and the texture has 5.", levels, new() { BaseMipLevel = uint.MaxValue, MipLevelCount = 2 }, new() { BaseMipLevel = 0, MipLevelCount = 2 }),

            new("It is to show 0 layers from 0 on, and the texture has 18.", layers, new() { ArrayLayerCount = 0 }, new() { ArrayLayerCount = 1 }),
            new("It is to show 19 layers from 0 on, and the texture has 18.", layers, new() { ArrayLayerCount = 19 }, new() { ArrayLayerCount = 18 }),
            new("It is to show 2 layers from 17 on, and the texture has 18.", layers, new() { BaseArrayLayer = 17, ArrayLayerCount = 2 }, new() { BaseArrayLayer = 16, ArrayLayerCount = 2 }),
            new("It is to show 1 layers from 18 on, and the texture has 18.", layers, new() { BaseArrayLayer = 18, ArrayLayerCount = 1 }, new() { BaseArrayLayer = 17, ArrayLayerCount = 1 }),
            new("It is to show 0 layers from 18 on, and the texture has 18.", layers, new() { BaseArrayLayer = 18 }, new() { BaseArrayLayer = 17 }),
            new("It is to show 2 layers from 4294967295 on, and the texture has 18.", layers, new() { BaseArrayLayer = uint.MaxValue, ArrayLayerCount = 2 }, new() { BaseArrayLayer = 0, ArrayLayerCount = 2 }),
            new("It is to show 6 layers from 13 on, and the texture has 18.", layers, new() { Dimension = ViewDimension.Cube, BaseArrayLayer = 13 }, new() { Dimension = ViewDimension.Cube, BaseArrayLayer = 12 }),
            new("It is to show 1 layers from 1 on, and the texture has 1.", Describe(16, 16, 18, Dimension.D3), new() { BaseArrayLayer = 1 }, new()),
            new("It is to show 1 layers from 1 on, and the texture has 1.", Describe(16, 1, 1, Dimension.D1), new() { BaseArrayLayer = 1 }, new()),

            new("The texture has 4 samples of each texel, so it can only be shown as D2, and not as D2Array.", Describe(samples: 4, usage: RenderAttachment), new() { Dimension = ViewDimension.D2Array }, new() { Dimension = ViewDimension.D2 }),
            new("It is to show the texture as D3, so that has to be D3, and it is D2.", Describe(), new() { Dimension = ViewDimension.D3 }, new() { Dimension = ViewDimension.D2 }),
            new("It is to show 2 layers as D2, which takes 1.", layers, new() { Dimension = ViewDimension.D2, ArrayLayerCount = 2 }, new() { Dimension = ViewDimension.D2, ArrayLayerCount = 1 }),
            new("It is to show 5 layers as Cube, which takes 6.", layers, new() { Dimension = ViewDimension.Cube, ArrayLayerCount = 5 }, new() { Dimension = ViewDimension.Cube, ArrayLayerCount = 6 }),
            new("It is to show 12 layers as Cube, which takes 6.", layers, new() { Dimension = ViewDimension.Cube, ArrayLayerCount = 12 }, new() { Dimension = ViewDimension.CubeArray, ArrayLayerCount = 12 }),
            new("It is to show 7 layers as CubeArray, which takes a multiple of 6.", layers, new() { Dimension = ViewDimension.CubeArray, ArrayLayerCount = 7 }, new() { Dimension = ViewDimension.CubeArray, ArrayLayerCount = 6 }),
            new("It is to show 13 layers as CubeArray, which takes a multiple of 6.", layers, new() { Dimension = ViewDimension.CubeArray, BaseArrayLayer = 5 }, new() { Dimension = ViewDimension.CubeArray, BaseArrayLayer = 6 }),
            new("It is to show the texture as Cube, so that has to be as wide as it is high, and it is 16x8.", Describe(16, 8, 6), new() { Dimension = ViewDimension.Cube }) { RightTexture = Describe(8, 8, 6) },
            new("It is to show the texture as CubeArray, so that has to be as wide as it is high, and it is 8x16.", Describe(8, 16, 6), new() { Dimension = ViewDimension.CubeArray }, new() { Dimension = ViewDimension.D2Array }),
        ];

        foreach (ViewRule rule in rules)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                GpuTexture texture = device.CreateTexture(rule.Texture);
                Check.True(texture.IsValid, $"The texture for \"{rule.Problem}\" is valid.");
                Check.Equal(rule.Problem, string.Join(" ", GpuTextureView.FindProblems(texture, GpuTextureView.Complete(texture, rule.Wrong), rule.Wrong.Aspect)), "All that is wrong with a view");

                GpuTextureView? view = null;
                Check.Equal($"The texture view without a label could not be created. {rule.Problem}", ErrorOf(device, () => view = texture.CreateView(rule.Wrong)), "What the device says of it");
                Check.Equal((false, 1), (view!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
            }

            AssertClean(backend);
            (instance, device, backend) = OpenDevice(rule.Missing);
            using (instance)
            {
                GpuTexture texture = device.CreateTexture(rule.RightTexture ?? rule.Texture);
                Check.Equal(null, ErrorOf(device, () => texture.CreateView(rule.Right ?? rule.Wrong)), $"What is wrong with the counterpart to \"{rule.Problem}\"");
            }

            AssertClean(backend);
        }
    }

    private static void DimensionsGoTogether()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            foreach (Dimension dimension in Enum.GetValues<Dimension>())
            {
                GpuTexture texture = device.CreateTexture(dimension == Dimension.D1 ? Describe(4, 1, 1, dimension) : Describe(4, 4, 6, dimension));
                foreach (ViewDimension shown in Enum.GetValues<ViewDimension>())
                {
                    bool isRight = dimension switch
                    {
                        Dimension.D1 => shown is ViewDimension.D1,
                        Dimension.D2 => shown is ViewDimension.D2 or ViewDimension.D2Array or ViewDimension.Cube or ViewDimension.CubeArray,
                        _ => shown is ViewDimension.D3,
                    };
                    Check.Equal(isRight, ErrorOf(device, () => texture.CreateView(new GpuTextureViewDescriptor { Dimension = shown })) is null, $"Whether a {dimension} texture can be shown as {shown}");
                }
            }
        }

        AssertClean(backend);
    }

    private static void DestroyedTexturesHaveViews()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuTexture texture = device.CreateTexture(Describe());
            GpuTextureView before = texture.CreateView(new GpuTextureViewDescriptor { Label = "before" }), after = before;
            Check.Equal(2, backend.Asked.Count, "What the backend was asked for");
            texture.Destroy();
            Check.True(texture.IsDestroyed && texture.IsValid && before.IsValid, "The texture is destroyed, which does not make it invalid, or its view.");

            // The backend may have nothing left that it could show. So the queue refuses what uses such a view, and not the texture.
            Check.Equal(null, ErrorOf(device, () => after = texture.CreateView(new GpuTextureViewDescriptor { Label = "after" })), "What is wrong with a view of a destroyed texture");
            Check.Equal((true, "after", 2), (after.IsValid, after.Label, backend.Asked.Count), "Whether it is valid, what it is called, and what the backend was asked for");
            Check.Equal(
                "The texture view \"v\" could not be created. It is to show 2 layers from 0 on, and the texture has 1.",
                ErrorOf(device, () => texture.CreateView(new GpuTextureViewDescriptor { Label = "v", ArrayLayerCount = 2 })),
                "What is wrong with one that would be wrong in any case");
            GC.KeepAlive(before);
        }

        // The texture went before its view, and that is all right.
        Check.Equal("t before", string.Join(' ', backend.Returned), "What has gone back");
        AssertClean(backend);
    }

    private static void InvalidTexturesHaveNoViews()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuTexture? invalid = null;
            GpuTextureView? view = null;
            ErrorOf(device, () => invalid = device.CreateTexture(Describe(0)));
            Check.Equal("The texture view \"v\" could not be created. The texture \"t\" is invalid.", ErrorOf(device, () => view = invalid!.CreateView(new GpuTextureViewDescriptor { Label = "v" })), "What is wrong with a view of an invalid texture");
            Check.Equal((false, 0), (view!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");

            // Without memory, they are invalid as well, but for another reason.
            GpuTexture texture = device.CreateTexture(Describe());
            backend.Failure = CreationFailure.OutOfMemory;
            Check.Equal("The texture \"t\" could not be created. There is not enough memory.", ErrorOf(device, () => invalid = device.CreateTexture(Describe()), GpuErrorFilter.OutOfMemory), "What is wrong with a texture");
            Check.Equal("The texture view without a label could not be created. There is not enough memory.", ErrorOf(device, () => view = texture.CreateView(), GpuErrorFilter.OutOfMemory), "What is wrong with a view");
            Check.True(!invalid!.IsValid && !view!.IsValid, "Neither is valid.");
            backend.Failure = null;

            backend.Lose("The GPU was reset.");
            SubmitAsIs(device);
            Check.True(!device.IsValid, "The device is lost.");
            int asked = backend.Asked.Count;
            Check.Equal(null, ErrorOf(device, () =>
            {
                Check.True(!texture.CreateView().IsValid, "A view of a lost device is invalid.");
                Check.True(!device.CreateTexture(Describe(0)).IsValid && !device.CreateSampler().IsValid, "So is everything else.");
            }), "What is wrong with that");
            Check.Equal(asked, backend.Asked.Count, "What the backend was asked for");
        }

        AssertClean(backend);
    }

    private static void SamplerIsAsDescribed()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            const GpuAddressMode Edge = GpuAddressMode.ClampToEdge;
            GpuSampler sampler = device.CreateSampler();
            Check.True(sampler.IsValid && sampler.Device == device && !sampler.IsComparison && !sampler.IsFiltering, "It is valid, and belongs to its device. It neither compares nor filters.");
            AssertPlan(new SamplerPlan(Edge, Edge, Edge, GpuFilterMode.Nearest, GpuFilterMode.Nearest, GpuMipmapFilterMode.Nearest, 0, 32, null, 1), "");

            sampler = device.CreateSampler(new GpuSamplerDescriptor
            {
                Label = "s",
                AddressModeU = GpuAddressMode.Repeat,
                AddressModeV = GpuAddressMode.MirrorRepeat,
                AddressModeW = GpuAddressMode.Repeat,
                MagFilter = GpuFilterMode.Linear,
                LodMinClamp = 0.5f,
                LodMaxClamp = 3.25f,
                Compare = GpuCompareFunction.Less,
            });
            Check.True(sampler.Label == "s" && sampler.IsComparison && sampler.IsFiltering, "It compares and filters.");
            AssertPlan(
                new SamplerPlan(GpuAddressMode.Repeat, GpuAddressMode.MirrorRepeat, GpuAddressMode.Repeat, GpuFilterMode.Linear, GpuFilterMode.Nearest, GpuMipmapFilterMode.Nearest, 0.5f, 3.25f, GpuCompareFunction.Less, 1), "s");

            // Any filter that is linear makes it filter.
            foreach (GpuSamplerDescriptor linear in new GpuSamplerDescriptor[] { new() { MagFilter = GpuFilterMode.Linear }, new() { MinFilter = GpuFilterMode.Linear }, new() { MipmapFilter = GpuMipmapFilterMode.Linear } })
                Check.True(device.CreateSampler(linear).IsFiltering, "It filters.");

            // No texture has more than 32 levels, so a backend hears of none beyond that.
            foreach ((float least, float most, float plannedLeast, float plannedMost) in new[]
            {
                (0, 33, 0, 32),
                (0, 4e30f, 0, 32),
                (4e30f, 4e30f, 32, 32),
                (0, float.PositiveInfinity, 0, 32),
                (float.PositiveInfinity, float.PositiveInfinity, 32, 32),
                (0, 0, 0, 0),
            })
            {
                Check.Equal(null, ErrorOf(device, () => device.CreateSampler(new GpuSamplerDescriptor { LodMinClamp = least, LodMaxClamp = most })), $"What is wrong with the levels from {least} to {most}");
                var plan = (SamplerPlan)backend.Asked[^1].Plan;
                Check.Equal((plannedLeast, plannedMost), (plan.LodMinClamp, plan.LodMaxClamp), $"What the backend hears of the levels from {least} to {most}");
            }
        }

        AssertClean(backend);

        void AssertPlan(SamplerPlan expected, string label) => Check.Equal(((object)expected, label), backend.Asked[^1], "What the backend was asked for");
    }

    private static void SamplersFollowTheRules()
    {
        const string Filters = "With a MaxAnisotropy of more than 1, all of its filters have to be linear.";
        const GpuFilterMode Linear = GpuFilterMode.Linear, Nearest = GpuFilterMode.Nearest;
        const GpuMipmapFilterMode LinearLevels = GpuMipmapFilterMode.Linear, NearestLevel = GpuMipmapFilterMode.Nearest;
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            foreach ((string problem, GpuSamplerDescriptor wrong, GpuSamplerDescriptor right) in new (string, GpuSamplerDescriptor, GpuSamplerDescriptor)[]
            {
                ("LodMinClamp has to be 0 or more, and it is -0.5.", new() { LodMinClamp = -0.5f }, new() { LodMinClamp = 0 }),
                ("LodMaxClamp is 1, and it has to be at least LodMinClamp, which is 1.5.", new() { LodMinClamp = 1.5f, LodMaxClamp = 1 }, new() { LodMinClamp = 1.5f, LodMaxClamp = 1.5f }),
                ("LodMaxClamp is NaN, and it has to be at least LodMinClamp, which is 0.", new() { LodMaxClamp = float.NaN }, new() { LodMaxClamp = 0 }),
                ("MaxAnisotropy has to be 1 or more.", new() { MaxAnisotropy = 0 }, new() { MaxAnisotropy = 1 }),
                (Filters, new() { MaxAnisotropy = 2, MagFilter = Nearest, MinFilter = Linear, MipmapFilter = LinearLevels }, new() { MaxAnisotropy = 2, MagFilter = Linear, MinFilter = Linear, MipmapFilter = LinearLevels }),
                (Filters, new() { MaxAnisotropy = 2, MagFilter = Linear, MinFilter = Nearest, MipmapFilter = LinearLevels }, new() { MaxAnisotropy = 1, MagFilter = Linear, MinFilter = Nearest, MipmapFilter = LinearLevels }),
                (Filters, new() { MaxAnisotropy = 2, MagFilter = Linear, MinFilter = Linear, MipmapFilter = NearestLevel }, new() { MaxAnisotropy = ushort.MaxValue, MagFilter = Linear, MinFilter = Linear, MipmapFilter = LinearLevels }),
            })
            {
                GpuSampler? sampler = null;
                int asked = backend.Asked.Count;
                Check.Equal(problem, string.Join(" ", GpuSampler.FindProblems(wrong)), "All that is wrong with a sampler");
                Check.Equal($"The sampler without a label could not be created. {problem}", ErrorOf(device, () => sampler = device.CreateSampler(wrong)), "What the device says of it");
                Check.Equal((false, asked), (sampler!.IsValid, backend.Asked.Count), "Whether it is valid, and what the backend was asked for");
                Check.Equal(null, ErrorOf(device, () => sampler = device.CreateSampler(right)), $"What is wrong with the counterpart to \"{problem}\"");
                Check.True(sampler.IsValid, "It is valid.");
            }

            // Something that is no number is not less than 0, but it is not 0 or more either.
            Check.Equal(
                "The sampler without a label could not be created. LodMinClamp has to be 0 or more, and it is NaN.",
                ErrorOf(device, () => device.CreateSampler(new GpuSamplerDescriptor { LodMinClamp = float.NaN })),
                "What the device says of a level that is no number");
        }

        AssertClean(backend);
    }

    private static void TexturesCountForTheirMemory()
    {
        var (instance, device, backend) = OpenDevice(Bc);
        using (instance)
        {
            foreach ((GpuTextureDescriptor descriptor, long bytes) in new[]
            {
                (Describe(256, 256), 256 * 256 * 4),
                (Describe(256, 256, 6), 256 * 256 * 4 * 6),
                (Describe(256, 256, usage: RenderAttachment, samples: 4), 256 * 256 * 4 * 4),
                (Describe(8192, 1, 1, Dimension.D1, Rgba32Float), 8192 * 16),

                // Each level has a quarter of the one before, or an eighth in 3D, but never less than a texel.
                (Describe(256, 256, 1, levels: 9), (256 * 256 + 128 * 128 + 64 * 64 + 32 * 32 + 16 * 16 + 8 * 8 + 4 * 4 + 2 * 2 + 1) * 4),
                (Describe(8192, 2, 1, levels: 3), (8192 * 2 + 4096 + 2048) * 4),
                (Describe(256, 256, 4, levels: 2), (256 * 256 + 128 * 128) * 4 * 4),
                (Describe(256, 256, 4, Dimension.D3, levels: 2), (256 * 256 * 4 + 128 * 128 * 2) * 4),

                // A block of 4x4 texels has 8 bytes here, and there are only whole ones.
                (Describe(256, 256, format: Bc1RgbaUnorm), 64 * 64 * 8),
                (Describe(256, 256, format: Bc1RgbaUnorm, levels: 9), (64 * 64 + 32 * 32 + 16 * 16 + 8 * 8 + 4 * 4 + 2 * 2 + 1 + 1 + 1) * 8),
                (Describe(256, 128, format: Depth24PlusStencil8), 256 * 128 * 8),
            })
                Check.Equal(bytes, device.CreateTexture(descriptor).Entry!.Cost, $"What a {descriptor.Dimension} texture of {descriptor.Size} counts for, with {descriptor.MipLevelCount} levels and the format {descriptor.Format}");
        }

        AssertClean(backend);
    }

    private static void WrittenLayersAreCounted()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            for (int seed = 0; seed < 200; seed++)
            {
                var random = new Random(seed);
                int levels = random.Next(1, 5), layers = random.Next(1, 7);
                bool hasBoth = random.Next(2) == 0;
                GpuTexture texture = device.CreateTexture(Describe(16, 16, (uint)layers, format: hasBoth ? Depth24PlusStencil8 : random.Next(2) == 0 ? Depth16Unorm : Rgba8Unorm, levels: (uint)levels));

                // The model: for each part, a place for every layer of every level.
                GpuTextureAspect[] parts = hasBoth ? [DepthOnly, StencilOnly] : [All];
                Dictionary<GpuTextureAspect, bool[,]> model = parts.ToDictionary(static part => part, _ => new bool[levels, layers]);
                for (int step = 0; step < 12; step++)
                {
                    TextureRange range = Choose();
                    bool isWritten = random.Next(3) > 0;
                    texture.SetWritten(range, isWritten);
                    foreach ((GpuTextureAspect part, uint level, uint layer) in Enumerate(range))
                        model[part][level, layer] = isWritten;

                    // Of any range it names each layer with nothing in it, once and in order, and those next to each other in one go.
                    range = Choose();
                    TextureRange[] found = [.. texture.FindUnwritten(range)];
                    Check.Equal(
                        string.Join(' ', Enumerate(range).Where(place => !model[place.Part][place.Level, place.Layer])),
                        string.Join(' ', found.SelectMany(Enumerate)),
                        $"With seed {seed}: what is not written of {range}");
                    Check.Equal(found.Length == 0, texture.IsWritten(range), $"With seed {seed}: whether all of {range} is written");
                    Check.True(found.All(static one => one is { MipLevelCount: 1, ArrayLayerCount: > 0 } && one.Aspect != All == (one.Aspect is DepthOnly or StencilOnly)), "Each has one level, and at least one layer.");
                    Check.True(
                        found.Zip(found.Skip(1)).All(static pair => (pair.First.Aspect, pair.First.BaseMipLevel) != (pair.Second.Aspect, pair.Second.BaseMipLevel) || pair.First.BaseArrayLayer + pair.First.ArrayLayerCount < pair.Second.BaseArrayLayer),
                        "None of them could be one with the next.");
                }

                TextureRange Choose()
                {
                    int level = random.Next(levels), layer = random.Next(layers);
                    return new TextureRange(hasBoth ? (GpuTextureAspect)random.Next(3) : All, (uint)level, (uint)random.Next(1, levels - level + 1), (uint)layer, (uint)random.Next(1, layers - layer + 1));
                }

                IEnumerable<(GpuTextureAspect Part, uint Level, uint Layer)> Enumerate(TextureRange range) =>
                    from part in parts
                    where range.Aspect == All || range.Aspect == part
                    from level in Enumerable.Range((int)range.BaseMipLevel, (int)range.MipLevelCount)
                    from layer in Enumerable.Range((int)range.BaseArrayLayer, (int)range.ArrayLayerCount)
                    select (part, (uint)level, (uint)layer);

                texture.Destroy();
            }

            // A level of a 3D texture is one thing, however deep it is.
            GpuTexture volume = device.CreateTexture(Describe(16, 16, 16, Dimension.D3, levels: 3));
            volume.SetWritten(new TextureRange(All, 1, 1, 0, 1), true);
            Check.Equal("0 2", string.Join(' ', volume.FindUnwritten(new TextureRange(All, 0, 3, 0, 1)).Select(static range => range.BaseMipLevel)), "The levels of a 3D texture that are not written");
        }

        AssertClean(backend);
    }

    private static void TestBackendNoticesMistakes()
    {
        TextureViewPlan right = new(null!, ViewDimension.D2Array, Rgba8Unorm, new TextureRange(All, 0, 2, 0, 3), CopySrc, "rgba");
        AssertNoticed("", right);
        AssertNoticed("v was to show mip levels that are not there.", right with { Range = new TextureRange(All, 1, 2, 0, 3) });
        AssertNoticed("v was to show mip levels that are not there.", right with { Range = new TextureRange(All, 0, 0, 0, 3) });
        AssertNoticed("v was to show layers that are not there.", right with { Range = new TextureRange(All, 0, 2, 1, 3) });
        AssertNoticed("v was to show layers that are not there.", right with { Range = new TextureRange(All, 0, 2, 0, 0) });
        AssertNoticed("v was to show a texture in a format that this was not made for.", right with { Format = Bgra8Unorm });
        AssertNoticed("v was to be used for something that its texture was not made for.", right with { Usage = CopyDst });
        AssertNoticed("v was to be used for something that its texture was not made for.", right with { Usage = None });
        AssertNoticed("v was to change the channels on a device that cannot.", right with { Swizzle = "bgra" });
        AssertNoticed("v was to show a texture that is not there.", right, static texture => texture.Destroy());

        const GpuAddressMode Edge = GpuAddressMode.ClampToEdge;
        SamplerPlan sampler = new(Edge, Edge, Edge, GpuFilterMode.Nearest, GpuFilterMode.Nearest, GpuMipmapFilterMode.Nearest, 0, 32, null, 1);
        AssertSamplerNoticed("", sampler);
        AssertSamplerNoticed("s was to use mip levels that there are not.", sampler with { LodMinClamp = -1 });
        AssertSamplerNoticed("s was to use mip levels that there are not.", sampler with { LodMinClamp = 2, LodMaxClamp = 1 });
        AssertSamplerNoticed("s was to use mip levels that there are not.", sampler with { LodMaxClamp = 33 });
        AssertSamplerNoticed("s was to use no texel at all.", sampler with { MaxAnisotropy = 0 });

        static void AssertNoticed(string complaint, TextureViewPlan plan, Action<GpuTexture>? before = null)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
            {
                GpuTexture texture = device.CreateTexture(Describe(16, 16, 3, levels: 2, usage: CopySrc));
                before?.Invoke(texture);
                Thing.Make(device, "v", plan with { Texture = (IGpuBackendTexture)texture.Entry!.Resource }, static (backend, plan, label) => backend.CreateTextureView(plan, label));
            }

            Check.Equal(complaint, string.Join(' ', backend.Complaints), "Complaints of the backend");
        }

        static void AssertSamplerNoticed(string complaint, SamplerPlan plan)
        {
            var (instance, device, backend) = OpenDevice();
            using (instance)
                Thing.Make(device, "s", plan, static (backend, plan, label) => backend.CreateSampler(plan, label));
            Check.Equal(complaint, string.Join(' ', backend.Complaints), "Complaints of the backend");
        }
    }
}
