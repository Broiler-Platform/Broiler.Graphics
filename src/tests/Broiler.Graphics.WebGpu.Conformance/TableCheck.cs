using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using Broiler.JSeal;

namespace Broiler.Graphics.WebGpu.Conformance;

/// <summary>
/// Compares what the core knows about limits, features, texture formats and vertex formats with what the suite knows. The core has it
/// from the specification, by a generator. The suite has tables of its own, written by hand. So a mistake on either side shows here.
/// </summary>
/// <remarks>Both sides state the same facts in the same words. Where a fact depends on the features of a device, it is stated for many sets of them.</remarks>
internal sealed class TableCheck(Suite suite, IJsEngineProvider engine)
{
    /// <summary>The features on which something in the table of formats depends. Those that only bring formats are not among them.</summary>
    private static readonly GpuFeatures[] Switches =
    [
        GpuFeatures.CoreFeaturesAndLimits, GpuFeatures.TextureCompressionBcSliced3d, GpuFeatures.TextureCompressionAstcSliced3d, GpuFeatures.Rg11b10UfloatRenderable,
        GpuFeatures.Bgra8UnormStorage, GpuFeatures.Float32Filterable, GpuFeatures.Float32Blendable, GpuFeatures.TextureFormatsTier1, GpuFeatures.TextureFormatsTier2,
    ];

    private const string MadeRenderable = "The table of the suite does not know that texture-formats-tier1 lets passes draw to this.";

    /// <summary>What is known to differ, and why.</summary>
    private static readonly Dictionary<string, string> Known = new()
    {
        ["limit maxImmediateSize"] = "The suite does not have this limit yet.",
        ["bgra8unormsrgb feature"] = "The suite has this rule in its tests of the compatibility mode, and not in its table.",
        ["rgba16unorm render cost"] = "The suite has an alignment of 4 here. The specification has 2, and so has the suite for all other formats of 16 bits.",
        ["r8snorm render cost"] = MadeRenderable,
        ["rg8snorm render cost"] = MadeRenderable,
        ["rgba8snorm render cost"] = MadeRenderable,
    };

