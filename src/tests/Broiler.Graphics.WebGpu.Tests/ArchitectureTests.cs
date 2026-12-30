using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>
/// Holds the packages to the rules in docs/roadmap.webgpu.md: nobody's code but Broiler's, a core that knows no backend and no
/// script engine, and nothing of WebGPU in the packages that were here before it.
/// </summary>
internal static class ArchitectureTests
{
    private const string Core = "Broiler.Graphics.WebGpu";

    /// <summary>The packages of WebGPU and what each may reference. Whoever needs another name here is taking a decision.</summary>
    private static readonly Dictionary<string, Allowance> WebGpuPackages = new()
    {
        [Core + ".Wgsl"] = new(),
        [Core] = new(Core + ".Wgsl"),
        [Core + ".Vulkan"] = new(Core, "Broiler.Native.Vulkan") { IsBackend = true, BroughtIn = ["Broiler.Native"] },
        [Core + ".Direct3D12"] = new(Core, "Broiler.Native.Windows") { IsBackend = true, BroughtIn = ["Broiler.Native"] },
        [Core + ".Software"] = new(Core) { IsBackend = true },
        [Core + ".JSeal"] = new(Core, "Broiler.JSeal"),
        [Core + ".WasmImports"] = new(Core, "Broiler.VM.Profile.WebAssembly")
        {
            BroughtIn = ["Broiler.VM.Abstractions", "Broiler.VM.Binary", "Broiler.VM.Ubc"],
        },
    };

    /// <summary>What a backend may load. All of it belongs to the system or to the driver of the graphics card.</summary>
    private static readonly string[] SystemLibraries = ["libvulkan.so.1", "vulkan-1.dll", "d3d12.dll", "dxgi.dll", "d3d11.dll"];

    /// <param name="References">What the project file may reference.</param>
    private sealed record Allowance(params string[] References)
    {
        /// <summary>Whether it may contain unsafe code and load libraries of the system.</summary>
        public bool IsBackend { get; init; }

        /// <summary>What the packages among the references reference in turn.</summary>
        public string[] BroughtIn { get; init; } = [];
    }

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the packages keep to the rules", PackagesKeepToTheRules));

        void Plant(string violation, Action<RepositoryCopy> plant, params string[] expected) =>
            tests.Add(($"found when planted: {violation}", () => AssertFound(plant, expected)));

        Plant("a package that is not Broiler's",
            copy => copy.AddItem(Core + ".Vulkan", """<PackageReference Include="Silk.NET.Vulkan" />"""),
            $"{Core}.Vulkan references Silk.NET.Vulkan.");
        Plant("one that comes in through another package",
            copy => copy.AddResolved(Core + ".Vulkan", "Silk.NET.Core"),
            $"{Core}.Vulkan brings in Silk.NET.Core.");
        Plant("a loose assembly",
            copy => copy.AddItem(Core + ".Wgsl", """<Reference Include="Tint, Version=1.0.0.0"><HintPath>lib\Tint.dll</HintPath></Reference>"""),
            $"{Core}.Wgsl references Tint.");
        Plant("a core that knows a backend",
            copy => copy.AddItem(Core, $"""<ProjectReference Include="..\{Core}.Vulkan\{Core}.Vulkan.csproj" />"""),
            $"{Core} references {Core}.Vulkan.");
        Plant("a core that knows a script engine",
            copy => copy.AddItem(Core, """<PackageReference Include="Broiler.JSeal;Broiler.VM.Abstractions" />"""),
            $"{Core} references Broiler.JSeal.", $"{Core} references Broiler.VM.Abstractions.");
        Plant("a core that knows Broiler.Graphics",
            copy => copy.AddItem(Core, """<ProjectReference Include="..\Broiler.Graphics\Broiler.Graphics.csproj" />"""),
            $"{Core} references Broiler.Graphics.");
        Plant("a binding that knows an engine and not just JSeal",
            copy => copy.AddItem(Core + ".JSeal", """<PackageReference Include="Broiler.JSeal.BroilerJS" />"""),
            $"{Core}.JSeal references Broiler.JSeal.BroilerJS.");
        Plant("a backend that knows the VM",
            copy => copy.AddResolved(Core + ".Software", "Broiler.VM.Runtime"),
            $"{Core}.Software brings in Broiler.VM.Runtime.");

