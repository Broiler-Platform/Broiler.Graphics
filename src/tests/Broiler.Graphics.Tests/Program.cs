using System;
using System.Collections.Generic;
using Broiler.Graphics.Imaging;
using Broiler.Media;
using Broiler.Media.Image.Managed;

namespace Broiler.Graphics.Tests;

/// <summary>
/// A minimal console test runner. Each test is a named <see cref="Action"/>; a test "passes" if it
/// returns without throwing. Exit code is the number of failures (0 == all passed) so the process can
/// be used in CI.
/// </summary>
internal static class Program
{
    private static int Main()
    {
        // Composition root: register the concrete image codecs the graphics core decodes/encodes with.
        BImageCodecs.Use(new MediaCodecCatalog(ManagedImageCodecs.CreateCodecs()));

        var tests = new List<(string Name, Action Body)>();
        RenderOptionsTests.Register(tests);
        RenderListTests.Register(tests);
        TriangleRenderTests.Register(tests);
        BitmapCanvasTests.Register(tests);
        ImageRendererTests.Register(tests);
        LifecycleTests.Register(tests);
        WindowSessionTests.Register(tests);
        CpuFrameBufferTests.Register(tests);
        ImageCodecTests.Register(tests);
        ImageOwnershipTests.Register(tests);
        ImageResourceTests.Register(tests);
        FontEmbeddingRightsTests.Register(tests);
        FontLineMetricsTests.Register(tests);
        CharacterMapTests.Register(tests);
        LayoutTableTests.Register(tests);
        DamagedFontTests.Register(tests);
        FontProgramInspectorTests.Register(tests);
        ApngTests.Register(tests);
        TextMeasurementConcurrencyTests.Register(tests);
        RenderPathConcurrencyTests.Register(tests);
        RasterBandParallelismTests.Register(tests);
        RasterReferenceTests.Register(tests);
        SystemFontTests.Register(tests);
        FontFaceTextTests.Register(tests);
        TextRunTests.Register(tests);
        MissingCharacterTests.Register(tests);
        TextBaselineTests.Register(tests);
        ImageSamplingTests.Register(tests);
        LiveImageTests.Register(tests);
        PagingTests.Register(tests);

        Broiler.Graphics.Tests.Shared.CpuPresentationTests.Register(tests, "CPU",
            () => new Broiler.Graphics.Rendering.BImageRenderer(),
            surface => ((Broiler.Graphics.Rendering.BImageSurface)surface).Bitmap.Copy());

        int passed = 0;
        var failures = new List<string>();

        Console.WriteLine($"Running {tests.Count} test(s)...\n");

        foreach ((string name, Action body) in tests)
        {
            try
            {
                body();
                passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                failures.Add(name);
                Console.WriteLine($"  [FAIL] {name}");
                Console.WriteLine($"         {ex.GetType().Name}: {ex.Message}");
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{passed}/{tests.Count} passed, {failures.Count} failed.");

        if (failures.Count > 0)
        {
            Console.WriteLine("\nFailed tests:");
            foreach (string name in failures)
                Console.WriteLine($"  - {name}");
        }

        return failures.Count;
    }
}
