using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Changes shaders at random (roadmap M4-11). The same random numbers always make the same changes, so
/// whatever they lead to can be repeated.
/// </summary>
internal static class ShaderChanges
{
    private static readonly string[] Pieces =
    [
        "(", ")", "[", "]", "{", "}", ",", ";", ".", "?", ":", "=", "==", "+", "-", "*", "/", "%", "!", "<", "<<", ">", "&", "&&", "|", "||", "^", "^^", "~", "++", "--",
        "#", "\n", "\r", "\\\n", "\\", "/*", "*/", "//", " ", "\t", "\0", "@", "\"", "é", "\ud800", "0", "1.", "0x", "08", "1e", "1u", ".5f", "4294967296", "-2147483648",
        "\n#define A A B\n", "\n#define B A A\n", "\n#define F(x) x F(x)\n", "\n#define G(x, y) F(x) y\n", "\n#undef A\n", "\n#if A\n", "\n#if 1\n", "\n#if 0\n", "\n#ifdef A\n",
        "\n#elif B\n", "\n#else\n", "\n#endif\n", "\n#line 7\n", "\n#line -1 2\n", "\n#error a\n", "\n#pragma STDGL invariant(all)\n", "\n#extension all : warn\n", "\n#version 100\n", " defined ", " __LINE__ ",
        " A ", " B ", " F(", " G(1, ", " if (", " else ", " for (;;) ", " while (", " do ", " return ", " struct ", " struct S { ", " const ", " uniform ", " varying ", " invariant ", " highp ", " precision ",
        " void ", " float ", " vec4 ", " vec4(", " mat2 ", " sampler2D ", " true ", " a ", " gl_FragColor ", " switch ", " in ", " out ",
        " for (int i = 0; i < 3; i++) ", " float a = 1.; ", " const int B = 2; ", " struct S { float a[2]; vec4 b; } s; ", " s ", " S(", ".xyzw", ".a[1]", "[i]", "[2]", " uniform S t; ", " a = a * 2.; ", " float f(float a) { return a; } ", " f(a) ", " vec2(1, 2.) ", " true ? ", " mat3(1.) ",
    ];

    private static readonly string[] Types = ["float", "int", "bool", "vec2", "vec3", "vec4", "ivec2", "ivec3", "ivec4", "bvec2", "bvec3", "bvec4", "mat2", "mat3", "mat4", "sampler2D", "samplerCube", "void"];
    private static readonly string[] Qualifiers = ["const", "attribute", "uniform", "varying", "in", "out", "inout", "lowp", "mediump", "highp", "invariant", "", "const in"];
    private static readonly string[] Literals = ["0", "1", "2", "3", "4", "0.", "1.", ".5", "2.0", "true", "false", "-1", "10", "1e3", "100"];
    private static readonly string[] Operators = ["+", "-", "*", "/", "<", ">", "<=", ">=", "==", "!=", "&&", "||", "^^", "=", "+=", "-=", "*=", "/=", ",", "?"];
    private static readonly string[] Fields = ["x", "y", "z", "w", "xy", "xyz", "rgb", "a", "xx", "stp", "xg", "near", "xyzw", "q"];

    private static readonly string[] Functions =
    [
        "sin", "pow", "max", "clamp", "mix", "length", "dot", "cross", "normalize", "lessThan", "equal", "any", "not", "texture2D", "textureCube", "texture2DLod", "texture2DProj", "matrixCompMult", "mod", "fract", "step", "abs",
        "vec2", "vec3", "vec4", "float", "int", "bool", "ivec2", "bvec3", "mat2", "mat3", "dFdx", "S", "main",
    ];

    private static readonly string[] Names = ["gl_FragColor", "gl_Position", "gl_FragCoord", "gl_FragData", "gl_PointSize", "gl_MaxDrawBuffers", "gl_DepthRange", "gl_FrontFacing", "gl_PointCoord", "u", "f", "i", "b", "v2", "v3", "v4", "x", "undefined_name"];

