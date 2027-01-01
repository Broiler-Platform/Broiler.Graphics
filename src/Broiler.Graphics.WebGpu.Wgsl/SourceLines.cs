using System;
using System.Buffers;
using System.Globalization;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>The lines of a source, for messages.</summary>
internal static class SourceLines
{
    /// <summary>What ends a line, by the specification. A line feed right behind a carriage return belongs to it.</summary>
    public static readonly SearchValues<char> Breaks = SearchValues.Create("\n\v\f\r\u0085\u2028\u2029");

    /// <summary>Tells in which line something is, and where in this line. Both count from 1, and the second one counts UTF-16 units, as the API does.</summary>
    public static (int Line, int Column) Find(ReadOnlySpan<char> source, int position)
    {
        ReadOnlySpan<char> rest = source[..position];
        int line = 1;
        for (int length = rest.IndexOfAny(Breaks); length >= 0; length = rest.IndexOfAny(Breaks))
        {
            line++;
            rest = rest[(rest[length..].StartsWith("\r\n") ? length + 2 : length + 1)..];
        }

        return (line, rest.Length + 1);
    }

    /// <summary>Names a place in a message. This has to count lines from the beginning of the source.</summary>
    public static string Describe(ReadOnlySpan<char> source, int position)
    {
        (int line, int column) = Find(source, position);
        return string.Create(CultureInfo.InvariantCulture, $"line {line}, column {column}");
    }
}
