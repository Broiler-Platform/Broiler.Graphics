using Broiler.Graphics.WebGL.Glsl;
using Broiler.Graphics.WebGL.Tests;
using Broiler.Native.OpenGLES;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// What the packages may depend on (docs/webgl/architecture.md, "Packages and dependencies"). The core serves
/// guests that have no JavaScript, and the binding leaves the choice of an engine to the application.
/// </summary>
internal static class PackageTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("packages: need only what the architecture allows", () =>
        {
            Expect(typeof(GlslFrontEnd));
            Expect(typeof(WebGLContext), "Broiler.Graphics", "Broiler.Graphics.WebGL.Glsl", "Broiler.Native.OpenGLES", "Broiler.Native.Windows");
            Expect(typeof(WebGLBinding), "Broiler.Graphics", "Broiler.Graphics.WebGL", "Broiler.JSeal");
        }));
        tests.Add(("packages: have no unsafe code", () =>
        {
            foreach (Type type in new[] { typeof(GlslFrontEnd), typeof(WebGLContext), typeof(WebGLBinding) })
                Check.That(!AllowsUnsafeCode(type), $"no unsafe code in {type.Assembly.GetName().Name}");
            Check.That(AllowsUnsafeCode(typeof(GlesFunctions)), "unsafe code in the bindings");
        }));
    }

    /// <summary>The compiler marks a module as soon as unsafe code is allowed in it.</summary>
    private static bool AllowsUnsafeCode(Type type) => type.Module.GetCustomAttribute<UnverifiableCodeAttribute>() is not null;

    private static void Expect(Type type, params string[] needed)
    {
        string[] actual = [.. type.Assembly.GetReferencedAssemblies().Select(name => name.Name!).Where(name => name.StartsWith("Broiler", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
        Check.Equal(string.Join(' ', needed), string.Join(' ', actual), $"what {type.Assembly.GetName().Name} needs");
    }
}
