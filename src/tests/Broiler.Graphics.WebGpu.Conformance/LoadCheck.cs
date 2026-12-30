using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using Broiler.JSeal;

namespace Broiler.Graphics.WebGpu.Conformance;

/// <summary>Loads every file of the suite on one engine, in a few realms at a time.</summary>
internal sealed class LoadCheck(Suite suite, IJsEngineProvider engine)
{
    /// <summary>The suite's modules need each other many levels deep, and each level takes several calls of the host.</summary>
    private const int StackSize = 64 << 20;

    private readonly ConcurrentQueue<string> _files = new(suite.Files);
    private readonly ConcurrentQueue<string> _problems = new();
    private int _loaded;
    private int _tests;
    private int _realms;

    /// <summary>Whether every file loaded, and both numbers are the pinned ones.</summary>
    public bool Run()
    {
        var watch = Stopwatch.StartNew();
        Thread[] threads = [.. Enumerable.Range(0, Math.Min(Environment.ProcessorCount, 4)).Select(_ => new Thread(LoadFiles, StackSize))];
        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{engine.Name}: {_loaded} of {suite.PinnedFiles} files, {_tests:N0} of {suite.PinnedTests:N0} tests, {_realms} realms, {watch.Elapsed.TotalSeconds:F0} s"));
        foreach (string problem in _problems)
            Console.WriteLine($"  {problem}");
        return _problems.IsEmpty && _loaded == suite.PinnedFiles && _tests == suite.PinnedTests;
    }

    private void LoadFiles()
    {
        SuiteLoader? loader = null;
        while (_files.TryDequeue(out string? file))
            Load(file, ref loader);
        loader?.Dispose();
    }

    private void Load(string file, ref SuiteLoader? loader)
    {
        bool isNew = loader is null;
        if (loader is null)
        {
            loader = new SuiteLoader(engine, suite.Folder);
            Interlocked.Increment(ref _realms);
        }

        try
        {
            Interlocked.Add(ref _tests, loader.CountTests(file));
            Interlocked.Increment(ref _loaded);
        }
        catch (Exception exception)
        {
            string problem = loader.Describe(exception);
            if (!loader.IsAlive())
            {
                loader.Dispose();
                loader = null;
                if (!isNew)
                {
                    // The realm had used up what it was given, on this file and on those before it. The file gets a realm of its own.
                    Load(file, ref loader);
                    return;
                }
            }

            _problems.Enqueue($"{file}: {problem}");
        }
    }
}
