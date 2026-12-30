using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A copy of the files that <see cref="Repository"/> reads, in which a test can plant a violation.</summary>
internal sealed class RepositoryCopy : IDisposable
{
    private readonly string _solution;

    public RepositoryCopy(string original)
    {
        Root = Directory.CreateTempSubdirectory("broiler-webgpu-tests-").FullName;
        _solution = Path.Combine(Root, Path.GetFileName(Directory.EnumerateFiles(original, "*.slnx").Single()));
        File.Copy(Path.Combine(original, Path.GetFileName(_solution)), _solution);

        foreach (string project in Directory.EnumerateDirectories(Path.Combine(original, "src")).SelectMany(static folder => Directory.EnumerateFiles(folder, "*.csproj")))
        {
            Copy(project);
            string assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");
            if (File.Exists(assets))
                Copy(assets);
        }

        void Copy(string file)
        {
            string target = Path.Combine(Root, Path.GetRelativePath(original, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    public string Root { get; }

    public void Dispose() => Directory.Delete(Root, recursive: true);

    public void AddItem(string package, string item) =>
        Replace(package, "</Project>", $"<ItemGroup>{item}</ItemGroup></Project>");

    public void Replace(string package, string old, string replacement) => Edit(FindProject(package), old, replacement);

    /// <summary>Has the restore of a package bring in one more, as if one of its references did.</summary>
    public void AddResolved(string package, string name)
    {
        string file = Path.Combine(Root, "src", package, "obj", "project.assets.json");
        JsonNode assets = JsonNode.Parse(File.ReadAllText(file))!;
        assets["libraries"]![$"{name}/1.0.0"] = new JsonObject { ["type"] = "package" };
        File.WriteAllText(file, assets.ToJsonString());
    }

    public void AddPackage(string name)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Root, "src", name)).FullName;
        File.WriteAllText(Path.Combine(folder, name + ".csproj"), """<Project Sdk="Microsoft.NET.Sdk" />""");
    }

    public void RemoveFromSolution(string package) =>
        Edit(_solution, $"""<Project Path="src/{package}/{package}.csproj" />""", "");

    private string FindProject(string package) =>
        Directory.EnumerateFiles(Path.Combine(Root, "src", package), "*.csproj").Single();

    private static void Edit(string file, string old, string replacement)
    {
        string text = File.ReadAllText(file);
        if (!text.Contains(old, StringComparison.Ordinal))
            throw new InvalidOperationException($"{Path.GetFileName(file)} does not contain {old}, so nothing would be planted.");
        File.WriteAllText(file, text.Replace(old, replacement, StringComparison.Ordinal));
    }
}
