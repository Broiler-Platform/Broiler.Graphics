using Broiler.JSeal;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Functions of the engine itself. A page can replace every one of them, so they are taken before its first script
/// runs. No script of the host's own is needed for that, and on Broiler.JS each of those takes milliseconds to compile.
/// </summary>
internal sealed class JsIntrinsics
{
    private readonly IJsRealm _realm;
    private readonly JsValue _getOwnPropertyDescriptor;

    public JsIntrinsics(IJsRealm realm)
    {
        _realm = realm;
        JsValue ofObject = Global("Object");
        _getOwnPropertyDescriptor = realm.GetProperty(ofObject, "getOwnPropertyDescriptor");
        DefineProperty = realm.GetProperty(ofObject, "defineProperty");
        ReflectGet = realm.GetProperty(Global("Reflect"), "get");
        JsValue symbol = Global("Symbol");
        ToStringTag = realm.GetProperty(symbol, "toStringTag");
        Iterator = realm.GetProperty(symbol, "iterator");

        ArrayValues = realm.GetProperty(PrototypeOf(Global("Array")), "values");

        Uint8Array = Global("Uint8Array");
        Int32Array = Global("Int32Array");
        Uint32Array = Global("Uint32Array");
        Float32Array = Global("Float32Array");
        JsValue arrays = realm.GetPrototype(PrototypeOf(Uint8Array));
        TypedArraySet = realm.GetProperty(arrays, "set");
        TypedArrayTag = Getter(arrays, ToStringTag);
        TypedArrayBuffer = Getter(arrays, JsValue.String("buffer"));
        TypedArrayByteOffset = Getter(arrays, JsValue.String("byteOffset"));
        TypedArrayByteLength = Getter(arrays, JsValue.String("byteLength"));

        JsValue views = PrototypeOf(Global("DataView"));
        DataViewBuffer = Getter(views, JsValue.String("buffer"));
        DataViewByteOffset = Getter(views, JsValue.String("byteOffset"));
        DataViewByteLength = Getter(views, JsValue.String("byteLength"));
        JsValue buffers = PrototypeOf(Global("ArrayBuffer"));
        ArrayBufferByteLength = Getter(buffers, JsValue.String("byteLength"));
        ArrayBufferResizable = Getter(buffers, JsValue.String("resizable"));
        SharedArrayBufferByteLength = Getter(PrototypeOf(Global("SharedArrayBuffer")), JsValue.String("byteLength"));
        Event = Global("Event");
    }

    public JsValue DefineProperty { get; }

    /// <summary>The only way to a property whose name is a symbol.</summary>
    public JsValue ReflectGet { get; }

    public JsValue ToStringTag { get; }

    public JsValue Iterator { get; }

    /// <summary><c>Array.prototype.values</c>, which is what an array answers for <see cref="Iterator"/>.</summary>
    public JsValue ArrayValues { get; }

    public JsValue Uint8Array { get; }

    public JsValue Int32Array { get; }

    public JsValue Uint32Array { get; }

    public JsValue Float32Array { get; }

    public JsValue TypedArraySet { get; }

    /// <summary>Answers the name of a typed array, and <c>undefined</c> for anything else.</summary>
    public JsValue TypedArrayTag { get; }

    public JsValue TypedArrayBuffer { get; }

    public JsValue TypedArrayByteOffset { get; }

    public JsValue TypedArrayByteLength { get; }

    public JsValue DataViewBuffer { get; }

    public JsValue DataViewByteOffset { get; }

    public JsValue DataViewByteLength { get; }

    public JsValue ArrayBufferByteLength { get; }

    public JsValue ArrayBufferResizable { get; }

    public JsValue SharedArrayBufferByteLength { get; }

    /// <summary>The constructor of the host's events, or <c>undefined</c> if it has no document.</summary>
    public JsValue Event { get; }

    private JsValue Global(string name) => _realm.GetProperty(_realm.Global, name);

    private JsValue PrototypeOf(JsValue constructor) => _realm.GetProperty(constructor, "prototype");

    private JsValue Getter(JsValue prototype, JsValue name) =>
        _realm.GetProperty(_realm.Invoke(_getOwnPropertyDescriptor, JsValue.Undefined, [prototype, name]), "get");
}
