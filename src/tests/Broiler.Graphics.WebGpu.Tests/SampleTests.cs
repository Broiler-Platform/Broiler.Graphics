using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Graphics.WebGpu.Demo;
using Broiler.Graphics.WebGpu.Null;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The samples of the demo, on the null adapter. The demo shows that they need nothing that is not public, and this shows that they are right.</summary>
internal static class SampleTests
{
    public static void Register(List<(string Name, Action Body)> tests) =>
        tests.Add(("the samples give what they promise, however long the GPU takes", SamplesAreRight));

    private static void SamplesAreRight()
    {
        foreach (bool finishesAtOnce in (bool[])[true, false])
        {
            var notes = new List<string>();
            var backend = new NullBackend { FinishesAtOnce = finishesAtOnce };
            using var instance = new GpuInstance(new GpuInstanceOptions { Backends = [backend], Host = Loop, Log = notes.Add });
            GpuDevice device = Device(Request(instance));

            // If its work does not finish at once, then a few moments later, and on another thread.
            using var timer = new Timer(_ => backend.Devices[0].Finish(), null, finishesAtOnce ? Timeout.Infinite : 2, 2);
            Check.Equal("1 1 2 3 5 8", string.Join(' ', Loop.Run(() => Samples.CopyNumbersAsync(device, [1, 1, 2, 3, 5, 8]))), "Numbers that were copied");
            Check.Equal("6 9 15 24", string.Join(' ', Loop.Run(() => Samples.AddNumbersAsync(device, [1, 1, 2, 3], [5, 8, 13, 21]))), "Sums of numbers that were copied from the same place");
            uint[] picture = Loop.Run(() => Samples.TilePictureAsync(device, [1, 2, 3, 4, 5, 6], new(3, 2), new(100, 4)));
            Check.Equal(
                string.Join('|', ((string[])["123", "456", "123", "456"]).Select(static row => $"{row}{new string('0', 94)}{row}")),
                string.Join('|', picture.Chunk(100).Select(static row => string.Concat(row))),
                "The larger picture, row by row");
            Check.Equal(null, Loop.Run(() => Samples.CreateEverythingAsync(device)), "What is wrong with any of the objects");
            Check.Equal(null, Loop.Run(() => Samples.ComputeAndDrawAsync(device)), "What is wrong with the pipelines, or with the passes");
            Check.Equal("", string.Join(' ', notes), "Notes for whoever develops the host");
        }
    }
}
