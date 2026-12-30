using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Broiler.Graphics.Tests.Shared;

namespace Broiler.Graphics.WebGpu.Conformance;

/// <summary>The official WebGPU conformance suite, as eng/webgpu/fetch.mjs left it: JavaScript, at the pinned revision.</summary>
/// <param name="Folder">Where the JavaScript is.</param>
/// <param name="Files">The files that register tests, relative to <paramref name="Folder"/>.</param>
/// <param name="PinnedFiles">How many such files the pinned revision has.</param>
/// <param name="PinnedTests">How many tests these register.</param>
internal sealed record Suite(string Revision, string Folder, string[] Files, int PinnedFiles, int PinnedTests)
{
    public static Suite Open()
    {
        string root = RepositoryRoot.Find();
        using JsonDocument pins = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng", "webgpu", "pins.json")));
        JsonElement pin = pins.RootElement.GetProperty("suite");
        string revision = pin.GetProperty("revision").GetString()![..12];

        // The folder is named after the revision, so the suite of an older pin is never taken for this one.
        string folder = Path.Combine(root, ".cache", "webgpu", $"suite-{revision}-js");
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"The suite is not in {folder}. Run this first: node eng/webgpu/fetch.mjs");

        string[] files = [.. Directory.EnumerateFiles(Path.Combine(folder, "webgpu"), "*.spec.js", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];
        return new Suite(revision, folder, files, pin.GetProperty("files").GetInt32(), pin.GetProperty("tests").GetInt32());
    }
}
