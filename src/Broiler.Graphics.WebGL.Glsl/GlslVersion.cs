namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>The versions of the language. The first line of a shader says in which one it is written.</summary>
internal enum GlslVersion
{
    /// <summary>GLSL ES 1.00, the language of WebGL 1. WebGL 2 takes it as well.</summary>
    Es100 = 100,

    /// <summary>GLSL ES 3.00, which only WebGL 2 has.</summary>
    Es300 = 300,
}
