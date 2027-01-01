using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Decides whether variables fit into a number of registers with four components each (GLSL ES 1.00,
/// Appendix A, 7; GLSL ES 3.00, 11). If this way of packing them works, every driver has to take them. If it does not,
/// WebGL refuses the program everywhere (WebGL 1.0, 6.26).
/// </summary>
internal sealed class GlslPacking
{
    private const int Components = 4;

    /// <summary>For each register, one bit for each component that is taken.</summary>
    private readonly byte[] _taken;

    /// <summary>How many registers have a component free.</summary>
    private readonly int[] _free = new int[Components];

    /// <summary>Where to begin to look for these components, from above and from below. What is taken stays so.</summary>
    private readonly Dictionary<(int Mask, bool IsFromBelow), int> _starts = [];

    private GlslPacking(int registers)
    {
        _taken = new byte[registers];
        _free.AsSpan().Fill(registers);
    }

    /// <summary>Finds a place for every variable. Answers the name of the first that has none, or null.</summary>
    /// <param name="likeBrowsers">Packs them as browsers do, and not by the rules of the specification.</param>
    public static string? FindMisfit(IEnumerable<(string Name, GlslType Type)> variables, int registers, bool likeBrowsers = false)
    {
        var parts = new List<Part>();
        long free = (long)Components * registers;
        foreach ((string name, GlslType type) in variables)
        {
            // Without this, an array with millions of structures would first be taken apart. Samplers take
            // up another kind of room.
            free -= type.Size - type.SamplerCount;
            if (free < 0)
                return name;
            AddParts(name, type, 1, isField: false, parts);
        }

        // Long arrays come first among things that take up the same room.
        var packing = new GlslPacking(registers);
        IEnumerable<Part> ordered = likeBrowsers ? ArrangeLikeBrowsers(parts) : parts.OrderBy(part => part.Order).ThenByDescending(part => part.Count);
        return ordered.FirstOrDefault(part => !packing.TryPlace(part)).Name;
    }

    /// <summary>
    /// In browsers, the fields of structures come before everything else, and each takes whole registers. And long arrays
    /// come before shorter ones only if both are of the same type. So <c>mat3</c> and <c>mat3x2</c> stay in the order in
    /// which the vertex shader has them.
    /// </summary>
    private static List<Part> ArrangeLikeBrowsers(List<Part> parts)
    {
        static bool IsBefore(Part one, Part other) =>
            one.IsField != other.IsField ? one.IsField : one.Type == other.Type ? one.Count > other.Count : one.Order < other.Order;

        // No method of .NET sorts like this, for it depends on what each thing is compared with.
        var ordered = new List<Part>();
        foreach (Part part in parts)
        {
            int place = ordered.Count;
            while (place > 0 && IsBefore(part, ordered[place - 1]))
                place--;
            ordered.Insert(place, part.IsField ? part with { Width = Components } : part);
        }

        return ordered;
    }

    /// <param name="times">How often the parts are needed, for a structure in an array.</param>
    private static void AddParts(string name, GlslType type, int times, bool isField, List<Part> parts)
    {
        // Nothing but samplers. There can be structures of structures of them.
        if (type.Size == type.SamplerCount)
            return;

        if (type.Structure is { } structure)
        {
            foreach (GlslField field in structure.Fields)
                AddParts(name, field.Type, times * Math.Max(type.ArraySize, 1), isField: true, parts);
            return;
        }

        // The first types to be packed. A matrix that is not square has its place where a square one of its larger side has it.
        // The specification gives it the room of that one as well. No driver needs this, and browsers do not ask for it.
        int order = (Math.Max(type.Columns, type.Rows), type.Columns > 1) switch
        {
            (4, true) => 0,
            (2, true) => 1,
            (4, _) => 2,
            (3, true) => 3,
            (3, _) => 4,
            (2, _) => 5,
            _ => 6,
        };

        // A matrix takes a register for each column, and mat2 takes them whole.
        int width = order == 1 ? Components : type.Rows, count = Math.Max(type.ArraySize, 1);
        for (int i = 0; i < times; i++)
            parts.Add(new Part(name, type.ArrayOf(0), order, width, count, type.Columns * count, isField));
    }

    private bool TryPlace(Part part)
    {
        int registers = _taken.Length, rows = part.Rows;
        if (rows > registers)
            return false;
        int mask = (1 << part.Width) - 1;
        if (part.Width > 1)
        {
            // Pairs start on the left from above, and when that is full, on the right from below.
            return TryTake(mask, rows, isFromBelow: false) || (part.Width == 2 && TryTake(mask << 2, rows, isFromBelow: true));
        }

        // Single numbers go into the column that has the least room left for them.
        return Enumerable.Range(0, Components).OrderBy(column => _free[column]).Any(column => _free[column] >= rows && TryTake(1 << column, rows, isFromBelow: false));
    }

    /// <summary>Takes these components of the first registers that follow each other and have them free.</summary>
    private bool TryTake(int mask, int rows, bool isFromBelow)
    {
        int start = _starts.GetValueOrDefault((mask, isFromBelow)), free = 0;
        for (int i = start; i < _taken.Length; i++)
        {
            if ((_taken[RegisterAt(i)] & mask) != 0)
            {
                // Nothing before this was free.
                if (i == start)
                    start++;
                free = 0;
                continue;
            }

            if (++free < rows)
                continue;
            _starts[(mask, isFromBelow)] = start;
            for (; free > 0; free--)
                _taken[RegisterAt(i - free + 1)] |= (byte)mask;
            for (int column = 0; column < Components; column++)
                _free[column] -= (mask >> column & 1) * rows;
            return true;
        }

        return false;

        int RegisterAt(int i) => isFromBelow ? _taken.Length - 1 - i : i;
    }

    /// <param name="Type">Its type or, if it is an array, that of an element.</param>
    /// <param name="Order">Its place in the order in which the types are packed.</param>
    /// <param name="Count">Elements of an array, or 1.</param>
    private readonly record struct Part(string Name, GlslType Type, int Order, int Width, int Count, int Rows, bool IsField);
}
