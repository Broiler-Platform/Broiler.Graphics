using Broiler.Graphics.Imaging;
using Broiler.Media;
using Broiler.Media.Image.Managed;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Console test runner for the JavaScript binding of WebGL. Each test is a named <see cref="Action"/>; it
/// passes if it returns without throwing. The exit code is the number of failures so the process is usable
/// in CI. Mirrors the Broiler.Graphics core runner.
/// </summary>
internal static class Program
{
    private static int Main()
    {
        BImageCodecs.Use(new MediaCodecCatalog(ManagedImageCodecs.CreateCodecs()));

        var tests = new List<(string Name, Action Body)>();
        PackageTests.Register(tests);
        InterfaceTests.Register(tests);
        MemoryTests.Register(tests);
        OperationTests.Register(tests);
        PictureTests.Register(tests);

        int passed = 0;
        var failures = new List<string>();

        Console.WriteLine($"Running {tests.Count} test(s)...\n");

        foreach ((string name, Action body) in tests)
        {
            try
            {
                body();
                passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                failures.Add(name);
                Console.WriteLine($"  [FAIL] {name}");
                Console.WriteLine($"         {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{passed}/{tests.Count} passed, {failures.Count} failed.");

        if (failures.Count > 0)
        {
            Console.WriteLine("\nFailed tests:");
            foreach (string name in failures)
                Console.WriteLine($"  - {name}");
        }

        return failures.Count;
    }
}
