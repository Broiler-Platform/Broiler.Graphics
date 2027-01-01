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
    Layout,
    Invariant,
    Smooth,
    Flat,
    Centroid,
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
    Switch,
    Case,
    Default,
    Break,
    Continue,
    Return,
    Discard,
    True,
    False,
    Struct,

    // Built-in types, from void to the last sampler. Those before the first sampler can be made from others.
    Void,
    Float,
    Int,
    UInt,
    Bool,
    Vec2,
    Vec3,
    Vec4,
    IVec2,
    IVec3,
    IVec4,
    UVec2,
    UVec3,
    UVec4,
    BVec2,
    BVec3,
    BVec4,
    Mat2,
    Mat2x3,
    Mat2x4,
    Mat3x2,
    Mat3,
    Mat3x4,
    Mat4x2,
    Mat4x3,
    Mat4,
    Sampler2D,
    SamplerCube,
    Sampler3D,
    Sampler2DArray,
    Sampler2DShadow,
    SamplerCubeShadow,
    Sampler2DArrayShadow,
    ISampler2D,
    ISamplerCube,
    ISampler3D,
    ISampler2DArray,
    USampler2D,
    USamplerCube,
    USampler3D,
    USampler2DArray,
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

    public bool IsBuiltInType => Kind is >= GlslTokenKind.Void and <= GlslTokenKind.USampler2DArray;

    /// <summary>A type whose values can be made from others, as in <c>vec2(x, y)</c>.</summary>
    public bool IsConstructor => Kind is >= GlslTokenKind.Float and < GlslTokenKind.Sampler2D;

    public bool IsPrecision => Kind is GlslTokenKind.Lowp or GlslTokenKind.Mediump or GlslTokenKind.Highp;

    /// <summary>A word that can stand before a type in a declaration.</summary>
    public bool IsQualifier => Kind is >= GlslTokenKind.Attribute and <= GlslTokenKind.Highp;

    public bool IsNamed(string text) => Kind == GlslTokenKind.Identifier && Text == text;
}

/// <summary>The words of both versions of the language (GLSL ES 1.00, 3.7 and 3.8; GLSL ES 3.00, 3.8), and how operators are written.</summary>
internal static class GlslWords
{
    private static readonly FrozenDictionary<string, GlslTokenKind> Es100 = BuildEs100();
    private static readonly FrozenDictionary<string, GlslTokenKind> Es300 = BuildEs300();

    /// <summary>
    /// Says what a name is. Words that only GLSL ES 3.00 knows, such as <c>uint</c> or <c>layout</c>,
    /// are ordinary names in GLSL ES 1.00, and there are shaders that use them.
    /// </summary>
    public static GlslTokenKind KindOf(string name, GlslVersion version) =>
        (version == GlslVersion.Es300 ? Es300 : Es100).GetValueOrDefault(name, GlslTokenKind.Identifier);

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

