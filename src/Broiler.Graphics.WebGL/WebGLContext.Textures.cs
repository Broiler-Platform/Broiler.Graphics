using Broiler.Graphics.Imaging;
using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Textures.
public sealed partial class WebGLContext
{
    /// <summary><c>activeTexture</c></summary>
    public void ActiveTexture(uint texture)
    {
        if (!Begin())
            return;
        if (texture < GL_TEXTURE0 || texture - GL_TEXTURE0 >= (uint)_state.TextureUnits.Length)
        {
            Fail(GL_INVALID_ENUM, "activeTexture", "There is no such texture unit.");
            return;
        }

        _state.ActiveTexture = (int)(texture - GL_TEXTURE0);
        _gl.ActiveTexture(texture);
    }

    /// <summary><c>bindTexture</c>. Null means none.</summary>
    public void BindTexture(uint target, WebGLTexture? texture)
    {
        const string Operation = "bindTexture";
        if (!Begin() || !CanBind(texture, Operation))
            return;
        if (texture is { WasBound: true } && texture.Target != target)
        {
            Fail(GL_INVALID_OPERATION, Operation, "The texture was bound to another target before.");
            return;
        }

        if (target is not (GL_TEXTURE_2D or GL_TEXTURE_CUBE_MAP))
        {
            Fail(GL_INVALID_ENUM, Operation, "The target is neither TEXTURE_2D nor TEXTURE_CUBE_MAP.");
            return;
        }

        if (texture is { WasBound: false })
        {
            texture.SetTarget(target, WebGLTexture.LevelsOf(LongestSide(target), 1));
            texture.WasBound = true;
        }

        ref TextureUnit unit = ref _state.TextureUnits[_state.ActiveTexture];
        if (target == GL_TEXTURE_2D)
            unit.Texture2D = texture;
        else
            unit.CubeMap = texture;
        _gl.BindTexture(target, texture?.Name ?? 0);
    }

    /// <summary><c>texParameterf</c></summary>
    public void TexParameterf(uint target, uint name, float value) => SetParameter(target, name, value, "texParameterf");

    /// <summary><c>texParameteri</c></summary>
    public void TexParameteri(uint target, uint name, int value) => SetParameter(target, name, value, "texParameteri");

    /// <summary><c>getTexParameter</c></summary>
    public WebGLValue GetTexParameter(uint target, uint name)
    {
        const string Operation = "getTexParameter";
        if (!Begin() || !TryGetWhole(target, Operation, out WebGLTexture? texture))
            return WebGLValue.Null;

        switch (name)
        {
            case GL_TEXTURE_MIN_FILTER:
                return WebGLValue.From(texture.MinFilter);
            case GL_TEXTURE_MAG_FILTER:
                return WebGLValue.From(texture.MagFilter);
            case GL_TEXTURE_WRAP_S:
                return WebGLValue.From(texture.WrapS);
            case GL_TEXTURE_WRAP_T:
                return WebGLValue.From(texture.WrapT);
            case WebGLExtension.TextureMaxAnisotropy when Has(WebGLExtensions.TextureFilterAnisotropic):
                return WebGLValue.From(texture.Anisotropy);
            default:
                Fail(GL_INVALID_ENUM, Operation, "Textures have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary><c>texImage2D</c> without texels. They are zero, and depths are 1.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type) =>
        SetImage(target, level, internalFormat, width, height, border, format, type, hasTexels: false, default);

    /// <summary><c>texImage2D</c> with memory of the script. Null is the same as without texels.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, IWebGLClientMemory? pixels) =>
        SetImage(target, level, internalFormat, width, height, border, format, type, pixels is not null, pixels is null ? default : new ClientBytes(pixels));

    /// <summary><c>texImage2D</c> with bytes, laid out as <c>pixelStorei</c> says.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, ReadOnlySpan<byte> pixels) =>
        SetImage(target, level, internalFormat, width, height, border, format, type, hasTexels: true, new ClientBytes(pixels));

    /// <summary>
    /// <c>texImage2D</c> with an image, a canvas or anything else that has pixels. They decide the size.
    /// </summary>
    /// <param name="picture">
    /// Its colours are sRGB and not multiplied with their alpha. Null stands for an image without pixels, such as one
    /// that is still loading. That is an error. Whether a page may see the pixels is for the caller to find out.
    /// </param>
    public void TexImage2D(uint target, int level, uint internalFormat, uint format, uint type, BBitmap? picture) =>
        SetImage(target, level, internalFormat, picture?.Width ?? 0, picture?.Height ?? 0, border: 0, format, type, hasTexels: true, new ClientBytes(picture));

    /// <summary><c>texSubImage2D</c> with memory of the script. Null is an error.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, IWebGLClientMemory? pixels) =>
        SetPart(target, level, x, y, width, height, format, type, pixels is not null, pixels is null ? default : new ClientBytes(pixels));

    /// <summary><c>texSubImage2D</c> with bytes.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, ReadOnlySpan<byte> pixels) =>
        SetPart(target, level, x, y, width, height, format, type, hasTexels: true, new ClientBytes(pixels));

    /// <summary><c>texSubImage2D</c> with an image, a canvas or anything else that has pixels.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, uint format, uint type, BBitmap? picture) =>
        SetPart(target, level, x, y, picture?.Width ?? 0, picture?.Height ?? 0, format, type, hasTexels: true, new ClientBytes(picture));

    /// <summary><c>compressedTexImage2D</c> with memory of the script.</summary>
    public void CompressedTexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, IWebGLClientMemory data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressed(target, level, internalFormat, width, height, border, new ClientBytes(data));
    }

    /// <summary><c>compressedTexImage2D</c> with bytes.</summary>
    public void CompressedTexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, ReadOnlySpan<byte> data) =>
        SetCompressed(target, level, internalFormat, width, height, border, new ClientBytes(data));

    /// <summary><c>compressedTexSubImage2D</c> with memory of the script.</summary>
    public void CompressedTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, IWebGLClientMemory data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressedPart(target, level, x, y, width, height, format, new ClientBytes(data));
    }

