using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Says where the uniforms of a block stand in its buffer. WebGL has only the layout <c>std140</c>, which is the same
/// for every driver (OpenGL ES 3.0, 2.12.6.4). Whatever is larger than one number starts at a multiple of 8 or 16 bytes,
/// and every element of an array and every row or column of a matrix gets 16 bytes of its own.
/// </summary>
internal static class GlslBlockLayout
{
    private const int NumberSize = 4;
    private const int RowSize = 16;

    /// <summary>The bytes that a buffer needs at least. This stops growing at a size that no driver has.</summary>
    public static long SizeOf(GlslStructure block) => EndOf(block.Fields, false, out _);

    /// <summary>The fields of a block, or of a structure in it, and how many bytes after its start each of them begins.</summary>
    /// <param name="isRowMajor">Whether the matrices of a structure lie there row by row. In a block, each field says so itself.</param>
    public static IEnumerable<(GlslField Field, int Offset)> PlacesOf(GlslStructure structure, bool isRowMajor)
    {
        long offset = 0;
        foreach (GlslField field in structure.Fields)
        {
            (long size, int alignment) = Measure(field.Type, isRowMajor || field.IsRowMajor);
            offset = RoundUp(offset, alignment);
            yield return (field, (int)offset);
            offset += size;
        }
    }

    /// <summary>The bytes from one element of an array to the next.</summary>
    public static int StrideOf(GlslType array, bool isRowMajor) => (int)RoundUp(Measure(array.Element, isRowMajor).Size, RowSize);

    /// <summary>The bytes from one column of a matrix to the next or, if it lies there row by row, from one row to the next.</summary>
    public static int StrideOfMatrix(GlslType type) => type.Columns > 1 ? RowSize : 0;

    private static (long Size, int Alignment) Measure(GlslType type, bool isRowMajor)
    {
        if (type.IsArray)
        {
            long stride = RoundUp(Measure(type.Element, isRowMajor).Size, RowSize);
            return (Math.Min(stride, GlslStructure.LargestSize / type.ArraySize) * type.ArraySize, RowSize);
        }

        if (type.IsStructure)
            return (RoundUp(EndOf(type.Structure!.Fields, isRowMajor, out int largest), RowSize), Math.Max(largest, RowSize));
        if (type.IsMatrix)
            return (RowSize * (isRowMajor ? type.Rows : type.Columns), RowSize);

        // Three numbers start where four would, but the next one can follow directly.
        return (NumberSize * type.Rows, NumberSize * (type.Rows == 3 ? 4 : type.Rows));
    }

    private static long EndOf(IEnumerable<GlslField> fields, bool isRowMajor, out int largestAlignment)
    {
        long end = 0;
        largestAlignment = NumberSize;
        foreach (GlslField field in fields)
        {
            (long size, int alignment) = Measure(field.Type, isRowMajor || field.IsRowMajor);
            end = Math.Min(RoundUp(end, alignment) + size, GlslStructure.LargestSize);
            largestAlignment = Math.Max(largestAlignment, alignment);
        }

        return end;
    }

    private static long RoundUp(long offset, int alignment) => (offset + alignment - 1) / alignment * alignment;
}
