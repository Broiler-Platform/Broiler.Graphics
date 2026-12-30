using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>What a token is. The scanner tells names from numbers and signs; the preprocessor then
/// sorts names into keywords, reserved words and identifiers.</summary>
internal enum GlslTokenKind : byte
{
    EndOfFile,
    EndOfLine,
    InvalidCharacter,
    InvalidNumber,
    Identifier,
    IntegerLiteral,
    FloatLiteral,

    // Signs.
    Hash,
    LeftParenthesis,
    RightParenthesis,
    LeftBracket,
    RightBracket,
    LeftBrace,
    RightBrace,
    Dot,
    Comma,
    Colon,
    Semicolon,
    Question,
    Plus,
    Minus,
    Star,
    Slash,
    Percent,
    Not,
    Tilde,
    Less,
    Greater,
    And,
    Or,
    Xor,
    Increment,
    Decrement,
    ShiftLeft,
    ShiftRight,
    LessOrEqual,
    GreaterOrEqual,
    EqualTo,
    NotEqualTo,
    LogicalAnd,
    LogicalOr,
    LogicalXor,

    // Assignments, from the plain one to the last compound one.
    Assign,
    AddAssign,
    SubtractAssign,
    MultiplyAssign,
    DivideAssign,
    RemainderAssign,
    ShiftLeftAssign,
    ShiftRightAssign,
    AndAssign,
    OrAssign,
    XorAssign,

    // Words. A reserved word is one that the language keeps for later and nobody may use.
    ReservedWord,
    Attribute,
    Const,
    Uniform,
    Varying,
    Invariant,
    In,
    Out,
    InOut,
    Lowp,
    Mediump,
    Highp,
    Precision,
    If,
    Else,
    For,
    While,
    Do,
    Break,
    Continue,
    Return,
    Discard,
    True,
    False,
    Struct,

    // Built-in types, from void to the last sampler.
    Void,
    Float,
    Int,
    Bool,
    Vec2,
    Vec3,
    Vec4,
    IVec2,
    IVec3,
    IVec4,
    BVec2,
    BVec3,
    BVec4,
    Mat2,
    Mat3,
    Mat4,
    Sampler2D,
    SamplerCube,
}

/// <summary>One token.</summary>
/// <param name="Text">As it stands in the shader. For the end of a line or of the text, a description.</param>
/// <param name="StartsLine">Nothing but space precedes it on its line, so a <c>#</c> starts a directive.</param>
/// <param name="FollowsSpace">Space or a comment precedes it. Two definitions of a macro are the same
/// only if they agree in this too.</param>
/// <param name="IsFinal">The token names a macro that was being replaced when the token came up. It
/// stays as it is from then on, which is what keeps a macro from replacing itself for ever.</param>
internal readonly record struct GlslToken(
    GlslTokenKind Kind,
    string Text,
    GlslPosition Position,
    bool StartsLine = false,
    bool FollowsSpace = false,
    bool IsFinal = false)
{
    public bool EndsLine => Kind is GlslTokenKind.EndOfLine or GlslTokenKind.EndOfFile;

    public bool IsAssignment => Kind is >= GlslTokenKind.Assign and <= GlslTokenKind.XorAssign;

    public bool IsBuiltInType => Kind is >= GlslTokenKind.Void and <= GlslTokenKind.SamplerCube;

    /// <summary>A word that can stand before a type in a declaration.</summary>
    public bool IsQualifier => Kind is >= GlslTokenKind.Attribute and <= GlslTokenKind.Highp;

    public bool IsNamed(string text) => Kind == GlslTokenKind.Identifier && Text == text;
}

/// <summary>The words of GLSL ES 1.00 (specification, 3.7 and 3.8), and how its operators are written.</summary>
internal static class GlslWords
{
    private static readonly FrozenDictionary<string, GlslTokenKind> Kinds = Build();

    /// <summary>
    /// Says what a name is. Words that only GLSL ES 3.00 knows, such as <c>uint</c> or <c>layout</c>,
    /// are ordinary names in a WebGL 1 shader, and there are shaders that use them.
    /// </summary>
    public static GlslTokenKind KindOf(string name) => Kinds.GetValueOrDefault(name, GlslTokenKind.Identifier);

    /// <summary>How a precision is written. Empty if there is none.</summary>
    public static string TextOf(GlslPrecision precision) => precision switch
    {
        GlslPrecision.Low => "lowp",
        GlslPrecision.Medium => "mediump",
        GlslPrecision.High => "highp",
        _ => "",
    };

