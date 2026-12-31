using Broiler.JSeal;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Gives the scripts of one realm <c>WebGLRenderingContext</c> and its relatives. It works with any engine
/// behind Broiler.JSeal.
/// </summary>
/// <remarks>
/// Every call of a script has a <see cref="WebGLTurn"/>. If the host has not opened one, the call opens its
/// own, which is correct but slower. A host whose engine runs scripts on the calling thread should open a
/// turn before each script and each callback.
/// </remarks>
public sealed partial class WebGLBinding
{
    /// <summary>JSeal's contracts have no symbols, so a script has to set this one.</summary>
    private const string TagHelper = """
        (function (prototype, name) { Object.defineProperty(prototype, Symbol.toStringTag, { value: name, configurable: true }); })
        """;

    private const JsPropertyFlags ReadOnly = JsPropertyFlags.Enumerable | JsPropertyFlags.Configurable;

    private readonly IJsRealm _realm;
    private readonly JsValue _setTag;

    /// <summary>What an object of the page stands for. It lives as long as the page has the object.</summary>
    private readonly ConditionalWeakTable<object, object> _natives = [];

    /// <summary>The object of each context, so that a page always sees the same one.</summary>
    private readonly ConditionalWeakTable<WebGLContext, StrongBox<JsValue>> _contexts = [];

    private readonly JsValue _contextPrototype;
    private readonly JsValue _bufferPrototype;
    private readonly JsValue _programPrototype;
    private readonly JsValue _shaderPrototype;
    private readonly JsValue _locationPrototype;

    private WebGLBinding(IJsRealm realm)
    {
        _realm = realm;
        Views = new InterimBufferViews(realm);
        _setTag = realm.EvaluateHostScript(TagHelper, "broiler:webgl/interfaces");

        (JsValue context, _contextPrototype) = DefineInterface("WebGLRenderingContext");
        foreach ((string name, uint value) in WebGLConstants.All)
        {
            realm.DefineValue(context, name, JsValue.Number(value), JsPropertyFlags.Enumerable);
            realm.DefineValue(_contextPrototype, name, JsValue.Number(value), JsPropertyFlags.Enumerable);
        }

        DefineOperations();

        (JsValue Constructor, JsValue Prototype) parent = DefineInterface("WebGLObject");
        _bufferPrototype = DefineInterface("WebGLBuffer", parent).Prototype;
        _programPrototype = DefineInterface("WebGLProgram", parent).Prototype;
        _shaderPrototype = DefineInterface("WebGLShader", parent).Prototype;
        _locationPrototype = DefineInterface("WebGLUniformLocation").Prototype;
    }

    internal IJsBufferViews Views { get; }

    /// <summary>
    /// Defines the interfaces on the global object of a realm. This has to happen before the first script of
    /// the page runs, and once for each realm.
    /// </summary>
    public static WebGLBinding Install(IJsRealm realm)
    {
        ArgumentNullException.ThrowIfNull(realm);
        return new WebGLBinding(realm);
    }

    /// <summary>
    /// The object with which a script draws. It is what <c>canvas.getContext("webgl")</c> should answer, and
    /// the same one every time.
    /// </summary>
    public JsValue Wrap(WebGLContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!_contexts.TryGetValue(context, out StrongBox<JsValue>? wrapper))
            _contexts.Add(context, wrapper = new StrongBox<JsValue>(Wrap(context, _contextPrototype)));
        return wrapper.Value;
    }

    /// <summary>The context behind an object of the page, or false if there is none.</summary>
    public bool TryGetContext(JsValue value, [NotNullWhen(true)] out WebGLContext? context) => TryGet(value, out context);

    internal bool TryGet<T>(JsValue value, [NotNullWhen(true)] out T? native) where T : class
    {
        native = value.ObjectIdentity is { } identity && _natives.TryGetValue(identity, out object? found) ? found as T : null;
        return native is not null;
    }

    private JsValue Wrap(object native, JsValue prototype)
    {
        JsValue wrapper = _realm.NewObject();
        _realm.SetPrototype(wrapper, prototype);
        _natives.Add(wrapper.ObjectIdentity!, native);
        return wrapper;
    }

    /// <summary>Defines an interface that nobody can construct. The properties are as Web IDL wants them.</summary>
    private (JsValue Constructor, JsValue Prototype) DefineInterface(string name, (JsValue Constructor, JsValue Prototype) parent = default)
    {
        JsValue constructor = _realm.NewConstructor(name, static (in JsCall call) => throw call.Realm.Error(JsErrorKind.TypeError, "Illegal constructor"));
        JsValue prototype = _realm.GetProperty(constructor, "prototype");
        _realm.DefineValue(constructor, "prototype", prototype, JsPropertyFlags.None);
        if (parent.Prototype.IsObject)
        {
            _realm.SetPrototype(constructor, parent.Constructor);
            _realm.SetPrototype(prototype, parent.Prototype);
        }

        _realm.Invoke(_setTag, JsValue.Undefined, [prototype, JsValue.String(name)]);
        _realm.DefineValue(_realm.Global, name, constructor, JsPropertyFlags.NonEnumerable);
        return (constructor, prototype);
    }
}
