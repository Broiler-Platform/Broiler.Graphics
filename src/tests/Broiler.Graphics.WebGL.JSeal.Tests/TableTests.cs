using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// docs/webgl/operations.md says which errors each operation can give. The cases have to show each of them, and
/// a success, and nothing that the table does not know (roadmap M3-15).
/// </summary>
internal static class TableTests
{
    private const string None = "none";

    /// <summary>
    /// What Chromium cannot answer: it has no budget, and it restores a context only after the script has ended.
    /// </summary>
    private const string OwnCases = """
        (function () {
          var gl = newContext(), all = new Uint8Array(1 << 19), T = gl.TEXTURE_2D;
          gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
          gl.bufferData(gl.ARRAY_BUFFER, 100000, gl.STATIC_DRAW);
          gl.bindRenderbuffer(gl.RENDERBUFFER, gl.createRenderbuffer());
          gl.renderbufferStorage(gl.RENDERBUFFER, gl.RGBA4, 1024, 1024);
          gl.bindTexture(T, gl.createTexture());
          gl.texImage2D(T, 0, gl.RGBA, 1024, 1024, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
          gl.copyTexImage2D(T, 0, gl.RGBA, 0, 0, 1024, 1024, 0);
          gl.compressedTexImage2D(T, 0, gl.getExtension("WEBGL_compressed_texture_s3tc").COMPRESSED_RGB_S3TC_DXT1_EXT, 1024, 1024, 0, all);
          gl.texImage2D(T, 0, gl.RGBA, 128, 128, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
          gl.generateMipmap(T);
          gl.drawingBufferStorage(0x8058, 1024, 1024);
          var ext = gl.getExtension("WEBGL_lose_context");
          ext.loseContext();
          allowRestoring(gl);
          ext.restoreContext();
        })()
        """;

    /// <summary>
    /// Puts a function before every operation that says when it begins and ends. The object of an extension brings
    /// its own operations.
    /// </summary>
    private const string Watch = """
        (function () {
          var known = [];
          function watch(prototype) {
            if (known.indexOf(prototype) >= 0) return;
            known.push(prototype);
            Object.getOwnPropertyNames(prototype).forEach(function (name) {
              var it = Object.getOwnPropertyDescriptor(prototype, name), own = it.value;
              if (typeof own !== "function" || name === "constructor") return;
              it.value = function () {
                var isDone = false;
                begin(name);
                try {
                  var answer = own.apply(this, arguments);
                  isDone = true;
                } finally {
                  end(isDone);
                }
                if (name === "getExtension" && answer) watch(Object.getPrototypeOf(answer));
                return answer;
              };
              Object.defineProperty(prototype, name, it);
            });
          }
          watch(WebGLRenderingContext.prototype);
        })()
        """;

    /// <summary>
    /// The cases run on both kinds of context elsewhere, with the same answers. So one kind is enough for so many calls.
    /// </summary>
    public static void Register(List<(string Name, Action Body)> tests) =>
        tests.Add(("table: every operation has a case for success and one for each error", () =>
        {
            if (WebGLDevices.Get(WebGLDevices.Kinds[0]) is { } device)
                HasNoGaps(device);
        }));

    private static void HasNoGaps(WebGLDevice device)
    {
        SortedDictionary<string, SortedSet<string>> table = ReadTable(), seen = new(StringComparer.Ordinal);
        using var host = new ScriptHost(Engines.Names[0], device);
        var calls = new Stack<(string Name, bool Counts, bool HasError)>();
        host.Define("begin", (in call) =>
        {
            // A lost context does nothing, and that is no success.
            calls.Push((call[0].AsString!, host.Contexts.All(gl => !gl.IsContextLost) || call[0].AsString == "restoreContext", false));
            return JsValue.Undefined;
        });
        host.Define("end", (in call) =>
        {
            (string name, bool counts, bool hasError) = calls.Pop();
            if (counts && !hasError && call[0].AsBoolean)
                Note(name, None);
            return JsValue.Undefined;
        });
        host.Define("allowRestoring", (in call) =>
        {
            Check.That(host.Binding.TryGetContext(call[0], out WebGLContext? gl), "a context");
            gl!.AllowRestoring();
            return JsValue.Undefined;
        });
        host.ErrorRecorded += message =>
        {
            // INVALID_VALUE: viewport: The width is negative.
            string[] parts = message.Split(": ", 3);
            if (parts[0] == "CONTEXT_LOST_WEBGL")
                return;

            (string name, bool counts, bool _) = calls.Pop();
            calls.Push((name, counts, true));
            Check.Equal(name, parts[1], $"operation in \"{message}\"");
            Note(name, parts[0] switch { "OUT_OF_MEMORY" => "MEMORY", "INVALID_FRAMEBUFFER_OPERATION" => "FRAMEBUFFER", var kind => kind["INVALID_".Length..] });
        };

        host.Realm.EvaluateHostScript(Watch, "watch.js");
        host.Run("cases/helpers.js");
        foreach (string topic in OperationTests.Topics)
        {
            host.Run($"cases/{topic}.js");
            foreach ((string name, JsonNode? _) in JsonNode.Parse(Engines.Read($"cases/{topic}.json"))!["answers"]!.AsObject())
            {
                host.Call("runCase", JsValue.String(name));
                host.CleanUp();
            }
        }

        host.Budget = new WebGLBudget(maxBytes: 80_000, maxContexts: 2);
        host.Realm.EvaluateHostScript(OwnCases, "own.js");

        var gaps = new List<string>();
        foreach (string operation in table.Keys.Union(seen.Keys, StringComparer.Ordinal))
        {
            SortedSet<string> wanted = table.GetValueOrDefault(operation) ?? [], found = seen.GetValueOrDefault(operation) ?? [];
            gaps.AddRange(wanted.Except(found).Select(kind => $"{operation}: no case with {(kind == None ? "success" : kind)}"));
            gaps.AddRange(found.Except(wanted).Select(kind => $"{operation}: {(kind == None ? "not" : kind + " is not")} in the table"));
        }

        Check.That(gaps.Count == 0, $"no gaps, and not {gaps.Count}:\n           {string.Join("\n           ", gaps)}\n");

        void Note(string operation, string kind)
        {
            if (!seen.TryGetValue(operation, out SortedSet<string>? kinds))
                seen.Add(operation, kinds = new SortedSet<string>(StringComparer.Ordinal));
            kinds.Add(kind);
        }
    }

    /// <summary>The rows, such as <c>| `scissor` | 5.14.4 | `VALUE` |</c>, with "none" for a success.</summary>
    private static SortedDictionary<string, SortedSet<string>> ReadTable()
    {
        var table = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (string line in Engines.Read("operations.md").Split('\n'))
        {
            string[] cells = [.. line.Split('|', StringSplitOptions.TrimEntries).Select(cell => cell.Trim('`'))];
            if (cells.Length != 5 || !line.StartsWith("| `", StringComparison.Ordinal))
                continue;

            // Besides its errors, every operation has to work.
            table.Add(cells[1], new SortedSet<string>(cells[3].Split(", ").Select(kind => kind.Trim('`')).Append(None), StringComparer.Ordinal));
        }

        IEnumerable<string> operations = DefinitionTests.ReadDefinition().Interfaces.SelectMany(it => it.Operations).Select(operation => operation.Key);
        Check.Equal("", string.Join(' ', operations.Except(table.Keys)), "operations of the definition that are not in the table");
        return table;
    }
}
