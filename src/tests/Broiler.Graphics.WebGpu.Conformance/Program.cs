using System;
using System.IO;
using System.Linq;
using Broiler.JSeal;
using Broiler.JSeal.BroilerJs;
using Broiler.JSeal.Vm;

namespace Broiler.Graphics.WebGpu.Conformance;

/// <summary>
/// Loads the official WebGPU conformance suite on Broiler's script engines, and checks that no file and no test is missing. No test
/// runs yet, because there is no WebGPU that it could run on. But the tables that the suite has for its own use are compared with
/// those of the core, and the parser for WGSL is compared with the grammar of the specification.
/// </summary>
/// <remarks>
/// It does all of this, or only what is named on the command line: <c>tables</c>, <c>grammar</c>, or an engine to load on, <c>broiler-js</c> or
/// <c>broiler-vm</c>.
/// </remarks>
internal static class Program
{
    private static int Main(string[] names)
    {
        BroilerJsEngineProvider.Register();
        VmEngineProvider.Register();
        string[] known = ["tables", "grammar", .. JsEngineRegistry.All.Select(static engine => engine.Name)];
        if (names.Except(known).Any())
        {
            Console.Error.WriteLine($"This knows {string.Join(", ", known)}.");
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
        bool isComplete = !IsWanted("tables") || new TableCheck(suite, JsEngineRegistry.All.First()).Run();
        isComplete &= !IsWanted("grammar") || GrammarCheck.Run();
        foreach (IJsEngineProvider engine in JsEngineRegistry.All.Where(engine => IsWanted(engine.Name)))
            isComplete &= new LoadCheck(suite, engine).Run();
        return isComplete ? 0 : 1;

        bool IsWanted(string name) => names.Length == 0 || names.Contains(name);
    }
}
