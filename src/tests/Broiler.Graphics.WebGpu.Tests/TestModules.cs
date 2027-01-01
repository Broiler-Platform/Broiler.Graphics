using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Remembers the modules that the tests have read. In the end, each of them that is right has to become IR as well.</summary>
internal static class TestModules
{
    // Some tests write modules that are very long. These are about time, and not about what is in them.
    private const int MostCharacters = 20_000;

    private static readonly ConcurrentDictionary<string, bool> Sources = new();

    public static IReadOnlyCollection<string> All => [.. Sources.Keys];

    public static void Add(string source)
    {
        if (source.Length <= MostCharacters)
            Sources.TryAdd(source, true);
    }
}
