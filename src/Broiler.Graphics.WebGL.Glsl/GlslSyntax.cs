using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// A piece of a shader's syntax tree. The parser makes the tree and puts in what the shader says. What
/// that means, the types of expressions and what names stand for, is added by <see cref="GlslChecker"/>.
/// </summary>
internal abstract class GlslNode(GlslPosition position)
{
    /// <summary>The place a message about this piece should lead to.</summary>
    public GlslPosition Position { get; } = position;
}

// ---- types -----------------------------------------------------------------------------------------

internal enum GlslPrecision : byte
{
    /// <summary>The shader does not say, so a default applies.</summary>
    None,
    Low,
    Medium,
    High,
}

/// <summary>A type as it is written: a built-in one, the name of a structure, or a structure itself.</summary>
/// <param name="keyword">The built-in type, <see cref="GlslTokenKind.Identifier"/> for a name, or
/// <see cref="GlslTokenKind.Struct"/>.</param>
/// <param name="name">Empty for a structure without a name.</param>
internal sealed class GlslTypeSyntax(GlslPosition position, GlslPrecision precision, GlslTokenKind keyword, string name, IReadOnlyList<GlslFieldSyntax>? fields = null)
    : GlslNode(position)
{
    public GlslPrecision Precision { get; } = precision;

    public GlslTokenKind Keyword { get; } = keyword;

    public bool IsBuiltIn => Keyword is not (GlslTokenKind.Identifier or GlslTokenKind.Struct);

    public string Name { get; } = name;

    /// <summary>The fields, if this defines a structure.</summary>
    public IReadOnlyList<GlslFieldSyntax>? Fields { get; } = fields;

    /// <summary>The brackets in <c>float[2] a, b;</c>, which make an array of every name that follows. Null without any.</summary>
    public GlslArraySyntax? Array { get; init; }

    // What the checker finds out.

    /// <summary>The type, with everything that is written here.</summary>
    public GlslType Type { get; set; }

    /// <summary>The precision that applies, whether it is written here or a default.</summary>
    public GlslPrecision ActualPrecision { get; set; }
}

/// <summary>What makes an array: <c>[4]</c>, or <c>[]</c> if the first value is to say how many elements there are.</summary>
/// <param name="size">Null for <c>[]</c>.</param>
internal sealed class GlslArraySyntax(GlslPosition position, GlslExpression? size) : GlslNode(position)
{
    public GlslExpression? Size { get; } = size;
}

/// <param name="qualifiers">What stands before the type of a uniform in a block. The fields of a structure cannot have any.</param>
/// <param name="array">Null if nothing like <c>[4]</c> follows the name.</param>
internal sealed class GlslFieldSyntax(GlslPosition position, GlslQualifiers qualifiers, GlslTypeSyntax type, string name, GlslArraySyntax? array) : GlslNode(position)
{
    public GlslQualifiers Qualifiers { get; } = qualifiers;

    public GlslTypeSyntax Type { get; } = type;

    public string Name { get; } = name;

    public GlslArraySyntax? Array { get; } = array;
}

// ---- qualifiers ------------------------------------------------------------------------------------

internal enum GlslStorage : byte
{
    None,
    Const,
    Attribute,
    Uniform,
    Varying,

    /// <summary>GLSL ES 3.00 has this and the next one in place of <c>attribute</c> and <c>varying</c>.</summary>
    In,
    Out,
}

/// <summary>How the values of the corners become the value of a pixel.</summary>
internal enum GlslInterpolation : byte
{
    /// <summary>The shader does not say. It means the same as <see cref="Smooth"/>.</summary>
    None,
    Smooth,

    /// <summary>Not at all. One of the corners gives its value to all pixels.</summary>
    Flat,
}

/// <summary>What stands before the precision and the type in a declaration.</summary>
internal sealed class GlslQualifiers(GlslPosition position, GlslStorage storage = GlslStorage.None) : GlslNode(position)
{
    public GlslStorage Storage { get; } = storage;

