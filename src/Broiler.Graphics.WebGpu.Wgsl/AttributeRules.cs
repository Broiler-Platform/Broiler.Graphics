using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>What an attribute can stand on.</summary>
[Flags]
internal enum AttributePlaces
{
    None = 0,
    Function = 1,
    Parameter = 2,
    ReturnType = 4,
    Member = 8,
    Variable = 16,
    Override = 32,
    Statement = 64,
}

/// <summary>What there is to know about an attribute without looking at what it stands on.</summary>
/// <param name="Least">How many arguments it takes at least.</param>
/// <param name="Most">How many it takes at the most.</param>
internal sealed record AttributeRule(AttributeKind Kind, string Name, int Least, int Most, AttributePlaces Places)
{
    private const AttributePlaces Interface = AttributePlaces.Parameter | AttributePlaces.ReturnType | AttributePlaces.Member;

    private static readonly AttributeRule[] Rules =
    [
        new(AttributeKind.Align, "align", 1, 1, AttributePlaces.Member),
        new(AttributeKind.Binding, "binding", 1, 1, AttributePlaces.Variable),
        new(AttributeKind.BlendSrc, "blend_src", 1, 1, AttributePlaces.Member),
        new(AttributeKind.Builtin, "builtin", 1, 2, Interface),
        new(AttributeKind.Compute, "compute", 0, 0, AttributePlaces.Function),
        new(AttributeKind.Const, "const", 0, 0, AttributePlaces.None),
        new(AttributeKind.Diagnostic, "diagnostic", 0, 0, AttributePlaces.Function | AttributePlaces.Statement),
        new(AttributeKind.Fragment, "fragment", 0, 0, AttributePlaces.Function),
        new(AttributeKind.Group, "group", 1, 1, AttributePlaces.Variable),
        new(AttributeKind.Id, "id", 1, 1, AttributePlaces.Override),
        new(AttributeKind.Interpolate, "interpolate", 1, 2, Interface),
        new(AttributeKind.Invariant, "invariant", 0, 0, Interface),
        new(AttributeKind.Location, "location", 1, 1, Interface),
        new(AttributeKind.MustUse, "must_use", 0, 0, AttributePlaces.Function),
        new(AttributeKind.Size, "size", 1, 1, AttributePlaces.Member),
        new(AttributeKind.SubgroupSize, "subgroup_size", 1, 1, AttributePlaces.Function),
        new(AttributeKind.Vertex, "vertex", 0, 0, AttributePlaces.Function),
        new(AttributeKind.WorkgroupSize, "workgroup_size", 1, 3, AttributePlaces.Function),
    ];

    public static AttributeRule? Find(string name) => Array.Find(Rules, rule => rule.Name == name);

    public static AttributeRule? Find(AttributeKind kind) => Array.Find(Rules, rule => rule.Kind == kind);

    /// <summary>What it can stand on, in words.</summary>
    public string DescribePlaces()
    {
        var places = new List<string>();
        Add(AttributePlaces.Function, "functions");
        Add(AttributePlaces.Parameter, "parameters");
        Add(AttributePlaces.ReturnType, "return types");
        Add(AttributePlaces.Member, "members of structures");
        Add(AttributePlaces.Variable, "variables outside of functions");
        Add(AttributePlaces.Override, "override declarations");
        Add(AttributePlaces.Statement, "statements with blocks");
        return places.Count switch
        {
            0 => "built-in functions",
            1 => places[0],
            _ => $"{string.Join(", ", places[..^1])} and {places[^1]}",
        };

        void Add(AttributePlaces place, string text)
        {
            if ((Places & place) != 0)
                places.Add(text);
        }
    }
}
