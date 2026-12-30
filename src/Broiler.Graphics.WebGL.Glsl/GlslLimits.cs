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
    /// <summary>What a page gets unless a host asks for something else.</summary>
    public static GlslLimits Default { get; } = new();

    /// <summary>Characters in the source. The largest shader of the conformance suite has 1.3 million.</summary>
    public int SourceLength { get; init; } = 1 << 22;

    /// <summary>
    /// Characters in one name or number. WebGL 1 fixes this at 256: longer ones have to be refused,
    /// and shorter ones have to be accepted (WebGL 1.0, 6.20).
    /// </summary>
    public int TokenLength { get; init; } = 256;

    /// <summary>Tokens left when all macros are replaced.</summary>
    public int Tokens { get; init; } = 1 << 19;

    /// <summary>
    /// Tokens looked at while macros are replaced, those that end up nowhere included. Without this
    /// limit, thirty lines of the form <c>#define B A A</c> would ask for a billion tokens.
    /// </summary>
    public int ExpansionSteps { get; init; } = 1 << 22;

    /// <summary>
    /// How deep blocks, statements, parentheses, operators and macro arguments may nest, and how deep
    /// the resulting tree may be. Whatever walks the tree later can then recurse without looking.
    /// Browsers draw the line at the same number.
    /// </summary>
    public int Nesting { get; init; } = 256;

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
