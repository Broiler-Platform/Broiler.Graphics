using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Writes random pairs of shaders in GLSL ES 3.00 for questions about linking (roadmap M8-9), as
/// <see cref="RandomProgram"/> does for GLSL ES 1.00: with blocks of uniforms, places for attributes, and everything
/// that can go from one shader to the other.
/// </summary>
internal sealed class RandomProgramOfEs300
{
    private static readonly string[] Floats = ["float", "vec2", "vec3", "vec4", "mat2", "mat3", "mat4", "mat2x3", "mat2x4", "mat3x2", "mat3x4", "mat4x2", "mat4x3"];
    private static readonly string[] Wholes = ["int", "ivec2", "ivec3", "ivec4", "uint", "uvec2", "uvec3", "uvec4"];
    private static readonly string[] Bools = ["bool", "bvec2", "bvec3", "bvec4"];
    private static readonly string[] Samplers = ["sampler2D", "samplerCube", "sampler3D", "sampler2DArray", "sampler2DShadow", "isampler2D", "usampler3D"];
    private static readonly string[] Numbers = [.. Floats, .. Wholes];
    private static readonly string[] Precisions = ["", "", "", "lowp ", "mediump ", "highp "];
    private static readonly string[] Orders = ["", "", "", "", "layout(row_major) ", "layout(column_major) "];

    /// <param name="Before">What stands in front: how a varying gets its value, or the layout of a matrix in a block.</param>
    /// <param name="Size">The number of elements, or 0 if it is no array.</param>
    /// <param name="Fields">Those of a structure or a block, whose name is in <paramref name="Type"/>.</param>
    /// <param name="Name">For a block this is the name that the shader has for it, or nothing.</param>
    private sealed record Item(string Name, string Type, string Precision = "", int Size = 0, string Before = "", IReadOnlyList<Item>? Fields = null)
    {
        public string Array => Size > 0 ? $"[{Size}]" : "";

        public string Declaration => $"{Before}{Precision}{Type} {Name}{Array}";

        public string Definition => $"{Type} {{ {string.Concat(Fields!.Select(item => item.Declaration + "; "))}}}";

        public bool IsWhole => Fields?.Any(item => item.IsWhole) ?? Wholes.Contains(Type);
    }

    private readonly Random _random;

    private RandomProgramOfEs300(Random random) => _random = random;

    public static (string Vertex, string Fragment) Make(Random random)
    {
        var program = new RandomProgramOfEs300(random);
        bool isFull = program.Maybe(0.35);
        Item[] varyings = Many(isFull ? 4 + random.Next(12) : random.Next(4), i => program.MakeVarying("v" + i, isFull));
        Item[] uniforms = Many(random.Next(5), i => program.Maybe(0.25) ? program.MakeStructure("u" + i, [.. Numbers, .. Bools, .. Samplers]) : program.MakeUniform("u" + i, [.. Numbers, .. Bools, .. Samplers]));
        Item[] blocks = Many(random.Next(4), program.MakeBlock);
        return (
            program.Write(GlslStage.Vertex, program.Vary(varyings, 0.97, 0.03), program.Vary(uniforms, 0.85, 0.1), program.Vary(blocks, 0.8, 0.1)),
            program.Write(GlslStage.Fragment, program.Vary(varyings, 0.95, 0.03), program.Vary(uniforms, 0.85, 0.1), program.Vary(blocks, 0.8, 0.1)));
    }

    // ---- chance --------------------------------------------------------------------------------------

    private bool Maybe(double chance) => _random.NextDouble() < chance;

    private T Pick<T>(params T[] items) => items[_random.Next(items.Length)];

    private static T[] Many<T>(int count, Func<int, T> make) => [.. Enumerable.Range(0, count).Select(make)];

    private Item[] Mix(IEnumerable<Item> items) => [.. items.OrderBy(_ => _random.Next())];

    // ---- what the shaders share ----------------------------------------------------------------------

    private Item MakeVarying(string name, bool isFull)
    {
        int size = Maybe(isFull ? 0.5 : 0.2) ? 1 + _random.Next(isFull ? 9 : 3) : 0;
        Item item = Maybe(0.2)
            ? new Item(name, "V" + _random.Next(3), Fields: Many(1 + _random.Next(3), i => new Item("abc"[i].ToString(), Pick(Numbers), Pick(Precisions))))
            : new Item(name, Pick(Maybe(0.7) ? Floats : Wholes), Pick(Precisions), size);
        return item with { Before = item.IsWhole || Maybe(0.15) ? Pick("flat ", "flat ", "flat centroid ") : Pick("", "", "", "", "", "smooth ", "centroid ", "smooth centroid ") };
    }

    private Item MakeUniform(string name, string[] types)
    {
        string type = Pick(types);
        return new Item(name, type, PrecisionFor(type), Maybe(0.2) ? 1 + _random.Next(3) : 0);
    }

