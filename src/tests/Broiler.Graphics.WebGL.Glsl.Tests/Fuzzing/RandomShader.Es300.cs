using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>What random shaders have in GLSL ES 3.00 and not before (roadmap M8-9).</summary>
internal sealed partial class RandomShader
{
    /// <summary>
    /// What every shader has. The function <c>small</c> is here for all types that can grow. For whole numbers it does not
    /// end with <c>clamp</c>, because Chromium's software driver then thinks that two vectors of zeros are not the same.
    /// </summary>
    private const string HeadOfEs300 = """
        struct S { float p; vec3 v; int i; mat2 m; uint n; }; struct T { S s; bvec2 b; float q[2]; };
        uniform float u; uniform vec3 w; uniform int k; uniform bool on; uniform vec2 list[3]; uniform sampler2D image; uniform sampler2D images[2]; uniform uvec2 bits; uniform mat3x2 grid;
        layout(std140) uniform Box { float p; vec3 v; layout(row_major) mat2x3 m; int i[2]; } box;
        layout(std140) uniform Open { uint open; T many[2]; };
        float acc = 0.0;
        void add(float x) { acc = mod(abs(acc * 3.0 + clamp(floor(x * 4.0), -999.0, 999.0)), 251.0); }
        int small(int x) { return clamp(x, -99, 99); } ivec2 small(ivec2 x) { return clamp(x + 99, 0, 198) - 99; } ivec3 small(ivec3 x) { return clamp(x + 99, 0, 198) - 99; } ivec4 small(ivec4 x) { return clamp(x + 99, 0, 198) - 99; }
        uint small(uint x) { return x % 100u; } uvec2 small(uvec2 x) { return x % 100u; } uvec3 small(uvec3 x) { return x % 100u; } uvec4 small(uvec4 x) { return x % 100u; }
        mat2 small(mat2 m) { return mat2(clamp(m[0], -99.0, 99.0), clamp(m[1], -99.0, 99.0)); }
        mat3 small(mat3 m) { for (int i = 0; i < 3; i++) m[i] = clamp(m[i], -99.0, 99.0); return m; }
        mat4 small(mat4 m) { for (int i = 0; i < 4; i++) m[i] = clamp(m[i], -99.0, 99.0); return m; }
        mat2x3 small(mat2x3 m) { return mat2x3(clamp(m[0], -99.0, 99.0), clamp(m[1], -99.0, 99.0)); }
        mat2x4 small(mat2x4 m) { return mat2x4(clamp(m[0], -99.0, 99.0), clamp(m[1], -99.0, 99.0)); }
        mat3x2 small(mat3x2 m) { int i = 0; while (i < 3) { m[i] = clamp(m[i], -99.0, 99.0); i++; } return m; }
        mat3x4 small(mat3x4 m) { int i = 0; do m[i] = clamp(m[i], -99.0, 99.0); while (++i < 3); return m; }
        mat4x2 small(mat4x2 m) { for (uint i = 0u; i < 4u; i++) m[i] = clamp(m[i], -99.0, 99.0); return m; }
        mat4x3 small(mat4x3 m) { for (int i = 3; i >= 0;) { m[i] = clamp(m[i], -99.0, 99.0); i -= 1; } return m; }

        """;

    /// <summary>Here, too, some look like the names that the front end gives.</summary>
    private static readonly string[] NamesOfEs300 =
    [
        "a", "b", "c", "d", "x", "y", "uint_", "a_b", "f", "g", "S1", "_q", "out_", "zero", "shrink", "color0", "result", "output_color", "local0_a", "acc_", "depth", "block_Box", "swizzle",
    ];

    /// <summary>
    /// How many switches there are around the statement that is being written, without those outside of the innermost
    /// loop. If there are two, Mesa gets <c>continue</c> wrong, also in the page's own text. So it is only in wild shaders
    /// then, where the driver does not get to see that text.
    /// </summary>
    private int _switches;

    /// <summary>What the innermost <c>switch</c> itself declares, and not in a block inside of it.</summary>
    private List<Variable>? _switchScope;

