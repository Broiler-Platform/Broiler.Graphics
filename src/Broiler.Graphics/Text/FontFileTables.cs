using System;
using System.IO;
using static Broiler.Graphics.Text.FontBinaryReader;

namespace Broiler.Graphics.Text;

/// <summary>
/// A font file from which single tables are read. Some installed fonts have more than 20 MB, and what an index of
/// all fonts asks of them is in a few KB.
/// </summary>
internal sealed class FontFileTables : IDisposable
{
    private readonly FileStream _file;

    /// <summary>Where each font of the file begins.</summary>
    private readonly long[] _faces;

    private FontFileTables(FileStream file)
    {
        _file = file;
        byte[] header = ReadAt(0, 12);
        if (ReadU32(header, 0) != 0x74746366u) // 'ttcf' fronts a collection.
        {
            _faces = [0];
            return;
        }

        uint count = ReadU32(header, 8);
        _faces = new long[count <= 512 ? count : 0];
        byte[] offsets = ReadAt(12, _faces.Length * 4);
        for (int i = 0; i < _faces.Length; i++)
            _faces[i] = ReadU32(offsets, i * 4);
    }

    /// <summary>How many fonts the file holds: one, unless it is a collection.</summary>
    public int FaceCount => _faces.Length;

    /// <summary>Opens a file, or gives null when it cannot be read.</summary>
    public static FontFileTables? Open(string path)
    {
        try
        {
            return new FontFileTables(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    public bool Has(int face, ReadOnlySpan<byte> tag) => TryFind(face, tag, out _, out _);

    /// <summary>A table of a font. Null when there is none, or when it is longer than it can sensibly be or than the file.</summary>
    public byte[]? Read(int face, ReadOnlySpan<byte> tag, int maxLength) =>
        TryFind(face, tag, out uint offset, out uint length) && length <= maxLength && ReadAt(offset, (int)length) is { Length: > 0 } table ? table : null;

    public void Dispose() => _file.Dispose();

    private bool TryFind(int face, ReadOnlySpan<byte> tag, out uint offset, out uint length)
    {
        offset = length = 0;
        if (face >= _faces.Length)
            return false;

        byte[] header = ReadAt(_faces[face], 12);

        // 0x00010000 is TrueType outlines, 'OTTO' is CFF, 'true'/'typ1' are the old Apple flavours.
        if (ReadU32(header, 0) is not (0x00010000u or 0x4F54544Fu or 0x74727565u or 0x74797031u))
            return false;

        byte[] directory = ReadAt(_faces[face] + 12, ReadU16(header, 4) * 16);
        for (int entry = 0; entry < directory.Length; entry += 16)
        {
            if (!directory.AsSpan(entry, 4).SequenceEqual(tag))
                continue;

            offset = ReadU32(directory, entry + 8);
            length = ReadU32(directory, entry + 12);
            return true;
        }

        return false;
    }

    /// <summary>A part of the file, or nothing when it is not all there or cannot be read.</summary>
    private byte[] ReadAt(long offset, int length)
    {
        try
        {
            if (offset + length > _file.Length)
                return [];

            var bytes = new byte[length];
            _file.Position = offset;
            _file.ReadExactly(bytes);
            return bytes;
        }
        catch (IOException)
        {
            return [];
        }
    }
}
