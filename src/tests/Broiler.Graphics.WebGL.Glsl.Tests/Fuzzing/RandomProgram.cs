using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Writes random pairs of shaders for questions about linking (roadmap M4-11): do the two fit together, and
/// which attributes and uniforms are active? Both declare nearly the same varyings and uniforms, with a small
/// difference here and there. Some programs need about as much room as there is.
/// </summary>
internal sealed class RandomProgram
{
    private static readonly string[] VaryingTypes = ["float", "vec2", "vec3", "vec4", "mat2", "mat3", "mat4"];
    private static readonly string[] UniformTypes = [.. VaryingTypes, "int", "ivec2", "ivec3", "ivec4", "bool", "bvec2", "bvec3", "bvec4", "sampler2D", "samplerCube"];
    private static readonly string[] Precisions = ["", "", "", "lowp ", "mediump ", "highp "];

    /// <param name="Size">The number of elements, or 0 if it is no array.</param>
    /// <param name="Fields">Those of a structure, whose name is in <paramref name="Type"/>.</param>
    /// <param name="HasTypeName">Without a name, the structure is written into the declaration.</param>
    private sealed record Item(string Name, string Type, string Precision, int Size, bool IsInvariant = false, IReadOnlyList<Item>? Fields = null, bool HasTypeName = true)
    {
        public string Declaration => $"{Precision}{(HasTypeName ? Type : Definition)} {Name}{(Size > 0 ? $"[{Size}]" : "")}";

        public string Definition => $"struct {(HasTypeName ? Type + " " : "")}{{ {string.Concat(Fields!.Select(item => item.Declaration + "; "))}}}";
    }

    private readonly Random _random;

    private RandomProgram(Random random) => _random = random;

    public static (string Vertex, string Fragment) Make(Random random)
    {
        var program = new RandomProgram(random);
        bool isFull = program.Maybe(0.4);
        Item[] varyings = Many(isFull ? 4 + random.Next(12) : random.Next(4), i =>
            new Item("v" + i, program.Pick(VaryingTypes), program.Pick(Precisions), program.Maybe(isFull ? 0.5 : 0.2) ? 1 + random.Next(isFull ? 9 : 3) : 0, program.Maybe(0.15)));
        Item[] uniforms = Many(random.Next(5), i => program.Maybe(0.3) ? program.MakeStructure("u" + i) : program.MakeUniform("u" + i));
        Item[] attributes = Many(random.Next(4), i => new Item("at" + i, program.Pick(VaryingTypes), program.Pick(Precisions), 0));
        return (
            program.Write(GlslStage.Vertex, program.Vary(varyings, 0.97, 0.03, VaryingTypes), program.Vary(uniforms, 0.85, 0.12, UniformTypes), attributes),
            program.Write(GlslStage.Fragment, program.Vary(varyings, 0.95, 0.03, VaryingTypes), program.Vary(uniforms, 0.85, 0.12, UniformTypes), []));
    }

    // ---- chance --------------------------------------------------------------------------------------

    private bool Maybe(double chance) => _random.NextDouble() < chance;

    private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

    private static T[] Many<T>(int count, Func<int, T> make) => [.. Enumerable.Range(0, count).Select(make)];

    private Item[] Mix(IEnumerable<Item> items) => [.. items.OrderBy(_ => _random.Next())];

    // ---- what the shaders share ----------------------------------------------------------------------

    private Item MakeUniform(string name)
    {
        string type = Pick(UniformTypes);
        return new Item(name, type, PrecisionFor(type), Maybe(0.2) ? 1 + _random.Next(3) : 0);
    }

    private Item MakeStructure(string name) =>
        new(name, "S" + _random.Next(3), "", Maybe(0.3) ? 1 + _random.Next(3) : 0, Fields: Many(1 + _random.Next(3), i => MakeUniform("abcxy"[_random.Next(5)] + i.ToString())), HasTypeName: Maybe(0.7));

    private string PrecisionFor(string type) => type.StartsWith('b') ? "" : Pick(Precisions);

    /// <summary>Leaves some out and changes others a little.</summary>
    private Item[] Vary(Item[] items, double kept, double changed, string[] types) =>
        [.. items.Where(_ => Maybe(kept)).Select(item => Maybe(changed) ? Change(item, types) : item)];

    private Item Change(Item item, string[] types)
    {
        Item changed = _random.Next(9) switch
        {
            0 when item.Fields is null => item with { Type = Pick(types) },
            1 when item.Fields is null => item with { Precision = Pick(Precisions) },
            2 => item with { Size = _random.Next(4) },
            3 when item.Fields is not null => item with { Fields = [.. item.Fields.Select(field => Maybe(0.3) ? Change(field, UniformTypes) : field)] },
            4 when item.Fields is not null => item with { Fields = [.. item.Fields.Reverse()] },
            5 when item.Fields is not null => item with { Type = item.Type + "x" },
            6 when item.Fields is { Count: > 1 } => item with { Fields = [.. item.Fields.Skip(1)] },
            7 when types == VaryingTypes => item with { IsInvariant = !item.IsInvariant },
            _ => item,
        };
        return changed.Type.StartsWith('b') ? changed with { Precision = "" } : changed;
    }