    public bool IsInvariant { get; init; }

    public GlslInterpolation Interpolation { get; init; }

    public bool IsCentroid { get; init; }

    /// <summary>What stands between the parentheses of <c>layout(…)</c>. Empty without it.</summary>
    public IReadOnlyList<GlslLayoutSyntax> Layout { get; init; } = [];

    public bool IsEmpty => this is { Storage: GlslStorage.None, IsInvariant: false, Interpolation: GlslInterpolation.None, IsCentroid: false, Layout.Count: 0 };
}

/// <summary>One thing that a layout says, such as <c>std140</c> or <c>location = 2</c>.</summary>
/// <param name="value">The number as it is written, or null if there is none.</param>
internal sealed class GlslLayoutSyntax(GlslPosition position, string name, string? value) : GlslNode(position)
{
    public string Name { get; } = name;

    public string? Value { get; } = value;
}

// ---- declarations ----------------------------------------------------------------------------------

internal abstract class GlslDeclaration(GlslPosition position) : GlslNode(position);

/// <summary><c>precision mediump float;</c></summary>
internal sealed class GlslPrecisionDeclaration(GlslPosition position, GlslTypeSyntax type) : GlslDeclaration(position)
{
    /// <summary>The type, with the precision that becomes its default.</summary>
    public GlslTypeSyntax Type { get; } = type;
}

/// <summary><c>invariant gl_Position, color;</c> for what exists already.</summary>
internal sealed class GlslInvariantDeclaration(GlslPosition position, IReadOnlyList<GlslNameExpression> names) : GlslDeclaration(position)
{
    public IReadOnlyList<GlslNameExpression> Names { get; } = names;
}

/// <summary><c>layout(std140) uniform;</c> for all blocks that follow.</summary>
internal sealed class GlslLayoutDeclaration(GlslQualifiers qualifiers) : GlslDeclaration(qualifiers.Position)
{
    public GlslQualifiers Qualifiers { get; } = qualifiers;
}

/// <summary>Uniforms that get their values together, from a buffer: <c>uniform Light { vec3 color; } lights[2];</c></summary>
/// <param name="name">What the page calls it.</param>
/// <param name="instance">What the shader calls it. Null if it uses the names of the uniforms alone.</param>
/// <param name="array">Null if this is a single block.</param>
internal sealed class GlslBlockDeclaration(
    GlslPosition position, GlslQualifiers qualifiers, string name, IReadOnlyList<GlslFieldSyntax> fields, GlslNameExpression? instance, GlslArraySyntax? array)
    : GlslDeclaration(position)
{
    public GlslQualifiers Qualifiers { get; } = qualifiers;

    public string Name { get; } = name;

    public IReadOnlyList<GlslFieldSyntax> Fields { get; } = fields;

    public GlslNameExpression? Instance { get; } = instance;

    public GlslArraySyntax? Array { get; } = array;
}

/// <summary>One or more variables of a type. Without any, it is there for the structure it defines.</summary>
internal sealed class GlslVariableDeclaration(GlslPosition position, GlslQualifiers qualifiers, GlslTypeSyntax type, IReadOnlyList<GlslVariableSyntax> variables)
    : GlslDeclaration(position)
{
    public GlslQualifiers Qualifiers { get; } = qualifiers;

    public GlslTypeSyntax Type { get; } = type;

    public IReadOnlyList<GlslVariableSyntax> Variables { get; } = variables;

    /// <summary>Whether a comma follows right after the type, as in <c>float, a;</c>.</summary>
    public bool StartsEmpty { get; init; }
}

internal sealed class GlslVariableSyntax(GlslPosition position, string name, GlslArraySyntax? array, GlslExpression? initializer) : GlslNode(position)
{
    public string Name { get; } = name;

    public GlslArraySyntax? Array { get; } = array;

    public GlslExpression? Initializer { get; } = initializer;

