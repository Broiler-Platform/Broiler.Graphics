using System;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Functions;

[Flags]
internal enum FunctionAttributes
{
    None = 0,

    /// <summary>If all its arguments are known when the module is created, so is its result.</summary>
    Const = 1 << 0,

    /// <summary>A call that does nothing with the result is a mistake.</summary>
    MustUse = 1 << 1,
}

/// <summary>A version of a built-in function or of a sign, as the specification lists them.</summary>
/// <param name="Text">How it is written there: <c>clamp(e: T, low: T, high: T) -> T</c>.</param>
/// <param name="Where">What it says about the variables in this text. This is empty if there are none.</param>
/// <param name="Overloads">The same in a form in which variables stand only for scalar types and sizes.</param>
/// <param name="Extension">What a module has to enable before it can use this.</param>
/// <param name="Constants">Which arguments have to be known when the module is created. The first one is 0. It is null if none has to.</param>
internal sealed record Signature(
    FunctionAttributes Attributes, string Text, string Where, Overload[] Overloads, Extensions Extension = Extensions.None, int[]? Constants = null)
{
    public override string ToString() => Where == "" ? Text : $"{Text}, where {Where}";
}

/// <param name="Variables">Which scalar types each variable can stand for. The first one is <see cref="Pattern.T1"/>.</param>
/// <param name="Result">What it returns, or null for nothing.</param>
/// <param name="Template">What a call gives in its template list. It is null for functions that have none.</param>
internal sealed record Overload(Scalars[] Variables, Pattern[] Parameters, Pattern? Result = null, Pattern? Template = null);
