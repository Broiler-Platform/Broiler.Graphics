namespace Broiler.Graphics.WebGpu;

/// <summary>A color. Where it goes to a format of integers, the numbers are integers too.</summary>
public readonly record struct GpuColor(double R, double G, double B, double A);

/// <summary>The size of a texture, in texels.</summary>
/// <param name="DepthOrArrayLayers">The depth of a 3D texture. For any other one, how many layers it has.</param>
public readonly record struct GpuExtent3D(uint Width, uint Height = 1, uint DepthOrArrayLayers = 1);
