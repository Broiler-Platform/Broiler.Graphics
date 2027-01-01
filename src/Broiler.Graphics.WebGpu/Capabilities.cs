using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.GpuLimit;

namespace Broiler.Graphics.WebGpu;

/// <summary>The rules on features and limits.</summary>
internal static partial class Capabilities
{
    /// <summary>Whether all of these are there.</summary>
    public static bool Has(this GpuFeatures features, GpuFeatures required) => (features & required) == required;

    /// <summary>The features, and all that they require in turn.</summary>
    public static GpuFeatures WithRequired(GpuFeatures features)
    {
        for (GpuFeatures before = GpuFeatures.None; before != features;)
        {
            before = features;
            foreach ((GpuFeatures feature, _, GpuFeatures requires) in Features)
                features |= before.Has(feature) ? requires : GpuFeatures.None;
        }

        return features;
    }

    /// <summary>The names that features have in the specification.</summary>
    public static IEnumerable<string> GetNames(GpuFeatures features) => Features.Where(known => features.Has(known.Feature)).Select(static known => known.Name);

    /// <summary>The same, for people to read.</summary>
    public static string NamesOf(GpuFeatures features) => string.Join(", ", GetNames(features));

    /// <summary>What to add to a sentence about something that a device cannot do: the features that it would take. Nothing, if there are none for it.</summary>
    public static string Without(GpuFeatures required) => required.Has(TextureFormatInfo.Never) ? "" : $" on a device without {NamesOf(required)}";

    /// <summary>What the specification guarantees of every adapter and this one does not keep, in words.</summary>
    /// <remarks>https://www.w3.org/TR/webgpu/#adapter-capability-guarantees</remarks>
    public static IEnumerable<string> FindBrokenGuarantees(GpuFeatures features, GpuSupportedLimits limits)
    {
        if (!features.Has(GpuFeatures.TextureCompressionBc) && !features.Has(GpuFeatures.TextureCompressionEtc2 | GpuFeatures.TextureCompressionAstc))
            yield return "It has neither texture-compression-bc nor both of texture-compression-etc2 and texture-compression-astc.";
        if (WithRequired(features) != features)
            yield return $"Its features require others that it lacks: {NamesOf(WithRequired(features) & ~features)}.";

        var defaults = new GpuSupportedLimits();
        foreach (GpuLimit limit in Enum.GetValues<GpuLimit>())
        {
            if (GpuSupportedLimits.IsBetter(limit, defaults[limit], limits[limit]))
                yield return $"{Show(limit)} and falls short of the default, {defaults[limit]}.";
            if (GpuSupportedLimits.IsAlignment(limit) && !ulong.IsPow2(limits[limit]))
                yield return $"{Show(limit)} and no power of 2.";
            if (GpuSupportedLimits.IsAlignment(limit) && limits[limit] < 32)
                yield return $"{Show(limit)} and below 32.";
        }

        ulong bindingsPerStage = limits[MaxSampledTexturesPerShaderStage] + limits[MaxSamplersPerShaderStage] + limits[MaxStorageBuffersPerShaderStage]
            + limits[MaxStorageTexturesPerShaderStage] + limits[MaxUniformBuffersPerShaderStage];
        if (limits[MaxBindingsPerBindGroup] < 2 * bindingsPerStage)
            yield return $"{Show(MaxBindingsPerBindGroup)} and below {2 * bindingsPerStage}, which is what two stages can use.";

        foreach ((GpuLimit limit, GpuLimit other) in ((GpuLimit, GpuLimit)[])
        [
            (MaxBindGroups, MaxBindGroupsPlusVertexBuffers),
            (MaxVertexBuffers, MaxBindGroupsPlusVertexBuffers),
            (MaxUniformBufferBindingSize, MaxBufferSize),
            (MaxStorageBufferBindingSize, MaxBufferSize),
            (MaxComputeWorkgroupSizeX, MaxComputeInvocationsPerWorkgroup),
            (MaxComputeWorkgroupSizeY, MaxComputeInvocationsPerWorkgroup),
            (MaxComputeWorkgroupSizeZ, MaxComputeInvocationsPerWorkgroup),
        ])
        {
            if (limits[limit] > limits[other])
                yield return $"{Show(limit)} and beyond {Show(other)}.";
        }

        if (limits[MaxComputeInvocationsPerWorkgroup] > (UInt128)limits[MaxComputeWorkgroupSizeX] * limits[MaxComputeWorkgroupSizeY] * limits[MaxComputeWorkgroupSizeZ])
            yield return $"{Show(MaxComputeInvocationsPerWorkgroup)} and beyond what the three sizes of a workgroup allow together.";

        foreach (GpuLimit limit in (GpuLimit[])[MaxStorageBufferBindingSize, MaxVertexBufferArrayStride, MaxImmediateSize])
        {
            if (limits[limit] % 4 != 0)
                yield return $"{Show(limit)} and no multiple of 4.";
        }

        string Show(GpuLimit limit) => $"{GpuSupportedLimits.NameOf(limit)} is {limits[limit]}";
    }
}
