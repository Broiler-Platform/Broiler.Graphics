using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Gives the scripts of one realm <c>WebGLRenderingContext</c> and its relatives. It works with any engine
/// behind Broiler.JSeal.
/// </summary>
/// <remarks>
/// <para>
/// Every call of a script has a <see cref="WebGLTurn"/>. If the host has not opened one, the call opens its
/// own, which is correct but slower. A host whose engine runs scripts on the calling thread should open a
/// turn before each script and each callback.
/// </para>
/// <para>
/// All operations are there. What needs a document is not: the property <c>canvas</c>, the events for a lost
/// context, and images, videos and canvases as the source of a texture (docs/webgl/roadmap.md, M5).
/// </para>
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

    /// <summary>
    /// The object of the page for something of the core. It stays the same as long as the page or the context
    /// has it, so that a page can compare it, and finds what it has written on it.
    /// </summary>
    private readonly ConditionalWeakTable<object, StrongBox<JsValue>> _wrappers = [];

    /// <summary>The prototype for each type of the core that a page gets objects of.</summary>
    private readonly Dictionary<Type, JsValue> _prototypes = [];

    private WebGLBinding(IJsRealm realm)
    {
        _realm = realm;
        Views = new InterimBufferViews(realm);
        Lists = new JsNumberLists(realm);
        _setTag = realm.EvaluateHostScript(TagHelper, "broiler:webgl/interfaces");

        (JsValue context, JsValue prototype) = DefineInterface("WebGLRenderingContext");
        _prototypes.Add(typeof(WebGLContext), prototype);
        foreach ((string name, uint value) in WebGLConstants.All)
        {
            realm.DefineValue(context, name, JsValue.Number(value), JsPropertyFlags.Enumerable);
            realm.DefineValue(prototype, name, JsValue.Number(value), JsPropertyFlags.Enumerable);
        }

        DefineOperations();

        (JsValue Constructor, JsValue Prototype) parent = DefineInterface("WebGLObject");
        _prototypes.Add(typeof(WebGLBuffer), DefineInterface("WebGLBuffer", parent).Prototype);
        _prototypes.Add(typeof(WebGLFramebuffer), DefineInterface("WebGLFramebuffer", parent).Prototype);
        _prototypes.Add(typeof(WebGLProgram), DefineInterface("WebGLProgram", parent).Prototype);
        _prototypes.Add(typeof(WebGLRenderbuffer), DefineInterface("WebGLRenderbuffer", parent).Prototype);
        _prototypes.Add(typeof(WebGLShader), DefineInterface("WebGLShader", parent).Prototype);
        _prototypes.Add(typeof(WebGLTexture), DefineInterface("WebGLTexture", parent).Prototype);
        _prototypes.Add(typeof(WebGLUniformLocation), DefineInterface("WebGLUniformLocation").Prototype);

        JsValue activeInfo = DefineInterface("WebGLActiveInfo").Prototype;
        _prototypes.Add(typeof(WebGLActiveInfo), activeInfo);
        DefineAttribute<WebGLActiveInfo>(activeInfo, "size", static it => JsValue.Number(it.Size));
        DefineAttribute<WebGLActiveInfo>(activeInfo, "type", static it => JsValue.Number(it.Type));
        DefineAttribute<WebGLActiveInfo>(activeInfo, "name", static it => JsValue.String(it.Name));

        JsValue precision = DefineInterface("WebGLShaderPrecisionFormat").Prototype;
        _prototypes.Add(typeof(WebGLShaderPrecisionFormat), precision);
        DefineAttribute<WebGLShaderPrecisionFormat>(precision, "rangeMin", static it => JsValue.Number(it.RangeMin));
        DefineAttribute<WebGLShaderPrecisionFormat>(precision, "rangeMax", static it => JsValue.Number(it.RangeMax));
        DefineAttribute<WebGLShaderPrecisionFormat>(precision, "precision", static it => JsValue.Number(it.Precision));

        _vertexArrayParent = parent;
    }

    internal IJsBufferViews Views { get; }

    internal JsNumberLists Lists { get; }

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
        return ToJs(context);
    }

    /// <summary>The context behind an object of the page, or false if there is none.</summary>
    public bool TryGetContext(JsValue value, [NotNullWhen(true)] out WebGLContext? context) => TryGet(value, out context);

    internal bool TryGet<T>(JsValue value, [NotNullWhen(true)] out T? native) where T : class
    {
        native = value.ObjectIdentity is { } identity && _natives.TryGetValue(identity, out object? found) ? found as T : null;
        return native is not null;
    }

    /// <summary>The object of the page for something of the core, or null for nothing.</summary>
    private JsValue ToJs(object? native)
    {
        if (native is null)
            return JsValue.Null;
        if (_wrappers.TryGetValue(native, out StrongBox<JsValue>? known))
            return known.Value;

        JsValue wrapper = _realm.NewObject();
        _realm.SetPrototype(wrapper, native is WebGLExtension extension ? PrototypeOf(extension) : PrototypeOf(native.GetType()));
        _natives.Add(wrapper.ObjectIdentity!, native);
        _wrappers.Add(native, new StrongBox<JsValue>(wrapper));
        return wrapper;
    }

    private JsValue ToJs(WebGLValue value) => value.Kind switch
    {
        WebGLValueKind.Boolean => JsValue.Boolean(value.AsBoolean),
        WebGLValueKind.Number => JsValue.Number(value.AsNumber),
        WebGLValueKind.String => JsValue.String(value.AsString),
        WebGLValueKind.Object => ToJs(value.AsObject),
        WebGLValueKind.Booleans => _realm.NewArray([.. value.AsBooleans.Select(JsValue.Boolean)]),
        WebGLValueKind.Integers => Lists.Create(value.AsIntegers),
        WebGLValueKind.UnsignedIntegers => Lists.Create(value.AsUnsignedIntegers),
        WebGLValueKind.Floats => Lists.Create(value.AsFloats),
        _ => JsValue.Null,
    };

    /// <summary>A copy of a dictionary, with its members in the order of the alphabet, as Web IDL says.</summary>
    private JsValue ToJs(WebGLContextAttributes? attributes)
    {
        if (attributes is null)
            return JsValue.Null;

        JsValue copy = _realm.NewObject();
        Add("alpha", JsValue.Boolean(attributes.Alpha));
        Add("antialias", JsValue.Boolean(attributes.Antialias));
        Add("depth", JsValue.Boolean(attributes.Depth));
        Add("desynchronized", JsValue.Boolean(attributes.Desynchronized));
        Add("failIfMajorPerformanceCaveat", JsValue.Boolean(attributes.FailIfMajorPerformanceCaveat));
        Add("powerPreference", JsValue.String(attributes.PowerPreference switch
        {
            WebGLPowerPreference.LowPower => "low-power",
            WebGLPowerPreference.HighPerformance => "high-performance",
            _ => "default",
        }));
        Add("premultipliedAlpha", JsValue.Boolean(attributes.PremultipliedAlpha));
        Add("preserveDrawingBuffer", JsValue.Boolean(attributes.PreserveDrawingBuffer));
        Add("stencil", JsValue.Boolean(attributes.Stencil));
        return copy;

        void Add(string name, JsValue value) => _realm.DefineValue(copy, name, value);
    }

    private JsValue PrototypeOf(Type type) => _prototypes.TryGetValue(type, out JsValue prototype) ? prototype
        : throw new InvalidOperationException($"Scripts have no interface for {type.Name}.");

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

        SetTag(prototype, name);
        _realm.DefineValue(_realm.Global, name, constructor, JsPropertyFlags.NonEnumerable);
        return (constructor, prototype);
    }

    private void SetTag(JsValue prototype, string name) => _realm.Invoke(_setTag, JsValue.Undefined, [prototype, JsValue.String(name)]);

    private void DefineAttribute<T>(JsValue prototype, string name, Func<T, JsValue> read) where T : class =>
        _realm.DefineAccessor(prototype, name, (in call) => read(Receiver<T>(call)), null, ReadOnly);

    /// <summary>
    /// A page can take a method and call it on anything. Only the right kind of object will do, and not even one
    /// that inherits from it.
    /// </summary>
    private T Receiver<T>(in JsCall call) where T : class =>
        TryGet(call.This, out T? it) ? it : throw call.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");
}
