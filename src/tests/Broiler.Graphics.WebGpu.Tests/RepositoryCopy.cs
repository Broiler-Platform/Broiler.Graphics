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

        foreach (string project in Repository.EnumerateOthers(original))
            Copy(project);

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

    /// <summary>Has the restore of a package bring in one more, because something that it references does.</summary>
    /// <param name="through">What brings it in.</param>
    public void AddResolved(string package, string through, string name) => EditAssets(package, assets =>
    {
        JsonObject target = assets["targets"]!.AsObject().First().Value!.AsObject();
        JsonObject library = target.First(library => library.Key.StartsWith(through + "/", StringComparison.Ordinal)).Value!.AsObject();
        if (library["dependencies"] is not JsonObject dependencies)
            library["dependencies"] = dependencies = [];
        dependencies[name] = "1.0.0";
        target[$"{name}/1.0.0"] = new JsonObject { ["type"] = "package" };
    });

    /// <summary>Has the SDK add a build tool to a package, as it does for NativeAOT, and that tool bring in another package.</summary>
    public void AddTool(string package, string tool, string name) => EditAssets(package, assets =>
    {
        JsonObject target = assets["targets"]!.AsObject().First().Value!.AsObject();
        target[$"{tool}/1.0.0"] = new JsonObject { ["type"] = "package", ["dependencies"] = new JsonObject { [name] = "1.0.0" } };
        target[$"{name}/1.0.0"] = new JsonObject { ["type"] = "package" };
        assets["projectFileDependencyGroups"]!.AsObject().First().Value!.AsArray().Add($"{tool} >= 1.0.0");
        JsonObject framework = assets["project"]!["frameworks"]!.AsObject().First().Value!.AsObject();
        if (framework["dependencies"] is not JsonObject dependencies)
            framework["dependencies"] = dependencies = [];
        dependencies[tool] = new JsonObject { ["suppressParent"] = "All", ["target"] = "Package", ["version"] = "[1.0.0, )", ["autoReferenced"] = true };
    });

    private void EditAssets(string package, Action<JsonNode> edit)
    {
        string file = Path.Combine(Root, "src", package, "obj", "project.assets.json");
        JsonNode assets = JsonNode.Parse(File.ReadAllText(file))!;
        edit(assets);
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