        // Every package from before, so that none is overlooked. The Windows one has a project file by another name.
        foreach (PackageFacts package in Repository.ReadPackages(Repository.FindRoot()).Where(static package => !IsPartOf(package.Name, Core)))
        {
            Plant($"WebGPU and JSeal in {package.Name}",
                copy =>
                {
                    copy.AddItem(package.Name, $"""<ProjectReference Include="..\{Core}\{Core}.csproj" />""");
                    copy.AddItem(package.Name, """<PackageReference Include="Broiler.JSeal" />""");
                },
                $"{package.Name} references {Core}.", $"{package.Name} references Broiler.JSeal.");
        }

        Plant("the VM that comes in through another package",
            copy => copy.AddResolved("Broiler.Graphics", "Broiler.VM.Runtime"),
            "Broiler.Graphics references Broiler.VM.Runtime.");
        Plant("unsafe code in the core",
            copy => copy.Replace(Core, "<AllowUnsafeBlocks>false<", "<AllowUnsafeBlocks>true<"),
            $"{Core} allows unsafe code.");
        Plant("a package that would be published",
            copy => copy.Replace(Core + ".JSeal", "<IsPackable>false</IsPackable>", ""),
            $"{Core}.JSeal would go out with the next release.");
        Plant("a package that is not in the solution",
            copy => copy.RemoveFromSolution(Core + ".Wgsl"),
            $"{Core}.Wgsl is not in the solution, so nothing builds it.");
        Plant("a package that this test has not heard of",
            copy => copy.AddPackage(Core + ".Metal"),
            $"{Core}.Metal is not in the table of this test.");

