using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>What is behind an object that no backend hears of.</summary>
/// <remarks>
/// <para>Some are made from something that is destroyed. The specification has such an object as valid, and leaves it to the queue to refuse
/// whatever uses it. But a backend cannot make anything of a thing that has gone back.</para>
/// <para>Others are empty: a bind group with nothing in it, the layout for that, and a query set without queries. No pipeline and no query
/// uses them, so there is nothing that a backend would have to do.</para>
/// </remarks>
internal sealed class HollowThing : IGpuBackendTextureView, IGpuBackendBindGroupLayout, IGpuBackendBindGroup, IGpuBackendQuerySet
{
    public void Dispose()
    {
    }
}