    /// <summary>What the checker made of it.</summary>
    public GlslVariable? Variable { get; set; }
}

/// <summary>A function, or with no body, the promise of one.</summary>
internal sealed class GlslFunctionDeclaration(
    GlslPosition position, GlslTypeSyntax returnType, string name, IReadOnlyList<GlslParameterSyntax> parameters, GlslBlock? body)
    : GlslDeclaration(position)
{
    public GlslTypeSyntax ReturnType { get; } = returnType;

    public string Name { get; } = name;

    public IReadOnlyList<GlslParameterSyntax> Parameters { get; } = parameters;

    public GlslBlock? Body { get; } = body;

    /// <summary>What the checker made of it.</summary>
    public GlslFunction? Function { get; set; }
}

internal enum GlslDirection : byte
{
    In,
    Out,
    InOut,
}

/// <param name="name">Null if the parameter has none.</param>
internal sealed class GlslParameterSyntax(
    GlslPosition position, bool isConst, GlslDirection direction, GlslTypeSyntax type, string? name, GlslArraySyntax? array)
    : GlslNode(position)
{
    public bool IsConst { get; } = isConst;

    public GlslDirection Direction { get; } = direction;

    public GlslTypeSyntax Type { get; } = type;

    public string? Name { get; } = name;

    public GlslArraySyntax? Array { get; } = array;

    /// <summary>What the checker made of it.</summary>
    public GlslVariable? Variable { get; set; }
}

// ---- statements ------------------------------------------------------------------------------------

internal abstract class GlslStatement(GlslPosition position) : GlslNode(position);

internal sealed class GlslBlock(GlslPosition position, IReadOnlyList<GlslStatement> statements) : GlslStatement(position)
{
    public IReadOnlyList<GlslStatement> Statements { get; } = statements;
}

/// <param name="expression">Null for a lone semicolon.</param>
/// <param name="declaration">
/// The other way to read <c>Light, a;</c>, if there is one. It is right if <c>Light</c> is a structure here, and
/// only the checker knows that.
/// </param>
internal sealed class GlslExpressionStatement(GlslPosition position, GlslExpression? expression, GlslVariableDeclaration? declaration = null) : GlslStatement(position)
{
    public GlslExpression? Expression { get; } = expression;

    public GlslVariableDeclaration? Declaration { get; } = declaration;

    /// <summary>Where the first name with <c>[]</c> after it has these brackets, if there is one. That makes sense only in a declaration.</summary>
    public GlslPosition? EmptyBrackets { get; init; }

    /// <summary>What the checker has decided.</summary>
    public bool IsDeclaration { get; set; }
}

internal sealed class GlslDeclarationStatement(GlslDeclaration declaration) : GlslStatement(declaration.Position)
{
    public GlslDeclaration Declaration { get; } = declaration;
}

internal sealed class GlslIfStatement(GlslPosition position, GlslExpression condition, GlslStatement then, GlslStatement? otherwise) : GlslStatement(position)
{
    public GlslExpression Condition { get; } = condition;

    public GlslStatement Then { get; } = then;

    public GlslStatement? Otherwise { get; } = otherwise;
}

/// <param name="body">The labels stand among its statements.</param>
internal sealed class GlslSwitchStatement(GlslPosition position, GlslExpression value, GlslBlock body) : GlslStatement(position)
{
    /// <summary>What the labels are compared with.</summary>
    public GlslExpression Value { get; } = value;

    public GlslBlock Body { get; } = body;
}

/// <param name="value">Null for <c>default</c>.</param>
internal sealed class GlslLabel(GlslPosition position, GlslExpression? value) : GlslStatement(position)
{
    public GlslExpression? Value { get; } = value;
}

/// <summary>What a loop checks: an expression, or a variable declared on the spot. Exactly one is set.</summary>
internal readonly record struct GlslCondition(GlslExpression? Expression, GlslVariableDeclaration? Variable);

