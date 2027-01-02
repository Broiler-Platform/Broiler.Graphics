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
/// a success, and nothing that the table does not know (roadmap M3-15 and M8-8).
/// </summary>
internal static class TableTests
{
    private const string None = "none";

    /// <summary>Where the part about WebGL 2 begins: new operations, and those that have other errors there.</summary>
    private const string PartOfWebGL2 = "\n## WebGL 2\n";

    /// <summary>
    /// What Chromium cannot answer: it has no budget, its software driver has no clock, and it restores a context only after
    /// the script has ended.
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
          gl.drawingBufferStorage(0x8058, 1, 1);
          gl.getExtension(isWebGL2 ? "EXT_color_buffer_float" : "EXT_color_buffer_half_float");
          for (var rest = 65536, kept = []; rest >= 1; rest /= 2) {
            kept.push(gl.createBuffer());
            gl.bindBuffer(gl.ARRAY_BUFFER, kept[kept.length - 1]);
            gl.bufferData(gl.ARRAY_BUFFER, rest, gl.STATIC_DRAW);
          }
          gl.drawingBufferStorage(0x881A, 1, 1);
          kept.forEach(function (it) { gl.deleteBuffer(it); });
          if (isWebGL2) {
            var L = gl.TEXTURE_2D_ARRAY;
            gl.bindTexture(T, gl.createTexture());
            gl.bindTexture(L, gl.createTexture());
            gl.renderbufferStorageMultisample(gl.RENDERBUFFER, 4, gl.RGBA8, 1024, 1024);
            gl.texImage3D(L, 0, gl.RGBA8, 256, 256, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
            gl.compressedTexImage3D(L, 0, 0x83F0, 1024, 1024, 1, 0, all);
            gl.texStorage2D(T, 1, gl.RGBA8, 1024, 1024);
            gl.texStorage3D(L, 1, gl.RGBA8, 256, 256, 4);
            var clock = gl.getExtension("EXT_disjoint_timer_query_webgl2"), query = gl.createQuery();
            clock.queryCounterEXT(query, clock.TIMESTAMP_EXT);
            clock.queryCounterEXT(query, clock.TIME_ELAPSED_EXT);
            gl.deleteQuery(query);
            clock.queryCounterEXT(query, clock.TIMESTAMP_EXT);
          }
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
          watch((isWebGL2 ? WebGL2RenderingContext : WebGLRenderingContext).prototype);
        })()
        """;

    /// <summary>The names of all operations that a page can call, with those of the extensions.</summary>
    private const string Operations = """
        (function () {
          var gl = newContext(), prototypes = [Object.getPrototypeOf(gl)], names = [];
          gl.getSupportedExtensions().forEach(function (name) { prototypes.push(Object.getPrototypeOf(gl.getExtension(name))); });
          prototypes.forEach(function (it) {
            Object.getOwnPropertyNames(it).forEach(function (name) {
              if (it !== Object.prototype && name !== "constructor" && typeof Object.getOwnPropertyDescriptor(it, name).value === "function") names.push(name);
            });
          });
          return names.join();
        })()
        """;

    /// <summary>
    /// The cases run on both kinds of context elsewhere, with the same answers. So one kind is enough for so many calls.
    /// </summary>
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (bool isWebGL2 in new[] { false, true })
        {
            tests.Add(($"table: every operation of WebGL {(isWebGL2 ? 2 : 1)} has a case for success and one for each error", () =>
            {
                if (WebGLDevices.Get(WebGLDevices.Kinds[0]) is { } device)
                    HasNoGaps(device, isWebGL2);
            }));
        }

        // What WebGL 2 does not take from OpenGL ES 3.0. Each rule has a number there, and here.
        tests.Add(("table: every part of section 6 of WebGL 2 has a case", () =>
        {
            var cases = new CaseList("webgl2/rules", IsWebGL2: true);
            Check.Equal(string.Join(' ', Enumerable.Range(1, 47).Select(part => $"6.{part}")), string.Join(' ', cases.ReadAnswers().Keys.Select(name => name.Split(':')[0])), "parts");
        }));
    }

    private static void HasNoGaps(WebGLDevice device, bool isWebGL2)
    {
        using var host = new ScriptHost(Engines.Names[0], device, isWebGL2);
        string[] operations = host.Realm.EvaluateHostScript(Operations, "operations.js").AsString!.Split(',');
        SortedDictionary<string, SortedSet<string>> table = ReadTable(operations, isWebGL2), seen = new(StringComparer.Ordinal);
        var calls = new Stack<(string Name, bool Counts, bool HasError)>();
        var gaps = new List<string>();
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
            if (parts[1] != name)
                gaps.Add($"{name}: another name in \"{message}\"");
            Note(name, parts[0] switch { "OUT_OF_MEMORY" => "MEMORY", "INVALID_FRAMEBUFFER_OPERATION" => "FRAMEBUFFER", var kind => kind["INVALID_".Length..] });
        };

        host.Realm.EvaluateHostScript(Watch, "watch.js");
        host.Run("cases/helpers.js");

        // The sweeps over all names and all kinds of values show nothing that others do not, and they take long.
        foreach (CaseList list in CaseList.All.Where(list => list.IsWebGL2 == isWebGL2 && list.Topic is not ("names" or "conversions")))
        {
            host.Run($"cases/{list.Script}.js");
            foreach ((string name, JsonNode? answer) in list.ReadAnswers())
            {
                // The others need WebGL 1.
                if (answer is null)
                    continue;

                host.Call("runCase", JsValue.String(name));
                host.CleanUp();
            }
        }

        host.Budget = new WebGLBudget(maxBytes: 80_000, maxContexts: 2);
        host.Realm.EvaluateHostScript(OwnCases, "own.js");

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
    private static SortedDictionary<string, SortedSet<string>> ReadTable(string[] operations, bool isWebGL2)
    {
        string text = Engines.Read("operations.md");
        int middle = text.IndexOf(PartOfWebGL2, StringComparison.Ordinal);
        Check.That(middle > 0, "a part about WebGL 2");
        var table = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        Add(text[..middle], mayReplace: false);
        if (isWebGL2)
        {
            // Some extensions are only for WebGL 1.
            foreach (string operation in table.Keys.Except(operations).ToArray())
                table.Remove(operation);
            Add(text[middle..], mayReplace: true);
        }

        Check.Equal("", string.Join(' ', operations.Except(table.Keys)), "operations that are not in the table");
        Check.Equal("", string.Join(' ', table.Keys.Except(operations)), "operations that exist only in the table");
        return table;

        void Add(string part, bool mayReplace)
        {
            foreach (string line in part.Split('\n'))
            {
                string[] cells = [.. line.Split('|', StringSplitOptions.TrimEntries).Select(cell => cell.Trim('`'))];
                if (cells.Length != 5 || !line.StartsWith("| `", StringComparison.Ordinal))
                    continue;

                // Besides its errors, every operation has to work.
                var kinds = new SortedSet<string>(cells[3].Split(", ").Select(kind => kind.Trim('`')).Append(None), StringComparer.Ordinal);
                if (mayReplace && table.TryGetValue(cells[1], out SortedSet<string>? other))
                    Check.That(!kinds.SetEquals(other), $"'{cells[1]}' stands in both parts, so its errors differ");
                else
                    Check.That(!table.ContainsKey(cells[1]), $"one row for '{cells[1]}'");
                table[cells[1]] = kinds;
            }
        }
    }
}
