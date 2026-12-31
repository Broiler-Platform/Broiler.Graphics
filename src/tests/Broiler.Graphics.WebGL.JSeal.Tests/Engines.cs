using Broiler.JSeal;
using Broiler.JSeal.BroilerJs;
using Broiler.JSeal.Vm;
using System;
using System.Collections.Generic;
using System.IO;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>The JavaScript engines behind JSeal, and the scripts that they run here.</summary>
internal static class Engines
{
    static Engines()
    {
        BroilerJsEngineProvider.Register();
        VmEngineProvider.Register();
    }

    public static IReadOnlyList<string> Names { get; } = ["broiler-js", "broiler-vm"];

    public static IJsRealm CreateRealm(string engine) =>
        (JsEngineRegistry.Find(engine) ?? throw new InvalidOperationException($"There is no engine {engine}.")).CreateRealm(new JsRealmOptions { AllowGuestEval = false });

    /// <summary>One of the embedded files.</summary>
    public static string Read(string name)
    {
        using Stream stream = typeof(Engines).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"There is no file {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
