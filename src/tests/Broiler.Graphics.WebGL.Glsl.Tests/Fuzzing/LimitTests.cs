using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// Limits on time and memory (roadmap M4-11), with shaders that grow in every way that a page could think of.
/// The long run has more of them (<see cref="FuzzRun"/>).
/// </summary>
internal static class LimitTests
{
    // All of these take less than half a second on an ordinary PC. A build machine can be slow.
    private const double MostSeconds = 10;
    private const long MostBytes = 1L << 30;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("limits: whatever grows is refused before it is too much for a driver", GrowingShadersAreRefused));
        tests.Add(("limits: no shader keeps the front end busy, or fills the memory", FrontEndIsSoonDone));
        tests.Add(("limits: heavy shaders that make sense are accepted", HeavyShadersAreAccepted));
        tests.Add(("limits: too much work is reported with the function that has it", WorkIsReported));
    }

    private static void GrowingShadersAreRefused()
    {
        string[] known = ["too much work for a driver", "is too large for a variable", "is too large for a parameter", "are too large together", "nested too deeply", "nested more than", "shader has more than"];
        foreach ((string name, Func<int, string> make) in LargeShaders.ForDriver.Concat(LargeShaders.ForDriverOfEs300))
        {
            string message = "";
            int size = 2;
            for (; message.Length == 0 && size < 1_000_000; size *= 2)
                message = LargeShaders.Check(make(size)).ToLog();
            AssertEx.IsTrue(size > 4 && known.Any(text => message.Contains(text, StringComparison.Ordinal)), $"{name}, {size}: {message}");
        }
    }

    private static void FrontEndIsSoonDone()
    {
        foreach ((string name, int size, Func<int, string> make) in LargeShaders.ForFrontEnd.Concat(LargeShaders.ForFrontEndOfEs300))
        {
            string source = make(size);
            long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            GlslFrontEnd.Translate(GlslStage.Fragment, source, GlslExtensions.All, Reading.ResourcesFor(LargeShaders.IsForWebGL2(source)));
            double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            AssertEx.IsTrue(seconds < MostSeconds && bytes < MostBytes, $"{name}: {seconds:F1} seconds and {bytes >> 20} MB");
        }
    }

    private static void HeavyShadersAreAccepted()
    {
        foreach ((string name, string source) in HeavyShaders.All)
        {
            // There has to be room for something heavier still.
            bool isWebGL2 = LargeShaders.IsForWebGL2(source);
            (GlslShader shader, GlslDiagnostics diagnostics) = Reading.Check(GlslStage.Fragment, source, GlslExtensions.None, isWebGL2: isWebGL2);
            AssertEx.IsFalse(diagnostics.HasErrors, $"{name}: {diagnostics.ToLog()}");
            long work = GlslEstimator.Check(shader, Reading.ResourcesFor(isWebGL2), GlslLimits.Default, diagnostics);
            AssertEx.IsTrue(work < GlslLimits.Default.DriverWork * 2 / 3, $"{name}: {work} of {GlslLimits.Default.DriverWork}");
        }
    }

    private static void WorkIsReported()
    {
        // Both parts are bearable, and only together they are not.
        const string half = "precision mediump float;\nuniform float u;\nvoid f0() { gl_FragColor += sin(u); }\n";
        string doubling = string.Concat(Enumerable.Range(0, 11).Select(i => $"void f{i + 1}() {{ f{i}(); f{i}(); }}\n"));
        AssertEx.IsFalse(Reading.Check(GlslStage.Fragment, $"{half}{doubling}void main() {{ f11(); }}").Diagnostics.HasErrors);
        Reading.Refuse($"{half}{doubling}void main() {{ f11(); f11(); f11(); f11(); f11(); }}", 15, "'main' : too much work for a driver, together with the functions that this one calls", stage: GlslStage.Fragment);

        // What nobody calls costs nothing, and neither does what can never happen.
        string more = string.Concat(Enumerable.Range(11, 40).Select(i => $"void f{i + 1}() {{ f{i}(); f{i}(); }}\n"));
        AssertEx.IsFalse(Reading.Check(GlslStage.Fragment, $"{half}{doubling}{more}void main() {{ if (false) f51(); f3(); }}").Diagnostics.HasErrors);
        Reading.Refuse($"{half}{doubling}{more}void main() {{ if (u > 1.0) f51(); }}", 16, "'f13' : too much work for a driver", stage: GlslStage.Fragment);
    }
}
