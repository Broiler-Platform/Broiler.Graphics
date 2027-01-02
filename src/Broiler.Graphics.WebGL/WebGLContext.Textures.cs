using Broiler.Graphics.Imaging;
using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.InteropServices;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Textures.
public partial class WebGLContext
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

        if (!IsTextureTarget(target, Operation))
            return;
        if (texture is { WasBound: false })
        {
            texture.SetTarget(target, WebGLTexture.LevelsOf(LongestSide(target), 1));
            texture.WasBound = true;
        }

        _state.TextureUnits[_state.ActiveTexture].Set(target, texture);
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
            case GL_TEXTURE_BASE_LEVEL when IsWebGL2:
                return WebGLValue.From(texture.BaseLevel);
            case GL_TEXTURE_MAX_LEVEL when IsWebGL2:
                return WebGLValue.From(texture.MaxLevel);
            case GL_TEXTURE_IMMUTABLE_FORMAT when IsWebGL2:
                return WebGLValue.From(texture.FixedLevels > 0);
            case GL_TEXTURE_IMMUTABLE_LEVELS when IsWebGL2:
                return WebGLValue.From(texture.FixedLevels);
            default:
                return GetSampling(texture.Sampling, name, "Textures", Operation);
        }
    }

    /// <summary><c>texImage2D</c> without texels. They are zero, and depths are 1.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type) =>
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(width, height), border, format, type, new ClientBytes(memory: null));

    /// <summary><c>texImage2D</c> with memory of the script. Null is the same as without texels.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, IWebGLClientMemory? pixels) =>
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(width, height), border, format, type, new ClientBytes(pixels));

    /// <summary><c>texImage2D</c> with bytes, laid out as <c>pixelStorei</c> says.</summary>
    public void TexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, uint format, uint type, ReadOnlySpan<byte> pixels) =>
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(width, height), border, format, type, new ClientBytes(pixels));

    /// <summary>
    /// <c>texImage2D</c> with an image, a canvas or anything else that has pixels. They decide the size.
    /// </summary>
    /// <param name="picture">
    /// Its colours are sRGB and not multiplied with their alpha. Null stands for an image without pixels, such as one
    /// that is still loading. That is an error. Whether a page may see the pixels is for the caller to find out.
    /// </param>
    public void TexImage2D(uint target, int level, uint internalFormat, uint format, uint type, BBitmap? picture) =>
        SetImage("texImage2D", target, level, internalFormat, new TexelBox(picture?.Width ?? 0, picture?.Height ?? 0), border: 0, format, type, new ClientBytes(picture));

    /// <summary><c>texSubImage2D</c> with memory of the script. Null is an error.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, IWebGLClientMemory? pixels) =>
        SetPart("texSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, type, new ClientBytes(pixels));

    /// <summary><c>texSubImage2D</c> with bytes.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, uint type, ReadOnlySpan<byte> pixels) =>
        SetPart("texSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, type, new ClientBytes(pixels));

    /// <summary><c>texSubImage2D</c> with an image, a canvas or anything else that has pixels.</summary>
    public void TexSubImage2D(uint target, int level, int x, int y, uint format, uint type, BBitmap? picture) =>
        SetPart("texSubImage2D", target, level, new TexelBox(x, y, 0, picture?.Width ?? 0, picture?.Height ?? 0, 1), format, type, new ClientBytes(picture));

    /// <summary><c>compressedTexImage2D</c> with memory of the script.</summary>
    public void CompressedTexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, IWebGLClientMemory data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressed("compressedTexImage2D", target, level, internalFormat, new TexelBox(width, height), border, new ClientBytes(data));
    }

    /// <summary><c>compressedTexImage2D</c> with bytes.</summary>
    public void CompressedTexImage2D(uint target, int level, uint internalFormat, int width, int height, int border, ReadOnlySpan<byte> data) =>
        SetCompressed("compressedTexImage2D", target, level, internalFormat, new TexelBox(width, height), border, new ClientBytes(data));

    /// <summary><c>compressedTexSubImage2D</c> with memory of the script.</summary>
    public void CompressedTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, IWebGLClientMemory data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SetCompressedPart("compressedTexSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, new ClientBytes(data));
    }

    /// <summary><c>compressedTexSubImage2D</c> with bytes.</summary>
    public void CompressedTexSubImage2D(uint target, int level, int x, int y, int width, int height, uint format, ReadOnlySpan<byte> data) =>
        SetCompressedPart("compressedTexSubImage2D", target, level, new TexelBox(x, y, 0, width, height, 1), format, new ClientBytes(data));

    /// <summary>
    /// <c>copyTexImage2D</c>: an image from the framebuffer. What lies outside of that is zero (6.11).
    /// </summary>
    public void CopyTexImage2D(uint target, int level, uint internalFormat, int x, int y, int width, int height, int border)
    {
        const string Operation = "copyTexImage2D";
        if (!Begin() || !TryGetSide(target, isVolume: false, Operation, out WebGLTexture? texture, out int side))
            return;
        ImageFormat? format = IsWebGL2 ? ImageFormat.FindSized(internalFormat, _extensions) : null;
        format ??= ImageFormat.Find(IsWebGL2, internalFormat, internalFormat, GL_UNSIGNED_BYTE, WebGLExtensions.None);
        if (format is null || !CanBeCopied(format))
        {
            Fail(GL_INVALID_ENUM, Operation, "Nothing can be copied into an image with this format.");
            return;
        }

        if (!HasNoConflict(Operation) || !IsLevel(target, level, Operation) || !IsBox(width, height, Operation) || !HasNoBorder(border, Operation) ||
            !HasLevels(level, width, height, Operation) || !IsSource(x, y, width, height, Operation) || !HasCompleteReadFramebuffer(Operation) ||
            !TryGetSource(Operation, out ImageFormat? source) || !IsNotFixed(texture, Operation) || !IsSmallEnough(target, level, width, height, 1, Operation) ||
            !IsSquare(target, width, height, Operation) || !CanCopy(texture, side, level, 0, format, source, Operation) ||
            !TryDefine(texture, target, side, level, new TextureImage(format, width, height), Operation))
        {
            return;
        }

        FillWithZeros(target, level, new TexelBox(width, height), format);
        Copy(target, level, 0, 0, 0, x, y, width, height, format, source);
    }

    /// <summary><c>copyTexSubImage2D</c>. What lies outside of the framebuffer stays as it is.</summary>
    public void CopyTexSubImage2D(uint target, int level, int x, int y, int sourceX, int sourceY, int width, int height) =>
        CopyPart("copyTexSubImage2D", target, level, x, y, 0, sourceX, sourceY, width, height, isVolume: false);

    private protected void CopyPart(string operation, uint target, int level, int x, int y, int z, int sourceX, int sourceY, int width, int height, bool isVolume)
    {
        if (!Begin() || !TryGetSide(target, isVolume, operation, out WebGLTexture? texture, out int side) || !HasNoConflict(operation) || !IsLevel(target, level, operation) ||
            !IsBox(width, height, operation) || !IsPosition(new TexelBox(x, y, z, width, height, 1), operation) || !IsSource(sourceX, sourceY, width, height, operation) ||
            !HasCompleteReadFramebuffer(operation) || !TryGetSource(operation, out ImageFormat? source))
        {
            return;
        }

        TextureImage image = texture.GetImage(side, level);
        if (image.Format is not { } format)
            Fail(GL_INVALID_VALUE, operation, "The texture has no image there.");
        else if (format.IsCompressed || format.IsDepth)
            Fail(GL_INVALID_OPERATION, operation, "Nothing can be copied into this kind of texture.");
        else if (IsInside(image, new TexelBox(x, y, z, width, height, 1), operation) && CanCopy(texture, side, level, z, format, source, operation))
            Copy(target, level, x, y, z, sourceX, sourceY, width, height, format, source);
    }

    /// <summary><c>generateMipmap</c>: the smaller versions of the first level.</summary>
    public void GenerateMipmap(uint target)
    {
        const string Operation = "generateMipmap";
        if (!Begin() || !TryGetWhole(target, Operation, out WebGLTexture? texture))
            return;

        TextureImage first = texture.First;
        if (first.IsEmpty || !texture.HasAllSides(texture.FirstLevel))
            Fail(GL_INVALID_OPERATION, Operation, "The texture has no first level, or a cube map does not have all sides.");
        else if (!IsWebGL2 && (!BitOperations.IsPow2(first.Width) || !BitOperations.IsPow2(first.Height)))
            Fail(GL_INVALID_OPERATION, Operation, "The width or the height is no power of two.");
        else if (!CanMix(first.Format!))
            Fail(GL_INVALID_OPERATION, Operation, "Texels of this kind cannot be mixed.");
        else
            GenerateMipmap(texture, target, first);
    }

    /// <summary>Whether a driver can make smaller versions. In WebGL 2, it has to be able to draw them (OpenGL ES 3.0, 3.8.10).</summary>
    private bool CanMix(ImageFormat format)
    {
        if (format.IsCompressed || format.IsDepth)
            return false;
        return IsWebGL2
            ? !format.IsSized || (format.CanFilter(_extensions) && CanBeDrawnInto(format))
            : format.FilteredBy != WebGLExtensions.TextureFloatLinear || Has(WebGLExtensions.TextureFloatLinear);
    }

    private void GenerateMipmap(WebGLTexture texture, uint target, TextureImage first)
    {
        const string Operation = "generateMipmap";
        int start = texture.FirstLevel;
        int last = texture.LastLevel;
        long size = texture.Charge;
        for (int level = start + 1; level <= last; level++)
        {
            for (int side = 0; side < texture.Sides; side++)
                size += ImageAt(level).ByteLength - texture.GetImage(side, level).ByteLength;
        }

        if (!TryCharge(texture, size, Operation))
            return;

        KeepDriverErrors();
        TextureImage? whole = FindWhole(texture, first);
        if (whole is { } image)
            DefineInDriver(target, 0, image);
        _gl.GenerateMipmap(target);
        uint error = _gl.GetError();
        if (whole is not null)
            DefineInDriver(target, 0, new TextureImage(first.Format, 0, 0, 0));
        if (error != GL_NO_ERROR)
        {
            // OpenGL ES 3.0 leaves it open whether a driver can do this with floating-point numbers.
            Fail(error, Operation, "The graphics driver cannot do this.");
            return;
        }

        // Mesa moves the texture to memory with room for all levels. If the page is drawing into it, the driver goes on
        // with the old memory until a framebuffer is bound, and everything up to then would be lost.
        if (_state.Framebuffer?.Uses(texture) == true)
        {
            _gl.BindFramebuffer(GL_FRAMEBUFFER, 0);
            BindCurrentFramebuffer();
        }

        for (int level = start + 1; level <= last; level++)
        {
            for (int side = 0; side < texture.Sides; side++)
                texture.SetImage(side, level, ImageAt(level));
        }

        TextureImage ImageAt(int level) => first.SmallerVersion(level - start, texture.Target == GL_TEXTURE_3D);
    }

    /// <summary>
    /// What level 0 would be like if a texture begins with a later one, or null if nobody needs to know. Mesa has to guess the
    /// size of the whole texture then. It cannot if a side is only one texel long, and makes no smaller versions at all. If the
    /// page has an image on level 0 that does not belong to the others, it stays there.
    /// </summary>
    private static TextureImage? FindWhole(WebGLTexture texture, TextureImage first)
    {
        int start = texture.FirstLevel;
        bool isVolume = texture.Target == GL_TEXTURE_3D;
        if (start == 0 || texture.FixedLevels > 0 || texture.Target == GL_TEXTURE_CUBE_MAP || texture.GetImage(0, 0).Format is not null ||
            (first.Width > 1 && first.Height > 1 && (!isVolume || first.Depth > 1)))
        {
            return null;
        }

        return new TextureImage(first.Format, Grow(first.Width), Grow(first.Height), isVolume ? Grow(first.Depth) : first.Depth);

        int Grow(int length) => length == 1 ? 1 : length << start;
    }

    /// <param name="box">The size of the image. Its position is 0.</param>
    private protected void SetImage(string operation, uint target, int level, uint internalFormat, TexelBox box, int border, uint format, uint type, ClientBytes pixels, bool isVolume = false)
    {
        // In Chromium, the operation for three dimensions has its checks in another order.
        if (!Begin() || (!isVolume && !HasNoOtherSource(pixels, operation)) || !TryGetSideToChange(target, pixels, isVolume, operation, out WebGLTexture? texture, out int side) ||
            !IsLevel(target, level, operation))
        {
            return;
        }

        if (ImageFormat.FindCompressed(internalFormat, _extensions) is not null)
        {
            Fail(pixels.IsPicture ? GL_INVALID_VALUE : GL_INVALID_OPERATION, operation, "Compressed images need compressedTexImage2D.");
            return;
        }

        if (!ImageFormat.IsName(IsWebGL2, internalFormat, _extensions) || (IsWebGL2 && pixels.IsPicture && !ImageFormat.TakesPictures(internalFormat)))
        {
            Fail(GL_INVALID_VALUE, operation, "There is no such internal format.");
            return;
        }

        // For images, two of these checks come earlier. Chromium does it like that.
        if (!IsFormatAndType(format, type, pixels, operation) || (isVolume && pixels.IsPicture && !HasNoOtherSource(pixels, operation)) ||
            (pixels.IsPicture && !IsSquare(target, box.Width, box.Height, operation)) || !HasPixels(pixels, format, operation) ||
            !IsLevelFor(format, level, operation) || !IsImage(target, level, box, border, operation) || !IsSquare(target, box.Width, box.Height, operation) ||
            !IsTargetFor(format, target, operation) || (!pixels.IsMissing && !CanUpload(format, operation)) || (isVolume && !HasNoOtherSource(pixels, operation)))
        {
            return;
        }

        TexelRows rows = TexelRows.Of(box.Width, box.Height, box.Depth, TexelLayout.SizeOf(format, type), isVolume ? _state.Unpack : WithoutImages(_state.Unpack));
        if ((!pixels.IsMissing && !HasTexels(pixels, type, rows, operation)) || !HasLevels(level, box.Width, box.Height, operation))
            return;
        if ((!IsWebGL2 && internalFormat != format) || ImageFormat.Find(IsWebGL2, internalFormat, format, type, _extensions) is not { } found ||
            (pixels.IsPicture && !TexelLayout.TakesPictures(type)) || (found.IsDepth && target == GL_TEXTURE_3D))
        {
            Fail(GL_INVALID_OPERATION, operation, "The internal format, the format and the type do not go together.");
            return;
        }

        if (!IsNotFixed(texture, operation) || (!pixels.IsMissing && !IsWithinStore(box, pixels, isVolume, operation)) ||
            !TryDefine(texture, target, side, level, new TextureImage(found, box.Width, box.Height, box.Depth), operation))
        {
            return;
        }

        bool isFilled = false;
        try
        {
            if (pixels.IsMissing)
                FillWithZeros(target, level, box, found);
            else
                Upload(target, level, box, found.FindLayout(format, type)!, rows, pixels);
            isFilled = true;
        }
        finally
        {
            if (!isFilled)
                Forget(texture, target, side, level);
        }
    }

    /// <summary>
    /// Takes an image away again that could not be filled, because the memory of the script cannot be copied. What somebody else
    /// has left in the memory of the image is none of the page's business.
    /// </summary>
    private void Forget(WebGLTexture texture, uint target, int side, int level)
    {
        TextureImage image = texture.GetImage(side, level);
        Refund(texture, image.ByteLength);
        texture.SetImage(side, level, default);
        DefineInDriver(target, level, new TextureImage(image.Format, 0, 0, 0));
    }

    private protected void SetPart(string operation, uint target, int level, TexelBox box, uint format, uint type, ClientBytes pixels, bool isVolume = false)
    {
        if (!Begin() || !HasNoOtherSource(pixels, operation) || !TryGetSideToChange(target, pixels, isVolume, operation, out WebGLTexture? texture, out int side))
            return;
        if (isVolume && pixels.IsMissing)
        {
            Fail(GL_INVALID_OPERATION, operation, "There are no pixels.");
            return;
        }

        if (!IsLevel(target, level, operation) || !IsFormatAndType(format, type, pixels, operation) || !HasPixels(pixels, format, operation) ||
            !IsLevelFor(format, level, operation) || !IsImage(target, level, box, border: 0, operation) || !CanUpload(format, operation))
        {
            return;
        }

        // Where the part ends comes after everything about the texels.
        if (box.X < 0 || box.Y < 0 || box.Z < 0)
        {
            Fail(GL_INVALID_VALUE, operation, "The position is negative.");
            return;
        }

        if (pixels.IsMissing)
        {
            Fail(GL_INVALID_VALUE, operation, "There are no pixels.");
            return;
        }

        TexelRows rows = TexelRows.Of(box.Width, box.Height, box.Depth, TexelLayout.SizeOf(format, type), isVolume ? _state.Unpack : WithoutImages(_state.Unpack));
        if (!IsOffset(pixels, operation) || (!pixels.IsInBuffer && !HasTexels(pixels, type, rows, operation)) || !IsPosition(box, operation))
            return;

        TextureImage image = texture.GetImage(side, level);
        TexelLayout? layout = image.Format?.FindLayout(format, type);
        if (image.Format is null)
            Fail(GL_INVALID_OPERATION, operation, "The texture has no image there.");
        else if (layout is null || (pixels.IsPicture && !(TexelLayout.TakesPictures(type) && (!IsWebGL2 || ImageFormat.TakesPictures(image.Format.Name)))))
            Fail(GL_INVALID_OPERATION, operation, "The texture has another format or another type.");
        else if (IsInside(image, box, operation) && (!pixels.IsInBuffer || HasTexels(pixels, type, rows, operation)) && IsWithinStore(box, pixels, isVolume, operation))
            Upload(target, level, box, layout, rows, pixels);
    }

    private protected void SetCompressed(string operation, uint target, int level, uint internalFormat, TexelBox box, int border, ClientBytes data, bool isVolume = false)
    {
        if (!Begin() || !HasNoOtherSource(data, operation) || !HasAnyBuffer(data, operation) || !TryGetSide(target, isVolume, operation, out WebGLTexture? texture, out int side) ||
            (data.IsInBuffer && (!IsLevel(target, Math.Min(level, 0), operation) || !IsBox(box, operation) || !HasNoBorder(border, operation))) || !IsCompressedFormat(internalFormat, operation, out ImageFormat? format) || !HasPart(data, operation) ||
            !IsLevel(target, level, operation) || !IsBox(box, operation) || !HasNoBorder(border, operation))
        {
            return;
        }

        if (target == GL_TEXTURE_3D && !format.CanBeDeep)
        {
            Fail(GL_INVALID_OPERATION, operation, "These blocks are flat, and the texture has three dimensions.");
            return;
        }

        if (!IsSmallEnough(target, level, box.Width, box.Height, box.Depth, operation) || !IsSquare(target, box.Width, box.Height, operation) ||
            (box.Width > 0 && box.Height > 0 && !HasLevels(level, box.Width, box.Height, operation)))
        {
            return;
        }

        if (!format.HasWholeBlocks(level, box.Width, box.Height))
        {
            Fail(GL_INVALID_OPERATION, operation, "The first level would not consist of whole blocks.");
            return;
        }

        var image = new TextureImage(format, box.Width, box.Height, box.Depth);
        if (!HasBlocks(data, image.ByteLength, operation) || !IsNotFixed(texture, operation))
            return;
        if (data.Buffer is { } buffer)
        {
            if (!TryChargeFor(image))
                return;

            KeepDriverErrors();
            _gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, buffer.Name);
            if (isVolume)
                _gl.CompressedTexImage3DFromBuffer(target, level, format.Storage, box.Width, box.Height, box.Depth, 0, (int)data.ByteLength, (nint)data.Offset);
            else
                _gl.CompressedTexImage2DFromBuffer(target, level, format.Storage, box.Width, box.Height, 0, (int)data.ByteLength, (nint)data.Offset);
            _gl.BindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
            Defined(texture, side, level, image, operation);
        }
        else
        {
            byte[] block = ArrayPool<byte>.Shared.Rent((int)data.ByteLength);
            try
            {
                // If this breaks off, nothing has changed yet.
                Span<byte> all = block.AsSpan(0, (int)data.ByteLength);
                data.CopyTo(0, all);
                if (!TryChargeFor(image))
                    return;

                KeepDriverErrors();
                if (isVolume)
                    _gl.CompressedTexImage3D(target, level, format.Storage, box.Width, box.Height, box.Depth, 0, all);
                else
                    _gl.CompressedTexImage2D(target, level, format.Storage, box.Width, box.Height, 0, all);
                Defined(texture, side, level, image, operation);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(block);
            }
        }

        if (level == texture.FirstLevel)
            SetUp(texture);

        bool TryChargeFor(TextureImage image) => TryCharge(texture, texture.Charge - texture.GetImage(side, level).ByteLength + image.ByteLength, operation);
    }

    private protected void SetCompressedPart(string operation, uint target, int level, TexelBox box, uint format, ClientBytes data, bool isVolume = false)
    {
        if (!Begin() || !HasNoOtherSource(data, operation) || !HasAnyBuffer(data, operation) || !TryGetSide(target, isVolume, operation, out WebGLTexture? texture, out int side) ||
            (!data.IsInBuffer && !IsCompressedFormat(format, operation, out _)) || !HasPart(data, operation) || !IsLevel(target, level, operation) || !IsBox(box, operation))
        {
            return;
        }

        TextureImage image = texture.GetImage(side, level);
        if (texture.GetImage(side, 0).Format is not { IsCompressed: true } && (!IsWebGL2 || image.Format is not { IsCompressed: true }))
            Fail(GL_INVALID_OPERATION, operation, "The texture is not compressed.");
        else if (image.Format is null)
            Fail(GL_INVALID_OPERATION, operation, "The texture has no image there.");
        else if (!IsPosition(box, operation) || !IsInside(image, box, operation))
            return;
        else if (image.Format.Name != format)
            Fail(GL_INVALID_OPERATION, operation, "The texture has another format.");
        else if (box.X % image.Format.BlockWidth != 0 || box.Y % image.Format.BlockHeight != 0 || (box.Width % image.Format.BlockWidth != 0 && box.X + box.Width != image.Width) ||
            (box.Height % image.Format.BlockHeight != 0 && box.Y + box.Height != image.Height))
            Fail(GL_INVALID_OPERATION, operation, "The part does not consist of whole blocks.");
        else if (HasBlocks(data, image.Format.SizeOf(box.Width, box.Height, box.Depth), operation) && !box.IsEmpty)
            UploadBlocks(target, level, box, image.Format, data, isVolume);
    }

    private void SetParameter(uint target, uint name, double value, string operation)
    {
        if (!Begin() || !TryGetWhole(target, operation, out WebGLTexture? texture))
            return;
        if (IsWebGL2 && name is GL_TEXTURE_BASE_LEVEL or GL_TEXTURE_MAX_LEVEL)
        {
            int level = (int)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), -1, int.MaxValue);
            if (level < 0)
            {
                Fail(GL_INVALID_VALUE, operation, "The level is negative.");
                return;
            }

            if (name == GL_TEXTURE_BASE_LEVEL)
                texture.BaseLevel = level;
            else
                texture.MaxLevel = level;

            // A shader that needs no smaller versions gets the first level, even if it lies beyond the last one. Mesa would give
            // it nothing.
            _gl.TexParameteri(target, GL_TEXTURE_BASE_LEVEL, texture.BaseLevel);
            _gl.TexParameteri(target, GL_TEXTURE_MAX_LEVEL, Math.Max(texture.BaseLevel, texture.MaxLevel));
            SetUp(texture);
            return;
        }

        Sampling sampling = texture.Sampling;
        if (!TryChange(ref sampling, name, value, "Textures", operation))
            return;

        texture.Sampling = sampling;
        if (name is GL_TEXTURE_MIN_FILTER or GL_TEXTURE_MAG_FILTER)
            SetFilters(target, texture);
        else if (name is GL_TEXTURE_MIN_LOD or GL_TEXTURE_MAX_LOD or WebGLExtension.TextureMaxAnisotropy)
            _gl.TexParameterf(target, name, ValueOf(sampling, name));
        else
            _gl.TexParameteri(target, name, (int)ValueOf(sampling, name));
    }

    /// <summary>Changes one of the settings that textures and samplers share, or says what is wrong with it.</summary>
    /// <param name="owner">Who has the settings, for a message.</param>
    private protected bool TryChange(ref Sampling sampling, uint name, double value, string owner, string operation)
    {
        // OpenGL rounds a number that stands for a name. Chromium does so for filters, but not for the others.
        double rounded = name is GL_TEXTURE_MIN_FILTER or GL_TEXTURE_MAG_FILTER ? Math.Round(value, MidpointRounding.AwayFromZero) : value;
        uint option = rounded is >= 0 and < uint.MaxValue && rounded == Math.Floor(rounded) ? (uint)rounded : uint.MaxValue;
        bool isWrap = option is GL_REPEAT or GL_CLAMP_TO_EDGE or GL_MIRRORED_REPEAT;
        Sampling? changed = name switch
        {
            GL_TEXTURE_MIN_FILTER when option is GL_NEAREST or GL_LINEAR or (>= GL_NEAREST_MIPMAP_NEAREST and <= GL_LINEAR_MIPMAP_LINEAR) => sampling with { MinFilter = option },
            GL_TEXTURE_MAG_FILTER when option is GL_NEAREST or GL_LINEAR => sampling with { MagFilter = option },
            GL_TEXTURE_WRAP_S when isWrap => sampling with { WrapS = option },
            GL_TEXTURE_WRAP_T when isWrap => sampling with { WrapT = option },
            GL_TEXTURE_WRAP_R when isWrap && IsWebGL2 => sampling with { WrapR = option },
            GL_TEXTURE_MIN_LOD when IsWebGL2 => sampling with { MinLod = (float)value },
            GL_TEXTURE_MAX_LOD when IsWebGL2 => sampling with { MaxLod = (float)value },
            GL_TEXTURE_COMPARE_MODE when IsWebGL2 && option is GL_NONE or GL_COMPARE_REF_TO_TEXTURE => sampling with { CompareMode = option },
            GL_TEXTURE_COMPARE_FUNC when IsWebGL2 && option is >= GL_NEVER and <= GL_ALWAYS => sampling with { CompareFunc = option },
            WebGLExtension.TextureMaxAnisotropy when value >= 1 && value <= _limits.Anisotropy && Has(WebGLExtensions.TextureFilterAnisotropic) => sampling with { Anisotropy = (float)value },
            _ => null,
        };
        if (changed is { } found)
        {
            sampling = found;
            return true;
        }

        if (name == WebGLExtension.TextureMaxAnisotropy && Has(WebGLExtensions.TextureFilterAnisotropic))
            Fail(GL_INVALID_VALUE, operation, "The value is less than 1 or greater than MAX_TEXTURE_MAX_ANISOTROPY_EXT.");
        else if (name is GL_TEXTURE_MIN_FILTER or GL_TEXTURE_MAG_FILTER or GL_TEXTURE_WRAP_S or GL_TEXTURE_WRAP_T || (IsWebGL2 && name is GL_TEXTURE_WRAP_R or GL_TEXTURE_COMPARE_MODE or GL_TEXTURE_COMPARE_FUNC))
            Fail(GL_INVALID_ENUM, operation, "The parameter cannot have this value.");
        else
            Fail(GL_INVALID_ENUM, operation, $"{owner} have no such parameter.");
        return false;
    }

    private protected WebGLValue GetSampling(in Sampling sampling, uint name, string owner, string operation)
    {
        if (name is GL_TEXTURE_MIN_FILTER or GL_TEXTURE_MAG_FILTER or GL_TEXTURE_WRAP_S or GL_TEXTURE_WRAP_T ||
            (name == WebGLExtension.TextureMaxAnisotropy && Has(WebGLExtensions.TextureFilterAnisotropic)) ||
            (IsWebGL2 && name is GL_TEXTURE_WRAP_R or GL_TEXTURE_MIN_LOD or GL_TEXTURE_MAX_LOD or GL_TEXTURE_COMPARE_MODE or GL_TEXTURE_COMPARE_FUNC))
        {
            return WebGLValue.From(ValueOf(sampling, name));
        }

        Fail(GL_INVALID_ENUM, operation, $"{owner} have no such parameter.");
        return WebGLValue.Null;
    }

    private protected static float ValueOf(in Sampling sampling, uint name) => name switch
    {
        GL_TEXTURE_MIN_FILTER => sampling.MinFilter,
        GL_TEXTURE_MAG_FILTER => sampling.MagFilter,
        GL_TEXTURE_WRAP_S => sampling.WrapS,
        GL_TEXTURE_WRAP_T => sampling.WrapT,
        GL_TEXTURE_WRAP_R => sampling.WrapR,
        GL_TEXTURE_MIN_LOD => sampling.MinLod,
        GL_TEXTURE_MAX_LOD => sampling.MaxLod,
        GL_TEXTURE_COMPARE_MODE => sampling.CompareMode,
        GL_TEXTURE_COMPARE_FUNC => sampling.CompareFunc,
        _ => sampling.Anisotropy,
    };

    /// <summary>
    /// Hands the filters to the driver. OpenGL ES 3.0 gives nothing but black from a depth texture whose texels
    /// it would have to mix, and WebGL 1 leaves open what comes out.
    /// </summary>
    private void SetFilters(uint target, WebGLTexture texture)
    {
        bool isDepth = !IsWebGL2 && texture.DriverFormat is { IsDepth: true };
        _gl.TexParameteri(target, GL_TEXTURE_MIN_FILTER, (int)(isDepth ? GL_NEAREST : texture.Sampling.MinFilter));
        _gl.TexParameteri(target, GL_TEXTURE_MAG_FILTER, (int)(isDepth ? GL_NEAREST : texture.Sampling.MagFilter));
    }

    /// <summary>
    /// Gives a texture an image. It holds what somebody else has left there, so the caller has to fill it at
    /// once.
    /// </summary>
    private bool TryDefine(WebGLTexture texture, uint target, int side, int level, TextureImage image, string operation)
    {
        // A page that shows a video does this for every picture, and nothing but the texels changes.
        TextureImage before = texture.GetImage(side, level);
        if (before == image)
            return true;
        if (!TryCharge(texture, texture.Charge - before.ByteLength + image.ByteLength, operation))
            return false;

        KeepDriverErrors();
        DefineInDriver(target, level, image);
        if (!Defined(texture, side, level, image, operation))
            return false;
        if (level == texture.FirstLevel)
            SetUp(texture);
        return true;
    }

    private protected void DefineInDriver(uint target, int level, TextureImage image)
    {
        ImageFormat format = image.Format!;
        TexelLayout layout = format.Layouts[0];
        if (IsVolume(target))
            _gl.TexImage3D(target, level, (int)format.Storage, image.Width, image.Height, image.Depth, 0, layout.DriverFormat, layout.DriverType, []);
        else
            _gl.TexImage2D(target, level, (int)format.Storage, image.Width, image.Height, 0, layout.DriverFormat, layout.DriverType, []);
    }

    /// <summary>The first level says how a shader sees the texels.</summary>
    private protected void SetUp(WebGLTexture texture)
    {
        ImageFormat? before = texture.DriverFormat;
        if (texture.First.Format is not { } format || format == before)
            return;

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

        if (!IsWebGL2 && format.IsDepth != (before?.IsDepth ?? false))
            SetFilters(whole, texture);
    }

    /// <summary>
    /// Remembers what the driver was just asked for, unless it had no memory left. Then there is no image.
    /// </summary>
    private bool Defined(WebGLTexture texture, int side, int level, TextureImage image, string operation)
    {
        bool hasMemory = HasMemory(operation);
        if (!hasMemory)
            Refund(texture, image.ByteLength);
        texture.SetImage(side, level, hasMemory ? image : default);
        return hasMemory;
    }
}
