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
    private static int Main(string[] args)
    {
        BImageCodecs.Use(new MediaCodecCatalog(ManagedImageCodecs.CreateCodecs()));

        // For Scripts/compare.mjs
        if (args is ["--play", var engine, var kind, var version])
            return RandomPlayer.Run(engine, Enum.Parse<WebGLNativeApi>(kind), isWebGL2: version == "2");

        var tests = new List<(string Name, Action Body)>();
        PackageTests.Register(tests);
        RealmTests.Register(tests);
        DefinitionTests.Register(tests);
        ImageTests.Register(tests);
        InstallTests.Register(tests);
        InterfaceTests.Register(tests);
        CanvasTests.Register(tests);
        ConversionTests.Register(tests);
        LifetimeTests.Register(tests);
        MemoryTests.Register(tests);
        OperationTests.Register(tests);
        TableTests.Register(tests);
        PictureTests.Register(tests);

        if (args is ["--list"])
        {
            foreach ((string name, _) in tests)
                Console.WriteLine(name);
            return 0;
        }

        // Tests whose names have one of these words, if there are any. Parts can then run at the same time.
        if (args.Length > 0)
            tests.RemoveAll(test => !Array.Exists(args, word => test.Name.Contains(word, StringComparison.Ordinal)));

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
                if (Environment.GetEnvironmentVariable("BROILER_TEST_TRACE") == "1")
                    Console.WriteLine(ex.StackTrace);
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
