using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What the files of a package say about it, before anything of it runs.</summary>
/// <param name="Name">The name of its folder under <c>src/</c>, which is also that of the package.</param>
/// <param name="References">What its project file references: projects, packages and loose assemblies.</param>
/// <param name="Resolved">Everything the last restore brought in for it, by whatever way. Null if it was not restored.</param>
internal sealed record PackageFacts(string Name, bool IsInSolution, bool IsPackable, bool AllowsUnsafe,
    IReadOnlyList<string> References, IReadOnlyList<string>? Resolved);

/// <summary>What a compiled assembly shows.</summary>
/// <param name="AllowsUnsafe">Whether it was compiled with unsafe code allowed.</param>
/// <param name="NativeLibraries">The native libraries it names, to import from them or to load them itself.</param>
internal sealed record AssemblyFacts(string Name, bool AllowsUnsafe, IReadOnlyList<string> NativeLibraries);

/// <summary>Reads what the architecture test judges.</summary>
internal static partial class Repository
{
    private const string Solution = "Broiler.Graphics.slnx";

    /// <summary>The checkout these tests were built in.</summary>
    public static string FindRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, Solution)))
                return folder.FullName;
        }

        throw new DirectoryNotFoundException($"There is no {Solution} above {AppContext.BaseDirectory}.");
    }

    /// <summary>The packages: one folder each, directly under <c>src/</c>. Tests and demos are a level deeper.</summary>
    public static List<PackageFacts> ReadPackages(string root)
    {
        HashSet<string> solution = [.. XDocument.Load(Path.Combine(root, Solution)).Descendants("Project")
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
        var tools = new HashSet<string>();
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

        return [.. assets.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(static library => library.Name.Split('/')[0])
            .Where(name => !tools.Contains(name))];
    }

    public static AssemblyFacts ReadAssembly(string path)
    {
        using var file = new PEReader(File.OpenRead(path));
        MetadataReader metadata = file.GetMetadataReader();
        var libraries = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        // An imported function names its library in the metadata.
        for (int row = 1; row <= metadata.GetTableRowCount(TableIndex.ModuleRef); row++)
            libraries.Add(metadata.GetString(metadata.GetModuleReference(MetadataTokens.ModuleReferenceHandle(row)).Name));

        // Code that loads a library itself has the name in a string.
        if (metadata.GetHeapSize(HeapIndex.UserString) > 1)
        {
            for (UserStringHandle text = MetadataTokens.UserStringHandle(1); !text.IsNil; text = metadata.GetNextHandle(text))
            {
                string value = metadata.GetUserString(text);
                if (NativeLibraryName().IsMatch(value))
                    libraries.Add(value);
            }
        }

        // The compiler marks a module like this as soon as unsafe code is allowed in it, used or not.
        bool allowsUnsafe = metadata.GetModuleDefinition().GetCustomAttributes()
            .Select(attribute => metadata.GetCustomAttribute(attribute).Constructor)
            .Where(static constructor => constructor.Kind == HandleKind.MemberReference)
            .Select(constructor => metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent)
            .Where(static type => type.Kind == HandleKind.TypeReference)
            .Any(type => metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)type).Name) == nameof(UnverifiableCodeAttribute));

        return new AssemblyFacts(metadata.GetString(metadata.GetAssemblyDefinition().Name), allowsUnsafe, [.. libraries]);
    }

    [GeneratedRegex(@"^\S+(\.dll|\.dylib|\.so(\.\d+)*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NativeLibraryName();
}
