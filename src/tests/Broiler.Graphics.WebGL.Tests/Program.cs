using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>
/// Console test runner for the WebGL core. Each test is a named <see cref="Action"/>; it passes if it
/// returns without throwing. The exit code is the number of failures so the process is usable in CI.
/// Mirrors the Broiler.Graphics core runner.
/// </summary>
internal static class Program
{
    private static int Main(string[] arguments)
    {
        if (arguments is [DeviceTests.TryDeviceArgument, string kind])
            return DeviceTests.TryDevice(kind);

        var tests = new List<(string Name, Action Body)>();
        DeviceTests.Register(tests);
        TurnTests.Register(tests);
        DrawingBufferTests.Register(tests);
        OperationTests.Register(tests);
        DrawingTests.Register(tests);
        TextureTests.Register(tests);
        WebGL2Tests.Register(tests);
        ExtensionTests.Register(tests);
        CompilationTests.Register(tests);
        MemoryTests.Register(tests);
        ObjectTests.Register(tests);
        BudgetTests.Register(tests);
        SurfaceTests.Register(tests);
        LossTests.Register(tests);
        LeakTests.Register(tests);

        if (arguments is ["--list"])
        {
            foreach ((string name, _) in tests)
                Console.WriteLine(name);
            return 0;
        }

        // Tests whose names have one of these words, if there are any. Parts can then run at the same time.
        if (arguments.Length > 0)
            tests.RemoveAll(test => !Array.Exists(arguments, word => test.Name.Contains(word, StringComparison.Ordinal)));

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