    private static readonly string[] Statements =
    [
        "for (int q=0;q<3;q++) {", "}", "{", "if (true) {", "return;", "discard;", "break;", "continue;", "float q;", "int q=1;", "const float q=1.;", "return 1.;", "while(true){", "else {", "struct S { float a; };", "precision highp float;", "q++;", "vec4 q=vec4(1.);",
    ];

    // The same lists for GLSL ES 3.00.
    private static readonly string[] PiecesOfEs300 =
    [
        .. Pieces, "\n#version 300 es\n", "\n#version 300 es\n", " uint ", " 3u ", " 4294967295u ", " 08u ", " case 1: ", " case i: ", " default: ", " switch (1) { ", " layout(location = 1) ", " layout(std140) uniform B { float b; vec2 c[2]; } d; ",
        " layout(row_major) uniform; ", " uniform C { mat2x3 m; ", " flat ", " centroid ", " smooth ", " in vec4 ", " out vec4 ", " uvec3(", " mat2x3 ", " sampler3D ", " isampler2DArray ", " float[2](1., 2.) ", " float[](1) ", " int[2] ", "[]", ".length()",
        " texture(", " textureOffset(", " <<= ", " %= ", " >> ", " b ", " d.b ", " d.c[i] ", " d[1] ", " gl_FragDepth ", " gl_VertexID ", " attribute ", " while (i < 3) ", " do i++; while (i < 3); ",
    ];

    private static readonly string[] TypesOfEs300 =
    [
        .. Types, "uint", "uvec2", "uvec3", "uvec4", "mat2x2", "mat2x3", "mat2x4", "mat3x2", "mat3x4", "mat4x2", "mat4x3", "sampler3D", "sampler2DShadow", "sampler2DArray", "isampler2D", "usamplerCube", "float[2]", "int[]", "vec2[3]",
    ];

    private static readonly string[] QualifiersOfEs300 =
    [
        .. Qualifiers.Except(["attribute", "varying"]), "flat", "smooth", "centroid", "flat in", "centroid out", "smooth centroid in", "layout(location = 0)", "layout(location = 3) out", "layout(std140)", "layout(row_major)", "invariant out", "attribute",
    ];

    private static readonly string[] LiteralsOfEs300 = [.. Literals, "0u", "1u", "3u", "0xFu", "2147483648", "4294967295u", "-1u", "31"];
    private static readonly string[] OperatorsOfEs300 = [.. Operators, "%", "&", "|", "^", "<<", ">>", "%=", "&=", "|=", "^=", "<<=", ">>="];
    private static readonly string[] FieldsOfEs300 = [.. Fields, "length()", "xyyx", "zw"];

    private static readonly string[] FunctionsOfEs300 =
    [
        .. Functions.Except(["texture2D", "textureCube", "texture2DLod", "texture2DProj"]), "texture", "textureLod", "textureProj", "textureGrad", "textureOffset", "texelFetch", "texelFetchOffset", "textureSize", "textureProjLodOffset", "transpose", "inverse",
        "determinant", "outerProduct", "trunc", "round", "roundEven", "modf", "isnan", "floatBitsToInt", "uintBitsToFloat", "packHalf2x16", "unpackSnorm2x16", "dFdy", "fwidth", "sinh", "uint", "uvec2", "uvec4", "mat2x3", "mat4x2", "float[2]", "vec2[]",
    ];

    private static readonly string[] NamesOfEs300 =
    [
        .. Names.Except(["gl_FragColor", "gl_FragData"]), "gl_FragColor", "gl_VertexID", "gl_InstanceID", "gl_FragDepth", "gl_MaxVertexOutputVectors", "gl_MinProgramTexelOffset", "ui", "iv2", "uv3", "m2", "a",
    ];

    private static readonly string[] StatementsOfEs300 =
    [
        .. Statements, "switch (1) {", "case 0:", "case 1u:", "default:", "do {", "} while (true);", "while (q < 3) {", "uint q=1u;", "float[2] q=float[2](1.,2.);", "float q[]=float[](1.);", "q<<=1;", "for (;;) {", "layout(std140) uniform QB { float qb; };", "int q; q.length();",
    ];

