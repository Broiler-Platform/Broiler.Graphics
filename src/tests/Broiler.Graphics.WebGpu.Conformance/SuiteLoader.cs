using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Broiler.JSeal;

namespace Broiler.Graphics.WebGpu.Conformance;

/// <summary>Loads files of the suite into one realm, by a module system as small as the suite needs: require() of relative paths.</summary>
internal sealed class SuiteLoader : IDisposable
{
    private readonly IJsRealm _realm;
    private readonly string _folder;
    private readonly Dictionary<string, JsValue> _modules = [];
    private readonly JsValue _countTests;

    public SuiteLoader(IJsEngineProvider engine, string folder)
    {
        _folder = folder;
        _realm = engine.CreateRealm(JsRealmOptions.Default);

        // What the files touch while they load, beyond ECMAScript. No test runs yet, so none of it has to work.
        _realm.EvaluateHostScript("""
            globalThis.self = globalThis;
            globalThis.navigator ??= {};
            globalThis.performance ??= { now: () => 0 };
            globalThis.console ??= { log() {}, warn() {}, error() {} };
            for (const name of ['setTimeout', 'clearTimeout', 'setInterval', 'clearInterval', 'queueMicrotask'])
              globalThis[name] ??= () => 0;
            """, "host:globals");

        // WebGPU has its constants in namespaces such as GPUBufferUsage. Until the binding brings them, the suite's own copy will do.
        JsValue define = _realm.EvaluateHostScript("""
            (({ GPUConst }) => {
              for (const [name, values] of Object.entries(GPUConst)) globalThis['GPU' + name] ??= values;
            })
            """, "host:constants");
        _realm.Invoke(define, JsValue.Undefined, [Require(Path.Combine(folder, "webgpu", "constants.js"))]);

        _countTests = _realm.EvaluateHostScript("(({ g }) => { let count = 0; for (const test of g.iterate()) count++; return count; })", "host:count");
    }

    /// <summary>Loads a file and answers how many tests it registers.</summary>
    public int CountTests(string file) =>
        (int)_realm.ToNumber(_realm.Invoke(_countTests, JsValue.Undefined, [Require(Path.Combine(_folder, file))]));

    /// <summary>Calls a function with what files of the suite export, and answers with the text that it returns.</summary>
    /// <param name="function">A function expression in JavaScript, with a parameter for each file.</param>
    public string Ask(string function, params string[] files) =>
        _realm.ToJsString(_realm.Invoke(_realm.EvaluateHostScript(function, "host:question"), JsValue.Undefined, [.. files.Select(file => Require(Path.Combine(_folder, file)))]));

    /// <summary>
    /// Whether the realm still does anything. JSeal has no word for a realm that has ended, as one on the VM does when it has used
    /// up its allowance: calls fail from then on, in ways that differ from engine to engine. So this asks it for something trivial.
    /// </summary>
    public bool IsAlive()
    {
        try
        {
            _realm.EvaluateHostScript("0", "host:alive");
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>What went wrong, in the words of the script if it was a script that threw.</summary>
    public string Describe(Exception exception)
    {
        if (exception is not JsEngineException { Thrown.IsMissing: false } thrown || !IsAlive())
            return $"{exception.GetType().Name}: {exception.Message}";

        string place = thrown.SourceLabel is null ? "" : $", in {thrown.SourceLabel}{(thrown.SourceLine is { } line ? $" at line {line}" : "")}";
        return _realm.ToJsString(thrown.Thrown) + place;
    }

    public void Dispose() => _realm.Dispose();

    private JsValue Require(string path)
    {
        path = Path.GetFullPath(path);
        if (_modules.TryGetValue(path, out JsValue module))
            return _realm.GetProperty(module, "exports");

        string folder = Path.GetDirectoryName(path)!;
        JsValue exports = _realm.NewObject();
        module = _realm.NewObject();
        _realm.SetProperty(module, "exports", exports);
        JsValue require = _realm.NewMethod("require", (in JsCall call) =>
        {
            string file = Path.Combine(folder, call.Realm.ToJsString(call[0]));
            // The suite asks for one package that it can do without, and catches the error if there is none.
            return File.Exists(file) ? Require(file) : throw call.Realm.Error(JsErrorKind.Error, $"There is no {call.Realm.ToJsString(call[0])}.");
        }, 1);

        // Known before it runs, because modules may need each other. Forgotten if it fails, so that the next one fails the same way.
        _modules[path] = module;
        try
        {
            JsValue body = _realm.EvaluateHostScript($"(function (exports, require, module) {{{File.ReadAllText(path)}\n}})",
                Path.GetRelativePath(_folder, path).Replace('\\', '/'));
            _realm.Invoke(body, JsValue.Undefined, [exports, require, module]);
        }
        catch
        {
            _modules.Remove(path);
            throw;
        }

        return _realm.GetProperty(module, "exports");
    }
}
