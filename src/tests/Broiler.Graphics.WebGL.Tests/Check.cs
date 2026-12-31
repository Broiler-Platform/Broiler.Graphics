using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>What a test expects. A failed expectation throws, and the runner reports it.</summary>
internal static class Check
{
    public static void That(bool isTrue, string expectation)
    {
        if (!isTrue)
            throw new InvalidOperationException($"Expected: {expectation}");
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected {expected}, got {actual}.");
    }

    public static void Contains(string part, string text) => That(text.Contains(part, StringComparison.Ordinal), $"\"{part}\" in \"{text}\"");

    public static TException Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException exception)
        {
            return exception;
        }

        throw new InvalidOperationException($"Expected a {typeof(TException).Name}.");
    }

    /// <summary>Takes all errors of a context, and compares them.</summary>
    public static void Errors(WebGLContext gl, params uint[] expected)
    {
        var actual = new List<uint>();
        while (gl.GetError() is var error and not 0)
            actual.Add(error);
        That(actual.SequenceEqual(expected), $"the errors [{Text(expected)}], and not [{Text(actual)}]");

        static string Text(IEnumerable<uint> errors) => string.Join(", ", errors.Select(error => $"0x{error:X}"));
    }
}
