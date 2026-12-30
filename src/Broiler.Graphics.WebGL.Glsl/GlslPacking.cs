using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Decides whether variables fit into a number of registers with four components each (GLSL ES 1.00,
/// Appendix A, 7). If this way of packing them works, every driver has to take them. If it does not,
/// WebGL refuses the program everywhere (WebGL 1.0, 6.26).
/// </summary>
internal static class GlslPacking
{
    /// <summary>Finds a place for every variable. Answers the name of the first that has none, or null.</summary>
    public static string? FindMisfit(IEnumerable<GlslVariable> variables, int registers)
    {
        var parts = new List<Part>();
        long free = 4L * registers;
        foreach (GlslVariable variable in variables)
        {
            // Without this, an array with millions of structures would first be taken apart. Samplers take
            // up another kind of room.
            free -= variable.Type.Size - variable.Type.SamplerCount;
            if (free < 0)
                return variable.Name;
            AddParts(variable.Name, variable.Type, 1, parts);
        }

        // Wide things first, and long ones first among those of the same width.
        parts = [.. parts.OrderBy(part => part.Order).ThenByDescending(part => part.Count)];
        return Pack(parts, registers);
    }

    private static string? Pack(List<Part> parts, int registers)
    {
        // Rows that are full, then rows in which the last column is free, then rows with pairs in them.
        // Pairs start on the left from above, and when that is full, on the right from below.
        long full = 0;
        long triples = 0;
        long leftPairs = 0;
        long rightPairs = 0;
        int next = 0;
        for (; next < parts.Count && parts[next].Width > 1; next++)
        {
            Part part = parts[next];
            switch (part.Width)
            {
                case 4:
                    full += part.Rows;
                    break;
                case 3:
                    triples += part.Rows;
                    break;
                default:
                    if (full + triples + leftPairs + part.Rows <= registers)
                        leftPairs += part.Rows;
                    else if (full + triples + rightPairs + part.Rows <= registers)
                        rightPairs += part.Rows;
                    else
                        return part.Name;
                    break;
            }

            if (full + triples > registers)
                return part.Name;
        }

        // Single numbers go into the column that has the least room left for them.
        long rest = registers - full - triples;
        long[] free = [rest - leftPairs, rest - leftPairs, rest - rightPairs, rest - rightPairs + triples];
        for (; next < parts.Count; next++)
        {
            int best = -1;
            for (int column = 0; column < free.Length; column++)
            {
                if (free[column] >= parts[next].Rows && (best < 0 || free[column] < free[best]))
                    best = column;
            }

            if (best < 0)
                return parts[next].Name;
            free[best] -= parts[next].Rows;
        }

        return null;
    }

    /// <param name="times">How often the parts are needed, for a structure in an array.</param>
    private static void AddParts(string name, GlslType type, int times, List<Part> parts)
    {
        // Nothing but samplers. There can be structures of structures of them.
        if (type.Size == type.SamplerCount)
            return;

        if (type.Structure is { } structure)
        {
            foreach (GlslField field in structure.Fields)
                AddParts(name, field.Type, times * Math.Max(type.ArraySize, 1), parts);
            return;
        }

        // Matrices take a row for each column, and those of two columns take whole rows.
        int order = (type.Columns, type.Rows) switch
        {
            (4, _) => 0,
            (2, _) => 1,
            (1, 4) => 2,
            (3, _) => 3,
            (1, 3) => 4,
            (1, 2) => 5,
            _ => 6,
        };
        int width = type.Columns == 2 ? 4 : type.Rows;
        for (int i = 0; i < times; i++)
            parts.Add(new Part(name, order, width, Math.Max(type.ArraySize, 1), type.Columns));
    }

    /// <param name="Order">Its place in the order in which the types are packed.</param>
    /// <param name="Count">Elements of an array, or 1.</param>
    private readonly record struct Part(string Name, int Order, int Width, int Count, int RowsPerElement)
    {
        public long Rows => (long)Count * RowsPerElement;
    }
}
