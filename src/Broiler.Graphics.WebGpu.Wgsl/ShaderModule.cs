using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>A shader module that has been read and checked. It never changes, so several threads can use it at the same time.</summary>
public sealed class ShaderModule
{
    /// <param name="syntax">The module as a tree. It is null if its source does not fit the grammar.</param>
    /// <param name="order">Everything that it declares, behind all that it needs. It is null if there is no such order, or no tree.</param>
    private ShaderModule(string source, Extensions extensions, IReadOnlyList<Problem> problems, Module? syntax, Declaration[]? order)
    {
        Source = source;
        Extensions = extensions;
        Problems = problems;
        IsValid = problems.All(problem => problem.Severity != Severity.Error);
        Syntax = syntax;
        Order = order ?? [];
        EntryPoints = IsValid ? [.. syntax!.Declarations.OfType<FunctionDeclaration>().Where(function => function.IsEntryPoint).Select(function => new ShaderEntryPoint(this, function))] : [];
    }

    public string Source { get; }

    /// <summary>What is wrong with it, and what is worth a warning. If there is very much of that, this is only a part of it.</summary>
    public IReadOnlyList<Problem> Problems { get; }

    /// <summary>Whether a pipeline can use it. It can, unless one of its problems is an error.</summary>
    public bool IsValid { get; }

    /// <summary>The functions with which a stage of a pipeline can begin, in the order of the source. If the module is not valid, there are none.</summary>
    public IReadOnlyList<ShaderEntryPoint> EntryPoints { get; }

    /// <summary>Tells in which line of the source something is, and where in this line. Both count from 1, and the second one counts UTF-16 units, as the API does.</summary>
    /// <param name="position">Where it is, in UTF-16 units from the beginning of the source.</param>
    public (int Line, int Column) FindPlace(int position) => SourceLines.Find(Source, position);

    /// <summary>What it may enable.</summary>
    internal Extensions Extensions { get; }

    internal Module? Syntax { get; }

    internal Declaration[] Order { get; }

    /// <summary>Reads a module, and checks it.</summary>
    /// <param name="features">The features that the device has, by the names of the API, such as <c>shader-f16</c>. A module can enable only what belongs to one of them.</param>
    public static ShaderModule Read(string source, IEnumerable<string> features)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(features);
        HashSet<string> names = [.. features];
        return Read(source, ExtensionTable.All.Where(extension => names.Contains(extension.Feature)).Aggregate(Extensions.None, (all, extension) => all | extension.Extension));
    }

    internal static ShaderModule Read(string source, Extensions extensions)
    {
        var problems = new ProblemList();
        Module? module = Parser.Read(source, extensions, problems);
        Declaration[]? order = module is null ? null : NameResolver.Resolve(source, module, problems);
        if (order is not null)
        {
            TypeChecker.Check(module!, order, problems);
            FlowChecker.Check(module!, problems);
            PointerChecker.Check(order, problems);
            InterfaceChecker.Check(module!, problems);
            StageChecker.Check(order, problems);
            UniformityChecker.Check(module!, order, source, problems);
        }

        return new ShaderModule(source, extensions, problems.Problems, module, order);
    }
}
