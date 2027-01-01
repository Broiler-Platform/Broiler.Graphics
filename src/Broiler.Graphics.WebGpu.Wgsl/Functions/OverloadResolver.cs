using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Functions;

/// <summary>The version of a function that fits a call best.</summary>
/// <param name="Parameters">The types that the arguments become.</param>
/// <param name="Result">What the call returns, or null for nothing.</param>
internal sealed record Choice(Signature Signature, WgslType[] Parameters, WgslType? Result);

/// <summary>Chooses between the versions of a function, by the rules of the specification for that.</summary>
internal static class OverloadResolver
{
    /// <param name="template">The type in the template list of the call, or null if it has none.</param>
    /// <param name="possible">The scalar types that are possible here. Without the abstract ones, each number gets a type of its own.</param>
    /// <returns>The one whose conversions cost the least, or null if none fits.</returns>
    public static Choice? Choose(Signature[] signatures, WgslType? template, WgslType[] arguments, Scalars possible)
    {
        Choice? best = null;
        int[] bestRanks = [];
        foreach (Signature signature in signatures)
        {
            foreach (Overload overload in signature.Overloads)
            {
                if (Fit(overload, template, arguments, possible) is not { } bindings)
                    continue;

                // The variables are known only after all arguments. Only types without an own one change then.
                var parameters = new WgslType[arguments.Length];
                var ranks = new int[arguments.Length];
                for (int i = 0; i < arguments.Length; i++)
                {
                    parameters[i] = arguments[i].IsAbstract ? overload.Parameters[i].Make(bindings) : arguments[i];
                    ranks[i] = Conversion.FindRank(arguments[i].Scalar, parameters[i].Scalar)!.Value;
                }

                if (best is null || IsBetter(ranks, bestRanks))
                    (best, bestRanks) = (new Choice(signature, parameters, overload.Result?.Make(bindings)), ranks);
            }
        }

        return best;
    }

    /// <returns>What the variables of an overload stand for with these arguments, or null if it does not fit them.</returns>
    private static Bindings? Fit(Overload overload, WgslType? template, WgslType[] arguments, Scalars possible)
    {
        if (overload.Parameters.Length != arguments.Length || (overload.Template is null) != (template is null))
            return null;
        var bindings = new Bindings(overload.Variables, possible);
        if (template is not null && !overload.Template!.Fits(template, bindings))
            return null;
        for (int i = 0; i < arguments.Length; i++)
        {
            if (!overload.Parameters[i].Fits(arguments[i], bindings))
                return null;
        }

        return bindings;
    }

    /// <summary>Whether no conversion costs more than before, and at least one costs less.</summary>
    private static bool IsBetter(int[] ranks, int[] others)
    {
        bool isBetter = false;
        for (int i = 0; i < ranks.Length; i++)
        {
            if (ranks[i] > others[i])
                return false;
            isBetter |= ranks[i] < others[i];
        }

        return isBetter;
    }

    /// <summary>Finds the versions that fit best of those that do not fit.</summary>
    public static IEnumerable<Signature> FindClosest(Signature[] signatures, WgslType? template, WgslType[] arguments, Scalars possible)
    {
        const int most = 3;
        return signatures.GroupBy(signature => signature.Overloads.Max(Rate)).MaxBy(group => group.Key)!.Take(most);

        // For each argument that would fit by itself, it gets a point, and it loses one for each that is missing or too much.
        int Rate(Overload overload) => overload.Parameters.Zip(arguments).Count(pair => pair.First.Fits(pair.Second, new Bindings(overload.Variables, possible)))
            - Math.Abs(overload.Parameters.Length - arguments.Length) - ((overload.Template is null) == (template is null) ? 0 : arguments.Length + 1);
    }
}
