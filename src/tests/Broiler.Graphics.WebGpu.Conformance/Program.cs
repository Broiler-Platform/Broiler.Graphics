using System;
using System.IO;
using System.Linq;
using Broiler.JSeal;
using Broiler.JSeal.BroilerJs;
using Broiler.JSeal.Vm;

namespace Broiler.Graphics.WebGpu.Conformance;

/// <summary>
/// Loads the official WebGPU conformance suite on Broiler's script engines, and checks that no file and no test is missing. That
/// is all so far: there is no WebGPU yet that a test could run on.
/// </summary>
/// <remarks>It loads on every engine, or on those named on the command line: <c>broiler-js</c>, <c>broiler-vm</c>.</remarks>
internal static class Program
{
    private static int Main(string[] names)
    {
        BroilerJsEngineProvider.Register();
        VmEngineProvider.Register();
        string[] known = [.. JsEngineRegistry.All.Select(static engine => engine.Name)];
        if (names.Except(known).Any())
        {
            Console.Error.WriteLine($"The engines are {string.Join(" and ", known)}.");
            return 2;
        }

        Suite suite;
        try
        {
            suite = Suite.Open();
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        Console.WriteLine($"WebGPU CTS {suite.Revision}");
        bool isComplete = true;
        foreach (IJsEngineProvider engine in JsEngineRegistry.All.Where(engine => names.Length == 0 || names.Contains(engine.Name)))
            isComplete &= new LoadCheck(suite, engine).Run();
        return isComplete ? 0 : 1;
    }
}