    private Item MakeStructure(string name, string[] types) =>
        new(name, "S" + _random.Next(3), Size: Maybe(0.3) ? 1 + _random.Next(3) : 0, Fields: Many(1 + _random.Next(3), i => MakeUniform("abcxy"[_random.Next(5)] + i.ToString(), types)));

    private Item MakeBlock(int number)
    {
        string[] types = [.. Numbers, .. Bools];
        bool hasName = Maybe(0.6);
        Item Field(int i)
        {
            string name = hasName ? "abcd"[i].ToString() : $"b{number}{"abcd"[i]}";
            Item field = Maybe(0.2) ? MakeStructure(name, types) : MakeUniform(name, types);
            return field with { Before = Pick(Orders) };
        }

        return new Item(hasName ? $"own{number}" : "", "B" + number, Size: hasName && Maybe(0.3) ? 1 + _random.Next(3) : 0, Before: Pick("", "", "layout(std140) ", "layout(row_major) ", "layout(std140, column_major) "), Fields: Many(1 + _random.Next(4), Field));
    }

    private string PrecisionFor(string type) =>
        type.StartsWith('b') ? "" : type.Contains("ampler", StringComparison.Ordinal) && type is not ("sampler2D" or "samplerCube") ? Pick("highp ", "highp ", "lowp ") : Pick(Precisions);

    /// <summary>Leaves some out and changes others a little.</summary>
    private Item[] Vary(Item[] items, double kept, double changed) => [.. items.Where(_ => Maybe(kept)).Select(item => Maybe(changed) ? Change(item) : item)];

    private Item Change(Item item)
    {
        bool isVarying = item.Name.StartsWith('v'), isBlock = item.Type.StartsWith('B');
        switch (_random.Next(10))
        {
            case 0 when item.Fields is null:
                string type = Pick(item.IsWhole ? Wholes : Floats);
                return item with { Type = type, Precision = type.StartsWith('b') ? "" : item.Precision };
            case 1 when item.Fields is null && !item.Type.StartsWith('b'):
                return item with { Precision = PrecisionFor(item.Type) };
            case 2 when item.Name.Length > 0:
                return item with { Size = _random.Next(4) };
            case 3 or 4 when item.Fields is not null:
                int changed = _random.Next(item.Fields.Count);
                return item with { Fields = [.. item.Fields.Select((field, i) => i == changed ? Change(field) : field)] };
            case 5 when item.Fields is not null:
                return item with { Fields = [.. item.Fields.Reverse()] };
            case 6 when item.Fields is not null && !isBlock:
                return item with { Type = item.Type + "x" };
            case 7 when item.Fields is { Count: > 1 }:
                return item with { Fields = [.. item.Fields.Skip(1)] };
            case 8 when isVarying && !item.IsWhole:
                return item with { Before = Pick("", "flat ", "smooth ", "centroid ") };
            case 8 when isBlock:
                return item with { Before = Pick("", "layout(std140) ", "layout(row_major) ") };
            case 9 when isBlock:
                return item with { Name = item.Name.Length > 0 ? item.Name + "_" : "named" };
            default:
                return item.Before.Contains("major", StringComparison.Ordinal) && !isBlock ? item with { Before = Pick(Orders) } : item;
        }
    }

    // ---- one shader ----------------------------------------------------------------------------------

