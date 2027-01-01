using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Console test runner for the shader front end. Each test is a named <see cref="Action"/>; it passes if
/// it returns without throwing. The exit code is the number of failures so the process is usable in CI.
/// Mirrors the Broiler.Graphics core runner. With <c>fuzz</c> as the first argument, there is a long run
/// with random shaders instead (<see cref="FuzzRun"/>), and with <c>answer</c> it answers questions about them
/// (<see cref="FuzzAnswers"/>).
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args is ["fuzz", .. string[] options])
            return FuzzRun.Run(options);
        if (args is ["answer"])
            return FuzzAnswers.Run();

        var tests = new List<(string Name, Action Body)>();
        SourceTextTests.Register(tests);
        PreprocessorTests.Register(tests);
        ParserTests.Register(tests);
        CheckerTests.Register(tests);
        SnippetTests.Register(tests);
        TableTests.Register(tests);
        CorpusTests.Register(tests);
        WriterTests.Register(tests);
        LinkerTests.Register(tests);
        FuzzTests.Register(tests);
        LimitTests.Register(tests);
        DriverTests.Register(tests);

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