    /// <summary>
    /// The expression may change variables. For the first value of a variable of a <c>switch</c>, Chromium does that
    /// also if it never gets there: after <c>switch (0) { case 1: int i = ++j; }</c>, <c>j</c> is larger than before.
    /// </summary>
    private bool _canChange = true;

    private string[] AllTypes => _isEs300 ? TypesOfEs300 : Types;

    private string[] AllNames => _isEs300 ? NamesOfEs300 : Names;

    // ---- what there is to begin with -----------------------------------------------------------------

    private IEnumerable<Variable> GlobalsOfEs300()
    {
        IEnumerable<Variable> globals =
        [
            new("bits", "uvec2"), new("grid", "mat3x2"), new("box.p", "float"), new("box.v", "vec3"), new("box.m", "mat2x3"), new("box.i", "int", 2), new("open", "uint"), new("many", "T", 2),
        ];
        return (_stage == GlslStage.Vertex ? globals.Append(new Variable("gl_VertexID", "int")) : globals).Select(variable => variable with { IsReadOnly = true });
    }

    /// <summary>The values of the uniforms that only these shaders have. A block gets its bytes, as <c>std140</c> has them.</summary>
    private static (string Name, object Value)[] MoreOfEs300(int set)
    {
        // One S takes 68 bytes, rounded up to 80, and one T 128.
        IEnumerable<(int, object)> Many(int at, float p, int i, bool b) =>
        [
            (at, p), (at + 16, p + 1), (at + 20, -p), (at + 24, 0.5f), (at + 28, i), (at + 32, 1f), (at + 36, p), (at + 48, -2f), (at + 52, 3f), (at + 64, (uint)i + 2), (at + 80, b ? 1 : 0), (at + 84, b ? 0 : 1), (at + 96, p * 2), (at + 112, 4f),
        ];
        float half = (set - 1) * 1.5f;
        return
        [
            ("bits", new uint[] { 6, 1, 33, 0, 7, 4 }[(2 * set)..((2 * set) + 2)]),
            ("grid", new[] { 1, half, 2, -3, half, 0.25f }),
            ("Box", Bytes(112, [(0, half), (16, 2f), (20, half), (24, -1f), (32, 1f), (36, half), (48, 3f), (52, 4f), (64, -half), (68, 0.5f), (80, set), (96, -4)])),
            ("Open", Bytes(272, [(0, (uint)set + 1), .. Many(16, half, set, set == 1), .. Many(144, 2.5f, 7 - set, true)])),
        ];
    }

    private static byte[] Bytes(int size, IEnumerable<(int Offset, object Value)> values)
    {
        var bytes = new byte[size];
        foreach ((int offset, object value) in values)
            (value switch { float number => BitConverter.GetBytes(number), uint number => BitConverter.GetBytes(number), _ => BitConverter.GetBytes((int)value) }).CopyTo(bytes, offset);
        return bytes;
    }

    // ---- types ---------------------------------------------------------------------------------------

    private static bool IsArray(string type) => type[^1] == ']';

    private static string ElementOf(string array) => array[..array.IndexOf('[', StringComparison.Ordinal)];

    private static int LengthOf(string array) => array[^2] - '0';

    private static string ArrayOf(string element, int size) => $"{element}[{size}]";

    private static string MatrixOf(int columns, int rows) => columns == rows ? $"mat{rows}" : $"mat{columns}x{rows}";

    /// <summary>Such a thing cannot be a part of an expression with <c>,</c> (WebGL 2.0, 6.26).</summary>
    private bool ContainsArray(string type) => _isEs300 && (type == "T" || IsArray(type));

    private (string Name, string Type)[] FieldsOf(string structure) => (structure, _isEs300) switch
    {
        ("S", false) => [("p", "float"), ("v", "vec3"), ("i", "int"), ("m", "mat2")],
        ("S", true) => [("p", "float"), ("v", "vec3"), ("i", "int"), ("m", "mat2"), ("n", "uint")],
        (_, false) => [("s", "S"), ("b", "bvec2")],
        _ => [("s", "S"), ("b", "bvec2"), ("q", "float[2]")],
    };

    private static Variable NewVariable(string name, string type) => IsArray(type) ? new(name, ElementOf(type), LengthOf(type)) : new(name, type);