    private string Write(GlslStage stage, Item[] varyings, Item[] uniforms, Item[] blocks)
    {
        bool isVertex = stage == GlslStage.Vertex;
        string sum = isVertex ? "gl_Position.x" : "color.x";
        var head = new StringBuilder(Maybe(0.98) ? "#version 300 es\n" : "");
        var body = new StringBuilder();
        var never = new StringBuilder();
        void Add(string statement)
        {
            (StringBuilder place, string text) = _random.Next(14) switch
            {
                0 => (body, $"  if (false) {{ {statement} }}\n"),
                1 => (body, $"  if (k > 0) {{ {statement} }}\n"),
                2 => (body, $"  switch (k) {{ case 1: {statement} break; default: break; }}\n"),
                3 => (body, $"  while ({sum} > 9.0) {{ {statement} break; }}\n"),
                4 => (never, statement),
                _ => (body, $"  {statement}\n"),
            };
            place.Append(text);
        }

        if (!isVertex)
            head.Append($"precision {Pick("lowp", "mediump", "mediump", "highp")} float;\nlayout(location = {_random.Next(3)}) out vec4 color;\n");
        if (Maybe(0.1))
            head.Append($"precision {Pick("lowp", "mediump", "highp")} int;\n");
        if (Maybe(0.1))
            head.Append($"layout({Pick("row_major", "column_major", "std140")}) uniform;\n");
        head.Append("uniform mediump int k;\n");
        if (isVertex)
            WriteAttributes(head, sum, Add);
        foreach ((bool isOf, string statement) in new[]
        {
            (isVertex, "gl_PointSize = 2.0;"), (isVertex, $"{sum} += float(gl_VertexID);"), (isVertex, $"{sum} += float(gl_InstanceID);"), (!isVertex, $"{sum} += gl_FragCoord.x;"),
            (!isVertex, $"{sum} += gl_PointCoord.x;"), (!isVertex, $"{sum} += float(gl_FrontFacing);"), (true, $"{sum} += gl_DepthRange.far;"),
        })
        {
            if (isOf && Maybe(0.12))
                Add(statement);
        }

        // Structures can have the same name and be different, and then one of them gets another.
        var defined = new Dictionary<string, string>();
        Item Define(Item item)
        {
            if (item.Fields is null)
                return item;
            item = item with { Fields = [.. item.Fields.Select(Define)] };
            while (defined.TryGetValue(item.Type, out string? before) && before != item.Definition)
                item = item with { Type = item.Type + "z" };
            if (defined.TryAdd(item.Type, item.Definition))
                head.Append($"struct {item.Definition};\n");
            return item;
        }

        foreach (Item varying in Mix(varyings).Select(Define))
        {
            head.Append($"{(isVertex && Maybe(0.1) ? "invariant " : "")}{varying.Before}{(isVertex ? "out" : "in")} {(varying with { Before = "" }).Declaration};\n");
            if (Maybe(0.25))
                continue;
            Item target = varying.Fields is null ? varying : varying.Fields[_random.Next(varying.Fields.Count)];
            string name = varying.Name + Element(varying) + (varying.Fields is null ? "" : "." + target.Name);
            Add(isVertex ? $"{name} = {target.Type}({sum});" : $"{sum} += {Read(varying)};");
        }

        foreach (Item uniform in Mix(uniforms).Select(Define))
        {
            head.Append($"uniform {uniform.Declaration};\n");
            if (Maybe(0.7))
                Add($"{sum} += {Read(uniform)};");
        }

        foreach (Item block in Mix(blocks))
        {
            Item own = block with { Fields = [.. block.Fields!.Select(Define)] };
            head.Append($"{own.Before}uniform {own.Definition}{(own.Name.Length > 0 ? " " + own.Name + own.Array : "")};\n");
            if (Maybe(0.7))
            {
                Item field = own.Fields![_random.Next(own.Fields.Count)];
                Add($"{sum} += {Read(field, own.Name.Length > 0 ? $"{own.Name}{Element(own)}.{field.Name}" : null)};");
            }
        }

        return $"{head}void never() {{ {never} }}\nvoid main() {{\n  {(isVertex ? "gl_Position" : "color")} = vec4(1.0);\n{body}}}\n";
    }

    private void WriteAttributes(StringBuilder head, string sum, Action<string> add)
    {
        int place = 0;
        for (int i = _random.Next(Maybe(0.1) ? 9 : 4); i > 0; i--)
        {
            // Now and then, two want the same place, or one does not fit.
            Item attribute = new("at" + i, Pick(Maybe(0.7) ? Floats : Wholes), Pick(Precisions));
            string layout = Maybe(0.4) ? $"layout(location = {(Maybe(0.1) ? _random.Next(16) : place)}) " : "";
            place = (place + (attribute.Type.StartsWith("mat", StringComparison.Ordinal) ? attribute.Type[3] - '0' : 1)) % 16;
            head.Append($"{layout}in {attribute.Declaration};\n");
            if (Maybe(0.7))
                add($"{sum} += {Read(attribute)};");
        }
    }

    private string Element(Item item) => item.Size > 0 ? $"[{_random.Next(item.Size)}]" : "";

    /// <summary>One number out of a variable.</summary>
    private string Read(Item item, string? path = null)
    {
        string name = (path ?? item.Name) + Element(item);
        if (item.Fields is not null)
        {
            Item chosen = item.Fields[_random.Next(item.Fields.Count)];
            return Read(chosen, $"{name}.{chosen.Name}");
        }

        return item.Type switch
        {
            "float" => name,
            "int" or "uint" or "bool" => $"float({name})",
            "sampler2D" => $"texture({name}, vec2(0.0)).x",
            "isampler2D" => $"float(texture({name}, vec2(0.0)).x)",
            "usampler3D" => $"float(texture({name}, vec3(0.0)).x)",
            "sampler2DShadow" => $"texture({name}, vec3(0.0))",
            "sampler3D" or "sampler2DArray" or "samplerCube" => $"texture({name}, vec3(0.0)).x",
            _ when item.Type.StartsWith("mat", StringComparison.Ordinal) => $"{name}[1].y",
            _ => $"float({name}.y)",
        };
    }
}
