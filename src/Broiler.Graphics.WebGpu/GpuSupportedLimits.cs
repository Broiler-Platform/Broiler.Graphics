using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu;

/// <summary>What an adapter or a device allows at most, or in the case of alignments at least. It begins with the defaults, which every adapter has.</summary>
/// <remarks>What each of them means is in the specification: https://www.w3.org/TR/webgpu/#limits.</remarks>
public sealed partial class GpuSupportedLimits
{
    private readonly ulong[] _values = [.. Defaults];

    /// <summary>The defaults.</summary>
    public GpuSupportedLimits()
    {
    }

    /// <summary>The defaults, but for these.</summary>
    public GpuSupportedLimits(IEnumerable<KeyValuePair<GpuLimit, ulong>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach ((GpuLimit limit, ulong value) in values)
            _values[(int)limit] = value;
    }

    public ulong this[GpuLimit limit]
    {
        get => _values[(int)limit];
        init => _values[(int)limit] = value;
    }

    /// <summary>Whether a value allows more than another one.</summary>
    internal static bool IsBetter(GpuLimit limit, ulong value, ulong other) => IsAlignment(limit) ? value < other : value > other;

    /// <summary>The name that a limit has in the specification.</summary>
    internal static string NameOf(GpuLimit limit)
    {
        string name = limit.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>What a device gets that requires these: nothing below the defaults, and in one stage as much as in the others.</summary>
    internal GpuSupportedLimits ForDevice()
    {
        var limits = new GpuSupportedLimits();
        foreach (GpuLimit limit in Enum.GetValues<GpuLimit>())
        {
            if (IsBetter(limit, this[limit], limits[limit]))
                limits._values[(int)limit] = this[limit];
        }

        // Whoever asks for more in one stage gets it in all of them.
        limits.RaiseEveryStage(GpuLimit.MaxStorageBuffersPerShaderStage, GpuLimit.MaxStorageBuffersInVertexStage, GpuLimit.MaxStorageBuffersInFragmentStage);
        limits.RaiseEveryStage(GpuLimit.MaxStorageTexturesPerShaderStage, GpuLimit.MaxStorageTexturesInVertexStage, GpuLimit.MaxStorageTexturesInFragmentStage);
        return limits.WithEqualStages();
    }

    /// <summary>
    /// The same, but the vertex and the fragment stage allow what every stage does. The specification has limits of their own for these
    /// two. They differ only without the core features, and nothing here is without those.
    /// </summary>
    internal GpuSupportedLimits WithEqualStages()
    {
        var limits = new GpuSupportedLimits();
        _values.CopyTo(limits._values, 0);
        limits._values[(int)GpuLimit.MaxStorageBuffersInVertexStage] = limits._values[(int)GpuLimit.MaxStorageBuffersInFragmentStage] = this[GpuLimit.MaxStorageBuffersPerShaderStage];
        limits._values[(int)GpuLimit.MaxStorageTexturesInVertexStage] = limits._values[(int)GpuLimit.MaxStorageTexturesInFragmentStage] = this[GpuLimit.MaxStorageTexturesPerShaderStage];
        return limits;
    }

    private void RaiseEveryStage(GpuLimit every, GpuLimit vertex, GpuLimit fragment) =>
        _values[(int)every] = Math.Max(this[every], Math.Max(this[vertex], this[fragment]));
}
