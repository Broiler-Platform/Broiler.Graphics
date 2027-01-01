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
/// The last one also wants to know what Mesa draws from the page's text and from ours. With <c>"webgl":2</c>, all of
/// these are for WebGL 2.
/// </summary>
internal static class FuzzAnswers
{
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
            bool isWebGL2 = root.TryGetProperty("webgl", out JsonElement version) && version.GetInt32() == 2;
            FuzzCase made = root.TryGetProperty("stage", out JsonElement stage)
                ? new FuzzCase(kind, 0, Enum.Parse<GlslStage>(stage.GetString()!), GlslExtensions.None, "", isWebGL2)
                : FuzzCase.Make(kind, root.GetProperty("number").GetInt64(), isWebGL2);
            if (root.TryGetProperty("text", out JsonElement text))
                made = made with { Text = text.GetString()! };
            JsonObject answer;
            try
            {
                answer = Answer(made);
                if (root.TryGetProperty("draws", out _) && OpenGlDriver.IsAvailable)
                    answer["mesa"] = Draw(made);
            }
            catch (Exception exception)
            {
                answer = new JsonObject { ["exception"] = exception.ToString() };
            }

            if (made.Kind is FuzzKind.Drawing or FuzzKind.Unset)
                answer["sets"] = Sets(made);
            answer["text"] = made.Text;
            answer["stage"] = made.Stage.ToString();
            answer["extensions"] = new JsonArray([.. Extensions.Where(known => made.Extensions.HasFlag(known.Extension)).Select(known => JsonValue.Create(known.Name))]);
            Console.WriteLine(answer.ToJsonString());
        }

        return 0;
    }

    /// <summary>The values of the uniforms, each with its name for the page and for the driver, and the end of the function that sets it.</summary>
    private static JsonArray Sets(FuzzCase made)
    {
        static JsonArray Numbers<T>(IEnumerable<T> numbers) => new([.. numbers.Select(number => JsonValue.Create(number))]);
        static JsonArray Uniform(string name, string driverName, object value) => value switch
        {
            int number => [name, driverName, "1i", number],
            float number => [name, driverName, "1f", number],
            uint[] numbers => [name, driverName, $"{numbers.Length}uiv", Numbers(numbers)],
            float[] { Length: 6 } numbers => [name, driverName, "Matrix3x2fv", Numbers(numbers)],
            float[] numbers => [name, driverName, $"{numbers.Length}fv", Numbers(numbers)],
            _ => [name, driverName, "Block", Numbers(((byte[])value).Select(number => (int)number))],
        };
        return new JsonArray([.. made.Uniforms.Zip(made.UniformsForDriver, (own, ours) => new JsonArray([.. own.Zip(ours, (one, other) => Uniform(one.Name, other.Name, one.Value))]))]);
    }

    private static JsonArray Draw(FuzzCase made)
    {
        // An old shader draws into every buffer of the driver, and a new one only into the first.
        static JsonNode First(string colors) => string.Join(' ', colors.Split(" | ").Select(color => color.Split(' ')[0]));
        OpenGlDriver driver = OpenGlDriver.Open(isDesktop: false);
        (string vertex, string? fragment) = FuzzCase.Split(made.Text);
        GlslProgram program = GlslFrontEnd.Link(made.Translate(GlslStage.Vertex, vertex, made.OwnResources), made.Translate(GlslStage.Fragment, fragment!, made.OwnResources), made.OwnResources);
        string head = made.IsWebGL2 ? "" : "#version 100\n";
        string ours = driver.Draw(program.VertexSource, program.FragmentSource, made.UniformsForDriver);
        string page = FuzzCase.ExchangesArrays(program) ? FuzzRun.DrawPageAlone(made) : driver.Draw(head + vertex, head + fragment, made.Uniforms);
        driver.Forget();
        return [First(page), First(ours)];
    }

    private static JsonObject Answer(FuzzCase made)
    {
        // Chromium gets the same shaders as a driver that needs no special care.
        GlslResources resources = Reading.ResourcesFor(made.IsWebGL2);
        GlslTranslation Translate(GlslStage stage, string source) => made.Translate(stage, source, resources);
        if (made.Kind is not (FuzzKind.Drawing or FuzzKind.Unset or FuzzKind.Wild or FuzzKind.Linking))
        {
            GlslTranslation shader = Translate(made.Stage, made.Text);
            return new JsonObject { ["accepted"] = shader.DriverSource is not null, ["log"] = shader.InfoLog };
        }

        (string vertex, string? fragment) = FuzzCase.Split(made.Text);
        if (fragment is null)
            return new JsonObject { ["accepted"] = false, ["log"] = "there is only one shader" };
        (GlslTranslation first, GlslTranslation second) = (Translate(GlslStage.Vertex, vertex), Translate(GlslStage.Fragment, fragment));
        GlslProgram program = GlslFrontEnd.Link(first, second, resources);
        static JsonArray List(IEnumerable<string> texts) => new([.. texts.Order(StringComparer.Ordinal).Select(text => JsonValue.Create(text))]);
        return new JsonObject
        {
            ["compiled"] = first.DriverSource is not null && second.DriverSource is not null,
            ["accepted"] = program.IsLinked,
            ["log"] = first.InfoLog + second.InfoLog + program.InfoLog,
            ["vertex"] = program.VertexSource,
            ["fragment"] = program.FragmentSource,
            ["attributes"] = List(program.Attributes.Select(LinkerTests.Describe)),
            ["uniforms"] = List(program.Uniforms.Select(uniform => LinkerTests.Describe(uniform, program.Blocks))),
            ["blocks"] = List(program.Blocks.Select(LinkerTests.Describe)),
        };
    }
}
