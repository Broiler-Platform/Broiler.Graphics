using Broiler.Graphics.Tests.Shared;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// A page without a browser. Its canvases are those of Scripts/page.js, and its event loop is <see cref="RunTasks"/>.
/// This is what a host has to do for the binding, and not more.
/// </summary>
internal sealed class TestPage : IWebGLScriptHost, IDisposable
{
    private readonly WebGLDevice _device;
    private readonly WebGLBudget? _budget;
    private readonly List<(Action Task, TimeSpan Delay)> _tasks = [];

    /// <summary>A browser can keep the context of a canvas here, too. The value must not keep the canvas.</summary>
    private readonly ConditionalWeakTable<object, WebGLContext> _contexts = [];

    private bool _isDisposed;

    public TestPage(string engine, WebGLDevice device, WebGLBudget? budget = null)
    {
        (_device, _budget) = (device, budget);
        Realm = Engines.CreateRealm(engine);
        JsValue host = Realm.NewObject();
        Realm.DefineValue(host, "getContext", Realm.NewMethod("getContext", (in call) => Binding!.GetContext(call[0], call[1].AsString!, call[2])));
        Realm.DefineValue(host, "resize", Realm.NewMethod("resize", (in call) =>
        {
            if (_contexts.TryGetValue(call[0].ObjectIdentity!, out WebGLContext? context))
                context.Resize((int)call[1].AsNumber, (int)call[2].AsNumber);
            return JsValue.Undefined;
        }));
        Realm.Invoke(Realm.EvaluateHostScript(Engines.Read("page.js"), "page.js"), JsValue.Undefined, [host]);

        // The events of the document are there, so the binding finds them.
        Binding = WebGLBinding.Install(Realm, this);
        Run("""
            function newCanvas(width, height) { var it = new HTMLCanvasElement(); it.width = width; it.height = height; return it; }
            """);
    }

    public IJsRealm Realm { get; }

    public WebGLBinding Binding { get; }

    /// <summary>Whether the page gets no contexts, as on a computer without a graphics driver.</summary>
    public bool HasNoContexts { get; set; }

    /// <summary>Whether the host does not say where a script begins and ends. Then each call has a turn of its own.</summary>
    public bool HasNoTurns { get; set; }

    /// <summary>How long the page has waited for its tasks.</summary>
    public TimeSpan Waited { get; private set; }

    /// <summary>Runs a script of the page, and answers with its last value as a text.</summary>
    public string Run(string script) => Finish(() => Realm.ToJsString(Realm.EvaluateClassicScript(script, "page")));

    public string Call(string function, params JsValue[] arguments) =>
        Finish(() => Realm.ToJsString(Realm.Invoke(Realm.GetProperty(Realm.Global, function), JsValue.Undefined, arguments)));

    /// <summary>Runs everything that waits, and what that brings with it. Time passes as fast as one likes.</summary>
    /// <param name="most">How many tasks at most.</param>
    /// <returns>How many tasks there were.</returns>
    public int RunTasks(int most = int.MaxValue)
    {
        int count = 0;
        while (count < most && TakeTask(out (Action Task, TimeSpan Delay) next))
        {
            count++;
            Waited += next.Delay;
            Finish(() =>
            {
                next.Task();
                return 0;
            });
        }

        return count;
    }

    public void Dispose()
    {
        Binding.Dispose();
        DisposeOfRealm();
    }

    /// <summary>The scripts go. Tasks of the binding can still be there.</summary>
    public void DisposeOfRealm()
    {
        _isDisposed = true;
        Realm.Dispose();
    }

    public bool TryCreateContext(JsValue canvas, WebGLContextAttributes attributes, bool isWebGL2, [NotNullWhen(true)] out WebGLContext? context, out string diagnostic)
    {
        (context, diagnostic) = (null, "The test does not want one.");
        if (HasNoContexts ||
            !_device.TryCreate(isWebGL2, attributes, SizeOf("width"), SizeOf("height"), out context, out diagnostic, _budget))
        {
            return false;
        }

        _contexts.Add(canvas.ObjectIdentity!, context);
        return true;

        int SizeOf(string name) => (int)Realm.GetProperty(canvas, name).AsNumber;
    }

    public bool TryGetImage(JsValue value, [NotNullWhen(true)] out WebGLImage? image)
    {
        image = null;
        return false;
    }

    public bool DispatchContextEvent(JsValue canvas, string type, string statusMessage)
    {
        JsValue init = Realm.NewObject();
        Realm.DefineValue(init, "cancelable", JsValue.True);
        Realm.DefineValue(init, "statusMessage", JsValue.String(statusMessage));
        JsValue it = Realm.Construct(Realm.GetProperty(Realm.Global, "WebGLContextEvent"), [JsValue.String(type), init]);
        return !Realm.Invoke(Realm.GetProperty(canvas, "dispatchEvent"), canvas, [it]).AsBoolean;
    }

    public void QueueTask(Action task, TimeSpan delay)
    {
        lock (_tasks)
            _tasks.Add((task, delay));
    }

    /// <summary>Runs a task of the page. The promises that it settles belong to the same turn.</summary>
    private T Finish<T>(Func<T> task)
    {
        using (HasNoTurns ? default : WebGLTurn.Enter())
        {
            T result = task();
            if (!_isDisposed)
                Realm.DrainJobs();
            return result;
        }
    }

    private bool TakeTask(out (Action Task, TimeSpan Delay) next)
    {
        lock (_tasks)
        {
            next = _tasks.OrderBy(it => it.Delay).FirstOrDefault();
            return _tasks.Remove(next);
        }
    }
}