    /// <summary>The words that mean something in both versions.</summary>
    private static Dictionary<string, GlslTokenKind> CommonWords() => new(StringComparer.Ordinal)
    {
        ["const"] = GlslTokenKind.Const,
        ["uniform"] = GlslTokenKind.Uniform,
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

    /// <summary>The words that both versions keep for later.</summary>
    private static string[] CommonReserved =>
    [
        "asm", "class", "union", "enum", "typedef", "template", "this", "goto",
        "inline", "noinline", "volatile", "public", "static", "extern", "external", "interface",
        "long", "short", "double", "half", "fixed", "unsigned", "superp", "input", "output",
        "hvec2", "hvec3", "hvec4", "dvec2", "dvec3", "dvec4", "fvec2", "fvec3", "fvec4",
        "sampler1D", "sampler1DShadow", "sampler2DRect", "sampler3DRect", "sampler2DRectShadow",
        "sizeof", "cast", "namespace", "using",
    ];

    private static FrozenDictionary<string, GlslTokenKind> BuildEs100()
    {
        Dictionary<string, GlslTokenKind> words = CommonWords();
        words.Add("attribute", GlslTokenKind.Attribute);
        words.Add("varying", GlslTokenKind.Varying);
        return Finish(words, ["packed", "switch", "default", "flat", "sampler3D", "sampler2DShadow"]);
    }

    private static FrozenDictionary<string, GlslTokenKind> BuildEs300()
    {
        Dictionary<string, GlslTokenKind> words = CommonWords();
        foreach ((string word, GlslTokenKind kind) in (ReadOnlySpan<(string, GlslTokenKind)>)
                 [
                     ("layout", GlslTokenKind.Layout), ("smooth", GlslTokenKind.Smooth), ("flat", GlslTokenKind.Flat), ("centroid", GlslTokenKind.Centroid),
                     ("switch", GlslTokenKind.Switch), ("case", GlslTokenKind.Case), ("default", GlslTokenKind.Default),
                     ("uint", GlslTokenKind.UInt), ("uvec2", GlslTokenKind.UVec2), ("uvec3", GlslTokenKind.UVec3), ("uvec4", GlslTokenKind.UVec4),
                     ("mat2x2", GlslTokenKind.Mat2), ("mat2x3", GlslTokenKind.Mat2x3), ("mat2x4", GlslTokenKind.Mat2x4),
                     ("mat3x2", GlslTokenKind.Mat3x2), ("mat3x3", GlslTokenKind.Mat3), ("mat3x4", GlslTokenKind.Mat3x4),
                     ("mat4x2", GlslTokenKind.Mat4x2), ("mat4x3", GlslTokenKind.Mat4x3), ("mat4x4", GlslTokenKind.Mat4),
                     ("sampler3D", GlslTokenKind.Sampler3D), ("sampler2DArray", GlslTokenKind.Sampler2DArray),
                     ("sampler2DShadow", GlslTokenKind.Sampler2DShadow), ("samplerCubeShadow", GlslTokenKind.SamplerCubeShadow),
                     ("sampler2DArrayShadow", GlslTokenKind.Sampler2DArrayShadow),
                     ("isampler2D", GlslTokenKind.ISampler2D), ("isamplerCube", GlslTokenKind.ISamplerCube),
                     ("isampler3D", GlslTokenKind.ISampler3D), ("isampler2DArray", GlslTokenKind.ISampler2DArray),
                     ("usampler2D", GlslTokenKind.USampler2D), ("usamplerCube", GlslTokenKind.USamplerCube),
                     ("usampler3D", GlslTokenKind.USampler3D), ("usampler2DArray", GlslTokenKind.USampler2DArray),
                 ])
        {
            words.Add(word, kind);
        }

        return Finish(words,
        [
            "attribute", "varying", "coherent", "restrict", "readonly", "writeonly", "resource", "atomic_uint", "noperspective",
            "patch", "sample", "subroutine", "common", "partition", "active", "filter",
            "image1D", "image2D", "image3D", "imageCube", "iimage1D", "iimage2D", "iimage3D", "iimageCube",
            "uimage1D", "uimage2D", "uimage3D", "uimageCube", "image1DArray", "image2DArray",
            "iimage1DArray", "iimage2DArray", "uimage1DArray", "uimage2DArray", "imageBuffer", "iimageBuffer", "uimageBuffer",
            "sampler1DArray", "sampler1DArrayShadow", "isampler1D", "isampler1DArray", "usampler1D", "usampler1DArray",
            "isampler2DRect", "usampler2DRect", "samplerBuffer", "isamplerBuffer", "usamplerBuffer",
            "sampler2DMS", "isampler2DMS", "usampler2DMS", "sampler2DMSArray", "isampler2DMSArray", "usampler2DMSArray",

            // These stood in earlier revisions. Browsers and the conformance suite still refuse them.
            "image1DShadow", "image2DShadow", "image1DArrayShadow", "image2DArrayShadow",
        ]);
    }

    private static FrozenDictionary<string, GlslTokenKind> Finish(Dictionary<string, GlslTokenKind> words, ReadOnlySpan<string> reserved)
    {
        foreach (string word in CommonReserved)
            words.Add(word, GlslTokenKind.ReservedWord);
        foreach (string word in reserved)
            words.Add(word, GlslTokenKind.ReservedWord);
        return words.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
