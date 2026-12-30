using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>What the tests expect.</summary>
internal static class Check
{
    public static void True(bool condition, string expectation)
    {
        if (!condition)
            throw new CheckFailedException($"Not so: {expectation}");
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckFailedException($"{what}: expected {expected}, but found {actual}");
    }

    public static void Throws<TException>(Action action, string what)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new CheckFailedException($"{what}: expected a {typeof(TException).Name}");
    }
}

/// <summary>Something is not as expected. This is a type of its own so that <see cref="Check.Throws"/> never takes it for what it looks for.</summary>
internal sealed class CheckFailedException(string message) : Exception(message);