        tests.Add(("a backend may load what belongs to the system, and nothing else may be loaded", NativeLibrariesAreTheSystems));
        tests.Add(("compiled code gives away the libraries it loads and that it may be unsafe", CompiledCodeIsReadCorrectly));
    }

    private static void PackagesKeepToTheRules()
    {
        // The assemblies are here because this project references all of the packages.
        IEnumerable<AssemblyFacts> assemblies = WebGpuPackages.Keys
            .Select(static name => Repository.ReadAssembly(Path.Combine(AppContext.BaseDirectory, name + ".dll")));
        AssertViolations([], [.. Judge(Repository.ReadPackages(Repository.FindRoot())), .. assemblies.SelectMany(Judge)]);
    }

    private static void NativeLibrariesAreTheSystems()
    {
        AssertViolations([], Judge(new AssemblyFacts(Core + ".Vulkan", AllowsUnsafe: true, ["libvulkan.so.1", "vulkan-1.dll"])));
        AssertViolations([$"{Core}.Vulkan loads libdawn.so."], Judge(new AssemblyFacts(Core + ".Vulkan", AllowsUnsafe: true, ["libdawn.so", "libvulkan.so.1"])));
        AssertViolations([$"{Core} loads vulkan-1.dll.", $"{Core} was compiled with unsafe code allowed."],
            Judge(new AssemblyFacts(Core, AllowsUnsafe: true, ["vulkan-1.dll"])));
    }

    private static void CompiledCodeIsReadCorrectly()
    {
        AssemblyFacts facts = Repository.ReadAssembly(typeof(PlantedCode).Assembly.Location);
        AssertViolations([PlantedCode.Imported, PlantedCode.Loaded], facts.NativeLibraries.Where(static name => name.Contains("planted", StringComparison.Ordinal)));
        if (!facts.AllowsUnsafe)
            throw new InvalidOperationException("These tests are compiled with unsafe code allowed, and it was not seen.");
    }

    /// <summary>What this assembly holds only to be found. None of it is ever called.</summary>
    private static class PlantedCode
    {
        public const string Imported = "planted-import";
        public const string Loaded = "runtimes/any/libplanted.so.1";

        [DllImport(Imported)]
        public static extern void Import();

        public static bool Load() => NativeLibrary.TryLoad(Loaded, out _);
    }

    /// <summary>The rules that the packages break, in words.</summary>
    private static IEnumerable<string> Judge(IReadOnlyCollection<PackageFacts> packages)
    {
        foreach (string name in WebGpuPackages.Keys.Except(packages.Select(static package => package.Name)))
            yield return $"{name} has no project.";

        foreach (PackageFacts package in packages)
        {
            if (!IsPartOf(package.Name, Core))
            {
                foreach (string name in package.References.Union(package.Resolved ?? []).Where(static name => IsPartOf(name, Core) || IsScriptEngine(name)))
                    yield return $"{package.Name} references {name}.";
                continue;
            }

            if (!WebGpuPackages.TryGetValue(package.Name, out Allowance? allowance))
            {
                yield return $"{package.Name} is not in the table of this test.";
                continue;
            }

            foreach (string name in package.References.Except(allowance.References))
                yield return $"{package.Name} references {name}.";
            foreach (string name in (package.Resolved ?? []).Except(Reachable(package.Name)))
                yield return $"{package.Name} brings in {name}.";
            if (package.Resolved is null)
                yield return $"{package.Name} has not been restored, so what it brings in is unknown.";
            if (package.AllowsUnsafe && !allowance.IsBackend)
                yield return $"{package.Name} allows unsafe code.";
            if (package.IsPackable)
                yield return $"{package.Name} would go out with the next release.";
            if (!package.IsInSolution)
                yield return $"{package.Name} is not in the solution, so nothing builds it.";
        }
    }

    private static IEnumerable<string> Judge(AssemblyFacts assembly)
    {
        bool isBackend = WebGpuPackages[assembly.Name].IsBackend;
        foreach (string library in assembly.NativeLibraries.Except(isBackend ? SystemLibraries : [], StringComparer.OrdinalIgnoreCase))
            yield return $"{assembly.Name} loads {library}.";
        if (assembly.AllowsUnsafe && !isBackend)
            yield return $"{assembly.Name} was compiled with unsafe code allowed.";
    }

    /// <summary>Everything that the references of a package may lead to.</summary>
    private static IEnumerable<string> Reachable(string package) =>
        WebGpuPackages.TryGetValue(package, out Allowance? allowance)
            ? [.. allowance.References, .. allowance.BroughtIn, .. allowance.References.SelectMany(Reachable)]
            : [];

    private static bool IsScriptEngine(string name) =>
        IsPartOf(name, "Broiler.JSeal") || IsPartOf(name, "Broiler.JavaScript") || IsPartOf(name, "Broiler.VM");

    private static bool IsPartOf(string name, string family) =>
        name == family || name.StartsWith(family + ".", StringComparison.Ordinal);

    private static void AssertFound(Action<RepositoryCopy> plant, string[] expected)
    {
        using var copy = new RepositoryCopy(Repository.FindRoot());
        // What is wrong without the plant is for the first test to say, and not for every one of these.
        string[] before = [.. Judge(Repository.ReadPackages(copy.Root))];
        plant(copy);
        AssertViolations(expected, Judge(Repository.ReadPackages(copy.Root)).Except(before));
    }

    private static void AssertViolations(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        string[] wanted = [.. expected.Order(StringComparer.Ordinal)], found = [.. actual.Order(StringComparer.Ordinal)];
        if (!wanted.SequenceEqual(found))
            throw new InvalidOperationException($"expected {Show(wanted)}{Environment.NewLine}but found {Show(found)}");

        static string Show(string[] violations) =>
            violations.Length == 0 ? "nothing" : string.Concat(violations.Select(static violation => $"{Environment.NewLine}  {violation}"));
    }
}
