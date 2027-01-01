using System.Collections.Generic;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Finds out where pointers, places in memory, textures and samplers come from. In the end, this is a variable, or a parameter of the function. Constants only stand for
/// what they are made of.
/// </summary>
internal sealed class OriginFinder
{
    // Where each constant comes from that somebody has asked for. They can be made of each other in a very long chain.
    private readonly Dictionary<Declaration, Declaration?> _known = [];

    /// <returns>The variable or parameter, or null if there is none because something is wrong with the expression.</returns>
    public Declaration? Find(Expression expression)
    {
        List<Declaration>? chain = null;
        Declaration? origin = FindName(expression);
        while (origin is VariableDeclaration { Kind: VariableKind.Let, Initializer: { } initial })
        {
            if (_known.TryGetValue(origin, out Declaration? known))
            {
                origin = known;
                break;
            }

            (chain ??= []).Add(origin);
            origin = FindName(initial);
        }

        foreach (Declaration constant in chain ?? [])
            _known.Add(constant, origin);
        return origin;
    }

    /// <summary>Finds what stands at the very beginning of an expression.</summary>
    private static Declaration? FindName(Expression expression)
    {
        while (expression is not NameExpression)
        {
            // A view of a buffer has the pointer to this as its first argument. No other call gives a pointer, a texture or a sampler.
            if (expression.GetParts() is not [var first, ..])
                return null;
            expression = first;
        }

        return ((NameExpression)expression).Declaration;
    }
}