    /// <summary>Changes characters anywhere, so the result seldom makes sense.</summary>
    /// <param name="others">Shaders to take pieces from.</param>
    public static string Damage(string source, IReadOnlyList<string> others, Random random, bool isEs300 = false)
    {
        string[] pieces = isEs300 ? PiecesOfEs300 : Pieces;
        var text = new StringBuilder(source);
        for (int changes = random.Next(1, 5); changes > 0; changes--)
        {
            int at = random.Next(text.Length + 1);
            int length = Math.Min(random.Next(1, 20), text.Length - at);
            switch (random.Next(5))
            {
                case 0:
                    text.Remove(at, length);
                    break;
                case 1:
                    text.Insert(at, pieces[random.Next(pieces.Length)]);
                    break;
                case 2:
                    text.Insert(at, text.ToString(at, length), random.Next(1, 4));
                    break;
                case 3:
                    string other = others[random.Next(others.Count)];
                    int from = random.Next(other.Length + 1);
                    text.Insert(at, other.AsSpan(from, Math.Min(random.Next(1, 80), other.Length - from)));
                    break;
                default:
                    if (length > 0)
                        text[at] = (char)random.Next(1, random.Next(10) == 0 ? 0x10000 : 128);
                    break;
            }
        }

        return text.ToString();
    }

    /// <summary>Puts a shader together from pieces that seldom fit.</summary>
    public static string Pile(Random random, bool isEs300 = false)
    {
        string[] pieces = isEs300 ? PiecesOfEs300 : Pieces;
        var text = new StringBuilder(isEs300 && random.Next(5) > 0 ? "#version 300 es\n" : "");
        text.Append(random.Next(2) == 0 ? "void main() { " : "");
        for (int i = random.Next(1, 40); i > 0; i--)
            text.Append(pieces[random.Next(pieces.Length)]);
        return text.ToString();
    }