    /// <summary>What the suite says, as JSON. The first parameter stands for the sets of features, as lists of names.</summary>
    /// <remarks>
    /// Formats and types appear without their dashes, because that is all that the core's own names can tell. What a format can do is
    /// asked for devices that have the format, so the feature that brings it is there in any case.
    /// </remarks>
    private const string Question = """
        ((sets) => (capabilities, formats, { globalTestConfig }) => {
          const facts = {}, plain = name => name.replaceAll('-', '');
          for (const [name, limit] of Object.entries(capabilities.getDefaultLimits('core'))) facts[`limit ${name}`] = `${limit.class} ${limit.default}`;
          for (const name of capabilities.kFeatureNames) facts[`feature ${name}`] = 'known';
          for (const name of capabilities.kVertexFormats) {
            const { type, byteSize } = capabilities.kVertexFormatInfo[name];
            facts[`vertex format ${name.replaceAll('-', '')}`] = `${{ uint: 'u32', sint: 'i32' }[type] ?? 'f32'}, ${byteSize} bytes`;
          }
          for (const format of formats.kAllTextureFormats) {
            const state = (what, value) => { facts[`${plain(format)} ${what}`] = String(value); };
            const { blockWidth, blockHeight, bytesPerBlock } = formats.getBlockInfoForTextureFormat(format);
            state('block', `${blockWidth} x ${blockHeight}`);
            const required = formats.getRequiredFeatureForTextureFormat(format);
            state('feature', required ?? 'none');
            state('without srgb', plain(formats.getBaseFormatForTextureFormat(format) ?? format));
            if (formats.isColorTextureFormat(format)) {
              state('color', `${plain(formats.sampleTypeForFormatAndAspect(format, 'all'))}, ${bytesPerBlock} bytes, alpha ${formats.isColorTextureFormatWithAlpha(format)}`);
            }
            for (const [aspect, has] of [['depth', formats.isDepthTextureFormat(format)], ['stencil', formats.isStencilTextureFormat(format)]]) {
              if (!has) continue;
              const only = `${aspect}-only`;
              const [out, into] = ['CopyT2B', 'CopyB2T'].map(type => formats.depthStencilBufferTextureCopySupported(type, format, only));
              state(aspect, `${plain(formats.sampleTypeForFormatAndAspect(format, only))} as ${plain(formats.resolvePerAspectFormat(format, only))}, ` +
                `to a buffer ${out}, from a buffer ${into}, ${out || into ? formats.depthStencilFormatAspectSize(format, only) : 0} bytes`);
            }
            if (formats.kPossibleColorRenderableTextureFormats.includes(format)) {
              state('render cost', `${formats.getColorRenderByteCost(format)} at ${formats.getColorRenderAlignment(format)}`);
            }
            for (const [use, isPossible] of Object.entries({
              render: formats.isTextureFormatUsableAsRenderAttachment,
              blend: formats.isTextureFormatBlendable,
              multisample: formats.isTextureFormatMultisampled,
              resolve: formats.isTextureFormatResolvable,
              filter: formats.isTextureFormatFilterable,
              write: (features, format) => formats.isTextureFormatUsableWithStorageAccessMode(features, format, 'write-only'),
              read: (features, format) => formats.isTextureFormatUsableWithStorageAccessMode(features, format, 'read-only'),
              'read and write': (features, format) => formats.isTextureFormatUsableWithStorageAccessMode(features, format, 'read-write'),
              '3D': (features, format) => formats.textureDimensionAndFormatCompatibleForDevice(features, '3d', format),
            })) {
              state(use, sets.map(names => {
                // A device without the core features is what the suite calls compatibility mode, and it wants to be told.
                globalTestConfig.compatibility = !names.includes('core-features-and-limits');
                return isPossible(new Set(required ? [...names, required] : names), format) ? 1 : 0;
              }).join(''));
            }
          }
          return JSON.stringify(facts);
        })
        """;

    /// <summary>All that a device can have of <see cref="Switches"/>, the simplest first. Whatever a feature requires is there as well.</summary>
    private readonly GpuFeatures[] _sets = [.. Enumerable.Range(0, 1 << Switches.Length)
        .Select(static bits => Switches.Where((_, index) => (bits >> index & 1) != 0).Aggregate(GpuFeatures.None, static (one, other) => one | other))
        .Select(Capabilities.WithRequired)
        .Distinct()
        .OrderBy(static features => BitOperations.PopCount((ulong)features))];

    /// <summary>Whether both know the same.</summary>
    public bool Run()
    {
        var watch = Stopwatch.StartNew();
        Dictionary<string, string> theirs, ours = Describe().ToDictionary();
        using (var loader = new SuiteLoader(engine, suite.Folder))
        {
            string sets = JsonSerializer.Serialize(_sets.Select(static features => Capabilities.NamesOf(features).Split(", ", StringSplitOptions.RemoveEmptyEntries)));
            theirs = JsonSerializer.Deserialize<Dictionary<string, string>>(
                loader.Ask($"{Question}({sets})", "webgpu/capability_info.js", "webgpu/format_info.js", "common/framework/test_config.js"))!;
        }

        string[] different = [.. ours.Keys.Union(theirs.Keys).Where(fact => ours.GetValueOrDefault(fact) != theirs.GetValueOrDefault(fact))];
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Tables: {ours.Count - different.Length:N0} of {ours.Count:N0} facts agree, on {Enum.GetValues<GpuLimit>().Length} limits, {Enum.GetValues<GpuFeatures>().Length - 1} features, {Enum.GetValues<GpuVertexFormat>().Length} vertex formats and {Enum.GetValues<GpuTextureFormat>().Length} texture formats with {_sets.Length} sets of features, {watch.Elapsed.TotalSeconds:F0} s"));
        foreach (string fact in different)
            Console.WriteLine($"  {fact}: {(Known.TryGetValue(fact, out string? reason) ? reason : Compare(ours.GetValueOrDefault(fact), theirs.GetValueOrDefault(fact)))}");
        // What is known to differ has to differ still. Otherwise nobody would ever take it off the list.
        foreach (string fact in Known.Keys.Except(different))
            Console.WriteLine($"  {fact}: This does not differ any more.");
        return different.Length == Known.Count && different.All(Known.ContainsKey);
    }

