using Broiler.JSeal;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Gives the scripts of one realm <c>WebGLRenderingContext</c>, <c>WebGL2RenderingContext</c> and their relatives. It
/// works with any engine behind Broiler.JSeal.
/// </summary>
/// <remarks>
/// <para>
/// Every call of a script has a <see cref="WebGLTurn"/>. If the host has not opened one, the call opens its
/// own, which is correct but slower. A host whose engine runs scripts on the calling thread should open a
/// turn before each script and each callback. In WebGL 2, queries and fences give their answers only after the script
/// that has asked. Without a turn around it, the binding finds out with <see cref="IWebGLScriptHost.QueueTask"/>.
/// </para>
/// <para>
/// Names, parameters and constants come from the interface definition of WebGL. A generator has written that part.
/// </para>
/// </remarks>
public sealed partial class WebGLBinding : IDisposable
{
    private const JsPropertyFlags ReadOnly = JsPropertyFlags.Enumerable | JsPropertyFlags.Configurable;
    private const string ContextEvent = "WebGLContextEvent";
    private const string OldVertexArray = "WebGLVertexArrayObjectOES";

    private static readonly FrozenDictionary<string, InterfaceDefinition> s_byName = s_definitions.ToFrozenDictionary(it => it.Name);

    /// <summary>Two interfaces are for vertex arrays. This has the one of WebGL 2, and the other one belongs to an extension.</summary>
    private static readonly FrozenDictionary<Type, InterfaceDefinition> s_byType = s_definitions.Where(it => it.Type is not null && it.Name != OldVertexArray).ToFrozenDictionary(it => it.Type!);

    private readonly IJsRealm _realm;
    private readonly JsIntrinsics _intrinsics;

    /// <summary>What an object of the page stands for. It lives as long as the page has the object.</summary>
    private readonly ConditionalWeakTable<object, object> _natives = [];

    /// <summary>
    /// The object of the page for something of the core. It stays the same as long as the page or the context
    /// has it, so that a page can compare it, and finds what it has written on it.
    /// </summary>
    private readonly ConditionalWeakTable<object, StrongBox<JsValue>> _wrappers = [];

    /// <summary>The interfaces that somebody has asked for.</summary>
    private readonly Dictionary<string, (JsValue Constructor, JsValue Prototype)> _interfaces = new(StringComparer.Ordinal);

    private WebGLBinding(IJsRealm realm, IWebGLScriptHost? host)
    {
        _realm = realm;
        Host = host;
        JsIntrinsics? intrinsics = null;
        InOneStep(() =>
        {
            intrinsics = new JsIntrinsics(realm);
            foreach (InterfaceDefinition definition in s_definitions.Where(it => it.HasObject))
                DefineOnGlobal(definition.Name, () => Interface(definition).Constructor);
            if (intrinsics.Event.IsFunction)
                DefineOnGlobal(ContextEvent, () => EventInterface().Constructor);
        });
        _intrinsics = intrinsics!;
        Views = new InterimBufferViews(realm, _intrinsics);
        Lists = new JsNumberLists(realm, _intrinsics);
    }

    internal IWebGLScriptHost? Host { get; }

    /// <summary>How to reach the memory of scripts. Tests put something else here.</summary>
    internal IJsBufferViews Views { get; set; }

    internal JsNumberLists Lists { get; }

    /// <summary>
    /// Defines the interfaces on the global object of a realm. This has to happen before the first script of
    /// the page runs, and once for each realm. It costs next to nothing: an interface gets its members when somebody
    /// asks for it.
    /// </summary>
    /// <param name="host">
    /// The document of the page. Without one, scripts can only use contexts that the host gives them with
    /// <see cref="Wrap"/>, and images cannot become textures. If the document has events, their constructor <c>Event</c>
    /// has to be on the global object already.
    /// </param>
    public static WebGLBinding Install(IJsRealm realm, IWebGLScriptHost? host = null)
    {
        ArgumentNullException.ThrowIfNull(realm);
        return new WebGLBinding(realm, host);
    }

    /// <summary>
    /// The object with which a script draws into a context that the host has created, and that it will dispose of itself.
    /// The answer is the same object every time. For the canvas of a page, there is <see cref="GetContext"/>, and this
    /// answers with the same object, too.
    /// </summary>
    public JsValue Wrap(WebGLContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return OwnerOf(context)?.Object ?? ToJs(context);
    }

    /// <summary>The context behind an object of the page, or false if there is none.</summary>
    public bool TryGetContext(JsValue value, [NotNullWhen(true)] out WebGLContext? context) => TryGet(value, out context);