    // ---- statements ----------------------------------------------------------------------------------

    private string ArrayDeclaration(string type, string name)
    {
        string element = ElementOf(type);
        int size = LengthOf(type);
        if (Maybe(0.15))
        {
            string constant = $"const {type} {name} = {Constant(type)};";
            _scopes[^1].Add(NewVariable(name, type) with { IsReadOnly = true });
            return constant;
        }

        string value = _isAllSet || Maybe(0.7) ? $" = {In(FirstValue(type, 2), Assigning)}" : _writesZeros ? $" = {Zero(type)}" : "";
        _scopes[^1].Add(NewVariable(name, type));
        return _random.Next(value.Length > 0 ? 3 : 2) switch { 0 => $"{type} {name}", 1 => $"{element} {name}[{size}]", _ => $"{element}[] {name}" } + value + ";";
    }

    /// <summary>Changes a whole number in one of the ways that only these have.</summary>
    private string ChangeBits(string type, string target)
    {
        bool hasSign = BaseOf(type) == "int";
        string Value() => In(Small(type, Expression(type, 2)), Assigning);
        string change = _random.Next(6) switch
        {
            // With a negative number on one side, nobody says what the remainder is.
            0 when hasSign && !_isWild => $"{target} &= 63; {target} %= {Pick("3", "7", "10")}",
            0 => $"{target} %= {(hasSign ? Pick("-1", "0", "k") : Divisor(type))}",
            1 => $"{target} &= {Value()}",
            2 => $"{target} |= {Value()}",
            3 => $"{target} ^= {Value()}",
            4 => $"{target} <<= {Distance(type, 1)}",
            _ => $"{target} >>= {Distance(type, 1)}",
        };
        return $"{change}; {target} = {In(Small(type, new Code(target)), Assigning)};";
    }

    /// <summary>How far bits can be moved. This can have a sign or not, whatever it is that is moved.</summary>
    private string Distance(string type, int depth)
    {
        string other = VectorOf(Pick("int", "uint"), SizeOf(type) > 1 && Maybe(0.5) ? SizeOf(type) : 1);
        return _isWild ? $"({In(Expression(other, depth), Comma)})" : $"({In(Expression(other, depth), BitAnd)} & {Pick("3", "5", "1")}{(BaseOf(other) == "uint" ? "u" : "")})";
    }

    private string Switch(int depth)
    {
        bool hasSign = Maybe(0.6);
        string type = hasSign ? "int" : "uint", suffix = hasSign ? "" : "u";
        _left = 20;
        Code value = Whole(type, 2);
        string chosen = Maybe(0.2) ? (hasSign ? "k" : "open") : $"{In(value, BitAnd)} & 3{suffix}";

        // Each number comes once, in any order, and the default can be anywhere.
        List<string> labels = [.. Enumerable.Range(0, 6).OrderBy(_ => _random.Next()).Take(1 + _random.Next(4)).Select(number =>
            "case " + Pick($"{number}{suffix}", $"{number + 1}{suffix} - 1{suffix}", $"{type}({number}.5)", $"({number}{suffix})") + ": ")];
        if (Maybe(0.6))
            labels.Insert(_random.Next(labels.Count + 1), "default: ");

        List<Variable>? outer = _switchScope;
        _switches++;
        _scopes.Add([]);
        _switchScope = _scopes[^1];
        string text = $"switch ({chosen}) {{ ";
        for (int i = 0; i < labels.Count;)
        {
            do
                text += labels[i++];
            while (i < labels.Count && Maybe(0.2));
            text += Statements(depth - 1) + (Maybe(0.7) ? " break; " : " ");

            // What is declared here is still known after the next label. But the shader may have jumped over the value.
            for (int j = 0; j < _scopes[^1].Count; j++)
                _scopes[^1][j] = new Variable(_scopes[^1][j].Name, "void");
        }

        _scopes.RemoveAt(_scopes.Count - 1);
        _switchScope = outer;
        _switches--;
        return text + "}";
    }

