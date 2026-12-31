using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Buffers and views of scripts (roadmap M2-8). These tests are for the contract and not for the interim
/// implementation, so they stay when Broiler.JSeal has its own.
/// </summary>
internal static class MemoryTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            tests.Add(($"memory: {engine} describes buffers and views", () => Describes(engine)));
            tests.Add(($"memory: {engine} copies parts in both directions", () => Copies(engine)));
        }
    }

    private static void Describes(string engine)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        IJsBufferViews views = WebGLBinding.Install(realm).Views;
        Check.Equal("ArrayBuffer 24", Describe("new ArrayBuffer(24)"), "ArrayBuffer");
        Check.Equal("ArrayBuffer 0", Describe("new ArrayBuffer(0)"), "empty ArrayBuffer");
        Check.Equal("DataView 24", Describe("new DataView(new ArrayBuffer(24))"), "DataView");
        Check.Equal("DataView 5", Describe("new DataView(new ArrayBuffer(24), 3, 5)"), "part of a DataView");
        foreach ((string name, int size) in new[]
        {
            ("Int8Array", 1), ("Uint8Array", 1), ("Uint8ClampedArray", 1), ("Int16Array", 2), ("Uint16Array", 2), ("Int32Array", 4), ("Uint32Array", 4),
            ("Float16Array", 2), ("Float32Array", 4), ("Float64Array", 8), ("BigInt64Array", 8), ("BigUint64Array", 8),
        })
        {
            // Not every engine has every type.
            if (realm.GetProperty(realm.Global, name).IsUndefined)
            {
                Console.WriteLine($"     ({engine} has no {name})");
                continue;
            }

            Check.Equal($"{name} {3 * size}", Describe($"new {name}(3)"), name);
            Check.Equal($"{name} {2 * size}", Describe($"new {name}(new ArrayBuffer(32), {size}, 2)"), $"part of a {name}");
        }

        Check.Equal("Float32Array 8", Describe("new (class extends Float32Array {})(2)"), "class of the page");
        Check.Equal("ArrayBuffer 8 resizable", Describe("new ArrayBuffer(8, { maxByteLength: 16 })"), "resizable buffer");
        Check.Equal("Uint8Array 6 resizable", Describe("new Uint8Array(new ArrayBuffer(8, { maxByteLength: 16 }), 2)"), "view of a resizable buffer");
        Check.Equal("ArrayBuffer 8 shared", Describe("new SharedArrayBuffer(8)"), "shared buffer");
        Check.Equal("DataView 6 shared", Describe("new DataView(new SharedArrayBuffer(8), 2)"), "view of a shared buffer");
        Check.Equal("Uint8Array 0", Describe("(function () { var it = new Uint8Array(8); it.buffer.transfer(); return it; })()"), "detached array");
        Check.Equal("DataView 0", Describe("(function () { var it = new DataView(new ArrayBuffer(8), 2); it.buffer.transfer(); return it; })()"), "detached DataView");
        foreach (string other in new[]
        {
            "{}", "[1, 2]", "null", "undefined", "24", "'ArrayBuffer'", "function () {}", "Uint8Array", "Object.create(new Uint8Array(4))", "Uint8Array.prototype",
            "{ byteLength: 4, buffer: new ArrayBuffer(4), byteOffset: 0 }", "{ get [Symbol.toStringTag]() { return 'Uint8Array'; } }",
        })
        {
            Check.Equal("nothing", Describe(other), other);
        }

        string Describe(string expression) => views.TryDescribe(realm.EvaluateHostScript($"({expression})", "describe.js"), out JsBufferRange range)
            ? $"{range.Element} {range.ByteLength}{(range.IsShared ? " shared" : "")}{(range.IsResizable ? " resizable" : "")}"
            : "nothing";
    }

    private static void Copies(string engine)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        IJsBufferViews views = WebGLBinding.Install(realm).Views;
        realm.EvaluateHostScript("""
            var all = new Uint8Array(16);
            for (var i = 0; i < 16; i++) all[i] = i;
            var whole = all.buffer, part = new Uint8Array(whole, 4, 8), words = new Uint16Array(whole, 2, 3), view = new DataView(whole, 10, 4), clamped = new Uint8ClampedArray(whole, 0, 4);
            function show() { return Array.prototype.join.call(all); }
            """, "copies.js");
        Check.Equal("0,1,2,3", Out("whole", 0, 4), "start of a buffer");
        Check.Equal("14,15", Out("whole", 14, 2), "end of a buffer");
        Check.Equal("4,5,6,7,8,9,10,11", Out("part", 0, 8), "view");
        Check.Equal("9,10", Out("part", 5, 2), "part of a view");
        Check.Equal("3,4,5", Out("words", 1, 3), "part of a view of words");
        Check.Equal("10,11,12,13", Out("view", 0, 4), "DataView");
        Check.Equal("", Out("part", 8, 0), "nothing at the end");

        // Outside of the view, but inside of its buffer.
        Check.Equal("OutOfRange", Out("part", 5, 4), "beyond the end of a view");
        Check.Equal("OutOfRange", Out("part", -1, 2), "before the start of a view");
        Check.Equal("OutOfRange", Out("show", 0, 1), "a function");

        In("part", 1, 101, 102);
        In("words", 5, 103);
        In("view", 3, 104);
        In("clamped", 0, 105);
        In("whole", 15, 106);
        In("part", 8);
        Check.Equal("105,1,2,3,4,101,102,103,8,9,10,11,12,104,14,106", realm.EvaluateHostScript("show()", "show.js").AsString, "bytes after copying in");
        Check.Equal(JsBufferStatus.OutOfRange, views.CopyIn(Value("part"), 7, [1, 2]), "copying beyond the end of a view");
        Check.Equal(JsBufferStatus.OutOfRange, views.CopyIn(Value("show"), 0, [1]), "copying into a function");
        Check.Equal("105,1,2,3,4,101,102,103,8,9,10,11,12,104,14,106", realm.EvaluateHostScript("show()", "show.js").AsString, "bytes after a copy that failed");

        JsValue Value(string name) => realm.GetProperty(realm.Global, name);

        string Out(string name, long offset, int count)
        {
            var bytes = new byte[count];
            JsBufferStatus status = views.CopyOut(Value(name), offset, bytes);
            return status == JsBufferStatus.Ok ? string.Join(',', bytes.Select(value => value.ToString())) : status.ToString();
        }

        void In(string name, long offset, params byte[] bytes) => Check.Equal(JsBufferStatus.Ok, views.CopyIn(Value(name), offset, bytes), $"copying into {name}");
    }
}
