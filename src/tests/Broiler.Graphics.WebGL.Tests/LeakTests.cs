using Broiler.Graphics.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using static Broiler.Graphics.WebGL.Tests.Drawing;

namespace Broiler.Graphics.WebGL.Tests;

/// <summary>A page can create contexts as often as it likes. Nothing may be left of them (roadmap M2, exit gate).</summary>
internal static class LeakTests
{
    private const int Rounds = 4;
    private const int MostRounds = 16;
    private const int ContextsInRound = 250;

    /// <summary>Every context has more than 300 KB of buffers. One in ten that is left would show.</summary>
    private const long MostMemory = ContextsInRound / 10 * 300 * 1024L;

    public static void Register(List<(string Name, Action Body)> tests) =>
        WebGLDevices.Add(tests, $"leak: {Rounds * ContextsInRound} contexts come and go", NothingIsLeft);

    /// <summary>
    /// The driver, the runtime and the memory pools take what they need in the first rounds and then no more. On a busy
    /// machine, that can take a few more rounds. Something that leaks grows in every round.
    /// </summary>
    private static void NothingIsLeft(WebGLDevice device)
    {
        var usage = new List<Usage> { Usage.Now() };
        for (int round = 0; round < Rounds || (round < MostRounds && !(IsLevel(it => it.Files, 2) && IsLevel(it => it.Threads, 2) && IsLevel(it => it.Memory, MostMemory))); round++)
        {
            CreateContexts(device);
            usage.Add(Usage.Now());
        }

        Console.WriteLine($"     {string.Join("; ", usage)}");
        Check.Equal(0, device.ContextCount, "contexts of the device");
        Check.That(IsLevel(it => it.Files, 2), "no more open files than before");
        Check.That(IsLevel(it => it.Threads, 2), "no more threads than before");
        Check.That(IsLevel(it => it.Memory, MostMemory), "no more memory than before");

        // Whether there was a round that added next to nothing
        bool IsLevel(Func<Usage, long> value, long most) => usage.Zip(usage.Skip(1), (before, after) => value(after) - value(before)).Min() <= most;
    }

    /// <summary>
    /// Creates them on several threads at the same time. That saves time, and it is also something that a
    /// device has to stand. Drawing takes longer than creating, so only some of them draw.
    /// </summary>
    private static void CreateContexts(WebGLDevice device) => Parallel.For(0, ContextsInRound, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
    {
        bool isWebGL2 = i % 2 == 0;
        bool draws = i % 5 == 0;
        var attributes = new WebGLContextAttributes { Stencil = true, Antialias = !isWebGL2 || !draws };
        using WebGLContext gl = isWebGL2 ? device.CreateWebGL2Context(256, 160, attributes) : device.CreateContext(256, 160, attributes);
        if (!draws)
            return;

        using WebGLTurn turn = WebGLTurn.Enter();
        if (isWebGL2)
        {
            // It leaves a query, transform feedback and all kinds of objects behind.
            PlayWebGL2((WebGL2Context)gl);
            return;
        }

        WebGLProgram program = Prepare(gl);
        Fill(gl, program, 0, 0, 256, 160, 0, 1, 0);
        Check.Equal("0,255,0,255", Pixel(gl, 200, 100), $"pixel of context {i}");
    });

    private readonly record struct Usage(long Memory, long Files, long Threads)
    {
        public static Usage Now()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using Process process = Process.GetCurrentProcess();
            return new Usage(
                process.WorkingSet64,
                OperatingSystem.IsLinux() ? Directory.EnumerateFileSystemEntries("/proc/self/fd").Count() : process.HandleCount,
                process.Threads.Count);
        }

        public override string ToString() => $"{Memory >> 20} MB, {Files} files, {Threads} threads";
    }
}
