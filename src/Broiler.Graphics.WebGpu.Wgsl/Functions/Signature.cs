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
/// <param name="Limits">Which values its arguments can have. It is null if they can have any.</param>
/// <param name="Stages">The stages in which a shader can use it.</param>
/// <param name="Rule">The rule that says that invocations have to call it together.</param>
/// <param name="Uniformity">Which invocations get the same from it if they give it the same arguments. What it reads from memory is not counted here.</param>
/// <param name="SameArgument">Which argument has to be the same for all that call it together. The first one is 0.</param>
internal sealed record Signature(
    FunctionAttributes Attributes, string Text, string Where, Overload[] Overloads, Extensions Extension = Extensions.None, Limit[]? Limits = null,
    ShaderStages Stages = ShaderStages.All, TriggeringRule Rule = TriggeringRule.None, Uniformity Uniformity = Uniformity.All, int? SameArgument = null)
{
    public override string ToString() => Where == "" ? Text : $"{Text}, where {Where}";
}

/// <summary>Which values an argument can have. If it is a vector, this is about each component.</summary>
/// <param name="Argument">Which argument this is. The first one is 0.</param>
/// <param name="IsConstant">Whether it has to be known when the module is created. Otherwise, only one that is known is checked then.</param>
internal readonly record struct Limit(int Argument, long Least, long Most, bool IsConstant = false);

/// <param name="Variables">Which scalar types each variable can stand for. The first one is <see cref="Pattern.T1"/>.</param>
/// <param name="Result">What it returns, or null for nothing.</param>
/// <param name="Template">What a call gives in its template list. It is null for functions that have none.</param>
internal sealed record Overload(Scalars[] Variables, Pattern[] Parameters, Pattern? Result = null, Pattern? Template = null);