    /// <summary>A loop that GLSL ES 1.00 does not allow in WebGL. It counts all the same, and nothing else can write to the counter.</summary>
    private string FreeLoop(int depth)
    {
        int rounds = 1 + _random.Next(Maybe(0.1) ? 60 : 4), kind = _random.Next(9);

        // Mesa works out the condition of "do" at a "continue" as well, and there a name can mean something else. In the page's
        // own text, nobody can prevent this, so here it is always the same.
        bool isDo = kind == 3;
        string name = isDo ? $"v{_madeUpNames++}" : NewName(), type = Pick("int", "int", "uint"), suffix = type == "uint" ? "u" : "", zero = "0" + suffix, one = "1" + suffix, most = rounds + suffix;
        var counter = new Variable(name, type, IsReadOnly: true);
        _scopes.Add([counter]);
        string condition = !isDo && Maybe(0.2) ? $" && {In(Whole("bool", 1), And + 1)}" : "";
        string other = $"v{_madeUpNames++}";
        (string before, string after) = kind switch
        {
            0 => ($"{{ {type} {name} = {zero}; while ({name} < {most}{condition}) {{ {name}++;", "} }"),
            1 => ($"{{ {type} {name} = {zero}; while ({name}++ < {most}) {{", "} }"),
            2 => ($"{{ {type} {name} = {most}; while ({name} != {zero}{condition}) {{ --{name};", "} }"),
            3 => ($"{{ {type} {name} = {zero}; do {{ {name} += {one};", $"}} while ({name} < {most}); }}"),
            4 => ($"for ({type} {name} = {zero};;) {{ if ({name}++ >= {most}) break;", "}"),
            5 => ($"for ({type} {name} = {zero}, {other} = {most}; {name} < {other}; {name}++, {other}--) {{", "}"),
            6 => ($"{{ {type} {name} = {zero}; for (; {name} < {most}{condition};) {{ {name} += {one};", "} }"),
            7 => ($"{{ {type} {name} = {zero}; while (true) {{ if ({name}++ == {most}) break;", "} }"),
            _ => ($"{{ {type} {name} = {zero}; while (bool {other} = {name}++ < {most}) {{", "} }"),
        };
        _counters.Add((counter, rounds));
        _loops++;
        (int around, _switches) = (_switches, 0);
        string body = Statements(depth - 1);
        _switches = around;
        _loops--;
        _counters.RemoveAt(_counters.Count - 1);
        _scopes.RemoveAt(_scopes.Count - 1);
        return $"{before} {body} {after}";
    }

    // ---- expressions ---------------------------------------------------------------------------------

    /// <summary>An index that no driver knows before it draws. In a wild shader, it can be anything.</summary>
    private string FreeIndex(int size)
    {
        if (_isWild)
            return Pick("k", "-k", "k * 1000000", "uint(k) * 99999u", "bits.x - 7u", "int(u / 0.0)", "2147483647 + k", "4294967295u - open");
        return (size & (size - 1)) == 0 && Maybe(0.5) ? $"k & {size - 1}" : Pick($"(k + 4) % {size}", $"uint(k + 3) % {size}u", $"bits.y % {size}u", $"int(open) % {size}");
    }

    /// <summary>A part of something that has no name: an element, a field, or some components. Answers null if there is no such thing.</summary>
    private Code? PartOfSomething(string type, int depth)
    {
        string Part(string other) => In(Expression(other, depth - 1), Postfix);
        var ways = new List<Func<string>>();
        foreach (string array in TypesOfEs300.Where(other => IsArray(other) && ElementOf(other) == type))
            ways.Add(() => $"{Part(array)}[{Index(LengthOf(array))}]");
        foreach (string structure in new[] { "S", "T" })
        {
            foreach ((string field, _) in FieldsOf(structure).Where(field => field.Type == type))
                ways.Add(() => $"{Part(structure)}.{field}");
        }

        if (IsNumber(type) && SizeOf(type) < 4)
        {
            int size = Math.Max(SizeOf(type), 2) + _random.Next(2);
            ways.Add(() => $"{Part(VectorOf(BaseOf(type), size))}.{Components(size, SizeOf(type), isWritten: false)}");
        }

        return ways.Count == 0 ? null : new Code(Pick([.. ways])());
    }

