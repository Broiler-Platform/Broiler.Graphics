namespace Broiler.Graphics.WebGpu;

/// <summary>A color. Where it goes to a format of integers, the numbers are integers too.</summary>
public readonly record struct GpuColor(double R, double G, double B, double A);

/// <summary>The size of a texture, in texels.</summary>
/// <param name="DepthOrArrayLayers">The depth of a 3D texture. For any other one, how many layers it has.</param>
public readonly record struct GpuExtent3D(uint Width, uint Height = 1, uint DepthOrArrayLayers = 1);

/// <summary>A place in a mip level of a texture, in texels.</summary>
/// <param name="Z">How deep it is in a 3D texture. For any other one, the layer.</param>
public readonly record struct GpuOrigin3D(uint X = 0, uint Y = 0, uint Z = 0);
