using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu.Tests;

internal static class Program
{
    private static int Main()
    {
        var tests = new List<(string Name, Action Body)>();
        ArchitectureTests.Register(tests);
        ObjectTests.Register(tests);
        CapabilityTests.Register(tests);
        CommandStreamTests.Register(tests);
        BackendContractTests.Register(tests);

        int failures = 0;
        foreach ((string name, Action body) in tests)
        {
            try
            {
                body();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0
            ? $"All {tests.Count} WebGPU tests passed."
            : $"{failures} of {tests.Count} WebGPU tests failed.");
        return failures;
    }
}
