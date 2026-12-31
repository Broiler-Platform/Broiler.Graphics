using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

/// <summary>What is behind an object that was made from something that is destroyed.</summary>
/// <remarks>
/// The specification has such an object as valid, and leaves it to the queue to refuse whatever uses it. A backend cannot make anything of
/// a thing that has gone back, so it never hears of this.
/// </remarks>
internal sealed class HollowThing : IGpuBackendTextureView
{
    public void Dispose()
    {
    }
}