    // ---- one shader ----------------------------------------------------------------------------------

    private string Write(GlslStage stage, Item[] varyings, Item[] uniforms, Item[] attributes)
    {
        bool isVertex = stage == GlslStage.Vertex;
        string sum = isVertex ? "gl_Position.x" : "gl_FragColor.x";
        var head = new StringBuilder();
        var body = new StringBuilder();
        var never = new StringBuilder();
        void Add(string statement)
        {
            switch (_random.Next(12))
            {
                case 0:
                    body.Append($"  if (false) {{ {statement} }}\n");
                    break;
                case 1:
                    body.Append($"  if (k > 0) {{ {statement} }}\n");
                    break;
                case 2:
                    never.Append(statement);
                    break;
                default:
                    body.Append($"  {statement}\n");
                    break;
            }
        }

        if (isVertex && Maybe(0.05))
            head.Append("#pragma STDGL invariant(all)\n");
        if (!isVertex)
            head.Append($"precision {Pick(["lowp", "mediump", "mediump", "highp"])} float;\n");
        head.Append("uniform mediump int k;\n");
        foreach (Item attribute in attributes)
        {
            head.Append($"attribute {attribute.Declaration};\n");
            if (Maybe(0.7))
                Add($"{sum} += {Read(attribute)};");
        }

        foreach ((string name, bool isOf, string statement) in new[]
        {
            ("gl_Position", isVertex, ""), ("gl_PointSize", isVertex, "gl_PointSize = 2.0;"), ("gl_FragCoord", !isVertex, $"{sum} += gl_FragCoord.x;"),
            ("gl_PointCoord", !isVertex, $"{sum} += gl_PointCoord.x;"), ("gl_FrontFacing", !isVertex, $"{sum} += float(gl_FrontFacing);"), ("gl_DepthRange", true, $"{sum} += gl_DepthRange.far;"),
        })
        {
            if (isOf && Maybe(0.09) && name is not ("gl_FrontFacing" or "gl_DepthRange"))
                head.Append($"invariant {name};\n");
            if (isOf && Maybe(0.12) && statement.Length > 0)
                Add(statement);
        }

        foreach (Item varying in Mix(varyings))
        {
            head.Append($"{(varying.IsInvariant ? "invariant " : "")}varying {varying.Declaration};\n");
            if (Maybe(0.25))
                continue;
            Add(isVertex ? $"{varying.Name}{Element(varying)} = {varying.Type}({sum});" : $"{sum} += {Read(varying)};");
        }

        // Two uniforms can have the same structure, and then it is defined once.
        var defined = new Dictionary<string, string>();
        foreach (Item uniform in Mix(uniforms))
        {
            Item own = uniform;
            if (own is { Fields: not null, HasTypeName: true })
            {
                while (defined.TryGetValue(own.Type, out string? before) && before != own.Definition)
                    own = own with { Type = own.Type + "z" };
                if (defined.TryAdd(own.Type, own.Definition))
                    head.Append($"{own.Definition};\n");
            }

            head.Append($"uniform {own.Declaration};\n");
            if (Maybe(0.7))
                Add($"{sum} += {Read(own)};");
        }

        return $"{head}void never() {{ {never} }}\nvoid main() {{\n  {(isVertex ? "gl_Position = vec4(1.0);" : "gl_FragColor = vec4(1.0);")}\n{body}}}\n";
    }

    private string Element(Item item) => item.Size > 0 ? $"[{_random.Next(item.Size)}]" : "";

    /// <summary>One number out of a variable.</summary>
    private string Read(Item item, string? path = null)
    {
        string name = (path ?? item.Name) + Element(item);
        if (item.Fields is not null)
        {
            Item chosen = Pick(item.Fields);
            return Read(chosen, $"{name}.{chosen.Name}");
        }

        return item.Type switch
        {
            "float" => name,
            "vec2" => name + ".x",
            "vec3" => name + ".y",
            "vec4" => name + ".w",
            "mat2" => name + "[1].x",
            "mat3" => name + "[2].y",
            "mat4" => name + "[3].z",
            "int" or "bool" => $"float({name})",
            "sampler2D" => $"texture2D({name}, vec2(0.0)).x",
            "samplerCube" => $"textureCube({name}, vec3(0.0)).x",
            _ => $"float({name}.x)",
        };
    }
}
