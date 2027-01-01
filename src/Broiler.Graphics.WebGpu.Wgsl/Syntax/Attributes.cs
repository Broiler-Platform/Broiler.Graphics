using System;
using Broiler.Graphics.WebGpu.Wgsl.Constants;

namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

internal enum AttributeKind
{
    /// <summary>There is no such attribute, and a problem says so.</summary>
    Unknown,
    Align,
    Binding,
    BlendSrc,
    Builtin,
    Compute,
    Const,
    Diagnostic,
    Fragment,
    Group,
    Id,
    Interpolate,
    Invariant,
    Location,
    MustUse,
    Size,
    SubgroupSize,
    Vertex,
    WorkgroupSize,
}

/// <summary><c>@location(0)</c> and the like.</summary>
/// <param name="arguments">
/// What is in its brackets. For <see cref="AttributeKind.Builtin"/> and <see cref="AttributeKind.Interpolate"/>, these are names that no declaration stands for.
/// </param>
/// <param name="filter">What <see cref="AttributeKind.Diagnostic"/> has instead of arguments.</param>
internal sealed class SyntaxAttribute(AttributeKind kind, Expression[] arguments, DiagnosticFilter? filter, int start, int end) : SyntaxNode(start, end)
{
    public AttributeKind Kind { get; } = kind;

    public Expression[] Arguments { get; } = arguments;

    public DiagnosticFilter? Filter { get; } = filter;

    /// <summary>The value of its first argument. It is null if this is no number, or if the number is a wrong one or not known yet.</summary>
    public long? GetNumber() => Arguments is [{ Value: ScalarConstant number }, ..] ? number.Integer : null;

    public static SyntaxAttribute? Find(SyntaxAttribute[] attributes, AttributeKind kind) => Array.Find(attributes, attribute => attribute.Kind == kind);
}

/// <summary>How bad a finding is. The worst comes last.</summary>
internal enum Severity
{
    Off,
    Info,
    Warning,
    Error,
}

/// <summary>Changes how bad the findings of one rule are: <c>diagnostic(off, derivative_uniformity)</c>.</summary>
internal sealed class DiagnosticFilter(Severity severity, string rule, int start, int end) : SyntaxNode(start, end)
{
    public Severity Severity { get; } = severity;

    /// <summary>The name of the rule. It may have a point in it.</summary>
    public string Rule { get; } = rule;
}