    /// <summary>How an operator is written.</summary>
    public static string SignOf(GlslTokenKind kind) => kind switch
    {
        GlslTokenKind.Plus => "+",
        GlslTokenKind.Minus => "-",
        GlslTokenKind.Star => "*",
        GlslTokenKind.Slash => "/",
        GlslTokenKind.Percent => "%",
        GlslTokenKind.Not => "!",
        GlslTokenKind.Tilde => "~",
        GlslTokenKind.Less => "<",
        GlslTokenKind.Greater => ">",
        GlslTokenKind.And => "&",
        GlslTokenKind.Or => "|",
        GlslTokenKind.Xor => "^",
        GlslTokenKind.Increment => "++",
        GlslTokenKind.Decrement => "--",
        GlslTokenKind.ShiftLeft => "<<",
        GlslTokenKind.ShiftRight => ">>",
        GlslTokenKind.LessOrEqual => "<=",
        GlslTokenKind.GreaterOrEqual => ">=",
        GlslTokenKind.EqualTo => "==",
        GlslTokenKind.NotEqualTo => "!=",
        GlslTokenKind.LogicalAnd => "&&",
        GlslTokenKind.LogicalOr => "||",
        GlslTokenKind.LogicalXor => "^^",
        GlslTokenKind.Assign => "=",
        GlslTokenKind.AddAssign => "+=",
        GlslTokenKind.SubtractAssign => "-=",
        GlslTokenKind.MultiplyAssign => "*=",
        GlslTokenKind.DivideAssign => "/=",
        GlslTokenKind.RemainderAssign => "%=",
        GlslTokenKind.ShiftLeftAssign => "<<=",
        GlslTokenKind.ShiftRightAssign => ">>=",
        GlslTokenKind.AndAssign => "&=",
        GlslTokenKind.OrAssign => "|=",
        GlslTokenKind.XorAssign => "^=",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This is not an operator."),
    };

    private static FrozenDictionary<string, GlslTokenKind> Build()
    {
        var kinds = new Dictionary<string, GlslTokenKind>(StringComparer.Ordinal)
        {
            ["attribute"] = GlslTokenKind.Attribute,
            ["const"] = GlslTokenKind.Const,
            ["uniform"] = GlslTokenKind.Uniform,
            ["varying"] = GlslTokenKind.Varying,
            ["invariant"] = GlslTokenKind.Invariant,
            ["in"] = GlslTokenKind.In,
            ["out"] = GlslTokenKind.Out,
            ["inout"] = GlslTokenKind.InOut,
            ["lowp"] = GlslTokenKind.Lowp,
            ["mediump"] = GlslTokenKind.Mediump,
            ["highp"] = GlslTokenKind.Highp,
            ["precision"] = GlslTokenKind.Precision,
            ["if"] = GlslTokenKind.If,
            ["else"] = GlslTokenKind.Else,
            ["for"] = GlslTokenKind.For,
            ["while"] = GlslTokenKind.While,
            ["do"] = GlslTokenKind.Do,
            ["break"] = GlslTokenKind.Break,
            ["continue"] = GlslTokenKind.Continue,
            ["return"] = GlslTokenKind.Return,
            ["discard"] = GlslTokenKind.Discard,
            ["true"] = GlslTokenKind.True,
            ["false"] = GlslTokenKind.False,
            ["struct"] = GlslTokenKind.Struct,
            ["void"] = GlslTokenKind.Void,
            ["float"] = GlslTokenKind.Float,
            ["int"] = GlslTokenKind.Int,
            ["bool"] = GlslTokenKind.Bool,
            ["vec2"] = GlslTokenKind.Vec2,
            ["vec3"] = GlslTokenKind.Vec3,
            ["vec4"] = GlslTokenKind.Vec4,
            ["ivec2"] = GlslTokenKind.IVec2,
            ["ivec3"] = GlslTokenKind.IVec3,
            ["ivec4"] = GlslTokenKind.IVec4,
            ["bvec2"] = GlslTokenKind.BVec2,
            ["bvec3"] = GlslTokenKind.BVec3,
            ["bvec4"] = GlslTokenKind.BVec4,
            ["mat2"] = GlslTokenKind.Mat2,
            ["mat3"] = GlslTokenKind.Mat3,
            ["mat4"] = GlslTokenKind.Mat4,
            ["sampler2D"] = GlslTokenKind.Sampler2D,
            ["samplerCube"] = GlslTokenKind.SamplerCube,
        };

        string[] reserved =
        [
            "asm", "class", "union", "enum", "typedef", "template", "this", "packed", "goto", "switch", "default",
            "inline", "noinline", "volatile", "public", "static", "extern", "external", "interface", "flat",
            "long", "short", "double", "half", "fixed", "unsigned", "superp", "input", "output",
            "hvec2", "hvec3", "hvec4", "dvec2", "dvec3", "dvec4", "fvec2", "fvec3", "fvec4",
            "sampler1D", "sampler3D", "sampler1DShadow", "sampler2DShadow",
            "sampler2DRect", "sampler3DRect", "sampler2DRectShadow", "sizeof", "cast", "namespace", "using",
        ];
        foreach (string word in reserved)
            kinds.Add(word, GlslTokenKind.ReservedWord);

        return kinds.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
