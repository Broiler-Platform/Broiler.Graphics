using System;
using System.Numerics;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

/// <summary>One image of a texture. Without a format, there is none.</summary>
/// <param name="Depth">The layers of an array texture, or the third side of a texture with three dimensions. Otherwise 1.</param>
internal readonly record struct TextureImage(ImageFormat? Format, int Width, int Height, int Depth = 1)
{
    public bool IsEmpty => Format is null || Width == 0 || Height == 0 || Depth == 0;

    public long ByteLength => Format?.SizeOf(Width, Height, Depth) ?? 0;

    /// <summary>Whether this is the image that belongs to a level, if another one is where the levels begin.</summary>
    /// <param name="steps">How many levels lie between the two.</param>
    /// <param name="isVolume">Whether the third side shrinks as well. The layers of an array texture never get fewer.</param>
    public bool IsSmallerVersion(TextureImage first, int steps, bool isVolume) => Format is not null && Format.IsLike(first.Format!) &&
        Width == Shrink(first.Width, steps) && Height == Shrink(first.Height, steps) && Depth == (isVolume ? Shrink(first.Depth, steps) : first.Depth);

    /// <summary>The smaller version on a later level.</summary>
    public TextureImage SmallerVersion(int steps, bool isVolume) =>
        new(Format, Shrink(Width, steps), Shrink(Height, steps), isVolume ? Shrink(Depth, steps) : Depth);

    private static int Shrink(int length, int steps) => Math.Max(length >> steps, 1);
}

/// <summary>
/// An image that shaders can read from, with its smaller versions. It can also be a cube with six sides, or, in WebGL 2,
/// have layers or a third dimension.
/// </summary>
public sealed class WebGLTexture : WebGLObject
{
    /// <summary>One for each level, and for a cube map all levels of a side together.</summary>
    private TextureImage[] _images = [];

    private int _levels;
    private Sampling _sampling = new();
    private int _baseLevel;
    private int _maxLevel = 1000;

    /// <summary>What was found out last about completeness, and for which settings. It holds until something changes.</summary>
    private (Sampling Sampling, WebGLExtensions Enabled, bool IsComplete)? _known;

    internal WebGLTexture(WebGLContext context, uint name) : base(context, name)
    {
    }

    /// <summary>
    /// The target that it was first bound to, such as <c>TEXTURE_2D</c>. It never changes. Before that it is 0.
    /// </summary>
    internal uint Target { get; private set; }

    internal int Sides => Target == GL_TEXTURE_CUBE_MAP ? 6 : 1;

    private bool IsVolume => Target == GL_TEXTURE_3D;

    /// <summary>How a shader reads from it, unless there is a sampler object.</summary>
    internal Sampling Sampling
    {
        get => _sampling;
        set
        {
            _sampling = value;
            _known = null;
        }
    }

    /// <summary>The first level that counts, as the page has set it.</summary>
    internal int BaseLevel
    {
        get => _baseLevel;
        set
        {
            _baseLevel = value;
            Changed();
        }
    }

    /// <summary>The last one.</summary>
    internal int MaxLevel
    {
        get => _maxLevel;
        set
        {
            _maxLevel = value;
            Changed();
        }
    }

    /// <summary>How many levels <c>texStorage2D</c> has made, or 0. With that, nobody can change a size or a format any more.</summary>
    internal int FixedLevels { get; set; }

    /// <summary>The format for which the driver's texture is set up now, or null.</summary>
    internal ImageFormat? DriverFormat { get; set; }

    /// <summary>The first level that counts in the end: one that exists, if there are fixed ones.</summary>
    internal int FirstLevel => FixedLevels > 0 ? Math.Min(BaseLevel, FixedLevels - 1) : BaseLevel;

    /// <summary>The last level that belongs to the first one (OpenGL ES 3.0, 3.8.10).</summary>
    internal int LastLevel
    {
        get
        {
            if (FixedLevels > 0)
                return Math.Clamp(MaxLevel, FirstLevel, FixedLevels - 1);
            TextureImage first = First;
            return (int)Math.Min((long)FirstLevel + LevelsOf(first) - 1, MaxLevel);
        }
    }

    /// <summary>The image that a shader gets if it does not look at smaller versions. For a cube map, that is the one of the first side.</summary>
    internal TextureImage First => GetImage(0, FirstLevel);

    internal void SetTarget(uint target, int levels)
    {
        Target = target;
        _levels = levels;
        _images = new TextureImage[levels * Sides];
    }

    /// <summary>The image of a side and a level. Levels that cannot exist have none.</summary>
    internal TextureImage GetImage(int side, int level) => level < _levels ? _images[(side * _levels) + level] : default;

    internal void SetImage(int side, int level, TextureImage image)
    {
        ref TextureImage at = ref _images[(side * _levels) + level];
        if (at == image)
            return;

        at = image;
        Changed();
    }

    /// <summary>How many bytes all images take.</summary>
    internal long ByteLength
    {
        get
        {
            long length = 0;
            foreach (TextureImage image in _images)
                length += image.ByteLength;
            return length;
        }
    }

