using System;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// How much a shader may ask of the front end. Shaders come from pages nobody vetted, and a few lines
/// of macros can describe more text than there is memory. Every loop and every recursion here
/// therefore runs against one of these numbers, and going over one is an ordinary error message.
/// </summary>
internal sealed record GlslLimits
{
    /// <summary>What a page gets in WebGL 1.</summary>
    public static GlslLimits Default { get; } = new();

    /// <summary>What a page gets in WebGL 2.</summary>
    public static GlslLimits WebGL2 { get; } = new() { TokenLength = 1024 };

    /// <summary>Characters in the source. The largest shader of the conformance suite has 1.3 million.</summary>
    public int SourceLength { get; init; } = 1 << 22;

    /// <summary>
    /// Characters in one name or number. WebGL 1 fixes this at 256: longer ones have to be refused,
    /// and shorter ones have to be accepted (WebGL 1.0, 6.20). In WebGL 2 it is 1,024 (WebGL 2.0, 5.3.1).
    /// </summary>
    public int TokenLength { get; init; } = 256;

    /// <summary>
    /// Tokens left when all macros are replaced. A million of them take less than 200 MB and a second. A page of the
    /// conformance suite makes its shaders longer until they take half a second to compile, and needs nearly as many.
    /// </summary>
    public int Tokens { get; init; } = 1 << 20;

    /// <summary>
    /// Tokens looked at while macros are replaced, those that end up nowhere included. Without this
    /// limit, thirty lines of the form <c>#define B A A</c> would ask for a billion tokens.
    /// </summary>
    public int ExpansionSteps { get; init; } = 1 << 22;

    /// <summary>
    /// How deep blocks, statements, parentheses, operators, macro arguments and calls of functions may
    /// nest, and how deep the resulting tree may be. Whatever walks the tree later can then recurse
    /// without looking. Browsers draw the line at the same number.
    /// </summary>
    public int Nesting { get; init; } = 256;

    /// <summary>Parameters of one function. This and the next number are the same as in browsers.</summary>
    public int Parameters { get; init; } = 255;

    /// <summary>Fields of one structure.</summary>
    public int Fields { get; init; } = (1 << 14) - 1;

    /// <summary>
    /// Numbers calculated while the shader is read. A structure of structures of structures can hold
    /// billions of them, and a shader can then compare two such values.
    /// </summary>
    public long ConstantComponents { get; init; } = 1 << 24;

    /// <summary>
    /// Numbers in one variable that is no uniform. Every running copy of the shader has its own, and
    /// there can be thousands. Browsers allow four times as many, but their driver has a process of its
    /// own. Mesa needs half a minute for an array of that size. Among 8,458 shaders of the conformance
    /// suite and of five engines, the largest variable has 128.
    /// </summary>
    public long VariableComponents { get; init; } = 1 << 12;

    /// <summary>Numbers in all such variables together. Among the same shaders, the most is 1,311.</summary>
    public long PrivateComponents { get; init; } = 1 << 14;

    /// <summary>
    /// How much work a shader may be for the driver (<see cref="GlslEstimator"/>). Among the same shaders, the
    /// largest comes to an eighth of this, and heavy demos that march rays through noise to about half. Mesa's
    /// software driver can need a few minutes for the worst that is still allowed. Without a limit, a shader
    /// of twenty lines would use up all memory.
    /// </summary>
    public long DriverWork { get; init; } = 1 << 20;

    /// <summary>
    /// Up to this much for all rounds together, a driver may repeat the body of a loop. This is more than
    /// Mesa ever repeats of an ordinary shader. For longer loops, the writer hides where they end.
    /// </summary>
    public long Repetition { get; init; } = 1 << 15;

    /// <summary>Numbers in one uniform. How many of them the driver can take is checked when a program is linked.</summary>
    public long UniformComponents { get; init; } = 1 << 29;

    /// <summary>
    /// Characters that the driver gets. Every variable starts with a value, and a structure can need
    /// dozens of numbers for that, so a short shader can become a long one.
    /// </summary>
    public int OutputLength { get; init; } = 1 << 24;

    /// <summary>Messages kept per shader.</summary>
    public int Diagnostics { get; init; } = 100;

    /// <summary>
    /// Whether something that calls itself may go down to level <paramref name="depth"/>. The number
    /// is far below what a normal thread can take. The look at the stack is for a host that calls with
    /// little of it left, because running out of stack would end the whole process.
    /// </summary>
    public bool AllowsDepth(int depth) => depth <= Nesting && RuntimeHelpers.TryEnsureSufficientExecutionStack();
}

/// <summary>
/// Ends the work on a shader after an error that leaves nothing sensible to go on with. The message
/// has been recorded by then, and the entry points of this assembly catch it.
/// </summary>
internal sealed class GlslStopException : Exception;
