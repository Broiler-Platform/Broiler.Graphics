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

    /// <summary>Changes characters anywhere, so the result seldom makes sense.</summary>
    /// <param name="others">Shaders to take pieces from.</param>
    public static string Damage(string source, IReadOnlyList<string> others, Random random)
    {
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
                    text.Insert(at, Pieces[random.Next(Pieces.Length)]);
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
    public static string Pile(Random random)
    {
        var text = new StringBuilder(random.Next(2) == 0 ? "void main() { " : "");
        for (int i = random.Next(1, 40); i > 0; i--)
            text.Append(Pieces[random.Next(Pieces.Length)]);
        return text.ToString();
    }

    /// <summary>
    /// Changes a word, or two or three: a type into another type, a sign into another sign, a name into another
    /// one of this shader. Many of the results are still in order, and those that are not break one rule.
    /// </summary>
    public static string Change(string source, Random random)
    {
        var scanner = new GlslScanner(source, GlslLimits.Default, new GlslDiagnostics(GlslLimits.Default));
        var tokens = new List<GlslToken>();
        for (GlslToken token = scanner.Next(); token.Kind != GlslTokenKind.EndOfFile; token = scanner.Next())
            tokens.Add(token);
        if (tokens.Count == 0)
            return source;

        string[] words = [.. tokens.Select(token => token.Kind == GlslTokenKind.EndOfLine ? "\n" : token.Text)];
        string[] names = [.. tokens.Where(token => token.Kind == GlslTokenKind.Identifier).Select(token => token.Text).Distinct(), "a"];
        string Pick(string[] list) => list[random.Next(list.Length)];
        for (int changes = random.Next(3) == 0 ? random.Next(2, 4) : 1; changes > 0; changes--)
        {
            int at = random.Next(tokens.Count);
            GlslTokenKind before = at > 0 ? tokens[at - 1].Kind : GlslTokenKind.EndOfFile, after = at + 1 < tokens.Count ? tokens[at + 1].Kind : GlslTokenKind.EndOfFile;
            string word = tokens[at].Text;
            words[at] = tokens[at].Kind switch
            {
                GlslTokenKind.EndOfLine => random.Next(3) == 0 ? $"\n{Pick(Statements)}\n" : "\n",
                GlslTokenKind.Identifier when Types.Contains(word) => random.Next(8) == 0 ? "S" : Pick(Types),
                GlslTokenKind.Identifier when Qualifiers.Contains(word) => Pick(Qualifiers),
                GlslTokenKind.Identifier when before == GlslTokenKind.Dot => Pick(Fields),
                GlslTokenKind.Identifier when after == GlslTokenKind.LeftParenthesis => random.Next(3) == 0 ? Pick(names) : Pick(Functions),
                GlslTokenKind.Identifier => random.Next(6) switch
                {
                    0 => Pick(Literals),
                    1 => Pick(Names),
                    2 => $"{word}[{Pick(Literals)}]",
                    3 => $"{word}.{Pick(Fields)}",
                    _ => Pick(names),
                },
                GlslTokenKind.IntegerLiteral or GlslTokenKind.FloatLiteral => random.Next(5) == 0 ? Pick(names) : Pick(Literals),
                GlslTokenKind.Semicolon => random.Next(3) switch { 0 => "; " + Pick(Statements), 1 => $", {Pick(names)};", _ => "" },
                GlslTokenKind.LeftParenthesis => $"({(random.Next(2) == 0 ? Pick(Literals) : Pick(names))},",
                GlslTokenKind.RightParenthesis => random.Next(4) switch { 0 => $",{Pick(Literals)})", 1 => $",{Pick(names)})", 2 => $").{Pick(Fields)}", _ => $")[{Pick(Literals)}]" },
                GlslTokenKind.LeftBrace or GlslTokenKind.RightBrace => $"{word} {Pick(Statements)}",
                _ => Operators.Contains(word) ? Pick(Operators) : word,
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
