using System;
using System.IO;
using System.Linq;

namespace Broiler.Graphics.WebGL.JSeal.Generator;

/// <summary>
/// Writes the interfaces of Broiler.Graphics.WebGL.JSeal, or says with <c>--check</c> whether they are what it would
/// write.
/// </summary>
internal static class Program
{
    private const string Definitions = "src/generators/Broiler.Graphics.WebGL.JSeal.Generator/Definitions";
    private const string Target = "src/Broiler.Graphics.WebGL.JSeal/Generated/WebGLBinding.Interfaces.g.cs";

    private static int Main(string[] arguments)
    {
        bool isCheck = arguments is ["--check"];
        if (arguments.Length > 0 && !isCheck)
        {
            Console.Error.WriteLine("usage: Broiler.Graphics.WebGL.JSeal.Generator [--check]");
            return 2;
        }

        string root = FindRoot();
        string folder = Path.Combine(root, Definitions);
        string target = Path.Combine(root, Target);
        try
        {
            string text = BindingWriter.Write(
                WebIdl.Read(ReadDefinitions(folder)),
                File.ReadAllText(Path.Combine(folder, "sources.json")));

            // Git may have given the file the line endings of this system.
            if (File.Exists(target) && File.ReadAllText(target).ReplaceLineEndings("\n") == text)
            {
                Console.WriteLine("The generated file is up to date.");
                return 0;
            }

            Console.WriteLine(isCheck ? $"{target} is not what the generator writes." : $"{target} has been written.");
            if (isCheck)
                return 1;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text);
            return 0;
        }
        catch (GeneratorException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    /// <summary>The texts of the definitions. What is in one of them is known in those behind it.</summary>
    internal static string[] ReadDefinitions(string folder) =>
        [.. new[] { "webgl.idl", "webgl2.idl", "extensions.idl" }.Select(name => File.ReadAllText(Path.Combine(folder, name)))];

    /// <summary>The folder with the solution, from the current one upwards.</summary>
    private static string FindRoot()
    {
        for (string? directory = Directory.GetCurrentDirectory(); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (File.Exists(Path.Combine(directory, "Broiler.Graphics.slnx")))
                return directory;
        }

        throw new InvalidOperationException("Run this inside the repository.");
    }
}
