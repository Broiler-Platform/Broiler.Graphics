using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.IO;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// The exit gate of milestone M2: the demo's script, unchanged, gives the same picture on both engines and on
/// both kinds of context. The picture of Chromium decides which one is right.
/// </summary>
internal static class PictureTests
{
    private const int Width = 160;
    private const int Height = 120;

    /// <summary>The first picture that was drawn here, and by whom.</summary>
    private static (string Name, BBitmap Picture)? s_first;

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
            WebGLDevices.Add(tests, $"picture: {engine} draws the triangle", device => DrawsTriangle(engine, device));
    }

    private static void DrawsTriangle(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        using WebGLContext gl = device.CreateContext(Width, Height);
        realm.DefineValue(realm.Global, "gl", binding.Wrap(gl));
        realm.EvaluateHostScript(Engines.Read("triangle.js"), "triangle.js");
        BBitmap picture = gl.CopyDrawingBuffer();

        using Stream file = typeof(PictureTests).Assembly.GetManifestResourceStream("triangle.png")!;
        using BBitmap chromium = BBitmap.Decode(file);
        Compare(chromium, picture, "Chromium");
        if (s_first is { } first)
            Compare(first.Picture, picture, first.Name);
        else
            s_first = ($"{engine} on {device.Description}", picture);
    }

    /// <summary>
    /// Flat areas have to be equal. Where colours change, drivers may round in different ways, so there each
    /// channel may differ by one step.
    /// </summary>
    private static void Compare(BBitmap expected, BBitmap actual, string name)
    {
        Check.Equal((expected.Width, expected.Height), (actual.Width, actual.Height), "size");
        int flat = 0, near = 0;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                BColor wanted = expected.GetPixel(x, y), got = actual.GetPixel(x, y);
                bool isFlat = IsFlat(expected, x, y);
                int most = isFlat ? 0 : 1;
                flat += isFlat ? 1 : 0;
                near += wanted == got ? 0 : 1;
                Check.That(Math.Abs(wanted.R - got.R) <= most && Math.Abs(wanted.G - got.G) <= most && Math.Abs(wanted.B - got.B) <= most && wanted.A == got.A,
                    $"{wanted} at {x},{y} as in the picture of {name}, and not {got}");
            }
        }

        Console.WriteLine($"     {flat} pixels in flat areas are equal to those of {name}, and {near} others differ by one step");
    }

    private static bool IsFlat(BBitmap picture, int x, int y)
    {
        for (int row = Math.Max(y - 1, 0); row <= Math.Min(y + 1, Height - 1); row++)
        {
            for (int column = Math.Max(x - 1, 0); column <= Math.Min(x + 1, Width - 1); column++)
            {
                if (picture.GetPixel(column, row) != picture.GetPixel(x, y))
                    return false;
            }
        }

        return true;
    }
}
