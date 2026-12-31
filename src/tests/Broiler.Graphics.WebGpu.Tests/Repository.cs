using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Xml.Linq;
using Broiler.Graphics.Tests.Shared;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What the files of a package say about it, before anything of it runs.</summary>
/// <param name="Name">The name of its folder under <c>src/</c>, which is also that of the package.</param>
/// <param name="References">What its project file references: projects, packages and loose assemblies.</param>
/// <param name="Resolved">Everything the last restore brought in for it, by whatever way. Null if it was not restored. The build
/// tools of the SDK are left out, with all that they bring along.</param>
internal sealed record PackageFacts(string Name, bool IsInSolution, bool IsPackable, bool AllowsUnsafe,
    IReadOnlyList<string> References, IReadOnlyList<string>? Resolved);

/// <summary>What a compiled assembly shows.</summary>
/// <param name="AllowsUnsafe">Whether it was compiled with unsafe code allowed.</param>
/// <param name="LoadsLibraries">Whether it uses <see cref="NativeLibrary"/>, by which code loads a native library itself.</param>
/// <param name="ImportsFrom">The native libraries whose functions it declares.</param>
internal sealed record AssemblyFacts(string Name, bool AllowsUnsafe, bool LoadsLibraries, IReadOnlyList<string> ImportsFrom);

/// <summary>Reads what the architecture test judges.</summary>
internal static class Repository
{
    /// <summary>The ends of names that eng/Broiler.Packaging.props keeps out of releases by itself.</summary>
    private static readonly string[] NamesThatStayHere = [".Tests", ".Demo"];

    /// <summary>The packages: one folder each, directly under <c>src/</c>. Tests and demos are a level deeper.</summary>
    public static List<PackageFacts> ReadPackages(string root)
    {
        HashSet<string> solution = [.. XDocument.Load(Path.Combine(root, RepositoryRoot.Solution)).Descendants("Project")
            .Select(static project => project.Attribute("Path")!.Value.Replace('\\', '/'))];

        var packages = new List<PackageFacts>();
        foreach (string folder in Directory.EnumerateDirectories(Path.Combine(root, "src")).Order(StringComparer.Ordinal))
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.csproj"))
            {
                XElement project = XDocument.Load(file).Root!;
                packages.Add(new PackageFacts(
                    Path.GetFileName(folder),
                    IsInSolution: solution.Contains($"src/{Path.GetFileName(folder)}/{Path.GetFileName(file)}"),
                    // eng/Broiler.Packaging.props publishes every library that does not say no.
                    IsPackable: IsOn(project, "IsPackable", byDefault: true),
                    AllowsUnsafe: IsOn(project, "AllowUnsafeBlocks", byDefault: false),
                    ReadReferences(project),
                    ReadResolved(Path.Combine(folder, "obj", "project.assets.json"))));
            }
        }

        return packages;
    }

    /// <summary>The names of tests, demos and what these need, if a release would take them for packages.</summary>
    public static IEnumerable<string> FindOthersThatWouldBePublished(string root) =>
        EnumerateOthers(root)
            .Where(static project => IsOn(XDocument.Load(project).Root!, "IsPackable", byDefault: !NamesThatStayHere.Any(Path.GetFileNameWithoutExtension(project).EndsWith)))
            .Select(static project => Path.GetFileNameWithoutExtension(project));

    /// <summary>The project files of tests, demos and what these need.</summary>
    public static IEnumerable<string> EnumerateOthers(string root) =>
        ((string[])["tests", "demos"])
            .SelectMany(folder => Directory.EnumerateDirectories(Path.Combine(root, "src", folder)))
            .SelectMany(static folder => Directory.EnumerateFiles(folder, "*.csproj"))
            .Order(StringComparer.Ordinal);

    /// <summary>Whether a property is anything but false. An expression counts as on, because what it comes to is not known here.</summary>
    private static bool IsOn(XElement project, string property, bool byDefault) =>
        project.Descendants(property).LastOrDefault() is { } value
            ? !value.Value.Trim().Equals("false", StringComparison.OrdinalIgnoreCase)
            : byDefault;

    private static List<string> ReadReferences(XElement project)
    {
        var references = new List<string>();
        foreach (XElement item in project.Descendants())
        {
            string kind = item.Name.LocalName;
            if (kind is not ("ProjectReference" or "PackageReference" or "Reference" or "FrameworkReference"))
                continue;

            foreach (string include in (item.Attribute("Include")?.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                // A project goes by its folder, as its package does. A loose assembly may give a version behind a comma.
                references.Add(kind == "ProjectReference"
                    ? Path.GetFileName(Path.GetDirectoryName(include.Replace('\\', '/')) ?? "")
                    : include.Split(',')[0]);
            }
        }

        return references;
    }

    private static List<string>? ReadResolved(string file)
    {
        if (!File.Exists(file))
            return null;

        using JsonDocument assets = JsonDocument.Parse(File.ReadAllBytes(file));

        // The SDK adds build tools of its own, such as the analyzer for trimming. It marks them, and keeps them out of packages.
        var tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty framework in assets.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject())
        {
            if (!framework.Value.TryGetProperty("dependencies", out JsonElement dependencies))
                continue;

            foreach (JsonProperty dependency in dependencies.EnumerateObject())
            {
                if (dependency.Value.TryGetProperty("autoReferenced", out JsonElement added) && added.GetBoolean() &&
                    dependency.Value.TryGetProperty("suppressParent", out JsonElement kept) && kept.GetString() == "All")
                {
                    tools.Add(dependency.Name);
                }
            }
        }

        // What the package references itself, and from there on what each of these does.
        var open = new Stack<string>(assets.RootElement.GetProperty("projectFileDependencyGroups").EnumerateObject()
            .SelectMany(static group => group.Value.EnumerateArray())
            .Select(static reference => reference.GetString()!.Split(' ')[0])
            .Where(name => !tools.Contains(name)));
        ILookup<string, string> references = assets.RootElement.GetProperty("targets").EnumerateObject()
            .SelectMany(static target => target.Value.EnumerateObject())
            .Where(static library => library.Value.TryGetProperty("dependencies", out _))
            .SelectMany(static library => library.Value.GetProperty("dependencies").EnumerateObject(),
                static (library, reference) => (Name: library.Name.Split('/')[0], Reference: reference.Name))
            .ToLookup(static pair => pair.Name, static pair => pair.Reference, StringComparer.OrdinalIgnoreCase);
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (open.TryPop(out string? name))
        {
            if (!resolved.Add(name))
                continue;
            foreach (string reference in references[name])
                open.Push(reference);
        }

        return [.. resolved];
    }

    public static AssemblyFacts ReadAssembly(string path)
    {
        using var file = new PEReader(File.OpenRead(path));
        MetadataReader metadata = file.GetMetadataReader();
        HashSet<string> types = [.. metadata.TypeReferences.Select(type => metadata.GetString(metadata.GetTypeReference(type).Name))];

        return new AssemblyFacts(
            metadata.GetString(metadata.GetAssemblyDefinition().Name),
            // The compiler marks a module with this attribute as soon as unsafe code is allowed in it, used or not.
            AllowsUnsafe: types.Contains(nameof(UnverifiableCodeAttribute)),
            LoadsLibraries: types.Contains(nameof(NativeLibrary)),
            // An assembly refers to another module only to import from it.
            ImportsFrom: [.. Enumerable.Range(1, metadata.GetTableRowCount(TableIndex.ModuleRef))
                .Select(row => metadata.GetString(metadata.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name))]);
    }
}