    internal bool TryGet<T>(JsValue value, [NotNullWhen(true)] out T? native) where T : class
    {
        native = value.ObjectIdentity is { } identity && _natives.TryGetValue(identity, out object? found)
            ? found as T ?? (found as CanvasContext)?.Context as T
            : null;
        return native is not null;
    }

    /// <summary>The object of the page for something of the core, or null for nothing.</summary>
    internal JsValue ToJs(object? native)
    {
        if (native is null)
            return JsValue.Null;
        if (_wrappers.TryGetValue(native, out StrongBox<JsValue>? known))
            return known.Value;

        JsValue wrapper = NewObject(PrototypeOf(native), native);
        _wrappers.Add(native, new StrongBox<JsValue>(wrapper));
        return wrapper;
    }

    internal JsValue ToJs(WebGLValue value) => value.Kind switch
    {
        WebGLValueKind.Boolean => JsValue.Boolean(value.AsBoolean),
        WebGLValueKind.Number => JsValue.Number(value.AsNumber),
        WebGLValueKind.String => JsValue.String(value.AsString),
        WebGLValueKind.Object => ToJs(value.AsObject),
        WebGLValueKind.Booleans => _realm.NewArray([.. value.AsBooleans.Select(JsValue.Boolean)]),
        WebGLValueKind.Integers => Lists.Create(value.AsIntegers),
        WebGLValueKind.UnsignedIntegers => Lists.Create(value.AsUnsignedIntegers),
        WebGLValueKind.Floats => Lists.Create(value.AsFloats),
        WebGLValueKind.Numbers => _realm.NewArray([.. value.AsNumbers.Select(JsValue.Number)]),
        _ => JsValue.Null,
    };

    /// <summary>What scripts call something of the core.</summary>
    /// <param name="user">The interface that has to do with it.</param>
    internal static string NameOf(Type type, string user) => type == typeof(WebGLVertexArray) && user == "OES_vertex_array_object" ? OldVertexArray : s_byType[type].Name;

    // ---- members, for the generated part -----------------------------------------------------------

    internal void DefineConstants(JsValue target, (string Name, long Value)[] constants)
    {
        foreach ((string name, long value) in constants)
            _realm.DefineValue(target, name, JsValue.Number(value), JsPropertyFlags.Enumerable);
    }

    /// <param name="owner">The name of the interface, for messages.</param>
    internal void DefineAttribute<T>(JsValue prototype, string owner, string name, Getter<T> read, Command<T>? write) where T : class =>
        _realm.DefineAccessor(
            prototype,
            name,
            (in call) => read(Receiver<T>(call), this),
            write is null ? null : (in call) =>
            {
                T it = Receiver<T>(call);
                using WebGLTurn turn = WebGLTurn.EnterCall();
                write(it, new WebGLArguments(this, call, name, owner));
                return JsValue.Undefined;
            },
            ReadOnly);

    /// <param name="owner">The name of the interface, for messages.</param>
    /// <param name="required">How many arguments there have to be.</param>
    internal void DefineOperation<T>(JsValue prototype, string owner, string name, int required, Operation<T> body) where T : class
    {
        JsValue method = _realm.NewMethod(name, (in call) =>
        {
            T it = Receiver<T>(call);
            if (call.Length < required)
            {
                throw call.Realm.Error(JsErrorKind.TypeError,
                    $"Failed to execute '{name}' on '{owner}': {required} argument{(required == 1 ? "" : "s")} required, but only {call.Length} present.");
            }

            using WebGLTurn turn = WebGLTurn.EnterCall();
            JsValue answer = body(it, new WebGLArguments(this, call, name, owner));
            if (it is WebGL2Context { AwaitsAnswer: true } gl)
                EndTaskLater(gl);
            return answer;
        }, required);
        _realm.DefineValue(prototype, name, method);
    }

    /// <summary>
    /// A page can take a method and call it on anything. Only the right kind of object will do, and not even one
    /// that inherits from it. To a page, the two kinds of contexts have nothing to do with each other.
    /// </summary>
    private T Receiver<T>(in JsCall call) where T : class =>
        TryGet(call.This, out T? it) && (typeof(T) != typeof(WebGLContext) || it is not WebGL2Context) ? it : throw call.Realm.Error(JsErrorKind.TypeError, "Illegal invocation");

    // ---- dictionaries ------------------------------------------------------------------------------

    private delegate bool Parser<T>(string text, out T value);

    private bool ReadBoolean(JsValue from, string name, bool otherwise)
    {
        JsValue value = _realm.GetProperty(from, name);
        return value.IsUndefined ? otherwise : _realm.ToBoolean(value);
    }

    private T ReadEnumeration<T>(JsValue from, string name, Parser<T> parse, T otherwise)
    {
        JsValue value = _realm.GetProperty(from, name);
        if (value.IsUndefined)
            return otherwise;

        string text = _realm.ToJsString(value);
        return parse(text, out T found) ? found : throw _realm.Error(JsErrorKind.TypeError, $"'{text}' is no value for '{name}'.");
    }