    /// <summary>Forgets all images, before others take their place.</summary>
    internal void ClearImages()
    {
        Array.Clear(_images);
        Changed();
    }

    /// <summary>
    /// Whether all six sides are there and alike on a level. Only then one of them can be part of a framebuffer in WebGL 1
    /// (OpenGL ES 2.0, 4.4.5). A flat texture has only one.
    /// </summary>
    internal bool HasAllSides(int level = 0)
    {
        TextureImage first = GetImage(0, level);
        for (int side = 1; side < Sides; side++)
        {
            TextureImage image = GetImage(side, level);
            if (image.Format is null || first.Format is null || !image.Format.IsLike(first.Format) || (image.Width, image.Height) != (first.Width, first.Height))
                return false;
        }

        return Sides == 1 || (!first.IsEmpty && first.Width == first.Height);
    }

    /// <summary>
    /// Whether an image can be part of a framebuffer in WebGL 2: it has to be one that a shader could get, and if it is not
    /// the first one, all versions have to fit together (OpenGL ES 3.0, 4.4.4.1). As in WebGL 1, a cube map needs all sides.
    /// Like Chromium, this also takes the first one if it lies beyond the last.
    /// </summary>
    internal bool CanDrawInto(int level) => FixedLevels > 0
        ? level < FixedLevels
        : HasAllSides(FirstLevel) && (level == FirstLevel || (level > FirstLevel && level <= LastLevel && HasSmallerVersions()));

    /// <summary>
    /// Whether shaders get something out of it. If not, they see black. The rules of WebGL 1 are in OpenGL ES 2.0 (3.8.2),
    /// and those of WebGL 2 in OpenGL ES 3.0 (3.8.13). A driver knows only the latter.
    /// </summary>
    internal bool IsComplete(in Sampling sampling, WebGLExtensions enabled, bool isWebGL2)
    {
        if (_known is not var (known, extensions, isComplete) || extensions != enabled || known != sampling)
        {
            isComplete = isWebGL2 ? HasEverything(sampling, enabled) : HasEverythingForWebGL1(sampling, enabled);
            _known = (sampling, enabled, isComplete);
        }

        return isComplete;
    }

    /// <summary>The number of levels down to a single texel.</summary>
    internal static int LevelsOf(int width, int height) => BitOperations.Log2((uint)Math.Max(Math.Max(width, height), 1)) + 1;

    /// <summary>The number of levels down to an image that cannot shrink any more.</summary>
    internal int LevelsOf(TextureImage image) => LevelsOf(Math.Max(image.Width, IsVolume ? image.Depth : 1), image.Height);

    private bool HasEverything(in Sampling sampling, WebGLExtensions enabled)
    {
        TextureImage first = First;
        if (first.IsEmpty || !HasAllSides(FirstLevel) || (sampling.UsesLevels && !HasSmallerVersions()))
            return false;
        if (!sampling.MixesTexels)
            return true;

        // Whether a comparison mixes its results is up to the driver, and no reason to refuse (WebGL 2.0, 6.44).
        return first.Format!.IsDepth ? sampling.Compares : first.Format.CanFilter(enabled);
    }

    /// <summary>Whether the first level has all smaller versions, as far as they count.</summary>
    private bool HasSmallerVersions()
    {
        int start = FirstLevel;
        if (start > MaxLevel && FixedLevels == 0)
            return false;

        for (int side = 0; side < Sides; side++)
        {
            TextureImage first = GetImage(side, start);
            if (first.IsEmpty)
                return false;
            for (int level = start + 1; level <= LastLevel; level++)
            {
                if (!GetImage(side, level).IsSmallerVersion(first, level - start, IsVolume))
                    return false;
            }
        }

        return true;
    }

    private bool HasEverythingForWebGL1(in Sampling sampling, WebGLExtensions enabled)
    {
        TextureImage first = GetImage(0, 0);
        if (first.IsEmpty)
            return false;

        // Images whose sides are no powers of two are never repeated and have no smaller versions.
        bool isPowerOfTwo = BitOperations.IsPow2(first.Width) && BitOperations.IsPow2(first.Height);
        if (!isPowerOfTwo && (sampling.UsesLevels || sampling.WrapS != GL_CLAMP_TO_EDGE || sampling.WrapT != GL_CLAMP_TO_EDGE))
            return false;

        int levels = sampling.UsesLevels ? LevelsOf(first) : 1;
        for (int side = 0; side < Sides; side++)
        {
            for (int level = 0; level < levels; level++)
            {
                if (GetImage(side, level) != first.SmallerVersion(level, isVolume: false))
                    return false;
            }
        }

        // OpenGL ES 3.0 would want sharp edges for depths. WebGL 1 leaves it open what comes out.
        return !sampling.MixesTexels || first.Format!.IsDepth || first.Format.CanFilter(enabled);
    }

    private void Changed()
    {
        _known = null;
        Context.ImagesChanged();
    }
}
