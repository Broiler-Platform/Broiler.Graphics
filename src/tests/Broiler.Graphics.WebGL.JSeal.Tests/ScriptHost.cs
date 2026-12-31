using Broiler.Graphics.Tests.Shared;
using Broiler.JSeal;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// A realm with the binding and what the scripts in this folder expect from whoever runs them. In Chromium,
/// record.mjs and compare.mjs supply the same.
/// </summary>
internal sealed class ScriptHost : IDisposable
{
    private const uint InvalidOperation = 0x0502;

    private readonly List<WebGLContext> _contexts = [];

    public ScriptHost(string engine, WebGLDevice device)
    {
        Realm = Engines.CreateRealm(engine);
        Binding = WebGLBinding.Install(Realm);

        // newContext(attributes, width, height). All three can be left out.
        Define("newContext", (in call) =>
        {
            int width = call.Length > 1 ? (int)call[1].AsNumber : 8;
            int height = call.Length > 2 ? (int)call[2].AsNumber : 8;
            if (!device.TryCreateContext(Attributes(call[0]), width, height, out WebGLContext? gl, out string diagnostic, Budget))
                throw new InvalidOperationException(diagnostic);
            _contexts.Add(gl);
            gl.ErrorRecorded += message => ErrorRecorded?.Invoke(message);
            return Binding.Wrap(gl);
        });

        // The core refuses to draw vertices that do not exist. Chromium makes something up.
        Define("outside", (in call) =>
            JsValue.String(Binding.TryGetContext(call[0], out WebGLContext? gl) && gl.GetError() is var error and not InvalidOperation ? $"error {error}" : "allowed"));
    }

    /// <summary>What the core says about wrong calls, and about surprises of the driver.</summary>
    public event Action<string>? ErrorRecorded;

    /// <summary>What the contexts of the script may use, or null for the budget of the device.</summary>
    public WebGLBudget? Budget { get; set; }

    public IJsRealm Realm { get; }

    public WebGLBinding Binding { get; }

    /// <summary>The contexts that the script has asked for since the last clean-up.</summary>
    public IReadOnlyList<WebGLContext> Contexts => _contexts;

    public void Define(string name, JsNativeFunction body) => Realm.DefineValue(Realm.Global, name, Realm.NewMethod(name, body));

    public void Run(string file) => Realm.EvaluateHostScript(Engines.Read(file), file);

    /// <summary>Calls a function of the script and gives back its text.</summary>
    public string Call(string function, params ReadOnlySpan<JsValue> arguments) =>
        Realm.Invoke(Realm.GetProperty(Realm.Global, function), JsValue.Undefined, arguments).AsString!;

    /// <summary>Disposes of the contexts. Errors of the driver that the script did not ask for come out here.</summary>
    public void CleanUp()
    {
        foreach (WebGLContext gl in _contexts)
        {
            using (WebGLTurn.Enter())
            {
                while (gl.GetError() != 0)
                {
                }
            }

            gl.Dispose();
        }

        _contexts.Clear();
    }

    public void Dispose()
    {
        CleanUp();
        Realm.Dispose();
    }

    /// <summary>The usual ones for a test: no smooth edges, a stencil buffer, and the picture stays.</summary>
    private WebGLContextAttributes Attributes(JsValue given)
    {
        return new WebGLContextAttributes
        {
            Alpha = Get("alpha", true),
            Depth = Get("depth", true),
            Stencil = Get("stencil", true),
            Antialias = Get("antialias", false),
            PremultipliedAlpha = Get("premultipliedAlpha", true),
            PreserveDrawingBuffer = Get("preserveDrawingBuffer", true),
        };

        bool Get(string name, bool otherwise) => given.IsObject && Realm.HasProperty(given, name) ? Realm.ToBoolean(Realm.GetProperty(given, name)) : otherwise;
    }
}
