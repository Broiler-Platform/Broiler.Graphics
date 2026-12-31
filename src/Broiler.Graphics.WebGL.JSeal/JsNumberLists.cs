using Broiler.JSeal;
using System;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Turns lists of numbers from scripts into arrays, and arrays into typed arrays for scripts. JSeal can neither
/// walk through a list nor create a typed array.
/// </summary>
internal sealed class JsNumberLists
{
    /// <summary>
    /// The page can replace every function of the language. So this runs before any of its scripts, and keeps
    /// the engine's own. Only the iterator of a list is asked for as the page has made it, as Web IDL says.
    /// </summary>
    private const string Helpers = """
        (function () {
          "use strict";
          var call = Function.prototype.call.bind(Function.prototype.call);
          var getter = function (prototype, name) { return Object.getOwnPropertyDescriptor(prototype, name).get; };
          var arrays = Object.getPrototypeOf(Uint8Array.prototype);
          var bufferOf = getter(arrays, "buffer");
          var lengthOf = getter(arrays, "length");
          var set = arrays.set;
          var iterator = Symbol.iterator;
          var Mistake = TypeError;
          var isObject = function (value) { return value !== null && (typeof value === "object" || typeof value === "function"); };

          // A typed array converts each number that is put into it, and does so by itself.
          var read = function (List) {
            return function (value) {
              if (!isObject(value)) throw new Mistake("is not a list of numbers");
              var begin = value[iterator];
              if (typeof begin !== "function") throw new Mistake("is not a list of numbers");
              var steps = call(begin, value);
              if (!isObject(steps)) throw new Mistake("is not a list of numbers");
              var next = steps.next;
              var list = new List(16);
              var length = 0;
              while (true) {
                var step = call(next, steps);
                if (!isObject(step)) throw new Mistake("is not a list of numbers");
                if (step.done) return [call(bufferOf, list), length];
                var number = +step.value;
                if (length === call(lengthOf, list)) {
                  var longer = new List(length * 2);
                  call(set, longer, list);
                  list = longer;
                }
                list[length] = number;
                length = length + 1;
              }
            };
          };
          var make = function (List) { return function (buffer) { return new List(buffer); }; };
          return [read(Float32Array), read(Int32Array), read(Uint32Array), make(Float32Array), make(Int32Array), make(Uint32Array)];
        })()
        """;

    private readonly IJsRealm _realm;
    private readonly JsValue[] _functions = new JsValue[6];

    public JsNumberLists(IJsRealm realm)
    {
        _realm = realm;
        JsValue helpers = realm.EvaluateHostScript(Helpers, "broiler:webgl/lists");
        for (uint i = 0; i < _functions.Length; i++)
            _functions[i] = realm.GetIndex(helpers, i);
    }

    /// <summary>
    /// <c>sequence&lt;GLfloat&gt;</c>. This runs code of the page if the list has any. A value that is no list is a
    /// <c>TypeError</c>.
    /// </summary>
    public float[] ReadFloats(JsValue list) => Read<float>(_functions[0], list);

    /// <summary><c>sequence&lt;GLint&gt;</c></summary>
    public int[] ReadIntegers(JsValue list) => Read<int>(_functions[1], list);

    /// <summary><c>sequence&lt;GLenum&gt;</c></summary>
    public uint[] ReadUnsignedIntegers(JsValue list) => Read<uint>(_functions[2], list);

    /// <summary>A new <c>Float32Array</c></summary>
    public JsValue Create(float[] numbers) => Create(_functions[3], MemoryMarshal.AsBytes(numbers.AsSpan()));

    /// <summary>A new <c>Int32Array</c></summary>
    public JsValue Create(int[] numbers) => Create(_functions[4], MemoryMarshal.AsBytes(numbers.AsSpan()));

    /// <summary>A new <c>Uint32Array</c></summary>
    public JsValue Create(uint[] numbers) => Create(_functions[5], MemoryMarshal.AsBytes(numbers.AsSpan()));

    private T[] Read<T>(JsValue function, JsValue list) where T : unmanaged
    {
        JsValue parts = _realm.Invoke(function, JsValue.Undefined, [list]);
        if (!_realm.TryGetArrayBufferBytes(_realm.GetIndex(parts, 0), out byte[]? bytes))
            throw new InvalidOperationException("The engine has not given back its own array.");
        return MemoryMarshal.Cast<byte, T>(bytes)[..(int)_realm.GetIndex(parts, 1).AsNumber].ToArray();
    }

    private JsValue Create(JsValue function, ReadOnlySpan<byte> bytes) => _realm.Invoke(function, JsValue.Undefined, [_realm.NewArrayBuffer(bytes)]);
}
