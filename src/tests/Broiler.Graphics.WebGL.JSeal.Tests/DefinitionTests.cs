using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.JSeal.Generator;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Scripts find exactly the interfaces that the definition has, with the right properties in the right places (roadmap
/// M5-1). Chromium is asked the same, so a mistake in reading the definition cannot hide.
/// </summary>
internal static class DefinitionTests
{
    /// <summary>
    /// Chromium has a constant that is not in the definition, and an operation that is still a proposal. A new attribute
    /// is missing. Its objects for extensions have other names, and three operations of one of them have an argument
    /// that can be left out.
    /// </summary>
    private static readonly string[] s_differences =
    [
        "interfaces.WebGLRenderingContext.object.RGB8", "interfaces.WebGLRenderingContext.prototype.RGB8", "interfaces.WebGLRenderingContext.prototype.texElementSubImage2D",
        "interfaces.WebGL2RenderingContext.prototype.texElementSubImage2D", "interfaces.WebGLObject.prototype.label",
        "extensions.OES_vertex_array_object.prototype.bindVertexArrayOES", "extensions.OES_vertex_array_object.prototype.deleteVertexArrayOES",
        "extensions.OES_vertex_array_object.prototype.isVertexArrayOES",
    ];

    /// <summary>What the software driver that Chromium brings along does not have.</summary>
    private static readonly string[] s_notInChromium = ["EXT_disjoint_timer_query_webgl2", "EXT_texture_norm16", "KHR_parallel_shader_compile"];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("definition: the generated file is what the generator writes", () => Check.That(
            BindingWriter.Write(ReadDefinition(), Engines.Read("sources.json")) == Engines.Read("WebGLBinding.Interfaces.g.cs").ReplaceLineEndings("\n"),
            "the file to be up to date. Run src/generators/Broiler.Graphics.WebGL.JSeal.Generator")));
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"definition: {engine} has all interfaces, and nothing else", device => HasAll(engine, device));

            // Only the driver of a phone has the last extension.
            if (!OperatingSystem.IsWindows())
                tests.Add(($"definition: {engine} on a phone", () => OnPhone(engine)));
        }
    }

    public static WebIdl ReadDefinition() => WebIdl.Read(Engines.Read("webgl.idl"), Engines.Read("webgl2.idl"), Engines.Read("extensions.idl"));

    private static void OnPhone(string engine)
    {
        if (WebGLDevices.Get(WebGLNativeApi.OpenGLES) is not { } real)
            return;

        StandInDriver.Before(real, out WebGLDevice device, hides: ["GL_EXT_texture_compression_s3tc", "GL_EXT_texture_compression_dxt1", "GL_EXT_texture_compression_s3tc_srgb"]);
        using (device)
        {
            using (WebGLContext gl = device.CreateContext())
            using (WebGLTurn.Enter())
                Check.That(gl.GetSupportedExtensions()!.Contains("WEBGL_compressed_texture_etc"), "the formats of phones");
            HasAll(engine, device);
        }
    }

    private static void HasAll(string engine, WebGLDevice device)
    {
        WebIdl definition = ReadDefinition();
        using IJsRealm realm = Engines.CreateRealm(engine);
        realm.EvaluateHostScript("globalThis.Event = class Event { constructor(type) { this.type = type; } };", "event.js");
        using WebGLContext gl = device.CreateContext();
        using WebGL2Context gl2 = device.CreateWebGL2Context();
        WebGLBinding binding = WebGLBinding.Install(realm);
        realm.EvaluateHostScript(Engines.Read("shape.js"), "shape.js");
        string[] names = [.. definition.Interfaces.Where(it => it.HasObject).Select(it => it.Name)];
        string[] extensions = [.. definition.Interfaces.Where(it => !it.HasObject && it.Parent is null).Select(it => it.Name)];
        string[] offered;
        using (WebGLTurn.Enter())
            offered = [.. gl.GetSupportedExtensions()!.Union(gl2.GetSupportedExtensions()!)];
        Check.Equal("", string.Join(' ', offered.Except(extensions)), "extensions that are not in the definition");
        JsonNode own = JsonNode.Parse(realm.Invoke(realm.GetProperty(realm.Global, "shape"), JsValue.Undefined, [binding.Wrap(gl), binding.Wrap(gl2), ArrayOf(names), ArrayOf(extensions)]).AsString!)!;

        // Not every driver has all extensions.
        string[] missing = [.. extensions.Except(offered)];
        Dictionary<string, string> actual = Flatten(own);
        Compare(Without(missing, Flatten(Describe(definition))), actual, "the definition");

        Dictionary<string, string> chromium = Without(missing, Flatten(JsonNode.Parse(Engines.Read("interface.json"))!));
        chromium.Remove("chromium");
        Check.Equal("", string.Join(' ', s_notInChromium.Where(name => chromium.ContainsKey($"extensions.{name}.parentOfPrototype"))), "extensions that Chromium has now");
        actual = Without(s_notInChromium, actual);
        foreach (string name in s_differences)
        {
            Check.That(chromium.GetValueOrDefault(name) != actual.GetValueOrDefault(name), $"{name} to differ. If Chromium has changed, the list is too long");
            chromium.Remove(name);
            actual.Remove(name);
        }

        foreach (string tag in actual.Keys.Where(name => name.StartsWith("extensions.", StringComparison.Ordinal) && name.EndsWith("(Symbol.toStringTag)", StringComparison.Ordinal)).ToArray())
            chromium[tag] = actual[tag];
        Compare(chromium, actual, "Chromium");

        JsValue ArrayOf(string[] texts) => realm.NewArray([.. texts.Select(JsValue.String)]);

        static Dictionary<string, string> Without(string[] extensions, Dictionary<string, string> entries) =>
            entries.Where(entry => !extensions.Any(name => entry.Key.StartsWith($"extensions.{name}.", StringComparison.Ordinal))).ToDictionary();
    }

    private static void Compare(Dictionary<string, string> expected, Dictionary<string, string> actual, string whose)
    {
        string[] differences = [.. expected.Keys.Union(actual.Keys).Where(name => expected.GetValueOrDefault(name) != actual.GetValueOrDefault(name))
            .Select(name => $"{name}: {actual.GetValueOrDefault(name) ?? "nothing"} and not {expected.GetValueOrDefault(name) ?? "nothing"}")];
        Check.That(differences.Length == 0, $"no differences from {whose}, and not {differences.Length}:\n           {string.Join("\n           ", differences.Take(30))}\n");
    }

    /// <summary>The entries of a tree, each with the names that lead to it.</summary>
    private static Dictionary<string, string> Flatten(JsonNode node)
    {
        var entries = new Dictionary<string, string>();
        Add("", node);
        return entries;

        void Add(string path, JsonNode? it)
        {
            if (it is JsonObject branch)
            {
                foreach ((string name, JsonNode? child) in branch)
                    Add(path.Length == 0 ? name : $"{path}.{name}", child);
            }
            else
                entries.Add(path, it?.ToJsonString() ?? "null");
        }
    }

    /// <summary>What shape.js has to answer, going by the definition and by Web IDL.</summary>
    private static JsonObject Describe(WebIdl definition)
    {
        var interfaces = new JsonObject();
        var extensions = new JsonObject();
        foreach (IdlInterface it in definition.Interfaces)
        {
            IdlPart all = it.Everything;
            IReadOnlyList<IdlArgument>? arguments = all.Members.OfType<IdlConstructor>().SingleOrDefault()?.Arguments;
            int length = arguments?.Count(argument => !argument.IsOptional) ?? 0;
            var prototype = new JsonObject { ["Symbol(Symbol.toStringTag)"] = $"{it.Name} c" };
            foreach (IdlConstant constant in all.Constants)
                prototype[constant.Name] = $"{constant.Value} e";
            foreach (IdlAttribute attribute in all.Attributes)
                prototype[attribute.Name] = $"attribute get {attribute.Name}{(attribute.IsReadOnly ? "" : $", set {attribute.Name} 1")} ec";
            foreach (IGrouping<string, IdlOperation> operation in all.Operations)
                prototype[operation.Key] = $"method {operation.Key} {operation.Min(form => form.Required)} wec";
            if (!it.HasObject)
            {
                extensions[it.Name] = new JsonObject { ["parentOfPrototype"] = true, ["prototype"] = prototype };
                continue;
            }

            prototype["constructor"] = $"method {it.Name} {length} wc";
            var constructor = new JsonObject { ["length"] = $"{length} c", ["name"] = $"{it.Name} c", ["prototype"] = "object -" };
            foreach (IdlConstant constant in all.Constants)
                constructor[constant.Name] = $"{constant.Value} e";
            interfaces[it.Name] = new JsonObject { ["global"] = "wc", ["parent"] = it.Parent, ["parentOfPrototype"] = true, ["object"] = constructor, ["prototype"] = prototype };
        }

        return new JsonObject { ["interfaces"] = interfaces, ["extensions"] = extensions };
    }
}
