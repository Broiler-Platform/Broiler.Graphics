using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGL.Tests;
using Broiler.JSeal;
using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.JSeal.Tests;

/// <summary>
/// Images as textures (roadmap M5-6). Most of it is in Scripts/cases/images.js, where Chromium has its say. Here is what
/// belongs to this implementation alone.
/// </summary>
internal static class ImageTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        foreach (string engine in Engines.Names)
        {
            WebGLDevices.Add(tests, $"image: {engine} says which ones cannot become textures yet", device => NamesUnsupported(engine, device));
            WebGLDevices.Add(tests, $"image: {engine} has none without a document", device => NeedsHost(engine, device));
            WebGLDevices.Add(tests, $"image: {engine} leaves the colours alone if the page wants that", device => LeavesColours(engine, device));
        }
    }

    /// <summary>A page can then catch the exception and take something else. An empty texture would leave it in the dark.</summary>
    private static void NamesUnsupported(string engine, WebGLDevice device)
    {
        using var host = new ScriptHost(engine, device);
        Check.Equal("""
            TypeError: Failed to execute 'texImage2D' on 'WebGLRenderingContext': parameter 6 is of type 'HTMLVideoElement', which cannot become a texture yet.
            TypeError: Failed to execute 'texSubImage2D' on 'WebGLRenderingContext': parameter 7 is of type 'HTMLVideoElement', which cannot become a texture yet.
            0
            """.ReplaceLineEndings("\n"), Evaluate(host.Realm, """
            var gl = newContext(), video = image("video");
            gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
            [function () { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, video); }, function () { gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, gl.RGBA, gl.UNSIGNED_BYTE, video); }]
              .map(function (call) { try { call(); return "nothing"; } catch (error) { return error.name + ": " + error.message; } }).concat(gl.getError()).join("\n")
            """), "messages");
    }

    private static void NeedsHost(string engine, WebGLDevice device)
    {
        using IJsRealm realm = Engines.CreateRealm(engine);
        using WebGLContext context = device.CreateContext();
        realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(context));
        Check.Equal("TypeError null", Evaluate(realm, """
            gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
            var problem = "nothing";
            try { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, { width: 1, height: 1, data: new Uint8ClampedArray(4) }); } catch (error) { problem = error.name; }
            problem + " " + gl.canvas
            """), "an object that only looks like an ImageData, and the canvas");
    }

    /// <summary>
    /// With <c>UNPACK_COLORSPACE_CONVERSION_WEBGL</c> set to <c>NONE</c>, the specification wants no conversion at all.
    /// Chromium still converts to <c>unpackColorSpace</c>.
    /// </summary>
    private static void LeavesColours(string engine, WebGLDevice device)
    {
        using var host = new ScriptHost(engine, device);
        Check.Equal("200,100,50,255 187,105,62,255 200,100,50,255 200,100,50,255 0", Evaluate(host.Realm, """
            var gl = newContext(), T = gl.TEXTURE_2D, it = gl.createTexture(), source = imageData(1, 1, [200, 100, 50, 255]);
            gl.bindTexture(T, it);
            gl.bindFramebuffer(gl.FRAMEBUFFER, gl.createFramebuffer());
            gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, T, it, 0);
            [["srgb", gl.BROWSER_DEFAULT_WEBGL], ["display-p3", gl.BROWSER_DEFAULT_WEBGL], ["srgb", gl.NONE], ["display-p3", gl.NONE]].map(function (setting) {
              gl.unpackColorSpace = setting[0];
              gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, setting[1]);
              gl.texImage2D(T, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, source);
              var pixel = new Uint8Array(4);
              gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel);
              return Array.prototype.join.call(pixel);
            }).concat(gl.getError()).join(" ")
            """), "texels");
    }

    private static string Evaluate(IJsRealm realm, string script) => realm.ToJsString(realm.EvaluateHostScript(script, "image.js"));
}
