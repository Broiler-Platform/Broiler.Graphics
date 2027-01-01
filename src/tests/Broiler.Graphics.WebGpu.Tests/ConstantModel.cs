using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>
/// A random module that exists in two versions. In the first one, a pipeline sets some of the constants. In the second one, the module itself has the same values for them,
/// and no pipeline can change these. Everything is in the same place in both. So whatever is wrong with the values has to be wrong in both, and has to look the same.
/// </summary>
internal sealed class ConstantModel
{
    private static readonly string[] Numbers = ["i32", "u32", "f32"];

    private readonly Random _random;
    private readonly List<(string Name, string Type)> _constants = [];
    private int _names;

    public ConstantModel(Random random)
    {
        _random = random;
        var open = new StringBuilder();
        var closed = new StringBuilder();
        for (int i = random.Next(2, 6); i > 0; i--)
        {
            string type = Pick("i32", "u32", "u32", "f32", "bool"), name = $"c{i}";
            string? own = random.Next(4) switch
            {
                0 => null,
                1 => WriteExpression(type, 2, isKnown: true),
                _ => WriteLiteral(type),
            };
            string? set = own is null || random.Next(3) == 0 ? Pick(type switch
            {
                "bool" => ["true", "false"],
                "f32" => ["0f", "1f", "-2.5f", "3e38f"],
                "i32" => ["0i", "1i", "2i", "4i", "8i", "-1i", "31i", "300i"],
                _ => ["0u", "1u", "2u", "4u", "8u", "31u", "32u", "300u"],
            }) : null;
            if (set is not null)
                Constants.Add(name, type == "bool" ? (set == "true" ? 1 : 0) : double.Parse(set[..^1], CultureInfo.InvariantCulture));
            open.Append($"override {name} : {type}{(own is null ? "" : $" = {own}")}".PadRight(200)).Append(";\n");
            closed.Append($"const    {name} : {type} = {set ?? own}".PadRight(200)).Append(";\n");
            _constants.Add((name, type));
        }

        // The main function names everything, so that it needs all of it. Otherwise, a pipeline would not look at some parts.
        string rest = $$"""
            var<private> vi : i32 = {{WriteExpression("i32", 1, isKnown: true)}}; var<private> vu : u32; var<private> vf : f32; var<private> vb : bool;
            var<workgroup> cells : array<u32, {{WriteRisky("u32", "4u")}}>; var<workgroup> bytes : buffer<4u * {{WriteRisky("u32", "8u")}}>;
            fn look(p : ptr<workgroup, buffer>, x : i32) -> i32 { _ = bufferView<u32>(p, 4u * {{WriteRisky("u32", "2u")}}); return x / {{WriteRisky("i32", "2i")}}; }
            @compute @workgroup_size({{WriteRisky("u32", "4u")}}, {{WriteRisky("u32", "1u")}}) fn main()
            {
                {{string.Concat(_constants.Select(constant => $"_ = {constant.Name}; "))}}_ = look(&bytes, vi); _ = &cells; {{WriteStatements(3)}}
            }
            """;
        Open = open + rest;
        Closed = closed + rest;
    }

    /// <summary>The version for a pipeline.</summary>
    public string Open { get; }

    /// <summary>What the pipeline sets.</summary>
    public Dictionary<string, double> Constants { get; } = [];

    /// <summary>The version that has these values itself.</summary>
    public string Closed { get; }

    private string Pick(params string[] choices) => choices[_random.Next(choices.Length)];

    // Every number has a type of its own. Without one, the second version could calculate with more bits than the first.
    private string WriteLiteral(string type) => Pick(type switch
    {
        "bool" => ["true", "false"],
        "f32" => ["0f", "0.5f", "1f", "2f", "3e38f"],
        "i32" => ["0i", "1i", "2i", "3i", "7i", "2147483647i"],
        _ => ["0u", "1u", "2u", "3u", "31u", "4294967295u"],
    });

    /// <summary>Writes something that can make the module wrong. So either it is harmless, or a constant decides about it.</summary>
    private string WriteRisky(string type, string harmless)
    {
        string[] names = [.. _constants.Where(constant => constant.Type == type).Select(constant => constant.Name)];
        if (names.Length == 0 || _random.Next(3) == 0)
            return harmless;
        return _random.Next(2) == 0 ? Pick(names) : $"({Pick(names)} {Pick("+", "-", "*")} {Pick(type switch { "f32" => ["1f", "2f"], "i32" => ["1i", "2i"], _ => ["1u", "2u"] })})";
    }

