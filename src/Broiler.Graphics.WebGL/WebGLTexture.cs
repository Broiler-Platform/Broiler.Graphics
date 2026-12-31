using System;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>One image of a texture. Without a format, there is none.</summary>
internal readonly record struct TextureImage(TextureFormat? Format, int Width, int Height)
{
    public bool IsEmpty => Format is null || Width == 0 || Height == 0;

    public long ByteLength => Format?.SizeOf(Width, Height) ?? 0;
}

/// <summary>An image that shaders can read from, or the six sides of a cube, each with its smaller versions.</summary>
public sealed class WebGLTexture : WebGLObject
{
    /// <summary>One for each level, and for a cube map all levels of a side together.</summary>
    private TextureImage[] _images = [];

    private int _levels;
    private uint _minFilter = GL_NEAREST_MIPMAP_LINEAR;
    private uint _magFilter = GL_LINEAR;
    private uint _wrapS = GL_REPEAT;
    private uint _wrapT = GL_REPEAT;
    private bool _isKnown;
    private bool _isComplete;
    private WebGLExtensions _needs;

    internal WebGLTexture(WebGLContext context, uint name) : base(context, name)
    {
    }

    /// <summary>
    /// <c>TEXTURE_2D</c> or <c>TEXTURE_CUBE_MAP</c>, whatever it was first bound to. It never changes. Before
    /// that it is 0.
    /// </summary>
    internal uint Target { get; private set; }

    internal int Sides => Target == GL_TEXTURE_CUBE_MAP ? 6 : 1;

    internal uint MinFilter
    {
        get => _minFilter;
        set => Change(ref _minFilter, value);
    }

    internal uint MagFilter
    {
        get => _magFilter;
        set => Change(ref _magFilter, value);
    }

    internal uint WrapS
    {
        get => _wrapS;
        set => Change(ref _wrapS, value);
    }

    internal uint WrapT
    {
        get => _wrapT;
        set => Change(ref _wrapT, value);
    }

    /// <summary>For the extension <c>EXT_texture_filter_anisotropic</c>.</summary>
    internal float Anisotropy { get; set; } = 1;

    /// <summary>The format for which the driver's texture is set up now, or null.</summary>
    internal TextureFormat? DriverFormat { get; set; }

    internal void SetTarget(uint target, int levels)
    {
        Target = target;
        _levels = levels;
        _images = new TextureImage[levels * Sides];
    }

    /// <summary>The image of a side and a level.</summary>
    internal TextureImage GetImage(int side, int level) => _images[(side * _levels) + level];

    internal void SetImage(int side, int level, TextureImage image)
    {
        _images[(side * _levels) + level] = image;
        _isKnown = false;
        Context.ImagesChanged();
    }

    /// <summary>
    /// Whether all six sides are there and alike. Only then one of them can be part of a framebuffer (OpenGL ES
    /// 2.0, 4.4.5). A flat texture has only one.
    /// </summary>
    internal bool HasAllSides()
    {
        for (int side = 1; side < Sides; side++)
        {
            if (GetImage(side, 0) != GetImage(0, 0))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Whether shaders get something out of it. If not, they see black. A driver for OpenGL ES 3.0 has other
    /// rules than those of WebGL 1 here, which are in OpenGL ES 2.0 (3.8.2).
    /// </summary>
    internal bool IsComplete(WebGLExtensions enabled)
    {
        if (!_isKnown)
        {
            _isComplete = FindOut(out _needs);
            _isKnown = true;
        }

        return _isComplete && (_needs & ~enabled) == 0;
    }

    /// <summary>The number of levels down to a single texel.</summary>
    internal static int LevelsOf(int width, int height) => BitOperations.Log2((uint)Math.Max(Math.Max(width, height), 1)) + 1;

    private bool FindOut(out WebGLExtensions needs)
    {
        needs = WebGLExtensions.None;
        TextureImage first = GetImage(0, 0);
        if (first.IsEmpty)
            return false;

        // Images whose sides are no powers of two are never repeated and have no smaller versions.
        bool usesLevels = MinFilter is not (GL_NEAREST or GL_LINEAR);
        bool isPowerOfTwo = BitOperations.IsPow2(first.Width) && BitOperations.IsPow2(first.Height);
        if (!isPowerOfTwo && (usesLevels || WrapS != GL_CLAMP_TO_EDGE || WrapT != GL_CLAMP_TO_EDGE))
            return false;

        int levels = usesLevels ? LevelsOf(first.Width, first.Height) : 1;
        for (int side = 0; side < Sides; side++)
        {
            for (int level = 0; level < levels; level++)
            {
                if (GetImage(side, level) != new TextureImage(first.Format, Math.Max(first.Width >> level, 1), Math.Max(first.Height >> level, 1)))
                    return false;
            }
        }

        bool mixesTexels = MagFilter == GL_LINEAR || MinFilter is not (GL_NEAREST or GL_NEAREST_MIPMAP_NEAREST);
        needs = !mixesTexels ? WebGLExtensions.None : first.Format!.Type switch
        {
            GL_FLOAT => WebGLExtensions.TextureFloatLinear,
            TextureFormat.HalfFloatOes => WebGLExtensions.TextureHalfFloatLinear,
            _ => WebGLExtensions.None,
        };
        return true;
    }

    private void Change(ref uint field, uint value)
    {
        field = value;
        _isKnown = false;
    }
}