    /// <summary><c>compressedTexSubImage2D</c> with bytes.</summary>
    public void CompressedTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, ReadOnlySpan<byte> data) =>
        SetCompressedPart(target, level, x, y, width, height, format, new ClientBytes(data));

    /// <summary>
    /// <c>copyTexImage2D</c>: an image from the framebuffer. What lies outside of that is zero (6.11).
    /// </summary>
    public void CopyTexImage2D(uint target, int level, uint internalFormat, int x, int y, int width, int height, int border)
    {
        const string Operation = "copyTexImage2D";
        if (!Begin() || !TryGetSide(target, Operation, out WebGLTexture? texture, out int side))
            return;
        if (TextureFormat.Find(internalFormat, GL_UNSIGNED_BYTE, WebGLExtensions.None) is not { } format)
        {
            Fail(GL_INVALID_ENUM, Operation, "The format is none of ALPHA, RGB, RGBA, LUMINANCE and LUMINANCE_ALPHA.");
            return;
        }

        if (!HasNoConflict(Operation) || !IsLevel(target, level, Operation) || !IsBox(width, height, Operation) || !HasNoBorder(border, Operation) ||
            !HasLevels(level, width, height, Operation) || !IsSource(x, y, width, height, Operation) || !HasCompleteFramebuffer(Operation) ||
            !TryGetSource(Operation, out PixelBits bits) || !IsSmallEnough(target, level, width, height, Operation) || !IsSquare(target, width, height, Operation) ||
            !CanCopy(texture, side, level, format, bits, Operation) || !TryDefine(texture, target, side, level, format, width, height, Operation))
        {
            return;
        }

        FillWithZeros(target, level, width, height, format);
        Copy(target, level, 0, 0, x, y, width, height, format);
    }

    /// <summary><c>copyTexSubImage2D</c>. What lies outside of the framebuffer stays as it is.</summary>
    public void CopyTexSubImage2D(uint target, int level, int x, int y, int sourceX, int sourceY, int width, int height)
    {
        const string Operation = "copyTexSubImage2D";
        if (!Begin() || !TryGetSide(target, Operation, out WebGLTexture? texture, out int side) || !HasNoConflict(Operation) || !IsLevel(target, level, Operation) ||
            !IsBox(width, height, Operation) || !IsPosition(x, y, width, height, Operation) || !IsSource(sourceX, sourceY, width, height, Operation) ||
            !HasCompleteFramebuffer(Operation) || !TryGetSource(Operation, out PixelBits bits))
        {
            return;
        }

        TextureImage image = texture.GetImage(side, level);
        if (image.Format is not { } format)
            Fail(GL_INVALID_VALUE, Operation, "The texture has no image there.");
        else if (format.IsCompressed || format.IsDepth)
            Fail(GL_INVALID_OPERATION, Operation, "Nothing can be copied into this kind of texture.");
        else if (IsInside(image, x, y, width, height, Operation) && CanCopy(texture, side, level, format, bits, Operation))
            Copy(target, level, x, y, sourceX, sourceY, width, height, format);
    }

    /// <summary><c>generateMipmap</c>: the smaller versions of the first level.</summary>
    public void GenerateMipmap(uint target)
    {
        const string Operation = "generateMipmap";
        if (!Begin() || !TryGetWhole(target, Operation, out WebGLTexture? texture))
            return;

        TextureImage first = texture.GetImage(0, 0);
        if (first.IsEmpty || !texture.HasAllSides())
            Fail(GL_INVALID_OPERATION, Operation, "The texture has no first level, or a cube map does not have all sides.");
        else if (!BitOperations.IsPow2(first.Width) || !BitOperations.IsPow2(first.Height))
            Fail(GL_INVALID_OPERATION, Operation, "The width or the height is no power of two.");
        else if (first.Format!.IsCompressed || first.Format.IsDepth || (first.Format.Type == GL_FLOAT && !Has(WebGLExtensions.TextureFloatLinear)))
            Fail(GL_INVALID_OPERATION, Operation, "Texels of this kind cannot be mixed.");
        else
            GenerateMipmap(texture, target, first);
    }

    private void GenerateMipmap(WebGLTexture texture, uint target, TextureImage first)
    {
        const string Operation = "generateMipmap";
        int levels = WebGLTexture.LevelsOf(first.Width, first.Height);
        long size = texture.Charge;
        for (int level = 1; level < levels; level++)
        {
            for (int side = 0; side < texture.Sides; side++)
                size += ImageAt(level).ByteLength - texture.GetImage(side, level).ByteLength;
        }

        if (!TryCharge(texture, size, Operation))
            return;

        KeepDriverErrors();
        _gl.GenerateMipmap(target);
        uint error = _gl.GetError();
        if (error != GL_NO_ERROR)
        {
            // OpenGL ES 3.0 leaves it open whether a driver can do this with floating-point numbers.
            Fail(error, Operation, "The graphics driver cannot do this.");
            return;
        }

        // Mesa moves the texture to memory with room for all levels. If the page is drawing into it, the driver goes on
        // with the old memory until a framebuffer is bound, and everything up to then would be lost.
        if (_state.Framebuffer is { } framebuffer && framebuffer.Uses(texture))
        {
            _gl.BindFramebuffer(GL_FRAMEBUFFER, 0);
            BindCurrentFramebuffer();
        }

        for (int level = 1; level < levels; level++)
        {
            for (int side = 0; side < texture.Sides; side++)
                texture.SetImage(side, level, ImageAt(level));
        }

        TextureImage ImageAt(int level) => new(first.Format, Math.Max(first.Width >> level, 1), Math.Max(first.Height >> level, 1));
    }

    private void SetImage(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, bool hasTexels, ClientBytes pixels)
    {
        const string Operation = "texImage2D";
        if (!Begin() || !TryGetSide(target, Operation, out WebGLTexture? texture, out int side) || !IsLevel(target, level, Operation))
            return;
        if (TextureFormat.Find(internalFormat, type: 0, _extensions) is not null)
        {
            Fail(pixels.IsPicture ? GL_INVALID_VALUE : GL_INVALID_OPERATION, Operation, "Compressed images need compressedTexImage2D.");
            return;
        }

        if (!TextureFormat.IsFormat(internalFormat, _extensions))
        {
            Fail(GL_INVALID_VALUE, Operation, "There is no such internal format.");
            return;
        }

        // For images, two of these checks come earlier. Chromium does it like that.
        if (!IsFormatAndType(format, type, Operation) || (pixels.IsPicture && !IsSquare(target, width, height, Operation)) || !HasPixels(pixels, format, Operation) ||
            !IsLevelFor(format, level, Operation) || !IsImage(target, level, width, height, border, Operation) || !IsSquare(target, width, height, Operation) || !IsTargetFor(format, target, Operation) || (hasTexels && !CanUpload(format, Operation)))
        {
            return;
        }

        TexelRows rows = TexelRows.Of(width, height, TextureFormat.SizeOf(format, type), _state.UnpackAlignment);
        if ((hasTexels && !HasTexels(pixels, type, rows, Operation)) || !HasLevels(level, width, height, Operation))
            return;
        if (internalFormat != format || TextureFormat.Find(format, type, _extensions) is not { } texels)
        {
            Fail(GL_INVALID_OPERATION, Operation, "The internal format, the format and the type do not go together.");
            return;
        }

        if (!TryDefine(texture, target, side, level, texels, width, height, Operation))
            return;

        if (pixels.Picture is { } picture)
            Upload(target, level, 0, 0, texels, picture);
        else if (hasTexels)
            Upload(target, level, 0, 0, width, texels, rows, pixels);
        else
            FillWithZeros(target, level, width, height, texels);
    }

    private void SetPart(uint target, int level, int x, int y, int width, int height, uint format, uint type, bool hasTexels, ClientBytes pixels)
    {
        const string Operation = "texSubImage2D";
        if (!Begin() || !TryGetSide(target, Operation, out WebGLTexture? texture, out int side) || !IsLevel(target, level, Operation) ||
            !IsFormatAndType(format, type, Operation) || !HasPixels(pixels, format, Operation) || !IsLevelFor(format, level, Operation) ||
            !IsImage(target, level, width, height, border: 0, Operation) || !CanUpload(format, Operation))
        {
            return;
        }

        // Where the part ends comes after everything about the texels.
        if (x < 0 || y < 0)
        {
            Fail(GL_INVALID_VALUE, Operation, "The position is negative.");
            return;
        }

        if (!hasTexels)
        {
            Fail(GL_INVALID_VALUE, Operation, "There are no pixels.");
            return;
        }

        TexelRows rows = TexelRows.Of(width, height, TextureFormat.SizeOf(format, type), _state.UnpackAlignment);
        if (!HasTexels(pixels, type, rows, Operation) || !IsPosition(x, y, width, height, Operation))
            return;

        TextureImage image = texture.GetImage(side, level);
        if (image.Format is not { } texels)
            Fail(GL_INVALID_OPERATION, Operation, "The texture has no image there.");
        else if (texels.Format != format || texels.Type != type)
            Fail(GL_INVALID_OPERATION, Operation, "The texture has another format or another type.");
        else if (!IsInside(image, x, y, width, height, Operation))
            return;
        else if (pixels.Picture is { } picture)
            Upload(target, level, x, y, texels, picture);
        else
            Upload(target, level, x, y, width, texels, rows, pixels);
    }

    private void SetCompressed(uint target, int level, uint internalFormat, int width, int height, int border, ClientBytes data)
    {
        const string Operation = "compressedTexImage2D";
        if (!Begin() || !TryGetSide(target, Operation, out WebGLTexture? texture, out int side) || !IsCompressedFormat(internalFormat, Operation, out TextureFormat? format) ||
            !IsLevel(target, level, Operation) || !IsImage(target, level, width, height, border, Operation) || !IsSquare(target, width, height, Operation) ||
            (width > 0 && height > 0 && !HasLevels(level, width, height, Operation)))
        {
            return;
        }

        // The first level consists of whole blocks. Smaller ones can also have no texels, one or two in a row.
        if (!IsWhole(width) || !IsWhole(height))
        {
            Fail(GL_INVALID_OPERATION, Operation, "The width or the height is no multiple of 4.");
            return;
        }

        if (!HasBlocks(data, format, width, height, Operation) || !TryCharge(texture, side, level, format, width, height, Operation))
            return;

        byte[] block = ArrayPool<byte>.Shared.Rent((int)data.ByteLength);
        try
        {
            Span<byte> all = block.AsSpan(0, (int)data.ByteLength);
            data.CopyTo(0, all);
            KeepDriverErrors();
            _gl.CompressedTexImage2D(target, level, format.Storage, width, height, 0, all);
            Defined(texture, side, level, format, width, height, Operation);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }

        bool IsWhole(int length) => length % 4 == 0 || (level > 0 && length < 3);
    }

    private void SetCompressedPart(uint target, int level, int x, int y, int width, int height, uint format, ClientBytes data)
    {
        const string Operation = "compressedTexSubImage2D";
        if (!Begin() || !TryGetSide(target, Operation, out WebGLTexture? texture, out int side) || !IsCompressedFormat(format, Operation, out TextureFormat? blocks) ||
            !IsLevel(target, level, Operation) || !IsBox(width, height, Operation))
        {
            return;
        }

        TextureImage image = texture.GetImage(side, level);
        if (texture.GetImage(side, 0).Format is not { IsCompressed: true })
            Fail(GL_INVALID_OPERATION, Operation, "The texture is not compressed.");
        else if (image.Format is null)
            Fail(GL_INVALID_OPERATION, Operation, "The texture has no image there.");
        else if (!IsPosition(x, y, width, height, Operation) || !IsInside(image, x, y, width, height, Operation))
            return;
        else if (image.Format != blocks)
            Fail(GL_INVALID_OPERATION, Operation, "The texture has another format.");
        else if (x % 4 != 0 || y % 4 != 0 || (width % 4 != 0 && x + width != image.Width) || (height % 4 != 0 && y + height != image.Height))
            Fail(GL_INVALID_OPERATION, Operation, "The part does not consist of whole blocks.");
        else if (HasBlocks(data, blocks, width, height, Operation) && width > 0 && height > 0)
        {
            byte[] block = ArrayPool<byte>.Shared.Rent((int)data.ByteLength);
            try
            {
                Span<byte> all = block.AsSpan(0, (int)data.ByteLength);
                data.CopyTo(0, all);
                _gl.CompressedTexSubImage2D(target, level, x, y, width, height, blocks.Storage, all);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(block);
            }
        }
    }

    private void SetParameter(uint target, uint name, double value, string operation)
    {
        if (!Begin() || !TryGetWhole(target, operation, out WebGLTexture? texture))
            return;

        // OpenGL rounds a number that stands for a name. Chromium does so for filters, but not for the others.
        double rounded = name is GL_TEXTURE_MIN_FILTER or GL_TEXTURE_MAG_FILTER ? Math.Round(value, MidpointRounding.AwayFromZero) : value;
        uint option = rounded is > 0 and < uint.MaxValue && rounded == Math.Floor(rounded) ? (uint)rounded : 0;
        bool isKnown;
        switch (name)
        {
            case GL_TEXTURE_MIN_FILTER:
                isKnown = option is GL_NEAREST or GL_LINEAR or (>= GL_NEAREST_MIPMAP_NEAREST and <= GL_LINEAR_MIPMAP_LINEAR);
                if (isKnown)
                {
                    texture.MinFilter = option;
                    SetFilters(target, texture);
                }

                break;
            case GL_TEXTURE_MAG_FILTER:
                isKnown = option is GL_NEAREST or GL_LINEAR;
                if (isKnown)
                {
                    texture.MagFilter = option;
                    SetFilters(target, texture);
                }

                break;
            case GL_TEXTURE_WRAP_S or GL_TEXTURE_WRAP_T:
                isKnown = option is GL_REPEAT or GL_CLAMP_TO_EDGE or GL_MIRRORED_REPEAT;
                if (isKnown)
                {
                    if (name == GL_TEXTURE_WRAP_S)
                        texture.WrapS = option;
                    else
                        texture.WrapT = option;
                    _gl.TexParameteri(target, name, (int)option);
                }

                break;
            case WebGLExtension.TextureMaxAnisotropy when Has(WebGLExtensions.TextureFilterAnisotropic):
                if (!(value >= 1 && value <= _device.Limits.Anisotropy))
                {
                    Fail(GL_INVALID_VALUE, operation, "The value is less than 1 or greater than MAX_TEXTURE_MAX_ANISOTROPY_EXT.");
                    return;
                }

                isKnown = true;
                texture.Anisotropy = (float)value;
                _gl.TexParameterf(target, name, texture.Anisotropy);
                break;
            default:
                Fail(GL_INVALID_ENUM, operation, "Textures have no such parameter.");
                return;
        }

        if (!isKnown)
            Fail(GL_INVALID_ENUM, operation, "The parameter cannot have this value.");
    }

    /// <summary>
    /// Hands the filters to the driver. OpenGL ES 3.0 gives nothing but black from a depth texture whose texels
    /// it would have to mix, and WebGL leaves open what comes out.
    /// </summary>
    private void SetFilters(uint target, WebGLTexture texture)
    {
        bool isDepth = texture.DriverFormat is { IsDepth: true };
        _gl.TexParameteri(target, GL_TEXTURE_MIN_FILTER, (int)(isDepth ? GL_NEAREST : texture.MinFilter));
        _gl.TexParameteri(target, GL_TEXTURE_MAG_FILTER, (int)(isDepth ? GL_NEAREST : texture.MagFilter));
    }

    /// <summary>
    /// Gives a texture an image. It holds what somebody else has left there, so the caller has to fill it at
    /// once.
    /// </summary>
    private bool TryDefine(WebGLTexture texture, uint target, int side, int level, TextureFormat format, int width, int height, string operation)
    {
        // A page that shows a video does this for every picture, and nothing but the texels changes.
        if (texture.GetImage(side, level) == new TextureImage(format, width, height))
            return true;
        if (!TryCharge(texture, side, level, format, width, height, operation))
            return false;

        KeepDriverErrors();
        _gl.TexImage2D(target, level, (int)format.Storage, width, height, 0, format.Layout, format.DriverType, []);
        if (!Defined(texture, side, level, format, width, height, operation))
            return false;

        // The first level says how a shader sees the texels.
        TextureFormat? before = texture.DriverFormat;
        if (level != 0 || before == format)
            return true;

        texture.DriverFormat = format;
        uint whole = texture.Target;
        (uint Red, uint Green, uint Blue, uint Alpha) swizzle = format.Swizzle;
        if (swizzle != (before?.Swizzle ?? (GL_RED, GL_GREEN, GL_BLUE, GL_ALPHA)))
        {
            _gl.TexParameteri(whole, GL_TEXTURE_SWIZZLE_R, (int)swizzle.Red);
            _gl.TexParameteri(whole, GL_TEXTURE_SWIZZLE_G, (int)swizzle.Green);
            _gl.TexParameteri(whole, GL_TEXTURE_SWIZZLE_B, (int)swizzle.Blue);
            _gl.TexParameteri(whole, GL_TEXTURE_SWIZZLE_A, (int)swizzle.Alpha);
        }

        if (format.IsDepth != (before?.IsDepth ?? false))
            SetFilters(whole, texture);
        return true;
    }

    private bool TryCharge(WebGLTexture texture, int side, int level, TextureFormat format, int width, int height, string operation) =>
        TryCharge(texture, texture.Charge - texture.GetImage(side, level).ByteLength + format.SizeOf(width, height), operation);

    /// <summary>
    /// Remembers what the driver was just asked for, unless it had no memory left. Then there is no image.
    /// </summary>
    private bool Defined(WebGLTexture texture, int side, int level, TextureFormat format, int width, int height, string operation)
    {
        bool hasMemory = HasMemory(operation);
        if (!hasMemory)
            Refund(texture, format.SizeOf(width, height));
        texture.SetImage(side, level, hasMemory ? new TextureImage(format, width, height) : default);
        return hasMemory;
    }

    /// <summary>Copies texels into an image, turned and multiplied as the page wants.</summary>
    private void Upload(uint target, int level, int x, int y, int width, TextureFormat format, TexelRows rows, ClientBytes pixels)
    {
        if (rows.ByteLength == 0)
            return;

        SetUnpackAlignment(_state.UnpackAlignment);
        int step = (int)Math.Clamp(LongestCopy / rows.Stride, 1, rows.Count);
        byte[] block = ArrayPool<byte>.Shared.Rent((int)rows.LengthOf(step));
        try
        {
            for (int first = 0; first < rows.Count; first += step)
            {
                TexelRows part = rows with { Count = Math.Min(step, rows.Count - first) };
                Span<byte> texels = block.AsSpan(0, (int)part.ByteLength);
                pixels.CopyTo(first * rows.Stride, texels);
                if (_state.UnpackPremultiplyAlpha)
                    Texels.Premultiply(texels, part, format);
                if (_state.UnpackFlipY)
                    Texels.Flip(texels, part);
                int row = _state.UnpackFlipY ? rows.Count - first - part.Count : first;
                Send(target, level, x, y + row, width, format, part, texels);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>Puts a picture into an image, in the format that the page wants.</summary>
    private void Upload(uint target, int level, int x, int y, TextureFormat format, BBitmap picture)
    {
        SetUnpackAlignment(1);
        (int width, int height) = (picture.Width, picture.Height);
        int step = Math.Clamp(LongestCopy / (width * Math.Max(BytesPerPixel, format.ByteLength)), 1, height);
        byte[] pixels = ArrayPool<byte>.Shared.Rent(step * width * BytesPerPixel);
        byte[] texels = ArrayPool<byte>.Shared.Rent(step * width * format.ByteLength);
        try
        {
            for (int first = 0; first < height; first += step)
            {
                int count = Math.Min(step, height - first);
                Span<byte> from = pixels.AsSpan(0, count * width * BytesPerPixel);
                Span<byte> to = texels.AsSpan(0, count * width * format.ByteLength);
                picture.Rgba.Slice(first * width * BytesPerPixel, from.Length).CopyTo(from);
                if (_state.UnpackColorspaceConversion != GL_NONE)
                    ColorSpaces.Convert(from, WebGLColorSpace.Srgb, UnpackColorSpace);
                if (_state.UnpackPremultiplyAlpha)
                    Texels.MultiplyByAlpha(from);
                Texels.Convert(from, format, to);
                TexelRows rows = TexelRows.Of(width, count, format.ByteLength, alignment: 1);
                if (_state.UnpackFlipY)
                    Texels.Flip(to, rows);
                Send(target, level, x, y + (_state.UnpackFlipY ? height - first - count : first), width, format, rows, to);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
            ArrayPool<byte>.Shared.Return(texels);
        }
    }

    /// <summary>Hands texels to the driver, which has to know the alignment of their rows.</summary>
    private void Send(uint target, int level, int x, int y, int width, TextureFormat format, TexelRows rows, ReadOnlySpan<byte> texels)
    {
        if (!format.IsWidened)
        {
            _gl.TexSubImage2D(target, level, x, y, width, rows.Count, format.Layout, format.DriverType, texels);
            return;
        }

        // Four numbers take a multiple of 8 bytes. So no alignment leaves a gap between two rows.
        int length = width * format.DriverByteLength * rows.Count;
        byte[] block = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Span<byte> wide = block.AsSpan(0, length);
            Texels.Widen(texels, rows, format.ByteLength, wide);
            _gl.TexSubImage2D(target, level, x, y, width, rows.Count, format.Layout, format.DriverType, wide);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>
    /// New memory holds whatever another program left in it, which is none of the page's business. Texels
    /// become 0, and depths 1.
    /// </summary>
    private void FillWithZeros(uint target, int level, int width, int height, TextureFormat format)
    {
        if (width == 0 || height == 0)
            return;

        SetUnpackAlignment(1);
        int rowLength = width * format.DriverByteLength;
        int step = Math.Clamp(s_zeros.Length / rowLength, 1, height);
        byte[]? block = format.IsDepth ? ArrayPool<byte>.Shared.Rent(step * rowLength) : null;
        try
        {
            if (block is not null)
            {
                Span<byte> depths = block.AsSpan(0, step * rowLength);
                depths.Fill(byte.MaxValue);
                if (format.Bits.Stencil > 0)
                    MemoryMarshal.Cast<byte, uint>(depths).Fill(0xFFFFFF00);
            }

            for (int row = 0; row < height; row += step)
            {
                int count = Math.Min(step, height - row);
                _gl.TexSubImage2D(target, level, 0, row, width, count, format.Layout, format.DriverType, (block ?? s_zeros).AsSpan(0, count * rowLength));
            }
        }
        finally
        {
            if (block is not null)
                ArrayPool<byte>.Shared.Return(block);
        }
    }

    /// <summary>Copies pixels of the framebuffer into an image, as far as there are any.</summary>
    private void Copy(uint target, int level, int x, int y, int sourceX, int sourceY, int width, int height, TextureFormat format)
    {
        (int sourceWidth, int sourceHeight) = SourceSize;
        int left = Math.Max(sourceX, 0);
        int bottom = Math.Max(sourceY, 0);
        int columns = Math.Min(sourceX + width, sourceWidth) - left;
        int rows = Math.Min(sourceY + height, sourceHeight) - bottom;
        if (columns <= 0 || rows <= 0)
            return;

        x += left - sourceX;
        y += bottom - sourceY;
        if (format.Format is GL_RGB or GL_RGBA or GL_LUMINANCE && format.Type is not (GL_FLOAT or TextureFormat.HalfFloatOes))
        {
            bool isResolved = BindForReading();
            _gl.CopyTexSubImage2D(target, level, x, y, left, bottom, columns, rows);
            if (isResolved)
                BindCurrentFramebuffer();
            return;
        }

        // The driver keeps alpha as green or red, so it cannot find it by itself.
        int step = Math.Clamp(LongestCopy / (columns * BytesPerPixel), 1, rows);
        byte[] pixels = ArrayPool<byte>.Shared.Rent(step * columns * BytesPerPixel);
        byte[] texels = ArrayPool<byte>.Shared.Rent(step * columns * format.ByteLength);
        try
        {
            SetUnpackAlignment(1);
            for (int row = 0; row < rows; row += step)
            {
                int count = Math.Min(step, rows - row);
                Span<byte> from = pixels.AsSpan(0, count * columns * BytesPerPixel);
                Span<byte> to = texels.AsSpan(0, count * columns * format.ByteLength);
                ReadRgba(left, bottom + row, columns, count, columns * BytesPerPixel, from);
                Texels.Convert(from, format, to);
                Send(target, level, x, y + row, columns, format, TexelRows.Of(columns, count, format.ByteLength, alignment: 1), to);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
            ArrayPool<byte>.Shared.Return(texels);
        }
    }

    private void SetUnpackAlignment(int alignment)
    {
        if (_unpackAlignment == alignment)
            return;

        _unpackAlignment = alignment;
        _gl.PixelStorei(GL_UNPACK_ALIGNMENT, alignment);
    }

    // ---- checks --------------------------------------------------------------------------------------

    private int LongestSide(uint target) => target == GL_TEXTURE_2D ? _device.Limits.TextureSide : _device.Limits.CubeMapSide;

    /// <summary>Which side of a texture a target means, or -1. A flat texture has one side.</summary>
    private static int SideOf(uint target) => target switch
    {
        GL_TEXTURE_2D => 0,
        >= GL_TEXTURE_CUBE_MAP_POSITIVE_X and <= GL_TEXTURE_CUBE_MAP_NEGATIVE_Z => (int)(target - GL_TEXTURE_CUBE_MAP_POSITIVE_X),
        _ => -1,
    };

    private bool TryGetSide(uint target, string operation, [NotNullWhen(true)] out WebGLTexture? texture, out int side)
    {
        side = SideOf(target);
        texture = null;
        if (side < 0)
        {
            Fail(GL_INVALID_ENUM, operation, "The target is neither TEXTURE_2D nor a side of a cube map.");
            return false;
        }

        return TryGetWhole(target == GL_TEXTURE_2D ? target : GL_TEXTURE_CUBE_MAP, operation, out texture);
    }

    private bool TryGetWhole(uint target, string operation, [NotNullWhen(true)] out WebGLTexture? texture)
    {
        TextureUnit unit = _state.TextureUnits[_state.ActiveTexture];
        texture = target switch
        {
            GL_TEXTURE_2D => unit.Texture2D,
            GL_TEXTURE_CUBE_MAP => unit.CubeMap,
            _ => null,
        };
        if (target is not (GL_TEXTURE_2D or GL_TEXTURE_CUBE_MAP))
            Fail(GL_INVALID_ENUM, operation, "The target is neither TEXTURE_2D nor TEXTURE_CUBE_MAP.");
        else if (texture is null)
            Fail(GL_INVALID_OPERATION, operation, "No texture is bound to the target.");
        else
            return true;
        return false;
    }

    private bool IsLevel(uint target, int level, string operation)
    {
        if (level >= 0 && level < WebGLTexture.LevelsOf(LongestSide(target), 1))
            return true;

        Fail(GL_INVALID_VALUE, operation, "There is no such level.");
        return false;
    }

    private bool IsFormatAndType(uint format, uint type, string operation)
    {
        if (!TextureFormat.IsFormat(format, _extensions))
            Fail(GL_INVALID_ENUM, operation, "There is no such format.");
        else if (!TextureFormat.IsType(type, _extensions))
            Fail(GL_INVALID_ENUM, operation, "There is no such type.");
        else
            return true;
        return false;
    }

    private bool IsLevelFor(uint format, int level, string operation)
    {
        if (level == 0 || format is not (GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A depth texture has only one level.");
        return false;
    }

    private bool IsTargetFor(uint format, uint target, string operation)
    {
        if (target == GL_TEXTURE_2D || format is not (GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "A cube map cannot hold depths.");
        return false;
    }

    private bool CanUpload(uint format, string operation)
    {
        if (format is not (GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL))
            return true;

        Fail(GL_INVALID_OPERATION, operation, "Only drawing can fill a depth texture.");
        return false;
    }

    private bool IsCompressedFormat(uint name, string operation, [NotNullWhen(true)] out TextureFormat? format)
    {
        format = TextureFormat.Find(name, 0, _extensions);
        if (format is not null)
            return true;

        Fail(GL_INVALID_ENUM, operation, "There is no such format.");
        return false;
    }

    /// <summary>Whether a texture can have an image of this size on this level.</summary>
    private bool IsImage(uint target, int level, int width, int height, int border, string operation) =>
        IsBox(width, height, operation) && HasNoBorder(border, operation) && IsSmallEnough(target, level, width, height, operation);

    private bool HasNoBorder(int border, string operation)
    {
        if (border == 0)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The border is not 0.");
        return false;
    }

    private bool IsSmallEnough(uint target, int level, int width, int height, string operation)
    {
        // The sides of a cube are squares. That is checked elsewhere, or a part has to lie within one.
        if ((target == GL_TEXTURE_2D ? Math.Max(width, height) : width) <= LongestSide(target) >> level)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The width or the height is greater than the driver allows.");
        return false;
    }

    private bool IsSquare(uint target, int width, int height, string operation)
    {
        if (target == GL_TEXTURE_2D || width == height)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The sides of a cube map have to be squares.");
        return false;
    }

    /// <summary>Only images whose sides are powers of two have smaller versions in WebGL 1.</summary>
    private bool HasLevels(int level, int width, int height, string operation)
    {
        if (level == 0 || (BitOperations.IsPow2(width) && BitOperations.IsPow2(height)))
            return true;

        Fail(GL_INVALID_VALUE, operation, "The level is not 0, and the width or the height is no power of two.");
        return false;
    }

    private bool IsPosition(int x, int y, int width, int height, string operation)
    {
        if (x >= 0 && y >= 0 && (long)x + width <= int.MaxValue && (long)y + height <= int.MaxValue)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The position is negative, or the part ends beyond the greatest number.");
        return false;
    }

    private bool IsInside(TextureImage image, int x, int y, int width, int height, string operation)
    {
        if ((long)x + width <= image.Width && (long)y + height <= image.Height)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The part does not lie within the image.");
        return false;
    }

    /// <summary>Whether drivers can count that far. Everything else is allowed, also outside (6.11).</summary>
    private bool IsSource(int x, int y, int width, int height, string operation)
    {
        if ((long)x + width <= int.MaxValue && (long)y + height <= int.MaxValue)
            return true;

        Fail(GL_INVALID_VALUE, operation, "The area ends beyond the greatest number.");
        return false;
    }

    /// <summary>Whether an image can be used at all. What does not come from an image can.</summary>
    private bool HasPixels(ClientBytes pixels, uint format, string operation)
    {
        if (!pixels.IsPicture)
            return true;
        if (format is GL_DEPTH_COMPONENT or GL_DEPTH_STENCIL)
            Fail(GL_INVALID_OPERATION, operation, "An image has no depths.");
        else if (pixels.Picture is null)
            Fail(GL_INVALID_VALUE, operation, "The image has no pixels. It may be broken, or still loading.");
        else
            return true;
        return false;
    }

    private bool HasTexels(ClientBytes pixels, uint type, TexelRows rows, string operation)
    {
        if (!pixels.Suits(type))
            Fail(GL_INVALID_OPERATION, operation, "The type does not go with this kind of array.");
        else if (rows.ByteLength > pixels.ByteLength)
            Fail(GL_INVALID_OPERATION, operation, "The array is too small.");
        else
            return true;
        return false;
    }

    private bool HasBlocks(ClientBytes data, TextureFormat format, int width, int height, string operation)
    {
        long size = format.SizeOf(width, height);
        if (size != data.ByteLength)
            Fail(GL_INVALID_VALUE, operation, "The array does not have the size that the blocks need.");
        else if (size > Array.MaxLength)
            Fail(GL_OUT_OF_MEMORY, operation, "The image is too large.");
        else
            return true;
        return false;
    }

    /// <summary>
    /// Whether the pixels of the framebuffer have what the texture needs, and are not themselves the image that
    /// they are to be copied into.
    /// </summary>
    private bool CanCopy(WebGLTexture texture, int side, int level, TextureFormat format, PixelBits bits, string operation)
    {
        if (level == 0 && _state.Framebuffer?.Colors[0] == new Attachment(texture, side))
            Fail(GL_INVALID_OPERATION, operation, "The framebuffer has this very image.");
        else if (format.HasAlpha && bits.Alpha == 0)
            Fail(GL_INVALID_OPERATION, operation, "The texture has alpha, and the framebuffer has none.");
        else
            return true;
        return false;
    }
}