    /// <param name="isKnown">Whether its value has to be known before the shader runs.</param>
    private string WriteExpression(string type, int depth, bool isKnown)
    {
        string[] names = [.. _constants.Where(constant => constant.Type == type).Select(constant => constant.Name)];
        if (depth == 0 || _random.Next(4) == 0)
        {
            return _random.Next(5) switch
            {
                0 when !isKnown => type switch { "bool" => "vb", "f32" => "vf", "i32" => "vi", _ => "vu" },
                < 4 when names.Length > 0 => Pick(names),
                _ => WriteLiteral(type),
            };
        }

        string number = Pick(Numbers), one = type switch { "f32" => "1f", "i32" => "1i", _ => "1u" };
        return (type, _random.Next(11)) switch
        {
            ("bool", < 4) => $"({Write(number)} {Pick("<", "<=", "==", "!=")} {Write(number)})",
            ("bool", < 9) => $"({Write(type)} {Pick("&&", "||")} {Write(type)})",
            ("bool", _) => $"!{Write(type)}",
            (_, 0) => $"({Write(type)} {Pick("+", "-", "*")} {Write(type)})",
            (_, 1) => $"({Write(type)} {(type == "f32" ? "/" : Pick("/", "%"))} {WriteRisky(type, one)})",
            (_, 2) => $"select({Write(type)}, {Write(type)}, {Write("bool")})",
            (_, 3) => $"vec3({Write(type)}, {Write(type)}, {Write(type)})[{WriteRisky("i32", "2i")}]",
            (_, 4) => $"array({Write(type)}, {Write(type)})[{WriteRisky("u32", "1u")}]",
            (_, 5) => $"clamp({Write(type)}, {WriteRisky(type, type switch { "f32" => "0f", "i32" => "0i", _ => "0u" })}, {WriteRisky(type, one)})",
            (_, 6) => $"{type}({Write(number)})",
            ("f32", 7) => $"sqrt({WriteRisky(type, one)})",
            ("f32", 8) => $"smoothstep({WriteRisky(type, "0f")}, {WriteRisky(type, one)}, {Write(type)})",
            ("f32", 9) => $"ldexp({Write(type)}, {WriteRisky("i32", "1i")})",
            ("f32", _) => $"(mat2x2({Write(type)}, {Write(type)}, {Write(type)}, {Write(type)}) * vec2({Write(type)}, {one}))[{WriteRisky("u32", "0u")}]",
            (_, 7) => $"({Write(type)} {Pick("<<", ">>")} {WriteRisky("u32", "1u")})",
            (_, 8) => $"extractBits({Write(type)}, {WriteRisky("u32", "3u")}, {WriteRisky("u32", "4u")})",
            (_, 9) => $"dot(vec2({Write(type)}, {Write(type)}), vec2({Write(type)}, {one}))",
            ("i32", _) when !isKnown => $"look(&bytes, {Write(type)})",
            _ => $"max({Write(type)}, {Write(type)})",
        };

        string Write(string part) => WriteExpression(part, depth - 1, isKnown);
    }

    private string WriteStatements(int depth) => string.Concat(Enumerable.Range(0, _random.Next(1, 5)).Select(_ => WriteStatement(depth) + " "));

    private string WriteStatement(int depth)
    {
        string type = Pick("i32", "u32", "f32", "bool"), name = $"x{_names++}";
        return _random.Next(12) switch
        {
            0 => $"_ = {Write(type)};",
            1 => $"let {name} = {Write(type)};",
            2 => $"vi {Pick("=", "+=", "*=")} {Write("i32")};",
            3 => $"vi {Pick("/=", "%=")} {WriteRisky("i32", "3i")};",
            4 => $"vu {Pick("<<=", ">>=")} {WriteRisky("u32", "3u")};",
            5 => $"cells[{WriteRisky("u32", "0u")}] = {Write("u32")};",
            6 => $"var {name} = array({Write("f32")}, {Write("f32")}); {name}[{WriteRisky("i32", "1i")}] += {Write("f32")};",
            7 => $"_ = bufferView<vec2u>(&bytes, 8u * {WriteRisky("u32", "1u")});",
            8 => $"_ = cells[{Pick("0", "1", "3")}];",
            9 when depth > 0 => $"if {Write("bool")} {{ {WriteStatements(depth - 1)}}} else {{ {WriteStatements(depth - 1)}}}",
            10 when depth > 0 => $"for (var {name} = {Write("u32")}; {name} < {Write("u32")}; {name}++) {{ {WriteStatements(depth - 1)}}}",
            _ => $"vb = {Write("bool")};",
        };

        string Write(string part) => WriteExpression(part, 2, isKnown: false);
    }
}
