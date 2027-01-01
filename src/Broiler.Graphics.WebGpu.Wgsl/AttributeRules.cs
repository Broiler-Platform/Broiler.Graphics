using System;
using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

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

/// <summary>The values that the arguments of an attribute can have. These are whole numbers.</summary>
/// <param name="Latest">When they have to be known.</param>
internal sealed record AttributeValues(long Least, long Most = uint.MaxValue, bool IsPowerOfTwo = false, Phase Latest = Phase.Module);

/// <summary>What there is to know about an attribute without looking at what it stands on.</summary>
/// <param name="Least">How many arguments it takes at least.</param>
/// <param name="Most">How many it takes at the most.</param>
/// <param name="Values">What these can be. It is null if the attribute takes names or nothing.</param>
/// <param name="Extension">What a module has to enable before it can use this.</param>
internal sealed record AttributeRule(AttributeKind Kind, string Name, int Least, int Most, AttributePlaces Places, AttributeValues? Values = null, Extensions Extension = Extensions.None)
{
    private const AttributePlaces Interface = AttributePlaces.Parameter | AttributePlaces.ReturnType | AttributePlaces.Member;

    private static readonly AttributeRule[] Rules =
    [
        new(AttributeKind.Align, "align", 1, 1, AttributePlaces.Member, new(1, IsPowerOfTwo: true)),
        new(AttributeKind.Binding, "binding", 1, 1, AttributePlaces.Variable, new(0)),
        new(AttributeKind.BlendSrc, "blend_src", 1, 1, AttributePlaces.Member, new(0, 1), Extensions.DualSourceBlending),
        new(AttributeKind.Builtin, "builtin", 1, 2, Interface),
        new(AttributeKind.Compute, "compute", 0, 0, AttributePlaces.Function),
        new(AttributeKind.Const, "const", 0, 0, AttributePlaces.None),
        new(AttributeKind.Diagnostic, "diagnostic", 0, 0, AttributePlaces.Function | AttributePlaces.Statement),
        new(AttributeKind.Fragment, "fragment", 0, 0, AttributePlaces.Function),
        new(AttributeKind.Group, "group", 1, 1, AttributePlaces.Variable, new(0)),
        new(AttributeKind.Id, "id", 1, 1, AttributePlaces.Override, new(0, ushort.MaxValue)),
        new(AttributeKind.Interpolate, "interpolate", 1, 2, Interface),
        new(AttributeKind.Invariant, "invariant", 0, 0, Interface),
        new(AttributeKind.Location, "location", 1, 1, Interface, new(0)),
        new(AttributeKind.MustUse, "must_use", 0, 0, AttributePlaces.Function),
        new(AttributeKind.Size, "size", 1, 1, AttributePlaces.Member, new(1)),
        new(AttributeKind.SubgroupSize, "subgroup_size", 1, 1, AttributePlaces.Function, new(1, IsPowerOfTwo: true, Latest: Phase.Pipeline), Extensions.SubgroupSizeControl),
        new(AttributeKind.Vertex, "vertex", 0, 0, AttributePlaces.Function),
        new(AttributeKind.WorkgroupSize, "workgroup_size", 1, 3, AttributePlaces.Function, new(1, Latest: Phase.Pipeline)),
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
