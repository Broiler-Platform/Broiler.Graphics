using Broiler.Graphics.Imaging;
using Broiler.Graphics.Tests.Shared;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// A realm with the binding and what the scripts in this folder expect from whoever runs them. In Chromium,
/// record.mjs and compare.mjs supply the same. Canvases and images are plain objects here. This class knows what they
/// stand for.
/// </summary>
internal sealed class ScriptHost : IWebGLScriptHost, IDisposable
{
    private const uint InvalidOperation = 0x0502;

    private static readonly Dictionary<string, WebGLImage> s_images = ReadImages();

    private readonly WebGLDevice _device;
    private readonly List<WebGLContext> _contexts = [];
    private readonly ConditionalWeakTable<object, WebGLContext> _canvases = [];
    private readonly ConditionalWeakTable<object, WebGLImage> _images = [];
    private (int Width, int Height) _size;
    private string _diagnostic = "";

    /// <param name="isWebGL2">Whether <c>newContext</c> gives contexts for WebGL 2.</param>
    public ScriptHost(string engine, WebGLDevice device, bool isWebGL2 = false)
    {
        _device = device;
        Realm = Engines.CreateRealm(engine);
        Binding = WebGLBinding.Install(Realm, this);

        // The version of WebGL of every context that the script gets
        Realm.DefineValue(Realm.Global, "isWebGL2", JsValue.Boolean(isWebGL2));

        // newContext(attributes, width, height). All three can be left out.
        Define("newContext", (in call) =>
        {
            _size = (call.Length > 1 ? (int)call[1].AsNumber : 8, call.Length > 2 ? (int)call[2].AsNumber : 8);
            JsValue gl = Binding.GetContext(Realm.NewObject(), isWebGL2 ? "webgl2" : "webgl", Options(call[0]));
            return gl.IsNull ? throw new InvalidOperationException(_diagnostic) : gl;
        });

        // The core refuses to draw vertices that do not exist. Chromium makes something up. The core also lets a driver do
        // that, if the vertices have indices and the driver keeps to its buffers.
        Define("outside", (in call) =>
        {
            using WebGLTurn turn = WebGLTurn.EnterCall();
            uint error = Binding.TryGetContext(call[0], out WebGLContext? gl) ? gl.GetError() : InvalidOperation;
            return JsValue.String(error == InvalidOperation || (error == 0 && Realm.ToBoolean(call[1])) ? "allowed" : $"error {error}");
        });

        // The functions of images.js
        Define("image", (in call) => NewImage(s_images[call[0].AsString!]));
        foreach (string name in new[] { "imageData", "paint" })
        {
            Define(name, (in call) =>
            {
                (int width, int height) = ((int)call[0].AsNumber, (int)call[1].AsNumber);
                byte[] bytes = [.. Binding.Lists.ReadIntegers(call[2])!.Select(value => (byte)value)];
                return NewImage(new WebGLImage { Picture = bytes.Length == 0 ? null : new BBitmap(width, height, bytes), IsOriginClean = true });
            });
        }

        // An engine without a document has no such class.
        Realm.DefineValue(Realm.Global, "DOMException", Realm.NewConstructor("DOMException", (in call) =>
        {
            JsValue it = Realm.NewObject();
            Realm.DefineValue(it, "message", call[0]);
            Realm.DefineValue(it, "name", call[1]);
            return it;
        }, 2));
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
        Binding.Dispose();
        Realm.Dispose();
    }

    // ---- what a document does ----------------------------------------------------------------------

    public bool TryCreateContext(JsValue canvas, WebGLContextAttributes attributes, bool isWebGL2, [NotNullWhen(true)] out WebGLContext? context, out string diagnostic)
    {
        bool isThere = _device.TryCreate(isWebGL2, attributes, _size.Width, _size.Height, out context, out diagnostic, Budget);
        _diagnostic = diagnostic;
        if (context is null)
            return false;

        _contexts.Add(context);
        _canvases.Add(canvas.ObjectIdentity!, context);
        context.ErrorRecorded += message => ErrorRecorded?.Invoke(message);
        return isThere;
    }

    public bool TryGetImage(JsValue value, [NotNullWhen(true)] out WebGLImage? image)
    {
        image = value.ObjectIdentity is not { } identity ? null
            : _canvases.TryGetValue(identity, out WebGLContext? context) ? new WebGLImage { Picture = context.CopyDrawingBuffer(), IsOriginClean = true }
            : _images.TryGetValue(identity, out WebGLImage? known) ? known
            : null;
        return image is not null;
    }

    /// <summary>Nobody listens. There are other tests for events.</summary>
    public bool DispatchContextEvent(JsValue canvas, string type, string statusMessage) => false;

    /// <summary>A case is one script. What comes after it is no longer its business.</summary>
    public void QueueTask(Action task, TimeSpan delay)
    {
    }

    private JsValue NewImage(WebGLImage image)
    {
        JsValue it = Realm.NewObject();
        _images.Add(it.ObjectIdentity!, image);
        return it;
    }

    /// <summary>The usual ones for a test: no smooth edges, a stencil buffer, and the picture stays.</summary>
    private JsValue Options(JsValue given)
    {
        JsValue options = Realm.NewObject();
        foreach ((string name, bool value) in new[] { ("alpha", true), ("depth", true), ("stencil", true), ("antialias", false), ("premultipliedAlpha", true), ("preserveDrawingBuffer", true) })
            Realm.DefineValue(options, name, given.IsObject && Realm.HasProperty(given, name) ? Realm.GetProperty(given, name) : JsValue.Boolean(value));
        return options;
    }

    /// <summary>The pictures of images.json, and images that are of no use.</summary>
    private static Dictionary<string, WebGLImage> ReadImages()
    {
        var images = new Dictionary<string, WebGLImage>();
        foreach ((string name, string data) in JsonSerializer.Deserialize<Dictionary<string, string>>(Engines.Read("images.json"))!)
            images.Add(name, new WebGLImage { Picture = BBitmap.Decode(new MemoryStream(Convert.FromBase64String(data))), IsOriginClean = true });
        images.Add("foreign", images["colours"] with { IsOriginClean = false });
        images.Add("video", new WebGLImage { IsOriginClean = true, Unsupported = "HTMLVideoElement" });
        foreach (string name in new[] { "broken", "loading", "empty" })
            images.Add(name, new WebGLImage { IsOriginClean = true });
        return images;
    }
}