/// <param name="body">What is repeated.</param>
internal abstract class GlslLoopStatement(GlslPosition position, GlslStatement body) : GlslStatement(position)
{
    public GlslStatement Body { get; } = body;

    /// <summary>
    /// The driver is not to know how many rounds this takes. It could repeat the body that often, and that
    /// would be too much (<see cref="GlslEstimator"/>).
    /// </summary>
    public bool HidesEnd { get; set; }
}

internal sealed class GlslForStatement(
    GlslPosition position, GlslStatement initializer, GlslCondition? condition, GlslExpression? step, GlslStatement body)
    : GlslLoopStatement(position, body)
{
    /// <summary>An expression statement, possibly empty, or a declaration.</summary>
    public GlslStatement Initializer { get; } = initializer;

    public GlslCondition? Condition { get; } = condition;

    public GlslExpression? Step { get; } = step;

    /// <summary>
    /// What the loop counts with, if it is clear from the start how often it repeats its body. In GLSL ES 1.00, every
    /// loop has such a counter.
    /// </summary>
    public GlslVariableSyntax? Counter { get; set; }
}

internal sealed class GlslWhileStatement(GlslPosition position, GlslCondition condition, GlslStatement body) : GlslLoopStatement(position, body)
{
    public GlslCondition Condition { get; } = condition;
}

internal sealed class GlslDoStatement(GlslPosition position, GlslStatement body, GlslExpression condition) : GlslLoopStatement(position, body)
{
    public GlslExpression Condition { get; } = condition;
}

/// <summary><c>break</c>, <c>continue</c>, <c>discard</c> or <c>return</c>.</summary>
/// <param name="value">What <c>return</c> gives back, if anything.</param>
internal sealed class GlslJumpStatement(GlslPosition position, GlslTokenKind kind, GlslExpression? value) : GlslStatement(position)
{
    public GlslTokenKind Kind { get; } = kind;

    public GlslExpression? Value { get; } = value;
}

// ---- expressions -----------------------------------------------------------------------------------

/// <summary>What the value of an expression is made from, apart from constants.</summary>
[Flags]
internal enum GlslSources : byte
{
    None = 0,

    /// <summary>The counter of a loop that is still running.</summary>
    LoopIndex = 1,

    /// <summary>Uniforms, and variables outside of functions. The initial value of such a variable may use them.</summary>
    Global = 2,

    /// <summary>Anything else, and everything that changes a variable on the way.</summary>
    Other = 4,
}

/// <param name="depth">Levels of the tree from here down, this one included.</param>
internal abstract class GlslExpression(GlslPosition position, int depth) : GlslNode(position)
{
    public int Depth { get; } = depth;

    // What the checker finds out.
    public GlslType Type { get; set; }

    /// <summary>The value, if this is a constant expression.</summary>
    public GlslConstant? Value { get; set; }

    public GlslSources Sources { get; set; }

    /// <summary>This reads an array, and the driver must not see which element is meant (<see cref="GlslArrayCopies"/>).</summary>
    public bool HidesIndex { get; set; }

    protected static int Above(GlslExpression child) => child.Depth + 1;

    protected static int Above(GlslExpression first, GlslExpression second) => Math.Max(first.Depth, second.Depth) + 1;

    protected static int Above(IReadOnlyList<GlslExpression> children)
    {
        int deepest = 0;
        foreach (GlslExpression child in children)
            deepest = Math.Max(deepest, child.Depth);
        return deepest + 1;
    }
}

/// <summary>A number, or <c>true</c> or <c>false</c>, as it is written.</summary>
internal sealed class GlslLiteral(GlslPosition position, GlslTokenKind kind, string text) : GlslExpression(position, 1)
{
    public GlslTokenKind Kind { get; } = kind;

    public string Text { get; } = text;
}

internal sealed class GlslNameExpression(GlslPosition position, string name) : GlslExpression(position, 1)
{
    public string Name { get; } = name;

    /// <summary>What the checker found under this name.</summary>
    public GlslVariable? Variable { get; set; }
}