    private string Compare(string? core, string? suite)
    {
        if (core?.Length != _sets.Length || suite?.Length != _sets.Length)
            return $"The core says {core ?? "nothing"}, and the suite {suite ?? "nothing"}.";

        int[] places = [.. Enumerable.Range(0, _sets.Length).Where(place => core[place] != suite[place])];
        string features = _sets[places[0]] == GpuFeatures.None ? "no feature at all" : Capabilities.NamesOf(_sets[places[0]]);
        return $"With {features}, the core says {(core[places[0]] == '1' ? "yes and the suite no" : "no and the suite yes")}. {places.Length} of {_sets.Length} sets of features differ.";
    }

    /// <summary>What the core says, in the words of <see cref="Question"/>.</summary>
    private IEnumerable<KeyValuePair<string, string>> Describe()
    {
        var limits = new GpuSupportedLimits();
        foreach (GpuLimit limit in Enum.GetValues<GpuLimit>())
            yield return new($"limit {GpuSupportedLimits.NameOf(limit)}", $"{(GpuSupportedLimits.IsAlignment(limit) ? "alignment" : "maximum")} {limits[limit]}");
        foreach (GpuFeatures feature in Enum.GetValues<GpuFeatures>().Where(static feature => feature != GpuFeatures.None))
            yield return new($"feature {Capabilities.NamesOf(feature)}", "known");
        foreach (GpuVertexFormat format in Enum.GetValues<GpuVertexFormat>())
            yield return new($"vertex format {Plain(format).Replace("_", "")}", $"{Plain(VertexFormats.Get(format).Scalar)}, {VertexFormats.Get(format).Bytes} bytes");

        foreach (GpuTextureFormat format in Enum.GetValues<GpuTextureFormat>())
        {
            TextureFormatInfo info = TextureFormats.Get(format);
            yield return State("block", $"{info.BlockWidth} x {info.BlockHeight}");
            yield return State("feature", info.Feature == GpuFeatures.None ? "none" : Capabilities.NamesOf(info.Feature));
            yield return State("without srgb", Plain(info.Linear));
            if (info.Color is { } color)
                yield return State("color", $"{(color.Filterable == TextureFormatInfo.Always ? "float" : Plain(color.SampleType))}, {color.Bytes} bytes, alpha {Plain(info.Components == 4)}");
            if (info.Depth is { } depth)
                yield return State("depth", DescribeAspect(depth));
            if (info.Stencil is { } stencil)
                yield return State("stencil", DescribeAspect(stencil));
            if (info.RenderCost > 0)
                yield return State("render cost", $"{info.RenderCost} at {info.RenderAlignment}");

            foreach ((string use, GpuFeatures takes) in ((string, GpuFeatures)[])
            [
                ("render", info.Render), ("blend", info.Blend), ("multisample", info.Multisample), ("resolve", info.Resolve), ("filter", info.Color?.Filterable ?? TextureFormatInfo.Never),
                ("write", info.WriteOnly), ("read", info.ReadOnly), ("read and write", info.ReadWrite), ("3D", info.In3D),
            ])
            {
                yield return State(use, string.Concat(_sets.Select(features => (features | info.Feature).Has(takes) ? '1' : '0')));
            }

            KeyValuePair<string, string> State(string what, string value) => new($"{Plain(format)} {what}", value);
        }

        static string DescribeAspect(TextureAspectInfo part) =>
            $"{Plain(part.SampleType)} as {Plain(part.Format)}, to a buffer {Plain(part.CanCopyToBuffer)}, from a buffer {Plain(part.CanCopyFromBuffer)}, {part.Bytes} bytes";

        static string Plain<T>(T value) => value!.ToString()!.ToLowerInvariant();
    }
}
