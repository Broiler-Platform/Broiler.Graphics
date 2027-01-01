namespace Broiler.Graphics.WebGL;

/// <summary>What the numbers of a picture stand for.</summary>
public enum WebGLColorSpace
{
    /// <summary><c>srgb</c>, the usual one.</summary>
    Srgb,

    /// <summary><c>srgb-linear</c>: twice the number is twice the light.</summary>
    SrgbLinear,

    /// <summary><c>display-p3</c>: with stronger colours than sRGB has.</summary>
    DisplayP3,

    /// <summary><c>display-p3-linear</c></summary>
    DisplayP3Linear,
}
