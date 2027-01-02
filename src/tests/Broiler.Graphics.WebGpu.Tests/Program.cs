using System;
using System.Collections.Generic;
using System.Threading;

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
        ResultTests.Register(tests);
        ErrorTests.Register(tests);
        BufferTests.Register(tests);
        TextureTests.Register(tests);
        BindingTests.Register(tests);
        ShaderModuleTests.Register(tests);
        PipelineTests.Register(tests);
        RenderPipelineTests.Register(tests);
        EncoderTests.Register(tests);
        StrictBackendTests.Register(tests);
        UsageScopeTests.Register(tests);
        PassTests.Register(tests);
        ComputePassTests.Register(tests);
        RenderPassTests.Register(tests);
        DrawTests.Register(tests);
        RenderBundleTests.Register(tests);
        PassModelTests.Register(tests);
        TexelCopyTests.Register(tests);
        QueueTests.Register(tests);
        QueueModelTests.Register(tests);
        NullAdapterTests.Register(tests);
        SampleTests.Register(tests);
        LifetimeTests.Register(tests);
        WgslTokenTests.Register(tests);
        WgslParserTests.Register(tests);
        WgslNameTests.Register(tests);
        WgslFunctionTests.Register(tests);
        WgslTypeTests.Register(tests);
        WgslValueTests.Register(tests);
        WgslFlowTests.Register(tests);
        WgslPointerTests.Register(tests);
        WgslLayoutTests.Register(tests);
        WgslInterfaceTests.Register(tests);
        WgslStageTests.Register(tests);
        WgslUniformityTests.Register(tests);
        WgslReflectionTests.Register(tests);
        WgslConstantTests.Register(tests);
        WgslVerifierTests.Register(tests);
        WgslGuardTests.Register(tests);
        WgslLoweringTests.Register(tests);

        int failures = 0;
        string current = "";
        // Where threads wait for each other, a mistake may show in this way.
        using var watchdog = new Timer(_ =>
        {
            Console.Error.WriteLine($"FAIL {current}: it does not come to an end");
            Environment.Exit(1);
        });
        foreach ((string name, Action body) in tests)
        {
            current = name;
            watchdog.Change(TimeSpan.FromMinutes(2), Timeout.InfiniteTimeSpan);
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