/// <summary>A call of a function, or the making of a value from its parts: <c>f(a, b)</c>, <c>vec2(a, b)</c>, <c>float[2](a, b)</c>.</summary>
/// <param name="callee">The built-in type, or <see cref="GlslTokenKind.Identifier"/> for a function or a structure.</param>
/// <param name="array">What follows the name, if this makes an array.</param>
internal sealed class GlslCallExpression(GlslPosition position, GlslTokenKind callee, string name, GlslArraySyntax? array, IReadOnlyList<GlslExpression> arguments)
    : GlslExpression(position, Math.Max(Above(arguments), (array?.Size?.Depth ?? 0) + 1))
{
    public GlslTokenKind Callee { get; } = callee;

    public string Name { get; } = name;

    public GlslArraySyntax? Array { get; } = array;

    public IReadOnlyList<GlslExpression> Arguments { get; } = arguments;

    // What the checker finds out.

    /// <summary>The function of the shader that is called. Null if it is one of the language.</summary>
    public GlslFunction? Function { get; set; }

    /// <summary>This makes a value from its parts and calls no function.</summary>
    public bool IsConstructor { get; set; }

    /// <summary>A function of the language that writes to one of its arguments, as <c>modf</c> does.</summary>
    public bool HasOutput { get; set; }
}

internal sealed class GlslIndexExpression(GlslPosition position, GlslExpression operand, GlslExpression index) : GlslExpression(position, Above(operand, index))
{
    public GlslExpression Operand { get; } = operand;

    public GlslExpression Index { get; } = index;
}

/// <summary>A field of a structure, or some components of a vector.</summary>
internal sealed class GlslFieldExpression(GlslPosition position, GlslExpression operand, string field) : GlslExpression(position, Above(operand))
{
    public GlslExpression Operand { get; } = operand;

    public string Field { get; } = field;
}

/// <summary>How many elements an array has: <c>a.length()</c>.</summary>
internal sealed class GlslLengthExpression(GlslPosition position, GlslExpression operand) : GlslExpression(position, Above(operand))
{
    public GlslExpression Operand { get; } = operand;
}

/// <param name="isPostfix">The sign stands after its operand, as only <c>++</c> and <c>--</c> can.</param>
internal sealed class GlslUnaryExpression(GlslPosition position, GlslTokenKind sign, bool isPostfix, GlslExpression operand)
    : GlslExpression(position, Above(operand))
{
    public GlslTokenKind Sign { get; } = sign;

    public bool IsPostfix { get; } = isPostfix;

    public GlslExpression Operand { get; } = operand;
}

/// <summary>Two operands with a sign between them. Assignments are among these.</summary>
internal sealed class GlslBinaryExpression(GlslPosition position, GlslTokenKind sign, GlslExpression left, GlslExpression right)
    : GlslExpression(position, Above(left, right))
{
    public GlslTokenKind Sign { get; } = sign;

    public GlslExpression Left { get; } = left;

    public GlslExpression Right { get; } = right;
}

internal sealed class GlslConditionalExpression(GlslPosition position, GlslExpression condition, GlslExpression whenTrue, GlslExpression whenFalse)
    : GlslExpression(position, Math.Max(Above(condition), Above(whenTrue, whenFalse)))
{
    public GlslExpression Condition { get; } = condition;

    public GlslExpression WhenTrue { get; } = whenTrue;

    public GlslExpression WhenFalse { get; } = whenFalse;
}

/// <summary>Expressions with commas between them. The last one is the value.</summary>
internal sealed class GlslSequenceExpression(GlslPosition position, IReadOnlyList<GlslExpression> items) : GlslExpression(position, Above(items))
{
    /// <summary><c>[(1, 2)]</c> can be the size of an array, and <c>[1, 2]</c> cannot.</summary>
    public bool IsInParentheses { get; set; }

    public IReadOnlyList<GlslExpression> Items { get; } = items;
}
