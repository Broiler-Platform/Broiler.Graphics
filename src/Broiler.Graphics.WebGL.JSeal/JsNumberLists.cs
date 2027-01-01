using Broiler.JSeal;
using System;
using System.Runtime.InteropServices;

namespace Broiler.Graphics.WebGL.JSeal;

/// <summary>
/// Turns lists of numbers and texts from scripts into arrays, and arrays into typed arrays for scripts. JSeal has nothing
/// of its own for that.
/// </summary>
internal sealed class JsNumberLists(IJsRealm realm, JsIntrinsics intrinsics)
{
    private const double TwoTo32 = 4294967296.0;

    /// <summary>A list can go on for ever. No operation has a use for more than a few thousand numbers.</summary>
    private const int MostItems = 1 << 24;

    /// <summary>
    /// The prototype that the iterators of arrays share, and its function <c>next</c>. The only way to them is such an
    /// iterator, and a realm of Broiler.JS that has made one never leaves the memory (roadmap, U-9). So this waits for
    /// the first list.
    /// </summary>
    private (JsValue Prototype, JsValue Next)? _arrayIterator;

    /// <summary>
    /// <c>sequence&lt;GLfloat&gt;</c>. This runs code of the page if the list has any. The answer is null if the value is
    /// no list.
    /// </summary>
    public float[]? ReadFloats(JsValue list) => Read(list, static (realm, value) => (float)ToNumber(realm, value));

    /// <summary><c>sequence&lt;GLint&gt;</c></summary>
    public int[]? ReadIntegers(JsValue list) => Read(list, static (realm, value) => ToInt32(ToNumber(realm, value)));

    /// <summary><c>sequence&lt;GLenum&gt;</c></summary>
    public uint[]? ReadUnsignedIntegers(JsValue list) => Read(list, static (realm, value) => unchecked((uint)ToInt32(ToNumber(realm, value))));

    /// <summary><c>sequence&lt;DOMString&gt;</c></summary>
    public string[]? ReadStrings(JsValue list) => Read(list, static (realm, value) => value.AsString ?? realm.ToJsString(value));

    /// <summary>A new <c>Float32Array</c></summary>
    public JsValue Create(float[] numbers) => Create(intrinsics.Float32Array, MemoryMarshal.AsBytes(numbers.AsSpan()));

    /// <summary>A new <c>Int32Array</c></summary>
    public JsValue Create(int[] numbers) => Create(intrinsics.Int32Array, MemoryMarshal.AsBytes(numbers.AsSpan()));

    /// <summary>A new <c>Uint32Array</c></summary>
    public JsValue Create(uint[] numbers) => Create(intrinsics.Uint32Array, MemoryMarshal.AsBytes(numbers.AsSpan()));

    /// <summary>What JavaScript makes of a number when it needs 32 bits.</summary>
    public static int ToInt32(double number)
    {
        int small = (int)number;
        if (small == number)
            return small;
        return double.IsFinite(number) ? unchecked((int)(long)(Math.Truncate(number) % TwoTo32)) : 0;
    }

    private static double ToNumber(IJsRealm realm, JsValue value) => value.IsNumber ? value.AsNumber : realm.ToNumber(value);

    private JsValue Create(JsValue constructor, ReadOnlySpan<byte> bytes) => realm.Construct(constructor, [realm.NewArrayBuffer(bytes)]);

    /// <summary>
    /// Walks through a list as Web IDL says: with the iterator that the page has given it, and each value is converted
    /// before the next one is asked for.
    /// </summary>
    private T[]? Read<T>(JsValue list, Func<IJsRealm, JsValue, T> convert)
    {
        if (!list.IsObject)
            return null;

        JsValue begin = realm.Invoke(intrinsics.ReflectGet, JsValue.Undefined, [list, intrinsics.Iterator]);
        if (!begin.IsFunction)
            return null;

        var items = new T[4];
        int count = 0;
        if (list.IsArray && begin == intrinsics.ArrayValues && HasOwnSteps())
        {
            // Nobody can see that this goes without the iterator. Converting a value can change the length.
            for (uint i = 0; i < realm.GetProperty(list, "length").AsNumber; i++)
                Add(realm.GetIndex(list, i));
            return items[..count];
        }

        JsValue steps = realm.Invoke(begin, list);
        if (!steps.IsObject)
            return null;

        JsValue next = realm.GetProperty(steps, "next");
        while (true)
        {
            JsValue step = realm.Invoke(next, steps);
            if (!step.IsObject)
                return null;
            if (realm.ToBoolean(realm.GetProperty(step, "done")))
                return items[..count];
            Add(realm.GetProperty(step, "value"));
        }

        // If the page has replaced "next" before its first list, this does not notice. Chromium never looks.
        bool HasOwnSteps()
        {
            if (_arrayIterator is not var (prototype, next))
            {
                prototype = realm.GetPrototype(realm.Invoke(begin, list));
                next = realm.GetProperty(prototype, "next");
                _arrayIterator = (prototype, next);
            }

            return realm.GetProperty(prototype, "next") == next;
        }

        void Add(JsValue value)
        {
            T item = convert(realm, value);
            if (count == MostItems)
                throw realm.Error(JsErrorKind.RangeError, "The list is too long.");
            if (count == items.Length)
                Array.Resize(ref items, count * 2);
            items[count++] = item;
        }
    }
}