    /// <summary>
    /// Makes a matrix from a number, or from a matrix of any size. If Mesa can work that out in advance, it gets some of them
    /// wrong, also in the page's own text. So there is always something in it that it does not know.
    /// </summary>
    private Code Convert(string type, string from, int depth) => _isConstant
        ? LiteralCode(type)
        : Small(type, new Code($"{type}({In(Expression(from, depth - 1), Times)} * u)"));

    private void AddMatrices(string type, int depth, List<Func<Code>> ways)
    {
        int columns = ColumnsOf(type), rows = SizeOf(type);
        string Part(string part, int weakest = Assigning) => In(Expression(part, depth - 1), weakest);
        ways.Add(() => new Code($"transpose({Part(MatrixOf(rows, columns))})"));
        ways.Add(() => Small(type, new Code($"outerProduct({Part($"vec{rows}")}, {Part($"vec{columns}")})")));
        ways.Add(() =>
        {
            int inner = 2 + _random.Next(3);
            return Small(type, new Code($"{Part(MatrixOf(inner, rows), Times)} * {Part(MatrixOf(columns, inner), Times + 1)}", Times));
        });
        if (_isWild && columns == rows)
            ways.Add(() => new Code($"inverse({Part(type)})"));
    }

    private void AddNumbers(string type, int depth, List<Func<Code>> ways)
    {
        string basic = BaseOf(type);
        int size = SizeOf(type);
        string Part(string part, int weakest = Assigning) => In(Expression(part, depth - 1), weakest);
        string Either() => Part(size > 1 && Maybe(0.5) ? basic : type);
        if (basic == "float")
        {
            ways.Add(() => new Code($"mix({Part(type)}, {Part(type)}, {Part(VectorOf("bool", size))})"));
            ways.Add(() => new Code($"{Pick("trunc", "roundEven")}({Part(type)})"));
            ways.Add(() => new Code($"{(Maybe(0.5) ? "intBitsToFloat(floatBitsToInt" : "uintBitsToFloat(floatBitsToUint")}({Part(type)}))"));
            ways.Add(() => Place(type, isWritten: true) is { } whole ? new Code($"modf({Part(type)}, {whole})") : new Code($"trunc({Part(type)})"));
            if (size > 1)
            {
                ways.Add(() =>
                {
                    int inner = 2 + _random.Next(3);
                    bool isLeft = Maybe(0.5);
                    string matrix = isLeft ? MatrixOf(inner, size) : MatrixOf(size, inner), vector = $"vec{inner}";
                    return Small(type, new Code($"{Part(isLeft ? matrix : vector, Times)} * {Part(isLeft ? vector : matrix, Times + 1)}", Times));
                });
            }

            if (type == "float")
                ways.Add(() => Small(type, new Code($"determinant({Part("mat2")})")));
            if (type == "vec2")
                ways.Add(() => new Code($"unpackHalf2x16(packHalf2x16(floor({Part(type)})))"));
            if (_isWild)
                ways.Add(() => new Code(Pick($"{Pick("sinh", "tanh", "acosh", "atanh", "round")}({Part(type)})", size == 2 ? $"unpackSnorm2x16({Part("uint")})" : $"exp2({Part(type)})")));
            return;
        }

        bool hasSign = basic == "int";
        string suffix = hasSign ? "" : "u";
        ways.Add(() => new Code($"{Part(type, BitAnd)} & {Part(type, BitAnd + 1)}", BitAnd));
        ways.Add(() => new Code($"{Part(type, BitXor)} ^ {Part(type, BitXor + 1)}", BitXor));
        ways.Add(() => new Code($"{Part(type, BitOr)} | {Part(type, BitOr + 1)}", BitOr));
        ways.Add(() => hasSign ? new Code($"~{Part(type, Postfix)}", Unary) : Small(type, new Code($"~{Part(type, Postfix)}", Unary)));
        ways.Add(() => Small(type, new Code($"{Part(type, Shift)} {Pick("<<", ">>")} {Distance(type, Math.Min(depth - 1, 1))}", Shift)));
        ways.Add(() => hasSign && !_isWild
            ? new Code($"({Part(type, BitAnd)} & 63) % {Pick("3", "10", "64")}", Times)
            : new Code($"{Part(type, Times)} % {(hasSign ? Divisor(type) : Divisor(size > 1 && Maybe(0.3) ? basic : type))}", Times));
        ways.Add(() => new Code($"{Pick("min", "max")}({Part(type)}, {Either()})"));
        ways.Add(() => new Code($"clamp({Part(type)}, {(hasSign ? "-8" : "1u")}, 8{suffix})"));
        if (hasSign)
            ways.Add(() => new Code($"{Pick("abs", "sign")}({Part(type)})"));

        // The bits of zero depend on its sign, which optimizers do not care about.
        string number = VectorOf("float", size);
        ways.Add(() => Small(type, new Code($"{(hasSign ? "floatBitsToInt" : "floatBitsToUint")}(abs({Part(number)}) + 1.) >> 18", Shift)));
        if (type == "uint")
            ways.Add(() => Small(type, new Code(Pick($"packHalf2x16(floor(abs({Part("vec2")})) + 1.)", $"packUnorm2x16(step({Part("vec2")}, {Part("vec2")}))", $"packSnorm2x16(sign({Part("vec2")}))") + " >> 3", Shift)));
        if (_isConstant)
            return;
        if (type == "int")
            ways.Add(() => new Code(Pick("list.length()", "many.length()", "box.i.length()", "many[1].q.length()")));
        if (type == "ivec2")
            ways.Add(() => new Code("textureSize(image, 0)"));
    }

    /// <summary>Reads a texture in any way that gives its only texel.</summary>
    private Code Texture(string from, int depth)
    {
        string Part(string part) => In(Expression(part, depth - 1), Assigning);
        if (_isWild && Maybe(0.5))
            return new Code(Pick($"texelFetch({from}, {Part("ivec2")}, {Part("int")})", $"texelFetchOffset({from}, {Part("ivec2")}, {Part("int")}, ivec2(7, -8))", $"textureProjGradOffset({from}, {Part("vec3")}, {Part("vec2")}, {Part("vec2")}, ivec2(-8, 7))"));
        string place = Part("vec2");
        return new Code(_random.Next(8) switch
        {
            0 => $"texture({from}, {place})",
            1 => $"textureLod({from}, {place}, {Part("float")})",
            2 => $"textureGrad({from}, {place}, {Part("vec2")}, {Part("vec2")})",
            3 => $"textureOffset({from}, {place}, ivec2({_random.Next(-8, 8)}, {_random.Next(-8, 8)}))",
            4 => $"textureProj({from}, vec3({place}, {(_isWild ? Part("float") : "2.")}))",
            5 => $"textureLodOffset({from}, {place}, {Part("float")}, ivec2({_random.Next(-8, 8)}))",
            6 => $"texelFetch({from}, ivec2(0), 0)",
            _ => $"texelFetchOffset({from}, ivec2(3, -2), 0, ivec2(-3, 2))",
        });
    }

    /// <summary>
    /// Makes numbers or truth values from others, among them whole numbers without a sign. Nobody says what such a number
    /// is if it comes from a negative one with a point, so there are none of these.
    /// </summary>
    private Code ConstructWhole(string type, int depth)
    {
        int size = SizeOf(type);
        string Part(string part)
        {
            string text = In(Expression(part, depth - 1), Assigning);
            return BaseOf(type) == "uint" && BaseOf(part) == "float" && !_isWild ? $"abs({text})" : text;
        }

        if (size == 1)
            return new Code($"{type}({Part(Pick("float", "int", "uint", "bool", "uvec3", "vec2"))})");
        if (Maybe(0.15))
            return new Code($"{type}({Part(Pick("float", "int", "uint", "bool"))})");
        var parts = new List<string>();
        for (int left = size; left > 0;)
        {
            int count = 1 + _random.Next(left);
            parts.Add(Part(VectorOf(Pick("float", "int", "uint", "bool"), count)));
            left -= count;
        }

        return new Code($"{type}({string.Join(", ", parts)})");
    }
}
