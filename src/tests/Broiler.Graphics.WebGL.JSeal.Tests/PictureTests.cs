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
/// The scripts of the demo, unchanged, give the same pictures on both engines and on both kinds of context. The
/// pictures of Chromium decide which ones are right. The triangle is the exit gate of milestone M2. The cubes use
/// much of what came with M3: textures with smaller versions, a framebuffer, instances, matrices, depth and smooth
/// edges.
/// </summary>
internal static class PictureTests
{
    private const int Width = 160;
    private const int Height = 120;

    /// <summary>The first picture of each script that was drawn here, and by whom.</summary>
    private static readonly Dictionary<string, (string Name, BBitmap Picture)> s_first = [];

    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"picture: {engine} draws the triangle", device => DrawsTriangle(engine, device));
            WebGLDevices.Add(tests, $"picture: {engine} draws the cubes", device => DrawsCubes(engine, device));
        }
    }

    private static void DrawsTriangle(string engine, WebGLDevice device)
    {
        BBitmap picture = Draw(engine, device, "triangle.js", Width, Height, new WebGLContextAttributes { Antialias = false });
        using BBitmap chromium = Read("triangle.png");
        Compare(chromium, picture, "Chromium");
        if (!s_first.TryAdd("triangle.js", ($"{engine} on {device.Description}", picture)))
            Compare(s_first["triangle.js"].Picture, picture, s_first["triangle.js"].Name);
    }

    /// <summary>
    /// Drivers mix colours in slightly different ways, and at an edge they may cover another part of a pixel. So a
    /// few pixels may be off, and all others by two steps at most.
    /// </summary>
    private static void DrawsCubes(string engine, WebGLDevice device)
    {
        BBitmap picture = Draw(engine, device, "cubes.js", 2 * Width, 2 * Height, new WebGLContextAttributes());
        using BBitmap chromium = Read("cubes.png");
        int off = CountDifferences(chromium, picture, 2);
        Console.WriteLine($"     {off} pixels differ from those of Chromium by more than two steps");
        Check.That(off <= picture.Width * picture.Height / 200, $"at most every 200th pixel to be off, and not {off}");
        if (!s_first.TryAdd("cubes.js", ($"{engine} on {device.Description}", picture)))
            Check.Equal(0, CountDifferences(s_first["cubes.js"].Picture, picture, 0), $"pixels that are not equal to those of {s_first["cubes.js"].Name}");
    }

    private static BBitmap Draw(string engine, WebGLDevice device, string script, int width, int height, WebGLContextAttributes attributes)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        WebGLBinding binding = WebGLBinding.Install(realm);
        using WebGLContext gl = device.CreateContext(width, height, attributes);
        realm.DefineValue(realm.Global, "gl", binding.Wrap(gl));
        realm.EvaluateHostScript(Engines.Read(script), script);
        return gl.CopyDrawingBuffer();
    }

    private static BBitmap Read(string name)
    {
        using Stream file = typeof(PictureTests).Assembly.GetManifestResourceStream(name)!;
        return BBitmap.Decode(file);
    }

    private static int CountDifferences(BBitmap expected, BBitmap actual, int most)
    {
        Check.Equal((expected.Width, expected.Height), (actual.Width, actual.Height), "size");
        int count = 0;
        for (int y = 0; y < expected.Height; y++)
        {
            for (int x = 0; x < expected.Width; x++)
            {
                BColor wanted = expected.GetPixel(x, y), got = actual.GetPixel(x, y);
                if (Math.Abs(wanted.R - got.R) > most || Math.Abs(wanted.G - got.G) > most || Math.Abs(wanted.B - got.B) > most || wanted.A != got.A)
                    count++;
            }
        }

        return count;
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
