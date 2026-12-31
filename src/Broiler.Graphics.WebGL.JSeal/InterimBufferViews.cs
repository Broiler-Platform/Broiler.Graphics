using Broiler.JSeal;
using System;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Makes do with what JSeal has now: it can copy an <c>ArrayBuffer</c> as a whole, and create one. So every
/// copy takes as long as the buffer behind the view is large, and there is no way to a
/// <c>SharedArrayBuffer</c>.
/// </summary>
internal sealed class InterimBufferViews : IJsBufferViews
{
    /// <summary>
    /// The host cannot ask for the parts of a view without a property that the page may have replaced. So this
    /// runs before any script of the page, and keeps the functions of the engine itself.
    /// </summary>
    private const string Helpers = """
        (function () {
          "use strict";
          var call = Function.prototype.call.bind(Function.prototype.call);
          var getter = function (prototype, name) { return Object.getOwnPropertyDescriptor(prototype, name).get; };
          var arrays = Object.getPrototypeOf(Uint8Array.prototype);
          var arrayName = getter(arrays, Symbol.toStringTag);
          var arrayBuffer = getter(arrays, "buffer");
          var arrayOffset = getter(arrays, "byteOffset");
          var arrayLength = getter(arrays, "byteLength");
          var viewBuffer = getter(DataView.prototype, "buffer");
          var viewOffset = getter(DataView.prototype, "byteOffset");
          var viewLength = getter(DataView.prototype, "byteLength");
          var bufferLength = getter(ArrayBuffer.prototype, "byteLength");
          var bufferResizable = getter(ArrayBuffer.prototype, "resizable");
          var sharedLength = getter(SharedArrayBuffer.prototype, "byteLength");
          var set = arrays.set;
          var Bytes = Uint8Array;

          // These throw if the value is something else, or if its buffer is detached.
          var ask = function (get, value) { try { return call(get, value); } catch (error) { return undefined; } };
          var describe = function (name, buffer, offset, length) {
            var isShared = ask(sharedLength, buffer) !== undefined;
            return [name, buffer, offset || 0, length || 0, isShared, !isShared && call(bufferResizable, buffer)];
          };
          return [
            function (value) {
              var name = call(arrayName, value);
              if (name !== undefined) return describe(name, call(arrayBuffer, value), call(arrayOffset, value), call(arrayLength, value));
              var buffer = ask(viewBuffer, value);
              if (buffer !== undefined) return describe("DataView", buffer, ask(viewOffset, value), ask(viewLength, value));
              var length = ask(bufferLength, value);
              if (length === undefined) length = ask(sharedLength, value);
              return length === undefined ? null : describe("ArrayBuffer", value, 0, length);
            },
            function (buffer, offset, source) {
              var bytes = new Bytes(source);
              call(set, new Bytes(buffer, offset, call(arrayLength, bytes)), bytes);
            }
          ];
        })()
        """;

    private readonly IJsRealm _realm;
    private readonly JsValue _describe;
    private readonly JsValue _write;

    public InterimBufferViews(IJsRealm realm)
    {
        _realm = realm;
        JsValue helpers = realm.EvaluateHostScript(Helpers, "broiler:webgl/buffers");
        _describe = realm.GetIndex(helpers, 0);
        _write = realm.GetIndex(helpers, 1);
    }

    public bool TryDescribe(JsValue value, out JsBufferRange range) => TryDescribe(value, out range, out _, out _);

    public JsBufferStatus CopyOut(JsValue value, long byteOffset, Span<byte> destination)
    {
        if (!TryDescribe(value, out JsBufferRange range, out JsValue buffer, out long start) || !IsInside(byteOffset, destination.Length, range) ||
            !_realm.TryGetArrayBufferBytes(buffer, out byte[]? bytes))
        {
            return JsBufferStatus.OutOfRange;
        }

        bytes.AsSpan((int)(start + byteOffset), destination.Length).CopyTo(destination);
        return JsBufferStatus.Ok;
    }

    public JsBufferStatus CopyIn(JsValue value, long byteOffset, ReadOnlySpan<byte> source)
    {
        if (!TryDescribe(value, out JsBufferRange range, out JsValue buffer, out long start) || !IsInside(byteOffset, source.Length, range))
            return JsBufferStatus.OutOfRange;

        _realm.Invoke(_write, JsValue.Undefined, [buffer, JsValue.Number(start + byteOffset), _realm.NewArrayBuffer(source)]);
        return JsBufferStatus.Ok;
    }

    /// <param name="buffer">The buffer behind a view, or the value itself.</param>
    /// <param name="start">Where the view starts in it.</param>
    private bool TryDescribe(JsValue value, out JsBufferRange range, out JsValue buffer, out long start)
    {
        (range, buffer, start) = (default, default, 0);
        if (!value.IsObject)
            return false;

        JsValue parts = _realm.Invoke(_describe, JsValue.Undefined, [value]);
        if (parts.IsNullish || !Enum.TryParse(_realm.GetIndex(parts, 0).AsString, out JsBufferElement element))
            return false;

        buffer = _realm.GetIndex(parts, 1);
        start = (long)_realm.GetIndex(parts, 2).AsNumber;
        range = new JsBufferRange(element, (long)_realm.GetIndex(parts, 3).AsNumber, _realm.GetIndex(parts, 4).AsBoolean, _realm.GetIndex(parts, 5).AsBoolean);
        return true;
    }

    private static bool IsInside(long offset, int count, JsBufferRange range) => offset >= 0 && offset + count <= range.ByteLength;
}