    /// <summary>
    /// Changes a word, or two or three: a type into another type, a sign into another sign, a name into another
    /// one of this shader. Many of the results are still in order, and those that are not break one rule.
    /// </summary>
    public static string Change(string source, Random random, bool isWebGL2 = false)
    {
        GlslLimits limits = isWebGL2 ? GlslLimits.WebGL2 : GlslLimits.Default;
        var scanner = new GlslScanner(source, limits, new GlslDiagnostics(limits));
        var tokens = new List<GlslToken>();
        for (GlslToken token = scanner.Next(); token.Kind != GlslTokenKind.EndOfFile; token = scanner.Next())
            tokens.Add(token);
        if (tokens.Count == 0)
            return source;

        string[] words = [.. tokens.Select(token => token.Kind == GlslTokenKind.EndOfLine ? "\n" : token.Text)];
        string[] names = [.. tokens.Where(token => token.Kind == GlslTokenKind.Identifier).Select(token => token.Text).Distinct(), "a"];
        string Pick(string[] list) => list[random.Next(list.Length)];

        // The line with the version stays as it is, or nearly everything would be refused for the same reason.
        bool isEs300 = isWebGL2 && words is ["#", "version", "300", ..];
        int first = isEs300 ? Math.Min(tokens.FindIndex(token => token.Kind == GlslTokenKind.EndOfLine) + 1, tokens.Count - 1) : 0;
        string[] Either(string[] old, string[] ofEs300) => isEs300 ? ofEs300 : old;
        string[] types = Either(Types, TypesOfEs300), qualifiers = Either(Qualifiers, QualifiersOfEs300), literals = Either(Literals, LiteralsOfEs300), operators = Either(Operators, OperatorsOfEs300), fields = Either(Fields, FieldsOfEs300);
        string[] functions = Either(Functions, FunctionsOfEs300), known = Either(Names, NamesOfEs300), statements = Either(Statements, StatementsOfEs300);
        for (int changes = random.Next(3) == 0 ? random.Next(2, 4) : 1; changes > 0; changes--)
        {
            int at = random.Next(first, tokens.Count);
            GlslTokenKind before = at > 0 ? tokens[at - 1].Kind : GlslTokenKind.EndOfFile, after = at + 1 < tokens.Count ? tokens[at + 1].Kind : GlslTokenKind.EndOfFile;
            string word = tokens[at].Text;
            words[at] = tokens[at].Kind switch
            {
                GlslTokenKind.EndOfLine => random.Next(3) == 0 ? $"\n{Pick(statements)}\n" : "\n",
                GlslTokenKind.Identifier when types.Contains(word) => random.Next(8) == 0 ? "S" : Pick(types),
                GlslTokenKind.Identifier when qualifiers.Contains(word) => Pick(qualifiers),
                GlslTokenKind.Identifier when before == GlslTokenKind.Dot => Pick(fields),
                GlslTokenKind.Identifier when after == GlslTokenKind.LeftParenthesis => random.Next(3) == 0 ? Pick(names) : Pick(functions),
                GlslTokenKind.Identifier => random.Next(6) switch
                {
                    0 => Pick(literals),
                    1 => Pick(known),
                    2 => $"{word}[{Pick(literals)}]",
                    3 => $"{word}.{Pick(fields)}",
                    _ => Pick(names),
                },
                GlslTokenKind.IntegerLiteral or GlslTokenKind.FloatLiteral => random.Next(5) == 0 ? Pick(names) : Pick(literals),
                GlslTokenKind.Semicolon => random.Next(3) switch { 0 => "; " + Pick(statements), 1 => $", {Pick(names)};", _ => "" },
                GlslTokenKind.LeftParenthesis => $"({(random.Next(2) == 0 ? Pick(literals) : Pick(names))},",
                GlslTokenKind.RightParenthesis => random.Next(4) switch { 0 => $",{Pick(literals)})", 1 => $",{Pick(names)})", 2 => $").{Pick(fields)}", _ => $")[{Pick(literals)}]" },
                GlslTokenKind.LeftBrace or GlslTokenKind.RightBrace => $"{word} {Pick(statements)}",
                _ => operators.Contains(word) ? Pick(operators) : word,
            };
        }

        return string.Join(' ', words).Replace(" \n ", "\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// Shortens a text as long as something about it stays true, first by lines, then by statements, and in
    /// the end by single words. What is left shows what matters.
    /// </summary>
    public static string Shorten(string text, Func<string, bool> isStillTrue, TimeSpan time)
    {
        DateTime end = DateTime.UtcNow + time;
        for (int length = int.MaxValue; text.Length < length;)
        {
            length = text.Length;
            foreach ((string signs, bool byWords) in new[] { ("\n", false), ("\n;{}", false), ("\n;{}(),.?:=<>!&|^+-*/[] ", true) })
            {
                List<string> parts = Split(text, signs, byWords);
                for (int count = Math.Max(parts.Count / 2, 1); count > 0; count /= 2)
                {
                    for (int at = 0; at < parts.Count && DateTime.UtcNow < end;)
                    {
                        List<string> rest = [.. parts.Take(at), .. parts.Skip(at + count)];
                        if (isStillTrue(string.Concat(rest)))
                            parts = rest;
                        else
                            at += count;
                    }
                }

                text = string.Concat(parts);
            }
        }

        return text;
    }

    /// <summary>Splits a text after each of these signs.</summary>
    /// <param name="byWords">What stands before a sign is a part of its own.</param>
    private static List<string> Split(string text, string signs, bool byWords)
    {
        var parts = new List<string>();
        int from = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (!signs.Contains(text[i], StringComparison.Ordinal))
                continue;
            if (byWords && i > from)
            {
                parts.Add(text[from..i]);
                from = i;
            }

            parts.Add(text[from..(i + 1)]);
            from = i + 1;
        }

        if (from < text.Length)
            parts.Add(text[from..]);
        return parts;
    }
}