    // ---- interfaces --------------------------------------------------------------------------------

    private JsValue PrototypeOf(object native) => Interface(native switch
    {
        WebGLExtension extension => s_byName[extension.Name],
        WebGLVertexArray { Context: not WebGL2Context } => s_byName[OldVertexArray],
        _ => s_byType[native.GetType()],
    }).Prototype;

    /// <summary>An interface with all of its members. The first time, they are made.</summary>
    private (JsValue Constructor, JsValue Prototype) Interface(InterfaceDefinition definition)
    {
        if (_interfaces.TryGetValue(definition.Name, out (JsValue, JsValue) known))
            return known;

        (JsValue Constructor, JsValue Prototype) parent = definition.Parent is null ? default : Interface(s_byName[definition.Parent]);
        InOneStep(() =>
        {
            (JsValue constructor, JsValue prototype) = definition.HasObject
                ? NewInterface(definition.Name, 0, parent, static (in call) => throw call.Realm.Error(JsErrorKind.TypeError, "Illegal constructor"))
                : (JsValue.Undefined, NewPrototype(definition.Name, parent.Prototype));
            definition.Define?.Invoke(this, constructor, prototype);
            _interfaces.Add(definition.Name, (constructor, prototype));
        });
        return _interfaces[definition.Name];
    }

    /// <summary>Makes an interface object and its prototype. Their properties are as Web IDL wants them.</summary>
    private (JsValue Constructor, JsValue Prototype) NewInterface(string name, int length, (JsValue Constructor, JsValue Prototype) parent, JsNativeFunction body)
    {
        JsValue constructor = _realm.NewConstructor(name, body, length);
        JsValue prototype = _realm.GetProperty(constructor, "prototype");
        _realm.DefineValue(constructor, "prototype", prototype, JsPropertyFlags.None);
        if (parent.Prototype.IsObject)
        {
            _realm.SetPrototype(constructor, parent.Constructor);
            _realm.SetPrototype(prototype, parent.Prototype);
        }

        SetTag(prototype, name);
        return (constructor, prototype);
    }

    /// <summary>The prototype of an interface that has no interface object.</summary>
    private JsValue NewPrototype(string name, JsValue parent)
    {
        JsValue prototype = _realm.NewObject();
        if (parent.IsObject)
            _realm.SetPrototype(prototype, parent);
        SetTag(prototype, name);
        return prototype;
    }

    /// <summary>JSeal cannot define a property whose name is a symbol, so the engine has to do it.</summary>
    private void SetTag(JsValue prototype, string name)
    {
        // The page can have put something on the prototype of all objects, and this must not inherit it.
        JsValue descriptor = _realm.NewObject();
        _realm.SetPrototype(descriptor, JsValue.Null);
        _realm.DefineValue(descriptor, "value", JsValue.String(name));
        _realm.DefineValue(descriptor, "configurable", JsValue.True);
        _realm.Invoke(_intrinsics.DefineProperty, JsValue.Undefined, [prototype, _intrinsics.ToStringTag, descriptor]);
    }

    /// <summary>
    /// Puts the name of an interface on the global object, but makes the interface only when somebody reads it. Most
    /// pages never do. From then on, it is an ordinary property, as it is in browsers from the beginning.
    /// </summary>
    private void DefineOnGlobal(string name, Func<JsValue> make)
    {
        bool isOrdinary = false;
        _realm.DefineAccessor(
            _realm.Global,
            name,
            (in _) =>
            {
                JsValue constructor = make();
                Replace(constructor);
                return constructor;
            },
            (in call) =>
            {
                Replace(call[0]);
                return JsValue.Undefined;
            },
            JsPropertyFlags.Configurable);

        void Replace(JsValue value)
        {
            // A page can keep the getter and call it again after it has deleted the property.
            if (isOrdinary)
                return;

            isOrdinary = true;
            _realm.DefineValue(_realm.Global, name, value, JsPropertyFlags.NonEnumerable);
        }
    }

    private JsValue NewObject(JsValue prototype, object native)
    {
        JsValue it = _realm.NewObject();
        _realm.SetPrototype(it, prototype);
        _natives.Add(it.ObjectIdentity!, native);
        return it;
    }

    /// <summary>
    /// Does something as if a script had called for it. On the VM, each access of a host from outside is an invocation
    /// with a thread of its own. Inside of one, everything together takes a twentieth of the time.
    /// </summary>
    private void InOneStep(Action action) => _realm.Invoke(_realm.NewMethod("", (in _) =>
    {
        action();
        return JsValue.Undefined;
    }), JsValue.Undefined);
}
