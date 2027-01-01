using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Answers questions about shaders, one on each line, for the comparison with Chromium
/// (<c>both-sides.mjs</c>). A question names a random case, or it brings a changed text of one, or it brings a
/// shader of its own:
/// <code>
/// {"kind":"Words","number":7}
/// {"kind":"Words","number":7,"text":"void main() { }"}
/// {"kind":"Words","stage":"Vertex","text":"void main() { }"}
/// {"kind":"Drawing","number":7,"draws":true}
/// </code>
/// The last one also wants to know what Mesa draws from the page's text and from ours.
/// </summary>
internal static class FuzzAnswers
{
    private static readonly Dictionary<uint, string> Types = new()
    {
        [0x1406] = "float", [0x8B50] = "vec2", [0x8B51] = "vec3", [0x8B52] = "vec4", [0x1404] = "int", [0x8B53] = "ivec2", [0x8B54] = "ivec3", [0x8B55] = "ivec4",
        [0x8B56] = "bool", [0x8B57] = "bvec2", [0x8B58] = "bvec3", [0x8B59] = "bvec4", [0x8B5A] = "mat2", [0x8B5B] = "mat3", [0x8B5C] = "mat4", [0x8B5E] = "sampler2D", [0x8B60] = "samplerCube",
    };

    private static readonly (GlslExtensions Extension, string Name)[] Extensions =
    [
        (GlslExtensions.StandardDerivatives, "OES_standard_derivatives"), (GlslExtensions.FragmentDepth, "EXT_frag_depth"),
        (GlslExtensions.ShaderTextureLod, "EXT_shader_texture_lod"), (GlslExtensions.DrawBuffers, "WEBGL_draw_buffers"),
    ];

    public static int Run()
    {
        Console.WriteLine("ready");
        while (Console.ReadLine() is { Length: > 0 } line)
        {
            using JsonDocument question = JsonDocument.Parse(line);
            JsonElement root = question.RootElement;
            FuzzKind kind = Enum.Parse<FuzzKind>(root.GetProperty("kind").GetString()!);
            FuzzCase made = root.TryGetProperty("stage", out JsonElement stage)
                ? new FuzzCase(kind, 0, Enum.Parse<GlslStage>(stage.GetString()!), GlslExtensions.None, "")
                : FuzzCase.Make(kind, root.GetProperty("number").GetInt64());
            if (root.TryGetProperty("text", out JsonElement text))
                made = made with { Text = text.GetString()! };
            JsonObject answer;
            try
            {
                answer = Answer(made);
                if (root.TryGetProperty("draws", out _) && OpenGlDriver.IsAvailable)
                    answer["mesa"] = Draw(made.Text);
            }
            catch (Exception exception)
            {
                answer = new JsonObject { ["exception"] = exception.ToString() };
            }

            answer["text"] = made.Text;
            answer["stage"] = made.Stage.ToString();
            answer["extensions"] = new JsonArray([.. Extensions.Where(known => made.Extensions.HasFlag(known.Extension)).Select(known => JsonValue.Create(known.Name))]);
            Console.WriteLine(answer.ToJsonString());
        }

        return 0;
    }

    private static JsonArray Draw(string text)
    {
        // An old shader draws into every buffer of the driver, and a new one only into the first.
        static JsonNode First(string colors) => string.Join(' ', colors.Split(" | ").Select(color => color.Split(' ')[0]));
        OpenGlDriver driver = OpenGlDriver.Open(isDesktop: false);
        (string vertex, string? fragment) = FuzzCase.Split(text);
        GlslTranslation Translate(GlslStage stage, string source) => GlslFrontEnd.Translate(stage, source, GlslExtensions.None, FuzzCase.Resources);
        GlslProgram program = GlslFrontEnd.Link(Translate(GlslStage.Vertex, vertex), Translate(GlslStage.Fragment, fragment!), FuzzCase.Resources);
        string page = driver.Draw("#version 100\n" + vertex, "#version 100\n" + fragment, RandomShader.Uniforms);
        string ours = driver.Draw(program.VertexSource, program.FragmentSource, [.. RandomShader.Uniforms.Select(set => set.Select(uniform => ("_" + uniform.Name, uniform.Value)).ToArray())]);
        driver.Forget();
        return [First(page), First(ours)];
    }

    private static JsonObject Answer(FuzzCase made)
    {
        // Chromium gets the same shaders as a driver that needs no special care.
        GlslTranslation Translate(GlslStage stage, string source) => GlslFrontEnd.Translate(stage, source, made.Extensions, Reading.ChromiumResources);
        if (made.Kind is not (FuzzKind.Drawing or FuzzKind.Unset or FuzzKind.Wild or FuzzKind.Linking))
        {
            GlslTranslation shader = Translate(made.Stage, made.Text);
            return new JsonObject { ["accepted"] = shader.DriverSource is not null, ["log"] = shader.InfoLog };
        }

        (string vertex, string? fragment) = FuzzCase.Split(made.Text);
        if (fragment is null)
            return new JsonObject { ["accepted"] = false, ["log"] = "there is only one shader" };
        (GlslTranslation first, GlslTranslation second) = (Translate(GlslStage.Vertex, vertex), Translate(GlslStage.Fragment, fragment));
        GlslProgram program = GlslFrontEnd.Link(first, second, Reading.ChromiumResources);
        JsonArray List(IEnumerable<GlslActiveVariable> variables) =>
            new([.. variables.Select(variable => $"{Types[variable.Type]} {variable.Name} {variable.Size}").Order(StringComparer.Ordinal).Select(text => JsonValue.Create(text))]);
        return new JsonObject
        {
            ["compiled"] = first.DriverSource is not null && second.DriverSource is not null,
            ["accepted"] = program.IsLinked,
            ["log"] = first.InfoLog + second.InfoLog + program.InfoLog,
            ["vertex"] = program.VertexSource,
            ["fragment"] = program.FragmentSource,
            ["attributes"] = List(program.Attributes),
            ["uniforms"] = List(program.Uniforms),
        };
    }
}
